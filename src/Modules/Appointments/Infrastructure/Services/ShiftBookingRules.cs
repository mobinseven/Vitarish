namespace Vitarish.Appointments.Infrastructure.Services;

internal static class ShiftBookingRules
{
    internal static bool IsBookingOpen(
        Shift shift,
        DateOnly date,
        DateTime now,
        ShiftBookingPolicy? datePolicy = null) =>
        IsBookingOpen(shift, new ShiftOccurrenceWindow(date, shift.StartTime, shift.EndTime), now, datePolicy);

    internal static bool IsBookingOpen(
        Shift shift,
        ShiftOccurrenceWindow occurrence,
        DateTime now,
        ShiftBookingPolicy? datePolicy = null)
    {
        if (shift.Status != ShiftStatus.Active)
        {
            return false;
        }

        if (datePolicy?.Closed == true)
        {
            return false;
        }

        if (!TryGetSlotStart(shift, occurrence, out DateTime slotStart))
        {
            return false;
        }

        if (now >= slotStart)
        {
            return false;
        }

        int? effectiveOpensBefore = datePolicy?.BookingOpensBefore ?? shift.BookingOpensBefore;
        int? effectiveCloseBefore = datePolicy?.BookingCloseBefore ?? shift.BookingCloseBefore;

        if (effectiveOpensBefore.HasValue)
        {
            DateTime opensAt = GetUtcShiftDateStart(shift, occurrence.Date).AddDays(-effectiveOpensBefore.Value);
            if (now < opensAt)
            {
                return false;
            }
        }

        if (effectiveCloseBefore.HasValue)
        {
            DateTime closesAt = GetUtcShiftDateStart(shift, occurrence.Date).AddDays(-effectiveCloseBefore.Value);
            if (now >= closesAt)
            {
                return false;
            }
        }

        return true;
    }

    private static DateTime GetUtcShiftDateStart(Shift shift, DateOnly date)
    {
        if (!string.IsNullOrWhiteSpace(shift.TimeZone))
        {
            DateTime localMidnight = DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);

            try
            {
                TimeZoneInfo timeZone = TimeZoneInfo.FindSystemTimeZoneById(shift.TimeZone);
                return TimeZoneInfo.ConvertTimeToUtc(localMidnight, timeZone);
            }
            catch (TimeZoneNotFoundException)
            {
                return GetUtcDateStart(date);
            }
            catch (InvalidTimeZoneException)
            {
                return GetUtcDateStart(date);
            }
            catch (ArgumentException)
            {
                return GetUtcDateStart(date);
            }
        }

        return GetUtcDateStart(date);
    }

    private static DateTime GetUtcDateStart(DateOnly date)
        => DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);

    internal static bool TryGetSlotStart(Shift shift, ShiftOccurrenceWindow occurrence, out DateTime slotStart)
    {
        slotStart = default;

        if (string.IsNullOrWhiteSpace(shift.TimeZone))
        {
            return false;
        }

        DateTime dateTime = DateTime.SpecifyKind(occurrence.LocalStart, DateTimeKind.Unspecified);

        try
        {
            TimeZoneInfo timeZone = TimeZoneInfo.FindSystemTimeZoneById(shift.TimeZone);
            slotStart = TimeZoneInfo.ConvertTimeToUtc(dateTime, timeZone);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
