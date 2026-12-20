using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Vitarish.Authentication.Application.Abstractions;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Modules.Base.Core.Identity;
using Vitarish.Requests.Contracts;

namespace Vitarish.Clinic.Infrastructure.Assistant;

/// <summary>Revalidates the server-owned browser session before creating an operations voice context.</summary>
public sealed class HttpAssistantVoiceContextFactory(
    IHttpContextAccessor httpContextAccessor,
    IAssistantContextFactory contextFactory,
    IAuthenticationSessionRegistry authenticationSessionRegistry) : IAssistantVoiceContextFactory
{
    public async Task<AssistantContext> CreateVoiceOperationsAsync(
        string? conversationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        HttpContext http = httpContextAccessor.HttpContext
            ?? throw new InvalidOperationException("A voice assistant request requires an HTTP context.");
        ClaimsPrincipal user = http.User;
        string practiceId = user.FindFirstValue(RequestContextClaimTypes.TenantId)
            ?? throw new UnauthorizedAccessException("The authenticated request has no practice scope.");
        AuthenticatedUserIdResolution userIdResolution = AuthenticatedUserIdResolver.Resolve(user);
        string authenticatedUserId = userIdResolution is AuthenticatedUserIdResolution.Success resolved
            ? resolved.UserId.Value
            : throw new UnauthorizedAccessException("The authenticated request has no user identity.");
        string? sessionId = user.FindFirstValue(AuthenticationSessionClaimTypes.SessionId);
        if (string.IsNullOrWhiteSpace(sessionId))
            throw new UnauthorizedAccessException("The voice assistant requires an active authentication session.");

        AuthenticationSessionValidationResult session = await authenticationSessionRegistry.ValidatePassiveAsync(
            sessionId,
            authenticatedUserId,
            practiceId,
            cancellationToken);
        if (!session.IsValid)
            throw new UnauthorizedAccessException("The authentication session is no longer active.");

        AssistantContext context = await contextFactory.CreateOperationsAsync(conversationId, cancellationToken);
        if (!string.Equals(context.PracticeId, practiceId, StringComparison.Ordinal) ||
            !string.Equals(context.AuthenticatedUserId, authenticatedUserId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("The voice assistant scope changed during authentication.");
        return context;
    }
}
