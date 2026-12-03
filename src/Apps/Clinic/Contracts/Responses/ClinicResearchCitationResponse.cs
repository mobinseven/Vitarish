namespace Vitarish.Clinic.Contracts.Responses;

public sealed record ClinicResearchCitationResponse(
    Guid CitationId,
    Guid DefinitionId,
    int DefinitionVersion,
    DateOnly PeriodStart,
    DateOnly PeriodEndExclusive,
    DateTimeOffset SourceCutoff,
    IReadOnlyList<ClinicResearchMeasureResponse> Measures);

public sealed record ClinicResearchMeasureResponse(string Key, decimal Percentage);

public sealed record ClinicResearchReportOptionResponse(
    Guid DefinitionId, int DefinitionVersion, string Title, DateOnly PeriodStart, DateOnly PeriodEndExclusive);
