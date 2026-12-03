using Vitarish.Search.Domain.Models;

namespace Vitarish.Search.Application.Abstractions;

public enum RestrictedSearchOperation
{
    Read,
    Write,
    Delete
}

/// <summary>Owner-supplied authorization for one private logical index and the current request.</summary>
public interface IRestrictedSearchIndexAccess
{
    string IndexName { get; }

    Task<bool> IsAllowedAsync(string tenantId, RestrictedSearchOperation operation, CancellationToken cancellationToken);
}

/// <summary>Internal use-case boundary for indexes excluded from generic search and administration.</summary>
public interface IRestrictedSearchIndex
{
    Task<SearchResult> SearchAsync(string indexName, string query, SearchOptions options, CancellationToken cancellationToken);

    Task IndexAsync(string indexName, IReadOnlyCollection<SearchDocument> documents, CancellationToken cancellationToken);

    Task DeleteAsync(string indexName, SearchDeleteOptions options, CancellationToken cancellationToken);
}
