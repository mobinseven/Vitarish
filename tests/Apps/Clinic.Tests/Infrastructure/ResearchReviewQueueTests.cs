using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;
using System.Security.Claims;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Data;
using Vitarish.Clinic.Infrastructure.Research;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Tests.Infrastructure;

public sealed class ResearchReviewQueueTests
{
    private const string Practice = "fixture-practice";
    private const string Reviewer = "fixture-reviewer";
    private const string Cell = "classifiable";
    private const string DecisionReference = "fixture-approval";

    [Fact]
    public async Task QueuesOncePerEvidenceWatermarkAndKeepsTheReviewDecisionAcrossScopes()
    {
        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var worker = Actor(Practice);
        var watermark = new ResearchInventoryWatermark(Practice, 10, 10);
        var definition = new ReviewedResearchDefinition(new(Guid.NewGuid(), 1),
            new HashSet<string> { Cell }, [], 10, TimeSpan.Zero);
        var period = new ResearchReportPeriod(new(2026, 1, 1), new(2026, 4, 1));
        Guid patient = Guid.NewGuid();
        ResearchReviewCase item;
        await using (var db = new ClinicDbContext(options, worker, new HttpContextAccessor()))
        {
            var queue = new ResearchReviewQueue(db, worker);
            item = await queue.StageAsync(watermark, definition, period, patient, default);
            Assert.Equal(item.CaseId, (await queue.StageAsync(watermark, definition, period, patient, default)).CaseId);
            var next = await queue.StageAsync(watermark with { CommittedCount = 11 }, definition, period, patient, default);
            Assert.NotEqual(item.CaseId, next.CaseId);
        }

        var reviewer = new ResearchReviewer(Practice, Reviewer);
        var context = Actor(Practice, Reviewer);
        var command = new ResearchReviewDecision(Guid.NewGuid(), item.CaseId, item.Version,
            ResearchReviewChoice.Classify, ResearchReviewReason.OutcomeEstablished, Cell);
        await using (var db = new ClinicDbContext(options, context, new HttpContextAccessor()))
        {
            var queue = new ResearchReviewQueue(db, context);
            Assert.Equal(ResearchReviewOutcome.Recorded, await queue.RecordAsync(reviewer, item, command, DecisionReference, default));
        }

        await using var reopened = new ClinicDbContext(options, context, new HttpContextAccessor());
        var reopenedQueue = new ResearchReviewQueue(reopened, context);
        Assert.Equal(item.Version + 1, (await reopenedQueue.FindAsync(Practice, item.CaseId, default))!.Version);
        Assert.Equal(ResearchReviewOutcome.Recorded, await reopenedQueue.RecordAsync(reviewer, item, command, DecisionReference, default));
        Assert.Equal(ResearchReviewOutcome.Conflict, await reopenedQueue.RecordAsync(
            reviewer, item, command with { CommandId = Guid.NewGuid() }, DecisionReference, default));
        Assert.Equal(ResearchReviewOutcome.Conflict, await reopenedQueue.RecordAsync(
            reviewer, item, command with { Reason = ResearchReviewReason.EligibilityEstablished }, DecisionReference, default));
        Assert.Null(await reopenedQueue.FindAsync("other-practice", item.CaseId, default));
        Assert.Equal(DecisionReference, (await reopened.ResearchReviewDecisions.SingleAsync()).DecisionReference);
        await using var workerDb = new ClinicDbContext(options, worker, new HttpContextAccessor());
        var workerQueue = new ResearchReviewQueue(workerDb, worker);
        Assert.Null(await workerQueue.ReadResolutionAsync(item, default));
        var current = item with { Version = item.Version + 1 };
        Assert.Equal(new ResearchReviewResolution(reviewer, command, DecisionReference),
            await workerQueue.ReadResolutionAsync(current, default));
    }

    private static IRequestContext Actor(string practice, string? userId = null)
    {
        var context = new Mock<IRequestContext>();
        context.SetupGet(value => value.TenantId).Returns(practice);
        context.SetupGet(value => value.UserId).Returns(userId);
        if (userId is null)
        {
            context.SetupGet(value => value.Authority).Returns(TenantBackgroundExecutor.BackgroundAuthority);
        }
        else
        {
            context.SetupGet(value => value.User).Returns(new ClaimsPrincipal(new ClaimsIdentity("fixture")));
        }

        return context.Object;
    }
}
