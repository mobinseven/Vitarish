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
    string Revision)
{
    internal static ResearchDecisionScope ForRuleset(string practiceId, ResearchDefinitionVersion definition) =>
        new(practiceId, ResearchDecisionOperation.ApproveRuleset, definition.DefinitionId.ToString("N"),
            definition.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));

    internal static ResearchDecisionScope ForPublication(
        string practiceId, ResearchDefinitionVersion definition, Guid revisionId) =>
        new(practiceId, ResearchDecisionOperation.ConfirmPublication, definition.DefinitionId.ToString("N"),
            revisionId.ToString("N"));
}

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
