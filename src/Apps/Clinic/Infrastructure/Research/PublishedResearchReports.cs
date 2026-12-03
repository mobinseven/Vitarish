using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Data;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class PublishedResearchReports(ClinicDbContext db, IRequestContext context) : IPublishedResearchReports
{
    public Task<ResearchPublicationForRead?> FindByCitationAsync(
        string practiceId, Guid citationId, CancellationToken cancellationToken) =>
        ProjectAsync(practiceId, db.ResearchPublications.Where(row => row.RevisionId == citationId), cancellationToken);

    public Task<ResearchPublicationForRead?> FindLatestAsync(
        string practiceId, ResearchReportOption option, CancellationToken cancellationToken) =>
        ProjectAsync(practiceId, db.ResearchPublications.Where(row =>
            row.DefinitionId == option.Definition.DefinitionId &&
            row.DefinitionVersion == option.Definition.Version &&
            row.PeriodStart == option.Period.Start &&
            row.PeriodEndExclusive == option.Period.EndExclusive), cancellationToken);

    private async Task<ResearchPublicationForRead?> ProjectAsync(
        string practiceId, IQueryable<ResearchPublicationRow> matching, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(practiceId) || practiceId != context.TenantId ||
            context.User?.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(context.UserId))
        {
            return null;
        }

        var publication = await matching.AsNoTracking().AsSingleQuery()
            .Where(row => row.PracticeId == practiceId).OrderByDescending(row => row.Sequence)
            .Select(row => new
            {
                row.RevisionId,
                row.DefinitionId,
                row.DefinitionVersion,
                row.PeriodStart,
                row.PeriodEndExclusive,
                row.SourceCutoff,
                row.HighestSourceSequence,
                row.CommittedSourceChanges,
                row.DecisionReference,
                row.ReviewApprovalsJson,
                Measures = row.Measures.OrderBy(measure => measure.Position)
                    .Select(measure => new ResearchComputedMeasure(measure.MeasureKey, measure.Percentage)).ToList()
            }).FirstOrDefaultAsync(cancellationToken);

        if (publication is null)
        {
            return null;
        }

        return new(
            new(publication.RevisionId, new(publication.DefinitionId, publication.DefinitionVersion),
                new(publication.PeriodStart, publication.PeriodEndExclusive),
                publication.SourceCutoff, publication.Measures.AsReadOnly()),
            new(practiceId, publication.HighestSourceSequence, publication.CommittedSourceChanges),
            publication.DecisionReference)
        {
            ReviewApprovals = publication.ReviewApprovalsJson is { } json
                ? JsonSerializer.Deserialize(json, ResearchPublicationJsonContext.Default.ResearchApprovalProofArray)
                    ?? throw new InvalidOperationException("Publication review approvals could not be decoded.")
                : []
        };
    }
}
