namespace Vitarish.Parties.Application.Abstractions;

/// <summary>Private approval configuration on the tenant record, separate from its public metadata.</summary>
public interface ITenantApprovalDocument
{
    Task<string?> ReadAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>Replaces the document only when the expected version still matches.</summary>
    Task<bool> TryReplaceAsync(Guid tenantId, string? expectedJson, string json, CancellationToken cancellationToken);
}
