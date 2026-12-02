using Microsoft.EntityFrameworkCore.Storage;
using Vitarish.Entities.Contracts.Models;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Appointments.Infrastructure.Services;

[RegisterTransient]
internal class TemporaryHoldManager(
    IEntityRepository<Reservation, ReservationDescriptor> reservationRepository,
    AppointmentsDbContext dbContext,
    IMediator mediator,
    IRequestContext requestContext) : ITemporaryHoldManager
{
    public Task<EntityResult<Guid>> CreateHoldAsync(
        Guid shiftId, DateOnly date, string? reservingPartyId, TimeSpan duration, CancellationToken cancellationToken) =>
        mediator.Send(new CreateReservationCommand(shiftId, date, reservingPartyId, IsHold: true, HoldDuration: duration), cancellationToken);

    public async Task<EntityResult> ConfirmHoldAsync(Guid holdId, CancellationToken cancellationToken)
    {
        Reservation? initial = await reservationRepository.GetAsync(holdId, cancellationToken);
        if (initial is null || !initial.IsHold)
        {
            return EntityResult.Failure(EntityError.NotFound("Hold not found.", nameof(holdId)));
        }

        IExecutionStrategy strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            string? tenantId = requestContext.TenantId;
            ShiftReservationLock[]? locks = tenantId is null ? [] : await ShiftDateWriteLocks.AcquireAsync(
                dbContext, tenantId, initial.ShiftId, [initial.Date], cancellationToken);
            if (locks is null)
            {
                return EntityResult.Failure(ShiftDateWriteLocks.Conflict);
            }

            Reservation? hold = await dbContext.Reservations.FirstOrDefaultAsync(row => row.Id == holdId, cancellationToken);
            EntityResult result;
            if (hold is null || !hold.IsHold || hold.ShiftId != initial.ShiftId || hold.Date != initial.Date)
            {
                result = EntityResult.Failure(EntityError.Conflict("The hold has changed."));
            }
            else if (hold.Status != ReservationStatus.Pending || hold.ExpiresAt <= DateTime.UtcNow)
            {
                result = EntityResult.Failure(EntityError.Conflict("Hold has expired."));
            }
            else
            {
                hold.IsHold = false;
                hold.ExpiresAt = null;
                result = EntityResult.Success();
            }

            dbContext.ShiftReservationLocks.RemoveRange(locks);
            _ = await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }

    public async Task<EntityResult> ReleaseHoldAsync(Guid holdId, CancellationToken cancellationToken)
    {
        Reservation? hold = await reservationRepository.GetAsync(holdId, cancellationToken);

        if (hold is null || !hold.IsHold)
        {
            return EntityResult.Failure(EntityError.NotFound("Hold not found.", nameof(holdId)));
        }

        hold.Status = ReservationStatus.Cancelled;
        hold.CancelledAt = DateTime.UtcNow;

        _ = await reservationRepository.UpdateAsync(hold, cancellationToken);
        return EntityResult.Success();
    }

    public async Task ExpireStaleHoldsAsync(CancellationToken cancellationToken)
    {
        DateTime now = DateTime.UtcNow;

        List<Reservation> staleHolds = await dbContext.Reservations
            .Where(r => r.IsHold && r.ExpiresAt.HasValue && r.ExpiresAt.Value < now)
            .ToListAsync(cancellationToken);

        foreach (Reservation hold in staleHolds)
        {
            hold.Status = ReservationStatus.Expired;
            hold.IsHold = false;
        }

        if (staleHolds.Count > 0)
        {
            _ = await dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}
