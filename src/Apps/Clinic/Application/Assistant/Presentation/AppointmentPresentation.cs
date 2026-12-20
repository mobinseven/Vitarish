using System.Text.Json;
using System.Text.Json.Nodes;
using System.Globalization;
using System.Text.Json.Serialization;
using Vitarish.Appointments.Application.Abstractions;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Appointments.Domain.Enums;
using Vitarish.Appointments.Domain.Models;
using Vitarish.Clinic.Application.Abstractions;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Intelligence.Application.GuidedSurfaces;

namespace Vitarish.Clinic.Application.Assistant.Presentation;

/// <summary>Enriches the authorized reservation rows for the browser while preserving the model-facing reply.</summary>
public sealed class AppointmentPresentation(
    IAccessControlledShiftManager shifts,
    IServiceManager services,
    IServiceProviderManager providers,
    IPatientDirectory patients,
    IShiftBookableDateQueryService occurrences)
{
    public async Task<AgentToolResult> AddAsync(
        AgentToolResult result,
        IReadOnlyList<ReservationReadDto> reservations,
        bool isList,
        CancellationToken cancellationToken)
    {
        if (reservations.Count == 0) return result;
        using JsonDocument output = JsonDocument.Parse(result.Output);
        PresentableResult? presentation = isList
            ? ClinicAssistantPresentations.OperationsAppointmentList(output.RootElement)
            : ClinicAssistantPresentations.OperationsAppointment(output.RootElement);
        if (presentation is null) return result;

        var byReference = reservations.ToDictionary(reservation => reservation.Id.ToString());
        Dictionary<Guid, ShiftReadDto?> shiftById = [];
        Dictionary<(Guid ShiftId, DateOnly Date), ShiftReservationReadDto?> occurrenceByDate = [];
        Dictionary<Guid, string?> serviceNames = [];
        Dictionary<Guid, string?> providerNames = [];
        Dictionary<Guid, string?> patientNames = [];
        List<PresentableRecord> records = [];
        foreach (PresentableRecord record in presentation.Records)
        {
            ReservationReadDto reservation = byReference[record.Reference];
            AppointmentReviewDetails details = await ResolveDetailsAsync(
                ToReviewTarget(reservation),
                shiftById,
                occurrenceByDate,
                serviceNames,
                providerNames,
                patientNames,
                cancellationToken);

            var fields = new Dictionary<string, PresentableField>(record.Fields)
            {
                [ClinicAssistantAppointmentFields.PatientName] = PresentableField.Text(details.PatientName),
                [ClinicAssistantAppointmentFields.ServiceName] = PresentableField.Text(details.ServiceName),
                [ClinicAssistantAppointmentFields.ProviderName] = PresentableField.Text(details.ProviderName),
                [ClinicAssistantAppointmentFields.ShiftStartTime] = PresentableField.Text(details.ShiftStartTime?.ToString("HH:mm", CultureInfo.InvariantCulture)),
                [ClinicAssistantAppointmentFields.TimeZone] = PresentableField.Text(details.TimeZone)
            };
            records.Add(record with { Fields = fields });
        }

        return result with { Presentation = presentation with { Records = records } };
    }

    public Task<AppointmentReviewDetails> GetReviewDetailsAsync(
        ReservationReadDto reservation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        return ResolveDetailsAsync(ToReviewTarget(reservation), [], [], [], [], [], cancellationToken);
    }

    public Task<AppointmentReviewDetails> GetBookingReviewDetailsAsync(
        ReservationWriteDto request,
        CancellationToken cancellationToken) =>
        ResolveDetailsAsync(new(request.ShiftId, request.ReservingPartyId, request.Date, request.Status,
            request.EstimatedSessionLength), [], [], [], [], [], cancellationToken);

    public static bool IsCompleteReview(AppointmentReviewDetails? review) =>
        review is not null &&
        !string.IsNullOrWhiteSpace(review.PatientName) &&
        !string.IsNullOrWhiteSpace(review.ServiceName) &&
        !string.IsNullOrWhiteSpace(review.ProviderName) &&
        review.Date is not null &&
        review.ShiftStartTime is not null &&
        !string.IsNullOrWhiteSpace(review.TimeZone) &&
        !string.IsNullOrWhiteSpace(review.Status);

    public static bool IsCompleteReview(JsonNode? review) => ReadCompleteReview(review) is not null;

    public static bool IsCompleteReview(JsonElement review) => ReadCompleteReview(review) is not null;

    public static AppointmentReviewDetails? ReadCompleteReview(JsonNode? review) =>
        review is JsonObject value ? Complete(ToReviewDetails(value)) : null;

    public static AppointmentReviewDetails? ReadCompleteReview(JsonElement review) =>
        review.ValueKind == JsonValueKind.Object ? Complete(ToReviewDetails(review)) : null;

    public static bool HasSameReviewDetails(JsonNode? stored, AppointmentReviewDetails current) =>
        ReadCompleteReview(stored) is { } existing && IsCompleteReview(current) &&
        string.Equals(existing.PatientName, current.PatientName, StringComparison.Ordinal) &&
        string.Equals(existing.ServiceName, current.ServiceName, StringComparison.Ordinal) &&
        string.Equals(existing.ProviderName, current.ProviderName, StringComparison.Ordinal) &&
        existing.Date == current.Date &&
        existing.ShiftStartTime == current.ShiftStartTime &&
        string.Equals(existing.TimeZone, current.TimeZone, StringComparison.Ordinal) &&
        string.Equals(existing.Status, current.Status, StringComparison.Ordinal) &&
        existing.EstimatedSessionMinutes == current.EstimatedSessionMinutes;

    private static AppointmentReviewDetails? Complete(AppointmentReviewDetails details) =>
        IsCompleteReview(details) ? details : null;

    private static AppointmentReviewDetails ToReviewDetails(JsonObject review) => new(
        ReadString(review, ClinicAssistantAppointmentFields.PatientName),
        ReadString(review, ClinicAssistantAppointmentFields.ServiceName),
        ReadString(review, ClinicAssistantAppointmentFields.ProviderName),
        ParseDate(ReadString(review, ClinicAssistantAppointmentFields.Date)),
        ParseTime(ReadString(review, ClinicAssistantAppointmentFields.ShiftStartTime)),
        ReadString(review, ClinicAssistantAppointmentFields.TimeZone),
        ReadString(review, ClinicAssistantAppointmentFields.Status),
        ReadNumber(review, ClinicAssistantAppointmentFields.EstimatedSessionMinutes));

    private static AppointmentReviewDetails ToReviewDetails(JsonElement review) => new(
        ReadString(review, ClinicAssistantAppointmentFields.PatientName),
        ReadString(review, ClinicAssistantAppointmentFields.ServiceName),
        ReadString(review, ClinicAssistantAppointmentFields.ProviderName),
        ParseDate(ReadString(review, ClinicAssistantAppointmentFields.Date)),
        ParseTime(ReadString(review, ClinicAssistantAppointmentFields.ShiftStartTime)),
        ReadString(review, ClinicAssistantAppointmentFields.TimeZone),
        ReadString(review, ClinicAssistantAppointmentFields.Status),
        ReadNumber(review, ClinicAssistantAppointmentFields.EstimatedSessionMinutes));

    private static string? ReadString(JsonObject review, string propertyName) =>
        review.TryGetPropertyValue(propertyName, out JsonNode? value) &&
        value is JsonValue jsonValue &&
        jsonValue.TryGetValue(out string? text)
            ? text
            : null;

    private static string? ReadString(JsonElement review, string propertyName)
    {
        foreach (JsonProperty property in review.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase) &&
                property.Value.ValueKind == JsonValueKind.String)
                return property.Value.GetString();
        }

        return null;
    }

    private static double? ReadNumber(JsonObject review, string propertyName) =>
        review.TryGetPropertyValue(propertyName, out JsonNode? value) &&
        value is JsonValue jsonValue &&
        jsonValue.TryGetValue(out double number)
            ? number
            : null;

    private static double? ReadNumber(JsonElement review, string propertyName)
    {
        foreach (JsonProperty property in review.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase) &&
                property.Value.ValueKind == JsonValueKind.Number &&
                property.Value.TryGetDouble(out double number))
                return number;
        }

        return null;
    }

    private static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            ? date
            : null;

    private static TimeOnly? ParseTime(string? value) =>
        TimeOnly.TryParseExact(value, ["HH:mm:ss", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly time)
            ? time
            : null;

    private static ReviewTarget ToReviewTarget(ReservationReadDto reservation) =>
        new(reservation.ShiftId, reservation.ReservingPartyId, reservation.Date, reservation.Status, reservation.EstimatedSessionLength);

    private sealed record ReviewTarget(Guid ShiftId, string? ReservingPartyId, DateOnly Date,
        ReservationStatus Status, TimeSpan? EstimatedSessionLength);

    private async Task<AppointmentReviewDetails> ResolveDetailsAsync(
        ReviewTarget reservation,
        Dictionary<Guid, ShiftReadDto?> shiftById,
        Dictionary<(Guid ShiftId, DateOnly Date), ShiftReservationReadDto?> occurrenceByDate,
        Dictionary<Guid, string?> serviceNames,
        Dictionary<Guid, string?> providerNames,
        Dictionary<Guid, string?> patientNames,
        CancellationToken cancellationToken)
    {
        if (!shiftById.TryGetValue(reservation.ShiftId, out ShiftReadDto? shift))
        {
            shift = (await shifts.GetAsync(reservation.ShiftId, cancellationToken)).Value;
            shiftById[reservation.ShiftId] = shift;
        }

        var occurrenceKey = (reservation.ShiftId, reservation.Date);
        if (!occurrenceByDate.TryGetValue(occurrenceKey, out ShiftReservationReadDto? occurrence) && shift is not null)
        {
            IReadOnlyList<ShiftReservationReadDto> scheduled = await occurrences.GetScheduledDatesAsync(
                reservation.ShiftId, new ShiftDateRangeQuery { DateFrom = reservation.Date, DateTo = reservation.Date },
                cancellationToken);
            occurrence = scheduled.SingleOrDefault(item => item.ShiftId == reservation.ShiftId && item.Date == reservation.Date);
            occurrenceByDate.Add(occurrenceKey, occurrence);
        }

        string? patientName = null;
        if (Guid.TryParse(reservation.ReservingPartyId, out Guid patientId) && !patientNames.TryGetValue(patientId, out patientName))
        {
            patientName = (await patients.FindByIdAsync(patientId, cancellationToken))?.Name;
            patientNames[patientId] = patientName;
        }

        string? serviceName = null;
        if (shift?.ServiceId is Guid serviceId && !serviceNames.TryGetValue(serviceId, out serviceName))
        {
            serviceName = (await services.GetAsync(serviceId, cancellationToken)).Value?.Name;
            serviceNames[serviceId] = serviceName;
        }

        string? providerName = null;
        if (shift?.ServiceProviderId is Guid providerId && !providerNames.TryGetValue(providerId, out providerName))
        {
            providerName = (await providers.GetAsync(providerId, cancellationToken)).Value?.Name;
            providerNames[providerId] = providerName;
        }

        return new(
            string.IsNullOrWhiteSpace(patientName) ? null : patientName,
            string.IsNullOrWhiteSpace(serviceName) ? null : serviceName,
            string.IsNullOrWhiteSpace(providerName) ? null : providerName,
            reservation.Date == default ? null : reservation.Date,
            occurrence?.StartTime,
            string.IsNullOrWhiteSpace(shift?.TimeZone) ? null : shift.TimeZone,
            Enum.IsDefined(reservation.Status) ? reservation.Status.ToString() : null,
            reservation.EstimatedSessionLength is { } duration && duration > TimeSpan.Zero
                ? duration.TotalMinutes
                : null)
        {
            ServiceId = shift?.ServiceId,
            ServiceProviderId = shift?.ServiceProviderId
        };
    }
}

public sealed record AppointmentReviewDetails(
    string? PatientName,
    string? ServiceName,
    string? ProviderName,
    DateOnly? Date,
    TimeOnly? ShiftStartTime,
    string? TimeZone,
    string? Status,
    double? EstimatedSessionMinutes)
{
    [JsonIgnore]
    public Guid? ServiceId { get; init; }

    [JsonIgnore]
    public Guid? ServiceProviderId { get; init; }
}
