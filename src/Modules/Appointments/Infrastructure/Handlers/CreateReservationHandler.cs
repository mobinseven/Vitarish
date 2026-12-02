using Microsoft.EntityFrameworkCore.Storage;
using Vitarish.Appointments.Application.Events;
using Vitarish.Appointments.Infrastructure.Services;
using Vitarish.Entities.Contracts.Models;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Appointments.Infrastructure.Handlers;

internal class CreateReservationHandler(
    AppointmentsDbContext dbContext,
    IAppointmentsEventPublisher eventPublisher,
    IPublisher publisher,
    IRequestContext requestContext)
    : IRequestHandler<CreateReservationCommand, EntityResult<Guid>>
{
    public async Task<EntityResult<Guid>> Handle(CreateReservationCommand request, CancellationToken cancellationToken)
    {
        IExecutionStrategy executionStrategy = dbContext.Database.CreateExecutionStrategy();
        EntityResult<Reservation> createResult = await executionStrategy.ExecuteAsync(
            async () =>
            {
                await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
                string? tenantId = requestContext.TenantId;
                ShiftReservationLock[]? locks = tenantId is null ? [] : await ShiftDateWriteLocks.AcquireAsync(
                    dbContext, tenantId, request.ShiftId, [request.Date], cancellationToken);
                if (locks is null)
                {
                    return EntityResult<Reservation>.Failure(ShiftDateWriteLocks.Conflict);
                }

                EntityResult<Reservation> result = await PrepareReservationAsync(request, cancellationToken);
                if (result.Value is Reservation reservation && result.IsSuccess)
                {
                    _ = dbContext.Reservations.Add(reservation);
                }

                dbContext.ShiftReservationLocks.RemoveRange(locks);
                try
                {
                    _ = await dbContext.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return result;
                }
                catch (DbUpdateException)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return EntityResult<Reservation>.Failure(EntityError.Conflict("Reservation could not be created."));
                }
            });

        if (createResult.IsFailure)
        {
            return EntityResult<Guid>.Failure([.. createResult.Errors]);
        }

        if (createResult.Value is not Reservation created)
        {
            return EntityResult<Guid>.Failure(EntityError.Unknown("Reservation was not returned after creation."));
        }

        if (created.IsHold)
        {
            return EntityResult<Guid>.Success(created.Id);
        }

        await eventPublisher.PublishReservationCreatedAsync(
            new ReservationCreatedEvent(created.Id, created.ShiftId, created.Date, created.ReservingPartyId),
            cancellationToken);

        await publisher.Publish(
            new ShiftReminderPolicyTriggeredEvent(
                created.Id,
                created.ShiftId,
                created.Date,
                created.ReservingPartyId,
                ReservationStatus.Pending),
            cancellationToken);

        return EntityResult<Guid>.Success(created.Id);
    }

    private async Task<EntityResult<Reservation>> PrepareReservationAsync(
        CreateReservationCommand request, CancellationToken cancellationToken)
    {
        Shift? shift = await dbContext.Shifts.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == request.ShiftId, cancellationToken);
        IReadOnlyList<ShiftBookingPolicy> policies = shift is null
            ? []
            : await LoadPoliciesAsync(request.ShiftId, cancellationToken);
        ShiftOccurrence? occurrence = shift is null
            ? null
            : await ShiftOccurrenceRepository.ReadOnDateAsync(dbContext, shift, request.Date, cancellationToken);
        EntityResult shiftValidation = ValidateShift(shift, occurrence, policies);
        if (shiftValidation.IsFailure)
        {
            return EntityResult<Reservation>.Failure([.. shiftValidation.Errors]);
        }

        ShiftOccurrence slot = occurrence!.Value;
        DateOnly policyDate = slot.Key.OriginalDate;
        ShiftBookingPolicy? datePolicy = policies.FirstOrDefault(policy => policy.Date == policyDate);
        if (!ShiftBookingRules.IsBookingOpen(shift!, slot.Window, DateTime.UtcNow, datePolicy))
        {
            return EntityResult<Reservation>.Failure(EntityError.Conflict("The booking window is closed for this shift slot."));
        }

        if (request.EstimatedSessionLength is { } estimatedSessionLength && estimatedSessionLength <= TimeSpan.Zero)
        {
            const string message = "Estimated session length must be greater than zero.";
            return EntityResult<Reservation>.Failure(EntityError.Validation(
                message, new Dictionary<string, string> { [nameof(request.EstimatedSessionLength)] = message }));
        }

        if (!request.CapacityOverride)
        {
            if (!await HasCapacityForPartyAsync(shift!, slot, request.ReservingPartyId, policies, cancellationToken))
            {
                return EntityResult<Reservation>.Failure(EntityError.Conflict("The reservation limit for this party has been reached."));
            }

            int seats = await CountActiveReservationsAsync(request.ShiftId, request.Date, cancellationToken);
            if (seats >= ShiftBookingPolicyEvaluator.GetEffectiveCapacity(shift!, policyDate, policies))
            {
                return EntityResult<Reservation>.Failure(EntityError.Conflict("No seats are available for this shift slot."));
            }
        }

        return EntityResult<Reservation>.Success(BuildReservation(shift!, slot, request, policies));
    }


    private static EntityResult ValidateShift(Shift? shift, ShiftOccurrence? occurrence, IReadOnlyList<ShiftBookingPolicy> policies)
    {
        const string unscheduledDateMessage = "No shift occurrence is scheduled for this date.";
        if (shift is null)
        {
            return EntityResult.Failure(EntityError.NotFound("Shift not found.", "shiftId"));
        }

        return shift.Status != ShiftStatus.Active
            ? EntityResult.Failure(EntityError.Conflict("This shift is not open for reservations."))
            : occurrence is null
            ? EntityResult.Failure(EntityError.Validation(unscheduledDateMessage, new Dictionary<string, string>
            {
                [nameof(CreateReservationCommand.Date).ToLowerInvariant()] = unscheduledDateMessage
            }))
            : occurrence.Value.IsClosed || policies.Any(p => p.Date == occurrence.Value.Key.OriginalDate && p.Closed)
            ? EntityResult.Failure(EntityError.Conflict("This date is closed for reservations."))
            : EntityResult.Success();
    }

    private async Task<bool> HasCapacityForPartyAsync(
        Shift shift,
        ShiftOccurrence occurrence,
        string? reservingPartyId,
        IReadOnlyList<ShiftBookingPolicy> policies,
        CancellationToken cancellationToken)
    {
        DateOnly policyDate = occurrence.Key.OriginalDate;
        if (!ShiftBookingPolicyEvaluator.NeedsPartyCapacityCheck(shift, policyDate, reservingPartyId, policies))
        {
            return true;
        }

        int partyCount = await dbContext.Reservations.CountAsync(r =>
            r.ShiftId == shift.Id &&
            r.Date == occurrence.Window.Date &&
            r.ReservingPartyId == reservingPartyId &&
            r.Status != ReservationStatus.Cancelled &&
            r.Status != ReservationStatus.Expired &&
            r.Status != ReservationStatus.Rejected,
            cancellationToken);

        return ShiftBookingPolicyEvaluator.HasCapacityForParty(shift, policyDate, reservingPartyId, partyCount, policies);
    }

    private Reservation BuildReservation(Shift shift, ShiftOccurrence occurrence, CreateReservationCommand request, IReadOnlyList<ShiftBookingPolicy> policies) => new()
    {
        ShiftId = request.ShiftId,
        Date = request.Date,
        ReservingPartyId = request.ReservingPartyId,
        EstimatedSessionLength = ShiftBookingPolicyEvaluator.GetEffectiveEstimatedSessionLength(
            shift, occurrence.Key.OriginalDate, policies, request.EstimatedSessionLength, occurrence.Window),
        Status = ReservationStatus.Pending,
        IsHold = request.IsHold,
        ExpiresAt = request.IsHold && request.HoldDuration.HasValue
            ? DateTime.UtcNow.Add(request.HoldDuration.Value)
            : null
    };

    private Task<int> CountActiveReservationsAsync(Guid shiftId, DateOnly date, CancellationToken cancellationToken) =>
        dbContext.Reservations.CountAsync(r =>
            r.ShiftId == shiftId &&
            r.Date == date &&
            r.Status != ReservationStatus.Cancelled &&
            r.Status != ReservationStatus.Rejected &&
            r.Status != ReservationStatus.Expired &&
            !r.IsHold,
            cancellationToken);

    private async Task<IReadOnlyList<ShiftBookingPolicy>> LoadPoliciesAsync(Guid shiftId, CancellationToken cancellationToken)
        => await dbContext.ShiftBookingPolicies
            .AsNoTracking()
            .Where(p => p.ShiftId == shiftId)
            .ToListAsync(cancellationToken);
}
