namespace Vitarish.Search.Domain.Models;

/// <summary>Logical index names address one managed index. Restricted names are reserved for dedicated use cases.</summary>
public static class SearchIndexName
{
    public const string RestrictedPrefix = "restricted.";

    public static bool IsSingleIndex(string name) =>
        name.Length > 0 && name is not ("." or "..") && name[0] is not ('-' or '_') &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_');

    public static bool IsRestricted(string name) =>
        IsSingleIndex(name) && name.StartsWith(RestrictedPrefix, StringComparison.OrdinalIgnoreCase);

    public static bool IsGeneric(string name) =>
        IsSingleIndex(name) &&
        !name.StartsWith(RestrictedPrefix, StringComparison.OrdinalIgnoreCase);
}
