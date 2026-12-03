using Vitarish.Clinic.Application.Research;

namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class ResearchReviewCaseRow
{
    public required string PracticeId { get; init; }
    public Guid CaseId { get; init; }
    public Guid PatientId { get; init; }
    public Guid DefinitionId { get; init; }
    public int DefinitionVersion { get; init; }
    public DateOnly PeriodStart { get; init; }
    public DateOnly PeriodEndExclusive { get; init; }
    public long HighestSequence { get; init; }
    public long CommittedCount { get; init; }
    public long Version { get; set; }
    public required string[] OutcomeCells { get; init; }
    public ResearchReviewChoice? FinalChoice { get; set; }

    public ResearchReviewCase ToCase() => new(
        CaseId, PatientId, new(DefinitionId, DefinitionVersion), new(PeriodStart, PeriodEndExclusive),
        new(PracticeId, HighestSequence, CommittedCount), Version, OutcomeCells.ToHashSet(StringComparer.Ordinal));
}

internal sealed class ResearchReviewDecisionRow
{
    public required string PracticeId { get; init; }
    public Guid CaseId { get; init; }
    public Guid CommandId { get; init; }
    public long ExpectedVersion { get; init; }
    public required string ReviewerId { get; init; }
    public ResearchReviewChoice Choice { get; init; }
    public ResearchReviewReason Reason { get; init; }
    public string? OutcomeCell { get; init; }
    public required string DecisionReference { get; init; }

    public bool Matches(ResearchReviewer reviewer, ResearchReviewDecision command) =>
        ReviewerId == reviewer.UserId && ExpectedVersion == command.ExpectedVersion &&
        Choice == command.Choice && Reason == command.Reason && OutcomeCell == command.OutcomeCell;
}
