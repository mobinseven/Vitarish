using Vitarish.Appointments.Domain.Models;

namespace Vitarish.Appointments.Domain.Entities;

public sealed class ShiftOccurrenceOverride : Entity
{
    public Guid ShiftId { get; init; }
    public DateOnly OriginalDate { get; init; }
    public DateOnly EffectiveDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public bool IsClosed { get; set; }
    public Guid Revision { get; set; }

    public ShiftOccurrence ToOccurrence() =>
        new(new(ShiftId, OriginalDate), new(EffectiveDate, StartTime, EndTime), IsClosed);
}
