using Microsoft.EntityFrameworkCore.Storage;
using Vitarish.Entities.Contracts.Models;
using Vitarish.Entities.Server.Core;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Appointments.Infrastructure.Repositories;

[RegisterTransient]
internal class ReservationRepository(AppointmentsDbContext dbContext, IRequestContext requestContext)
    : EntityRepository<Reservation, ReservationDescriptor, AppointmentsDbContext>(dbContext),
      IEntityRepository<Reservation, ReservationDescriptor>
{
    protected override IQueryable<Reservation> Apply(IQueryable<Reservation> query, ReservationDescriptor descriptor)
    {
        query = base.Apply(query, descriptor);

        if (descriptor.Status is { } status)
        {
            query = query.Where(r => r.Status == status);
        }

        if (descriptor.ShiftId is { } shiftId)
        {
            query = query.Where(r => r.ShiftId == shiftId);
        }

        if (descriptor.DateFrom is { } dateFrom)
        {
            query = query.Where(r => r.Date >= dateFrom);
        }

        if (descriptor.DateTo is { } dateTo)
        {
            query = query.Where(r => r.Date <= dateTo);
        }

        if (descriptor.ReservingPartyId is { } partyId)
        {
            query = query.Where(r => r.ReservingPartyId == partyId);
        }

        if (descriptor.IsHold is { } isHold)
        {
            query = query.Where(r => r.IsHold == isHold);
        }

        return query;
    }

    Task<Reservation?> IEntityRepository<Reservation, ReservationDescriptor>.AddAsync(
        Reservation entity, CancellationToken cancellationToken)
        => WriteScheduledAsync([entity], () => AddAsync(entity, cancellationToken), cancellationToken);

    Task<IReadOnlyList<Reservation>> IEntityRepository<Reservation, ReservationDescriptor>.AddRangeAsync(
        IReadOnlyList<Reservation> entities, CancellationToken cancellationToken)
        => WriteScheduledAsync(entities, () => AddRangeAsync(entities, cancellationToken), cancellationToken);

    Task<Reservation?> IEntityRepository<Reservation, ReservationDescriptor>.AddOrUpdateAsync(
        Reservation entity, CancellationToken cancellationToken)
        => WriteScheduledAsync([entity], () => AddOrUpdateAsync(entity, cancellationToken), cancellationToken);

    Task<Reservation?> IEntityRepository<Reservation, ReservationDescriptor>.UpdateAsync(
        Reservation entity, CancellationToken cancellationToken)
        => WriteScheduledAsync([entity], () => UpdateAsync(entity, cancellationToken), cancellationToken);

    Task IEntityRepository<Reservation, ReservationDescriptor>.UpdateRangeAsync(
        IReadOnlyList<Reservation> entities, CancellationToken cancellationToken)
        => WriteScheduledAsync(entities, async () =>
        {
            await UpdateRangeAsync(entities, cancellationToken);
            return true;
        }, cancellationToken);

    private Task<TResult> WriteScheduledAsync<TResult>(
        IReadOnlyList<Reservation> entities, Func<Task<TResult>> write, CancellationToken cancellationToken)
    {
        if (requestContext.TenantId is not { } tenantId || entities.Count == 0)
        {
            return write();
        }

        return DbContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await DbContext.Database.BeginTransactionAsync(cancellationToken);
            var locks = new List<ShiftReservationLock>();
            try
            {
                foreach (var group in entities.GroupBy(entity => entity.ShiftId).OrderBy(group => group.Key))
                {
                    DateOnly[] dates = [.. group.Select(entity => entity.Date).Distinct()];
                    ShiftReservationLock[]? acquired = await ShiftDateWriteLocks.AcquireAsync(
                        DbContext, tenantId, group.Key, dates, cancellationToken);
                    if (acquired is null)
                    {
                        throw new EntityFailureException(ShiftDateWriteLocks.Conflict);
                    }

                    locks.AddRange(acquired);
                    await EnsureDatedBookingsArePreservedAsync(group.Key, dates, group, cancellationToken);
                }

                TResult result = await write();
                DbContext.ShiftReservationLocks.RemoveRange(locks);
                _ = await DbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return result;
            }
            finally
            {
                foreach (ShiftReservationLock row in locks)
                {
                    DbContext.Entry(row).State = EntityState.Detached;
                }
            }
        });
    }

    private async Task EnsureDatedBookingsArePreservedAsync(
        Guid shiftId, DateOnly[] dates, IEnumerable<Reservation> entities, CancellationToken cancellationToken)
    {
        var affected = await DbContext.ShiftOccurrenceOverrides.AsNoTracking()
            .Where(row => row.ShiftId == shiftId && (dates.Contains(row.OriginalDate) || dates.Contains(row.EffectiveDate)))
            .Select(row => new { row.OriginalDate, row.EffectiveDate })
            .ToListAsync(cancellationToken);
        foreach (Reservation entity in entities)
        {
            if (entity.Status is ReservationStatus.Cancelled or ReservationStatus.Rejected or ReservationStatus.Expired ||
                !affected.Any(row => row.OriginalDate == entity.Date || row.EffectiveDate == entity.Date))
            {
                continue;
            }

            Reservation? existing = await Set.AsNoTracking().SingleOrDefaultAsync(row => row.Id == entity.Id, cancellationToken);
            if (existing is null || existing.ShiftId != entity.ShiftId || existing.Date != entity.Date ||
                existing.EstimatedSessionLength != entity.EstimatedSessionLength ||
                existing.Status is ReservationStatus.Cancelled or ReservationStatus.Rejected or ReservationStatus.Expired ||
                (existing.IsHold && (existing.ExpiresAt != entity.ExpiresAt || !entity.IsHold)))
            {
                throw new EntityFailureException(EntityError.Conflict("Use the booking operation to change a reservation on an adjusted shift occurrence."));
            }
        }
    }

    protected override bool IsDuplicateKeyException(DbUpdateException exception) => false;

    Task<Reservation?> IEntityRepository<Reservation, ReservationDescriptor>.GetAsync(
        Guid id, CancellationToken cancellationToken) => Set.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    async Task<IReadOnlyList<Reservation>> IEntityRepository<Reservation, ReservationDescriptor>.GetAsync(
        ReservationDescriptor descriptor, CancellationToken cancellationToken)
    {
        IQueryable<Reservation> query = Apply(Set.AsNoTracking(), descriptor);

        if (query is not IOrderedQueryable<Reservation>)
        {
            query = query.OrderByDescending(r => r.UpdatedAt ?? r.CreatedAt);
        }

        return await query.ApplyPagination(descriptor).ToListAsync(cancellationToken);
    }
}
