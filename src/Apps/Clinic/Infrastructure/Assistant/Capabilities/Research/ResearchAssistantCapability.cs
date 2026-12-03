using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Clinic.Application.Research;
using Vitarish.Intelligence.Application.Agents;

namespace Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Research;

public sealed class ResearchAssistantCapability(
    ListResearchReportsTool list,
    ReadResearchReportTool read,
    IEnumerable<ResearchReportOption> options) : AssistantCapability([list, read])
{
    public override string Name => AssistantSubjects.ResearchCapability;
    public override string Description => "Read reviewed aggregate research reports published for the current practice.";
    public override IReadOnlySet<string> RequiredPermissions { get; } =
        new HashSet<string>(StringComparer.Ordinal) { ResearchPublicationPermission.AssistantPermission };

    public override bool IsAvailable(AssistantContext context) =>
        AssistantSubjects.IsResearch(context) && options.Any() &&
        context.Permissions.Contains(ResearchPublicationPermission.AssistantPermission);
}

public sealed class ListResearchReportsTool(ReadPublishedResearchReport query) : IAgentTool
{
    public const string ToolName = "list_research_reports";

    public AgentToolDefinition Definition { get; } = new(ToolName,
        "List current research report definitions and periods available to this practice.",
        """{"type":"object","properties":{},"additionalProperties":false}""");

    public async Task<AgentToolResult> ExecuteAsync(
        AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var arguments = JsonDocument.Parse(call.ArgumentsJson);
        if (arguments.RootElement.ValueKind != JsonValueKind.Object || arguments.RootElement.EnumerateObject().Any())
        {
            throw new ArgumentException("Research report discovery takes no arguments.", nameof(call));
        }

        var reports = await query.ListAsync(cancellationToken);
        return new(call.Id, JsonSerializer.Serialize(reports.ToArray(), ResearchToolJsonContext.Default.ResearchReportOptionArray));
    }
}

public sealed class ReadResearchReportTool(ReadPublishedResearchReport query) : IAgentTool
{
    public const string ToolName = "read_research_report";
    private const string DefinitionId = "definitionId";
    private const string PeriodStart = "periodStart";
    private const string PeriodEnd = "periodEndExclusive";
    private const string IsoDate = "yyyy-MM-dd";

    private const string Schema = $$$"""
        {"type":"object","properties":{
            "{{{DefinitionId}}}":{"type":"string","format":"uuid"},
            "{{{PeriodStart}}}":{"type":"string","format":"date"},
            "{{{PeriodEnd}}}":{"type":"string","format":"date"}
        },"required":["{{{DefinitionId}}}","{{{PeriodStart}}}","{{{PeriodEnd}}}"],"additionalProperties":false}
        """;

    public AgentToolDefinition Definition { get; } = new(ToolName,
        "Read one reviewed aggregate report using the definition and exact period returned by report discovery.", Schema);

    public async Task<AgentToolResult> ExecuteAsync(
        AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using var arguments = JsonDocument.Parse(call.ArgumentsJson);
        var values = arguments.RootElement;
        if (values.ValueKind != JsonValueKind.Object || values.EnumerateObject().Count() != 3 ||
            !values.TryGetProperty(DefinitionId, out var id) || id.ValueKind != JsonValueKind.String ||
            !id.TryGetGuid(out var definition) || definition == Guid.Empty ||
            !TryDate(values, PeriodStart, out var start) || !TryDate(values, PeriodEnd, out var end) || end <= start)
        {
            throw new ArgumentException("A report definition and exact reporting period are required.", nameof(call));
        }

        var report = await query.ExecuteAsync(definition, new ResearchReportPeriod(start, end), cancellationToken);
        var result = new ResearchToolReadResult(report);
        return new(call.Id, JsonSerializer.Serialize(result, ResearchToolJsonContext.Default.ResearchToolReadResult));
    }

    private static bool TryDate(JsonElement values, string key, out DateOnly date)
    {
        date = default;
        return values.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String &&
            DateOnly.TryParseExact(value.GetString(), IsoDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }
}

internal sealed record ResearchToolReadResult(PublishedResearchReport? Report);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ResearchReportOption[]))]
[JsonSerializable(typeof(ResearchToolReadResult))]
internal sealed partial class ResearchToolJsonContext : JsonSerializerContext;
