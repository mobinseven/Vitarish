using Vitarish.Search.Domain.Models;

namespace Vitarish.Search.Application.Abstractions;

/// <summary>
/// Shared search capability exposed to all modules and apps.
/// Every operation that names an index accepts only an index declared by a registered
/// <see cref="ISearchIndexProvider"/> (case-insensitive); any other name, including wildcard or
/// comma-separated expressions, is rejected with <see cref="InvalidOperationException"/> before
/// Elasticsearch is contacted. Transports validate the same rule through <see cref="GetIndexPolicyReports"/>.
/// </summary>
public interface ISearchService
{
    /// <summary>
    /// Indexes a batch of documents into the specified index.
    /// </summary>
    Task IndexAsync(string indexName, IEnumerable<SearchDocument> documents, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes documents from the specified index that match the supplied tenant, type, corpus, and metadata filters.
    /// </summary>
    Task DeleteAsync(string indexName, SearchDeleteOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// Queries the specified index and returns matching documents.
    /// When <paramref name="indexName"/> is <see langword="null"/>, all registered indexes are searched.
    /// Hits are returned only when the caller may read them: hits of an index whose provider declares
    /// <see cref="Vitarish.Search.Domain.Models.SearchIndexReadAccess.OwnerAuthorized"/> pass through that
    /// index's single <see cref="ISearchHitAuthorizer"/> (none or several means no hits). For such a search, Skip and
    /// Limit count readable hits among the top-ranked matches the service scans, <see cref="SearchResult.TotalCount"/>
    /// counts readable matches found, and <see cref="SearchResult.HasMore"/> says whether a further page exists.
    /// </summary>
    Task<SearchResult> SearchAsync(string? indexName, string query, SearchOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// Rebuilds the index for <paramref name="indexName"/> by fetching all documents
    /// from the matching <see cref="ISearchIndexProvider"/> and re-indexing them.
    /// </summary>
    Task RebuildIndexAsync(string indexName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns provider-level policy declarations so modules can discover
    /// exact-match-first classes and their configured field/priority metadata.
    /// </summary>
    IReadOnlyList<SearchIndexPolicyReport> GetIndexPolicyReports();

    /// <summary>
    /// Returns a status report for every registered index, including document count and store size.
    /// Indexes that do not yet exist in Elasticsearch are reported with zero counts.
    /// </summary>
    Task<IReadOnlyList<IndexStatusReport>> GetIndexStatusAsync(CancellationToken cancellationToken = default);
}
