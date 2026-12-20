namespace Vitarish.Appointments.Domain.Services;

public static class ReservationBookingStatus
{
    /// <summary>Status values for booked reservations. Temporary holds must also be excluded.</summary>
    public static IReadOnlyList<ReservationStatus> Booked { get; } = Array.AsReadOnly(
        new[] { ReservationStatus.Pending, ReservationStatus.Confirmed, ReservationStatus.Present, ReservationStatus.Completed });
}
