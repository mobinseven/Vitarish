namespace Vitarish.Clinic.Application.Research;

public sealed record ResearchInventoryWatermark(string PracticeId, long HighestSequence, long CommittedCount);

public enum ResearchSourceKind
{
    Chart,
    Procedure,
    Event,
    Attachment
}

public sealed record ResearchInventorySource(ResearchSourceKind Kind, Guid Id, Guid PatientId);
public sealed record ResearchInventoryChange(long Sequence, ResearchSourceKind Kind, Guid Id, bool Removed);

public interface IResearchInventory
{
    Task<ResearchInventoryWatermark> CaptureAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ResearchInventorySource>> ReadSourcesAsync(
        ResearchSourceKind kind, Guid? afterId, int pageSize, CancellationToken cancellationToken);

    Task<IReadOnlyList<ResearchInventoryChange>> ReadChangesAsync(
        ResearchInventoryWatermark through, long afterSequence, int pageSize, CancellationToken cancellationToken);
}

public enum ResearchInventoryReplayStatus
{
    Current,
    NeedsReconciliation
}

public sealed record ResearchInventoryCursor(ResearchInventoryWatermark Watermark, long Sequence, long SeenCount);

/// <summary>
/// Checks a finite journal replay before a worker can adopt its captured watermark.
/// Page commits must update staged evidence and the cursor atomically. Effects must be
/// idempotent by practice and sequence, and must remain unavailable until replay is current.
/// </summary>
public sealed class ResearchInventoryReplay(IResearchInventory inventory)
{
    public async Task<ResearchInventoryReplayStatus> ReplayAsync(
        ResearchInventoryCursor cursor,
        Func<ResearchInventoryCursor, IReadOnlyList<ResearchInventoryChange>, CancellationToken, Task> commitPage,
        int pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cursor.Sequence);
        ArgumentOutOfRangeException.ThrowIfNegative(cursor.SeenCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cursor.Sequence, cursor.Watermark.HighestSequence);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cursor.SeenCount, cursor.Watermark.CommittedCount);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        while (cursor.Sequence < cursor.Watermark.HighestSequence)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ResearchInventoryChange> changes = await inventory.ReadChangesAsync(
                cursor.Watermark, cursor.Sequence, pageSize, cancellationToken);

            if (changes.Count == 0 || changes.Count > pageSize)
            {
                return ResearchInventoryReplayStatus.NeedsReconciliation;
            }

            long previous = cursor.Sequence;
            foreach (ResearchInventoryChange change in changes)
            {
                if (change.Sequence <= previous || change.Sequence > cursor.Watermark.HighestSequence)
                {
                    return ResearchInventoryReplayStatus.NeedsReconciliation;
                }

                previous = change.Sequence;
            }

            long seen = checked(cursor.SeenCount + changes.Count);
            if (seen > cursor.Watermark.CommittedCount)
            {
                return ResearchInventoryReplayStatus.NeedsReconciliation;
            }

            cursor = cursor with { Sequence = previous, SeenCount = seen };
            await commitPage(cursor, changes, cancellationToken);
        }

        // A transaction can commit a lower sequence after a higher one was already read.
        return cursor.SeenCount == cursor.Watermark.CommittedCount &&
            cursor.Watermark == await inventory.CaptureAsync(cancellationToken)
            ? ResearchInventoryReplayStatus.Current
            : ResearchInventoryReplayStatus.NeedsReconciliation;
    }
}
