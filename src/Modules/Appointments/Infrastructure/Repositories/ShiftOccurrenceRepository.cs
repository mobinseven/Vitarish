using Vitarish.Appointments.Domain.Services;

namespace Vitarish.Appointments.Infrastructure.Repositories;

internal static class ShiftOccurrenceRepository
{
    internal static async Task<ShiftOccurrence?> ReadOnDateAsync(
        AppointmentsDbContext dbContext, Shift shift, DateOnly date, CancellationToken cancellationToken)
    {
        List<ShiftOccurrenceOverride> rows = await dbContext.ShiftOccurrenceOverrides.AsNoTracking()
            .Where(row => row.ShiftId == shift.Id && (row.OriginalDate == date || row.EffectiveDate == date))
            .ToListAsync(cancellationToken);
        return ShiftOccurrenceSchedule.OnDate(shift, date, [.. rows.Select(row => row.ToOccurrence())]);
    }
}
