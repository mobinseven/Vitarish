using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.Security.Claims;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Research;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Users.Application.Abstractions;

namespace Vitarish.Clinic.Tests.Infrastructure;

public sealed class ResearchPublicationReadAccessTests
{
    private const string Practice = "fixture-practice";
    private const string Actor = "fixture-reader";
    private const string Confirmation = "fixture-release";

    [Fact]
    public async Task ValidatesUnderTheAuthorizedTenantWithoutTheAmbientPrincipal()
    {
        var accessor = new HttpContextAccessor();
        var principal = new ClaimsPrincipal(new ClaimsIdentity("fixture"));
        var http = new DefaultHttpContext { User = principal };
        accessor.HttpContext = http;
        var request = new Mock<IRequestContext>();
        request.SetupGet(context => context.TenantId).Returns(Practice);
        request.SetupGet(context => context.UserId).Returns(Actor);
        request.SetupGet(context => context.User).Returns(principal);
        var users = new Mock<IUsersService>();
        users.Setup(service => service.CheckUserRoleAsync(Actor, ResearchPublicationPermission.ForPractice(Practice), default))
            .ReturnsAsync(true);
        var watermark = new ResearchInventoryWatermark(Practice, 5, 5);
        var release = new ResearchPublicationForRead(
            new(Guid.NewGuid(), new(Guid.NewGuid(), 1), new(new(2026, 4, 1), new(2026, 7, 1)),
                DateTimeOffset.UnixEpoch, []), watermark, Confirmation);
        var inventory = new Mock<IResearchInventory>();
        inventory.Setup(value => value.CaptureAsync(default)).ReturnsAsync(watermark);
        var writer = new Mock<IBackgroundRequestContextWriter>();
        writer.Setup(value => value.SetContext(It.IsAny<BackgroundRequestContext>()))
            .Callback<BackgroundRequestContext>(background =>
            {
                Assert.Null(accessor.HttpContext);
                Assert.Equal(Practice, background.TenantId);
                Assert.Equal(ResearchReleaseValidity.BackgroundResource, background.ResourceId);
                Assert.Equal(TenantBackgroundExecutor.BackgroundAuthority, background.Authority);
            });
        var decisions = new Mock<IResearchDecisionProvider>();
        decisions.Setup(provider => provider.ResolveAsync(It.IsAny<ResearchDecisionScope>(), default))
            .ReturnsAsync((ResearchDecisionScope decision, CancellationToken _) => new ResearchDecision(
                decision, ResearchDecisionStatus.Approved, "fixture", Confirmation, null, "citation"));
        var services = new ServiceCollection()
            .AddSingleton(writer.Object)
            .AddSingleton(inventory.Object)
            .AddSingleton(decisions.Object)
            .AddSingleton(TimeProvider.System);

        try
        {
            await using var provider = services.BuildServiceProvider();
            var access = new ResearchPublicationReadAccess(request.Object, users.Object,
                provider.GetRequiredService<IServiceScopeFactory>());
            Assert.True(await access.IsCurrentAsync(release, default));
            Assert.Same(http, accessor.HttpContext);
            writer.Verify(value => value.SetContext(It.IsAny<BackgroundRequestContext>()), Times.Once);

            users.Setup(service => service.CheckUserRoleAsync(Actor, ResearchPublicationPermission.ForPractice(Practice), default))
                .ReturnsAsync(false);
            Assert.False(await access.IsCurrentAsync(release, default));
            writer.Verify(value => value.SetContext(It.IsAny<BackgroundRequestContext>()), Times.Once);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }
}
