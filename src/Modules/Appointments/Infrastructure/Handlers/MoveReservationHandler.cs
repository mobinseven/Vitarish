using Microsoft.EntityFrameworkCore.Storage;
using Vitarish.Appointments.Application.Events;
using Vitarish.Appointments.Infrastructure.Services;
using Vitarish.Entities.Contracts.Models;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Appointments.Infrastructure.Handlers;

internal class MoveReservationHandler(
    AppointmentsDbContext dbContext,
    IAppointmentsEventPublisher eventPublisher,
    IRequestContext requestContext) : IRequestHandler<MoveReservationCommand, EntityResult>
{
    public async Task<EntityResult> Handle(MoveReservationCommand request, CancellationToken cancellationToken)
    {
        IExecutionStrategy strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            string? tenantId = requestContext.TenantId;
            ShiftReservationLock[]? locks = tenantId is null ? [] : await ShiftDateWriteLocks.AcquireAsync(
                dbContext, tenantId, request.TargetShiftId, [request.TargetDate], cancellationToken);
            if (locks is null)
            {
                return EntityResult.Failure(ShiftDateWriteLocks.Conflict);
            }

            EntityResult<ReservationMovedEvent> result = await MoveLockedAsync(request, cancellationToken);
            dbContext.ShiftReservationLocks.RemoveRange(locks);
            _ = await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            if (result.IsFailure)
            {
                return EntityResult.Failure([.. result.Errors]);
            }

            await eventPublisher.PublishReservationMovedAsync(result.Value!, cancellationToken);
            return EntityResult.Success();
        });
    }

    private async Task<EntityResult<ReservationMovedEvent>> MoveLockedAsync(
        MoveReservationCommand request, CancellationToken cancellationToken)
    {
        Reservation? original = await dbContext.Reservations
            .FirstOrDefaultAsync(item => item.Id == request.ReservationId, cancellationToken);
        if (original is null)
        {
            return EntityResult<ReservationMovedEvent>.Failure(EntityError.NotFound("Reservation not found.", nameof(request.ReservationId)));
        }

        Shift? shift = await dbContext.Shifts.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == request.TargetShiftId, cancellationToken);
        if (shift is null || shift.Status != ShiftStatus.Active)
        {
            return EntityResult<ReservationMovedEvent>.Failure(EntityError.Conflict("The destination shift is unavailable."));
        }

        ShiftOccurrence? occurrence = await ShiftOccurrenceRepository.ReadOnDateAsync(dbContext, shift, request.TargetDate, cancellationToken);
        if (occurrence is not { IsClosed: false } slot)
        {
            return EntityResult<ReservationMovedEvent>.Failure(EntityError.Conflict("The destination occurrence is unavailable."));
        }

        DateOnly policyDate = slot.Key.OriginalDate;
        List<ShiftBookingPolicy> policies = await dbContext.ShiftBookingPolicies.AsNoTracking()
            .Where(policy => policy.ShiftId == shift.Id && policy.Date == policyDate)
            .ToListAsync(cancellationToken);
        if (!ShiftBookingRules.IsBookingOpen(shift, slot.Window, DateTime.UtcNow, policies.FirstOrDefault()))
        {
            return EntityResult<ReservationMovedEvent>.Failure(EntityError.Conflict("The destination occurrence is closed for booking."));
        }

        int seats = await dbContext.Reservations.CountAsync(item =>
            item.ShiftId == request.TargetShiftId && item.Date == request.TargetDate &&
            item.Status != ReservationStatus.Cancelled && item.Status != ReservationStatus.Rejected &&
            item.Status != ReservationStatus.Expired && !item.IsHold, cancellationToken);
        if (seats >= ShiftBookingPolicyEvaluator.GetEffectiveCapacity(shift, policyDate, policies))
        {
            return EntityResult<ReservationMovedEvent>.Failure(EntityError.Conflict("The destination occurrence has no available seats."));
        }

        original.Status = ReservationStatus.Cancelled;
        original.CancelledAt = DateTime.UtcNow;
        Reservation moved = new()
        {
            Id = Guid.NewGuid(),
            ShiftId = request.TargetShiftId,
            Date = request.TargetDate,
            ReservingPartyId = original.ReservingPartyId,
            Status = ReservationStatus.Pending,
            EstimatedSessionLength = ShiftBookingPolicyEvaluator.GetEffectiveEstimatedSessionLength(
                shift, policyDate, policies, occurrence: slot.Window)
        };
        _ = dbContext.Reservations.Add(moved);
        return EntityResult<ReservationMovedEvent>.Success(new(
            original.Id, original.ShiftId, original.Date, moved.Id, moved.ShiftId, moved.Date, moved.ReservingPartyId));
    }
}
