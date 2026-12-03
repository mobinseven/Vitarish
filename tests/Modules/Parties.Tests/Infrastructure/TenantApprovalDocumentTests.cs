using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Parties.Domain.Entities;
using Vitarish.Parties.Infrastructure.Data;
using Vitarish.Parties.Infrastructure.Services;
using Vitarish.Requests.Application.Abstractions;
using Xunit;

namespace Vitarish.Parties.Tests.Infrastructure;

public sealed class TenantApprovalDocumentTests
{
    [Fact]
    public async Task PersistsPrivatelyAndRejectsCrossTenantAccessAndLostUpdates()
    {
        Guid practice = Guid.NewGuid();
        var context = new Mock<IRequestContext>();
        context.SetupGet(request => request.TenantId).Returns(practice.ToString());
        context.SetupGet(request => request.Authority).Returns(TenantBackgroundExecutor.BackgroundAuthority);
        var options = new DbContextOptionsBuilder<PartiesDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        const string first = """{"version":1,"decisions":[]}""";
        const string revised = """{"version":2,"decisions":[]}""";
        await using (var seed = new PartiesDbContext(options, Mock.Of<IPublisher>(), Array.Empty<IInterceptor>()))
        {
            seed.Tenants.Add(new Tenant { Id = practice, OwnerId = Guid.NewGuid(), Name = "Fixture", AppId = "fixture" });
            await seed.SaveChangesAsync();
            var approvals = new TenantApprovalDocument(seed, context.Object);
            Assert.True(await approvals.TryReplaceAsync(practice, null, first, default));
        }

        await using var reopened = new PartiesDbContext(options, Mock.Of<IPublisher>(), Array.Empty<IInterceptor>());
        var store = new TenantApprovalDocument(reopened, context.Object);
        Assert.Equal(first, await store.ReadAsync(practice, default));
        Assert.Empty((await reopened.Tenants.AsNoTracking().SingleAsync()).Metadata);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.ReadAsync(Guid.NewGuid(), default));
        Assert.False(await store.TryReplaceAsync(practice, null, revised, default));
        Assert.True(await store.TryReplaceAsync(practice, first, revised, default));
        Assert.Equal(revised, await store.ReadAsync(practice, default));
    }
}
