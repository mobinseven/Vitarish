namespace Vitarish.Appointments.Infrastructure.Services;

[RegisterTransient]
internal class ShiftBookingPolicyEngine(
    AppointmentsDbContext dbContext) : IShiftBookingPolicyEngine
{
    public async Task<bool> IsBookingOpenAsync(Guid shiftId, DateOnly date, CancellationToken cancellationToken)
    {
        Shift? shift = await dbContext.Shifts.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == shiftId && item.Status == ShiftStatus.Active, cancellationToken);
        if (shift is null)
        {
            return false;
        }

        ShiftOccurrence? occurrence = await ShiftOccurrenceRepository.ReadOnDateAsync(dbContext, shift, date, cancellationToken);
        if (occurrence is not { IsClosed: false } slot)
        {
            return false;
        }

        ShiftBookingPolicy? policy = await dbContext.ShiftBookingPolicies.AsNoTracking()
            .FirstOrDefaultAsync(item => item.ShiftId == shiftId && item.Date == slot.Key.OriginalDate, cancellationToken);
        return ShiftBookingRules.IsBookingOpen(shift, slot.Window, DateTime.UtcNow, policy);
    }

    public async Task<bool> CanCancelAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        Reservation? reservation = await dbContext.Reservations
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);

        if (reservation is null)
        {
            return false;
        }

        Shift? shift = await dbContext.Shifts
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == reservation.ShiftId, cancellationToken);

        if (shift is null)
        {
            return false;
        }

        IReadOnlyList<ShiftBookingPolicy> policies = await LoadPoliciesAsync(reservation.ShiftId, cancellationToken);
        ShiftOccurrence? occurrence = await ShiftOccurrenceRepository.ReadOnDateAsync(dbContext, shift, reservation.Date, cancellationToken);
        return ShiftBookingPolicyEvaluator.CanCancel(shift, reservation, policies, occurrence);
    }

    public async Task<bool> CanRescheduleAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        Reservation? reservation = await dbContext.Reservations
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);

        if (reservation is null)
        {
            return false;
        }

        Shift? shift = await dbContext.Shifts
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == reservation.ShiftId, cancellationToken);

        if (shift is null)
        {
            return false;
        }

        IReadOnlyList<ShiftBookingPolicy> policies = await LoadPoliciesAsync(reservation.ShiftId, cancellationToken);
        ShiftOccurrence? occurrence = await ShiftOccurrenceRepository.ReadOnDateAsync(dbContext, shift, reservation.Date, cancellationToken);
        return ShiftBookingPolicyEvaluator.CanReschedule(shift, reservation, policies, occurrence);
    }

    public async Task<bool> HasCapacityForPartyAsync(Guid shiftId, DateOnly date, string? reservingPartyId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reservingPartyId))
        {
            return true;
        }

        Shift? shift = await dbContext.Shifts
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == shiftId, cancellationToken);
        if (shift is null)
        {
            return false;
        }

        IReadOnlyList<ShiftBookingPolicy> policies = await LoadPoliciesAsync(shiftId, cancellationToken);

        ShiftOccurrence? occurrence = await ShiftOccurrenceRepository.ReadOnDateAsync(dbContext, shift, date, cancellationToken);
        DateOnly policyDate = occurrence?.Key.OriginalDate ?? date;
        if (!ShiftBookingPolicyEvaluator.NeedsPartyCapacityCheck(shift, policyDate, reservingPartyId, policies))
        {
            return true;
        }

        int partyCount = await dbContext.Reservations
            .CountAsync(r => r.ShiftId == shiftId
                          && r.Date == date
                          && r.ReservingPartyId == reservingPartyId
                          && r.Status != ReservationStatus.Cancelled
                          && r.Status != ReservationStatus.Expired
                          && r.Status != ReservationStatus.Rejected,
                cancellationToken);

        return ShiftBookingPolicyEvaluator.HasCapacityForParty(shift, policyDate, reservingPartyId, partyCount, policies);
    }

    public async Task<bool> RequiresApprovalAsync(Guid shiftId, DateOnly date, CancellationToken cancellationToken)
    {
        Shift? shift = await dbContext.Shifts
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == shiftId, cancellationToken);
        if (shift is null)
        {
            return false;
        }

        IReadOnlyList<ShiftBookingPolicy> policies = await LoadPoliciesAsync(shiftId, cancellationToken);
        ShiftOccurrence? occurrence = await ShiftOccurrenceRepository.ReadOnDateAsync(dbContext, shift, date, cancellationToken);
        return ShiftBookingPolicyEvaluator.RequiresApproval(shift, occurrence?.Key.OriginalDate ?? date, policies);
    }

    private async Task<IReadOnlyList<ShiftBookingPolicy>> LoadPoliciesAsync(Guid shiftId, CancellationToken cancellationToken)
        => await dbContext.ShiftBookingPolicies
            .AsNoTracking()
            .Where(p => p.ShiftId == shiftId)
            .ToListAsync(cancellationToken);
}
