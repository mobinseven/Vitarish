namespace Vitarish.Clinic.Contracts.Responses;

public sealed record ClinicResearchReviewCaseResponse(
    Guid CaseId, Guid PatientId, long Version, Guid DefinitionId, int DefinitionVersion,
    DateOnly PeriodStart, DateOnly PeriodEndExclusive, IReadOnlyList<string> OutcomeCells);

public sealed record ClinicResearchReviewPageResponse(
    IReadOnlyList<ClinicResearchReviewCaseResponse> Cases, Guid? NextAfter);

public sealed record ClinicSearchResearchReviewEvidenceRequest(string Query)
{
    public override string ToString() => nameof(ClinicSearchResearchReviewEvidenceRequest);
}

public sealed record ClinicResearchEvidenceLocationResponse(string SourceKind, Guid SourceId, int Passage);

public sealed record ClinicAdjudicateResearchCaseRequest(
    Guid CommandId, long ExpectedVersion, string Choice, string Reason, string? OutcomeCell);
