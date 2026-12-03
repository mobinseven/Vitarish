using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Appointments.Domain.Models;
using Vitarish.Appointments.Domain.Rules;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Intelligence.Application.Agents;

namespace Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Operations;

public sealed class DatedShiftActionTool(ShiftOccurrenceChanges changes) : IClinicOperationsAgentTool, IAssistantPreparationTool
{
    public AgentToolDefinition Definition { get; } = new(
        DatedShiftActionContract.PrepareTool,
        "Prepare a change to the selected shift occurrence only. Supply the proposed practice-local date and complete time range. For Close, use the current date and hours. A proposal does not change the schedule.",
        $$"""
        {
          "type": "object",
          "properties": {
            "kind": { "type": "string", "enum": ["{{nameof(ShiftOccurrenceChangeKind.Close)}}", "{{nameof(ShiftOccurrenceChangeKind.Move)}}", "{{nameof(ShiftOccurrenceChangeKind.Shorten)}}", "{{nameof(ShiftOccurrenceChangeKind.Extend)}}"] },
            "date": { "type": "string", "format": "date" },
            "startTime": { "type": "string", "pattern": "^[0-9]{2}:[0-9]{2}$" },
            "endTime": { "type": "string", "pattern": "^[0-9]{2}:[0-9]{2}$" }
          },
          "required": ["kind", "date", "startTime", "endTime"],
          "additionalProperties": false
        }
        """);

    public async Task<AgentToolResult> ExecuteAsync(
        AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        if (context.Metadata is not { } metadata ||
            !metadata.TryGetValue(AgentRuntimeExecutionEnvelope.SelectedRecordIdMetadataKey, out string? rawShift) ||
            !Guid.TryParse(rawShift, out Guid shiftId) ||
            !metadata.TryGetValue(AgentRuntimeExecutionEnvelope.SelectedRecordDateMetadataKey, out string? rawDate) ||
            !DateOnly.TryParseExact(rawDate, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly originalDate) ||
            !metadata.TryGetValue("conversationId", out string? rawConversation) ||
            !Guid.TryParse(rawConversation, out Guid conversationId) ||
            !metadata.TryGetValue(AssistantRunMetadata.PracticeId, out string? practice) ||
            !metadata.TryGetValue(AssistantRunMetadata.AuthenticatedUserId, out string? actor))
        {
            return Result(call.Id, new(nameof(AgentSchedulingStatus.Forbidden), null, "Select a dated shift to prepare a change."));
        }

        DatedShiftArguments? args = JsonSerializer.Deserialize(
            call.ArgumentsJson, DatedShiftActionJson.Default.DatedShiftArguments);
        if (args is null ||
            !TimeOnly.TryParseExact(args.StartTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly start) ||
            !TimeOnly.TryParseExact(args.EndTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly end))
        {
            return Result(call.Id, new(nameof(AgentSchedulingStatus.ValidationFailure), null, "Supply the proposed date and hours."));
        }

        ShiftOccurrenceChangeRequest request = new(new(shiftId, originalDate), args.Kind, new(args.Date, start, end));
        AgentSchedulingResult<ShiftOccurrenceChangeProposal> prepared = await changes.PrepareAsync(
            new(practice, actor, conversationId), request, cancellationToken);
        DatedShiftReview? review = prepared.Value is { } proposal
            ? new(proposal.Id, proposal.Request, proposal.Before, proposal.ExpiresAt)
            : null;
        return Result(call.Id, new(prepared.Status.ToString(), review, prepared.Message));
    }

    public AssistantPreparedAction? GetPreparedAction(AgentToolResult result)
    {
        DatedShiftToolResult? prepared = JsonSerializer.Deserialize(result.Output, DatedShiftActionJson.Default.DatedShiftToolResult);
        return prepared is { Status: nameof(AgentSchedulingStatus.Prepared), Review: { } review }
            ? new("Operations", DatedShiftActionContract.ActionType, review.ProposalId,
                JsonSerializer.Serialize(review, DatedShiftActionJson.Default.DatedShiftReview), review.ExpiresAt)
            : null;
    }

    private static AgentToolResult Result(string id, DatedShiftToolResult result) =>
        new(id, JsonSerializer.Serialize(result, DatedShiftActionJson.Default.DatedShiftToolResult));
}

internal sealed record DatedShiftArguments(
    [property: JsonConverter(typeof(JsonStringEnumConverter<ShiftOccurrenceChangeKind>))] ShiftOccurrenceChangeKind Kind,
    DateOnly Date,
    string StartTime,
    string EndTime);

internal sealed record DatedShiftReview(
    Guid ProposalId,
    ShiftOccurrenceChangeRequest Change,
    ShiftOccurrenceChangeSnapshot Before,
    DateTimeOffset ExpiresAt);

internal sealed record DatedShiftToolResult(string Status, DatedShiftReview? Review, string? Message);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(DatedShiftArguments))]
[JsonSerializable(typeof(DatedShiftReview))]
[JsonSerializable(typeof(DatedShiftToolResult))]
[JsonSerializable(typeof(AgentSchedulingResult))]
internal sealed partial class DatedShiftActionJson : JsonSerializerContext;
