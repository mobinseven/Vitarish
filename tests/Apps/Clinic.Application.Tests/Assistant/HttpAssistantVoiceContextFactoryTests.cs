using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Moq;
using Vitarish.Authentication.Application.Abstractions;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Clinic.Infrastructure.Assistant;
using Vitarish.Requests.Contracts;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Assistant;

public sealed class HttpAssistantVoiceContextFactoryTests
{
    private const string OwnerId = "owner-1";
    private const string PracticeId = "practice-1";
    private const string ConversationId = "018f47c2-a6b7-7000-8000-000000000001";
    private static readonly string SessionId = Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Missing_session_claim_is_rejected_before_practice_context_creation()
    {
        Mock<IAssistantContextFactory> contexts = new(MockBehavior.Strict);
        Mock<IAuthenticationSessionRegistry> sessions = new(MockBehavior.Strict);
        HttpAssistantVoiceContextFactory factory = Factory(contexts.Object, sessions.Object, Principal(includeSession: false));

        Func<Task> create = () => factory.CreateVoiceOperationsAsync(ConversationId);

        await create.Should().ThrowAsync<UnauthorizedAccessException>();
        contexts.VerifyNoOtherCalls();
        sessions.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Revoked_session_is_rejected_before_practice_context_creation()
    {
        Mock<IAssistantContextFactory> contexts = new(MockBehavior.Strict);
        Mock<IAuthenticationSessionRegistry> sessions = new(MockBehavior.Strict);
        sessions.Setup(registry => registry.ValidatePassiveAsync(SessionId, OwnerId, PracticeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthenticationSessionValidationResult(false));
        HttpAssistantVoiceContextFactory factory = Factory(contexts.Object, sessions.Object, Principal());

        Func<Task> create = () => factory.CreateVoiceOperationsAsync(ConversationId);

        await create.Should().ThrowAsync<UnauthorizedAccessException>();
        contexts.VerifyNoOtherCalls();
        sessions.VerifyAll();
    }

    [Fact]
    public async Task Unavailable_session_registry_fails_closed_before_practice_context_creation()
    {
        using CancellationTokenSource request = new();
        Mock<IAssistantContextFactory> contexts = new(MockBehavior.Strict);
        Mock<IAuthenticationSessionRegistry> sessions = new(MockBehavior.Strict);
        TimeoutException unavailable = new();
        sessions.Setup(registry => registry.ValidatePassiveAsync(SessionId, OwnerId, PracticeId, request.Token))
            .ThrowsAsync(unavailable);
        HttpAssistantVoiceContextFactory factory = Factory(contexts.Object, sessions.Object, Principal());

        Func<Task> create = () => factory.CreateVoiceOperationsAsync(ConversationId, request.Token);

        (await create.Should().ThrowAsync<TimeoutException>()).Which.Should().BeSameAs(unavailable);
        contexts.VerifyNoOtherCalls();
        sessions.Verify(registry => registry.ValidatePassiveAsync(SessionId, OwnerId, PracticeId, request.Token), Times.Once);
    }

    [Fact]
    public async Task Cancelled_voice_request_never_reaches_the_registry_or_practice()
    {
        Mock<IAssistantContextFactory> contexts = new(MockBehavior.Strict);
        Mock<IAuthenticationSessionRegistry> sessions = new(MockBehavior.Strict);
        HttpAssistantVoiceContextFactory factory = Factory(contexts.Object, sessions.Object, Principal());
        CancellationToken cancelled = new(canceled: true);

        Func<Task> create = () => factory.CreateVoiceOperationsAsync(ConversationId, cancelled);

        (await create.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(cancelled);
        sessions.VerifyNoOtherCalls();
        contexts.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Active_session_is_revalidated_for_the_authenticated_practice_and_owner()
    {
        using CancellationTokenSource request = new();
        AssistantContext expected = OperationsContext();
        Mock<IAssistantContextFactory> contexts = new(MockBehavior.Strict);
        contexts.Setup(factory => factory.CreateOperationsAsync(ConversationId, request.Token))
            .ReturnsAsync(expected);
        Mock<IAuthenticationSessionRegistry> sessions = new(MockBehavior.Strict);
        sessions.Setup(registry => registry.ValidatePassiveAsync(SessionId, OwnerId, PracticeId, request.Token))
            .ReturnsAsync(new AuthenticationSessionValidationResult(true));
        HttpAssistantVoiceContextFactory factory = Factory(contexts.Object, sessions.Object, Principal());

        AssistantContext actual = await factory.CreateVoiceOperationsAsync(ConversationId, request.Token);

        actual.Should().Be(expected);
        contexts.VerifyAll();
        sessions.VerifyAll();
    }

    [Fact]
    public async Task Reconnecting_does_not_reuse_an_earlier_authentication_decision()
    {
        Mock<IAssistantContextFactory> contexts = new(MockBehavior.Strict);
        contexts.Setup(factory => factory.CreateOperationsAsync(ConversationId, default))
            .ReturnsAsync(OperationsContext());
        Mock<IAuthenticationSessionRegistry> sessions = new(MockBehavior.Strict);
        sessions.SetupSequence(registry => registry.ValidatePassiveAsync(SessionId, OwnerId, PracticeId, default))
            .ReturnsAsync(new AuthenticationSessionValidationResult(true))
            .ReturnsAsync(new AuthenticationSessionValidationResult(false));
        HttpAssistantVoiceContextFactory factory = Factory(contexts.Object, sessions.Object, Principal());

        await factory.CreateVoiceOperationsAsync(ConversationId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => factory.CreateVoiceOperationsAsync(ConversationId));
        contexts.Verify(item => item.CreateOperationsAsync(ConversationId, default), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Changed_identity_is_rejected_after_session_validation(bool changedPractice)
    {
        Mock<IAssistantContextFactory> contexts = new(MockBehavior.Strict);
        AssistantContext changed = changedPractice
            ? OperationsContext() with { PracticeId = "other-practice" }
            : OperationsContext() with { AuthenticatedUserId = "other-owner" };
        contexts.Setup(factory => factory.CreateOperationsAsync(ConversationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(changed);
        Mock<IAuthenticationSessionRegistry> sessions = new(MockBehavior.Strict);
        sessions.Setup(registry => registry.ValidatePassiveAsync(SessionId, OwnerId, PracticeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthenticationSessionValidationResult(true));
        HttpAssistantVoiceContextFactory factory = Factory(contexts.Object, sessions.Object, Principal());

        Func<Task> create = () => factory.CreateVoiceOperationsAsync(ConversationId);

        await create.Should().ThrowAsync<UnauthorizedAccessException>();
        contexts.VerifyAll();
        sessions.VerifyAll();
    }

    private static HttpAssistantVoiceContextFactory Factory(
        IAssistantContextFactory contexts,
        IAuthenticationSessionRegistry sessions,
        ClaimsPrincipal principal) =>
        new(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } }, contexts, sessions);

    private static ClaimsPrincipal Principal(bool includeSession = true)
    {
        List<Claim> claims =
        [
            new(AuthenticationSessionClaimTypes.Subject, OwnerId),
            new(RequestContextClaimTypes.TenantId, PracticeId)
        ];
        if (includeSession)
            claims.Add(new(AuthenticationSessionClaimTypes.SessionId, SessionId));
        return new(new ClaimsIdentity(claims, "test"));
    }

    private static AssistantContext OperationsContext() => new(
        PracticeId, Guid.Empty, OwnerId, new HashSet<string>(), AssistantOperationsScope.TenantOwnerRole,
        "en-US", TimeZoneInfo.Utc.Id, ConversationId, SubjectKind: AssistantSubjects.PracticeKind);
}
