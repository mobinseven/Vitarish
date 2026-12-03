using Microsoft.Extensions.DependencyInjection;
using Vitarish.Clinic.Application.Research;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Users.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class ResearchPublicationReadAccess(
    IRequestContext request,
    IUsersService users,
    IServiceScopeFactory scopes) : IResearchPublicationReadAccess
{
    public async Task<string?> GetAuthorizedPracticeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? practice = request.TenantId;
        string? userId = request.UserId;
        if (request.User?.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(practice) || string.IsNullOrWhiteSpace(userId))
        {
            return null;
        }

        return await users.CheckUserRoleAsync(
            userId, ResearchPublicationPermission.ForPractice(practice), cancellationToken) ? practice : null;
    }

    public async Task<bool> IsCurrentAsync(ResearchPublicationForRead release, CancellationToken cancellationToken)
    {
        string? practice = await GetAuthorizedPracticeAsync(cancellationToken);
        if (practice is null || practice != release.SourceWatermark.PracticeId)
        {
            return false;
        }

        bool current = await ResearchPracticeExecution.RunAsync(
            scopes, request, practice, ResearchReleaseValidity.BackgroundResource,
            (services, token) => ValidateInPracticeAsync(services, release, token), cancellationToken);
        return current && await GetAuthorizedPracticeAsync(cancellationToken) == practice;
    }

    private static async Task<bool> ValidateInPracticeAsync(
        IServiceProvider services, ResearchPublicationForRead release, CancellationToken cancellationToken)
    {
        if (services.GetService<IResearchDecisionProvider>() is not { } decisions)
        {
            return false;
        }

        var validator = new ResearchReleaseValidity(
            services.GetRequiredService<IResearchInventory>(),
            decisions,
            services.GetRequiredService<TimeProvider>());
        return await validator.IsCurrentAsync(release, cancellationToken);
    }
}
