using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Vitarish.Appointments.Infrastructure.Data;

/// <summary>Opt in only alongside an authorized dispatcher. Adds no second save or independent transaction.</summary>
internal sealed class ReservationChangeCapture(TimeProvider clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (!result.HasResult && eventData.Context is AppointmentsDbContext db)
            Capture(db);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(SavingChanges(eventData, result));
    }

    private void Capture(AppointmentsDbContext db)
    {
        var changed = db.ChangeTracker.Entries<Reservation>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(entry => entry.Entity.Id)
            .ToHashSet();

        // A failed save can leave pending rows tracked. Keep their IDs on retry and discard abandoned changes.
        foreach (var pending in db.ChangeTracker.Entries<ReservationChange>()
                     .Where(entry => entry.State == EntityState.Added).ToArray())
        {
            if (!changed.Remove(pending.Entity.ReservationId))
                pending.State = EntityState.Detached;
        }

        if (changed.Count == 0)
            return;

        string tenant = db.TenantInfo?.Id ?? throw new InvalidOperationException("Reservation changes require a tenant.");
        DateTime now = clock.GetUtcNow().UtcDateTime;
        foreach (Guid id in changed)
        {
            _ = db.ReservationChanges.Add(new ReservationChange
            {
                Id = Guid.NewGuid(), TenantId = tenant, ReservationId = id, CreatedAt = now, AvailableAt = now
            });
        }
    }
}
