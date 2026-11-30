using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Clinic.Application.Assistant.Presentation;
using Vitarish.Intelligence.Application.Agents;
using static Vitarish.Clinic.Application.Assistant.Operations.AppointmentAdministrationPayload;
using static Vitarish.Clinic.Application.Assistant.Operations.OperationsActionReview;

namespace Vitarish.Clinic.Application.Assistant.Actions;

/// <summary>Enriches only the authorized read view of a cancellation action from its current stored target.</summary>
public sealed class AppointmentCancellationActionReviewProjector(
    IAppointmentSchedulingAgentCapability scheduling,
    AppointmentPresentation appointmentPresentation) : IAssistantActionReviewProjector
{
    public async Task<AssistantAction> ProjectAsync(
        AssistantContext context,
        AssistantAction action,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetCancellationTarget(action, out Guid? reservationId))
            return action;

        JsonObject? reviewPayload = ParseObject(action.ReviewPayload);
        if (reviewPayload is null)
            return action;

        AppointmentReviewDetails? details = null;
        if (reservationId is { } targetId && IsAuthorizedScope(context, action))
        {
            AgentSchedulingContext scope = new(
                context.PracticeId,
                action.AgentRunId,
                action.ToolCallId ?? action.ActionId.ToString("N"),
                action.ToolName ?? ToolNameFor(action.ActionType),
                context.AuthenticatedUserId);
            AgentSchedulingResult<ReservationReadDto> result = await scheduling.GetAppointmentAsync(scope, targetId, cancellationToken);
            if (result.Status == AgentSchedulingStatus.Succeeded)
            {
                if (result.Value is { } reservation && reservation.Id == targetId)
                    details = await appointmentPresentation.GetReviewDetailsAsync(reservation, cancellationToken);
            }
            else if (result.Status is not (AgentSchedulingStatus.NotFound or AgentSchedulingStatus.Forbidden or AgentSchedulingStatus.ValidationFailure))
            {
                throw new InvalidOperationException("The appointment review projection could not read its stored target.");
            }
        }

        reviewPayload[ClinicAssistantActionReviewFields.AppointmentReview] = details is null ? null : ToJson(details);
        return action with { ReviewPayload = reviewPayload.ToJsonString() };
    }

    private static bool TryGetCancellationTarget(AssistantAction action, out Guid? reservationId)
    {
        reservationId = null;
        if (string.Equals(action.ActionType, AppointmentAdministrationToolName, StringComparison.Ordinal))
            return TryReadCancellationTarget(action.ReviewPayload, out reservationId);

        if (!string.Equals(action.ActionType, CancelAppointmentActionType, StringComparison.Ordinal))
            return false;

        reservationId = LegacyCancellationTarget(action.ReviewPayload, action.OwningProposalId);
        return true;
    }

    private static Guid? LegacyCancellationTarget(string reviewPayload, Guid expectedProposalId)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(reviewPayload);
            JsonElement root = document.RootElement;
            if (!TryGetProperty(root, JsonNamingPolicy.CamelCase.ConvertName(nameof(OperationsActionReview.ActionType)), out JsonElement actionType) ||
                actionType.ValueKind != JsonValueKind.String ||
                !string.Equals(actionType.GetString(), CancelAppointmentActionType, StringComparison.Ordinal) ||
                !TryGetGuid(root, JsonNamingPolicy.CamelCase.ConvertName(nameof(OperationsActionReview.ActionId)), out Guid proposalId) ||
                proposalId != expectedProposalId ||
                !TryGetGuid(root, JsonNamingPolicy.CamelCase.ConvertName(nameof(OperationsActionReview.EntityId)), out Guid reservationId) ||
                reservationId == Guid.Empty)
                return null;

            return reservationId;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryGetGuid(JsonElement value, string name, out Guid id)
    {
        id = Guid.Empty;
        return TryGetProperty(value, name, out JsonElement property) &&
            property.ValueKind == JsonValueKind.String &&
            property.TryGetGuid(out id);
    }

    private static bool TryGetProperty(JsonElement value, string name, out JsonElement property)
    {
        property = default;
        if (value.ValueKind != JsonValueKind.Object)
            return false;

        foreach (JsonProperty candidate in value.EnumerateObject())
        {
            if (!string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase))
                continue;

            property = candidate.Value;
            return true;
        }

        return false;
    }

    private static bool IsAuthorizedScope(AssistantContext context, AssistantAction action) =>
        string.Equals(context.SubjectKind, AssistantSubjects.PracticeKind, StringComparison.Ordinal) &&
        AssistantOperationsScope.IsAuthorizedRole(context.Role) &&
        string.Equals(action.SubjectKind, context.SubjectKind, StringComparison.Ordinal) &&
        string.Equals(action.PracticeId, context.PracticeId, StringComparison.Ordinal) &&
        string.Equals(action.RequestedByUserId, context.AuthenticatedUserId, StringComparison.Ordinal);

    private static string ToolNameFor(string actionType) =>
        string.Equals(actionType, AppointmentAdministrationToolName, StringComparison.Ordinal)
            ? AppointmentAdministrationToolName
            : PrepareCancelAppointmentToolName;

    private static JsonObject? ParseObject(string payload)
    {
        try
        {
            return JsonNode.Parse(payload) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonObject ToJson(AppointmentReviewDetails details) => new()
    {
        [ClinicAssistantAppointmentFields.PatientName] = JsonValue.Create(details.PatientName),
        [ClinicAssistantAppointmentFields.ServiceName] = JsonValue.Create(details.ServiceName),
        [ClinicAssistantAppointmentFields.ProviderName] = JsonValue.Create(details.ProviderName),
        [ClinicAssistantAppointmentFields.Date] = details.Date is { } date
            ? JsonValue.Create(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            : null,
        [ClinicAssistantAppointmentFields.ShiftStartTime] = details.ShiftStartTime is { } startTime
            ? JsonValue.Create(startTime.ToString("HH:mm", CultureInfo.InvariantCulture))
            : null,
        [ClinicAssistantAppointmentFields.TimeZone] = JsonValue.Create(details.TimeZone),
        [ClinicAssistantAppointmentFields.Status] = JsonValue.Create(details.Status),
        [ClinicAssistantAppointmentFields.EstimatedSessionMinutes] = details.EstimatedSessionMinutes is { } minutes
            ? JsonValue.Create(minutes)
            : null
    };
}
