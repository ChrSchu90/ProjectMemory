namespace ProjectMemory.Search;

using System.Text.Json.Serialization;

/// <summary>
/// Defines the case handling for search patterns.
/// </summary>
internal enum SearchCase
{
    /// <summary>
    /// Match without regard to case.
    /// </summary>
    [JsonStringEnumMemberName("ignore")]
    Ignore,

    /// <summary>
    /// Match case-sensitive text.
    /// </summary>
    [JsonStringEnumMemberName("sensitive")]
    Sensitive,

    /// <summary>
    /// Use ripgrep smart case handling.
    /// </summary>
    [JsonStringEnumMemberName("smart")]
    Smart
}
