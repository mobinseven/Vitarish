namespace Vitarish.Intelligence.Application.Agents;

public sealed record VoiceIdentity(string Practice, string User);
public sealed record VoiceProposal(Guid Id, string Summary, string Review, int Revision);
public sealed record VoiceActionReference(Guid Id, string ActionType);
public sealed record VoiceReply(string ConversationId, string Answer, IReadOnlyList<VoiceActionReference> Actions,
    bool RequiresChat, IReadOnlyList<VoiceProposal> Proposals);

public interface IVoiceConversation
{
    Task<VoiceIdentity> AuthorizeAsync(Guid? patient, string? conversation, CancellationToken ct);
    Task<VoiceReply> AskAsync(Guid? patient, string? conversation, string message, CancellationToken ct);
    Task<bool> ConfirmAsync(Guid? patient, string conversation, VoiceProposal proposal, CancellationToken ct);
}
