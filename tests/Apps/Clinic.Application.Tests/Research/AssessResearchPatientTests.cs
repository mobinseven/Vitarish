using Moq;
using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class AssessResearchPatientTests
{
    private const string Recorded = "recorded";
    private static readonly ResearchReportPeriod Period = new(new(2026, 4, 1), new(2026, 7, 1));
    private static readonly ResearchInventoryWatermark Watermark = new("fixture-practice", 7, 7);
    private readonly Guid patient = Guid.NewGuid();
    private readonly Mock<IResearchDecisionProvider> decisions = new();
    private readonly Mock<IResearchDecisionAudit> audit = new();
    private readonly Mock<IResearchSourceContent> content = new();
    private readonly Mock<IResearchCaseDefinition> rules = new();

    [Fact]
    public async Task SuppliesVerifiedEvidenceToTheApprovedDefinition()
    {
        ApproveDecisions();
        var source = new ResearchInventorySource(ResearchSourceKind.Event, Guid.NewGuid(), patient);
        var note = new ResearchSourceReadResult.Content("Synthetic appointment note.");
        content.Setup(boundary => boundary.ReadVerifiedAsync(new(Watermark, source), default)).ReturnsAsync(note);
        rules.Setup(definition => definition.Assess(Period,
            It.Is<IReadOnlyList<ResearchPatientEvidence>>(evidence =>
                evidence.Count == 1 && evidence[0].Source == source && evidence[0].Content == note),
            default)).Returns(new ResearchCaseAssessment(ResearchAssessmentStatus.Classified, Recorded));

        Assert.Equal(new(ResearchAssessmentStatus.Classified, Recorded), await AssessAsync(source));
        audit.Verify(log => log.RecordAsync(It.Is<ResearchDecision>(decision =>
            decision.Scope.Operation == ResearchDecisionOperation.ProcessEvidence), default), Times.Once);
    }

    [Theory]
    [InlineData(ResearchDecisionOperation.ApproveRuleset)]
    [InlineData(ResearchDecisionOperation.ProcessEvidence)]
    [InlineData(ResearchDecisionOperation.RetrieveSource)]
    public async Task DeniedDecisionBlocksEvidenceAndClassification(ResearchDecisionOperation deniedOperation)
    {
        ApproveDecisions(deniedOperation);
        var source = new ResearchInventorySource(ResearchSourceKind.Chart, patient, patient);
        Assert.Equal(ResearchAssessmentStatus.Incomplete, (await AssessAsync(source)).Status);
        content.VerifyNoOtherCalls();
        rules.Verify(definition => definition.Assess(It.IsAny<ResearchReportPeriod>(),
            It.IsAny<IReadOnlyList<ResearchPatientEvidence>>(), default), Times.Never);
    }

    [Fact]
    public async Task FailedSourceVerificationRemainsACoverageGap()
    {
        ApproveDecisions();
        var source = new ResearchInventorySource(ResearchSourceKind.Attachment, Guid.NewGuid(), patient);
        content.Setup(boundary => boundary.ReadVerifiedAsync(new(Watermark, source), default))
            .ReturnsAsync(new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.IntegrityFailed));

        Assert.Equal(ResearchAssessmentStatus.Incomplete, (await AssessAsync(source)).Status);
        rules.Verify(definition => definition.Assess(It.IsAny<ResearchReportPeriod>(),
            It.IsAny<IReadOnlyList<ResearchPatientEvidence>>(), default), Times.Never);
    }

    private Task<ResearchCaseAssessment> AssessAsync(ResearchInventorySource source)
    {
        rules.SetupGet(definition => definition.Definition).Returns(new ReviewedResearchDefinition(
            new(Guid.NewGuid(), 1), new HashSet<string> { Recorded }, [], 10, TimeSpan.Zero));
        var reader = new ReadResearchSource(decisions.Object, audit.Object, content.Object, TimeProvider.System);
        return new AssessResearchPatient(reader, decisions.Object, audit.Object, TimeProvider.System)
            .ExecuteAsync(rules.Object, Period, Watermark, patient, [source], default);
    }

    private void ApproveDecisions(ResearchDecisionOperation? deniedOperation = null) =>
        decisions.Setup(provider => provider.ResolveAsync(It.IsAny<ResearchDecisionScope>(), default))
            .ReturnsAsync((ResearchDecisionScope scope, CancellationToken _) => new ResearchDecision(scope,
                scope.Operation == deniedOperation ? ResearchDecisionStatus.Denied : ResearchDecisionStatus.Approved,
                "fixture", "assessment-decision", null, "assessment"));
}
