namespace Vitarish.Appointments.Application;

/// <summary>Apply after tenant authorization, using only the current server request's identity.</summary>
public readonly struct ReservationReadScope(string? tenantId, string? userId, bool elevated)
{
    public bool IsBound => !string.IsNullOrWhiteSpace(tenantId) && !string.IsNullOrWhiteSpace(userId);

    public bool Includes(ReservationReadDto reservation) =>
        IsBound && (elevated || string.Equals(reservation.ReservingPartyId, userId, StringComparison.Ordinal));

    public ReservationDescriptorDto? Restrict(ReservationDescriptorDto requested)
    {
        if (!IsBound)
            return null;

        return elevated ? requested : requested with { ReservingPartyId = userId };
    }
}
