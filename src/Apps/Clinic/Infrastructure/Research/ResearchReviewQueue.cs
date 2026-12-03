using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Data;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class ResearchReviewQueue(ClinicDbContext db, IRequestContext request)
    : IResearchReviewQueue, IResearchReviewStaging
{
    internal const string EvidenceRevisionIndex = "UX_ResearchReviewCases_EvidenceRevision";
    internal const string CommandKey = "PK_ResearchReviewDecisions";

    public async Task<ResearchReviewCase> StageAsync(
        ResearchInventoryWatermark watermark,
        ReviewedResearchDefinition definition,
        ResearchReportPeriod period,
        Guid patientId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(watermark.PracticeId) || request.TenantId != watermark.PracticeId ||
            request.Authority != TenantBackgroundExecutor.BackgroundAuthority || request.UserId is not null ||
            request.User is not null)
        {
            throw new UnauthorizedAccessException();
        }

        var matching = db.ResearchReviewCases.AsNoTracking().Where(row =>
            row.PracticeId == watermark.PracticeId && row.PatientId == patientId &&
            row.DefinitionId == definition.Identity.DefinitionId && row.DefinitionVersion == definition.Identity.Version &&
            row.PeriodStart == period.Start && row.PeriodEndExclusive == period.EndExclusive &&
            row.HighestSequence == watermark.HighestSequence && row.CommittedCount == watermark.CommittedCount);
        var existing = await matching.SingleOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            return existing.ToCase();
        }

        var item = new ResearchReviewCaseRow
        {
            PracticeId = watermark.PracticeId,
            CaseId = Guid.NewGuid(),
            PatientId = patientId,
            DefinitionId = definition.Identity.DefinitionId,
            DefinitionVersion = definition.Identity.Version,
            PeriodStart = period.Start,
            PeriodEndExclusive = period.EndExclusive,
            HighestSequence = watermark.HighestSequence,
            CommittedCount = watermark.CommittedCount,
            OutcomeCells = definition.OutcomeCells.Order(StringComparer.Ordinal).ToArray()
        };
        db.ResearchReviewCases.Add(item);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return item.ToCase();
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: EvidenceRevisionIndex })
        {
            db.Entry(item).State = EntityState.Detached;
            return (await matching.SingleAsync(cancellationToken)).ToCase();
        }
    }

    public async Task<ResearchReviewCase?> FindAsync(string practiceId, Guid caseId, CancellationToken cancellationToken)
    {
        if (!IsAuthenticatedPractice(practiceId))
        {
            return null;
        }

        var item = await Case(practiceId, caseId).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return item?.ToCase();
    }

    public async Task<ResearchReviewOutcome> RecordAsync(
        ResearchReviewer reviewer,
        ResearchReviewCase item,
        ResearchReviewDecision command,
        string decisionReference,
        CancellationToken cancellationToken)
    {
        if (!IsAuthenticatedPractice(reviewer.PracticeId) || request.UserId != reviewer.UserId ||
            item.SourceWatermark.PracticeId != reviewer.PracticeId || item.CaseId != command.CaseId)
        {
            return ResearchReviewOutcome.Unavailable;
        }

        var past = await db.ResearchReviewDecisions.AsNoTracking().SingleOrDefaultAsync(
            row => row.PracticeId == reviewer.PracticeId && row.CaseId == item.CaseId &&
                row.CommandId == command.CommandId, cancellationToken);
        if (past is not null)
        {
            return past.Matches(reviewer, command) ? ResearchReviewOutcome.Recorded : ResearchReviewOutcome.Conflict;
        }

        var current = await Case(reviewer.PracticeId, item.CaseId).SingleOrDefaultAsync(cancellationToken);
        if (current is null || current.FinalChoice is not null || current.Version != command.ExpectedVersion)
        {
            return ResearchReviewOutcome.Conflict;
        }

        current.Version = checked(current.Version + 1);
        if (command.Choice != ResearchReviewChoice.Defer)
        {
            current.FinalChoice = command.Choice;
        }

        var recorded = new ResearchReviewDecisionRow
        {
            PracticeId = reviewer.PracticeId,
            CaseId = current.CaseId,
            CommandId = command.CommandId,
            ExpectedVersion = command.ExpectedVersion,
            ReviewerId = reviewer.UserId,
            Choice = command.Choice,
            Reason = command.Reason,
            OutcomeCell = command.OutcomeCell,
            DecisionReference = decisionReference
        };
        db.ResearchReviewDecisions.Add(recorded);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return ResearchReviewOutcome.Recorded;
        }
        catch (DbUpdateException error) when (error is DbUpdateConcurrencyException ||
            error.InnerException is PostgresException
                { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: CommandKey })
        {
            db.Entry(recorded).State = EntityState.Detached;
            db.Entry(current).State = EntityState.Detached;
            return ResearchReviewOutcome.Conflict;
        }
    }

    private IQueryable<ResearchReviewCaseRow> Case(string practiceId, Guid caseId) =>
        db.ResearchReviewCases.Where(row => row.PracticeId == practiceId && row.CaseId == caseId);

    private bool IsAuthenticatedPractice(string practiceId) =>
        !string.IsNullOrWhiteSpace(practiceId) && request.TenantId == practiceId &&
        request.User?.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(request.UserId);
}
