namespace Vitarish.Appointments.Domain.Entities;

/// <summary>Durable outcome written with the occurrence override in the same transaction.</summary>
public sealed class ShiftOccurrenceChangeReceipt : Entity
{
    public Guid ShiftId { get; init; }
    public DateOnly OriginalDate { get; init; }
    public Guid ConversationId { get; init; }
    public required string ActorId { get; init; }
}
