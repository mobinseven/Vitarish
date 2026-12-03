using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Data;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class ResearchPublicationLedger(ClinicDbContext db, IRequestContext context) : IResearchPublicationLedger
{
    internal const string RevisionKey = "PK_ResearchPublications";
    internal const string SequenceIndex = "UX_ResearchPublications_Practice_Sequence";

    public async Task<ResearchPublicationHistory?> ReadHistoryAsync(
        ResearchPublicationCandidate candidate, CancellationToken cancellationToken)
    {
        string practice = RequirePractice(candidate);
        // A single statement reads both the ledger version and the evidence behind prior releases.
        var releases = await db.ResearchPublications.AsNoTracking().AsSingleQuery()
            .Where(row => row.PracticeId == practice)
            .Include(row => row.Contributions)
            .OrderBy(row => row.Sequence)
            .ToArrayAsync(cancellationToken);

        IReadOnlyCollection<ResearchContribution>[] history = releases.Select(row =>
            (IReadOnlyCollection<ResearchContribution>)row.Contributions.Select(contribution =>
                new ResearchContribution(contribution.UnitId, contribution.OutcomeCell)).ToArray()).ToArray();
        return new ResearchPublicationHistory(releases.LastOrDefault()?.Sequence ?? 0, history);
    }

    public async Task<bool> TryPublishAsync(
        ResearchPublicationCandidate candidate,
        long expectedHistoryVersion,
        IReadOnlyList<ResearchComputedMeasure> measures,
        ResearchDecision publicationDecision,
        CancellationToken cancellationToken)
    {
        string practice = RequirePractice(candidate);
        var existing = await db.ResearchPublications.AsNoTracking().AsSingleQuery()
            .Include(row => row.Contributions).Include(row => row.Measures)
            .SingleOrDefaultAsync(row => row.PracticeId == practice && row.RevisionId == candidate.RevisionId,
                cancellationToken);
        if (existing is not null)
        {
            return Matches(existing, candidate, measures);
        }

        long version = await db.ResearchPublications.Where(row => row.PracticeId == practice)
            .MaxAsync(row => (long?)row.Sequence, cancellationToken) ?? 0;
        if (version != expectedHistoryVersion)
        {
            return false;
        }

        var row = new ResearchPublicationRow
        {
            PracticeId = practice,
            RevisionId = candidate.RevisionId,
            Sequence = checked(version + 1),
            DefinitionId = candidate.Definition.Identity.DefinitionId,
            DefinitionVersion = candidate.Definition.Identity.Version,
            PeriodStart = candidate.Period.Start,
            PeriodEndExclusive = candidate.Period.EndExclusive,
            SourceCutoff = candidate.SourceCutoff,
            HighestSourceSequence = candidate.SourceWatermark.HighestSequence,
            CommittedSourceChanges = candidate.SourceWatermark.CommittedCount,
            DecisionReference = publicationDecision.CorrelationReference,
            ReviewApprovalsJson = SerializeApprovals(candidate),
            Contributions = candidate.Contributions.Select(contribution => new ResearchPublicationContributionRow
            {
                PracticeId = practice,
                RevisionId = candidate.RevisionId,
                UnitId = contribution.UnitId,
                OutcomeCell = contribution.OutcomeCell
            }).ToList(),
            Measures = measures.Select((measure, position) => new ResearchPublicationMeasureRow
            {
                PracticeId = practice,
                RevisionId = candidate.RevisionId,
                Position = position,
                MeasureKey = measure.Key,
                Percentage = measure.Percentage
            }).ToList()
        };

        db.ResearchPublications.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: SequenceIndex or RevisionKey })
        {
            foreach (var contribution in row.Contributions)
            {
                db.Entry(contribution).State = EntityState.Detached;
            }

            foreach (var measure in row.Measures)
            {
                db.Entry(measure).State = EntityState.Detached;
            }

            db.Entry(row).State = EntityState.Detached;
            return false;
        }
    }

    private static bool Matches(
        ResearchPublicationRow existing,
        ResearchPublicationCandidate candidate,
        IReadOnlyList<ResearchComputedMeasure> measures) =>
        existing.DefinitionId == candidate.Definition.Identity.DefinitionId &&
        existing.DefinitionVersion == candidate.Definition.Identity.Version &&
        existing.PeriodStart == candidate.Period.Start &&
        existing.PeriodEndExclusive == candidate.Period.EndExclusive &&
        existing.SourceCutoff == candidate.SourceCutoff &&
        existing.HighestSourceSequence == candidate.SourceWatermark.HighestSequence &&
        existing.CommittedSourceChanges == candidate.SourceWatermark.CommittedCount &&
        existing.ReviewApprovalsJson == SerializeApprovals(candidate) &&
        existing.Contributions.Select(row => new ResearchContribution(row.UnitId, row.OutcomeCell))
            .ToHashSet().SetEquals(candidate.Contributions) &&
        existing.Measures.OrderBy(row => row.Position)
            .Select(row => new ResearchComputedMeasure(row.MeasureKey, row.Percentage)).SequenceEqual(measures);

    private static string? SerializeApprovals(ResearchPublicationCandidate candidate) =>
        candidate.ReviewApprovals.Count == 0 ? null : JsonSerializer.Serialize(
            candidate.ReviewApprovals.OrderBy(proof => proof.Scope.SubjectId, StringComparer.Ordinal).ToArray(),
            ResearchPublicationJsonContext.Default.ResearchApprovalProofArray);

    private string RequirePractice(ResearchPublicationCandidate candidate)
    {
        if (context.Authority != TenantBackgroundExecutor.BackgroundAuthority ||
            context.User is not null || context.UserId is not null ||
            string.IsNullOrWhiteSpace(context.TenantId) || context.TenantId != candidate.SourceWatermark.PracticeId)
        {
            throw new UnauthorizedAccessException();
        }

        return context.TenantId;
    }
}
