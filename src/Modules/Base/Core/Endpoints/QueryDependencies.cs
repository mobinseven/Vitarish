namespace Vitarish.Modules.Base.Core.Endpoints;

/// <summary>Cache dependencies for an HTTP read. These names grant no subscription or resource access.</summary>
public sealed class QueryDependencies
{
    public const string ExtensionName = "x-vitarish-reads";
    public IReadOnlyList<string> Resources { get; }

    public QueryDependencies(params string[] resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        if (resources.Length == 0 || resources.Any(string.IsNullOrWhiteSpace) ||
            resources.Distinct(StringComparer.Ordinal).Count() != resources.Length)
            throw new ArgumentException("Query dependencies must be nonempty and unique.", nameof(resources));

        Resources = Array.AsReadOnly(resources.ToArray());
    }
}
