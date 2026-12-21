using MediatR;
using Vitarish.Clinic.Application.Assistant.Actions;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Intelligence.Application.Agents;

namespace Vitarish.Clinic.Application.Assistant;

public sealed class VoiceAssistant(
    IAssistantContextFactory contextFactory,
    IAssistantVoiceContextFactory voiceContextFactory,
    ISender sender,
    IAgentConversationStore conversationStore,
    TimeProvider timeProvider)
{
    private async Task<AssistantContext> VoiceContextAsync(Guid? patient, string? conversation, CancellationToken ct)
    {
        AssistantContext owner = await voiceContextFactory.CreateVoiceOperationsAsync(conversation, ct);
        if (owner.Role != AssistantOperationsScope.TenantOwnerRole ||
            owner.SubjectKind != AssistantSubjects.PracticeKind || owner.PatientId != Guid.Empty)
            throw new UnauthorizedAccessException();

        if (patient is not Guid id)
            return owner with { IsVoice = true };

        if (id == Guid.Empty)
            throw new UnauthorizedAccessException();

        AssistantContext context = await contextFactory.CreateAsync(id, conversation, ct);
        if (context.PracticeId != owner.PracticeId || context.AuthenticatedUserId != owner.AuthenticatedUserId ||
            context.PatientId != id || context.SubjectKind != AssistantSubjects.PatientKind)
            throw new UnauthorizedAccessException();
        return context with { IsVoice = true };
    }

    private static readonly TimeSpan ResumeWindow = TimeSpan.FromMinutes(10);

    public async Task<VoiceIdentity> AuthorizeAsync(Guid? patient, string? conversation, CancellationToken ct)
    {
        AssistantContext context = await VoiceContextAsync(patient, conversation, ct);
        if (conversation is not null)
        {
            if (!Guid.TryParse(conversation, out Guid id) ||
                await conversationStore.GetDisplayAsync(id, AssistantSubjects.ConversationScope(context), ct) is not { } stored ||
                timeProvider.GetUtcNow() - stored.UpdatedAt >= ResumeWindow)
                throw new UnauthorizedAccessException("The voice conversation cannot be resumed.");
        }
        return new(context.PracticeId, context.AuthenticatedUserId);
    }

    public async Task<(AssistantResult Result, VoiceProposal[] Proposals)> AskAsync(Guid? patient, string? conversation, string message, CancellationToken ct)
    {
        AssistantContext context = await VoiceContextAsync(patient, conversation, ct);
        AssistantResult result = await sender.Send(new RunAssistant(context, new AssistantInput(message)), ct);
        if (result.Outcome == AssistantRunOutcome.NotFound)
            throw new UnauthorizedAccessException("The voice conversation is no longer available.");
        if (result.Outcome != AssistantRunOutcome.Succeeded) throw new InvalidOperationException();
        List<VoiceProposal> proposals = [];
        bool bookingReviewUnavailable = false;
        bool moveReviewUnavailable = false;
        AssistantContext reviewContext = context with { ConversationId = result.ConversationId, IsNewConversation = false };
        foreach (AssistantAction candidate in result.Actions.Where(action => action.Status == AssistantActionStatus.Proposed))
        {
            if (!MatchesVoiceScope(candidate, candidate.ActionId, reviewContext))
                continue;

            AssistantActionResult reviewed = await sender.Send(new GetAssistantAction(candidate.ActionId, reviewContext), ct);
            if (reviewed.Outcome != AssistantActionOutcome.Succeeded ||
                reviewed.Action is not { Status: AssistantActionStatus.Proposed } action)
            {
                bookingReviewUnavailable |= AppointmentActionReviewProjector.IsCandidateBooking(candidate);
                moveReviewUnavailable |= AppointmentActionReviewProjector.IsMove(candidate);
                continue;
            }
            if (!MatchesVoiceScope(action, candidate.ActionId, reviewContext) ||
                action.ActionPolicyRevision != candidate.ActionPolicyRevision ||
                action.ActionType != candidate.ActionType ||
                !AppointmentActionReviewProjector.HasVoiceReview(action))
            {
                bookingReviewUnavailable |= AppointmentActionReviewProjector.IsCandidateBooking(action);
                moveReviewUnavailable |= AppointmentActionReviewProjector.IsMove(candidate);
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
        if (moveReviewUnavailable)
            result = result with
            {
                Messages = [.. result.Messages, new(AssistantMessageKind.AssistantMessage,
                    AppointmentActionReviewProjector.MoveRecoveryMessage(reviewContext))]
            };
        return (result, [.. proposals]);
    }

    public async Task<bool> ConfirmAsync(Guid? patient, string conversation, VoiceProposal proposal, CancellationToken ct)
    {
        AssistantContext context = await VoiceContextAsync(patient, conversation, ct);
        AssistantActionResult current = await sender.Send(new GetAssistantAction(proposal.Id, context), ct);
        if (current.Outcome != AssistantActionOutcome.Succeeded ||
            current.Action is not { Status: AssistantActionStatus.Proposed } action ||
            !MatchesVoiceScope(action, proposal.Id, context) ||
            action.ActionPolicyRevision != proposal.Revision || action.ReviewPayload != proposal.Review ||
            !AppointmentActionReviewProjector.HasVoiceReview(action))
            return false;
        AssistantActionResult committed = await sender.Send(new ConfirmAssistantAction(proposal.Id, context), ct);
        return committed.Outcome == AssistantActionOutcome.Succeeded && committed.Action?.Status == AssistantActionStatus.Completed;
    }

    private static bool MatchesVoiceScope(AssistantAction action, Guid actionId, AssistantContext context) =>
        actionId != Guid.Empty && action.ActionId == actionId &&
        action.PracticeId == context.PracticeId && action.PatientId == context.PatientId &&
        action.SubjectKind == context.SubjectKind && action.ConversationId == context.ConversationId &&
        action.RequestedByUserId == context.AuthenticatedUserId;
}
