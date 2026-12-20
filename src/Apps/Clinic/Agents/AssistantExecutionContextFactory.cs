using System.Text.Json;
using Vitarish.Appointments.Domain.Models;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Intelligence.Application.Agents;

namespace Vitarish.Clinic.Agents;

public sealed class AssistantExecutionContextFactory(TimeProvider timeProvider)
{
    public DateTimeOffset CurrentUtc => timeProvider.GetUtcNow();

    public AgentExecutionContext Create(AssistantContext context)
    {
        DateTimeOffset currentUtc = timeProvider.GetUtcNow();
        TimeZoneInfo timeZone = TimeZoneInfo.FindSystemTimeZoneById(context.TimeZone);
        DateTimeOffset currentLocal = TimeZoneInfo.ConvertTime(currentUtc, timeZone);
        Dictionary<string, string> metadata = new(StringComparer.Ordinal)
        {
            ["tenantId"] = context.PracticeId,
            [AssistantRunMetadata.PracticeId] = context.PracticeId,
            [AssistantRunMetadata.PatientId] = context.PatientId.ToString("D"),
            [AssistantRunMetadata.AuthenticatedUserId] = context.AuthenticatedUserId,
            ["permissions"] = JsonSerializer.Serialize(context.Permissions),
            ["role"] = context.Role,
            ["locale"] = context.Locale,
            ["calendar"] = context.Calendar,
            [AssistantRunMetadata.TimeZone] = context.TimeZone,
            [AssistantRunMetadata.CurrentUtc] = currentUtc.ToString("O"),
            ["currentLocal"] = currentLocal.ToString("O"),
            ["conversationId"] = context.ConversationId,
            [AssistantRunMetadata.SubjectKind] = context.SubjectKind,
            ["subjectId"] = SubjectId(context),
            ["agentKey"] = AgentKey(context)
        };
        if (!string.IsNullOrWhiteSpace(context.PatientNationalId)) metadata["patientNationalId"] = context.PatientNationalId;
        if (context.SelectedShiftOccurrence is { } occurrence)
        {
            metadata[AgentRuntimeExecutionEnvelope.SelectedRecordIdMetadataKey] = occurrence.ShiftId.ToString("D");
            metadata[AgentRuntimeExecutionEnvelope.SelectedRecordDateMetadataKey] = occurrence.OriginalDate.ToString("O");
        }
        if (context.IsVoice) metadata[AgentRuntimeExecutionEnvelope.VoiceChannelMetadataKey] = bool.TrueString;
        return new(Guid.NewGuid().ToString("N"), metadata);
    }

    public AssistantContext ValidateAndRebuild(AssistantContext expected, AgentExecutionContext supplied)
    {
        if (string.IsNullOrWhiteSpace(supplied.ExecutionId) || supplied.Envelope is not { } envelope ||
            !string.Equals(envelope.ExecutionId, supplied.ExecutionId, StringComparison.Ordinal))
            throw new InvalidOperationException("A signed Clinic execution envelope is required.");
        IReadOnlyDictionary<string, string> metadata = supplied.Metadata
            ?? throw new InvalidOperationException("Agent execution metadata is required.");
        string Required(string name) => metadata.TryGetValue(name, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Agent execution metadata is missing {name}.");

        string subjectKind = Required(AssistantRunMetadata.SubjectKind);
        bool isVoice = metadata.ContainsKey(AgentRuntimeExecutionEnvelope.VoiceChannelMetadataKey);
        if (!string.Equals(subjectKind, expected.SubjectKind, StringComparison.Ordinal) ||
            !string.Equals(Required("tenantId"), expected.PracticeId, StringComparison.Ordinal) ||
            !string.Equals(Required(AssistantRunMetadata.PracticeId), expected.PracticeId, StringComparison.Ordinal) ||
            !string.Equals(Required(AssistantRunMetadata.AuthenticatedUserId), expected.AuthenticatedUserId, StringComparison.Ordinal) ||
            !string.Equals(Required("agentKey"), AgentKey(expected), StringComparison.Ordinal) ||
            !string.Equals(Required("conversationId"), expected.ConversationId, StringComparison.Ordinal) ||
            !string.Equals(Required("subjectId"), SubjectId(expected), StringComparison.Ordinal))
            throw new InvalidOperationException("Agent execution metadata does not match the trusted Clinic scope.");

        if (!string.Equals(envelope.AgentKey, AgentKey(expected), StringComparison.Ordinal) ||
            !string.Equals(envelope.SubjectKind, expected.SubjectKind, StringComparison.Ordinal) ||
            !string.Equals(envelope.SubjectId, SubjectId(expected), StringComparison.Ordinal) ||
            !string.Equals(envelope.TenantId, expected.PracticeId, StringComparison.Ordinal) ||
            !string.Equals(envelope.PracticeId, expected.PracticeId, StringComparison.Ordinal) ||
            !string.Equals(envelope.AuthenticatedUserId, expected.AuthenticatedUserId, StringComparison.Ordinal) ||
            !string.Equals(envelope.ConversationId, expected.ConversationId, StringComparison.Ordinal) ||
            envelope.IsVoice != isVoice)
            throw new InvalidOperationException("The signed Clinic execution envelope does not match the trusted scope.");

        Guid patientId = Guid.Parse(Required(AssistantRunMetadata.PatientId));
        if (subjectKind == "patient" && patientId != expected.PatientId ||
            subjectKind == "practice" && patientId != Guid.Empty)
            throw new InvalidOperationException("Agent execution patient scope is invalid.");

        return expected with
        {
            SubjectKind = subjectKind,
            AgentKey = Required("agentKey"),
            SelectedShiftOccurrence = envelope.SelectedRecordId is { } shiftId && envelope.SelectedRecordDate is { } originalDate
                ? new ShiftOccurrenceKey(shiftId, originalDate)
                : null,
            IsVoice = isVoice
        };
    }

    public static string AgentKey(AssistantContext context) => AssistantSubjects.AgentKey(context);

    public static string SubjectId(AssistantContext context) => AssistantSubjects.SubjectId(context);
}
