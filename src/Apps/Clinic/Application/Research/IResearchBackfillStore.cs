namespace Vitarish.Clinic.Application.Research;

public sealed record ResearchBackfillCheckpoint(Guid GenerationId, ResearchBackfillCursor Cursor, long Version);

public interface IResearchBackfillStore
{
    Task<ResearchBackfillCheckpoint?> LoadAsync(
        Guid generationId, ResearchSourceKind kind, CancellationToken cancellationToken);

    Task<ResearchBackfillCheckpoint> StartAsync(
        Guid generationId, ResearchBackfillCursor initial, CancellationToken cancellationToken);

    Task<IReadOnlyList<ResearchInventorySource>> ReadPageAsync(
        Guid generationId, ResearchSourceKind kind, Guid? afterId, int pageSize, CancellationToken cancellationToken);

    Task<IReadOnlyList<ResearchInventorySource>> ReadPatientSourcesAsync(
        Guid generationId, IReadOnlyCollection<Guid> patientIds, CancellationToken cancellationToken);

    /// <summary>Stores source references and advances the checkpoint in one transaction.</summary>
    Task<ResearchBackfillCheckpoint> CommitPageAsync(
        ResearchBackfillCheckpoint previous,
        ResearchBackfillCursor next,
        IReadOnlyList<ResearchInventorySource> page,
        CancellationToken cancellationToken);
}
