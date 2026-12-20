using System.Text.Json;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Actions;
using Vitarish.Clinic.Application.Assistant.Operations;
using static Vitarish.Clinic.Application.Assistant.Operations.OperationsActionReview;

namespace Vitarish.Clinic.Infrastructure.Assistant.Actions;

public sealed class OperationsAssistantActionCommitter(IAppointmentSchedulingAgentCapability scheduling)
    : IAssistantActionCommitter
{
    private static readonly IReadOnlyDictionary<string, AgentSchedulingOperation> Operations = new Dictionary<string, AgentSchedulingOperation>(StringComparer.Ordinal)
    {
        [BookAppointmentActionType] = AgentSchedulingOperation.BookAppointment,
        [RescheduleAppointmentActionType] = AgentSchedulingOperation.RescheduleAppointment,
        [OperationsActionReview.CancelAppointmentActionType] = AgentSchedulingOperation.CancelAppointment,
        [RejectAppointmentActionType] = AgentSchedulingOperation.RejectAppointment,
        [CreateShiftActionType] = AgentSchedulingOperation.CreateShift,
        [EditShiftActionType] = AgentSchedulingOperation.EditShift,
        [CloseShiftActionType] = AgentSchedulingOperation.CloseShift,
        [CancelShiftActionType] = AgentSchedulingOperation.CancelShift,
        [ArchiveShiftActionType] = AgentSchedulingOperation.ArchiveShift
    };
    public string ActionType => "operations";
    public string WorkflowKey => AppointmentOperationsWorkflowKey;
    public IReadOnlySet<string> ActionTypes { get; } = Operations.Keys.ToHashSet(StringComparer.Ordinal);
    public async Task<AssistantActionCommitResult> CommitAsync(AssistantAction action, AssistantContext context, CancellationToken cancellationToken)
    {
        if (!Operations.TryGetValue(action.ActionType, out AgentSchedulingOperation operation))
            return AssistantActionCommitResult.Failed("unsupported_action", "The scheduling action is not enabled.");
        AgentSchedulingContext schedulingContext = new(action.PracticeId, action.AgentRunId, action.ToolCallId ?? action.ActionId.ToString("N"), action.ToolName ?? action.ActionType, context.AuthenticatedUserId);
        AgentSchedulingResult result = await scheduling.ExecutePreparedAsync(
            schedulingContext,
            operation,
            action.OwningProposalId,
            cancellationToken);
        return result.Status switch
        {
            AgentSchedulingStatus.Succeeded or AgentSchedulingStatus.AlreadyApplied => AssistantActionCommitResult.Completed(JsonSerializer.Serialize(result)),
            AgentSchedulingStatus.Expired => AssistantActionCommitResult.Failed(OperationsActionReview.ExpiredAction, result.Message ?? "The action expired."),
            AgentSchedulingStatus.Conflict => AssistantActionCommitResult.Failed("stale_action", result.Message ?? "The action is stale."),
            AgentSchedulingStatus.UnknownOutcome => AssistantActionCommitResult.Failed("unknown_commit_outcome", result.Message ?? "The scheduling outcome is unknown."),
            _ => AssistantActionCommitResult.Failed(OperationsActionReview.SchedulingCommitFailed, result.Message ?? "The scheduling action could not be completed.")
        };
    }
}
