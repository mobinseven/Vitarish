using Moq;
using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class ResearchInventoryReplayTests
{
    private static readonly ResearchInventoryWatermark Watermark = new("practice-a", 14, 3);
    private readonly Mock<IResearchInventory> inventory = new(MockBehavior.Strict);

    [Fact]
    public async Task ReplaysHundredThousandChangesInBoundedPages()
    {
        const int changeCount = 100_000;
        const int pageSize = 512;
        var through = new ResearchInventoryWatermark(Watermark.PracticeId, changeCount, changeCount);
        inventory.Setup(source => source.ReadChangesAsync(through, It.IsAny<long>(), pageSize, CancellationToken.None))
            .ReturnsAsync((ResearchInventoryWatermark _, long after, int take, CancellationToken _) =>
                Enumerable.Range((int)after + 1, Math.Min(take, changeCount - (int)after))
                    .Select(sequence => new ResearchInventoryChange(sequence, ResearchSourceKind.Chart,
                        new Guid(sequence, 0, 0, new byte[8]), false)).ToArray());
        inventory.Setup(source => source.CaptureAsync(CancellationToken.None)).ReturnsAsync(through);
        var replay = new ResearchInventoryReplay(inventory.Object);
        long written = 0;
        var status = await replay.ReplayAsync(new(through, 0, 0), (cursor, changes, _) =>
        {
            Assert.InRange(changes.Count, 1, pageSize);
            Assert.Equal(written + 1, changes[0].Sequence);
            written += changes.Count;
            Assert.Equal(written, cursor.SeenCount);
            return Task.CompletedTask;
        }, pageSize, CancellationToken.None);

        Assert.Equal(ResearchInventoryReplayStatus.Current, status);
        Assert.Equal(changeCount, written);
    }

    [Fact]
    public async Task ResumeCommitsRemainingPageWithItsCheckpoint()
    {
        var change = new ResearchInventoryChange(14, ResearchSourceKind.Attachment, Guid.NewGuid(), true);
        inventory.Setup(source => source.ReadChangesAsync(Watermark, 11, 10, CancellationToken.None))
            .ReturnsAsync([change]);
        inventory.Setup(source => source.CaptureAsync(CancellationToken.None)).ReturnsAsync(Watermark);
        var replay = new ResearchInventoryReplay(inventory.Object);
        var saved = new List<ResearchInventoryCursor>();

        var status = await replay.ReplayAsync(new(Watermark, 11, 2), (cursor, page, _) =>
        {
            Assert.Equal(change, Assert.Single(page));
            saved.Add(cursor);
            return Task.CompletedTask;
        }, 10, CancellationToken.None);

        Assert.Equal(ResearchInventoryReplayStatus.Current, status);
        Assert.Equal(new ResearchInventoryCursor(Watermark, 14, 3), Assert.Single(saved));
    }

    [Fact]
    public async Task MissingLowerSequenceCannotBeHiddenByAValidHighWatermark()
    {
        var change = new ResearchInventoryChange(14, ResearchSourceKind.Chart, Guid.NewGuid(), false);
        inventory.Setup(source => source.ReadChangesAsync(Watermark, 11, 10, CancellationToken.None))
            .ReturnsAsync([change]);
        var replay = new ResearchInventoryReplay(inventory.Object);

        var status = await replay.ReplayAsync(new(Watermark, 11, 1), (_, _, _) => Task.CompletedTask, 10,
            CancellationToken.None);

        Assert.Equal(ResearchInventoryReplayStatus.NeedsReconciliation, status);
    }

    [Fact]
    public async Task ACommitBehindTheCursorInvalidatesTheCaptureEvenWhenTheHighSequenceMatches()
    {
        inventory.Setup(source => source.CaptureAsync(CancellationToken.None))
            .ReturnsAsync(Watermark with { CommittedCount = 4 });
        var replay = new ResearchInventoryReplay(inventory.Object);

        var status = await replay.ReplayAsync(new(Watermark, 14, 3), (_, _, _) => throw new InvalidOperationException(),
            10, CancellationToken.None);

        Assert.Equal(ResearchInventoryReplayStatus.NeedsReconciliation, status);
    }
}
