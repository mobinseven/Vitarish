using Moq;
using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class ResearchInventoryBackfillTests
{
    [Theory]
    [InlineData(false, ResearchInventoryReplayStatus.Current)]
    [InlineData(true, ResearchInventoryReplayStatus.NeedsReconciliation)]
    public async Task ScanResumesFromSavedPageAndRechecksTheWatermark(
        bool lateCommit, ResearchInventoryReplayStatus expected)
    {
        var watermark = new ResearchInventoryWatermark("practice-a", 12, 2);
        var first = new Guid(1, 0, 0, new byte[8]);
        var next = new Guid(2, 0, 0, new byte[8]);
        var source = new ResearchInventorySource(ResearchSourceKind.Chart, next, next);
        var inventory = new Mock<IResearchInventory>(MockBehavior.Strict);
        inventory.Setup(port => port.ReadSourcesAsync(ResearchSourceKind.Chart, first, 2, CancellationToken.None))
            .ReturnsAsync([source]);
        inventory.Setup(port => port.CaptureAsync(CancellationToken.None))
            .ReturnsAsync(lateCommit ? watermark with { CommittedCount = 3 } : watermark);
        var initial = new ResearchBackfillCursor(watermark, ResearchSourceKind.Chart, first);
        var checkpoints = new List<ResearchBackfillCursor>();

        var status = await new ResearchInventoryBackfill(inventory.Object).ScanAsync(initial, (cursor, page, _) =>
        {
            Assert.Equal(source, Assert.Single(page));
            checkpoints.Add(cursor);
            return Task.CompletedTask;
        }, 2, CancellationToken.None);

        Assert.Equal(expected, status);
        Assert.Equal(initial with { AfterId = next }, Assert.Single(checkpoints));
    }
}
