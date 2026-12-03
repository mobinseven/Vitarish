namespace Vitarish.Search.Domain.Models;

/// <summary>
/// Declares who may read the documents of a registered search index.
/// </summary>
public enum SearchIndexReadAccess
{
    /// <summary>
    /// Every hit must pass the owning module's object-level read decision through its
    /// registered search hit authorizer. Without exactly one authorizer, no hit is returned.
    /// </summary>
    OwnerAuthorized = 0,

    /// <summary>
    /// Every member of the tenant may read every document in the index; tenant filtering suffices.
    /// </summary>
    TenantMembers = 1
}
