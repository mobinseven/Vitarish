using Moq;
using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class ReadResearchSourceTests
{
    private static readonly Guid PatientId = Guid.Parse("84d49f73-97c4-4e9a-9f54-24b84dfbe34a");
    private static readonly ResearchSourceRevision Revision = new(
        new("practice-a", 9, 3), new(ResearchSourceKind.Chart, PatientId, PatientId));
    private static readonly ResearchDecisionScope Scope = Revision.RetrievalScope();
    private static readonly ResearchDecision Approval = new(
        Scope, ResearchDecisionStatus.Approved, "fixture", "decision-a", null, "approved-read");

    private readonly Mock<IResearchDecisionProvider> decisions = new(MockBehavior.Strict);
    private readonly Mock<IResearchDecisionAudit> audit = new(MockBehavior.Strict);
    private readonly Mock<IResearchSourceContent> content = new(MockBehavior.Strict);

    [Theory]
    [InlineData(ResearchDecisionStatus.Pending, ResearchSourceReadStatus.DecisionRequired)]
    [InlineData(ResearchDecisionStatus.Denied, ResearchSourceReadStatus.DecisionRequired)]
    [InlineData(ResearchDecisionStatus.Revoked, ResearchSourceReadStatus.DecisionRequired)]
    [InlineData(ResearchDecisionStatus.Unavailable, ResearchSourceReadStatus.Unavailable)]
    public async Task ADecisionResolvedAfterDiscoveryCanBlockTheContentRead(
        ResearchDecisionStatus status, ResearchSourceReadStatus expected)
    {
        ResearchDecision current = Approval with { Status = status };
        decisions.Setup(provider => provider.ResolveAsync(Scope, CancellationToken.None)).ReturnsAsync(current);
        audit.Setup(log => log.RecordAsync(current, CancellationToken.None)).Returns(Task.CompletedTask);

        var result = await CreateReader().ExecuteAsync(Revision, CancellationToken.None);

        Assert.Equal(new ResearchSourceReadResult.Blocked(expected), result);
        audit.Verify(log => log.RecordAsync(current, CancellationToken.None), Times.Once);
        content.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MismatchedDecisionCannotReachTheSource()
    {
        var mismatched = Approval with { Scope = Scope with { Revision = "revision-2" } };
        decisions.Setup(provider => provider.ResolveAsync(Scope, CancellationToken.None)).ReturnsAsync(mismatched);

        var result = await CreateReader().ExecuteAsync(Revision, CancellationToken.None);

        Assert.Equal(new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Unavailable), result);
        audit.VerifyNoOtherCalls();
        content.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AuditFailureHaltsAnOtherwiseApprovedRead()
    {
        decisions.Setup(provider => provider.ResolveAsync(Scope, CancellationToken.None)).ReturnsAsync(Approval);
        audit.Setup(log => log.RecordAsync(Approval, CancellationToken.None)).ThrowsAsync(new InvalidOperationException());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateReader().ExecuteAsync(Revision, CancellationToken.None));

        content.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ApprovalCannotOverrideTheSourceIntegrityCheck()
    {
        var order = new MockSequence();
        decisions.InSequence(order).Setup(provider => provider.ResolveAsync(Scope, CancellationToken.None))
            .ReturnsAsync(Approval);
        audit.InSequence(order).Setup(log => log.RecordAsync(Approval, CancellationToken.None))
            .Returns(Task.CompletedTask);
        var rejected = new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.IntegrityFailed);
        content.InSequence(order).Setup(source => source.ReadVerifiedAsync(Revision, CancellationToken.None))
            .ReturnsAsync(rejected);

        Assert.Equal(rejected, await CreateReader().ExecuteAsync(Revision, CancellationToken.None));
    }

    private ReadResearchSource CreateReader() =>
        new(decisions.Object, audit.Object, content.Object, TimeProvider.System);
}
