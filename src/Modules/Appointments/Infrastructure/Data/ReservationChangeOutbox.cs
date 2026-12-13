namespace Vitarish.Appointments.Infrastructure.Data;

internal sealed record ReservationChangeLease(Guid EventId, Guid ReservationId, Guid LeaseId);

/// <summary>One tenant per context. Unacknowledged claims become available again after a crash.</summary>
internal sealed class ReservationChangeOutbox(AppointmentsDbContext db, TimeProvider clock)
{
    internal static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(30);
    internal const int MaximumAttempts = 8;

    public async Task<ReservationChangeLease?> TryClaimAsync(CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        var ready = db.ReservationChanges.Where(change =>
            change.AvailableAt <= now && change.Attempts < MaximumAttempts);
        var candidate = await ready.OrderBy(change => change.AvailableAt).ThenBy(change => change.Id)
            .Select(change => new { change.Id, change.ReservationId })
            .FirstOrDefaultAsync(cancellationToken);
        if (candidate is null)
            return null;

        Guid lease = Guid.NewGuid();
        DateTime until = now + LeaseDuration;
        int claimed = await ready.Where(change => change.Id == candidate.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(change => change.LeaseId, lease)
                .SetProperty(change => change.AvailableAt, until)
                .SetProperty(change => change.Attempts, change => change.Attempts + 1), cancellationToken);
        return claimed == 1 ? new(candidate.Id, candidate.ReservationId, lease) : null;
    }

    public async Task<bool> AcknowledgeAsync(ReservationChangeLease lease, CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        return await db.ReservationChanges.Where(change => change.Id == lease.EventId &&
            change.LeaseId == lease.LeaseId && change.AvailableAt > now)
            .ExecuteDeleteAsync(cancellationToken) == 1;
    }
}
