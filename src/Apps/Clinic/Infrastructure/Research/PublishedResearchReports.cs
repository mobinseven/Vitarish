using Microsoft.EntityFrameworkCore;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Data;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class PublishedResearchReports(ClinicDbContext db, IRequestContext context) : IPublishedResearchReports
{
    public async Task<ResearchPublicationForRead?> FindByCitationAsync(
        string practiceId, Guid citationId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(practiceId) || practiceId != context.TenantId ||
            context.User?.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(context.UserId))
        {
            return null;
        }

        var publication = await db.ResearchPublications.AsNoTracking().AsSingleQuery()
            .Where(row => row.PracticeId == practiceId && row.RevisionId == citationId)
            .Select(row => new
            {
                row.DefinitionId,
                row.DefinitionVersion,
                row.PeriodStart,
                row.PeriodEndExclusive,
                row.SourceCutoff,
                row.HighestSourceSequence,
                row.CommittedSourceChanges,
                row.DecisionReference,
                Measures = row.Measures.OrderBy(measure => measure.Position)
                    .Select(measure => new ResearchComputedMeasure(measure.MeasureKey, measure.Percentage)).ToList()
            }).SingleOrDefaultAsync(cancellationToken);

        return publication is null ? null : new(
            new(citationId, new(publication.DefinitionId, publication.DefinitionVersion),
                new(publication.PeriodStart, publication.PeriodEndExclusive),
                publication.SourceCutoff, publication.Measures.AsReadOnly()),
            new(practiceId, publication.HighestSourceSequence, publication.CommittedSourceChanges),
            publication.DecisionReference);
    }
}
