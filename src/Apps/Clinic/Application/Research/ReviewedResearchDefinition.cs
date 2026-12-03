namespace Vitarish.Clinic.Application.Research;

public sealed record ResearchDefinitionVersion(Guid DefinitionId, int Version);

public sealed record ResearchReportPeriod(DateOnly Start, DateOnly EndExclusive);

public sealed record ResearchMeasureDefinition(
    string Key,
    IReadOnlySet<string> NumeratorCells,
    IReadOnlySet<string> DenominatorCells,
    int DecimalPlaces);

/// <summary>Versioned inputs to the shared report pipeline, supplied by the reviewed definition.</summary>
public sealed record ReviewedResearchDefinition(
    ResearchDefinitionVersion Identity,
    IReadOnlySet<string> OutcomeCells,
    IReadOnlyList<ResearchMeasureDefinition> Measures,
    int MinimumCellSize,
    TimeSpan EvidenceMaturity);

/// <summary>Contributions stay in the restricted evidence and publication workflow.</summary>
public sealed record ResearchContribution(Guid UnitId, string OutcomeCell);

public sealed record ResearchComputedMeasure(string Key, decimal Percentage);
