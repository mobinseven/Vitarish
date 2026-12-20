using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Appointments.Domain.Enums;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Presentation;
using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Intelligence.Application.Agents;
using static Vitarish.Clinic.Application.Assistant.Operations.AppointmentAdministrationPayload;
using static Vitarish.Clinic.Application.Assistant.Operations.OperationsActionReview;

namespace Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Operations;

public sealed class OperationsAgentCapability(IEnumerable<IClinicOperationsAgentTool> tools)
    : AssistantCapability([.. tools], [
        AssistantActionPolicies.Prepare(BookAppointmentActionType, AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], [ClinicAssistantActionToolNames.PrepareBookAppointment]),
        AssistantActionPolicies.Prepare(RescheduleAppointmentActionType, AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], [ClinicAssistantActionToolNames.PrepareRescheduleAppointment]),
        AssistantActionPolicies.Prepare(CancelAppointmentActionType, AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], [PrepareCancelAppointmentToolName]),
        AssistantActionPolicies.Prepare(RejectAppointmentActionType, AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], [ClinicAssistantActionToolNames.PrepareRejectAppointment]),
        AssistantActionPolicies.Prepare(CreateShiftActionType, AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], [ClinicAssistantActionToolNames.PrepareCreateShift]),
        AssistantActionPolicies.Prepare(DatedShiftActionContract.ActionType, DatedShiftActionContract.Workflow, [],
            [AssistantOperationsScope.TenantOwnerRole], [DatedShiftActionContract.PrepareTool],
            retryClassification: AssistantActionRetryClassification.Idempotent),
        AssistantActionPolicies.Prepare(EditShiftActionType, AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], [ClinicAssistantActionToolNames.PrepareEditShift]),
        AssistantActionPolicies.Prepare(CloseShiftActionType, AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], [ClinicAssistantActionToolNames.PrepareCloseShift]),
        AssistantActionPolicies.Prepare(CancelShiftActionType, AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], [ClinicAssistantActionToolNames.PrepareCancelShift]),
        AssistantActionPolicies.Prepare(ArchiveShiftActionType, AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], [ClinicAssistantActionToolNames.PrepareArchiveShift]),
        AssistantActionPolicies.Prepare(AppointmentAdministrationToolName, AppointmentAdministrationWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], [AppointmentAdministrationToolName], revisable: true),
        AssistantActionPolicies.Prepare("reminder_manage", "reminder-management", [], [AssistantOperationsScope.TenantOwnerRole], ["reminder_manage"]),
        AssistantActionPolicies.Direct("confirm_appointment", AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], ["operations_confirm_appointment"]),
        AssistantActionPolicies.Direct("present_appointment", AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], [PresentOperationTool.PresentAppointmentToolName]),
        AssistantActionPolicies.Direct("complete_appointment", AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], ["operations_complete_appointment"]),
        AssistantActionPolicies.Direct("activate_shift", AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], ["operations_activate_shift"]),
        AssistantActionPolicies.Direct("pause_shift", AppointmentOperationsWorkflowKey, [], [AssistantOperationsScope.TenantOwnerRole], ["operations_pause_shift"])
    ])
{
    public override string Name => "Operations";
    public override string Description => "Search patients and inspect or safely operate the authenticated practice schedule.";
    public override IReadOnlySet<string> RequiredPermissions { get; } = new HashSet<string>(StringComparer.Ordinal);
    public override bool IsAvailable(AssistantContext context) =>
        context.SubjectKind == "practice" &&
        AssistantOperationsScope.IsAuthorizedRole(context.Role);
    public override string GetInstructions() =>
        "Use patient search before patient appointment operations. The manifest action policy lists any direct transition. " +
        "All other schedule mutations create immutable proposals for explicit review; never claim a proposal was executed during the run. " +
        "When an occurrence is selected, use the dated shift proposal tool. Review applies to that occurrence alone.";
}

public interface IClinicOperationsAgentTool : IAgentTool;

public abstract class OperationsTool(IAppointmentSchedulingAgentCapability scheduling) : IClinicOperationsAgentTool
{
    protected IAppointmentSchedulingAgentCapability Scheduling { get; } = scheduling;
    public abstract AgentToolDefinition Definition { get; }
    public abstract Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default);
    protected static AgentSchedulingContext Scope(AgentToolCall call, AgentExecutionContext context) =>
        new(Required(context, AssistantRunMetadata.PracticeId), context.ExecutionId, call.Id, call.Name, Required(context, AssistantRunMetadata.AuthenticatedUserId));
    protected static string Required(AgentExecutionContext context, string key) =>
        context.Metadata is not null && context.Metadata.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value : throw new InvalidOperationException($"The operations scope is missing {key}.");
    protected static AgentToolResult Result<T>(AgentToolCall call, T value)
    {
        JsonTypeInfo<T> typeInfo = (JsonTypeInfo<T>?)OperationsAgentToolJsonSerializerContext.Default.GetTypeInfo(typeof(T))
            ?? throw new InvalidOperationException($"No source-generated JSON metadata is registered for {typeof(T).Name}.");
        return new(call.Id, JsonSerializer.Serialize(value, typeInfo));
    }

    protected static AgentToolResult ResultWithoutPatientIdentity(
        AgentToolCall call,
        AgentSchedulingResult<IReadOnlyList<Vitarish.Appointments.Domain.Dto.ReservationReadDto>> result) =>
        Result(call, new OperationsAgentToolResponse<IReadOnlyList<OperationsAppointmentRead>>(
            result.Status.ToString(),
            result.Value?.Select(OperationsAppointmentRead.From).ToArray(),
            result.OperationId,
            result.Message));

    protected static AgentToolResult ResultWithoutPatientIdentity(
        AgentToolCall call,
        AgentSchedulingResult<Vitarish.Appointments.Domain.Dto.ReservationReadDto> result) =>
        Result(call, new OperationsAgentToolResponse<OperationsAppointmentRead>(
            result.Status.ToString(),
            result.Value is null ? null : OperationsAppointmentRead.From(result.Value),
            result.OperationId,
            result.Message));
    protected static Guid Guid(JsonElement args, string name) => args.GetProperty(name).GetGuid();
    protected static DateOnly Date(JsonElement args, string name) => ParseDate(args.GetProperty(name), name);
    protected static DateOnly? OptionalDate(JsonElement args, string name) => args.TryGetProperty(name, out JsonElement value) ? ParseDate(value, name) : null;
    private static DateOnly ParseDate(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.String &&
        DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateOnly date)
            ? date
            : throw new AssistantToolInputException($"{name} must be a Gregorian date written as yyyy-MM-dd; convert other calendars with {CalendarDateConversionTool.Name} first.");
    protected static int? OptionalInt(JsonElement args, string name) => args.TryGetProperty(name, out JsonElement value) ? value.GetInt32() : null;
    protected static string? OptionalString(JsonElement args, string name) => args.TryGetProperty(name, out JsonElement value) ? value.GetString() : null;
    protected static string Candidate(JsonElement args) => args.GetProperty("candidateToken").GetString() ?? throw new JsonException("candidateToken is required.");
    protected static AgentShiftInput Shift(JsonElement args, bool requireId) => new(
        Enum.Parse<Vitarish.Appointments.Domain.Enums.ShiftVisibility>(args.GetProperty("visibility").GetString()!, true),
        Enum.Parse<DayOfWeek>(args.GetProperty("dayOfWeek").GetString()!, true),
        TimeOnly.Parse(args.GetProperty("startTime").GetString()!), TimeOnly.Parse(args.GetProperty("endTime").GetString()!),
        args.GetProperty("timeZone").GetString()!, args.GetProperty("totalSeats").GetInt32(),
        args.TryGetProperty("serviceProviderId", out JsonElement provider) ? provider.GetGuid() : null,
        args.TryGetProperty("serviceId", out JsonElement service) ? service.GetGuid() : null,
        OptionalInt(args, "bookingOpensBefore"), OptionalInt(args, "bookingCloseBefore"),
        requireId ? Guid(args, "shiftId") : default);
}

public sealed class SearchPatientsTool(IAssistantPatientSearch search, IAppointmentSchedulingAgentCapability scheduling) : OperationsTool(scheduling)
{
    public override AgentToolDefinition Definition { get; } = new(Vitarish.Clinic.Application.Assistant.Presentation.ClinicPresentableToolNames.SearchPatients, "Search up to five patients in the authenticated practice. Returns opaque candidate tokens; an optional birth date disambiguates results.", "{\"type\":\"object\",\"properties\":{\"search\":{\"type\":\"string\",\"maxLength\":100},\"birthDate\":{\"type\":\"string\",\"format\":\"date\"}},\"required\":[\"search\"],\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument doc = JsonDocument.Parse(call.ArgumentsJson);
        string query = doc.RootElement.GetProperty("search").GetString() ?? string.Empty;
        if (query.Length > 100) throw new JsonException("Search is too long.");
        DateOnly? birthDate = doc.RootElement.TryGetProperty("birthDate", out JsonElement value) && DateOnly.TryParse(value.GetString(), out DateOnly parsed) ? parsed : null;
        return Result(call, await search.SearchAsync(Required(context, AssistantRunMetadata.PracticeId), Required(context, AssistantRunMetadata.AuthenticatedUserId), context.ExecutionId, query, birthDate, cancellationToken));
    }
}

public sealed class ListOperationsAppointmentsTool(IAppointmentSchedulingAgentCapability scheduling, AppointmentPresentation presentation) : OperationsTool(scheduling)
{
    public override AgentToolDefinition Definition { get; } = new(ClinicPresentableToolNames.ListOperationsAppointments, "List appointments in the authenticated practice.", "{\"type\":\"object\",\"properties\":{\"dateFrom\":{\"type\":\"string\",\"format\":\"date\"},\"dateTo\":{\"type\":\"string\",\"format\":\"date\"},\"take\":{\"type\":\"integer\"}},\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument doc = JsonDocument.Parse(call.ArgumentsJson);
        JsonElement args = doc.RootElement;
        var result = await Scheduling.ListAppointmentsAsync(Scope(call, context), new(
            DateFrom: OptionalDate(args, "dateFrom"),
            DateTo: OptionalDate(args, "dateTo"),
            Take: OptionalInt(args, "take") ?? 50), cancellationToken);
        return await presentation.AddAsync(ResultWithoutPatientIdentity(call, result), result.Value ?? [], isList: true, cancellationToken);
    }
}

public sealed class ListOperationsShiftsTool(IAppointmentSchedulingAgentCapability scheduling) : OperationsTool(scheduling)
{
    public override AgentToolDefinition Definition { get; } = new(Vitarish.Clinic.Application.Assistant.Presentation.ClinicPresentableToolNames.ListOperationsShifts, "List shifts in the authenticated practice.", "{\"type\":\"object\",\"properties\":{\"take\":{\"type\":\"integer\"}},\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    { using JsonDocument doc = JsonDocument.Parse(call.ArgumentsJson); JsonElement a = doc.RootElement; return Result(call, await Scheduling.ListShiftsAsync(Scope(call,context), new(Take: a.TryGetProperty("take", out JsonElement take) ? take.GetInt32() : 50), cancellationToken)); }
}

public sealed class CountOperationsAppointmentsTool(IAppointmentSchedulingAgentCapability scheduling) : OperationsTool(scheduling)
{
    public override AgentToolDefinition Definition { get; } = new(Vitarish.Clinic.Application.Assistant.Presentation.ClinicPresentableToolNames.CountOperationsAppointments, "Count active booked appointments in the authenticated practice; temporary holds and cancelled, rejected, expired or waitlisted reservations are not counted.", "{\"type\":\"object\",\"properties\":{\"dateFrom\":{\"type\":\"string\",\"format\":\"date\"},\"dateTo\":{\"type\":\"string\",\"format\":\"date\"}},\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    { using JsonDocument doc = JsonDocument.Parse(call.ArgumentsJson); JsonElement a = doc.RootElement; return Result(call, await Scheduling.CountAppointmentsAsync(Scope(call,context), new(DateFrom: OptionalDate(a,"dateFrom"), DateTo: OptionalDate(a,"dateTo")), cancellationToken)); }
}

public sealed class GetOperationsAppointmentTool(IAppointmentSchedulingAgentCapability scheduling, AppointmentPresentation presentation) : OperationsTool(scheduling)
{
    public override AgentToolDefinition Definition { get; } = new(ClinicPresentableToolNames.GetOperationsAppointment, "Get one appointment in the authenticated practice.", "{\"type\":\"object\",\"properties\":{\"id\":{\"type\":\"string\"}},\"required\":[\"id\"],\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument doc = JsonDocument.Parse(call.ArgumentsJson);
        var result = await Scheduling.GetAppointmentAsync(Scope(call, context), Guid(doc.RootElement, "id"), cancellationToken);
        return await presentation.AddAsync(ResultWithoutPatientIdentity(call, result), result.Value is { } appointment ? [appointment] : [], isList: false, cancellationToken);
    }
}

public sealed class GetOperationsAvailabilityTool(IAppointmentSchedulingAgentCapability scheduling) : OperationsTool(scheduling)
{
    public override AgentToolDefinition Definition { get; } = new(Vitarish.Clinic.Application.Assistant.Presentation.ClinicPresentableToolNames.GetOperationsAvailability,
        "Get bookable appointment slots in the authenticated practice, including the stored service name when available. Use the stored name when the user asks for an exact service name.",
        "{\"type\":\"object\",\"properties\":{\"dateFrom\":{\"type\":\"string\",\"format\":\"date\"},\"dateTo\":{\"type\":\"string\",\"format\":\"date\"},\"shiftId\":{\"type\":\"string\"}},\"required\":[\"dateFrom\",\"dateTo\"],\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    { using JsonDocument doc = JsonDocument.Parse(call.ArgumentsJson); JsonElement a = doc.RootElement; return Result(call, await Scheduling.GetAvailabilityAsync(Scope(call,context), new(Date(a,"dateFrom"),Date(a,"dateTo"),a.TryGetProperty("shiftId",out JsonElement id)?id.GetGuid():null), cancellationToken)); }
}

public sealed class GetOperationsShiftTool(IAppointmentSchedulingAgentCapability scheduling) : OperationsTool(scheduling)
{
    public override AgentToolDefinition Definition { get; } = new(Vitarish.Clinic.Application.Assistant.Presentation.ClinicPresentableToolNames.GetOperationsShift, "Get one shift in the authenticated practice.", "{\"type\":\"object\",\"properties\":{\"id\":{\"type\":\"string\"}},\"required\":[\"id\"],\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    { using JsonDocument doc = JsonDocument.Parse(call.ArgumentsJson); return Result(call, await Scheduling.GetShiftAsync(Scope(call,context), Guid(doc.RootElement,"id"), cancellationToken)); }
}

public sealed class GetOperationsOccurrencesTool(IAppointmentSchedulingAgentCapability scheduling) : OperationsTool(scheduling)
{
    public override AgentToolDefinition Definition { get; } = new(Vitarish.Clinic.Application.Assistant.Presentation.ClinicPresentableToolNames.GetOperationsShiftOccurrences, "Get shift occurrences in the authenticated practice.", "{\"type\":\"object\",\"properties\":{\"shiftId\":{\"type\":\"string\"},\"dateFrom\":{\"type\":\"string\",\"format\":\"date\"},\"dateTo\":{\"type\":\"string\",\"format\":\"date\"}},\"required\":[\"shiftId\",\"dateFrom\",\"dateTo\"],\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    { using JsonDocument doc = JsonDocument.Parse(call.ArgumentsJson); JsonElement a=doc.RootElement; return Result(call, await Scheduling.GetShiftOccurrencesAsync(Scope(call,context), new(Guid(a,"shiftId"),Date(a,"dateFrom"),Date(a,"dateTo")), cancellationToken)); }
}

public sealed class ResolveOperationsServicesTool(IAppointmentSchedulingAgentCapability scheduling) : OperationsTool(scheduling)
{
    public const string Name = "resolve_operations_services";
    public override AgentToolDefinition Definition { get; } = new(Name, "Resolve services in the authenticated practice.", "{\"type\":\"object\",\"properties\":{\"serviceTypeId\":{\"type\":\"string\"}},\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    { using JsonDocument doc=JsonDocument.Parse(call.ArgumentsJson); JsonElement a=doc.RootElement; return Result(call, await Scheduling.ResolveServicesAsync(Scope(call,context),a.TryGetProperty("serviceTypeId",out JsonElement id)?id.GetGuid():null,cancellationToken)); }
}
public sealed class ResolveOperationsServiceTypesTool(IAppointmentSchedulingAgentCapability scheduling) : OperationsTool(scheduling)
{
    public override AgentToolDefinition Definition { get; } = new("resolve_operations_service_types", "Resolve service types in the authenticated practice.", "{\"type\":\"object\",\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default) => Result(call, await Scheduling.ResolveServiceTypesAsync(Scope(call,context),cancellationToken));
}
public sealed class ResolveOperationsProvidersTool(IAppointmentSchedulingAgentCapability scheduling) : OperationsTool(scheduling)
{
    public const string Name = "resolve_operations_providers";
    public override AgentToolDefinition Definition { get; } = new(Name, "Resolve providers in the authenticated practice.", "{\"type\":\"object\",\"additionalProperties\":false}");
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default) => Result(call, await Scheduling.ResolveProvidersAsync(Scope(call,context),cancellationToken));
}

public abstract class DirectScheduleTool(IAppointmentSchedulingAgentCapability scheduling) : OperationsTool(scheduling)
{
    protected abstract Task<AgentSchedulingResult> Execute(AgentSchedulingContext context, Guid id, CancellationToken cancellationToken);
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    { using JsonDocument doc = JsonDocument.Parse(call.ArgumentsJson); return Result(call, await Execute(Scope(call,context), Guid(doc.RootElement,"id"), cancellationToken)); }
}
public sealed class ConfirmOperationTool(IAppointmentSchedulingAgentCapability s) : DirectScheduleTool(s) { public override AgentToolDefinition Definition { get; } = new("operations_confirm_appointment", "Confirm an appointment directly.", "{\"type\":\"object\",\"properties\":{\"id\":{\"type\":\"string\"}},\"required\":[\"id\"],\"additionalProperties\":false}"); protected override Task<AgentSchedulingResult> Execute(AgentSchedulingContext c, Guid id, CancellationToken ct)=>Scheduling.ConfirmAppointmentAsync(c,id,ct); }
public sealed class PresentOperationTool(IAppointmentSchedulingAgentCapability scheduling) : DirectScheduleTool(scheduling)
{
    public const string PresentAppointmentToolName = "operations_present_appointment";
    public override AgentToolDefinition Definition { get; } = new(PresentAppointmentToolName, "Mark an appointment present directly.",
        """{"type":"object","properties":{"id":{"type":"string"}},"required":["id"],"additionalProperties":false}""");
    protected override Task<AgentSchedulingResult> Execute(AgentSchedulingContext context, Guid id, CancellationToken ct) =>
        Scheduling.PresentAppointmentAsync(context, id, ct);
}
public sealed class CompleteOperationTool(IAppointmentSchedulingAgentCapability s) : DirectScheduleTool(s) { public override AgentToolDefinition Definition { get; } = new("operations_complete_appointment", "Complete an appointment directly.", "{\"type\":\"object\",\"properties\":{\"id\":{\"type\":\"string\"}},\"required\":[\"id\"],\"additionalProperties\":false}"); protected override Task<AgentSchedulingResult> Execute(AgentSchedulingContext c, Guid id, CancellationToken ct)=>Scheduling.CompleteAppointmentAsync(c,id,ct); }
public sealed class ActivateShiftTool(IAppointmentSchedulingAgentCapability s) : DirectScheduleTool(s) { public override AgentToolDefinition Definition { get; } = new("operations_activate_shift", "Activate a shift directly.", "{\"type\":\"object\",\"properties\":{\"id\":{\"type\":\"string\"}},\"required\":[\"id\"],\"additionalProperties\":false}"); protected override Task<AgentSchedulingResult> Execute(AgentSchedulingContext c, Guid id, CancellationToken ct)=>Scheduling.ActivateShiftAsync(c,id,ct); }
public sealed class PauseShiftTool(IAppointmentSchedulingAgentCapability s) : DirectScheduleTool(s) { public override AgentToolDefinition Definition { get; } = new("operations_pause_shift", "Pause a shift directly.", "{\"type\":\"object\",\"properties\":{\"id\":{\"type\":\"string\"}},\"required\":[\"id\"],\"additionalProperties\":false}"); protected override Task<AgentSchedulingResult> Execute(AgentSchedulingContext c, Guid id, CancellationToken ct)=>Scheduling.PauseShiftAsync(c,id,ct); }

public sealed class PrepareScheduleActionTool : OperationsTool, IAssistantPreparationTool
{
    private static readonly OperationsAgentToolJsonSerializerContext ReviewJson =
        new(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ClinicAssistantActionToolNames.PrepareBookAppointment] = BookAppointmentActionType,
        [ClinicAssistantActionToolNames.PrepareRescheduleAppointment] = RescheduleAppointmentActionType,
        [PrepareCancelAppointmentToolName] = CancelAppointmentActionType,
        [ClinicAssistantActionToolNames.PrepareRejectAppointment] = RejectAppointmentActionType,
        [ClinicAssistantActionToolNames.PrepareCreateShift] = CreateShiftActionType,
        [ClinicAssistantActionToolNames.PrepareEditShift] = EditShiftActionType,
        [ClinicAssistantActionToolNames.PrepareCloseShift] = CloseShiftActionType,
        [ClinicAssistantActionToolNames.PrepareCancelShift] = CancelShiftActionType,
        [ClinicAssistantActionToolNames.PrepareArchiveShift] = ArchiveShiftActionType
    };
    public override AgentToolDefinition Definition { get; }
    private readonly string _actionType;
    private readonly IAssistantPatientSearch _search;
    private readonly AppointmentPresentation _appointmentPresentation;

    public PrepareScheduleActionTool(
        IAppointmentSchedulingAgentCapability scheduling,
        IAssistantPatientSearch search,
        string toolName,
        AppointmentPresentation appointmentPresentation) : base(scheduling)
    {
        _search = search;
        _appointmentPresentation = appointmentPresentation;
        _actionType = Names[toolName];
        Definition = new(toolName, "Prepare an immutable scheduling action for explicit review; this does not execute it.", Schema(toolName));
    }
    private static string Schema(string toolName) => toolName switch
    {
        ClinicAssistantActionToolNames.PrepareBookAppointment => "{\"type\":\"object\",\"properties\":{\"candidateToken\":{\"type\":\"string\"},\"shiftId\":{\"type\":\"string\"},\"date\":{\"type\":\"string\"}},\"required\":[\"candidateToken\",\"shiftId\",\"date\"],\"additionalProperties\":false}",
        ClinicAssistantActionToolNames.PrepareRescheduleAppointment => "{\"type\":\"object\",\"properties\":{\"reservationId\":{\"type\":\"string\"},\"targetShiftId\":{\"type\":\"string\"},\"targetDate\":{\"type\":\"string\"}},\"required\":[\"reservationId\",\"targetShiftId\",\"targetDate\"],\"additionalProperties\":false}",
        ClinicAssistantActionToolNames.PrepareCreateShift => ShiftSchema(false),
        ClinicAssistantActionToolNames.PrepareEditShift => ShiftSchema(true),
        _ => "{\"type\":\"object\",\"properties\":{\"id\":{\"type\":\"string\"}},\"required\":[\"id\"],\"additionalProperties\":false}"
    };
    private static string ShiftSchema(bool edit) => $"{{\"type\":\"object\",\"properties\":{{\"shiftId\":{{\"type\":\"string\"}},\"visibility\":{{\"type\":\"string\"}},\"dayOfWeek\":{{\"type\":\"string\"}},\"startTime\":{{\"type\":\"string\"}},\"endTime\":{{\"type\":\"string\"}},\"timeZone\":{{\"type\":\"string\"}},\"totalSeats\":{{\"type\":\"integer\"}},\"serviceProviderId\":{{\"type\":\"string\"}},\"serviceId\":{{\"type\":\"string\"}},\"bookingOpensBefore\":{{\"type\":\"integer\"}},\"bookingCloseBefore\":{{\"type\":\"integer\"}}}},\"required\":[{(edit ? "\"shiftId\"," : "")}\"visibility\",\"dayOfWeek\",\"startTime\",\"endTime\",\"timeZone\",\"totalSeats\"],\"additionalProperties\":false}}";
    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument doc = JsonDocument.Parse(call.ArgumentsJson); JsonElement a = doc.RootElement; AgentSchedulingContext s = Scope(call,context); AgentSchedulingResult<AgentSchedulingProposal> result;
        AssistantCandidateReference? patient = _actionType == BookAppointmentActionType
            ? await ResolveCandidate(a, context, cancellationToken)
            : null;
        result = _actionType switch
        {
            BookAppointmentActionType => await Scheduling.PrepareBookAppointmentAsync(s, new(Guid(a,"shiftId"), Date(a,"date"), patient!.PatientId.ToString("D")), cancellationToken),
            RescheduleAppointmentActionType => await Scheduling.PrepareRescheduleAppointmentAsync(s, new(Guid(a,"reservationId"),Guid(a,"targetShiftId"),Date(a,"targetDate")), cancellationToken),
            CancelAppointmentActionType => await Scheduling.PrepareCancelAppointmentAsync(s, Guid(a, IdProperty), cancellationToken),
            RejectAppointmentActionType => await Scheduling.PrepareRejectAppointmentAsync(s, Guid(a,"id"), cancellationToken),
            CreateShiftActionType => await Scheduling.PrepareCreateShiftAsync(s, Shift(a,false), cancellationToken),
            EditShiftActionType => await Scheduling.PrepareEditShiftAsync(s, Shift(a,true), cancellationToken),
            CloseShiftActionType => await Scheduling.PrepareCloseShiftAsync(s, Guid(a,"id"), cancellationToken),
            CancelShiftActionType => await Scheduling.PrepareCancelShiftAsync(s, Guid(a,"id"), cancellationToken),
            ArchiveShiftActionType => await Scheduling.PrepareArchiveShiftAsync(s, Guid(a,"id"), cancellationToken),
            _ => throw new InvalidOperationException("Unsupported schedule action.")
        };
        return new AgentToolResult(
            call.Id,
            JsonSerializer.Serialize(
                await ToAgentResultAsync(result, patient, cancellationToken),
                OperationsAgentToolJsonSerializerContext.Default.OperationsPreparedActionResult));
    }
    private async Task<AssistantCandidateReference> ResolveCandidate(JsonElement args, AgentExecutionContext context, CancellationToken ct)
    { if (!args.TryGetProperty("candidateToken", out _)) throw new JsonException("An opaque candidate token is required."); return await _search.ResolveAsync(Required(context,AssistantRunMetadata.PracticeId),Required(context,AssistantRunMetadata.AuthenticatedUserId),context.ExecutionId,Candidate(args),ct) ?? throw new JsonException("The patient candidate is invalid or expired."); }
    public AssistantPreparedAction? GetPreparedAction(AgentToolResult result)
    {
        OperationsPreparedActionResult? prepared = JsonSerializer.Deserialize(
            result.Output,
            OperationsAgentToolJsonSerializerContext.Default.OperationsPreparedActionResult);
        return prepared is
        {
            Status: nameof(AgentSchedulingStatus.Prepared),
            ActionId: { } actionId,
            Review: { } review,
            ExpiresAt: { } expiresAt
        } && string.Equals(review.ActionType, _actionType, StringComparison.Ordinal)
            ? new(
                "Operations",
                _actionType,
                actionId,
                JsonSerializer.Serialize(review, ReviewJson.OperationsActionReview),
                expiresAt)
            : null;
    }

    private async Task<OperationsPreparedActionResult> ToAgentResultAsync(
        AgentSchedulingResult<AgentSchedulingProposal> result,
        AssistantCandidateReference? patient,
        CancellationToken cancellationToken)
    {
        AgentSchedulingProposal? proposal = result.Value;
        return new(
            result.Status.ToString(),
            proposal?.Id,
            proposal is null ? null : await ToReviewAsync(proposal, patient, cancellationToken),
            proposal?.ExpiresAt,
            result.Message);
    }

    private async Task<OperationsActionReview> ToReviewAsync(
        AgentSchedulingProposal proposal,
        AssistantCandidateReference? patient,
        CancellationToken cancellationToken)
    {
        AppointmentReviewDetails? appointmentReview = await ResolveBookingReviewAsync(proposal, patient, cancellationToken);
        return new(
            _actionType,
            proposal.Id,
            patient is null ? null : new OperationsPatientReview(patient.DisplayName, patient.MaskedIdentification, patient.MaskedPhone),
            proposal.Appointment is { } appointment
                ? new OperationsAppointmentReview(appointment.ShiftId, appointment.Date, appointment.EstimatedSessionLength)
                : null,
            proposal.Reschedule is { } reschedule
                ? new OperationsRescheduleReview(reschedule.ReservationId, reschedule.TargetShiftId, reschedule.TargetDate)
                : null,
            proposal.Shift is { } shift
                ? new OperationsShiftReview(
                    shift.Id,
                    shift.Visibility.ToString(),
                    shift.DayOfWeek.ToString(),
                    shift.StartTime,
                    shift.EndTime,
                    shift.TimeZone,
                    shift.TotalSeats,
                    shift.ServiceProviderId,
                    shift.ServiceId,
                    shift.BookingOpensBefore,
                    shift.BookingCloseBefore)
                : null,
            proposal.EntityId,
            proposal.ExpectedAppointmentStatus?.ToString(),
            proposal.ExpectedShiftStatus?.ToString(),
            proposal.ExpiresAt,
            appointmentReview);
    }

    private async Task<AppointmentReviewDetails?> ResolveBookingReviewAsync(
        AgentSchedulingProposal proposal,
        AssistantCandidateReference? patient,
        CancellationToken cancellationToken)
    {
        if (_actionType != BookAppointmentActionType ||
            proposal.Operation != AgentSchedulingOperation.BookAppointment ||
            patient is null)
            return null;

        if (proposal.Appointment is not { } appointment ||
            appointment.ShiftId == System.Guid.Empty ||
            appointment.Date == default ||
            !System.Guid.TryParse(appointment.ReservingPartyId, out System.Guid patientId) ||
            patientId != patient.PatientId)
            return null;

        AppointmentReviewDetails details = await _appointmentPresentation.GetBookingReviewDetailsAsync(
            new ReservationWriteDto
            {
                ShiftId = appointment.ShiftId,
                Date = appointment.Date,
                ReservingPartyId = appointment.ReservingPartyId,
                Status = ReservationStatus.Pending,
                EstimatedSessionLength = appointment.EstimatedSessionLength
            },
            cancellationToken);

        return AppointmentPresentation.IsCompleteReview(details) ? details : null;
    }
}

internal sealed record OperationsAgentToolResponse<T>(
    string Status,
    T? Value = default,
    Guid? OperationId = null,
    string? Message = null);

internal sealed record OperationsAppointmentRead(
    Guid Id,
    string Status,
    Guid ShiftId,
    DateOnly Date,
    TimeSpan? EstimatedSessionLength,
    DateTime? ConfirmedAt,
    DateTime? CancelledAt,
    bool IsHold,
    DateTime? ExpiresAt)
{
    public static OperationsAppointmentRead From(Vitarish.Appointments.Domain.Dto.ReservationReadDto appointment) => new(
        appointment.Id,
        appointment.Status.ToString(),
        appointment.ShiftId,
        appointment.Date,
        appointment.EstimatedSessionLength,
        appointment.ConfirmedAt,
        appointment.CancelledAt,
        appointment.IsHold,
        appointment.ExpiresAt);
}

internal sealed record OperationsPreparedActionResult(
    string Status,
    Guid? ActionId,
    OperationsActionReview? Review,
    DateTimeOffset? ExpiresAt,
    string? Message);
