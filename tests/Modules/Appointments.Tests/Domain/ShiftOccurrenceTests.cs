using Vitarish.Appointments.Domain.Entities;
using Vitarish.Appointments.Domain.Models;
using Vitarish.Appointments.Domain.Rules;
using Vitarish.Appointments.Domain.Services;

namespace Vitarish.Appointments.Tests.Domain;

public class ShiftOccurrenceTests
{
    private static readonly DateOnly OriginalDate = new(2026, 12, 7);
    private static readonly TimeOnly Start = new(9, 0);
    private static readonly TimeOnly End = new(12, 0);

    [Fact]
    public void A_moved_occurrence_keeps_its_original_identity_and_does_not_change_its_sibling()
    {
        Shift shift = new() { Id = Guid.NewGuid(), DayOfWeek = OriginalDate.DayOfWeek, StartTime = Start, EndTime = End };
        DateOnly movedDate = OriginalDate.AddDays(2);
        DateOnly siblingDate = OriginalDate.AddDays(7);
        ShiftOccurrence moved = new(new(shift.Id, OriginalDate), new(movedDate, Start, End), IsClosed: false);

        ShiftOccurrence[] range = [.. ShiftOccurrenceSchedule.Between(shift, OriginalDate, siblingDate, [moved])];

        Assert.Equal(2, range.Length);
        Assert.Equal(moved, range[0]);
        Assert.Equal(new ShiftOccurrence(new(shift.Id, siblingDate), new(siblingDate, Start, End), IsClosed: false), range[1]);
        Assert.Null(ShiftOccurrenceSchedule.OnDate(shift, OriginalDate, [moved]));
        Assert.Equal(moved, ShiftOccurrenceSchedule.OnDate(shift, movedDate, [moved]));
        Assert.Equal(range[1], ShiftOccurrenceSchedule.OnDate(shift, siblingDate, [moved]));
    }

    [Theory]
    [InlineData(ShiftOccurrenceChangeKind.Close, 0, 9, 12)]
    [InlineData(ShiftOccurrenceChangeKind.Move, 2, 9, 12)]
    [InlineData(ShiftOccurrenceChangeKind.Shorten, 0, 9, 11)]
    [InlineData(ShiftOccurrenceChangeKind.Extend, 0, 9, 13)]
    public void An_unbooked_occurrence_can_be_changed(
        ShiftOccurrenceChangeKind kind, int dateOffset, int startHour, int endHour)
    {
        ShiftOccurrence occurrence = new(new(Guid.NewGuid(), OriginalDate), new(OriginalDate, Start, End), IsClosed: false);
        ShiftOccurrenceWindow proposed = new(OriginalDate.AddDays(dateOffset), new(startHour, 0), new(endHour, 0));

        Assert.Null(ShiftOccurrenceChangeRules.Validate(occurrence, kind, proposed, TimeSpan.Zero));
    }

    [Theory]
    [InlineData(ShiftOccurrenceChangeKind.Close, 0, 9, 12, 1, ShiftOccurrenceChangeFailure.BookingConflict)]
    [InlineData(ShiftOccurrenceChangeKind.Move, 2, 9, 12, 1, ShiftOccurrenceChangeFailure.BookingConflict)]
    [InlineData(ShiftOccurrenceChangeKind.Shorten, 0, 9, 10, 2, ShiftOccurrenceChangeFailure.BookingConflict)]
    [InlineData(ShiftOccurrenceChangeKind.Extend, 0, 8, 12, 1, ShiftOccurrenceChangeFailure.BookingConflict)]
    [InlineData(ShiftOccurrenceChangeKind.Shorten, 0, 9, 11, 2, null)]
    [InlineData(ShiftOccurrenceChangeKind.Extend, 0, 9, 13, 3, null)]
    public void A_change_preserves_the_booked_queue_start_and_duration(
        ShiftOccurrenceChangeKind kind, int dateOffset, int startHour, int endHour, int bookedHours,
        ShiftOccurrenceChangeFailure? failure)
    {
        ShiftOccurrence occurrence = new(new(Guid.NewGuid(), OriginalDate), new(OriginalDate, Start, End), IsClosed: false);
        ShiftOccurrenceWindow proposed = new(OriginalDate.AddDays(dateOffset), new(startHour, 0), new(endHour, 0));

        Assert.Equal(failure, ShiftOccurrenceChangeRules.Validate(occurrence, kind, proposed, TimeSpan.FromHours(bookedHours)));
    }
}
