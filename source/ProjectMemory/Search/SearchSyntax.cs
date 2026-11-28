namespace ProjectMemory.Search;

using System.Text.Json.Serialization;

/// <summary>
/// Defines how the query and alternative patterns are interpreted.
/// </summary>
internal enum SearchSyntax
{
    /// <summary>
    /// Match literal text without interpreting regex metacharacters.
    /// </summary>
    [JsonStringEnumMemberName("literal")]
    Literal,

    /// <summary>
    /// Interpret patterns as regular expressions.
    /// </summary>
    [JsonStringEnumMemberName("regex")]
    Regex
}
