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
    IAssistantPatientSearch patientSearch,
    AppointmentPresentation appointmentPresentation) : IAssistantActionReviewProjector
{
    private static readonly string ReviewActionTypeProperty =
        JsonNamingPolicy.CamelCase.ConvertName(nameof(OperationsActionReview.ActionType));

    public static bool IsCancellation(AssistantAction action) => TryGetCancellationTarget(action, out _);

    public static bool IsCandidateBooking(AssistantAction action) =>
        string.Equals(action.ActionType, BookAppointmentActionType, StringComparison.Ordinal);

    public static bool HasVoiceReview(AssistantAction action)
    {
        if (IsBooking(action, out JsonObject? payload))
            return AppointmentPresentation.IsCompleteReview(payload?[ClinicAssistantActionReviewFields.AppointmentReview]);

        return !IsCandidateBooking(action) ||
            HasCandidateBookingReview(action);
    }

    public static string RecoveryMessage(AssistantContext context) =>
        CultureInfo.GetCultureInfo(context.Locale).TwoLetterISOLanguageName == "fa"
            ? "پیشنهاد لغو قابل تأیید نیست. فهرست نوبت‌ها را دوباره بگیرید، نوبت موردنظر را انتخاب کنید و دوباره درخواست لغو بدهید."
            : "This cancellation cannot be confirmed. List appointments again, select the intended appointment, and ask to cancel it again.";

    public static string BookingRecoveryMessage(AssistantContext context) =>
        CultureInfo.GetCultureInfo(context.Locale).TwoLetterISOLanguageName == "fa"
            ? "جزئیات رزرو دیگر قابل تأیید نیست. بیماران را دوباره جست‌وجو کنید، بیمار و زمان موجود را انتخاب کنید و درخواست رزرو تازه‌ای بدهید."
            : "This booking can no longer be verified. Search patients again, select the patient and an available time, then prepare a new booking.";

    public async Task<AssistantAction?> BindTargetAsync(
        AssistantContext context,
        AssistantAction action,
        Guid? selectedAppointmentId,
        CancellationToken cancellationToken)
    {
        if (IsCandidateBooking(action))
        {
            JsonObject? booking = ParseObject(action.ReviewPayload);
            CandidateBookingReview? current = await ReadCandidateBookingReviewAsync(context, action, cancellationToken);
            if (booking is null || current is null || !MatchesCandidateBookingReview(booking, current, requireIdentityBinding: false))
                return null;

            booking[ClinicAssistantActionReviewFields.BookingIdentityFingerprint] = current.IdentityFingerprint;
            return action with { ReviewPayload = booking.ToJsonString() };
        }

        if (!TryGetCancellationTarget(action, out Guid? targetId) || targetId is null ||
            selectedAppointmentId is { } selected && selected != targetId ||
            ParseObject(action.ReviewPayload) is not { } payload ||
            await ReadDetailsAsync(context, action, targetId.Value, cancellationToken) is not { } details)
            return null;

        payload.Remove(ClinicAssistantActionReviewFields.AppointmentReview);
        payload[ClinicAssistantActionReviewFields.CancellationTargetFingerprint] = details.Fingerprint;
        return action with { ReviewPayload = payload.ToJsonString() };
    }

    public async Task<bool> CanConfirmAsync(
        AssistantContext context,
        AssistantAction action,
        CancellationToken cancellationToken)
    {
        if (IsCandidateBooking(action))
        {
            JsonObject? payload = ParseObject(action.ReviewPayload);
            if (payload is null ||
                !AppointmentPresentation.IsCompleteReview(payload[ClinicAssistantActionReviewFields.AppointmentReview]) ||
                payload[ClinicAssistantActionReviewFields.Patient] is not JsonObject ||
                payload[ClinicAssistantActionReviewFields.BookingIdentityFingerprint] is not JsonValue)
                return false;

            CandidateBookingReview? current = await ReadCandidateBookingReviewAsync(context, action, cancellationToken);
            return current is not null && MatchesCandidateBookingReview(payload, current, requireIdentityBinding: true);
        }

        return !IsCancellation(action) ||
            await ReadBoundDetailsAsync(context, action, ParseObject(action.ReviewPayload), cancellationToken) is not null;
    }

    public async Task<AssistantAction> ProjectAsync(
        AssistantContext context,
        AssistantAction action,
        CancellationToken cancellationToken = default)
    {
        if (IsCandidateBooking(action))
        {
            JsonObject? candidateBooking = ParseObject(action.ReviewPayload);
            if (candidateBooking is null)
                return action with { ReviewPayload = string.Empty };

            CandidateBookingReview? current = await ReadCandidateBookingReviewAsync(context, action, cancellationToken);
            bool matches = current is not null && MatchesCandidateBookingReview(candidateBooking, current, requireIdentityBinding: true);
            candidateBooking.Remove(ClinicAssistantActionReviewFields.BookingIdentityFingerprint);
            if (matches)
            {
                return action with { ReviewPayload = candidateBooking.ToJsonString() };
            }

            candidateBooking[ClinicAssistantActionReviewFields.AppointmentReview] = null;
            candidateBooking[ClinicAssistantActionReviewFields.Patient] = null;

            return action with { ReviewPayload = candidateBooking.ToJsonString() };
        }

        if (context.IsVoice && IsBooking(action, out JsonObject? booking) && booking is not null)
        {
            booking[ClinicAssistantActionReviewFields.AppointmentReview] =
                IsAuthorizedScope(context, action) ? await ReadBookingDetailsAsync(booking, cancellationToken) : null;
            return action with { ReviewPayload = booking.ToJsonString() };
        }

        if (!IsCancellation(action) || ParseObject(action.ReviewPayload) is not { } payload)
            return action;

        JsonObject? details = await ReadBoundDetailsAsync(context, action, payload, cancellationToken);
        payload.Remove(ClinicAssistantActionReviewFields.CancellationTargetFingerprint);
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

    private static bool HasCandidateBookingReview(AssistantAction action)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(action.ReviewPayload);
            JsonElement review = document.RootElement;
            return TryGetProperty(review,
                       JsonNamingPolicy.CamelCase.ConvertName(nameof(OperationsActionReview.ActionType)),
                       out JsonElement actionType) &&
                   actionType.ValueKind == JsonValueKind.String &&
                   string.Equals(actionType.GetString(), BookAppointmentActionType, StringComparison.Ordinal) &&
                   TryGetGuid(review,
                       JsonNamingPolicy.CamelCase.ConvertName(nameof(OperationsActionReview.ActionId)),
                       out Guid proposalId) &&
                   proposalId == action.OwningProposalId &&
                    TryGetProperty(review, ClinicAssistantActionReviewFields.Appointment, out JsonElement appointment) &&
                    TryGetProperty(appointment, ClinicAssistantActionReviewFields.AppointmentShiftId, out JsonElement shiftId) &&
                    shiftId.ValueKind == JsonValueKind.String &&
                    Guid.TryParse(shiftId.GetString(), out Guid parsedShiftId) &&
                    parsedShiftId != Guid.Empty &&
                   TryGetProperty(review, ClinicAssistantActionReviewFields.Patient, out JsonElement patient) &&
                   HasPatientReview(patient) &&
                   TryGetProperty(review, ClinicAssistantActionReviewFields.AppointmentReview, out JsonElement details) &&
                   AppointmentPresentation.IsCompleteReview(details);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasPatientReview(JsonElement patient) =>
        TryGetProperty(patient, ClinicAssistantActionReviewFields.DisplayName, out JsonElement displayName) &&
        displayName.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(displayName.GetString());

    private async Task<CandidateBookingReview?> ReadCandidateBookingReviewAsync(
        AssistantContext context,
        AssistantAction action,
        CancellationToken cancellationToken)
    {
        if (!IsAuthorizedScope(context, action) ||
            action.OwningProposalId == Guid.Empty ||
            string.IsNullOrWhiteSpace(action.ToolCallId) ||
            string.IsNullOrWhiteSpace(action.ToolName))
            return null;

        AgentSchedulingContext scope = new(
            context.PracticeId,
            action.AgentRunId,
            action.ToolCallId,
            action.ToolName,
            context.AuthenticatedUserId);
        AgentSchedulingResult<AgentSchedulingProposal> proposalResult = await scheduling.GetPreparedProposalAsync(
            scope,
            AgentSchedulingOperation.BookAppointment,
            action.OwningProposalId,
            cancellationToken);
        AgentSchedulingProposal? proposal = proposalResult.Value;
        if (proposalResult.Status != AgentSchedulingStatus.Prepared ||
            proposal is null ||
            proposal.Id != action.OwningProposalId ||
            proposal.Operation != AgentSchedulingOperation.BookAppointment ||
            proposal.Appointment is not { } appointment ||
            appointment.ShiftId == Guid.Empty ||
            appointment.Date == default ||
            !Guid.TryParse(appointment.ReservingPartyId, out Guid patientId) ||
            patientId == Guid.Empty)
            return null;

        IReadOnlyDictionary<Guid, AssistantSearchCandidate> candidates = await patientSearch.DescribeAsync(
            context.PracticeId,
            context.AuthenticatedUserId,
            action.AgentRunId,
            [patientId],
            cancellationToken);
        if (!candidates.TryGetValue(patientId, out AssistantSearchCandidate? candidate) ||
            candidate is null ||
            string.IsNullOrWhiteSpace(candidate.DisplayName))
            return null;

        AppointmentReviewDetails details = await appointmentPresentation.GetBookingReviewDetailsAsync(
            new ReservationWriteDto
            {
                ShiftId = appointment.ShiftId,
                Date = appointment.Date,
                ReservingPartyId = appointment.ReservingPartyId,
                Status = ReservationStatus.Pending,
                EstimatedSessionLength = appointment.EstimatedSessionLength
            },
            cancellationToken);
        if (!AppointmentPresentation.IsCompleteReview(details) ||
            details.ServiceId is not { } serviceId ||
            details.ServiceProviderId is not { } providerId ||
            !string.Equals(details.PatientName, candidate.DisplayName, StringComparison.Ordinal))
            return null;

        return new(
            new OperationsPatientReview(candidate.DisplayName, candidate.MaskedIdentification, candidate.MaskedPhone),
            details,
            appointment.ShiftId,
            CreateBookingIdentityFingerprint(action.OwningProposalId, appointment.ShiftId, patientId, serviceId, providerId));
    }

    private static bool MatchesCandidateBookingReview(
        JsonObject payload,
        CandidateBookingReview current,
        bool requireIdentityBinding)
    {
        if (payload[ClinicAssistantActionReviewFields.Appointment] is not JsonObject appointment ||
            appointment[ClinicAssistantActionReviewFields.AppointmentShiftId] is not JsonValue shiftIdValue ||
            !shiftIdValue.TryGetValue(out string? shiftIdText) ||
            !Guid.TryParse(shiftIdText, out Guid shiftId) ||
            shiftId != current.ShiftId ||
            !AppointmentPresentation.HasSameReviewDetails(
                payload[ClinicAssistantActionReviewFields.AppointmentReview], current.AppointmentReview) ||
            payload[ClinicAssistantActionReviewFields.Patient] is not JsonObject patient ||
            !string.Equals(ReadString(patient, ClinicAssistantActionReviewFields.DisplayName), current.Patient.DisplayName, StringComparison.Ordinal) ||
            !string.Equals(ReadString(patient, ClinicAssistantActionReviewFields.MaskedIdentification), current.Patient.MaskedIdentification, StringComparison.Ordinal) ||
            !string.Equals(ReadString(patient, ClinicAssistantActionReviewFields.MaskedPhone), current.Patient.MaskedPhone, StringComparison.Ordinal))
            return false;

        if (!requireIdentityBinding)
            return true;

        return payload[ClinicAssistantActionReviewFields.BookingIdentityFingerprint] is JsonValue fingerprintValue &&
            fingerprintValue.TryGetValue(out string? fingerprint) &&
            string.Equals(fingerprint, current.IdentityFingerprint, StringComparison.Ordinal);
    }

    private static string CreateBookingIdentityFingerprint(
        Guid proposalId,
        Guid shiftId,
        Guid patientId,
        Guid serviceId,
        Guid providerId)
    {
        Span<byte> values = stackalloc byte[80];
        proposalId.TryWriteBytes(values[..16]);
        shiftId.TryWriteBytes(values[16..32]);
        patientId.TryWriteBytes(values[32..48]);
        serviceId.TryWriteBytes(values[48..64]);
        providerId.TryWriteBytes(values[64..80]);
        return Convert.ToHexString(SHA256.HashData(values));
    }

    private sealed record CandidateBookingReview(
        OperationsPatientReview Patient,
        AppointmentReviewDetails AppointmentReview,
        Guid ShiftId,
        string IdentityFingerprint);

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
        return AppointmentPresentation.IsCompleteReview(details)
            ? ToJson(details)
            : null;
    }

    private async Task<JsonObject?> ReadBoundDetailsAsync(
        AssistantContext context,
        AssistantAction action,
        JsonObject? payload,
        CancellationToken cancellationToken)
    {
        if (payload?[ClinicAssistantActionReviewFields.CancellationTargetFingerprint] is not JsonValue fingerprint ||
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
        if (!AppointmentPresentation.IsCompleteReview(details))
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

    private static string? ReadString(JsonObject payload, string propertyName) =>
        payload.TryGetPropertyValue(propertyName, out JsonNode? value) &&
        value is JsonValue jsonValue &&
        jsonValue.TryGetValue(out string? text)
            ? text
            : null;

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

    private static JsonObject ToJson(OperationsPatientReview patient) => new()
    {
        [ClinicAssistantActionReviewFields.DisplayName] = JsonValue.Create(patient.DisplayName),
        [ClinicAssistantActionReviewFields.MaskedIdentification] = JsonValue.Create(patient.MaskedIdentification),
        [ClinicAssistantActionReviewFields.MaskedPhone] = JsonValue.Create(patient.MaskedPhone)
    };
}
