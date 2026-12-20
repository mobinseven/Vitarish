using System.Text.Json;
using Vitarish.Appointments.Application.Abstractions;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Appointments.Domain.Models;
using Vitarish.Appointments.Domain.Services;
using Vitarish.Entities.Contracts.Models;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Intelligence.Application.Agents;

namespace Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Appointments;

public sealed class AppointmentAgentCapability(
    CheckAppointmentAvailabilityTool check,
    PrepareAppointmentTool prepare) : AssistantCapability([check, prepare], [
        AssistantActionPolicies.Prepare("create_appointment", "appointments", [AppointmentsAssistantCapability.CreatePermission], toolNames: ["prepare_appointment"], retryClassification: AssistantActionRetryClassification.Retryable)
    ])
{
    public override string Name => "Appointments";
    public override string Description => "Check appointment availability and prepare an exact proposal for later explicit confirmation.";
    public override IReadOnlySet<string> RequiredPermissions { get; } =
        new HashSet<string>(StringComparer.Ordinal) { AppointmentsAssistantCapability.ReadPermission, AppointmentsAssistantCapability.CreatePermission };
    public override string GetInstructions() =>
        "Use appointment query tools for existing appointments. Ask for a local date and time, duration, and appointment type or service when preparing a new appointment; do not commit it.";
}

public sealed class AppointmentReadAgentCapability(
    GetNextPatientAppointmentTool next,
    ListPatientAppointmentsTool list,
    CountPatientAppointmentsTool count) : AssistantCapability([next, list, count])
{
    public override string Name => "AppointmentReads";
    public override string Description => "Read upcoming and past appointments for one authorized patient.";
    public override IReadOnlySet<string> RequiredPermissions { get; } = new HashSet<string>(StringComparer.Ordinal);
    public override string GetInstructions() =>
        "Use these tools for factual appointment questions. In practice scope, resolve the patient with search first and pass the current candidate token. Do not infer unavailable schedule details.";
    public override bool IsAvailable(AssistantContext context) => context.SubjectKind switch
    {
        AssistantSubjects.PatientKind => context.Permissions.Contains(AppointmentsAssistantCapability.ReadPermission) ||
            context.Role == AssistantOperationsScope.PlatformAdminRole,
        AssistantSubjects.PracticeKind => context.IsVoice && context.Role == AssistantOperationsScope.TenantOwnerRole,
        _ => false
    };
}

public sealed class PatientAppointmentQueryService(
    IReservationManager reservations,
    IShiftManager shifts,
    IShiftBookableDateQueryService occurrences,
    IAssistantPatientSearch patientSearch)
{
    public async Task<PatientAppointmentQueryResult> QueryAsync(
        AgentExecutionContext context, bool future, int take, string? candidateToken, CancellationToken cancellationToken)
    {
        IReadOnlyList<PatientAppointmentSummary> appointments =
            await QueryAllAsync(context, future, candidateToken, cancellationToken);

        PatientAppointmentSummary[] selected = (future
            ? appointments.OrderBy(AppointmentStart)
            : appointments.OrderByDescending(AppointmentStart))
            .Take(Math.Clamp(take, 1, 100)).ToArray();
        return new(selected, appointments.Count > selected.Length);
    }

    public async Task<int> CountAsync(AgentExecutionContext context, bool future, string? candidateToken, CancellationToken cancellationToken)
        => (await QueryAllAsync(context, future, candidateToken, cancellationToken)).Count;

    private async Task<IReadOnlyList<PatientAppointmentSummary>> QueryAllAsync(
        AgentExecutionContext context, bool future, string? candidateToken, CancellationToken cancellationToken)
    {
        if (context.Metadata is null ||
            !context.Metadata.TryGetValue(AssistantRunMetadata.PatientId, out string? routePatientId) ||
            !context.Metadata.TryGetValue(AssistantRunMetadata.SubjectKind, out string? subjectKind))
            throw new InvalidOperationException("The trusted patient appointment scope is incomplete.");
        string patientId;
        if (subjectKind == AssistantSubjects.PatientKind)
        {
            if (!Guid.TryParse(routePatientId, out _ ) || !string.IsNullOrWhiteSpace(candidateToken)) throw new InvalidOperationException("Patient appointment reads use the route-bound patient.");
            patientId = routePatientId;
        }
        else if (subjectKind == AssistantSubjects.PracticeKind &&
                 Guid.TryParse(routePatientId, out Guid empty) && empty == Guid.Empty && !string.IsNullOrWhiteSpace(candidateToken))
        {
            AssistantCandidateReference? candidate = await patientSearch.ResolveAsync(context.Metadata[AssistantRunMetadata.PracticeId], context.Metadata[AssistantRunMetadata.AuthenticatedUserId], context.ExecutionId, candidateToken, cancellationToken);
            if (candidate is null) throw new KeyNotFoundException("The patient candidate expired or is no longer available.");
            patientId = candidate.PatientId.ToString("D");
        }
        else throw new InvalidOperationException("Practice appointment reads require a current patient candidate.");

        DateTimeOffset now = CurrentTime(context);
        DateOnly utcDate = DateOnly.FromDateTime(now.UtcDateTime);
        ReservationDescriptorDto descriptor = new()
        {
            ReservingPartyId = patientId,
            IsHold = false,
            // A shift's local date can differ from UTC and from the practice date.
            DateFrom = future ? utcDate.AddDays(-1) : null,
            DateTo = future ? null : utcDate.AddDays(1),
            Skip = 0,
            // Classification depends on the shift's local start time, so pagination
            // must happen after reservations and shifts have been joined.
            Take = int.MaxValue
        };

        EntityResult<IReadOnlyList<ReservationReadDto>> result =
            await reservations.GetListAsync(descriptor, cancellationToken);
        if (result.IsFailure || result.Value is null)
            throw new InvalidOperationException("Patient appointments could not be loaded.");

        List<PatientAppointmentSummary> appointments = [];
        foreach (ReservationReadDto reservation in result.Value.Where(item =>
                     !item.IsHold && ReservationBookingStatus.Booked.Contains(item.Status)))
        {
            EntityResult<ShiftReadDto> shift = await shifts.GetAsync(reservation.ShiftId, cancellationToken);
            if (future && shift.Value is { } knownShift &&
                reservation.Date < DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(
                    now, TimeZoneInfo.FindSystemTimeZoneById(knownShift.TimeZone)).DateTime))
                continue;

            IReadOnlyList<ShiftReservationReadDto> scheduled = shift.Value is null ? [] :
                await occurrences.GetScheduledDatesAsync(reservation.ShiftId,
                    new ShiftDateRangeQuery { DateFrom = reservation.Date, DateTo = reservation.Date }, cancellationToken);
            ShiftReservationReadDto? occurrence = scheduled.SingleOrDefault(item =>
                item.ShiftId == reservation.ShiftId && item.Date == reservation.Date);
            if (shift.Value is null || occurrence is null)
            {
                if (future)
                    throw new InvalidOperationException("The schedule for an upcoming appointment could not be verified.");
                if (reservation.Date >= utcDate) continue;
                appointments.Add(new(
                    reservation.Id, reservation.Date, null, null, null,
                    reservation.Status.ToString(), reservation.ShiftId, false, reservation.UpdatedAt ?? reservation.CreatedAt));
                continue;
            }
            PatientAppointmentSummary appointment = new(
                reservation.Id, occurrence.Date, occurrence.StartTime, occurrence.EndTime,
                shift.Value.TimeZone, reservation.Status.ToString(), reservation.ShiftId, true, reservation.UpdatedAt ?? reservation.CreatedAt);
            if ((AppointmentStart(appointment) > now) == future)
                appointments.Add(appointment);
        }

        return appointments;
    }

    private static DateTimeOffset CurrentTime(AgentExecutionContext context) =>
        context.Metadata?.TryGetValue(AssistantRunMetadata.CurrentUtc, out string? value) == true &&
            DateTimeOffset.TryParse(value, out DateTimeOffset parsed) ? parsed : DateTimeOffset.UtcNow;

    private static DateTimeOffset AppointmentStart(PatientAppointmentSummary appointment)
    {
        if (appointment.StartTime is not { } start || appointment.TimeZone is not { } zoneId)
            return new(appointment.Date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        DateTime local = appointment.Date.ToDateTime(start);
        return new(local, zone.GetUtcOffset(local));
    }
}

public sealed record PatientAppointmentSummary(
    Guid ReservationId, DateOnly Date, TimeOnly? StartTime, TimeOnly? EndTime,
    string? TimeZone, string Status, Guid ShiftId, bool ScheduleAvailable, DateTime SourceUpdatedAt);
public sealed record PatientAppointmentQueryResult(IReadOnlyList<PatientAppointmentSummary> Appointments, bool HasMore);

public abstract class AppointmentQueryTool(PatientAppointmentQueryService queries) : IAppointmentsAssistantTool
{
    protected PatientAppointmentQueryService Queries { get; } = queries;
    public abstract AgentToolDefinition Definition { get; }
    public abstract Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default);
    protected static bool Future(JsonElement args) =>
        !args.TryGetProperty("period", out JsonElement period) ||
        string.Equals(period.GetString(), "future", StringComparison.OrdinalIgnoreCase);
    protected static int Limit(JsonElement args) =>
        args.TryGetProperty("limit", out JsonElement limit) && limit.TryGetInt32(out int value) ? value : 20;
    protected static AgentToolResult Result(AgentToolCall call, object? value) =>
        new(call.Id, JsonSerializer.Serialize(value));
    protected static string? CandidateToken(JsonElement args) => args.TryGetProperty("candidateToken", out JsonElement token) ? token.GetString() : null;
}

public sealed class GetNextPatientAppointmentTool(PatientAppointmentQueryService queries) : AppointmentQueryTool(queries)
{
    public override AgentToolDefinition Definition { get; } = new(Vitarish.Clinic.Application.Assistant.Presentation.ClinicPresentableToolNames.GetNextPatientAppointment, "Get the current patient's next scheduled appointment.", "{\"type\":\"object\",\"properties\":{\"candidateToken\":{\"type\":\"string\"}},\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument args = JsonDocument.Parse(call.ArgumentsJson);
        PatientAppointmentQueryResult appointments = await Queries.QueryAsync(context, true, 1, CandidateToken(args.RootElement), cancellationToken);
        return Result(call, new { found = appointments.Appointments.Count > 0, appointment = appointments.Appointments.FirstOrDefault(), appointments.HasMore });
    }
}

public sealed class ListPatientAppointmentsTool(PatientAppointmentQueryService queries) : AppointmentQueryTool(queries)
{
    private const string Schema = "{\"type\":\"object\",\"properties\":{\"period\":{\"type\":\"string\",\"enum\":[\"future\",\"past\"]},\"limit\":{\"type\":\"integer\"},\"candidateToken\":{\"type\":\"string\"}},\"additionalProperties\":false}";
    public override AgentToolDefinition Definition { get; } = new(Vitarish.Clinic.Application.Assistant.Presentation.ClinicPresentableToolNames.ListPatientAppointments, "List the current patient's scheduled appointments in the past or future.", Schema);
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument args = JsonDocument.Parse(call.ArgumentsJson);
        bool future = Future(args.RootElement);
        PatientAppointmentQueryResult appointments = await Queries.QueryAsync(context, future, Limit(args.RootElement), CandidateToken(args.RootElement), cancellationToken);
        return Result(call, new { period = future ? "future" : "past", appointments = appointments.Appointments, appointments.HasMore });
    }
}

public sealed class CountPatientAppointmentsTool(PatientAppointmentQueryService queries) : AppointmentQueryTool(queries)
{
    public override AgentToolDefinition Definition { get; } = new(Vitarish.Clinic.Application.Assistant.Presentation.ClinicPresentableToolNames.CountPatientAppointments, "Count the current patient's scheduled appointments in the past or future.", "{\"type\":\"object\",\"properties\":{\"period\":{\"type\":\"string\",\"enum\":[\"future\",\"past\"]},\"candidateToken\":{\"type\":\"string\"}},\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument args = JsonDocument.Parse(call.ArgumentsJson);
        bool future = Future(args.RootElement);
        int count = await Queries.CountAsync(context, future, CandidateToken(args.RootElement), cancellationToken);
        return Result(call, new { period = future ? "future" : "past", count });
    }
}

public abstract class AppointmentTool(IPatientAppointmentAgentCapability capability) : IAppointmentsAssistantTool
{
    protected IPatientAppointmentAgentCapability Capability { get; } = capability;
    public abstract AgentToolDefinition Definition { get; }
    public abstract Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default);

    protected static (Guid PatientId, string PracticeId, string TimeZone) Scope(AgentExecutionContext context)
    {
        if (context.Metadata is null ||
            !context.Metadata.TryGetValue("patientId", out string? patient) || !Guid.TryParse(patient, out Guid patientId) ||
            !context.Metadata.TryGetValue(AssistantRunMetadata.PracticeId, out string? practiceId) ||
            !context.Metadata.TryGetValue(AssistantRunMetadata.TimeZone, out string? timeZone))
            throw new InvalidOperationException("The trusted patient appointment scope is incomplete.");
        return (patientId, practiceId, timeZone);
    }

    protected static PatientAppointmentRequest Request(JsonElement args, AgentExecutionContext context)
    {
        var scope = Scope(context);
        return new(scope.PatientId, scope.PracticeId,
            args.GetProperty("requestedLocalDateTime").GetString()!,
            args.TryGetProperty("durationMinutes", out JsonElement duration) ? duration.GetInt32() : null,
            String(args, "appointmentType"), String(args, "servicePreference"),
            String(args, "practitionerPreference"), String(args, "description"), scope.TimeZone);
    }

    protected static AgentToolResult Result(AgentToolCall call, object? value) =>
        new(call.Id, JsonSerializer.Serialize(value));
    private static string? String(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement property) ? property.GetString() : null;

    protected const string RequestSchema = """
        {"type":"object","properties":{"requestedLocalDateTime":{"type":"string"},"durationMinutes":{"type":"integer"},"appointmentType":{"type":"string"},"servicePreference":{"type":"string"},"practitionerPreference":{"type":"string"},"description":{"type":"string"}},"required":["requestedLocalDateTime"],"additionalProperties":false}
        """;
}

public sealed class CheckAppointmentAvailabilityTool(IPatientAppointmentAgentCapability capability) : AppointmentTool(capability)
{
    public override AgentToolDefinition Definition { get; } = new(Vitarish.Clinic.Application.Assistant.Presentation.ClinicPresentableToolNames.CheckAppointmentAvailability, "Check matching availability for the current patient and practice.", RequestSchema);
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument args = JsonDocument.Parse(call.ArgumentsJson);
        return Result(call, await Capability.CheckAvailabilityAsync(Request(args.RootElement, context), cancellationToken));
    }
}

public sealed class PrepareAppointmentTool(IPatientAppointmentAgentCapability capability) : AppointmentTool(capability), IAssistantPreparationTool
{
    public override AgentToolDefinition Definition { get; } = new("prepare_appointment", "Prepare an immutable appointment proposal for explicit review; this does not book.", RequestSchema);
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument args = JsonDocument.Parse(call.ArgumentsJson);
        return Result(call, await Capability.PrepareAsync(Request(args.RootElement, context), cancellationToken));
    }

    public AssistantPreparedAction? GetPreparedAction(AgentToolResult result)
    {
        AppointmentProposalResult? preparation = JsonSerializer.Deserialize<AppointmentProposalResult>(result.Output);
        return preparation is { Status: AppointmentProposalResultStatus.Prepared, Proposal: { } proposal }
            ? new("Appointments", "create_appointment", proposal.Id, JsonSerializer.Serialize(proposal), proposal.ExpiresAt)
            : null;
    }
}

public sealed class ConfirmAppointmentTool(IPatientAppointmentAgentCapability capability) : AppointmentTool(capability)
{
    public override AgentToolDefinition Definition { get; } = new("confirm_appointment", "Confirm a previously reviewed immutable appointment proposal.",
        "{\"type\":\"object\",\"properties\":{\"proposalId\":{\"type\":\"string\"}},\"required\":[\"proposalId\"],\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument args = JsonDocument.Parse(call.ArgumentsJson);
        Guid proposalId = args.RootElement.GetProperty("proposalId").GetGuid();
        var scope = Scope(context);
        return Result(call, await Capability.ConfirmAsync(proposalId, scope.PatientId, scope.PracticeId, cancellationToken));
    }
}
