using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Vitarish.Clinic.Agents;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Clinic.Application.Assistant.Presentation;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Surgery;
using Vitarish.Intelligence.Agents;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Search.Agents;
using Vitarish.Clinic.Agents.Tests.Live;
using Xunit;

namespace Vitarish.Clinic.Agents.Tests;

public sealed class AssistantCompositionTests
{
    [Fact]
    public void Patient_and_operations_profiles_use_the_new_durable_keys()
    {
        ComposedAgentManifest<AssistantCompositionContext> patient = Compose(Context(), [new TestCapability("Appointments", [new TestTool("patient_tool")])]);
        ComposedAgentManifest<AssistantCompositionContext> operations = Compose(
            Context(subjectKind: "practice", patientId: Guid.Empty),
            [new TestCapability("Operations", [new TestTool("operations_tool")]),
                new TestCapability("Search", [new TestTool("search")])]);

        patient.Definition.Name.Should().Be("Clinic patient workspace");
        patient.Definition.Instructions.Should().Contain("opaque server-bound reference")
            .And.NotContain("11111111-1111-1111-1111-111111111111");
        patient.Tools.Select(tool => tool.Definition.Name).Should().Equal("patient_tool", "convert_calendar_date");
        operations.Definition.Name.Should().Be("Clinic operations workspace");
        operations.Tools.Select(tool => tool.Definition.Name).Should().Equal("operations_tool", "search", "convert_calendar_date");
        patient.CompatibilityKey.Should().NotBe(operations.CompatibilityKey);
        patient.Definition.Instructions.Should().NotContain("<current-utc>");
    }

    [Fact]
    public void The_service_registration_has_a_pack_for_every_capability_a_profile_names()
    {
        using ServiceProvider services = new ServiceCollection().AddAssistantComposition().BuildServiceProvider();
        AgentCapabilityCatalog<AssistantCompositionContext> catalog = services.GetRequiredService<AgentCapabilityCatalog<AssistantCompositionContext>>();

        AssistantCapabilityKeys.Patient.Concat(AssistantCapabilityKeys.OperationsProfile)
            .Where(key => !catalog.TryGet(key, out _))
            .Should().BeEmpty();
    }

    [Fact]
    public void Denied_capabilities_are_not_exposed_and_change_the_compatibility_key()
    {
        TestCapability capability = new("Appointments", [new TestTool("appointments")]);
        ComposedAgentManifest<AssistantCompositionContext> allowed = Compose(Context(), [capability], allow: true);
        ComposedAgentManifest<AssistantCompositionContext> denied = Compose(Context(), [capability], allow: false);

        allowed.Tools.Select(tool => tool.Definition.Name).Should().Equal("appointments", "convert_calendar_date");
        denied.Tools.Select(tool => tool.Definition.Name).Should().Equal("convert_calendar_date");
        allowed.CompatibilityKey.Should().NotBe(denied.CompatibilityKey);
    }

    [Fact]
    public void The_final_voice_manifest_filters_direct_actions_consistently_and_preserves_chat_and_patient_reads()
    {
        MutableTimeProvider clock = new(DateTimeOffset.Parse("2026-11-20T21:00:00Z"));
        using ServiceProvider services = (ServiceProvider)LiveOperationsAssistant.RealServices(clock);
        AssistantManifestComposer composer = services.GetRequiredService<AssistantManifestComposer>();
        AssistantCapabilityRegistry registry = services.GetRequiredService<AssistantCapabilityRegistry>();
        AssistantContext practice = LiveOperationsAssistant.Context with
        {
            Locale = "fa-IR",
            TimeZone = "Asia/Tehran",
            Calendar = "persian"
        };

        AssistantManifest chat = composer.Compose(practice);
        AssistantManifest voice = composer.Compose(practice with { IsVoice = true });
        AssistantContext patientContext = LiveOperationsAssistant.Patient.Context;
        AssistantManifest patient = composer.Compose(patientContext);
        AssistantManifest patientVoice = composer.Compose(patientContext with { IsVoice = true });
        AssistantManifest chatAfterCallback = RecomposeAfterSignedCallback(chat);
        AssistantManifest voiceAfterCallback = RecomposeAfterSignedCallback(voice);

        AssistantActionPolicy[] directPolicies = registry.GetAvailable(practice)
            .SelectMany(capability => capability.ActionPolicies)
            .Where(policy => policy.ExecutionMode == AssistantActionExecutionMode.DirectAllowlisted)
            .ToArray();
        directPolicies.Should().NotBeEmpty("the production composition must include the direct-action policy being filtered for Voice");
        string[] directTools = directPolicies.SelectMany(policy => policy.ToolNames).ToArray();
        string[] directActions = directPolicies.Select(policy => policy.ActionType).ToArray();

        chat.Tools.Select(tool => tool.Definition.Name).Should().Contain(directTools);
        chat.EnabledActions.Values.SelectMany(actions => actions).Should().Contain(directActions);
        chat.Definition.Instructions.Should().Contain("direct_allowlist_only_else_confirm");
        string[] voiceToolNames = voice.Tools.Select(tool => tool.Definition.Name).ToArray();
        voiceToolNames.Should().NotContain(directTools);
        voiceToolNames.Should().Contain(new[]
        {
            ClinicPresentableToolNames.SearchPatients,
            ClinicPresentableToolNames.GetOperationsAvailability,
            ClinicPresentableToolNames.GetNextPatientAppointment,
            ClinicAssistantActionToolNames.PrepareBookAppointment,
            ClinicPresentableToolNames.ListOperationsSurgeryTypes,
            SurgeryAssistantActions.OperationsPrepareTool
        }, "the production-composed Voice manifest must retain the patient lookup and preparation tools used by C/F");
        voice.EnabledActions.Values.SelectMany(actions => actions).Should().NotContain(directActions);
        voice.Definition.Instructions.Should().Contain("prepare_and_confirm_only")
            .And.NotContain("direct_allowlist_only_else_confirm")
            .And.NotContain("Direct transitions are limited to confirm, present, complete, activate, and pause");
        voice.CompatibilityKey.Should().NotBe(chat.CompatibilityKey);

        string typeSelectionInstruction = SurgeryAssistantActions.ExplicitSurgeryTypeSelectionInstruction;
        foreach (AssistantManifest manifest in new[] { chat, voice, patient, patientVoice })
        {
            string policyJson = manifest.Definition.Instructions.Split('\n')
                .Single(line => line.StartsWith('{'));
            using JsonDocument policy = JsonDocument.Parse(policyJson);
            policy.RootElement.GetProperty("capabilities").EnumerateArray()
                .Select(capability => capability.GetProperty("instructions").GetString())
                .Should().Contain(instructions => instructions != null && instructions.Contains(typeSelectionInstruction));
        }
        chat.Tools.Single(tool => tool.Definition.Name == SurgeryAssistantActions.OperationsPrepareTool)
            .Definition.Description.Should().Contain(typeSelectionInstruction);
        voice.Tools.Single(tool => tool.Definition.Name == SurgeryAssistantActions.OperationsPrepareTool)
            .Definition.Description.Should().Contain(typeSelectionInstruction);
        patient.Tools.Single(tool => tool.Definition.Name == SurgeryAssistantActions.PrepareTool)
            .Definition.Description.Should().Contain(typeSelectionInstruction);
        patientVoice.Tools.Single(tool => tool.Definition.Name == SurgeryAssistantActions.PrepareTool)
            .Definition.Description.Should().Contain(typeSelectionInstruction);

        patient.ToolCapabilities.Values.Should().Contain(AssistantCapabilityKeys.AppointmentReads);
        patientVoice.ToolCapabilities.Values.Should().Contain(AssistantCapabilityKeys.AppointmentReads);
        patientVoice.Tools.Select(tool => tool.Definition.Name).Should().Contain(patient.Tools
            .Where(tool => patient.ToolCapabilities[tool.Definition.Name] == AssistantCapabilityKeys.AppointmentReads)
            .Select(tool => tool.Definition.Name));

        RehydratedToolNames(chatAfterCallback).Should().Equal(RehydratedToolNames(chat));
        RehydratedActionNames(chatAfterCallback).Should().Equal(RehydratedActionNames(chat));
        RehydratedToolNames(voiceAfterCallback).Should().Equal(RehydratedToolNames(voice));
        RehydratedActionNames(voiceAfterCallback).Should().Equal(RehydratedActionNames(voice));
        chatAfterCallback.CompatibilityKey.Should().Be(chat.CompatibilityKey);
        voiceAfterCallback.CompatibilityKey.Should().Be(voice.CompatibilityKey);

        clock.UtcNow = clock.UtcNow.AddHours(28);
        AssistantManifest laterVoice = composer.Compose(practice with { IsVoice = true });
        laterVoice.CompatibilityKey.Should().Be(voice.CompatibilityKey);
        laterVoice.Definition.Instructions.Should().Contain("2026-11-22", "the Tehran local date advances independently of the compatibility key");

        AssistantManifest RecomposeAfterSignedCallback(AssistantManifest original)
        {
            Dictionary<string, string> metadata = new(original.ExecutionContext.Metadata!, StringComparer.Ordinal)
            {
                [AgentRuntimeExecutionEnvelope.CorrelationIdMetadataKey] = original.ExecutionContext.ExecutionId
            };
            AgentExecutionContext conversationContext = original.ExecutionContext with { Metadata = metadata };
            AgentRuntimeExecutionEnvelope envelope = AgentRuntimeExecutionEnvelope.FromContext(
                conversationContext,
                clock.UtcNow.AddMinutes(5));
            return composer.Compose(practice with { IsVoice = false }, envelope.ToExecutionContext());
        }

        static string[] RehydratedToolNames(AssistantManifest manifest) => manifest.Tools
            .Select(tool => tool.Definition.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        static string[] RehydratedActionNames(AssistantManifest manifest) => manifest.EnabledActions.Values
            .SelectMany(actions => actions)
            .OrderBy(action => action, StringComparer.Ordinal)
            .ToArray();
    }

    [Fact]
    public void Search_capability_is_available_only_to_authorized_operations_scopes()
    {
        SearchAssistantCapability capability = new([new TestSearchTool()]);

        capability.IsAvailable(Context()).Should().BeFalse();
        capability.IsAvailable(Context(subjectKind: "practice", patientId: Guid.Empty) with { Role = "Clinician" }).Should().BeFalse();
        capability.IsAvailable(Context(subjectKind: "practice", patientId: Guid.Empty)).Should().BeTrue();
    }

    [Fact]
    public void Calendar_policy_uses_the_Intelligence_owned_tool_name()
    {
        AssistantCompositionContext composition = new(Context(), [], DateTimeOffset.Parse("2030-01-01T10:00:00Z"));

        AssistantPolicyInstructions.Create(composition, dynamicTime: false)
            .Should().Contain($"\"tool\":\"{CalendarDateConversionTool.Name}\"");
    }

    [Fact]
    public void Dynamic_time_is_excluded_from_compatibility_material()
    {
        MutableTimeProvider clock = new(DateTimeOffset.Parse("2030-01-01T10:00:00Z"));
        AssistantCompositionContext context = new(Context(), [], clock.GetUtcNow());
        AgentProfileComposer<AssistantCompositionContext> composer = new(
            new AgentCapabilityCatalog<AssistantCompositionContext>(Packs([])),
            GenericTools());
        ComposedAgentManifest<AssistantCompositionContext> first = composer.Compose(new ClinicPatientAssistantProfile(context, new("test-model")), context, _ => new(true, "enabled"));
        clock.UtcNow = clock.UtcNow.AddHours(4);
        ComposedAgentManifest<AssistantCompositionContext> later = composer.Compose(
            new ClinicPatientAssistantProfile(context with { CurrentUtc = clock.GetUtcNow() }, new("test-model")),
            context with { CurrentUtc = clock.GetUtcNow() },
            _ => new(true, "enabled"));

        first.CompatibilityKey.Should().Be(later.CompatibilityKey);
    }

    [Fact]
    public void Locale_time_zone_and_calendar_are_per_turn_context_not_configuration()
    {
        AssistantContext english = Context("practice");
        AssistantContext persian = english with { Locale = "fa-IR", TimeZone = "Asia/Tehran", Calendar = "persian" };

        ComposedAgentManifest<AssistantCompositionContext> first = Compose(english, []);
        ComposedAgentManifest<AssistantCompositionContext> switched = Compose(persian, []);

        switched.CompatibilityKey.Should().Be(first.CompatibilityKey);
        switched.Definition.Instructions.Should().Contain("\"localeFallback\":\"fa-IR\"").And.Contain("\"calendarFallback\":\"persian\"");
    }

    [Fact]
    public void Practice_relative_dates_follow_local_midnight_while_the_utc_day_is_unchanged()
    {
        AssistantContext context = Context("practice") with { Locale = "fa-IR", TimeZone = "Asia/Tehran", Calendar = "persian" };
        AgentProfileComposer<AssistantCompositionContext> composer = new(
            new AgentCapabilityCatalog<AssistantCompositionContext>(Packs([])), GenericTools());
        AssistantCompositionContext beforeMidnight = new(context, [], DateTimeOffset.Parse("2030-01-01T20:00:00Z"));
        AssistantCompositionContext afterMidnight = beforeMidnight with { CurrentUtc = DateTimeOffset.Parse("2030-01-01T21:00:00Z") };

        ComposedAgentManifest<AssistantCompositionContext> before = composer.Compose(
            new ClinicOperationsAssistantProfile(beforeMidnight, new("test-model")), beforeMidnight, _ => new(true, "enabled"));
        ComposedAgentManifest<AssistantCompositionContext> after = composer.Compose(
            new ClinicOperationsAssistantProfile(afterMidnight, new("test-model")), afterMidnight, _ => new(true, "enabled"));

        before.Definition.Instructions.Should().Contain("\"tomorrow\":\"2030-01-02\"");
        after.Definition.Instructions.Should().Contain("\"today\":\"2030-01-02\"").And.Contain("\"tomorrow\":\"2030-01-03\"");
        after.CompatibilityKey.Should().Be(before.CompatibilityKey);
    }

    private static ComposedAgentManifest<AssistantCompositionContext> Compose(
        AssistantContext context,
        IReadOnlyCollection<IAssistantCapability> capabilities,
        bool allow = true)
    {
        AssistantCompositionContext composition = new(context, capabilities, DateTimeOffset.Parse("2030-01-01T10:00:00Z"));
        AgentProfileComposer<AssistantCompositionContext> composer = new(
            new AgentCapabilityCatalog<AssistantCompositionContext>(Packs(capabilities)),
            GenericTools());
        AgentProfile<AssistantCompositionContext> profile = context.SubjectKind == "practice"
            ? new ClinicOperationsAssistantProfile(composition, new("test-model"))
            : new ClinicPatientAssistantProfile(composition, new("test-model"));
        return composer.Compose(profile, composition, _ => allow ? new(true, "enabled") : AgentExposureDecision.Denied("denied"));
    }

    private static IEnumerable<IAgentCapabilityPack<AssistantCompositionContext>> Packs(
        IReadOnlyCollection<IAssistantCapability> capabilities) =>
        AssistantCapabilityKeys.Patient
            .Concat(AssistantCapabilityKeys.OperationsProfile)
            .Distinct(StringComparer.Ordinal)
            .Select(key => (IAgentCapabilityPack<AssistantCompositionContext>)new AssistantCapabilityPack(key));

    private static IntelligenceAgentToolCatalog GenericTools() => new(
        [new TestGenericTool("convert_calendar_date")]);

    private static AssistantContext Context(string subjectKind = "patient", Guid? patientId = null) => new(
        "practice-1",
        patientId ?? (subjectKind == "practice" ? Guid.Empty : Guid.Parse("11111111-1111-1111-1111-111111111111")),
        "user-1",
        new HashSet<string>(),
        "TenantOwner",
        "en-US",
        "UTC",
        "conversation-1",
        SubjectKind: subjectKind);

    private sealed record TestCapability(string Name, IReadOnlyCollection<IAgentTool> Tools) : IAssistantCapability
    {
        public string Description => $"{Name} test capability";
        public IReadOnlySet<string> RequiredPermissions { get; } = new HashSet<string>();
        public IReadOnlyCollection<AssistantActionPolicy> ActionPolicies { get; } = [];
        public IReadOnlyCollection<string> ActionTypes => [];
        public string GetInstructions() => $"Use {Name}.";
        public bool IsAvailable(AssistantContext context) => true;
    }

    private sealed class TestTool(string name) : IAgentTool
    {
        public AgentToolDefinition Definition { get; } = new(name, name, "{\"type\":\"object\"}");
        public Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AgentToolResult(call.Id, "{}"));
    }

    private sealed class TestGenericTool(string name) : IUniversalIntelligenceAgentTool
    {
        public AgentToolDefinition Definition { get; } = new(name, name, "{\"type\":\"object\"}");
        public Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AgentToolResult(call.Id, "{}"));
    }

    private sealed class TestSearchTool : ISearchAgentTool
    {
        public AgentToolDefinition Definition { get; } = new("search", "search", "{\"type\":\"object\"}");
        public Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AgentToolResult(call.Id, "{}"));
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }
}
