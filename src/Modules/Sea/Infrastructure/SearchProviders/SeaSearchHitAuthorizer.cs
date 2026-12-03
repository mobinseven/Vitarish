using Vitarish.Sea.Application.Agents;
using Vitarish.Search.Application.Abstractions;
using Vitarish.Search.Domain.Models;

namespace Vitarish.Sea.Infrastructure.SearchProviders;

/// <summary>
/// Applies Sea's object-level Read decision (Sea ADR-0001) to generic Search hits from Sea indexes,
/// through the same <see cref="ISeaResourceAccess"/> boundary that Sea's own endpoints use. A hit whose
/// identifier is not a Sea resource identifier, or that the current subject may not read, is withheld.
/// </summary>
internal sealed class SeaSearchHitAuthorizer(
    ISeaResourceAccess access,
    ISeaManagementAccessEvaluator evaluator) : ISearchHitAuthorizer
{
    public IReadOnlyCollection<string> IndexNames { get; } =
    [
        SeaProjectsSearchProvider.IndexNameValue,
        SeaProceduresSearchProvider.IndexNameValue,
        SeaEventsSearchProvider.IndexNameValue,
        SeaAttachmentsSearchProvider.IndexNameValue
    ];

    public async Task<IReadOnlySet<string>> FilterReadableAsync(
        string indexName,
        IReadOnlyList<SearchDocument> hits,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Func<Guid, CancellationToken, Task<bool>>? canRead = indexName switch
        {
            SeaProjectsSearchProvider.IndexNameValue => access.CanReadProjectAsync,
            SeaProceduresSearchProvider.IndexNameValue => access.CanReadProcedureAsync,
            SeaEventsSearchProvider.IndexNameValue => access.CanReadEventAsync,
            SeaAttachmentsSearchProvider.IndexNameValue => access.CanReadAttachmentAsync,
            _ => null
        };

        HashSet<string> readable = new(StringComparer.Ordinal);
        if (canRead is null)
        {
            return readable;
        }

        Dictionary<string, Guid> resourceIds = [];
        foreach (SearchDocument hit in hits)
        {
            if (Guid.TryParse(hit.Id, out Guid resourceId) && resourceId != Guid.Empty)
            {
                resourceIds[hit.Id] = resourceId;
            }
        }

        if (indexName == SeaEventsSearchProvider.IndexNameValue && resourceIds.Count > 0)
        {
            await evaluator.PrimeEventRolesAsync(resourceIds.Values.Distinct(), cancellationToken);
        }

        // Sequential on purpose: the access evaluator shares the scoped Sea DbContext.
        foreach ((string hitId, Guid resourceId) in resourceIds)
        {
            if (await canRead(resourceId, cancellationToken))
            {
                _ = readable.Add(hitId);
            }
        }

        return readable;
    }
}
