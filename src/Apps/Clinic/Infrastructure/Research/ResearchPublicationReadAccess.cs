using Microsoft.Extensions.DependencyInjection;
using Vitarish.Clinic.Application.Research;
using Vitarish.Modules.Base.Core.BackgroundJobs;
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

        var background = new BackgroundRequestContext(
            TenantBackgroundExecutor.BackgroundAuthority,
            request.ClientId, request.OwnerId, practice, ResearchReleaseValidity.BackgroundResource,
            request.RequestId ?? Guid.NewGuid().ToString("N"));
        Task<bool> validation;
        // A new DI scope alone still inherits the ambient HTTP principal.
        using (ExecutionContext.SuppressFlow())
        {
            validation = Task.Run(() => ValidateInPracticeAsync(background, release, cancellationToken), cancellationToken);
        }

        return await validation && await GetAuthorizedPracticeAsync(cancellationToken) == practice;
    }

    private async Task<bool> ValidateInPracticeAsync(
        BackgroundRequestContext background,
        ResearchPublicationForRead release,
        CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        if (services.GetService<IServiceProviderIsService>()?.IsService(typeof(IResearchDecisionProvider)) != true)
        {
            return false;
        }

        services.GetRequiredService<IBackgroundRequestContextWriter>().SetContext(background);
        var validator = new ResearchReleaseValidity(
            services.GetRequiredService<IResearchInventory>(),
            services.GetRequiredService<IResearchDecisionProvider>(),
            services.GetRequiredService<TimeProvider>());
        return await validator.IsCurrentAsync(release, cancellationToken);
    }
}
