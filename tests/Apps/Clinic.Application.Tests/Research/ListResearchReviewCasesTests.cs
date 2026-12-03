using Moq;
using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class ListResearchReviewCasesTests
{
    [Fact]
    public async Task ListsOnlyCasesWithCurrentEvidenceAndPatientAccess()
    {
        var reviewer = new ResearchReviewer("fixture-practice", "fixture-reviewer");
        var watermark = new ResearchInventoryWatermark(reviewer.PracticeId, 20, 19);
        var definition = new ResearchDefinitionVersion(Guid.NewGuid(), 1);
        var period = new ResearchReportPeriod(new(2026, 1, 1), new(2026, 4, 1));
        var allowed = new ResearchReviewCase(Guid.NewGuid(), Guid.NewGuid(), definition, period, watermark, 0,
            new HashSet<string>());
        var denied = allowed with { CaseId = Guid.NewGuid(), PatientId = Guid.NewGuid() };
        var stale = allowed with { CaseId = Guid.NewGuid(), SourceWatermark = watermark with { CommittedCount = 18 } };

        var access = new Mock<IResearchReviewAccess>();
        access.Setup(port => port.GetReviewerAsync(default)).ReturnsAsync(reviewer);
        access.Setup(port => port.GetCurrentWatermarkAsync(reviewer, default)).ReturnsAsync(watermark);
        access.Setup(port => port.MayOpenPatientAsync(reviewer, allowed.PatientId, default)).ReturnsAsync(true);
        access.Setup(port => port.IsCurrentAsync(watermark, default)).ReturnsAsync(true);
        var queue = new Mock<IResearchReviewQueue>();
        queue.Setup(store => store.ListOpenAsync(watermark, null, It.IsAny<int>(), default))
            .ReturnsAsync([allowed, denied, stale]);
        var read = new ListResearchReviewCases(access.Object, queue.Object);

        var page = await read.ExecuteAsync(null, default);
        Assert.Equal(allowed, Assert.Single(page!.Cases));
        Assert.Null(page.NextAfter);

        access.Setup(port => port.IsCurrentAsync(watermark, default)).ReturnsAsync(false);
        Assert.Null(await read.ExecuteAsync(null, default));
    }
}
