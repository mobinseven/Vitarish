using FluentAssertions;
using MediatR;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Vitarish.Clinic.Api;
using Vitarish.Clinic.Contracts.Routes;
using Moq;
using Vitarish.Clinic.Api.Assistant;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Clinic.Application.Assistant.Actions;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Intelligence.Application.Agents;
using Xunit;

namespace Clinic.Tests.Api;

public sealed class AssistantConversationEndpointTests
{
    [Fact]
    public async Task Operations_sentinel_subject_is_bound_to_the_authenticated_practice_context()
    {
        AssistantContext context = OperationsContext();
        Mock<IAssistantContextFactory> factory = new(MockBehavior.Strict);
        factory.Setup(item => item.CreateOperationsAsync(null, It.IsAny<CancellationToken>(), null))
            .ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);
        sender.Setup(item => item.Send(It.IsAny<RunAssistant>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Success(context));

        AgentConversationEndpointResult result = await Endpoint(factory.Object, sender.Object)
            .RunAsync(new(
                "clinic.assistant.operations", "practice", "practice", "list appointments", null), CancellationToken.None);

        result.Outcome.Should().Be(AgentConversationOutcome.Succeeded);
        sender.Verify(item => item.Send(
            It.Is<RunAssistant>(request => request.Context.PracticeId == "practice-1"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Operations_subject_for_another_practice_is_not_accepted()
    {
        AssistantContext context = OperationsContext();
        Mock<IAssistantContextFactory> factory = new(MockBehavior.Strict);
        factory.Setup(item => item.CreateOperationsAsync(null, It.IsAny<CancellationToken>(), null))
            .ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);

        AgentConversationEndpointResult result = await Endpoint(factory.Object, sender.Object)
            .RunAsync(new(
                "clinic.assistant.operations", "practice", "other-practice", "list appointments", null), CancellationToken.None);

        result.Outcome.Should().Be(AgentConversationOutcome.NotFound);
        sender.Verify(item => item.Send(It.IsAny<RunAssistant>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Invalid_history_is_preserved_as_an_explicit_outcome()
    {
        AssistantContext context = OperationsContext();
        Mock<IAssistantContextFactory> factory = new(MockBehavior.Strict);
        factory.Setup(item => item.CreateOperationsAsync(null, It.IsAny<CancellationToken>(), null))
            .ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);
        sender.Setup(item => item.Send(It.IsAny<RunAssistant>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Success(context) with { Outcome = AssistantRunOutcome.InvalidHistory });

        AgentConversationEndpointResult result = await Endpoint(factory.Object, sender.Object)
            .RunAsync(new(
                "clinic.assistant.operations", "practice", "practice", "continue", null), CancellationToken.None);

        result.Outcome.Should().Be(AgentConversationOutcome.InvalidHistory);
    }

    [Theory]
    [InlineData(AssistantRunOutcome.TimedOut, AgentConversationOutcome.TimedOut)]
    [InlineData(AssistantRunOutcome.Cancelled, AgentConversationOutcome.Cancelled)]
    [InlineData(AssistantRunOutcome.Failed, AgentConversationOutcome.ProviderFailure)]
    public async Task Deadline_and_cancel_outcomes_are_carried_to_the_conversation_result(
        AssistantRunOutcome assistantOutcome,
        AgentConversationOutcome expected)
    {
        AssistantContext context = OperationsContext();
        Mock<IAssistantContextFactory> factory = new(MockBehavior.Strict);
        factory.Setup(item => item.CreateOperationsAsync(null, It.IsAny<CancellationToken>(), null))
            .ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);
        sender.Setup(item => item.Send(It.IsAny<RunAssistant>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Success(context) with { Outcome = assistantOutcome });

        AgentConversationEndpointResult result = await Endpoint(factory.Object, sender.Object)
            .RunAsync(new(
                "clinic.assistant.operations", "practice", "practice", "continue", null), CancellationToken.None);

        result.Outcome.Should().Be(expected);
    }

    [Fact]
    public void Legacy_and_canonical_agent_routes_are_registered_together()
    {
        Mock<IAssistantContextFactory> factory = new();
        Mock<ISender> sender = new();
        AssistantConversationEndpoint endpoint = Endpoint(factory.Object, sender.Object);

        endpoint.Routes.Should().Contain(route => route.AgentKey == "clinic.patient" && route.SubjectKind == "patient");
        endpoint.Routes.Should().Contain(route => route.AgentKey == "clinic.operations" && route.SubjectKind == "practice");
        endpoint.Routes.Should().Contain(route => route.AgentKey == "clinic.assistant.patient" && route.SubjectKind == "patient");
        endpoint.Routes.Should().Contain(route => route.AgentKey == "clinic.assistant.operations" && route.SubjectKind == "practice");
    }

    [Fact]
    public void Streaming_is_enabled_for_practice_operations_and_help_only()
    {
        AssistantConversationEndpoint endpoint = Endpoint(new Mock<IAssistantContextFactory>().Object, new Mock<ISender>().Object);

        endpoint.Routes.Should().BeEquivalentTo(new AgentConversationRoute[]
        {
            new(AssistantSubjects.PatientAgentKey, AssistantSubjects.PatientKind, StreamingEnabled: false),
            new(AssistantSubjects.LegacyPatientAgentKey, AssistantSubjects.PatientKind, StreamingEnabled: false),
            new(AssistantSubjects.OperationsAgentKey, AssistantSubjects.PracticeKind, StreamingEnabled: true),
            new(AssistantSubjects.LegacyOperationsAgentKey, AssistantSubjects.PracticeKind, StreamingEnabled: true),
            new(AssistantSubjects.OperationsHelpAgentKey, AssistantSubjects.PracticeKind, StreamingEnabled: true)
        });
    }

    [Fact]
    public async Task Deleting_a_help_conversation_is_scoped_to_the_help_agent_key_and_not_the_assistant_key()
    {
        const string agentKey = AssistantSubjects.OperationsHelpAgentKey;
        // The route is selected by the owner's chosen mode; the stored scope must match that mode's agent key.
        AssistantContext context = OperationsContext() with { AgentKey = agentKey };
        Mock<IAssistantContextFactory> factory = new(MockBehavior.Strict);
        factory.Setup(item => item.CreateOperationsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), agentKey)).ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);
        AgentConversationScope? scope = null;
        sender.Setup(item => item.Send(It.IsAny<DeleteAgentConversation>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<AgentConversationOutcome>, CancellationToken>((request, _) => scope = ((DeleteAgentConversation)request).Scope)
            .ReturnsAsync(AgentConversationOutcome.Succeeded);
        Guid conversationId = Guid.CreateVersion7();

        string operation = ClinicApiOperations.DeleteOperationsHelpConversation;
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton(factory.Object);
        builder.Services.AddSingleton(Mock.Of<Vitarish.Audit.Application.ISecurityAuditWriter>());
        builder.Services.AddSingleton(Mock.Of<Vitarish.Requests.Application.Abstractions.IRequestContext>());
        builder.Services.AddSingleton(sender.Object);
        using WebApplication app = builder.Build();
        _ = app.MapClinicApi();
        Endpoint endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
            .Single(candidate => candidate.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == operation);
        DefaultHttpContext http = new() { RequestServices = app.Services };
        http.Request.RouteValues["conversationId"] = conversationId.ToString();
        http.Response.Body = new MemoryStream();

        await endpoint.RequestDelegate!(http);
        http.Response.StatusCode.Should().Be(StatusCodes.Status204NoContent);
        scope!.AgentKey.Should().Be(AssistantSubjects.OperationsHelpAgentKey);
        scope.SubjectKind.Should().Be(AssistantSubjects.PracticeKind);
        scope.SubjectId.Should().Be(context.PracticeId, "the conversation was stored under the practice subject");
    }

    [Fact]
    public async Task The_stream_observer_reaches_the_assistant_run()
    {
        AssistantContext context = OperationsContext();
        Mock<IAssistantContextFactory> factory = new(MockBehavior.Strict);
        factory.Setup(item => item.CreateOperationsAsync(null, It.IsAny<CancellationToken>(), null)).ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);
        sender.Setup(item => item.Send(It.IsAny<RunAssistant>(), It.IsAny<CancellationToken>())).ReturnsAsync(Success(context));
        IAgentTurnObserver observer = new Mock<IAgentTurnObserver>().Object;

        _ = await Endpoint(factory.Object, sender.Object).RunAsync(
            new(AssistantSubjects.OperationsAgentKey, AssistantSubjects.PracticeKind, "practice", "list", null, observer), CancellationToken.None);

        sender.Verify(item => item.Send(It.Is<RunAssistant>(request => ReferenceEquals(request.Observer, observer)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task The_help_entry_runs_with_its_own_agent_key_and_only_for_the_practice_subject()
    {
        AssistantContext context = OperationsContext();
        Mock<IAssistantContextFactory> factory = new(MockBehavior.Strict);
        factory.Setup(item => item.CreateOperationsAsync(null, It.IsAny<CancellationToken>(), null)).ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);
        sender.Setup(item => item.Send(It.IsAny<RunAssistant>(), It.IsAny<CancellationToken>())).ReturnsAsync(Success(context));
        AssistantConversationEndpoint endpoint = Endpoint(factory.Object, sender.Object);

        AgentConversationEndpointResult help = await endpoint.RunAsync(
            new(AssistantSubjects.OperationsHelpAgentKey, AssistantSubjects.PracticeKind, "practice", "how do shifts work", null), CancellationToken.None);
        AgentConversationEndpointResult patient = await endpoint.RunAsync(
            new(AssistantSubjects.OperationsHelpAgentKey, AssistantSubjects.PatientKind, Guid.NewGuid().ToString(), "how do shifts work", null), CancellationToken.None);

        help.Outcome.Should().Be(AgentConversationOutcome.Succeeded);
        sender.Verify(item => item.Send(
            It.Is<RunAssistant>(request => AssistantSubjects.IsOperationsHelp(request.Context)), It.IsAny<CancellationToken>()), Times.Once);
        patient.Outcome.Should().Be(AgentConversationOutcome.NotFound);
    }

    [Fact]
    public async Task The_help_entry_is_not_available_to_roles_outside_the_operations_scope()
    {
        AssistantContext context = OperationsContext() with { Role = "Patient" };
        Mock<IAssistantContextFactory> factory = new(MockBehavior.Strict);
        factory.Setup(item => item.CreateOperationsAsync(null, It.IsAny<CancellationToken>(), null)).ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);

        AgentConversationEndpointResult result = await Endpoint(factory.Object, sender.Object).RunAsync(
            new(AssistantSubjects.OperationsHelpAgentKey, AssistantSubjects.PracticeKind, "practice", "how do shifts work", null), CancellationToken.None);

        result.Outcome.Should().Be(AgentConversationOutcome.NotFound);
    }

    [Theory]
    [InlineData(null, "کدام نوع عمل؟ عمل عمومی، چشم")]
    [InlineData("کدام نوع عمل؟", "کدام نوع عمل؟ عمل عمومی، چشم")]
    [InlineData("بیمار پیدا شد. کدام نوع عمل؟ عمل عمومی یا چشم؟", "بیمار پیدا شد. کدام نوع عمل؟ عمل عمومی یا چشم؟")]
    [InlineData("بیمار پیدا شد.", "بیمار پیدا شد. کدام نوع عمل؟ عمل عمومی، چشم")]
    public async Task Voice_speaks_the_validated_question_and_each_label_once_and_keeps_the_conversation(
        string? text, string expected)
    {
        AssistantContext context = OperationsContext() with { Locale = "fa-IR" };
        AgentInteractiveQuestion question = new("کدام نوع عمل؟",
            [new("general-choice", "عمل عمومی"), new("eye-choice", "چشم")], 1);
        const string answer = "عمل عمومی";
        const string response = "نوع عمل انتخاب شد.";
        Mock<IAssistantVoiceContextFactory> contexts = new(MockBehavior.Strict);
        contexts.Setup(item => item.CreateVoiceOperationsAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(context with { IsNewConversation = true });
        contexts.Setup(item => item.CreateVoiceOperationsAsync(context.ConversationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);
        sender.Setup(item => item.Send(It.Is<RunAssistant>(request => request.Context.IsVoice && request.Context.IsNewConversation),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Success(context) with
            {
                Messages = text is null ? [] : [new(AssistantMessageKind.MissingInformationRequest, text)],
                Question = question
            });
        sender.Setup(item => item.Send(It.Is<RunAssistant>(request => request.Context.IsVoice && !request.Context.IsNewConversation
                && request.Context.ConversationId == context.ConversationId && request.Input.Message == answer),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Success(context) with { Messages = [new(AssistantMessageKind.AssistantMessage, response)] });
        AssistantConversationEndpoint endpoint = new(Mock.Of<IAssistantContextFactory>(), contexts.Object, sender.Object, Mock.Of<IAgentConversationStore>(), TimeProvider.System);

        VoiceReply first = await endpoint.AskAsync(null, null, "عمل ثبت کن", default);
        first.Answer.Should().Be(expected);
        first.RequiresChat.Should().BeFalse();
        first.Actions.Should().BeEmpty();
        first.Proposals.Should().BeEmpty();

        VoiceReply second = await endpoint.AskAsync(null, first.ConversationId, answer, default);
        second.ConversationId.Should().Be(first.ConversationId);
        second.Answer.Should().Be(response);
        second.Actions.Should().BeEmpty();
        contexts.VerifyAll();
        sender.VerifyAll();
    }

    [Fact]
    public async Task Voice_omits_raw_payloads_candidate_tokens_and_machine_identifiers_from_clarification()
    {
        AssistantContext context = OperationsContext();
        const string token = "opaque-patient-reference";
        const string prompt = "Which procedure?";
        Mock<IAssistantVoiceContextFactory> contexts = new(MockBehavior.Strict);
        contexts.Setup(item => item.CreateVoiceOperationsAsync(null, It.IsAny<CancellationToken>())).ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);
        sender.Setup(item => item.Send(It.IsAny<RunAssistant>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Success(context) with
            {
                Messages =
                [
                    new(AssistantMessageKind.InformationalToolResult, JsonSerializer.Serialize(new { reference = token })),
                    new(AssistantMessageKind.AssistantMessage, $"Patient {token}"),
                    new(AssistantMessageKind.AssistantMessage, $"Record {Guid.NewGuid():D}"),
                    new(AssistantMessageKind.MissingInformationRequest, prompt)
                ],
                Candidates = [new(token, "Test patient", null, string.Empty, string.Empty)],
                Question = new(prompt, [new("type-one", "General"), new("type-two", "Eye")], 1)
            });
        AssistantConversationEndpoint endpoint = new(Mock.Of<IAssistantContextFactory>(), contexts.Object, sender.Object, Mock.Of<IAgentConversationStore>(), TimeProvider.System);

        VoiceReply reply = await endpoint.AskAsync(null, null, "Schedule surgery", default);

        reply.Answer.Should().Be("Which procedure? General, Eye");
        reply.RequiresChat.Should().BeTrue();
    }

    [Theory]
    [InlineData(-3, true)]
    [InlineData(-10, false)]
    [InlineData(null, false)]
    public async Task Voice_resume_requires_a_recent_row_in_its_own_scope(int? minutes, bool allowed)
    {
        DateTimeOffset now = DateTimeOffset.UnixEpoch.AddDays(1);
        Mock<TimeProvider> time = new();
        time.Setup(value => value.GetUtcNow()).Returns(now);
        Guid id = Guid.NewGuid();
        AssistantContext context = OperationsContext() with { ConversationId = id.ToString("N") };
        Mock<IAssistantVoiceContextFactory> contexts = new(MockBehavior.Strict);
        contexts.Setup(item => item.CreateVoiceOperationsAsync(context.ConversationId, default)).ReturnsAsync(context);
        AgentConversationScope scope = AssistantSubjects.ConversationScope(context with { IsVoice = true });
        Mock<IAgentConversationStore> store = new(MockBehavior.Strict);
        store.Setup(item => item.GetDisplayAsync(id, scope, default)).ReturnsAsync(minutes is int offset
            ? new AgentConversationDisplay(id, "Voice", null, now.AddMinutes(offset), now.AddMinutes(offset), string.Empty)
            : null);
        VoiceAssistant voice = new(Mock.Of<IAssistantContextFactory>(), contexts.Object, Mock.Of<ISender>(), store.Object, time.Object);

        if (allowed)
            (await voice.AuthorizeAsync(null, context.ConversationId, default)).Should().Be(new VoiceIdentity(context.PracticeId, context.AuthenticatedUserId));
        else
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => voice.AuthorizeAsync(null, context.ConversationId, default));
        store.VerifyAll();
    }

    [Fact]
    public async Task Voice_requires_the_tenant_owner_even_when_platform_operations_are_available()
    {
        Mock<IAssistantContextFactory> factory = new(MockBehavior.Strict);
        Mock<IAssistantVoiceContextFactory> voiceContexts = new(MockBehavior.Strict);
        voiceContexts.Setup(item => item.CreateVoiceOperationsAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(OperationsContext() with { Role = AssistantOperationsScope.PlatformAdminRole });
        VoiceAssistant voice = new(factory.Object, voiceContexts.Object, Mock.Of<ISender>(), Mock.Of<IAgentConversationStore>(), TimeProvider.System);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => voice.AuthorizeAsync(Guid.NewGuid(), null, default));
    }

    [Fact]
    public async Task Voice_checks_the_route_patient_context_against_the_verified_owner_before_running()
    {
        AssistantContext owner = OperationsContext();
        Guid patientId = Guid.NewGuid();
        AssistantContext patient = owner with { PatientId = patientId, SubjectKind = AssistantSubjects.PatientKind };
        AssistantContext resolvedPatient = patient;
        Mock<IAssistantContextFactory> contexts = new(MockBehavior.Strict);
        contexts.Setup(item => item.CreateAsync(patientId, owner.ConversationId, default, null))
            .ReturnsAsync(() => resolvedPatient);
        Mock<IAssistantVoiceContextFactory> voiceContexts = new(MockBehavior.Strict);
        voiceContexts.Setup(item => item.CreateVoiceOperationsAsync(owner.ConversationId, default)).ReturnsAsync(owner);
        Mock<ISender> sender = new(MockBehavior.Strict);
        VoiceAssistant voice = new(contexts.Object, voiceContexts.Object, sender.Object, Mock.Of<IAgentConversationStore>(), TimeProvider.System);

        foreach (AssistantContext changed in new[]
        {
            patient with { PracticeId = "other-practice" },
            patient with { AuthenticatedUserId = "other-user" },
            patient with { PatientId = Guid.NewGuid() },
            patient with { SubjectKind = AssistantSubjects.PracticeKind }
        })
        {
            resolvedPatient = changed;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                () => voice.AskAsync(patientId, owner.ConversationId, "List appointments", default));
        }

        sender.VerifyNoOtherCalls();
        resolvedPatient = patient;
        sender.Setup(item => item.Send(It.Is<RunAssistant>(request =>
            request.Context.PatientId == patientId && request.Context.IsVoice), default)).ReturnsAsync(Success(patient));
        var (result, _) = await voice.AskAsync(patientId, owner.ConversationId, "List appointments", default);
        result.Outcome.Should().Be(AssistantRunOutcome.Succeeded);
    }

    [Fact]
    public async Task Voice_challenges_only_the_same_reviewed_action_in_the_current_scope()
    {
        AssistantContext context = OperationsContext();
        Mock<IAssistantVoiceContextFactory> voiceContexts = new(MockBehavior.Strict);
        voiceContexts.Setup(item => item.CreateVoiceOperationsAsync(context.ConversationId, default)).ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);
        VoiceAssistant voice = new(Mock.Of<IAssistantContextFactory>(), voiceContexts.Object, sender.Object, Mock.Of<IAgentConversationStore>(), TimeProvider.System);
        AssistantAction original = new(Guid.NewGuid(), "run", context.ConversationId, context.PatientId,
            context.PracticeId, context.AuthenticatedUserId, "capability", "action", Guid.NewGuid(), "{}",
            AssistantActionStatus.Proposed, DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue,
            SubjectKind: context.SubjectKind, ActionPolicyRevision: 1);
        AssistantAction candidate = original;
        AssistantAction current = original;
        sender.Setup(item => item.Send(It.IsAny<RunAssistant>(), default))
            .ReturnsAsync(() => new AssistantResult(original.AgentRunId, context.ConversationId, [], [candidate]));
        sender.Setup(item => item.Send(It.Is<GetAssistantAction>(r => r.Context.IsVoice && r.ActionId == original.ActionId), default))
            .ReturnsAsync(() => new AssistantActionResult(AssistantActionOutcome.Succeeded, current));

        candidate = original with { RequestedByUserId = "other-user" };
        (await voice.AskAsync(null, context.ConversationId, "Prepare a change", default)).Proposals.Should().BeEmpty();
        sender.Verify(item => item.Send(It.IsAny<GetAssistantAction>(), default), Times.Never);
        candidate = original;
        foreach (AssistantAction changed in new[]
        {
            original with { ActionId = Guid.NewGuid() },
            original with { PracticeId = "other-practice" },
            original with { PatientId = Guid.NewGuid() },
            original with { SubjectKind = AssistantSubjects.PatientKind },
            original with { RequestedByUserId = "other-user" },
            original with { ConversationId = "other-conversation" },
            original with { ActionPolicyRevision = 2 },
            original with { ActionType = "other-action" },
            original with { Status = AssistantActionStatus.Confirming }
        })
        {
            current = changed;
            (await voice.AskAsync(null, context.ConversationId, "Prepare a change", default)).Proposals.Should().BeEmpty();
        }

        current = original;
        (await voice.AskAsync(null, context.ConversationId, "Prepare a change", default)).Proposals
            .Should().ContainSingle(proposal => proposal.Id == original.ActionId);
    }

    [Fact]
    public async Task Voice_confirmation_rechecks_the_exact_proposal_and_scope_before_commit()
    {
        AssistantContext context = OperationsContext();
        Mock<IAssistantContextFactory> factory = new(MockBehavior.Strict);
        Mock<IAssistantVoiceContextFactory> voiceContexts = new(MockBehavior.Strict);
        voiceContexts.Setup(item => item.CreateVoiceOperationsAsync(context.ConversationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);
        VoiceAssistant voice = new(factory.Object, voiceContexts.Object, sender.Object, Mock.Of<IAgentConversationStore>(), TimeProvider.System);
        VoiceProposal proposal = new(Guid.NewGuid(), "Review", "{}", 1);
        AssistantAction original = new(proposal.Id, "run", context.ConversationId, context.PatientId,
            context.PracticeId, context.AuthenticatedUserId, "capability", "action", Guid.NewGuid(), proposal.Review,
            AssistantActionStatus.Proposed, DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue,
            SubjectKind: context.SubjectKind, ActionPolicyRevision: proposal.Revision);
        AssistantAction current = original;
        sender.Setup(item => item.Send(It.Is<GetAssistantAction>(r => r.Context.IsVoice && r.ActionId == proposal.Id),
            It.IsAny<CancellationToken>())).ReturnsAsync(() => new AssistantActionResult(AssistantActionOutcome.Succeeded, current));
        foreach (AssistantAction changed in new[]
        {
            original with { PatientId = Guid.NewGuid() }, original with { PracticeId = "other" },
            original with { ConversationId = "other" }, original with { RequestedByUserId = "other" },
            original with { ActionPolicyRevision = 2 }, original with { ReviewPayload = "[]" },
            original with { Status = AssistantActionStatus.Confirming }, original with { Status = AssistantActionStatus.Completed }
        })
        {
            current = changed;
            Assert.False(await voice.ConfirmAsync(null, context.ConversationId, proposal, default));
        }
        current = original;
        sender.Setup(item => item.Send(It.Is<ConfirmAssistantAction>(r => r.Context.IsVoice && r.ActionId == proposal.Id),
            It.IsAny<CancellationToken>())).ReturnsAsync(new AssistantActionResult(AssistantActionOutcome.Succeeded,
                original with { Status = AssistantActionStatus.Completed }));
        Assert.True(await voice.ConfirmAsync(null, context.ConversationId, proposal, default));
    }

    [Fact]
    public async Task Voice_old_booking_without_complete_review_returns_a_safe_recovery_message()
    {
        AssistantContext context = OperationsContext();
        OperationsActionReview review = new(
            OperationsActionReview.BookAppointmentActionType,
            Guid.Parse("018f47c2-a6b7-7000-8000-0000000000bb"),
            new OperationsPatientReview("Sara Example", "***1234", "0912***1234"),
            null, null, null, null, null, null, DateTimeOffset.UtcNow.AddMinutes(10));
        AssistantAction oldAction = new(
            review.ActionId,
            "run-1",
            "voice-conversation",
            Guid.Empty,
            context.PracticeId,
            context.AuthenticatedUserId,
            "Operations",
            OperationsActionReview.BookAppointmentActionType,
            review.ActionId,
            JsonSerializer.Serialize(review),
            AssistantActionStatus.Proposed,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMinutes(10),
            SubjectKind: AssistantSubjects.PracticeKind,
            ActionPolicyRevision: 1)
        {
            ToolCallId = "call-1",
            ToolName = ClinicAssistantActionToolNames.PrepareBookAppointment
        };
        Mock<IAssistantContextFactory> contexts = new(MockBehavior.Strict);
        Mock<IAssistantVoiceContextFactory> voiceContexts = new(MockBehavior.Strict);
        voiceContexts.Setup(factory => factory.CreateVoiceOperationsAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(context);
        Mock<ISender> sender = new(MockBehavior.Strict);
        sender.Setup(item => item.Send(It.IsAny<RunAssistant>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AssistantResult("run-1", "voice-conversation", [], [oldAction]));
        sender.Setup(item => item.Send(
                It.Is<GetAssistantAction>(request => request.ActionId == oldAction.ActionId),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AssistantActionResult(AssistantActionOutcome.Succeeded, oldAction));
        VoiceAssistant voice = new(contexts.Object, voiceContexts.Object, sender.Object, Mock.Of<IAgentConversationStore>(), TimeProvider.System);

        (AssistantResult result, VoiceProposal[] proposals) = await voice.AskAsync(null, null, "book an appointment", default);

        proposals.Should().BeEmpty();
        result.Messages.Should().Contain(message =>
            message.Kind == AssistantMessageKind.AssistantMessage &&
            message.Content == AppointmentActionReviewProjector.BookingRecoveryMessage(context));
        sender.VerifyAll();
        voiceContexts.VerifyAll();
    }

    private static AssistantContext OperationsContext() => new(
        "practice-1", Guid.Empty, "user-1", new HashSet<string>(), "TenantOwner",
        "en-US", "UTC", "018f47c2-a6b7-7000-8000-000000000001", SubjectKind: "practice");

    private static AssistantConversationEndpoint Endpoint(IAssistantContextFactory contextFactory, ISender sender) =>
        new(contextFactory, new Mock<IAssistantVoiceContextFactory>(MockBehavior.Strict).Object, sender, Mock.Of<IAgentConversationStore>(), TimeProvider.System);

    private static AssistantResult Success(AssistantContext context) => new(
        "run-1", context.ConversationId, [], []);
}
