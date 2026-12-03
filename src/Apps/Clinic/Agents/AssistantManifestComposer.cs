using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Intelligence.Agents;
using Vitarish.Intelligence.Application.Agents;

namespace Vitarish.Clinic.Agents;

public sealed class AssistantManifestComposer(
    AgentProfileComposer<AssistantCompositionContext> profileComposer,
    AssistantCapabilityRegistry capabilityRegistry,
    AssistantToolDispatcher toolDispatcher,
    AssistantOptions options,
    AssistantExecutionContextFactory executionContextFactory,
    ILogger<AssistantManifestComposer>? logger = null)
{
    internal AssistantManifest Compose(
        AssistantContext context,
        AgentExecutionContext? suppliedExecutionContext = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(options.Model))
            throw new InvalidOperationException("A configured clinic assistant model is required.");
        if (context.SubjectKind == "patient" && context.PatientId == Guid.Empty)
            throw new ArgumentException("A route-sourced patient id is required.", nameof(context));
        if (context.SubjectKind is not ("patient" or "practice"))
            throw new ArgumentException("The Clinic assistant subject kind is invalid.", nameof(context));

        AssistantContext trustedContext = suppliedExecutionContext is null
            ? context
            : executionContextFactory.ValidateAndRebuild(context, suppliedExecutionContext);
        AgentExecutionContext executionContext = suppliedExecutionContext ?? executionContextFactory.Create(context);

        // The operations-help entry composes no capability: it is read-only, tool-disabled and cannot propose actions.
        bool help = AssistantSubjects.IsOperationsHelp(trustedContext);
        bool research = string.Equals(trustedContext.AgentKey, AssistantSubjects.ResearchAgentKey, StringComparison.Ordinal);
        if (research && trustedContext.SubjectKind != AssistantSubjects.PracticeKind)
            throw new ArgumentException("A practice subject is required for research.", nameof(context));
        IReadOnlyCollection<IAssistantCapability> available = help ? [] : capabilityRegistry.GetAvailable(trustedContext);
        IReadOnlyCollection<string> profileKeys = help ? [] : research ? AssistantCapabilityKeys.ResearchProfile : trustedContext.SubjectKind == "practice"
            ? AssistantCapabilityKeys.OperationsProfile
            : AssistantCapabilityKeys.Patient;
        IReadOnlyCollection<IAssistantCapability> profileCapabilities = available
            .Where(capability => profileKeys.Contains(capability.Name, StringComparer.Ordinal))
            .ToArray();
        AssistantCompositionContext composition = new(trustedContext, available, executionContextFactory.CurrentUtc);
        AgentProfile<AssistantCompositionContext> profile = help
            ? new ClinicOperationsHelpProfile(composition, options)
            : research ? new ClinicResearchAssistantProfile(composition, options)
            : trustedContext.SubjectKind == "practice"
            ? new ClinicOperationsAssistantProfile(composition, options)
            : new ClinicPatientAssistantProfile(composition, options);
        ComposedAgentManifest<AssistantCompositionContext> manifest = profileComposer.Compose(
            profile,
            composition,
            key => IsExposed(key, available)
                ? new AgentExposureDecision(true, "enabled-v1")
                : AgentExposureDecision.Denied("denied-v1"));
        if (logger is not null)
        {
            foreach (string key in profileKeys)
            {
                bool enabled = IsExposed(key, available);
                AssistantTelemetry.CapabilityDecision(
                    logger,
                    key,
                    enabled ? "enabled" : "denied",
                    enabled ? "authorized_and_available" : "not_available_or_unauthorized");
            }
        }
        IReadOnlyDictionary<string, string> toolCapabilities = help || research
            ? manifest.ToolCapabilities.Where(pair => research && pair.Value == AssistantSubjects.ResearchCapability)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
            : manifest.ToolCapabilities;
        IReadOnlyCollection<IAgentTool> exposed = help || research
            ? manifest.Tools.Where(tool => toolCapabilities.ContainsKey(tool.Definition.Name)).ToArray()
            : manifest.Tools;
        IReadOnlyCollection<IAgentTool> tools = help ? [] : toolDispatcher.CreateGuardedTools(
            trustedContext, executionContext, exposed, toolCapabilities);
        Dictionary<string, IReadOnlySet<string>> actions = profileCapabilities.ToDictionary(
            capability => capability.Name,
            capability => (IReadOnlySet<string>)capability.ActionPolicies
                .Where(policy => AssistantToolDispatcher.CanInvoke(policy, trustedContext))
                .Select(policy => policy.ActionType)
                .ToHashSet(StringComparer.Ordinal),
            StringComparer.Ordinal);
        logger?.LogInformation(
            "Clinic assistant composition completed for {SubjectKind} with {CapabilityCount} capabilities and {ToolCount} tools; compatibility {CompatibilityKey}.",
            trustedContext.SubjectKind, available.Count, tools.Count, manifest.CompatibilityKey);
        return new(manifest.Definition, tools, actions, new(), executionContext, manifest.Limits, toolCapabilities, manifest.CompatibilityKey);

    }

    private static bool IsExposed(
        string key,
        IReadOnlyCollection<IAssistantCapability> available) =>
        available.Any(capability => string.Equals(capability.Name, key, StringComparison.Ordinal));
}

internal sealed record AssistantManifest(
    AgentDefinition Definition,
    IReadOnlyCollection<IAgentTool> Tools,
    IReadOnlyDictionary<string, IReadOnlySet<string>> EnabledActions,
    AssistantExecutionCollector ExecutionCollector,
    AgentExecutionContext ExecutionContext,
    AgentExecutionLimits Limits,
    IReadOnlyDictionary<string, string> ToolCapabilities,
    string CompatibilityKey);
