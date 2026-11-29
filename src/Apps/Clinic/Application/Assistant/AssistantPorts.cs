using Vitarish.Intelligence.Application.Agents;

namespace Vitarish.Clinic.Application.Assistant;

/// <summary>Application-owned boundary for running a trusted Clinic workspace.</summary>
public interface IAssistantRuntime
{
    Task<AssistantResult> RunAsync(
        AssistantContext context,
        AssistantInput input,
        CancellationToken cancellationToken = default,
        IAgentTurnObserver? observer = null);
}

/// <summary>
/// Application-owned boundary for preparing an action again from edited arguments: it runs the named preparation
/// tool through the same guards as a model call, for the request's own context, and never commits.
/// </summary>
public interface IAssistantActionPreparation
{
    Task<AssistantPreparedAction?> PrepareAsync(
        AssistantContext context,
        string toolName,
        string argumentsJson,
        CancellationToken cancellationToken = default);
}

/// <summary>Application-owned boundary for re-resolving a guarded runtime callback tool.</summary>
public interface IAssistantGuardedToolResolver
{
    Task<AssistantToolResult> ResolveAsync(
        AssistantToolResolutionRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>Builds the authorized display projection for an existing Clinic action review.</summary>
public interface IAssistantActionReviewProjector
{
    Task<AssistantAction> ProjectAsync(
        AssistantContext context,
        AssistantAction action,
        CancellationToken cancellationToken = default);
}

public sealed record AssistantToolResolutionRequest(
    AssistantContext Context,
    string ExecutionId,
    IReadOnlyDictionary<string, string> ExecutionMetadata,
    string ToolCallId,
    string ToolName,
    string ArgumentsJson,
    AgentRuntimeExecutionEnvelope ExecutionEnvelope);

public sealed record AssistantToolResult(
    string CallId,
    string Output,
    bool IsError = false)
{
    /// <summary>Callback-only display data; it is consumed before a response returns to the model runtime.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Vitarish.Intelligence.Application.GuidedSurfaces.PresentableResult? Presentation { get; init; }
}

public sealed record AssistantPreparedAction(
    string Capability,
    string ActionType,
    Guid OwningId,
    string ReviewDataJson,
    DateTimeOffset? Expiration,
    string Summary = "",
    string? ToolCallId = null,
    string? ToolName = null,
    string? AgentRunId = null);

public interface IAssistantPreparationTool : IAgentTool
{
    AssistantPreparedAction? GetPreparedAction(
        AgentToolResult result);
}
