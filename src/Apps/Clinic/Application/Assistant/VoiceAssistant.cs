using MediatR;
using Vitarish.Clinic.Application.Assistant.Actions;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Intelligence.Application.Agents;

namespace Vitarish.Clinic.Application.Assistant;

public sealed class VoiceAssistant(
    IAssistantContextFactory contextFactory,
    IAssistantVoiceContextFactory voiceContextFactory,
    ISender sender)
{
    private async Task<AssistantContext> VoiceContextAsync(Guid? patient, string? conversation, CancellationToken ct)
    {
        AssistantContext owner = await voiceContextFactory.CreateVoiceOperationsAsync(conversation, ct);
        if (owner.Role != AssistantOperationsScope.TenantOwnerRole) throw new UnauthorizedAccessException();
        AssistantContext context = patient is Guid id
            ? await contextFactory.CreateAsync(id, conversation, ct)
            : owner;
        return context with { IsVoice = true };
    }

    public async Task<VoiceIdentity> AuthorizeAsync(Guid? patient, CancellationToken ct)
    {
        AssistantContext context = await VoiceContextAsync(patient, null, ct);
        return new(context.PracticeId, context.AuthenticatedUserId);
    }

    public async Task<(AssistantResult Result, VoiceProposal[] Proposals)> AskAsync(Guid? patient, string? conversation, string message, CancellationToken ct)
    {
        AssistantContext context = await VoiceContextAsync(patient, conversation, ct);
        AssistantResult result = await sender.Send(new RunAssistant(context, new AssistantInput(message)), ct);
        if (result.Outcome != AssistantRunOutcome.Succeeded) throw new InvalidOperationException();
        List<VoiceProposal> proposals = [];
        bool bookingReviewUnavailable = false;
        AssistantContext reviewContext = context with { ConversationId = result.ConversationId, IsNewConversation = false };
        foreach (AssistantAction candidate in result.Actions.Where(action => action.Status == AssistantActionStatus.Proposed))
        {
            AssistantActionResult reviewed = await sender.Send(new GetAssistantAction(candidate.ActionId, reviewContext), ct);
            if (reviewed.Outcome != AssistantActionOutcome.Succeeded ||
                reviewed.Action is not { Status: AssistantActionStatus.Proposed } action)
            {
                bookingReviewUnavailable |= AppointmentActionReviewProjector.IsCandidateBooking(candidate);
                continue;
            }
            if (action.ConversationId != reviewContext.ConversationId || !AppointmentActionReviewProjector.HasVoiceReview(action))
            {
                bookingReviewUnavailable |= AppointmentActionReviewProjector.IsCandidateBooking(action);
                continue;
            }
            proposals.Add(new(action.ActionId,
                string.IsNullOrWhiteSpace(action.Summary) ? action.ActionType : action.Summary,
                action.ReviewPayload, action.ActionPolicyRevision));
        }
        if (bookingReviewUnavailable)
            result = result with
            {
                Messages = [.. result.Messages, new(AssistantMessageKind.AssistantMessage,
                    AppointmentActionReviewProjector.BookingRecoveryMessage(reviewContext))]
            };
        return (result, [.. proposals]);
    }

    public async Task<bool> ConfirmAsync(Guid? patient, string conversation, VoiceProposal proposal, CancellationToken ct)
    {
        AssistantContext context = await VoiceContextAsync(patient, conversation, ct);
        AssistantActionResult current = await sender.Send(new GetAssistantAction(proposal.Id, context), ct);
        if (current.Outcome != AssistantActionOutcome.Succeeded ||
            current.Action is not { Status: AssistantActionStatus.Proposed } action ||
            action.ActionId != proposal.Id || action.PracticeId != context.PracticeId ||
            action.PatientId != context.PatientId || action.SubjectKind != context.SubjectKind ||
            action.ActionPolicyRevision != proposal.Revision || action.ReviewPayload != proposal.Review ||
            !AppointmentActionReviewProjector.HasVoiceReview(action) ||
            action.ConversationId != conversation || action.RequestedByUserId != context.AuthenticatedUserId)
            return false;
        AssistantActionResult committed = await sender.Send(new ConfirmAssistantAction(proposal.Id, context), ct);
        return committed.Outcome == AssistantActionOutcome.Succeeded && committed.Action?.Status == AssistantActionStatus.Completed;
    }
}
