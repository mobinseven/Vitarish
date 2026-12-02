namespace Vitarish.Appointments.Domain.Models;

/// <summary>Stable identity of a recurring shift occurrence within its authorized practice.</summary>
public readonly record struct ShiftOccurrenceKey(Guid ShiftId, DateOnly OriginalDate);

/// <summary>A shift's practice-local date and time range. An end before the start is on the following day.</summary>
public readonly record struct ShiftOccurrenceWindow(DateOnly Date, TimeOnly StartTime, TimeOnly EndTime)
{
    public TimeSpan Duration
    {
        get
        {
            TimeSpan duration = EndTime.ToTimeSpan() - StartTime.ToTimeSpan();
            return duration <= TimeSpan.Zero ? duration + TimeSpan.FromDays(1) : duration;
        }
    }

    public DateTime LocalStart => Date.ToDateTime(StartTime);
    public DateTime LocalEnd => LocalStart.Add(Duration);
}

public readonly record struct ShiftOccurrence(
    ShiftOccurrenceKey Key,
    ShiftOccurrenceWindow Window,
    bool IsClosed);
