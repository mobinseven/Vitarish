using Moq;
using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class ResearchInventoryReplayTests
{
    private static readonly ResearchInventoryWatermark Watermark = new("practice-a", 14, 3);
    private readonly Mock<IResearchInventory> inventory = new(MockBehavior.Strict);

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
