namespace Vitarish.Intelligence.Application.Agents;

public sealed record AgentToolResult(
    string CallId,
    string Output,
    bool IsError = false)
{
    // Only the callback publisher consumes this data. The runtime receives the redacted Output and a presentation handle.
    [System.Text.Json.Serialization.JsonIgnore]
    public GuidedSurfaces.PresentableResult? Presentation { get; init; }
}
