namespace Vitarish.Clinic.Application.Research;

/// <summary>Stages a practice inventory for an existing worker generation.</summary>
public sealed class StageResearchInventory(
    IResearchInventory inventory,
    IResearchBackfillStore checkpoints,
    ResearchInventoryBackfill scanner)
{
    private const int PageSize = 500;

    public async Task<ResearchInventoryReplayStatus> ExecuteAsync(
        Guid generationId, ResearchInventoryWatermark watermark, CancellationToken cancellationToken)
    {
        if (watermark != await inventory.CaptureAsync(cancellationToken))
        {
            return ResearchInventoryReplayStatus.NeedsReconciliation;
        }

        foreach (ResearchSourceKind kind in Enum.GetValues<ResearchSourceKind>())
        {
            var initial = new ResearchBackfillCursor(watermark, kind, null);
            ResearchBackfillCheckpoint checkpoint =
                await checkpoints.LoadAsync(generationId, kind, cancellationToken)
                ?? await checkpoints.StartAsync(generationId, initial, cancellationToken);

            if (checkpoint.Cursor.Watermark != watermark)
            {
                return ResearchInventoryReplayStatus.NeedsReconciliation;
            }

            var status = await scanner.ScanAsync(checkpoint.Cursor, async (next, page, token) =>
            {
                checkpoint = await checkpoints.CommitPageAsync(checkpoint, next, page, token);
            }, PageSize, cancellationToken);

            if (status != ResearchInventoryReplayStatus.Current)
            {
                return status;
            }
        }

        return ResearchInventoryReplayStatus.Current;
    }
}
