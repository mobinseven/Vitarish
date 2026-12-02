using Vitarish.Appointments.Domain.Models;

namespace Vitarish.Appointments.Domain.Services;

/// <summary>Resolves recurring and overridden dates to the same effective occurrence.</summary>
public static class ShiftOccurrenceSchedule
{
    public static ShiftOccurrence? OnDate(
        Shift shift,
        DateOnly date,
        IReadOnlyCollection<ShiftOccurrence> overrides)
    {
        foreach (ShiftOccurrence occurrence in overrides)
        {
            if (occurrence.Key.ShiftId == shift.Id && occurrence.Window.Date == date)
            {
                return occurrence;
            }
        }

        return date.DayOfWeek == shift.DayOfWeek
            && !overrides.Any(occurrence => occurrence.Key == new ShiftOccurrenceKey(shift.Id, date))
            ? RecurringOccurrence(shift, date)
            : null;
    }

    public static IEnumerable<ShiftOccurrence> Between(
        Shift shift,
        DateOnly firstDate,
        DateOnly lastDate,
        IReadOnlyCollection<ShiftOccurrence> overrides)
    {
        int daysUntilRecurringDay = ((int)shift.DayOfWeek - (int)firstDate.DayOfWeek + 7) % 7;
        IEnumerable<ShiftOccurrence> recurring = RecurringBetween(shift, firstDate.DayNumber + daysUntilRecurringDay, lastDate.DayNumber, overrides);

        return recurring.Concat(overrides.Where(occurrence =>
                occurrence.Key.ShiftId == shift.Id &&
                occurrence.Window.Date >= firstDate &&
                occurrence.Window.Date <= lastDate))
            .OrderBy(occurrence => occurrence.Window.Date);
    }

    private static IEnumerable<ShiftOccurrence> RecurringBetween(
        Shift shift,
        int firstDay,
        int lastDay,
        IReadOnlyCollection<ShiftOccurrence> overrides)
    {
        HashSet<DateOnly> changedDates = overrides
            .Where(occurrence => occurrence.Key.ShiftId == shift.Id)
            .SelectMany(occurrence => new[] { occurrence.Key.OriginalDate, occurrence.Window.Date })
            .ToHashSet();

        for (int day = firstDay; day <= lastDay; day += 7)
        {
            DateOnly date = DateOnly.FromDayNumber(day);
            if (!changedDates.Contains(date))
            {
                yield return RecurringOccurrence(shift, date);
            }
        }
    }

    private static ShiftOccurrence RecurringOccurrence(Shift shift, DateOnly date) =>
        new(new(shift.Id, date), new(date, shift.StartTime, shift.EndTime), IsClosed: false);
}
