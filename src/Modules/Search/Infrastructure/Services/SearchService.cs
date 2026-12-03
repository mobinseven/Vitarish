using System.Collections.Concurrent;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Core.Bulk;
using Elastic.Clients.Elasticsearch.IndexManagement;
using Elastic.Clients.Elasticsearch.Mapping;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Search.Application.Abstractions;
using Vitarish.Search.Domain.Models;
using Vitarish.Search.Domain.Options;

namespace Vitarish.Search.Infrastructure.Services;

/// <summary>
/// Elasticsearch-backed implementation of <see cref="ISearchService"/>.
/// Auto-discovers all registered <see cref="ISearchIndexProvider"/> instances via DI.
/// </summary>
internal sealed class SearchService : ISearchService, IRestrictedSearchIndex
{
    private const string BodyField = "body";
    private const string SemanticTextField = "semanticText";
    private const string DocumentIdField = "id";
    private const string DocumentTenantField = "tenantId";
    private const string DocumentTypeField = "type";
    private const string KeywordSuffix = ".keyword";

    private static readonly ConcurrentDictionary<string, byte> VerifiedIndices = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> IndexCreationLocks = new(StringComparer.OrdinalIgnoreCase);

    private readonly ElasticsearchClient client;
    private readonly IReadOnlyList<ISearchIndexProvider> providers;
    private readonly ElasticSearchOptions options;
    private readonly IReadOnlyList<IRestrictedSearchIndexAccess> restrictedAccess;
    private readonly IRequestContext requestContext;

    public SearchService(
        ElasticsearchClient client,
        IEnumerable<ISearchIndexProvider> providers,
        IOptions<ElasticSearchOptions> options,
        IEnumerable<IRestrictedSearchIndexAccess> restrictedAccess,
        IRequestContext requestContext,
        ILogger<SearchService> logger)
    {
        this.client = client;
        this.providers = [.. providers];
        this.options = options.Value;
        this.restrictedAccess = [.. restrictedAccess];
        this.requestContext = requestContext;

        WarnIfNativeInferenceIsUnavailable(logger);
    }

    public Task IndexAsync(
        string indexName,
        IEnumerable<SearchDocument> documents,
        CancellationToken cancellationToken = default) =>
        IndexCoreAsync(RequireGenericIndex(indexName), documents, restrictedTenant: null, cancellationToken);

    private async Task IndexCoreAsync(
        string indexName, IEnumerable<SearchDocument> documents, string? restrictedTenant, CancellationToken cancellationToken)
    {
        string fullIndexName = BuildIndexName(indexName);
        bool semanticRetrievalAvailable = restrictedTenant is null && IsSemanticRetrievalAvailable();
        SearchDocument[] preparedDocuments = [.. documents.Select(document => PrepareDocumentForIndexing(document, semanticRetrievalAvailable))];

        if (preparedDocuments.Length == 0)
        {
            return;
        }

        await EnsureIndexAsync(fullIndexName, semanticRetrievalAvailable, cancellationToken);

        List<IBulkOperation> operations = [.. preparedDocuments.Select(doc =>
            new BulkIndexOperation<SearchDocument>(doc)
            {
                Id = restrictedTenant is null ? doc.Id : $"{restrictedTenant}:{doc.Id}",
                Index = fullIndexName
            })];

        BulkRequest request = new(fullIndexName)
        {
            Operations = [.. operations],
            Refresh = restrictedTenant is null ? null : Refresh.WaitFor
        };

        BulkResponse response = await client.BulkAsync(request, cancellationToken);

        if (!response.IsValidResponse)
        {
            throw new InvalidOperationException($"Bulk index to '{fullIndexName}' failed.");
        }

        if (response.Errors)
        {
            if (restrictedTenant is not null)
            {
                throw new InvalidOperationException("The private search index rejected one or more documents.");
            }
            IEnumerable<string> failed = response.Items
                .Where(i => i.Error is not null)
                .Select(i => i.Id ?? "unknown");

            throw new InvalidOperationException(
                $"Bulk index to '{fullIndexName}' had errors for documents: {string.Join(", ", failed)}");
        }
    }


    public Task DeleteAsync(
        string indexName,
        SearchDeleteOptions deleteOptions,
        CancellationToken cancellationToken = default) =>
        DeleteCoreAsync(RequireGenericIndex(indexName), deleteOptions, cancellationToken);

    private async Task DeleteCoreAsync(
        string indexName, SearchDeleteOptions deleteOptions, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
        ArgumentNullException.ThrowIfNull(deleteOptions);
        ArgumentException.ThrowIfNullOrWhiteSpace(deleteOptions.TenantId);

        string fullIndexName = BuildIndexName(indexName);
        Query deleteQuery = BuildDeleteQuery(deleteOptions, SearchIndexName.IsRestricted(indexName));

        DeleteByQueryResponse response = await client.DeleteByQueryAsync<SearchDocument>(
            fullIndexName,
            request => request.Query(deleteQuery),
            cancellationToken);

        if (!response.IsValidResponse)
        {
            Elastic.Clients.Elasticsearch.IndexManagement.ExistsResponse existsResponse =
                await client.Indices.ExistsAsync(fullIndexName, cancellationToken);
            if (existsResponse.IsValidResponse && !existsResponse.Exists)
            {
                return;
            }

            throw new InvalidOperationException($"Delete from index '{fullIndexName}' failed.");
        }

        if (response.TimedOut is true || response.Failures?.Any() is true || response.VersionConflicts is > 0)
        {
            throw new InvalidOperationException($"Delete from index '{fullIndexName}' did not complete.");
        }
    }

    public Task<SearchResult> SearchAsync(
        string? indexName,
        string query,
        SearchOptions searchOptions,
        CancellationToken cancellationToken = default) =>
        SearchCoreAsync(ResolveLogicalIndexNames(indexName), query, searchOptions, restrictedTenant: null, cancellationToken);

    private async Task<SearchResult> SearchCoreAsync(
        string[] logicalIndexNames, string query, SearchOptions searchOptions, string? restrictedTenant,
        CancellationToken cancellationToken)
    {
        SearchOptions normalizedOptions = searchOptions.Normalize();

        if (logicalIndexNames.Length == 0 || string.IsNullOrWhiteSpace(query))
        {
            return new SearchResult
            {
                Items = [],
                TotalCount = 0,
                Query = query,
                Diagnostics = BuildDiagnostics(normalizedOptions)
            };
        }

        Dictionary<string, string> fullToLogicalIndexNames = logicalIndexNames
            .ToDictionary(BuildIndexName, logicalName => logicalName, StringComparer.OrdinalIgnoreCase);

        Indices indices = fullToLogicalIndexNames.Keys.ToArray();

        Query esQuery = BuildQuery(query, normalizedOptions, restrictedTenant ?? ResolveTenantId(normalizedOptions),
            restrictedTenant is null && IsSemanticRetrievalAvailable(), restrictedTenant is not null);

        SearchRequest<SearchDocument> request = new(indices)
        {
            Query = esQuery,
            From = normalizedOptions.Skip,
            Size = normalizedOptions.Limit,
            SourceExcludes = restrictedTenant is null ? null : Fields.FromStrings([BodyField, SemanticTextField]),
            MinScore = normalizedOptions.MinScore
        };

        SearchResponse<SearchDocument> response = await client.SearchAsync<SearchDocument>(request, cancellationToken);

        if (restrictedTenant is not null && (!response.IsValidResponse || response.Hits.Any(hit =>
            hit.Source?.TenantId != restrictedTenant || hit.Index is null ||
            !fullToLogicalIndexNames.ContainsKey(hit.Index.ToString()))))
        {
            throw new InvalidOperationException("The private search response could not be verified.");
        }

        IReadOnlyList<SearchDocument> items = [.. response.Hits
            .Where(h => h.Source is not null)
            .Select(h => h.Source! with { IndexName = ResolveLogicalIndexName(h.Index?.ToString(), fullToLogicalIndexNames), Score = h.Score })];

        return new SearchResult
        {
            Items = items,
            TotalCount = response.Total,
            Query = query,
            Diagnostics = BuildDiagnostics(normalizedOptions)
        };
    }

    async Task<SearchResult> IRestrictedSearchIndex.SearchAsync(
        string indexName, string query, SearchOptions searchOptions, CancellationToken cancellationToken)
    {
        string tenant = await RequireRestrictedAccessAsync(indexName, RestrictedSearchOperation.Read, cancellationToken);
        if (searchOptions.TenantId is { } requestedTenant && requestedTenant != tenant)
        {
            throw new UnauthorizedAccessException();
        }

        return await SearchCoreAsync([indexName], query,
            searchOptions with { RetrievalMode = SearchRetrievalMode.Strict, Explain = false }, tenant, cancellationToken);
    }

    async Task IRestrictedSearchIndex.IndexAsync(
        string indexName, IReadOnlyCollection<SearchDocument> documents, CancellationToken cancellationToken)
    {
        string tenant = await RequireRestrictedAccessAsync(indexName, RestrictedSearchOperation.Write, cancellationToken);
        if (documents.Any(document => document.TenantId != tenant))
        {
            throw new UnauthorizedAccessException();
        }

        await IndexCoreAsync(indexName, documents, tenant, cancellationToken);
    }

    async Task IRestrictedSearchIndex.DeleteAsync(
        string indexName, SearchDeleteOptions deleteOptions, CancellationToken cancellationToken)
    {
        string tenant = await RequireRestrictedAccessAsync(indexName, RestrictedSearchOperation.Delete, cancellationToken);
        if (deleteOptions.TenantId != tenant)
        {
            throw new UnauthorizedAccessException();
        }

        await DeleteCoreAsync(indexName, deleteOptions, cancellationToken);
    }

    private async Task<string> RequireRestrictedAccessAsync(
        string indexName, RestrictedSearchOperation operation, CancellationToken cancellationToken)
    {
        var tenant = requestContext.TenantId;
        if (string.IsNullOrWhiteSpace(indexName) || !SearchIndexName.IsRestricted(indexName) ||
            string.IsNullOrWhiteSpace(tenant))
        {
            throw new UnauthorizedAccessException();
        }

        var policy = restrictedAccess.SingleOrDefault(candidate =>
            string.Equals(candidate.IndexName, indexName, StringComparison.Ordinal));
        if (policy is null || !await policy.IsAllowedAsync(tenant, operation, cancellationToken))
        {
            throw new UnauthorizedAccessException();
        }

        return tenant;
    }

    public async Task RebuildIndexAsync(string indexName, CancellationToken cancellationToken = default)
    {
        _ = RequireGenericIndex(indexName);
        ISearchIndexProvider? provider = providers.FirstOrDefault(p =>
            string.Equals(p.IndexName, indexName, StringComparison.OrdinalIgnoreCase));

        if (provider is null)
        {
            throw new InvalidOperationException(
                $"No ISearchIndexProvider registered for index '{indexName}'.");
        }

        IReadOnlyList<SearchDocument> documents = await provider.GetDocumentsAsync(cancellationToken);

        await IndexAsync(indexName, documents, cancellationToken);
    }

    public IReadOnlyList<SearchIndexPolicyReport> GetIndexPolicyReports() =>
    [
        .. providers
            .Where(provider => SearchIndexName.IsGeneric(provider.IndexName))
            .GroupBy(provider => provider.IndexName, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                ISearchIndexProvider provider = group.First();
                SearchExactMatchPolicy policy = provider.ExactMatchPolicy.Normalize();

                return new SearchIndexPolicyReport
                {
                    IndexName = provider.IndexName,
                    ExactMatchPolicy = policy
                };
            })
            .OrderBy(report => report.IndexName, StringComparer.OrdinalIgnoreCase)
    ];

    public async Task<IReadOnlyList<IndexStatusReport>> GetIndexStatusAsync(
        CancellationToken cancellationToken = default)
    {
        string[] logicalNames = ResolveLogicalIndexNames(null);

        if (logicalNames.Length == 0)
        {
            return [];
        }

        string[] fullNames = logicalNames.Select(BuildIndexName).ToArray();
        Indices indices = fullNames;

        IndicesStatsResponse statsResponse = await client.Indices.StatsAsync(
            indices,
            [CommonStatsFlag.Store],
            cancellationToken);

        IReadOnlyDictionary<string, IndicesStats> indexMap =
            statsResponse.IsValidResponse && statsResponse.Indices is not null
                ? statsResponse.Indices
                : new Dictionary<string, IndicesStats>();

        string tenantId = ResolveTenantId();
        Query tenantFilter = new TermQuery { Field = new Field(DocumentTenantField + KeywordSuffix), Value = tenantId };

        List<IndexStatusReport> reports = [];

        foreach (string logicalName in logicalNames)
        {
            string fullName = BuildIndexName(logicalName);

            CountResponse countResponse = await client.CountAsync(
                new CountRequest(fullName) { Query = tenantFilter },
                cancellationToken);

            long docCount = countResponse.IsValidResponse ? countResponse.Count : 0;

            long storeBytes = 0;
            if (indexMap.TryGetValue(fullName, out IndicesStats? stats) && stats.Primaries is not null)
            {
                storeBytes = stats.Primaries.Store?.SizeInBytes ?? 0;
            }

            reports.Add(new IndexStatusReport
            {
                IndexName = logicalName,
                DocumentCount = docCount,
                StoreSizeBytes = storeBytes
            });
        }

        return reports;
    }

    private string ResolveTenantId(SearchOptions? searchOptions = null) =>
        !string.IsNullOrWhiteSpace(searchOptions?.TenantId)
            ? searchOptions.TenantId
            : !string.IsNullOrWhiteSpace(requestContext.TenantId)
            ? requestContext.TenantId
            : throw new InvalidOperationException("Tenant ID must be set before performing search operations.");

    private string[] ResolveLogicalIndexNames(string? indexName)
    {
        if (!string.IsNullOrWhiteSpace(indexName))
        {
            string target = indexName.Trim();
            return SearchIndexName.IsGeneric(target) ? [target] : [];
        }

        return [.. providers.Select(provider => provider.IndexName)
            .Where(SearchIndexName.IsGeneric).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string RequireGenericIndex(string indexName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(indexName);
        string target = indexName.Trim();
        if (!SearchIndexName.IsGeneric(target))
        {
            throw new ArgumentException("The search index is unavailable through generic operations.", nameof(indexName));
        }

        return target;
    }

    private static string? ResolveLogicalIndexName(
        string? fullIndexName,
        IReadOnlyDictionary<string, string> fullToLogicalIndexNames) => string.IsNullOrWhiteSpace(fullIndexName)
            ? null
            : fullToLogicalIndexNames.TryGetValue(fullIndexName, out string? logicalIndexName)
            ? logicalIndexName
            : fullIndexName;

    private string BuildIndexName(string indexName)
    {
        string target = string.IsNullOrWhiteSpace(options.DefaultIndexPrefix)
            ? indexName
            : $"{options.DefaultIndexPrefix}{indexName}";
        return SearchIndexName.IsSingleIndex(target)
            ? target
            : throw new InvalidOperationException("The configured search index prefix is invalid.");
    }

    private void WarnIfNativeInferenceIsUnavailable(ILogger<SearchService> logger)
    {
        if (options.EnableSemanticRetrieval && !options.UseNativeInferenceOnly)
        {
            logger.LogWarning(
                "Search module only supports Elasticsearch native inference. " +
                "EnableSemanticRetrieval is set but UseNativeInferenceOnly is false, so semantic retrieval must remain disabled.");
        }

        if (options.EnableSemanticRetrieval && string.IsNullOrWhiteSpace(options.InferenceEndpointId))
        {
            logger.LogWarning(
                "Elasticsearch native inference endpoint is not configured (Vitarish:Search:InferenceEndpointId). " +
                "Semantic retrieval should stay disabled until this endpoint is available.");
        }
    }


    private async Task EnsureIndexAsync(string fullIndexName, bool semanticRetrievalAvailable, CancellationToken cancellationToken)
    {
        if (VerifiedIndices.ContainsKey(fullIndexName))
        {
            return;
        }

        SemaphoreSlim indexCreationLock = IndexCreationLocks.GetOrAdd(fullIndexName, _ => new SemaphoreSlim(1, 1));
        await indexCreationLock.WaitAsync(cancellationToken);

        try
        {
            if (VerifiedIndices.ContainsKey(fullIndexName))
            {
                return;
            }

            Elastic.Clients.Elasticsearch.IndexManagement.ExistsResponse existsResponse =
                await client.Indices.ExistsAsync(fullIndexName, cancellationToken);

            if (existsResponse.Exists)
            {
                VerifiedIndices.TryAdd(fullIndexName, 0);
                return;
            }

            CreateIndexResponse createResponse = await client.Indices.CreateAsync(
                new CreateIndexRequest(fullIndexName)
                {
                    Mappings = BuildIndexMapping(semanticRetrievalAvailable)
                },
                cancellationToken);

            if (!createResponse.IsValidResponse)
            {
                Elastic.Clients.Elasticsearch.IndexManagement.ExistsResponse doubleCheck =
                    await client.Indices.ExistsAsync(fullIndexName, cancellationToken);

                if (doubleCheck.Exists)
                {
                    VerifiedIndices.TryAdd(fullIndexName, 0);
                    return;
                }

                throw new InvalidOperationException($"Create index '{fullIndexName}' failed: {createResponse.DebugInformation}");
            }

            VerifiedIndices.TryAdd(fullIndexName, 0);
        }
        finally
        {
            indexCreationLock.Release();
        }
    }

    private TypeMapping BuildIndexMapping(bool semanticRetrievalAvailable)
    {
        Properties properties = new()
        {
            [DocumentIdField] = new KeywordProperty(),
            ["title"] = new TextProperty
            {
                Fields = new Properties
                {
                    ["keyword"] = new KeywordProperty()
                }
            },
            [BodyField] = new TextProperty(),
            [DocumentTenantField] = new KeywordProperty(),
            [DocumentTypeField] = new KeywordProperty(),
            ["metadata"] = new ObjectProperty { Dynamic = DynamicMapping.True }
        };

        if (semanticRetrievalAvailable)
        {
            properties[SemanticTextField] = new SemanticTextProperty
            {
                InferenceId = options.InferenceEndpointId!
            };
        }

        return new TypeMapping { Properties = properties };
    }

    private static SearchDocument PrepareDocumentForIndexing(SearchDocument document, bool semanticAvailable)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (!semanticAvailable)
        {
            return document.SemanticText is null ? document : document with { SemanticText = null };
        }

        return string.IsNullOrWhiteSpace(document.SemanticText)
            ? document with { SemanticText = BuildSemanticText(document.Title, document.Body) }
            : document;
    }

    private static string BuildSemanticText(string title, string? body) => string.IsNullOrWhiteSpace(body)
        ? title
        : $"{title}\n\n{body}";

    private static Query BuildDeleteQuery(SearchDeleteOptions deleteOptions, bool restricted)
    {
        List<Query> filters =
        [
            new TermQuery { Field = new Field(restricted ? DocumentTenantField : DocumentTenantField + KeywordSuffix), Value = deleteOptions.TenantId }
        ];

        if (!string.IsNullOrWhiteSpace(deleteOptions.Type))
        {
            filters.Add(new TermQuery { Field = new Field(restricted ? DocumentTypeField : DocumentTypeField + KeywordSuffix), Value = deleteOptions.Type });
        }

        if (!string.IsNullOrWhiteSpace(deleteOptions.CorpusId))
        {
            filters.Add(new TermQuery { Field = new Field("metadata.corpusId.keyword"), Value = deleteOptions.CorpusId });
        }

        foreach (KeyValuePair<string, string> metadataFilter in deleteOptions.MetadataFilters)
        {
            if (string.IsNullOrWhiteSpace(metadataFilter.Key) || string.IsNullOrWhiteSpace(metadataFilter.Value)) continue;
            filters.Add(new TermQuery { Field = new Field($"metadata.{metadataFilter.Key}.keyword"), Value = metadataFilter.Value });
        }

        return new BoolQuery { Filter = filters };
    }

    private SearchDiagnostics? BuildDiagnostics(SearchOptions searchOptions) => !searchOptions.Explain
        ? null
        : new SearchDiagnostics
        {
            RetrievalMode = searchOptions.RetrievalMode,
            AppliedStrategies = BuildAppliedStrategies(searchOptions.RetrievalMode, IsSemanticRetrievalAvailable()),
            Data = new Dictionary<string, object?>
            {
                ["semanticEnabled"] = IsSemanticRetrievalAvailable(),
                ["minScore"] = searchOptions.MinScore
            }
        };

    private bool IsSemanticRetrievalAvailable() =>
        options.EnableSemanticRetrieval &&
        options.UseNativeInferenceOnly &&
        !string.IsNullOrWhiteSpace(options.InferenceEndpointId);

    internal static IReadOnlyList<string> BuildAppliedStrategies(SearchRetrievalMode retrievalMode, bool semanticAvailable) => retrievalMode switch
    {
        SearchRetrievalMode.Strict => ["exact", "lexical"],
        SearchRetrievalMode.Balanced => ["exact", "lexical", "fuzzy"],
        SearchRetrievalMode.Broad when semanticAvailable => ["exact", "lexical", "fuzzy", "semantic"],
        SearchRetrievalMode.Broad => ["exact", "lexical", "fuzzy"],
        _ => ["exact", "lexical", "fuzzy"]
    };

    internal static Query BuildQuery(string query, SearchOptions searchOptions, string tenantId, bool semanticRetrievalAvailable, bool restricted = false)
    {
        List<Query> shouldQueries =
        [
            new MatchPhraseQuery { Field = new Field("title"), Query = query, Boost = 5 },
            new MatchPhraseQuery { Field = new Field(BodyField), Query = query, Boost = 2 },
            new MultiMatchQuery
            {
                Query = query,
                Fields = Fields.FromStrings(["title^3", BodyField])
            },
            new TermQuery { Field = new Field(restricted ? DocumentIdField : DocumentIdField + KeywordSuffix), Value = query, Boost = 10 },
            new TermQuery { Field = new Field("title.keyword"), Value = query, Boost = 8 }
        ];
        if (searchOptions.RetrievalMode is SearchRetrievalMode.Balanced or SearchRetrievalMode.Broad)
        {
            shouldQueries.Add(new MultiMatchQuery
            {
                Query = query,
                Fields = Fields.FromStrings(["title^2", BodyField]),
                Fuzziness = new Fuzziness("AUTO"),
                PrefixLength = 1,
                MaxExpansions = 25
            });
        }
        if (searchOptions.RetrievalMode is SearchRetrievalMode.Broad && semanticRetrievalAvailable)
        {
            shouldQueries.Add(new MatchQuery
            {
                Field = new Field(SemanticTextField),
                Query = query,
                Boost = 4
            });
        }

        List<Query> filters = BuildSearchFilters(searchOptions, tenantId, restricted);

        return new BoolQuery
        {
            Should = shouldQueries,
            MinimumShouldMatch = 1,
            Filter = filters
        };
    }

    private static List<Query> BuildSearchFilters(SearchOptions searchOptions, string tenantId, bool restricted)
    {
        List<Query> filters =
        [
            new TermQuery { Field = new Field(restricted ? DocumentTenantField : DocumentTenantField + KeywordSuffix), Value = tenantId }
        ];

        if (!string.IsNullOrWhiteSpace(searchOptions.Type))
        {
            filters.Add(new TermQuery { Field = new Field(restricted ? DocumentTypeField : DocumentTypeField + KeywordSuffix), Value = searchOptions.Type });
        }

        if (!string.IsNullOrWhiteSpace(searchOptions.CorpusId))
        {
            filters.Add(new TermQuery { Field = new Field("metadata.corpusId.keyword"), Value = searchOptions.CorpusId });
        }

        foreach (KeyValuePair<string, string> metadataFilter in searchOptions.MetadataFilters)
        {
            if (string.IsNullOrWhiteSpace(metadataFilter.Key) || string.IsNullOrWhiteSpace(metadataFilter.Value)) continue;
            filters.Add(new TermQuery { Field = new Field($"metadata.{metadataFilter.Key}.keyword"), Value = metadataFilter.Value });
        }

        return filters;
    }
}
