using Vitarish.Appointments.Domain.Models;

namespace Vitarish.Appointments.Domain.Rules;

public enum ShiftOccurrenceChangeKind { Close, Move, Shorten, Extend }

public enum ShiftOccurrenceChangeFailure { AlreadyClosed, InvalidWindow, InvalidChange, BookingConflict }

public static class ShiftOccurrenceChangeRules
{
    /// <summary>
    /// A booked queue is anchored to its original start. A shorter range may keep that queue
    /// only when all its booked time still fits. A booking with unknown timing must be treated
    /// as occupying the full existing window by the caller.
    /// </summary>
    public static ShiftOccurrenceChangeFailure? Validate(
        ShiftOccurrence current,
        ShiftOccurrenceChangeKind kind,
        ShiftOccurrenceWindow proposed,
        TimeSpan bookedDuration)
    {
        if (current.IsClosed)
        {
            return ShiftOccurrenceChangeFailure.AlreadyClosed;
        }

        if (proposed.Date == default || proposed.Date == DateOnly.MaxValue ||
            (kind != ShiftOccurrenceChangeKind.Close && proposed.EndTime <= proposed.StartTime))
        {
            return ShiftOccurrenceChangeFailure.InvalidWindow;
        }

        ShiftOccurrenceWindow before = current.Window;
        bool valid = kind switch
        {
            ShiftOccurrenceChangeKind.Close => proposed == before,
            ShiftOccurrenceChangeKind.Move => proposed != before && proposed.Duration == before.Duration,
            ShiftOccurrenceChangeKind.Shorten => proposed.Date == before.Date
                && proposed.Duration < before.Duration
                && proposed.LocalStart >= before.LocalStart
                && proposed.LocalEnd <= before.LocalEnd,
            ShiftOccurrenceChangeKind.Extend => proposed.Date == before.Date
                && proposed.Duration > before.Duration
                && proposed.LocalStart <= before.LocalStart
                && proposed.LocalEnd >= before.LocalEnd,
            _ => false
        };
        if (!valid)
        {
            return ShiftOccurrenceChangeFailure.InvalidChange;
        }

        if (bookedDuration > TimeSpan.Zero &&
            (kind is ShiftOccurrenceChangeKind.Close or ShiftOccurrenceChangeKind.Move
                || proposed.LocalStart != before.LocalStart
                || bookedDuration > proposed.Duration))
        {
            return ShiftOccurrenceChangeFailure.BookingConflict;
        }

        return null;
    }
}
