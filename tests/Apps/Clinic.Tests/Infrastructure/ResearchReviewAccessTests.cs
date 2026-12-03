using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.Security.Claims;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Research;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Sea.Application.Abstractions;
using Vitarish.Users.Application.Abstractions;

namespace Vitarish.Clinic.Tests.Infrastructure;

public sealed class ResearchReviewAccessTests
{
    [Fact]
    public async Task RequiresCurrentReviewerRoleAndExistingPatientAccess()
    {
        const string practice = "fixture-practice";
        const string actor = "fixture-reviewer";
        var patient = Guid.NewGuid();
        var reviewer = new ResearchReviewer(practice, actor);
        var request = new Mock<IRequestContext>();
        request.SetupGet(value => value.TenantId).Returns(practice);
        request.SetupGet(value => value.UserId).Returns(actor);
        request.SetupGet(value => value.User).Returns(new ClaimsPrincipal(new ClaimsIdentity("fixture")));
        var users = new Mock<IUsersService>();
        var projects = new Mock<ISeaResourceAccess>();
        var scopes = new Mock<IServiceScopeFactory>();
        var access = new ResearchReviewAccess(request.Object, users.Object, projects.Object, scopes.Object);

        Assert.Null(await access.GetReviewerAsync(default));
        Assert.False(await access.MayOpenPatientAsync(reviewer, patient, default));
        projects.VerifyNoOtherCalls();

        users.Setup(service => service.CheckUserRoleAsync(actor, ResearchReviewPermission.ForPractice(practice), default))
            .ReturnsAsync(true);
        Assert.Equal(reviewer, await access.GetReviewerAsync(default));
        Assert.False(await access.MayOpenPatientAsync(reviewer with { PracticeId = "foreign-practice" }, patient, default));
        projects.VerifyNoOtherCalls();
        Assert.False(await access.MayOpenPatientAsync(reviewer, patient, default));

        projects.Setup(service => service.CanReadProjectAsync(patient, default)).ReturnsAsync(true);
        Assert.True(await access.MayOpenPatientAsync(reviewer, patient, default));
    }
}
