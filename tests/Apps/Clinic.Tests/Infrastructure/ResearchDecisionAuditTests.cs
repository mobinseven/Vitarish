using Microsoft.Extensions.Time.Testing;
using Moq;
using Vitarish.Audit.Application;
using Vitarish.Audit.Domain;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Research;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Tests.Infrastructure;

public sealed class ResearchDecisionAuditTests
{
    private const string PracticeId = "practice-a";
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly ResearchDecisionScope Scope = new(
        PracticeId, ResearchDecisionOperation.RetrieveSource, "restricted chart subject", "revision-1");

    [Fact]
    public async Task ApprovedFixtureDecisionRecordsScopedProvenanceWithoutSourceIdentity()
    {
        var writer = new Mock<ISecurityAuditWriter>(MockBehavior.Strict);
        var entries = new List<SecurityAuditEvent>();
        writer.Setup(audit => audit.WriteAsync(It.IsAny<SecurityAuditEvent>(), CancellationToken.None))
            .Callback<SecurityAuditEvent, CancellationToken>((entry, _) => entries.Add(entry))
            .ReturnsAsync(SecurityAuditWriteResult.Recorded);
        var audit = new ResearchDecisionAudit(writer.Object, Worker(PracticeId), new FakeTimeProvider(Now));
        var decision = new ResearchDecision(Scope, ResearchDecisionStatus.Approved,
            "fixture-provider", "tracked-decision", Now.AddMinutes(1), "approved");

        await audit.RecordAsync(decision, CancellationToken.None);
        await audit.RecordAsync(decision, CancellationToken.None);

        var first = entries[0];
        Assert.Equal(entries[1].IdempotencyKey, first.IdempotencyKey);
        Assert.Equal(PracticeId, first.TenantId);
        Assert.Equal(decision.CorrelationReference, first.CorrelationId);
        Assert.Equal(SecurityAuditOutcome.Succeeded, first.Outcome);
        Assert.True(SecurityAuditEventCatalog.IsCatalogued(first));
        Assert.Equal(SecurityAuditEvent.MaximumResourceNameHashLength, first.ResourceNameHash?.Length);
        Assert.Null(first.ResourceName);
        Assert.Null(first.SubjectId);
        Assert.Contains(decision.SyntheticScenario!, first.RedactedReason);
        Assert.DoesNotContain(Scope.SubjectId, first.IdempotencyKey);
    }

    [Fact]
    public async Task RejectsForeignScopeBeforeWriting()
    {
        var writer = new Mock<ISecurityAuditWriter>(MockBehavior.Strict);
        var audit = new ResearchDecisionAudit(writer.Object, Worker("practice-b"), new FakeTimeProvider(Now));
        var decision = new ResearchDecision(Scope, ResearchDecisionStatus.Approved,
            "fixture-provider", "tracked-decision", null, "approved");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => audit.RecordAsync(decision, CancellationToken.None));

        writer.VerifyNoOtherCalls();
    }

    private static IRequestContext Worker(string practice) => Mock.Of<IRequestContext>(context =>
        context.Authority == TenantBackgroundExecutor.BackgroundAuthority &&
        context.TenantId == practice && context.RequestId == "fixture-run");
}
