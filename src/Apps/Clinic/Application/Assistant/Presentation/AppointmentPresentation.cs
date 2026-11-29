using System.Text.Json;
using Vitarish.Appointments.Application.Abstractions;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Clinic.Application.Abstractions;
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
    private const string PatientName = "patientName";
    private const string ServiceName = "serviceName";
    private const string ProviderName = "providerName";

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

            var fields = new Dictionary<string, PresentableField>(record.Fields)
            {
                [PatientName] = PresentableField.Text(patientName),
                [ServiceName] = PresentableField.Text(serviceName),
                [ProviderName] = PresentableField.Text(providerName)
            };
            records.Add(record with { Fields = fields });
        }

        return result with { Presentation = presentation with { Records = records } };
    }
}
