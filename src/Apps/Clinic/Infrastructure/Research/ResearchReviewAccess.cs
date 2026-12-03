using Microsoft.Extensions.DependencyInjection;
using Vitarish.Clinic.Application.Research;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Sea.Application.Abstractions;
using Vitarish.Users.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class ResearchReviewAccess(
    IRequestContext request,
    IUsersService users,
    ISeaResourceAccess patients,
    IServiceScopeFactory scopes) : IResearchReviewAccess
{
    public async Task<ResearchReviewer?> GetReviewerAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? practice = request.TenantId;
        string? user = request.UserId;
        if (request.User?.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(practice) || string.IsNullOrWhiteSpace(user))
        {
            return null;
        }

        return await users.CheckUserRoleAsync(user, ResearchReviewPermission.ForPractice(practice), cancellationToken)
            ? new ResearchReviewer(practice, user)
            : null;
    }

    public async Task<bool> MayOpenPatientAsync(
        ResearchReviewer reviewer, Guid patientId, CancellationToken cancellationToken) =>
        patientId != Guid.Empty && await GetReviewerAsync(cancellationToken) == reviewer &&
        await patients.CanReadProjectAsync(patientId, cancellationToken);

    public async Task<bool> IsCurrentAsync(ResearchInventoryWatermark watermark, CancellationToken cancellationToken)
    {
        var reviewer = await GetReviewerAsync(cancellationToken);
        if (reviewer is null || reviewer.PracticeId != watermark.PracticeId)
        {
            return false;
        }

        return watermark == await GetCurrentWatermarkAsync(reviewer, cancellationToken);
    }

    public async Task<ResearchInventoryWatermark?> GetCurrentWatermarkAsync(
        ResearchReviewer reviewer, CancellationToken cancellationToken)
    {
        if (await GetReviewerAsync(cancellationToken) != reviewer)
        {
            return null;
        }

        return await ResearchPracticeExecution.RunAsync(
            scopes, request, reviewer.PracticeId, ResearchReviewPermission.BackgroundResource,
            (services, token) => services.GetRequiredService<IResearchInventory>().CaptureAsync(token),
            cancellationToken);
    }
}
