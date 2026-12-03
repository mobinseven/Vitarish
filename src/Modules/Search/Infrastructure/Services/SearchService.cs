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
internal sealed class SearchService : ISearchService
{
    private static readonly ConcurrentDictionary<string, byte> VerifiedIndices = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> IndexCreationLocks = new(StringComparer.OrdinalIgnoreCase);

    private readonly ElasticsearchClient client;
    private readonly IReadOnlyList<ISearchIndexProvider> providers;
    private readonly ElasticSearchOptions options;
    private readonly IReadOnlyList<ISearchHitAuthorizer> hitAuthorizers;
    private readonly IRequestContext requestContext;

    public SearchService(
        ElasticsearchClient client,
        IEnumerable<ISearchIndexProvider> providers,
        IOptions<ElasticSearchOptions> options,
        IEnumerable<ISearchHitAuthorizer> hitAuthorizers,
        IRequestContext requestContext,
        ILogger<SearchService> logger)
    {
        this.client = client;
        this.providers = [.. providers];
        this.options = options.Value;
        this.hitAuthorizers = [.. hitAuthorizers];
        this.requestContext = requestContext;

        WarnIfNativeInferenceIsUnavailable(logger);
    }

    public async Task IndexAsync(
        string indexName,
        IEnumerable<SearchDocument> documents,
        CancellationToken cancellationToken = default)
    {
        string fullIndexName = BuildIndexName(RequireRegisteredIndex(indexName));
        bool semanticRetrievalAvailable = IsSemanticRetrievalAvailable();
        SearchDocument[] preparedDocuments = [.. documents.Select(document => PrepareDocumentForIndexing(document, semanticRetrievalAvailable))];

        if (preparedDocuments.Length == 0)
        {
            return;
        }

        await EnsureIndexAsync(fullIndexName, cancellationToken);

        List<IBulkOperation> operations = [.. preparedDocuments.Select(doc =>
            new BulkIndexOperation<SearchDocument>(doc) { Id = doc.Id, Index = fullIndexName })];

        BulkRequest request = new(fullIndexName) { Operations = [.. operations] };

        BulkResponse response = await client.BulkAsync(request, cancellationToken);

        if (!response.IsValidResponse)
        {
            throw new InvalidOperationException($"Bulk index to '{fullIndexName}' failed.");
        }

        if (response.Errors)
        {
            IEnumerable<string> failed = response.Items
                .Where(i => i.Error is not null)
                .Select(i => i.Id ?? "unknown");

            throw new InvalidOperationException(
                $"Bulk index to '{fullIndexName}' had errors for documents: {string.Join(", ", failed)}");
        }
    }


    public async Task DeleteAsync(
        string indexName,
        SearchDeleteOptions deleteOptions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deleteOptions);
        ArgumentException.ThrowIfNullOrWhiteSpace(deleteOptions.TenantId);

        string fullIndexName = BuildIndexName(RequireRegisteredIndex(indexName));
        Query deleteQuery = BuildDeleteQuery(deleteOptions);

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

    public async Task<SearchResult> SearchAsync(
        string? indexName,
        string query,
        SearchOptions searchOptions,
        CancellationToken cancellationToken = default)
    {
        SearchOptions normalizedOptions = searchOptions.Normalize();
        string[] logicalIndexNames = ResolveLogicalIndexNames(indexName);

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

        Query esQuery = BuildQuery(query, normalizedOptions, ResolveTenantId(normalizedOptions), IsSemanticRetrievalAvailable());

        async Task<(IReadOnlyList<SearchDocument> Hits, long Total, int Raw)> FetchAsync(int from, int size)
        {
            SearchRequest<SearchDocument> request = new(indices)
            {
                Query = esQuery,
                From = from,
                Size = size,
                MinScore = normalizedOptions.MinScore
            };
            SearchResponse<SearchDocument> response = await client.SearchAsync<SearchDocument>(request, cancellationToken);
            int raw = response.Hits.Count;
            return ([.. response.Hits
                .Where(h => h.Source is not null)
                .Select(h => h.Source! with { IndexName = ResolveLogicalIndexName(h.Index?.ToString(), fullToLogicalIndexNames), Score = h.Score })],
                response.Total, raw);
        }

        bool ownerAuthorized = logicalIndexNames.Any(name =>
            FindRegisteredProvider(name)?.ReadAccess is not SearchIndexReadAccess.TenantMembers);
        if (!ownerAuthorized)
        {
            (IReadOnlyList<SearchDocument> hits, long total, _) = await FetchAsync(normalizedOptions.Skip, normalizedOptions.Limit);
            IReadOnlyList<SearchDocument> items = await AuthorizeHitsAsync(hits, cancellationToken);
            return new SearchResult
            {
                Items = items,
                TotalCount = total,
                HasMore = normalizedOptions.Skip + hits.Count < total,
                Query = query,
                Diagnostics = BuildDiagnostics(normalizedOptions)
            };
        }

        // Skip and Limit count readable hits. The engine cannot filter by the owner's rule, so the ranked hits are
        // read in batches from the start and authorized until one hit beyond the page is readable, the matches run
        // out, or the scan window is used up. The engine total includes documents the caller may not read and is
        // never disclosed.
        int wanted = normalizedOptions.Skip + normalizedOptions.Limit + 1;
        int batch = Math.Clamp(wanted, MinimumAuthorizedBatch, SearchOptions.MaxLimit);
        List<SearchDocument> readable = [];
        int scanned = 0;
        bool exhausted = false;
        while (readable.Count < wanted && scanned < MaximumAuthorizedScan)
        {
            int size = Math.Min(batch, MaximumAuthorizedScan - scanned);
            (IReadOnlyList<SearchDocument> hits, _, int raw) = await FetchAsync(scanned, size);
            readable.AddRange(await AuthorizeHitsAsync(hits, cancellationToken));
            scanned += raw;
            if (raw < size)
            {
                exhausted = true;
                break;
            }
        }

        SearchDocument[] page = [.. readable.Skip(normalizedOptions.Skip).Take(normalizedOptions.Limit)];
        return new SearchResult
        {
            Items = page,
            TotalCount = readable.Count,
            HasMore = readable.Count > normalizedOptions.Skip + page.Length || (!exhausted && scanned < MaximumAuthorizedScan),
            Query = query,
            Diagnostics = BuildDiagnostics(normalizedOptions)
        };
    }

    /// <summary>The smallest batch read from the engine while filling a page of owner-authorized hits.</summary>
    internal const int MinimumAuthorizedBatch = 20;

    /// <summary>
    /// The most ranked hits one owner-authorized search reads and authorizes. Each hit can cost the owner several store
    /// reads, so a request authorizes no more hits than the largest page a caller may ask for.
    /// </summary>
    internal const int MaximumAuthorizedScan = SearchOptions.MaxLimit;

    /// <summary>
    /// Returns, in their original ranking order, only the hits the caller may read: every hit of a
    /// <see cref="SearchIndexReadAccess.TenantMembers"/> index, and the hits that the single registered
    /// owner authorizer allows for an <see cref="SearchIndexReadAccess.OwnerAuthorized"/> index. Hits from
    /// an unregistered index, or from an owner-authorized index without exactly one authorizer, are dropped.
    /// </summary>
    private async Task<IReadOnlyList<SearchDocument>> AuthorizeHitsAsync(
        IReadOnlyList<SearchDocument> hits, CancellationToken cancellationToken)
    {
        HashSet<(string Index, string Id)> readable = [];
        foreach (IGrouping<string, SearchDocument> group in hits
            .GroupBy(hit => hit.IndexName ?? string.Empty, StringComparer.OrdinalIgnoreCase))
        {
            ISearchIndexProvider? provider = FindRegisteredProvider(group.Key);
            if (provider is null)
            {
                continue;
            }

            if (provider.ReadAccess == SearchIndexReadAccess.TenantMembers)
            {
                readable.UnionWith(group.Select(hit => (group.Key, hit.Id)));
                continue;
            }

            ISearchHitAuthorizer[] owners = [.. hitAuthorizers.Where(authorizer =>
                authorizer.IndexNames.Contains(provider.IndexName, StringComparer.OrdinalIgnoreCase))];
            if (owners.Length != 1)
            {
                continue;
            }

            SearchDocument[] candidates = [.. group];
            IReadOnlySet<string> allowed = await owners[0].FilterReadableAsync(provider.IndexName, candidates, cancellationToken);
            readable.UnionWith(candidates.Where(hit => allowed.Contains(hit.Id)).Select(hit => (group.Key, hit.Id)));
        }

        return [.. hits.Where(hit => readable.Contains((hit.IndexName ?? string.Empty, hit.Id)))];
    }

    public async Task RebuildIndexAsync(string indexName, CancellationToken cancellationToken = default)
    {
        ISearchIndexProvider provider = FindRegisteredProvider(indexName)
            ?? throw new InvalidOperationException("No ISearchIndexProvider is registered for the requested index.");

        IReadOnlyList<SearchDocument> documents = await provider.GetDocumentsAsync(cancellationToken);

        await IndexAsync(provider.IndexName, documents, cancellationToken);
    }

    public IReadOnlyList<SearchIndexPolicyReport> GetIndexPolicyReports() =>
    [
        .. providers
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
        string[] logicalNames = providers.Select(p => p.IndexName).ToArray();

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
        Query tenantFilter = new TermQuery { Field = new Field("tenantId.keyword"), Value = tenantId };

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

    /// <summary>
    /// Generic operations address only indexes declared by a registered <see cref="ISearchIndexProvider"/>.
    /// A caller-supplied name never reaches Elasticsearch verbatim, so wildcard, comma-separated, or
    /// unregistered names cannot widen an operation beyond the registered set.
    /// </summary>
    private string RequireRegisteredIndex(string indexName) =>
        FindRegisteredProvider(indexName)?.IndexName
            ?? throw new InvalidOperationException("The requested search index is not registered.");

    private ISearchIndexProvider? FindRegisteredProvider(string? indexName) =>
        string.IsNullOrWhiteSpace(indexName)
            ? null
            : providers.FirstOrDefault(provider =>
                string.Equals(provider.IndexName, indexName.Trim(), StringComparison.OrdinalIgnoreCase));

    private string[] ResolveLogicalIndexNames(string? indexName) => !string.IsNullOrWhiteSpace(indexName)
            ? [RequireRegisteredIndex(indexName)]
            : [.. providers
            .Select(p => p.IndexName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    private static string? ResolveLogicalIndexName(
        string? fullIndexName,
        IReadOnlyDictionary<string, string> fullToLogicalIndexNames) => string.IsNullOrWhiteSpace(fullIndexName)
            ? null
            : fullToLogicalIndexNames.TryGetValue(fullIndexName, out string? logicalIndexName)
            ? logicalIndexName
            : fullIndexName;

    private string BuildIndexName(string indexName) =>
        string.IsNullOrWhiteSpace(options.DefaultIndexPrefix)
            ? indexName
            : $"{options.DefaultIndexPrefix}{indexName}";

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


    private async Task EnsureIndexAsync(string fullIndexName, CancellationToken cancellationToken)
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
                    Mappings = BuildIndexMapping()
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

    private TypeMapping BuildIndexMapping()
    {
        Properties properties = new()
        {
            ["id"] = new KeywordProperty(),
            ["title"] = new TextProperty
            {
                Fields = new Properties
                {
                    ["keyword"] = new KeywordProperty()
                }
            },
            ["body"] = new TextProperty(),
            ["tenantId"] = new KeywordProperty(),
            ["type"] = new KeywordProperty(),
            ["metadata"] = new ObjectProperty { Dynamic = DynamicMapping.True }
        };

        if (IsSemanticRetrievalAvailable())
        {
            properties["semanticText"] = new SemanticTextProperty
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

    private static Query BuildDeleteQuery(SearchDeleteOptions deleteOptions)
    {
        List<Query> filters =
        [
            new TermQuery { Field = new Field("tenantId.keyword"), Value = deleteOptions.TenantId }
        ];

        if (!string.IsNullOrWhiteSpace(deleteOptions.Type))
        {
            filters.Add(new TermQuery { Field = new Field("type.keyword"), Value = deleteOptions.Type });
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

    internal static Query BuildQuery(string query, SearchOptions searchOptions, string tenantId, bool semanticRetrievalAvailable)
    {
        List<Query> shouldQueries =
        [
            new MatchPhraseQuery { Field = new Field("title"), Query = query, Boost = 5 },
            new MatchPhraseQuery { Field = new Field("body"), Query = query, Boost = 2 },
            new MultiMatchQuery
            {
                Query = query,
                Fields = Fields.FromStrings(["title^3", "body"])
            },
            new TermQuery { Field = new Field("id.keyword"), Value = query, Boost = 10 },
            new TermQuery { Field = new Field("title.keyword"), Value = query, Boost = 8 }
        ];
        if (searchOptions.RetrievalMode is SearchRetrievalMode.Balanced or SearchRetrievalMode.Broad)
        {
            shouldQueries.Add(new MultiMatchQuery
            {
                Query = query,
                Fields = Fields.FromStrings(["title^2", "body"]),
                Fuzziness = new Fuzziness("AUTO"),
                PrefixLength = 1,
                MaxExpansions = 25
            });
        }
        if (searchOptions.RetrievalMode is SearchRetrievalMode.Broad && semanticRetrievalAvailable)
        {
            shouldQueries.Add(new MatchQuery
            {
                Field = new Field("semanticText"),
                Query = query,
                Boost = 4
            });
        }

        List<Query> filters = BuildSearchFilters(searchOptions, tenantId);

        return new BoolQuery
        {
            Should = shouldQueries,
            MinimumShouldMatch = 1,
            Filter = filters
        };
    }

    private static List<Query> BuildSearchFilters(SearchOptions searchOptions, string tenantId)
    {
        List<Query> filters =
        [
            new TermQuery { Field = new Field("tenantId.keyword"), Value = tenantId }
        ];

        if (!string.IsNullOrWhiteSpace(searchOptions.Type))
        {
            filters.Add(new TermQuery { Field = new Field("type.keyword"), Value = searchOptions.Type });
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
