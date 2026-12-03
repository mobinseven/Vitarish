using Moq;
using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class SearchResearchCaseEvidenceTests
{
    [Theory]
    [InlineData(true, true, true, true, true)]
    [InlineData(false, true, true, true, true)]
    [InlineData(true, false, true, true, true)]
    [InlineData(true, true, false, true, true)]
    [InlineData(true, true, true, false, true)]
    [InlineData(true, true, true, true, false)]
    public async Task ReturnsLocationsOnlyWhenCaseAccessAndCutoffRemainCurrent(
        bool samePractice, bool canOpen, bool isCurrent, bool accessRemains, bool cutoffRemains)
    {
        var reviewer = new ResearchReviewer("practice", "reviewer");
        var watermark = new ResearchInventoryWatermark(samePractice ? reviewer.PracticeId : "other-practice", 5, 5);
        var item = new ResearchReviewCase(Guid.NewGuid(), Guid.NewGuid(), new(Guid.NewGuid(), 1),
            new(new(2026, 1, 1), new(2026, 4, 1)), watermark, 1, new HashSet<string>());
        const string query = "follow up";
        ResearchEvidenceLocation[] locations = [new(ResearchSourceKind.Chart, item.PatientId, 0)];
        var access = new Mock<IResearchReviewAccess>(MockBehavior.Strict);
        access.Setup(x => x.GetReviewerAsync(default)).ReturnsAsync(reviewer);
        access.SetupSequence(x => x.MayOpenPatientAsync(reviewer, item.PatientId, default))
            .ReturnsAsync(canOpen).ReturnsAsync(accessRemains);
        access.SetupSequence(x => x.IsCurrentAsync(watermark, default))
            .ReturnsAsync(isCurrent).ReturnsAsync(cutoffRemains);
        var queue = new Mock<IResearchReviewQueue>(MockBehavior.Strict);
        queue.Setup(x => x.FindAsync(reviewer.PracticeId, item.CaseId, default)).ReturnsAsync(item);
        var index = new Mock<IResearchEvidenceIndex>(MockBehavior.Strict);
        index.Setup(x => x.FindAsync(item, query, default)).ReturnsAsync(locations);

        var result = await new SearchResearchCaseEvidence(access.Object, queue.Object, index.Object)
            .ExecuteAsync(item.CaseId, query, default);

        bool maySearch = samePractice && canOpen && isCurrent;
        index.Verify(x => x.FindAsync(item, query, default), maySearch ? Times.Once() : Times.Never());
        if (maySearch && accessRemains && cutoffRemains)
        {
            Assert.Equal(locations, result);
        }
        else
        {
            Assert.Null(result);
        }
    }
}
