using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class ResearchDecisionTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly ResearchDecisionScope Scope = new(
        "practice-a", ResearchDecisionOperation.RetrieveSource, "source-a", "revision-1");
    private static readonly ResearchDecision Approved = new(
        Scope, ResearchDecisionStatus.Approved, "fixture", "decision-a", Now.AddMinutes(1), "happy-path");

    [Fact]
    public void ApprovalMatchesOnlyTheExactOperationAndRevision()
    {
        Assert.True(Approved.Allows(Scope, Now));
        Assert.False(Approved.Allows(Scope with { PracticeId = "practice-b" }, Now));
        Assert.False(Approved.Allows(Scope with { SubjectId = "source-b" }, Now));
        Assert.False(Approved.Allows(Scope with { Revision = "revision-2" }, Now));
        Assert.False(Approved.Allows(Scope with { Operation = ResearchDecisionOperation.ProcessEvidence }, Now));
    }

    [Theory]
    [InlineData(ResearchDecisionStatus.Pending)]
    [InlineData(ResearchDecisionStatus.Denied)]
    [InlineData(ResearchDecisionStatus.Revoked)]
    [InlineData(ResearchDecisionStatus.Unavailable)]
    public void NonApprovalsNeverAuthorizeEvidenceAccess(ResearchDecisionStatus status) =>
        Assert.False((Approved with { Status = status }).Allows(Scope, Now));

    [Fact]
    public void ExpiryAndMissingAuditReferenceFailClosed()
    {
        Assert.False(Approved.Allows(Scope, Now.AddMinutes(1)));
        Assert.False((Approved with { CorrelationReference = "" }).Allows(Scope, Now));
    }
}
