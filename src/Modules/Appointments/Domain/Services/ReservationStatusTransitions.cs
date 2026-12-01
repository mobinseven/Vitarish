using Vitarish.Appointments.Domain.Enums;

namespace Vitarish.Appointments.Domain.Services;

public static class ReservationStatusTransitions
{
    private static readonly Dictionary<ReservationStatus, ReservationStatus[]> Transitions = new()
    {
        [ReservationStatus.Pending] = [ReservationStatus.Confirmed, ReservationStatus.Cancelled, ReservationStatus.Rejected, ReservationStatus.Expired, ReservationStatus.Waitlisted],
        [ReservationStatus.Confirmed] = [ReservationStatus.Cancelled, ReservationStatus.Present],
        [ReservationStatus.Waitlisted] = [ReservationStatus.Pending, ReservationStatus.Cancelled],
        [ReservationStatus.Present] = [ReservationStatus.Completed],
        [ReservationStatus.Cancelled] = [],
        [ReservationStatus.Rejected] = [],
        [ReservationStatus.Expired] = [],
        [ReservationStatus.Completed] = []
    };

    public static bool Allows(ReservationStatus current, ReservationStatus next) =>
        Transitions.TryGetValue(current, out ReservationStatus[]? allowed) && allowed.Contains(next);
}
