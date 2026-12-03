using System.Globalization;

namespace Vitarish.Clinic.Application.Research;

public sealed record ResearchReviewer(string PracticeId, string UserId);

public sealed record ResearchReviewCase(
    Guid CaseId,
    Guid PatientId,
    ResearchDefinitionVersion Definition,
    ResearchReportPeriod Period,
    ResearchInventoryWatermark SourceWatermark,
    long Version,
    IReadOnlySet<string> OutcomeCells)
{
    public override string ToString() => nameof(ResearchReviewCase);
}

public enum ResearchReviewChoice
{
    Classify = 1,
    Exclude,
    Defer
}

public enum ResearchReviewReason
{
    ConflictingEvidence = 1,
    TimingUncertain,
    EligibilityEstablished,
    EligibilityNotEstablished,
    OutcomeEstablished,
    FurtherEvidenceRequired
}

public sealed record ResearchReviewDecision(
    Guid CommandId,
    Guid CaseId,
    long ExpectedVersion,
    ResearchReviewChoice Choice,
    ResearchReviewReason Reason,
    string? OutcomeCell);

public enum ResearchReviewOutcome
{
    Unavailable,
    Conflict,
    DecisionRequired,
    Recorded
}

public static class ResearchReviewPermission
{
    public const string BackgroundResource = "clinic:research:review";
    private const string ReviewerRole = "ResearchReviewer";

    public static string ForPractice(string practiceId) => $"{practiceId}:{ReviewerRole}";
}

public interface IResearchReviewAccess
{
    Task<ResearchReviewer?> GetReviewerAsync(CancellationToken cancellationToken);

    Task<bool> MayOpenPatientAsync(
        ResearchReviewer reviewer, Guid patientId, CancellationToken cancellationToken);

    Task<bool> IsCurrentAsync(ResearchInventoryWatermark watermark, CancellationToken cancellationToken);

    Task<ResearchInventoryWatermark?> GetCurrentWatermarkAsync(ResearchReviewer reviewer, CancellationToken cancellationToken);
}

public interface IResearchReviewQueue
{
    Task<IReadOnlyList<ResearchReviewCase>> ListOpenAsync(
        ResearchInventoryWatermark watermark, Guid? after, int take, CancellationToken cancellationToken);
    Task<ResearchReviewCase?> FindAsync(
        string practiceId, Guid caseId, CancellationToken cancellationToken);

    /// <summary>Checks the expected version and records the decision and provenance atomically.</summary>
    Task<ResearchReviewOutcome> RecordAsync(
        ResearchReviewer reviewer,
        ResearchReviewCase item,
        ResearchReviewDecision command,
        string decisionReference,
        CancellationToken cancellationToken);
}

public sealed class AdjudicateResearchCase(
    IResearchReviewAccess access,
    IResearchReviewQueue queue,
    IResearchDecisionProvider decisions,
    IResearchDecisionAudit audit,
    TimeProvider clock)
{
    public async Task<ResearchReviewOutcome> ExecuteAsync(
        ResearchReviewDecision command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (command.CaseId == Guid.Empty || command.CommandId == Guid.Empty || command.ExpectedVersion < 0 ||
            !Enum.IsDefined(command.Choice) || !Enum.IsDefined(command.Reason))
        {
            return ResearchReviewOutcome.Unavailable;
        }

        var reviewer = await access.GetReviewerAsync(cancellationToken);
        if (reviewer is null || string.IsNullOrWhiteSpace(reviewer.PracticeId) || string.IsNullOrWhiteSpace(reviewer.UserId))
        {
            return ResearchReviewOutcome.Unavailable;
        }

        var item = await queue.FindAsync(reviewer.PracticeId, command.CaseId, cancellationToken);
        if (item is null || item.CaseId != command.CaseId || item.PatientId == Guid.Empty ||
            item.SourceWatermark.PracticeId != reviewer.PracticeId ||
            !await access.MayOpenPatientAsync(reviewer, item.PatientId, cancellationToken))
        {
            return ResearchReviewOutcome.Unavailable;
        }

        if (command.Choice == ResearchReviewChoice.Classify
            ? command.OutcomeCell is not { } cell || !item.OutcomeCells.Contains(cell, StringComparer.Ordinal)
            : command.OutcomeCell is not null)
        {
            return ResearchReviewOutcome.Unavailable;
        }

        if (!await access.IsCurrentAsync(item.SourceWatermark, cancellationToken))
        {
            return ResearchReviewOutcome.Conflict;
        }

        var scope = DecisionScope(reviewer, item, command);
        var decision = await decisions.ResolveAsync(scope, cancellationToken);
        if (decision.Scope != scope)
        {
            return ResearchReviewOutcome.DecisionRequired;
        }

        await audit.RecordAsync(decision, cancellationToken);
        if (!decision.Allows(scope, clock.GetUtcNow()))
        {
            return ResearchReviewOutcome.DecisionRequired;
        }

        if (!await access.IsCurrentAsync(item.SourceWatermark, cancellationToken))
        {
            return ResearchReviewOutcome.Conflict;
        }

        if (!await access.MayOpenPatientAsync(reviewer, item.PatientId, cancellationToken))
        {
            return ResearchReviewOutcome.Unavailable;
        }

        return await queue.RecordAsync(reviewer, item, command, decision.CorrelationReference, cancellationToken);
    }

    public static ResearchDecisionScope DecisionScope(
        ResearchReviewer reviewer, ResearchReviewCase item, ResearchReviewDecision command) =>
        new(reviewer.PracticeId, ResearchDecisionOperation.AdjudicateCase, command.CaseId.ToString("N"),
            string.Create(CultureInfo.InvariantCulture,
                $"{item.SourceWatermark.HighestSequence}:{item.SourceWatermark.CommittedCount}/{command.ExpectedVersion}/{reviewer.UserId}/{command.CommandId:N}/{command.Choice}/{command.Reason}/{command.OutcomeCell}"));
}
