using Vitarish.Clinic.Application.Research;

namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class ResearchBackfillCheckpointRow
{
    public required string PracticeId { get; init; }
    public required Guid GenerationId { get; init; }
    public required ResearchSourceKind Kind { get; init; }
    public required long HighestSequence { get; init; }
    public required long CommittedCount { get; init; }
    public Guid? AfterId { get; set; }
    public long Version { get; set; }

    public ResearchBackfillCheckpoint ToCheckpoint() => new(
        GenerationId, new(new(PracticeId, HighestSequence, CommittedCount), Kind, AfterId), Version);
}

internal sealed class ResearchBackfillSourceRow
{
    public required string PracticeId { get; init; }
    public required Guid GenerationId { get; init; }
    public required ResearchSourceKind Kind { get; init; }
    public required Guid SourceId { get; init; }
    public required Guid PatientId { get; init; }
}
