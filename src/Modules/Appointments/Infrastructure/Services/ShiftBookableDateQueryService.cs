using Vitarish.Appointments.Domain.Mappers;
using Vitarish.Appointments.Domain.Services;

namespace Vitarish.Appointments.Infrastructure.Services;

[RegisterTransient]
internal class ShiftBookableDateQueryService(
    IEntityRepository<Shift, ShiftDescriptor> shiftRepository,
    IShiftReservationViewRepository reservationViewRepository,
    AppointmentsDbContext dbContext,
    TimeProvider timeProvider) : IShiftBookableDateQueryService
{
    public Task<IReadOnlyList<ShiftReservationReadDto>> GetBookableDatesAsync(
        Guid shiftId, ShiftDateRangeQuery range, CancellationToken cancellationToken) =>
        GetDatesAsync(shiftId, range, includeClosed: false, cancellationToken);

    public Task<IReadOnlyList<ShiftReservationReadDto>> GetScheduledDatesAsync(
        Guid shiftId, ShiftDateRangeQuery range, CancellationToken cancellationToken) =>
        GetDatesAsync(shiftId, range, includeClosed: true, cancellationToken);

    private async Task<IReadOnlyList<ShiftReservationReadDto>> GetDatesAsync(
        Guid shiftId, ShiftDateRangeQuery range, bool includeClosed, CancellationToken cancellationToken)
    {
        if (!ValidRange(range))
        {
            return [];
        }

        Shift? shift = await shiftRepository.GetAsync(shiftId, cancellationToken);
        if (shift is null || (!includeClosed && shift.Status != ShiftStatus.Active))
        {
            return [];
        }

        IReadOnlyList<BookableShiftSlot> slots = await ReadSlotsAsync([shift], range, includeClosed, cancellationToken);
        return [.. slots.Select(slot => slot.Occurrence!)];
    }

    public async Task<IReadOnlyList<BookableShiftSlot>> GetBookableSlotsAsync(
        ShiftDescriptorDto descriptor, ShiftDateRangeQuery range, CancellationToken cancellationToken)
    {
        if (!ValidRange(range))
        {
            return [];
        }

        // The calendar needs all matching shifts to project a complete date range.
        ShiftDescriptor domainDescriptor = (descriptor with { Skip = 0, Take = int.MaxValue }).ToDescriptor();
        IReadOnlyList<Shift> shifts = await shiftRepository.GetAsync(domainDescriptor, cancellationToken);
        return await ReadSlotsAsync(shifts, range, includeClosed: false, cancellationToken);
    }

    private async Task<IReadOnlyList<BookableShiftSlot>> ReadSlotsAsync(
        IReadOnlyList<Shift> shifts, ShiftDateRangeQuery range, bool includeClosed, CancellationToken cancellationToken)
    {
        if (shifts.Count == 0)
        {
            return [];
        }

        DateOnly first = range.DateFrom;
        DateOnly last = range.DateTo;
        Guid[] shiftIds = [.. shifts.Select(shift => shift.Id)];
        List<ShiftOccurrenceOverride> overrides = await dbContext.ShiftOccurrenceOverrides.AsNoTracking()
            .Where(row => shiftIds.Contains(row.ShiftId) &&
                ((row.OriginalDate >= first && row.OriginalDate <= last) ||
                 (row.EffectiveDate >= first && row.EffectiveDate <= last)))
            .ToListAsync(cancellationToken);
        List<ShiftBookingPolicy> policies = await dbContext.ShiftBookingPolicies.AsNoTracking()
            .Where(policy => shiftIds.Contains(policy.ShiftId))
            .ToListAsync(cancellationToken);
        IReadOnlyList<ShiftReservation> reservations = await reservationViewRepository.GetAsync(shiftIds, first, last, cancellationToken);

        ILookup<Guid, ShiftOccurrence> overridesByShift = overrides.ToLookup(row => row.ShiftId, row => row.ToOccurrence());
        ILookup<Guid, ShiftBookingPolicy> policiesByShift = policies.ToLookup(policy => policy.ShiftId);
        Dictionary<(Guid ShiftId, DateOnly Date), ShiftReservation> reservationsByDate = reservations
            .ToDictionary(reservation => (reservation.ShiftId, reservation.Date));

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        List<BookableShiftSlot> slots = [];
        foreach (Shift shift in shifts)
        {
            ShiftReadDto shiftRead = shift.ToRead();
            IReadOnlyList<ShiftBookingPolicy> shiftPolicies = [.. policiesByShift[shift.Id]];
            IReadOnlyCollection<ShiftOccurrence> shiftOverrides = [.. overridesByShift[shift.Id]];
            foreach (ShiftOccurrence occurrence in ShiftOccurrenceSchedule.Between(shift, first, last, shiftOverrides))
            {
                DateOnly originalDate = occurrence.Key.OriginalDate;
                ShiftBookingPolicy? policy = shiftPolicies.FirstOrDefault(candidate => candidate.Date == originalDate);
                bool closed = occurrence.IsClosed || policy?.Closed == true;
                if (!includeClosed && (closed || !ShiftBookingRules.IsBookingOpen(shift, occurrence.Window, now, policy)))
                {
                    continue;
                }

                ShiftOccurrenceWindow window = occurrence.Window;
                int capacity = ShiftBookingPolicyEvaluator.GetEffectiveCapacity(shift, originalDate, shiftPolicies);
                ShiftReservationReadDto availability = reservationsByDate.TryGetValue((shift.Id, window.Date), out ShiftReservation? reservation)
                    ? reservation.ToRead()
                    : new() { ShiftId = shift.Id, Date = window.Date, TotalSeats = capacity, AvailableSeats = capacity };
                slots.Add(new(shiftRead, availability with
                {
                    OriginalDate = originalDate,
                    StartTime = window.StartTime,
                    EndTime = window.EndTime,
                    TotalSeats = capacity,
                    AvailableSeats = closed ? 0 : Math.Max(0, capacity - availability.ReservationCount),
                    IsClosed = closed,
                    EstimatedSessionLength = ShiftBookingPolicyEvaluator.GetEffectiveEstimatedSessionLength(
                        shift, originalDate, shiftPolicies, occurrence: window)
                }));
            }
        }

        return slots;
    }

    private static bool ValidRange(ShiftDateRangeQuery range) =>
        range.DateFrom != default && range.DateTo != default && range.DateTo >= range.DateFrom;
}
