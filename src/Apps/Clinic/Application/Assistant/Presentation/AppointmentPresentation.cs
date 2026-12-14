using System.Text.Json;
using System.Globalization;
using Vitarish.Appointments.Application.Abstractions;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Appointments.Domain.Enums;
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
    IPatientDirectory patients)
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
        return ResolveDetailsAsync(ToReviewTarget(reservation), [], [], [], [], cancellationToken);
    }

    public Task<AppointmentReviewDetails> GetBookingReviewDetailsAsync(
        ReservationWriteDto request,
        CancellationToken cancellationToken) =>
        ResolveDetailsAsync(new(request.ShiftId, request.ReservingPartyId, request.Date, request.Status,
            request.EstimatedSessionLength), [], [], [], [], cancellationToken);

    private static ReviewTarget ToReviewTarget(ReservationReadDto reservation) =>
        new(reservation.ShiftId, reservation.ReservingPartyId, reservation.Date, reservation.Status, reservation.EstimatedSessionLength);

    private sealed record ReviewTarget(Guid ShiftId, string? ReservingPartyId, DateOnly Date,
        ReservationStatus Status, TimeSpan? EstimatedSessionLength);

    private async Task<AppointmentReviewDetails> ResolveDetailsAsync(
        ReviewTarget reservation,
        Dictionary<Guid, ShiftReadDto?> shiftById,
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
            shift?.StartTime,
            string.IsNullOrWhiteSpace(shift?.TimeZone) ? null : shift.TimeZone,
            Enum.IsDefined(reservation.Status) ? reservation.Status.ToString() : null,
            reservation.EstimatedSessionLength is { } duration && duration > TimeSpan.Zero
                ? duration.TotalMinutes
                : null);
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
    double? EstimatedSessionMinutes);
