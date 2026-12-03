namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class ResearchPublicationRow
{
    public required string PracticeId { get; init; }
    public Guid RevisionId { get; init; }
    public long Sequence { get; init; }
    public Guid DefinitionId { get; init; }
    public int DefinitionVersion { get; init; }
    public DateOnly PeriodStart { get; init; }
    public DateOnly PeriodEndExclusive { get; init; }
    public DateTimeOffset SourceCutoff { get; init; }
    public long HighestSourceSequence { get; init; }
    public long CommittedSourceChanges { get; init; }
    public required string DecisionReference { get; init; }
    public string? ReviewApprovalsJson { get; init; }
    public List<ResearchPublicationContributionRow> Contributions { get; init; } = [];
    public List<ResearchPublicationMeasureRow> Measures { get; init; } = [];
}

internal sealed class ResearchPublicationContributionRow
{
    public required string PracticeId { get; init; }
    public Guid RevisionId { get; init; }
    public Guid UnitId { get; init; }
    public required string OutcomeCell { get; init; }
}

internal sealed class ResearchPublicationMeasureRow
{
    public required string PracticeId { get; init; }
    public Guid RevisionId { get; init; }
    public int Position { get; init; }
    public required string MeasureKey { get; init; }
    public decimal Percentage { get; init; }
}
