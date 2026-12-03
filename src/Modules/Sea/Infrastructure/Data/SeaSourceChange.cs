namespace Vitarish.Sea.Infrastructure.Data;

/// <summary>Durable invalidation intent written atomically with a Sea source change.</summary>
internal sealed class SeaSourceChange
{
    public long Sequence { get; private set; }
    public required string TenantId { get; init; }
    public required SeaSourceKind SourceKind { get; init; }
    public required Guid SourceId { get; init; }
    public required bool Removed { get; init; }
}
