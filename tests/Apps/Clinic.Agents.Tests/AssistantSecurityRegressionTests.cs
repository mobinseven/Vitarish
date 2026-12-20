using System.Text.Json;
using FluentAssertions;
using MediatR;
using Moq;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Actions;
using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Clinic.Application.Assistant.Policies;
using Vitarish.Intelligence.Agents;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Intelligence.Application.PreparedActions;
using Vitarish.Intelligence.Domain.PreparedActions;
using Xunit;

namespace Vitarish.Clinic.Agents.Tests;

public sealed class AssistantSecurityRegressionTests
{
    private static readonly Guid PatientId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public void Patient_scope_is_server_bound_even_when_user_input_requests_another_patient()
    {
        AssistantContext context = PatientContext();
        AssistantCompositionContext composition = new(context, [], DateTimeOffset.Parse("2030-01-01T10:00:00Z"));
        AgentProfileComposer<AssistantCompositionContext> composer = Composer([]);
        ComposedAgentManifest<AssistantCompositionContext> manifest = composer.Compose(
            new ClinicPatientAssistantProfile(composition, new("test-model")), composition,
            _ => new AgentExposureDecision(true, "enabled"));

        manifest.Definition.Instructions.Should()
            .Contain("opaque server-bound reference")
            .And.Contain("model or user input cannot change or override it")
            .And.NotContain(PatientId.ToString("D"));
    }

    [Fact]
    public void Capabilities_without_all_required_permissions_are_not_composed()
    {
        TestCapability readable = new("Readable", ["Patient.Read"], [new TestTool("read_patient")]);
        TestCapability billing = new("Billing", ["Billing.Read"], [new TestTool("read_billing")]);
        AssistantCapabilityRegistry registry = new(
            [readable, billing],
            new AssistantAuthorizationPolicy(),
            new AssistantToolAvailabilityPolicy(),
            []);

        registry.GetAvailable(PatientContext(new HashSet<string> { "Patient.Read" }))
            .Select(capability => capability.Name)
            .Should().Equal("Readable");
    }

    [Fact]
    public void PlatformAdmin_bypasses_action_permissions_consistently_with_capabilities()
    {
        AssistantActionPolicy policy = AssistantActionPolicies.Direct(
            "read_sensitive_workspace", "operations", ["Workspace.Sensitive.Read"]);

        policy.Authorizes(PatientContext(role: "PlatformAdmin")).Should().BeTrue();
    }

    [Fact]
    public void Voice_mode_survives_the_signed_callback_round_trip_and_keeps_direct_actions_hidden()
    {
        DateTimeOffset now = DateTimeOffset.Parse("2030-01-01T10:00:00Z");
        FixedTimeProvider time = new(now);
        AssistantExecutionContextFactory contextFactory = new(time);
        AssistantActionPolicy directPolicy = AssistantActionPolicies.Direct(
            "test_direct_action", "test-workflow", [], toolNames: ["test_direct_tool"]);
        TestCapability capability = new(
            "DirectActions", [], [new TestTool("test_direct_tool")], ActionPoliciesOverride: [directPolicy]);

        AgentExecutionContext VoiceCallbackContext(AssistantContext context)
        {
            AgentExecutionContext created = contextFactory.Create(context);
            Dictionary<string, string> metadata = new(created.Metadata!, StringComparer.Ordinal)
            {
                [AgentRuntimeExecutionEnvelope.CorrelationIdMetadataKey] = created.ExecutionId
            };
            AgentExecutionContext conversationContext = created with { Metadata = metadata };
            AgentRuntimeExecutionEnvelope envelope = AgentRuntimeExecutionEnvelope.FromContext(
                conversationContext,
                now.AddMinutes(5));
            envelope.IsVoice.Should().Be(context.IsVoice);
            return envelope.ToExecutionContext();
        }

        AssistantContext voiceContext = PatientContext() with { IsVoice = true };
        AssistantContext rebuiltVoice = RoundTrip(voiceContext);

        rebuiltVoice.IsVoice.Should().BeTrue();
        directPolicy.Authorizes(rebuiltVoice).Should().BeFalse();
        AssistantCompositionContext voiceComposition = new(rebuiltVoice, [capability], now);
        AgentCapabilityContribution voiceContribution = new AssistantCapabilityPack(capability.Name).CreateContribution(voiceComposition);
        voiceContribution.Tools.Should().BeEmpty();
        voiceContribution.ActionTypes.Should().BeEmpty();
        AssistantPolicyInstructions.Create(voiceComposition, dynamicTime: false)
            .Should().Contain("prepare_and_confirm_only")
            .And.NotContain(directPolicy.ActionType)
            .And.NotContain("direct_allowlist_only_else_confirm");

        AssistantContext chatContext = PatientContext() with
        {
            PatientId = Guid.Empty,
            SubjectKind = "practice",
            Role = "Owner"
        };
        AssistantContext rebuiltChat = RoundTrip(chatContext);
        rebuiltChat.IsVoice.Should().BeFalse();
        directPolicy.Authorizes(rebuiltChat).Should().BeTrue();
        AssistantCompositionContext chatComposition = new(rebuiltChat, [capability], now);
        AgentCapabilityContribution chatContribution = new AssistantCapabilityPack(capability.Name).CreateContribution(chatComposition);
        chatContribution.Tools.Should().ContainSingle();
        chatContribution.ActionTypes.Should().ContainSingle().Which.Should().Be(directPolicy.ActionType);
        AssistantPolicyInstructions.Create(chatComposition, dynamicTime: false)
            .Should().Contain("direct_allowlist_only_else_confirm")
            .And.Contain(directPolicy.ActionType);

        AssistantContext RoundTrip(AssistantContext context) =>
            contextFactory.ValidateAndRebuild(context, VoiceCallbackContext(context));
    }

    [Fact]
    public async Task Action_policy_authorization_controls_mutation_exposure_and_dispatch()
    {
        TestPreparationTool preparation = new(Guid.NewGuid());
        AppointmentsAssistantCapability capability = new([preparation]);
        AssistantActionPolicy actionPolicy = capability.ActionPolicies.Single(policy =>
            policy.ToolNames.Contains(preparation.Definition.Name));
        string createPermission = actionPolicy.RequiredPermissions.Single();
        HashSet<string> permissions = new(capability.RequiredPermissions, StringComparer.Ordinal);
        AssistantContext context = PatientContext(permissions);
        AssistantCompositionContext composition = new(context, [capability], DateTimeOffset.Parse("2030-01-01T10:00:00Z"));
        AssistantCapabilityPack pack = new(capability.Name);

        AgentCapabilityContribution contribution = pack.CreateContribution(composition);

        contribution.Tools.Should().BeEmpty();
        contribution.ActionTypes.Should().BeEmpty();
        AssistantPolicyInstructions.Create(composition, dynamicTime: false)
            .Should().NotContain(actionPolicy.ActionType);

        AssistantCapabilityRegistry registry = new(
            [capability],
            new AssistantAuthorizationPolicy(),
            new AssistantToolAvailabilityPolicy(),
            [new TestCommitter(actionPolicy.ActionType, actionPolicy.OwningWorkflow)]);
        AssistantToolDispatcher dispatcher = new(registry);
        AgentExecutionContext execution = Execution(context, "run-1");
        Dictionary<string, string> toolCapabilities = new() { [preparation.Definition.Name] = capability.Name };
        dispatcher.CreateGuardedTools(context, execution, [preparation], toolCapabilities).Should().BeEmpty();

        permissions.Add(createPermission);
        AgentCapabilityContribution authorizedContribution = pack.CreateContribution(composition);
        authorizedContribution.Tools.Should().ContainSingle();
        authorizedContribution.ActionTypes.Should().ContainSingle().Which.Should().Be(actionPolicy.ActionType);
        AssistantPolicyInstructions.Create(composition, dynamicTime: false)
            .Should().Contain(actionPolicy.ActionType);
        IAgentTool guarded = dispatcher.CreateGuardedTools(context, execution, [preparation], toolCapabilities).Single();
        AgentToolCall call = new("call-1", preparation.Definition.Name, "{}");

        AgentToolResult result = await guarded.ExecuteAsync(call, execution);

        result.IsError.Should().BeFalse();
        preparation.ExecutionCount.Should().Be(1);

        permissions.Remove(createPermission);
        await FluentActions.Invoking(() => guarded.ExecuteAsync(call, execution))
            .Should().ThrowAsync<UnauthorizedAccessException>();
        preparation.ExecutionCount.Should().Be(1);
    }

    [Fact]
    public async Task Patient_tool_dispatch_rejects_a_callback_for_another_patient()
    {
        AssistantContext context = PatientContext();
        AgentExecutionContext trustedExecution = Execution(context, "run-1");
        TestTool handler = new("patient_read");
        IAgentTool guarded = new AssistantToolDispatcher(TestRegistry())
            .CreateGuardedTools(
                context,
                trustedExecution,
                [handler],
                new Dictionary<string, string> { [handler.Definition.Name] = "Readable" })
            .Single();

        Func<Task> execute = () => guarded.ExecuteAsync(
            new AgentToolCall("call-1", "patient_read", "{}"),
            trustedExecution with
            {
                Metadata = new Dictionary<string, string>(trustedExecution.Metadata!)
                {
                    ["patientId"] = Guid.NewGuid().ToString("D")
                }
            });

        await execute.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*not correlated*");
        handler.ExecutionCount.Should().Be(0);
    }

    [Fact]
    public async Task Tool_dispatch_validates_declared_schema_before_execution()
    {
        AssistantContext context = PatientContext();
        AgentExecutionContext execution = Execution(context, "run-1");
        TestTool handler = new(
            "appointments_list",
            """{"type":"object","additionalProperties":false,"required":["range"],"properties":{"range":{"type":"string"}}}""");
        IAgentTool guarded = new AssistantToolDispatcher(TestRegistry())
            .CreateGuardedTools(
                context, execution, [handler],
                new Dictionary<string, string> { [handler.Definition.Name] = "Appointments" })
            .Single();

        AgentToolResult invalid = await guarded.ExecuteAsync(
            new AgentToolCall("call-1", "appointments_list", "{}"), execution);
        invalid.IsError.Should().BeTrue();
        invalid.Output.Should().Contain("missing a required property");
        handler.ExecutionCount.Should().Be(0);
    }

    [Fact]
    public async Task Direct_execution_requires_an_explicit_direct_allowlist_policy()
    {
        AssistantContext context = new(
            "practice-1", Guid.Empty, "user-1", new HashSet<string>(), "TenantOwner", "en-US", "UTC", "conversation-1",
            SubjectKind: "practice");
        AgentExecutionContext execution = Execution(context, "run-1");
        TestTool handler = new("operations_activate_shift");
        TestCapability capability = new(
            "Operations",
            [],
            [handler],
            ActionPoliciesOverride:
            [AssistantActionPolicies.Direct(
                "activate_shift", "operations", [], ["TenantOwner"], [handler.Definition.Name])]);
        AssistantCapabilityRegistry registry = new(
            [capability],
            new AssistantAuthorizationPolicy(),
            new AssistantToolAvailabilityPolicy(),
            []);
        IAgentTool guarded = new AssistantToolDispatcher(registry)
            .CreateGuardedTools(
                context,
                execution,
                [handler],
                new Dictionary<string, string> { [handler.Definition.Name] = capability.Name })
            .Single();

        AgentToolResult result = await guarded.ExecuteAsync(
            new AgentToolCall("call-1", handler.Definition.Name, "{}"), execution);

        result.IsError.Should().BeFalse();
        handler.ExecutionCount.Should().Be(1);
    }

    [Fact]
    public void Prepared_action_without_a_committer_fails_registration()
    {
        TestPreparationTool handler = new(Guid.NewGuid());
        TestCapability capability = new("Appointments", [], [handler], ["create_appointment"]);

        FluentActions.Invoking(() => new AssistantCapabilityRegistry(
                [capability],
                new AssistantAuthorizationPolicy(),
                new AssistantToolAvailabilityPolicy(),
                []))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*has no committer*");
    }

    [Fact]
    public async Task Prepared_action_rejects_a_non_preparation_handler()
    {
        AssistantContext context = PatientContext();
        AgentExecutionContext execution = Execution(context, "run-1");
        TestPreparationTool registeredHandler = new(Guid.NewGuid());
        TestTool handler = new("prepare_appointment");
        TestCapability capability = new("Appointments", [], [registeredHandler], ["create_appointment"]);
        AssistantCapabilityRegistry registry = new(
            [capability],
            new AssistantAuthorizationPolicy(),
            new AssistantToolAvailabilityPolicy(),
            [new TestCommitter("create_appointment", "Appointments")]);
        IAgentTool guarded = new AssistantToolDispatcher(registry)
            .CreateGuardedTools(
                context,
                execution,
                [handler],
                new Dictionary<string, string> { [handler.Definition.Name] = capability.Name })
            .Single();

        Func<Task> execute = () => guarded.ExecuteAsync(
            new AgentToolCall("call-1", handler.Definition.Name, "{}"), execution);

        await execute.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*must be prepared*");
        handler.ExecutionCount.Should().Be(0);
    }

    [Fact]
    public void Capability_registration_rejects_a_prepared_action_with_a_non_preparation_tool()
    {
        TestTool handler = new("prepare_appointment");
        TestCapability capability = new("Appointments", [], [handler], ["create_appointment"]);

        FluentActions.Invoking(() => new AssistantCapabilityRegistry(
                [capability],
                new AssistantAuthorizationPolicy(),
                new AssistantToolAvailabilityPolicy(),
                [new TestCommitter("create_appointment", "Appointments")]))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*must reference a preparation tool*");
    }

    [Fact]
    public async Task Prepared_actions_are_collected_and_saved_during_the_runtime_callback()
    {
        Guid proposalId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        TestPreparationTool preparationTool = new(proposalId);
        TestCapability capability = new("Appointments", [], [preparationTool], ["create_appointment"]);
        RecordingActionStore actionStore = new();
        RecordingSender sender = new();
        AssistantRuntime runtime = Runtime(sender, actionStore, [capability]);

        AssistantResult result = await runtime.RunAsync(
            PatientContext(), new AssistantInput("prepare an appointment"), CancellationToken.None);

        result.Actions.Should().ContainSingle().Which.ActionId.Should().Be(proposalId);
        PreparedAction saved = actionStore.Saved.Should().ContainSingle().Which;
        saved.ActionId.Should().Be(proposalId);
        saved.AgentKey.Should().Be(AssistantSubjects.PatientAgentKey);
        saved.ScopeId.Should().Be("practice-1");
        saved.SubjectKind.Should().Be(AssistantSubjects.PatientKind);
        saved.SubjectId.Should().Be(PatientId.ToString("D"));
        saved.RequestedByUserId.Should().Be("user-1");
        saved.Status.Should().Be(PreparedActionStatus.Proposed);
        sender.CallbackCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task A_mixed_turn_saves_valid_actions_and_shows_each_target_failure_once()
    {
        Guid valid = Guid.NewGuid();
        Guid firstCancellation = Guid.NewGuid();
        Guid booking = Guid.NewGuid();
        Guid secondCancellation = Guid.NewGuid();
        const string capabilityName = AssistantCapabilityKeys.Operations;
        TestOperationsPreparationTool[] tools =
        [
            new(ClinicAssistantActionToolNames.PrepareCreateShift, OperationsActionReview.CreateShiftActionType),
            new(OperationsActionReview.PrepareCancelAppointmentToolName, OperationsActionReview.CancelAppointmentActionType),
            new(ClinicAssistantActionToolNames.PrepareBookAppointment, OperationsActionReview.BookAppointmentActionType)
        ];
        TestCapability capability = new(capabilityName, [], tools,
            ActionPoliciesOverride: tools.Select(tool => AssistantActionPolicies.Prepare(tool.ActionType,
                OperationsActionReview.AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole],
                [tool.Definition.Name])).ToArray());
        RecordingSender sender = new(toolExecutions:
        [
            new(tools[1].Definition.Name, firstCancellation.ToString("D"), "{}"),
            new(tools[0].Definition.Name, valid.ToString("D"), "{}"),
            new(tools[2].Definition.Name, booking.ToString("D"), "{}"),
            new(tools[1].Definition.Name, secondCancellation.ToString("D"), "{}")
        ]);
        Mock<IAppointmentSchedulingAgentCapability> scheduling = new(MockBehavior.Strict);
        scheduling.Setup(item => item.GetPreparedProposalAsync(It.IsAny<AgentSchedulingContext>(),
                AgentSchedulingOperation.BookAppointment, booking, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentSchedulingResult<AgentSchedulingProposal>(AgentSchedulingStatus.NotFound));
        RecordingActionStore store = new();
        AssistantRuntime runtime = Runtime(sender, store, [capability], new AppointmentActionReviewProjector(scheduling.Object, null!, null!));
        AssistantContext context = PatientContext(role: AssistantOperationsScope.TenantOwnerRole) with
        {
            PatientId = Guid.Empty,
            SubjectKind = AssistantSubjects.PracticeKind,
            IsVoice = true,
            Locale = "fa-IR"
        };

        AssistantResult result = await runtime.RunAsync(context, new AssistantInput("Prepare changes"), CancellationToken.None);

        result.Outcome.Should().Be(AssistantRunOutcome.Succeeded);
        store.Saved.Should().ContainSingle().Which.ActionId.Should().Be(valid);
        result.Actions.Should().ContainSingle().Which.ActionId.Should().Be(valid);
        result.Messages.Should().Equal(
            new AssistantMessage(AssistantMessageKind.MissingInformationRequest, AppointmentActionReviewProjector.RecoveryMessage(context)),
            new AssistantMessage(AssistantMessageKind.MissingInformationRequest, AppointmentActionReviewProjector.BookingRecoveryMessage(context)));
        scheduling.VerifyAll();
    }

    [Fact]
    public async Task Model_output_cannot_create_an_action_without_a_server_preparation()
    {
        RecordingActionStore actionStore = new();
        RecordingSender sender = new(includeToolExecution: false);
        AssistantRuntime runtime = Runtime(
            sender,
            actionStore,
            [new TestCapability("Appointments", [], [new TestPreparationTool(Guid.NewGuid())], ["create_appointment"])]);

        AssistantResult result = await runtime.RunAsync(
            PatientContext(), new AssistantInput("create it"), CancellationToken.None);

        result.Actions.Should().BeEmpty();
        actionStore.Saved.Should().BeEmpty();
    }

    private static AgentProfileComposer<AssistantCompositionContext> Composer(
        IReadOnlyCollection<IAssistantCapability> capabilities) =>
        new(new AgentCapabilityCatalog<AssistantCompositionContext>(
            AssistantCapabilityKeys.All
                .Concat(capabilities.Select(capability => capability.Name))
                .Distinct(StringComparer.Ordinal)
                .Select(key => (IAgentCapabilityPack<AssistantCompositionContext>)new AssistantCapabilityPack(key))));

    private static AssistantRuntime Runtime(
        RecordingSender sender,
        RecordingActionStore actionStore,
        IReadOnlyCollection<IAssistantCapability> capabilities,
        AppointmentActionReviewProjector? reviews = null) =>
        CreateRuntime(
            Composer(capabilities),
            new AssistantCapabilityRegistry(
                capabilities,
                new AssistantAuthorizationPolicy(),
                new AssistantToolAvailabilityPolicy(),
                capabilities
                    .SelectMany(capability => capability.ActionPolicies)
                    .Select(policy => new TestCommitter(policy.ActionType, policy.OwningWorkflow))
                    .ToArray()),
            sender,
            actionStore,
            reviews);

    private static AssistantRuntime CreateRuntime(
        AgentProfileComposer<AssistantCompositionContext> composer,
        AssistantCapabilityRegistry registry,
        ISender sender,
        IPreparedActionStore actionStore,
        AppointmentActionReviewProjector? reviews = null)
    {
        FixedTimeProvider time = new(DateTimeOffset.Parse("2030-01-01T10:00:00Z"));
        AssistantManifestComposer manifestComposer = new(
            composer,
            registry,
            new AssistantToolDispatcher(registry),
            new AssistantOptions("test-model"),
            new AssistantExecutionContextFactory(time));
        return new(
            new AssistantConversationRunner(
                manifestComposer,
                new AssistantResultParser(registry),
                sender,
                new PrepareAssistantActions(new PreparedActionLifecycle(actionStore, time), registry,
                    reviews ?? new AppointmentActionReviewProjector(null!, null!, null!), time),
                new Vitarish.Intelligence.Application.GuidedSurfaces.PresentedSurfaceCollector(new InMemoryPresentableResultStore())),
            new AssistantToolResolver(manifestComposer),
            manifestComposer);
    }

    private static AssistantContext PatientContext(IReadOnlySet<string>? permissions = null, string role = "Clinician") => new(
        "practice-1", PatientId, "user-1", permissions ?? new HashSet<string>(),
        role, "en-US", "UTC", "conversation-1");

    private static AssistantCapabilityRegistry TestRegistry() => new(
        [],
        new AssistantAuthorizationPolicy(),
        new AssistantToolAvailabilityPolicy(),
        []);

    private static AgentExecutionContext Execution(AssistantContext context, string runId) =>
        new(runId, new Dictionary<string, string>
        {
            ["practiceId"] = context.PracticeId,
            ["patientId"] = context.PatientId.ToString("D"),
            ["authenticatedUserId"] = context.AuthenticatedUserId,
            ["subjectKind"] = context.SubjectKind
        });

    private sealed record TestCapability(
        string Name,
        IReadOnlyCollection<string> Permissions,
        IReadOnlyCollection<IAgentTool> Tools,
        IReadOnlyCollection<string>? Actions = null,
        IReadOnlyCollection<AssistantActionPolicy>? ActionPoliciesOverride = null) : IAssistantCapability
    {
        public string Description => $"{Name} test capability";
        public string GetInstructions() => $"Use {Name}.";
        public IReadOnlySet<string> RequiredPermissions { get; } = Permissions.ToHashSet(StringComparer.Ordinal);
        public IReadOnlyCollection<AssistantActionPolicy> ActionPolicies { get; } = ActionPoliciesOverride ??
            (Actions ?? []).Select(action => AssistantActionPolicies.Prepare(
                action,
                Name,
                Permissions,
                toolNames: Tools.Select(tool => tool.Definition.Name))).ToArray();
        public IReadOnlyCollection<string> ActionTypes => ActionPolicies.Select(policy => policy.ActionType).ToArray();
        public bool IsAvailable(AssistantContext context) => true;
    }

    private class TestTool(
        string name,
        string schema = "{\"type\":\"object\",\"additionalProperties\":false}") : IAgentTool
    {
        public AgentToolDefinition Definition { get; } = new(name, name, schema);
        public int ExecutionCount { get; private set; }

        public Task<AgentToolResult> ExecuteAsync(
            AgentToolCall call,
            AgentExecutionContext context,
            CancellationToken cancellationToken = default)
        {
            ExecutionCount++;
            return Task.FromResult(new AgentToolResult(call.Id, "{}"));
        }
    }

    private sealed class TestCommitter(string actionType, string workflowKey) : IAssistantActionCommitter
    {
        public string ActionType => actionType;
        public string WorkflowKey => workflowKey;

        public Task<AssistantActionCommitResult> CommitAsync(
            AssistantAction action,
            AssistantContext context,
            CancellationToken cancellationToken) =>
            Task.FromResult(AssistantActionCommitResult.Completed("{}"));
    }

    private sealed class TestPreparationTool(Guid proposalId) : TestTool("prepare_appointment"), IAppointmentsAssistantTool, IAssistantPreparationTool
    {
        public AssistantPreparedAction? GetPreparedAction(AgentToolResult result) =>
            result.IsError ? null : new(
                "Appointments", "create_appointment", proposalId, "{\"proposal\":true}",
                DateTimeOffset.Parse("2030-01-01T11:00:00Z"));
    }

    private sealed class TestOperationsPreparationTool(string toolName, string actionType) : TestTool(toolName), IAssistantPreparationTool
    {
        public string ActionType { get; } = actionType;

        public AssistantPreparedAction GetPreparedAction(AgentToolResult result) =>
            new(AssistantCapabilityKeys.Operations, ActionType, Guid.Parse(result.CallId), "{}", null);
    }

    private sealed class RecordingSender(bool includeToolExecution = true, IReadOnlyList<AgentToolExecution>? toolExecutions = null) : ISender
    {
        public bool CallbackCompleted { get; private set; }

        public async Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        {
            RunAgentConversation conversation = request as RunAgentConversation
                ?? throw new InvalidOperationException("Unexpected request.");
            using JsonDocument reply = JsonDocument.Parse(toolExecutions is null
                ? """{"messages":[{"kind":"assistantMessage","content":"Prepared"}],"actions":[{"capability":"Appointments","actionType":"create_appointment","summary":"Appointment"}]}"""
                : """{"messages":[{"kind":"assistantMessage","content":"Prepared"}],"actions":[]}""");
            IReadOnlyList<AgentToolExecution> executions = toolExecutions ??
                (includeToolExecution ? [new("prepare_appointment", "call-1", "prepared")] : []);
            AgentRunResult run = new(true, null, reply.RootElement.Clone(), new(0, 0), TimeSpan.Zero, 1, executions.Count)
            {
                History = "history",
                ToolExecutions = executions
            };
            Guid conversationId = Guid.Parse("018f47c2-a6b7-7000-8000-000000000001");
            AgentConversationOutcome outcome = conversation.BeforeCommit is null
                ? AgentConversationOutcome.Succeeded
                : await conversation.BeforeCommit(conversationId, run, cancellationToken);
            CallbackCompleted = true;
            return (TResponse)(object)new RunAgentConversationResult(outcome, conversationId, run);
        }

        public Task<object?> Send(object request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        Task ISender.Send<TRequest>(TRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class RecordingActionStore : IPreparedActionStore
    {
        public List<PreparedAction> Saved { get; } = [];

        public Task SaveNewAsync(PreparedAction action, CancellationToken cancellationToken)
        {
            Saved.Add(action);
            return Task.CompletedTask;
        }

        public Task<StoredPreparedAction?> GetAsync(Guid actionId, CancellationToken cancellationToken) =>
            Task.FromResult(Saved.SingleOrDefault(action => action.ActionId == actionId) is { } action
                ? new StoredPreparedAction(action, "0")
                : null);

        public Task<bool> TryReplaceAsync(StoredPreparedAction current, PreparedAction next, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
