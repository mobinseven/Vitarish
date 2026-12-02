using Vitarish.Appointments.Domain.Models;
using Vitarish.Appointments.Domain.Rules;

namespace Vitarish.Appointments.Application.AgentCapabilities;

public sealed record ShiftOccurrenceChangeContext(string PracticeId, string ActorId, Guid ConversationId);

public sealed record ShiftOccurrenceChangeRequest(
    ShiftOccurrenceKey Target,
    ShiftOccurrenceChangeKind Kind,
    ShiftOccurrenceWindow ProposedWindow);

public sealed record ShiftOccurrenceChangeSnapshot(
    ShiftOccurrence Current,
    Guid Revision,
    DateTime ShiftModifiedAt,
    string TimeZone,
    int BookingCount,
    TimeSpan BookedDuration);

public sealed record ShiftOccurrenceChangeProposal(
    Guid Id,
    ShiftOccurrenceChangeContext Context,
    ShiftOccurrenceChangeRequest Request,
    ShiftOccurrenceChangeSnapshot Before,
    DateTimeOffset ExpiresAt);

public interface IShiftOccurrenceChangeAuthority
{
    bool CanChange(ShiftOccurrenceChangeContext context);
}

public interface IShiftOccurrenceChangeStore
{
    Task<AgentSchedulingResult<ShiftOccurrenceChangeSnapshot>> ReadAsync(
        ShiftOccurrenceChangeRequest request, DateTimeOffset now, CancellationToken cancellationToken);

    Task<AgentSchedulingResult> CommitAsync(
        ShiftOccurrenceChangeProposal proposal, CancellationToken cancellationToken);
}

public sealed class ShiftOccurrenceChanges(
    IShiftOccurrenceChangeAuthority authority,
    IShiftOccurrenceChangeStore store,
    TimeProvider timeProvider)
{
    private static readonly TimeSpan ReviewLifetime = TimeSpan.FromMinutes(10);

    public async Task<AgentSchedulingResult<ShiftOccurrenceChangeProposal>> PrepareAsync(
        ShiftOccurrenceChangeContext context,
        ShiftOccurrenceChangeRequest request,
        CancellationToken cancellationToken)
    {
        if (!CanChange(context))
        {
            return new(AgentSchedulingStatus.Forbidden);
        }

        if (request.Target.ShiftId == Guid.Empty || request.Target.OriginalDate == default)
        {
            return new(AgentSchedulingStatus.ValidationFailure);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        AgentSchedulingResult<ShiftOccurrenceChangeSnapshot> result = await store.ReadAsync(request, now, cancellationToken);
        if (result.Status != AgentSchedulingStatus.Succeeded || result.Value is null)
        {
            return new(result.Status, Message: result.Message);
        }

        var proposal = new ShiftOccurrenceChangeProposal(Guid.NewGuid(), context, request, result.Value, now.Add(ReviewLifetime));
        return new(AgentSchedulingStatus.Prepared, proposal, proposal.Id);
    }

    public Task<AgentSchedulingResult> ConfirmAsync(
        ShiftOccurrenceChangeContext context,
        ShiftOccurrenceChangeProposal proposal,
        CancellationToken cancellationToken)
    {
        if (!CanChange(context) || context != proposal.Context)
        {
            return Task.FromResult(new AgentSchedulingResult(AgentSchedulingStatus.Forbidden));
        }

        if (proposal.Id == Guid.Empty || proposal.Before.Current.Key != proposal.Request.Target)
        {
            return Task.FromResult(new AgentSchedulingResult(AgentSchedulingStatus.ValidationFailure));
        }

        // The store checks a durable receipt before expiry, so a lost confirmation can be
        // recovered even after the review window ends.
        return store.CommitAsync(proposal, cancellationToken);
    }

    private bool CanChange(ShiftOccurrenceChangeContext context) =>
        !string.IsNullOrWhiteSpace(context.PracticeId) &&
        !string.IsNullOrWhiteSpace(context.ActorId) &&
        context.ConversationId != Guid.Empty &&
        authority.CanChange(context);
}
