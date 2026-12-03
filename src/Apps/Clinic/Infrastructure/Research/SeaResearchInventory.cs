using Vitarish.Clinic.Application.Research;
using Vitarish.Sea.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

public sealed class SeaResearchInventory(ISeaSourceInventory sea) : IResearchInventory
{
    public async Task<ResearchInventoryWatermark> CaptureAsync(CancellationToken cancellationToken)
    {
        SeaSourceJournalWatermark state = await sea.ReadWatermarkAsync(cancellationToken);
        return new(state.TenantId, state.HighestSequence, state.CommittedCount);
    }

    public async Task<IReadOnlyList<ResearchInventorySource>> ReadSourcesAsync(
        ResearchSourceKind kind, Guid? afterId, int pageSize, CancellationToken cancellationToken)
    {
        SeaSourceKind sourceKind = kind switch
        {
            ResearchSourceKind.Chart => SeaSourceKind.Project,
            ResearchSourceKind.Procedure => SeaSourceKind.Procedure,
            ResearchSourceKind.Event => SeaSourceKind.Event,
            ResearchSourceKind.Attachment => SeaSourceKind.Attachment,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        IReadOnlyList<SeaSourceLocator> sources = await sea.ReadSourcesAsync(sourceKind, afterId, pageSize, cancellationToken);
        return sources.Select(source => new ResearchInventorySource(ToClinicKind(source.Kind), source.Id, source.ProjectId))
            .ToArray();
    }

    public async Task<IReadOnlyList<ResearchInventoryChange>> ReadChangesAsync(
        ResearchInventoryWatermark through, long afterSequence, int pageSize, CancellationToken cancellationToken)
    {
        var watermark = new SeaSourceJournalWatermark(through.PracticeId, through.HighestSequence, through.CommittedCount);
        IReadOnlyList<SeaSourceJournalEntry> changes = await sea.ReadChangesAsync(
            afterSequence, watermark, pageSize, cancellationToken);
        return changes.Select(change => new ResearchInventoryChange(
            change.Sequence, ToClinicKind(change.Kind), change.SourceId, change.Removed)).ToArray();
    }

    private static ResearchSourceKind ToClinicKind(SeaSourceKind kind) => kind switch
    {
        SeaSourceKind.Project => ResearchSourceKind.Chart,
        SeaSourceKind.Procedure => ResearchSourceKind.Procedure,
        SeaSourceKind.Event => ResearchSourceKind.Event,
        SeaSourceKind.Attachment or SeaSourceKind.AttachmentIntegrity => ResearchSourceKind.Attachment,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
