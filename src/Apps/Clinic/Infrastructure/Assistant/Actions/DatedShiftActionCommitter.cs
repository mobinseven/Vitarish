using System.Text.Json;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Actions;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Operations;

namespace Vitarish.Clinic.Infrastructure.Assistant.Actions;

public sealed class DatedShiftActionCommitter(ShiftOccurrenceChanges changes) : IAssistantActionCommitter
{
    public string ActionType => DatedShiftActionContract.ActionType;
    public string WorkflowKey => DatedShiftActionContract.Workflow;

    public async Task<AssistantActionCommitResult> CommitAsync(
        AssistantAction action, AssistantContext context, CancellationToken cancellationToken)
    {
        DatedShiftReview? review = JsonSerializer.Deserialize(action.ReviewPayload, DatedShiftActionJson.Default.DatedShiftReview);
        if (review is null || review.ProposalId != action.OwningProposalId ||
            !Guid.TryParse(action.ConversationId, out Guid conversationId) ||
            context.PracticeId != action.PracticeId || context.AuthenticatedUserId != action.RequestedByUserId)
        {
            return AssistantActionCommitResult.Failed(DatedShiftActionContract.TargetDenied, "The selected shift change belongs to another context.");
        }

        ShiftOccurrenceChangeContext scope = new(context.PracticeId, context.AuthenticatedUserId, conversationId);
        ShiftOccurrenceChangeProposal proposal = new(review.ProposalId, scope, review.Change, review.Before, review.ExpiresAt);
        AgentSchedulingResult result = await changes.ConfirmAsync(scope, proposal, cancellationToken);
        return result.Status switch
        {
            AgentSchedulingStatus.Succeeded or AgentSchedulingStatus.AlreadyApplied =>
                AssistantActionCommitResult.Completed(JsonSerializer.Serialize(result, DatedShiftActionJson.Default.AgentSchedulingResult)),
            AgentSchedulingStatus.Expired =>
                AssistantActionCommitResult.Failed(OperationsActionReview.ExpiredAction, "The selected shift review expired."),
            AgentSchedulingStatus.Forbidden or AgentSchedulingStatus.NotFound =>
                AssistantActionCommitResult.Failed(DatedShiftActionContract.TargetDenied, "The selected shift is no longer available to you."),
            AgentSchedulingStatus.Conflict =>
                AssistantActionCommitResult.Failed(DatedShiftActionContract.ShiftChanged, "The shift or its bookings changed. Review the current date again."),
            _ => AssistantActionCommitResult.Failed(OperationsActionReview.SchedulingCommitFailed, "The scheduling change could not be completed.")
        };
    }
}
