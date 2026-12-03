using Moq;
using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class ResolveStagedResearchCaseTests
{
    private const string Cell = "resolved";
    private const string Original = "original-case-decision";

    [Theory]
    [InlineData(ResearchReviewChoice.Classify, ResearchDecisionStatus.Approved, false, ResearchAssessmentStatus.Classified)]
    [InlineData(ResearchReviewChoice.Exclude, ResearchDecisionStatus.Approved, false, ResearchAssessmentStatus.Excluded)]
    [InlineData(ResearchReviewChoice.Defer, ResearchDecisionStatus.Approved, false, ResearchAssessmentStatus.NeedsReview)]
    [InlineData(ResearchReviewChoice.Classify, ResearchDecisionStatus.Revoked, false, ResearchAssessmentStatus.NeedsReview)]
    [InlineData(ResearchReviewChoice.Classify, ResearchDecisionStatus.Approved, true, ResearchAssessmentStatus.NeedsReview)]
    public async Task ReusesOnlyTheOriginalCurrentResolution(
        ResearchReviewChoice choice, ResearchDecisionStatus status, bool replaced, ResearchAssessmentStatus expected)
    {
        var watermark = new ResearchInventoryWatermark("fixture-practice", 9, 8);
        var definition = new ReviewedResearchDefinition(new(Guid.NewGuid(), 1),
            new HashSet<string> { Cell }, [], 10, TimeSpan.Zero);
        var period = new ResearchReportPeriod(new(2026, 1, 1), new(2026, 4, 1));
        var patient = Guid.NewGuid();
        var item = new ResearchReviewCase(Guid.NewGuid(), patient, definition.Identity,
            period, watermark, 1, definition.OutcomeCells);
        var reviewer = new ResearchReviewer(watermark.PracticeId, "fixture-reviewer");
        var command = new ResearchReviewDecision(Guid.NewGuid(), item.CaseId, 0, choice,
            ResearchReviewReason.OutcomeEstablished, choice == ResearchReviewChoice.Classify ? Cell : null);

        var staging = new Mock<IResearchReviewStaging>();
        staging.Setup(store => store.StageAsync(watermark, definition, period, patient, default)).ReturnsAsync(item);
        staging.Setup(store => store.ReadResolutionAsync(item, default))
            .ReturnsAsync(new ResearchReviewResolution(reviewer, command, Original));

        var scope = AdjudicateResearchCase.DecisionScope(reviewer, item, command);
        var approval = new ResearchDecision(scope, status, "fixture", replaced ? "replacement" : Original, null, null);
        var decisions = new Mock<IResearchDecisionProvider>();
        decisions.Setup(value => value.ResolveAsync(scope, default)).ReturnsAsync(approval);
        var audit = new Mock<IResearchDecisionAudit>();
        var resolve = new ResolveStagedResearchCase(staging.Object, decisions.Object, audit.Object, TimeProvider.System);

        var result = await resolve.ExecuteAsync(watermark, definition, period, patient, default);

        Assert.Equal(expected, result.Status);
        Assert.Equal(expected == ResearchAssessmentStatus.Classified ? Cell : null, result.OutcomeCell);
        audit.Verify(writer => writer.RecordAsync(approval, default), Times.Once);
    }
}
