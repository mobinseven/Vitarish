namespace Vitarish.Clinic.Application.Research;

public enum ResearchDecisionOperation
{
    RetrieveSource = 1,
    ProcessEvidence,
    ApproveRuleset,
    AdjudicateCase,
    ApproveDisclosurePolicy,
    ConfirmPublication
}

public enum ResearchDecisionStatus
{
    Unavailable,
    Pending,
    Approved,
    Denied,
    Revoked
}

public sealed record ResearchDecisionScope(
    string PracticeId,
    ResearchDecisionOperation Operation,
    string SubjectId,
    string Revision);

public sealed record ResearchDecision(
    ResearchDecisionScope Scope,
    ResearchDecisionStatus Status,
    string Source,
    string CorrelationReference,
    DateTimeOffset? ExpiresAt,
    string? SyntheticScenario)
{
    public bool Allows(ResearchDecisionScope requiredScope, DateTimeOffset now) =>
        Status == ResearchDecisionStatus.Approved &&
        Scope == requiredScope &&
        Enum.IsDefined(Scope.Operation) &&
        !string.IsNullOrWhiteSpace(Scope.PracticeId) &&
        !string.IsNullOrWhiteSpace(Scope.SubjectId) &&
        !string.IsNullOrWhiteSpace(Scope.Revision) &&
        !string.IsNullOrWhiteSpace(Source) &&
        !string.IsNullOrWhiteSpace(CorrelationReference) &&
        (ExpiresAt is null || now < ExpiresAt);
}
