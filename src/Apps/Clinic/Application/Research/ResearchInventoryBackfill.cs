namespace Vitarish.Clinic.Application.Research;

public sealed record ResearchBackfillCursor(
    ResearchInventoryWatermark Watermark, ResearchSourceKind Kind, Guid? AfterId);

/// <summary>
/// Scans one source kind from a checkpoint. The caller stages each page and advances its
/// checkpoint atomically. The watermark can only be adopted after all kinds and journal replay reconcile.
/// </summary>
public sealed class ResearchInventoryBackfill(IResearchInventory inventory)
{
    public async Task<ResearchInventoryReplayStatus> ScanAsync(
        ResearchBackfillCursor cursor,
        Func<ResearchBackfillCursor, IReadOnlyList<ResearchInventorySource>, CancellationToken, Task> commitPage,
        int pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        if (cursor.AfterId == Guid.Empty)
        {
            throw new ArgumentOutOfRangeException(nameof(cursor));
        }
        if (!Enum.IsDefined(cursor.Kind))
        {
            throw new ArgumentOutOfRangeException(nameof(cursor));
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ResearchInventorySource> sources = await inventory.ReadSourcesAsync(
                cursor.Kind, cursor.AfterId, pageSize, cancellationToken);
            if (sources.Count > pageSize)
            {
                return ResearchInventoryReplayStatus.NeedsReconciliation;
            }

            Guid previous = cursor.AfterId ?? Guid.Empty;
            foreach (ResearchInventorySource source in sources)
            {
                if (source.Kind != cursor.Kind || source.Id.CompareTo(previous) <= 0 || source.PatientId == Guid.Empty)
                {
                    return ResearchInventoryReplayStatus.NeedsReconciliation;
                }

                previous = source.Id;
            }

            if (sources.Count != 0)
            {
                cursor = cursor with { AfterId = previous };
                await commitPage(cursor, sources, cancellationToken);
            }

            if (sources.Count < pageSize)
            {
                return cursor.Watermark == await inventory.CaptureAsync(cancellationToken)
                    ? ResearchInventoryReplayStatus.Current
                    : ResearchInventoryReplayStatus.NeedsReconciliation;
            }
        }
    }
}
