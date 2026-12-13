namespace Vitarish.Appointments.Infrastructure.Data;

/// <summary>Internal routing reference. Delivery must independently authorize the current reservation.</summary>
internal sealed class ReservationChange
{
    public Guid Id { get; init; }
    public required string TenantId { get; init; }
    public Guid ReservationId { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime AvailableAt { get; set; }
    public Guid? LeaseId { get; set; }
    public int Attempts { get; set; }
}
