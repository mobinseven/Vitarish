using Vitarish.Sea.Application.Search;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Search.Application.Abstractions;
using Vitarish.Search.Domain.Models;

namespace Vitarish.Sea.Infrastructure.SearchProviders;

/// <summary>
/// Exposes textual Sea attachments for full-text indexing via the Search module.
/// Only attachments with a text-based content type (e.g. text/plain, text/csv) are indexed;
/// binary attachments are skipped. The attachment's Content column is indexed directly.
/// </summary>
internal sealed class SeaAttachmentsSearchProvider(SeaDbContext dbContext, IRequestContext requestContext) : ISearchIndexProvider
{
    public const string IndexNameValue = SeaSearchIndexes.Attachments;

    public string IndexName => IndexNameValue;

    public async Task<IReadOnlyList<SearchDocument>> GetDocumentsAsync(
        CancellationToken cancellationToken = default)
    {
        string tenantId = !string.IsNullOrWhiteSpace(requestContext.TenantId)
            ? requestContext.TenantId
            : throw new InvalidOperationException("Tenant ID must be set before indexing search documents.");

        // The owning event supplies the project and procedure, so a hit can be traced to its patient without a
        // per-hit lookup. An attachment whose event is gone is not indexed.
        var rows = await (
                from a in dbContext.Attachments.AsNoTracking()
                join e in dbContext.Events.AsNoTracking() on a.EventId equals e.Id
                where a.ContentType.StartsWith("text/")
                select new { a.Id, a.EventId, a.Content, a.ContentType, e.ProjectId, e.ProcedureId })
            .ToListAsync(cancellationToken);

        return [.. rows.Select(a => new SearchDocument
        {
            Id = a.Id.ToString(),
            Title = a.ContentType,
            Body = a.Content,
            Type = "attachment",
            TenantId = tenantId,
            NavigationUrl = $"/sea/attachments/{a.Id}",
            Metadata = new Dictionary<string, object?>
            {
                [SeaSearchIndexes.EventIdMetadata] = a.EventId,
                [SeaSearchIndexes.ProjectIdMetadata] = a.ProjectId,
                [SeaSearchIndexes.ProcedureIdMetadata] = a.ProcedureId
            }
        })];
    }
}
