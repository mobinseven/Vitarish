using MediatR;
using Vitarish.Clinic.Application.Assistant.Actions;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Intelligence.Application.Agents;

namespace Vitarish.Clinic.Application.Assistant;

public sealed class VoiceAssistant(IAssistantContextFactory contextFactory, ISender sender)
{
    private async Task<AssistantContext> VoiceContextAsync(Guid? patient, string? conversation, CancellationToken ct)
    {
        AssistantContext owner = await contextFactory.CreateOperationsAsync(conversation, ct);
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
        VoiceProposal[] proposals = result.Actions
            .Where(action => action.Status == AssistantActionStatus.Proposed)
            .Select(action => new VoiceProposal(action.ActionId,
                string.IsNullOrWhiteSpace(action.Summary) ? action.ActionType : action.Summary,
                action.ReviewPayload, action.ActionPolicyRevision))
            .ToArray();
        return (result, proposals);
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
            action.ConversationId != conversation || action.RequestedByUserId != context.AuthenticatedUserId)
            return false;
        AssistantActionResult committed = await sender.Send(new ConfirmAssistantAction(proposal.Id, context), ct);
        return committed.Outcome == AssistantActionOutcome.Succeeded && committed.Action?.Status == AssistantActionStatus.Completed;
    }
}
