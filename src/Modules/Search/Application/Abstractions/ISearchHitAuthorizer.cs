using Vitarish.Search.Domain.Models;

namespace Vitarish.Search.Application.Abstractions;

/// <summary>
/// Owner-supplied object-level read decision for the hits of registered indexes whose
/// provider declares <see cref="SearchIndexReadAccess.OwnerAuthorized"/>. Implementations
/// authorize the caller bound to the current trusted request context and must deny when no
/// authenticated subject is bound.
/// </summary>
public interface ISearchHitAuthorizer
{
    /// <summary>Registered index names whose hits this owner authorizes.</summary>
    IReadOnlyCollection<string> IndexNames { get; }

    /// <summary>Returns the identifiers of the supplied hits that the current caller may read.</summary>
    Task<IReadOnlySet<string>> FilterReadableAsync(
        string indexName,
        IReadOnlyList<SearchDocument> hits,
        CancellationToken cancellationToken);
}
