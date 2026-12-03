using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Data;
using Vitarish.Clinic.Infrastructure.Research;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Tests.Infrastructure;

public sealed class ResearchPublicationLedgerTests
{
    private const string Practice = "practice-a";
    private const string Cell = "fixture-cell";
    private const string MeasureKey = "fixture-measure";

    [Fact]
    public async Task ConcurrentReadersKeepPublishedCitationsWithinTheirPractice()
    {
        const int requestCount = 10;
        const string otherPractice = "practice-b";
        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var candidate = Candidate();
        var writer = Actor(Practice);
        await using (var db = new ClinicDbContext(options, writer, new HttpContextAccessor()))
        {
            Assert.True(await new ResearchPublicationLedger(db, writer).TryPublishAsync(
                candidate, 0, [new(MeasureKey, 100m)], Decision(candidate), default));
        }

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(0, requestCount).Select(async index =>
        {
            bool authorized = index % 2 == 0;
            string practice = authorized ? Practice : otherPractice;
            var context = new Mock<IRequestContext>();
            context.SetupGet(x => x.TenantId).Returns(practice);
            context.SetupGet(x => x.UserId).Returns(Guid.NewGuid().ToString());
            var identity = new System.Security.Claims.ClaimsIdentity("fixture");
            context.SetupGet(x => x.User).Returns(new System.Security.Claims.ClaimsPrincipal(identity));
            var access = new Mock<IResearchPublicationReadAccess>();
            access.Setup(x => x.GetAuthorizedPracticeAsync(default)).ReturnsAsync(practice);
            access.Setup(x => x.IsCurrentAsync(It.IsAny<ResearchPublicationForRead>(), default)).ReturnsAsync(true);
            await start.Task;
            await using var db = new ClinicDbContext(options, context.Object, new HttpContextAccessor());
            var query = new ReadPublishedResearchReport(access.Object, new PublishedResearchReports(db, context.Object), []);
            var result = await query.ExecuteAsync(candidate.RevisionId, default);
            Assert.Equal(authorized ? candidate.RevisionId : (Guid?)null, result?.CitationId);
        }).ToArray();

        start.SetResult();
        await Task.WhenAll(requests);
    }

    [Fact]
    public async Task ReopenedLedgerKeepsHistoryAndRejectsAStaleHistoryVersion()
    {
        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var actor = Actor(Practice);
        var candidate = Candidate();
        var decision = Decision(candidate);
        ResearchComputedMeasure[] measures = [new(MeasureKey, 100m)];

        await using (var db = new ClinicDbContext(options, actor, new HttpContextAccessor()))
        {
            var ledger = new ResearchPublicationLedger(db, actor);
            Assert.True(await ledger.TryPublishAsync(candidate, 0, measures, decision, default));
        }

        await using var reopened = new ClinicDbContext(options, actor, new HttpContextAccessor());
        var reopenedLedger = new ResearchPublicationLedger(reopened, actor);
        var history = await reopenedLedger.ReadHistoryAsync(candidate, default);
        Assert.Equal(1, history!.Version);
        Assert.Equal(candidate.Contributions, Assert.Single(history.ComparableReleases));
        Assert.True(await reopenedLedger.TryPublishAsync(candidate, 0, measures, decision, default));
        Assert.False(await reopenedLedger.TryPublishAsync(candidate, 1, [new(MeasureKey, 20m)], decision, default));

        var next = candidate with { RevisionId = Guid.NewGuid() };
        Assert.False(await reopenedLedger.TryPublishAsync(next, 0, measures, Decision(next), default));
        Assert.True(await reopenedLedger.TryPublishAsync(next, 1, measures, Decision(next), default));
        Assert.Equal(2, (await reopenedLedger.ReadHistoryAsync(candidate, default))!.Version);
    }

    [Fact]
    public async Task LedgerBindsEvidenceHistoryToTheWorkerPractice()
    {
        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var candidate = Candidate();
        var actor = Actor(Practice);
        await using (var db = new ClinicDbContext(options, actor, new HttpContextAccessor()))
        {
            Assert.True(await new ResearchPublicationLedger(db, actor).TryPublishAsync(
                candidate, 0, [new(MeasureKey, 100m)], Decision(candidate), default));
        }

        const string otherPractice = "practice-b";
        var otherActor = Actor(otherPractice);
        await using var foreign = new ClinicDbContext(options, otherActor, new HttpContextAccessor());
        var ledger = new ResearchPublicationLedger(foreign, otherActor);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ledger.ReadHistoryAsync(candidate, default));
        var foreignCandidate = candidate with { SourceWatermark = candidate.SourceWatermark with { PracticeId = otherPractice } };
        Assert.Empty((await ledger.ReadHistoryAsync(foreignCandidate, default))!.ComparableReleases);
    }

    [Fact]
    public async Task CitationReadRequiresCurrentAccessAndReturnsOnlyPublishedMeasures()
    {
        var options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var proof = new ResearchApprovalProof(new(Practice, ResearchDecisionOperation.AdjudicateCase,
            "fixture-case", "fixture-revision"), "fixture-review");
        var candidate = Candidate() with { ReviewApprovals = [proof] };
        var writer = Actor(Practice);
        await using (var db = new ClinicDbContext(options, writer, new HttpContextAccessor()))
        {
            Assert.True(await new ResearchPublicationLedger(db, writer).TryPublishAsync(
                candidate, 0, [new(MeasureKey, 100m)], Decision(candidate), default));
        }

        var actor = new Mock<IRequestContext>();
        actor.SetupGet(x => x.TenantId).Returns(Practice);
        actor.SetupGet(x => x.UserId).Returns(Guid.NewGuid().ToString());
        var identity = new System.Security.Claims.ClaimsIdentity("fixture");
        actor.SetupGet(x => x.User).Returns(new System.Security.Claims.ClaimsPrincipal(identity));
        await using var reader = new ClinicDbContext(options, actor.Object, new HttpContextAccessor());
        var reports = new PublishedResearchReports(reader, actor.Object);
        var stored = await reports.FindByCitationAsync(Practice, candidate.RevisionId, default);
        Assert.Equal(proof, Assert.Single(stored!.ReviewApprovals));
        var access = new Mock<IResearchPublicationReadAccess>();
        var option = new ResearchReportOption(candidate.Definition.Identity, "Fixture report", candidate.Period);
        var read = new ReadPublishedResearchReport(access.Object, reports, [option]);

        Assert.Null(await read.ExecuteAsync(candidate.RevisionId, default));
        access.Setup(x => x.GetAuthorizedPracticeAsync(default)).ReturnsAsync(Practice);
        Assert.Null(await read.ExecuteAsync(candidate.RevisionId, default));
        access.Setup(x => x.IsCurrentAsync(It.Is<ResearchPublicationForRead>(
            release => release.SourceWatermark == candidate.SourceWatermark), default)).ReturnsAsync(true);
        var result = await read.ExecuteAsync(candidate.RevisionId, default);

        Assert.Equal(candidate.RevisionId, result!.CitationId);
        Assert.Equal(new ResearchComputedMeasure(MeasureKey, 100m), Assert.Single(result.Measures));
        Assert.Null(await reports.FindByCitationAsync("another-practice", candidate.RevisionId, default));
        Assert.Null(await read.ExecuteAsync(Guid.NewGuid(), default));
        Assert.Equal(option, Assert.Single(await read.ListAsync(default)));
        var selected = await read.ExecuteAsync(option.Definition.DefinitionId, option.Period, default);
        Assert.Equal(result.CitationId, selected!.CitationId);
        Assert.Null(await read.ExecuteAsync(option.Definition.DefinitionId,
            option.Period with { EndExclusive = option.Period.EndExclusive.AddDays(1) }, default));
    }

    private static ResearchPublicationCandidate Candidate()
    {
        HashSet<string> cells = [Cell];
        var definition = new ReviewedResearchDefinition(new(Guid.NewGuid(), 1), cells,
            [new(MeasureKey, cells, cells, 0)], 10, TimeSpan.Zero);
        var cutoff = new DateTimeOffset(2026, 4, 2, 0, 0, 0, TimeSpan.Zero);
        return new(Guid.NewGuid(), definition, new(new(2026, 1, 1), new(2026, 4, 1)),
            new(Practice, 12, 11), cutoff, cutoff.AddDays(-1), true, [new(Guid.NewGuid(), Cell)]);
    }

    private static ResearchDecision Decision(ResearchPublicationCandidate candidate) =>
        new(new(Practice, ResearchDecisionOperation.ConfirmPublication,
            candidate.Definition.Identity.DefinitionId.ToString("N"), candidate.RevisionId.ToString("N")),
            ResearchDecisionStatus.Approved, "fixture", "fixture-decision", null, "publication");

    private static IRequestContext Actor(string practice)
    {
        var actor = new Mock<IRequestContext>();
        actor.SetupGet(x => x.TenantId).Returns(practice);
        actor.SetupGet(x => x.Authority).Returns(TenantBackgroundExecutor.BackgroundAuthority);
        return actor.Object;
    }
}
