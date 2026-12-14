using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Appointments.Domain.Enums;
using Vitarish.Appointments.Domain.Services;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Clinic.Application.Assistant.Presentation;
using Vitarish.Intelligence.Application.Agents;
using static Vitarish.Clinic.Application.Assistant.Operations.AppointmentAdministrationPayload;
using static Vitarish.Clinic.Application.Assistant.Operations.OperationsActionReview;

namespace Vitarish.Clinic.Application.Assistant.Actions;

/// <summary>Projects Clinic-owned appointment details into the authorized action review.</summary>
public sealed class AppointmentActionReviewProjector(
    IAppointmentSchedulingAgentCapability scheduling,
    AppointmentPresentation appointmentPresentation) : IAssistantActionReviewProjector
{
    private static readonly string ReviewActionTypeProperty =
        JsonNamingPolicy.CamelCase.ConvertName(nameof(OperationsActionReview.ActionType));

    private const string TargetFingerprint = "cancellationTargetFingerprint";

    public static bool IsCancellation(AssistantAction action) => TryGetCancellationTarget(action, out _);

    public static bool HasVoiceReview(AssistantAction action) =>
        !IsBooking(action, out JsonObject? payload) ||
        payload?[ClinicAssistantActionReviewFields.AppointmentReview] is JsonObject;

    public static string RecoveryMessage(AssistantContext context) =>
        CultureInfo.GetCultureInfo(context.Locale).TwoLetterISOLanguageName == "fa"
            ? "پیشنهاد لغو قابل تأیید نیست. فهرست نوبت‌ها را دوباره بگیرید، نوبت موردنظر را انتخاب کنید و دوباره درخواست لغو بدهید."
            : "This cancellation cannot be confirmed. List appointments again, select the intended appointment, and ask to cancel it again.";

    public async Task<AssistantAction?> BindTargetAsync(
        AssistantContext context,
        AssistantAction action,
        Guid? selectedAppointmentId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCancellationTarget(action, out Guid? targetId) || targetId is null ||
            selectedAppointmentId is { } selected && selected != targetId ||
            ParseObject(action.ReviewPayload) is not { } payload ||
            await ReadDetailsAsync(context, action, targetId.Value, cancellationToken) is not { } details)
            return null;

        payload.Remove(ClinicAssistantActionReviewFields.AppointmentReview);
        payload[TargetFingerprint] = details.Fingerprint;
        return action with { ReviewPayload = payload.ToJsonString() };
    }

    public async Task<bool> CanConfirmAsync(
        AssistantContext context,
        AssistantAction action,
        CancellationToken cancellationToken) =>
        !IsCancellation(action) ||
        await ReadBoundDetailsAsync(context, action, ParseObject(action.ReviewPayload), cancellationToken) is not null;

    public async Task<AssistantAction> ProjectAsync(
        AssistantContext context,
        AssistantAction action,
        CancellationToken cancellationToken = default)
    {
        if (context.IsVoice && IsBooking(action, out JsonObject? booking) && booking is not null)
        {
            booking[ClinicAssistantActionReviewFields.AppointmentReview] =
                IsAuthorizedScope(context, action) ? await ReadBookingDetailsAsync(booking, cancellationToken) : null;
            return action with { ReviewPayload = booking.ToJsonString() };
        }

        if (!IsCancellation(action) || ParseObject(action.ReviewPayload) is not { } payload)
            return action;

        JsonObject? details = await ReadBoundDetailsAsync(context, action, payload, cancellationToken);
        payload.Remove(TargetFingerprint);
        if (details is not null && string.Equals(action.ActionType, CancelAppointmentActionType, StringComparison.Ordinal))
        {
            // Proposals created by the original serializer used CLR property names.
            payload.Remove(nameof(OperationsActionReview.ActionType));
            payload[ReviewActionTypeProperty] = CancelAppointmentActionType;
        }
        payload[ClinicAssistantActionReviewFields.AppointmentReview] = details;
        return action with { ReviewPayload = payload.ToJsonString() };
    }

    private static bool IsBooking(AssistantAction action, out JsonObject? payload)
    {
        payload = string.Equals(action.ActionType, AppointmentAdministrationToolName, StringComparison.Ordinal)
            ? ParseObject(action.ReviewPayload)
            : null;
        return payload?[OperationProperty] is JsonValue value &&
            value.TryGetValue(out string? operation) &&
            string.Equals(operation, CreateReservationOperation, StringComparison.Ordinal);
    }

    private async Task<JsonObject?> ReadBookingDetailsAsync(JsonObject payload, CancellationToken cancellationToken)
    {
        ReservationWriteDto? request;
        try
        {
            request = payload[PayloadProperty]?.Deserialize<ReservationWriteDto>(PayloadJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
        if (request is null || request.ShiftId == Guid.Empty || request.Date == default ||
            !Guid.TryParse(request.ReservingPartyId, out Guid patientId) || patientId == Guid.Empty)
            return null;

        AppointmentReviewDetails details = await appointmentPresentation.GetBookingReviewDetailsAsync(request, cancellationToken);
        return details is { PatientName: not null, ServiceName: not null, ProviderName: not null,
            Date: not null, ShiftStartTime: not null, TimeZone: not null, Status: not null }
            ? ToJson(details)
            : null;
    }

    private async Task<JsonObject?> ReadBoundDetailsAsync(
        AssistantContext context,
        AssistantAction action,
        JsonObject? payload,
        CancellationToken cancellationToken)
    {
        if (payload?[TargetFingerprint] is not JsonValue fingerprint ||
            !fingerprint.TryGetValue(out string? expected) ||
            !TryGetCancellationTarget(action, out Guid? targetId) || targetId is null)
            return null;

        CancellationReviewTarget? details = await ReadDetailsAsync(context, action, targetId.Value, cancellationToken);
        return details is not null && string.Equals(expected, details.Fingerprint, StringComparison.Ordinal)
            ? details.Projection
            : null;
    }

    private async Task<CancellationReviewTarget?> ReadDetailsAsync(
        AssistantContext context,
        AssistantAction action,
        Guid targetId,
        CancellationToken cancellationToken)
    {
        if (!IsAuthorizedScope(context, action))
            return null;

        AgentSchedulingContext scope = new(
            context.PracticeId,
            action.AgentRunId,
            action.ToolCallId ?? action.ActionId.ToString("N"),
            action.ToolName ?? ToolNameFor(action.ActionType),
            context.AuthenticatedUserId);
        AgentSchedulingResult<ReservationReadDto> result = await scheduling.GetAppointmentAsync(scope, targetId, cancellationToken);
        if (result.Status is AgentSchedulingStatus.NotFound or AgentSchedulingStatus.Forbidden or AgentSchedulingStatus.ValidationFailure)
            return null;
        if (result.Status != AgentSchedulingStatus.Succeeded)
            throw new InvalidOperationException("The appointment review could not read its stored target.");
        if (result.Value is not { } reservation || reservation.Id != targetId ||
            !ReservationStatusTransitions.Allows(reservation.Status, ReservationStatus.Cancelled))
            return null;

        AppointmentReviewDetails details = await appointmentPresentation.GetReviewDetailsAsync(reservation, cancellationToken);
        if (details is not { PatientName: not null, ServiceName: not null, ProviderName: not null, Date: not null,
            ShiftStartTime: not null, TimeZone: not null, Status: not null })
            return null;

        JsonObject projection = ToJson(details);
        string fingerprintInput = $"{reservation.Id:D}:{reservation.ShiftId:D}:{reservation.ReservingPartyId}:{projection.ToJsonString()}";
        return new(projection, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprintInput))));
    }

    private sealed record CancellationReviewTarget(JsonObject Projection, string Fingerprint);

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
            if (!TryGetProperty(root, ReviewActionTypeProperty, out JsonElement actionType) ||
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
