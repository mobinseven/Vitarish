using Moq;
using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class AdjudicateResearchCaseTests
{
    private const string Observed = "observed";
    private static readonly ResearchReviewer Reviewer = new("fixture-practice", "fixture-reviewer");
    private static readonly ResearchReviewCase Item = new(
        Guid.NewGuid(), Guid.NewGuid(), new(Guid.NewGuid(), 1),
        new(new(2026, 1, 1), new(2026, 4, 1)), new(Reviewer.PracticeId, 9, 9), 2, new HashSet<string> { Observed });
    private static readonly ResearchReviewDecision Command = new(
        Guid.NewGuid(), Item.CaseId, Item.Version, ResearchReviewChoice.Classify, ResearchReviewReason.OutcomeEstablished, Observed);
    private readonly Mock<IResearchReviewAccess> access = new();
    private readonly Mock<IResearchReviewQueue> queue = new();
    private readonly Mock<IResearchDecisionProvider> decisions = new();
    private readonly Mock<IResearchDecisionAudit> audit = new();

    [Fact]
    public async Task RecordsTheExactDecisionAndPreservesTheConcurrencyOutcome()
    {
        ArrangeAccess();
        var scope = AdjudicateResearchCase.DecisionScope(Reviewer, Item, Command);
        var approval = Approval(scope, ResearchDecisionStatus.Approved);
        decisions.Setup(provider => provider.ResolveAsync(scope, default)).ReturnsAsync(approval);
        queue.Setup(store => store.RecordAsync(Reviewer, Item, Command, approval.CorrelationReference, default))
            .ReturnsAsync(ResearchReviewOutcome.Conflict);

        Assert.Equal(ResearchReviewOutcome.Conflict, await ExecuteAsync());
        audit.Verify(writer => writer.RecordAsync(approval, default), Times.Once);
        queue.Verify(store => store.RecordAsync(Reviewer, Item, Command, approval.CorrelationReference, default), Times.Once);
    }

    [Fact]
    public async Task RecordAccessFailureDoesNotConsultTheDecisionProvider()
    {
        ArrangeAccess();
        access.Setup(value => value.MayOpenPatientAsync(Reviewer, Item.PatientId, default)).ReturnsAsync(false);
        Assert.Equal(ResearchReviewOutcome.Unavailable, await ExecuteAsync());
        decisions.VerifyNoOtherCalls();
        VerifyNoWrite();
    }

    [Fact]
    public async Task SupersededEvidenceCannotBeAdjudicated()
    {
        ArrangeAccess();
        var scope = AdjudicateResearchCase.DecisionScope(Reviewer, Item, Command);
        decisions.Setup(provider => provider.ResolveAsync(scope, default))
            .ReturnsAsync(Approval(scope, ResearchDecisionStatus.Approved));
        access.SetupSequence(value => value.IsCurrentAsync(Item.SourceWatermark, default))
            .ReturnsAsync(true).ReturnsAsync(false);

        Assert.Equal(ResearchReviewOutcome.Conflict, await ExecuteAsync());
        VerifyNoWrite();
    }

    [Theory]
    [InlineData(ResearchDecisionStatus.Denied)]
    [InlineData(ResearchDecisionStatus.Revoked)]
    public async Task DeclinedDecisionCannotWrite(ResearchDecisionStatus status)
    {
        ArrangeAccess();
        var scope = AdjudicateResearchCase.DecisionScope(Reviewer, Item, Command);
        decisions.Setup(provider => provider.ResolveAsync(scope, default)).ReturnsAsync(Approval(scope, status));

        Assert.Equal(ResearchReviewOutcome.DecisionRequired, await ExecuteAsync());
        VerifyNoWrite();
    }

    private Task<ResearchReviewOutcome> ExecuteAsync() =>
        new AdjudicateResearchCase(access.Object, queue.Object, decisions.Object, audit.Object, TimeProvider.System)
            .ExecuteAsync(Command, default);

    private void ArrangeAccess()
    {
        access.Setup(value => value.GetReviewerAsync(default)).ReturnsAsync(Reviewer);
        access.Setup(value => value.MayOpenPatientAsync(Reviewer, Item.PatientId, default)).ReturnsAsync(true);
        access.Setup(value => value.IsCurrentAsync(Item.SourceWatermark, default)).ReturnsAsync(true);
        queue.Setup(store => store.FindAsync(Reviewer.PracticeId, Item.CaseId, default)).ReturnsAsync(Item);
    }

    private void VerifyNoWrite() => queue.Verify(store => store.RecordAsync(
        It.IsAny<ResearchReviewer>(), It.IsAny<ResearchReviewCase>(), It.IsAny<ResearchReviewDecision>(),
        It.IsAny<string>(), default), Times.Never);

    private static ResearchDecision Approval(ResearchDecisionScope scope, ResearchDecisionStatus status) =>
        new(scope, status, "fixture", "case-decision", null, "adjudication");
}
