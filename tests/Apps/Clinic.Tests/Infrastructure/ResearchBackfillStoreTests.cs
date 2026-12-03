using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Data;
using Vitarish.Clinic.Infrastructure.Research;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Tests.Infrastructure;

public sealed class ResearchBackfillStoreTests
{
    private const string Practice = "practice-a";

    [Fact]
    public async Task ReopenedStoreResumesFromCommittedPageAndRejectsStaleWriter()
    {
        var options = CreateOptions();
        var generation = Guid.NewGuid();
        var actor = BackgroundActor(Practice);
        var watermark = new ResearchInventoryWatermark(Practice, 10, 4);
        var cursor = new ResearchBackfillCursor(watermark, ResearchSourceKind.Chart, null);
        ResearchBackfillCheckpoint initial;
        Guid id = Guid.NewGuid();

        await using (var db = new ClinicDbContext(options, actor, new HttpContextAccessor()))
        {
            var store = new ResearchBackfillStore(db, actor);
            initial = await store.StartAsync(generation, cursor, CancellationToken.None);
            var saved = await store.CommitPageAsync(initial, cursor with { AfterId = id },
                [new(ResearchSourceKind.Chart, id, id)], CancellationToken.None);
            Assert.Equal(1, saved.Version);
        }

        await using var reopened = new ClinicDbContext(options, actor, new HttpContextAccessor());
        var reopenedStore = new ResearchBackfillStore(reopened, actor);
        var resumed = await reopenedStore.LoadAsync(generation, ResearchSourceKind.Chart, CancellationToken.None);
        Assert.Equal(id, resumed!.Cursor.AfterId);
        Assert.Equal(id, (await reopened.ResearchBackfillSources.SingleAsync()).SourceId);
        Assert.Equal(new ResearchInventorySource(ResearchSourceKind.Chart, id, id),
            Assert.Single(await reopenedStore.ReadPatientSourcesAsync(generation, [id], CancellationToken.None)));
        Assert.Empty(await reopenedStore.ReadPatientSourcesAsync(generation, [Guid.NewGuid()], CancellationToken.None));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => reopenedStore.CommitPageAsync(initial,
            cursor with { AfterId = id }, [new(ResearchSourceKind.Chart, id, id)], CancellationToken.None));
        Assert.Equal(1, await reopened.ResearchBackfillSources.CountAsync());
    }

    [Fact]
    public async Task CheckpointCannotBeReadOrStartedFromAnotherPractice()
    {
        var options = CreateOptions();
        var actor = BackgroundActor(Practice);
        var generation = Guid.NewGuid();
        var cursor = new ResearchBackfillCursor(new(Practice, 0, 0), ResearchSourceKind.Chart, null);

        await using (var db = new ClinicDbContext(options, actor, new HttpContextAccessor()))
        {
            await new ResearchBackfillStore(db, actor).StartAsync(generation, cursor, CancellationToken.None);
        }

        var anotherActor = BackgroundActor("practice-b");
        await using var foreign = new ClinicDbContext(options, anotherActor, new HttpContextAccessor());
        var foreignStore = new ResearchBackfillStore(foreign, anotherActor);
        Assert.Null(await foreignStore.LoadAsync(generation, ResearchSourceKind.Chart, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => foreignStore.StartAsync(generation, cursor, CancellationToken.None));
    }

    [Fact]
    public async Task StagingResumesEachSourceKindWithoutDuplicatingStoredReferences()
    {
        var options = CreateOptions();
        var generation = Guid.NewGuid();
        var actor = BackgroundActor(Practice);
        var watermark = new ResearchInventoryWatermark(Practice, 10, 4);
        var sourceId = Guid.NewGuid();
        var inventory = new Mock<IResearchInventory>(MockBehavior.Strict);
        inventory.Setup(source => source.CaptureAsync(CancellationToken.None)).ReturnsAsync(watermark);
        inventory.Setup(source => source.ReadSourcesAsync(
            It.IsAny<ResearchSourceKind>(), It.IsAny<Guid?>(), It.IsAny<int>(), CancellationToken.None))
            .ReturnsAsync((ResearchSourceKind kind, Guid? after, int pageSize, CancellationToken token) =>
                after is null ? [new ResearchInventorySource(kind, sourceId, sourceId)] : []);

        await using (var db = new ClinicDbContext(options, actor, new HttpContextAccessor()))
        {
            var store = new ResearchBackfillStore(db, actor);
            var staging = new StageResearchInventory(inventory.Object, store, new(inventory.Object));
            Assert.Equal(ResearchInventoryReplayStatus.Current,
                await staging.ExecuteAsync(generation, watermark, CancellationToken.None));
        }

        await using var reopened = new ClinicDbContext(options, actor, new HttpContextAccessor());
        var resumed = new StageResearchInventory(inventory.Object, new ResearchBackfillStore(reopened, actor),
            new(inventory.Object));
        Assert.Equal(ResearchInventoryReplayStatus.Current,
            await resumed.ExecuteAsync(generation, watermark, CancellationToken.None));
        Assert.Equal(Enum.GetValues<ResearchSourceKind>().Length, await reopened.ResearchBackfillSources.CountAsync());
    }

    private static DbContextOptions<ClinicDbContext> CreateOptions() =>
        new DbContextOptionsBuilder<ClinicDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    private static IRequestContext BackgroundActor(string tenantId) => Mock.Of<IRequestContext>(actor =>
        actor.Authority == TenantBackgroundExecutor.BackgroundAuthority && actor.TenantId == tenantId);
}
