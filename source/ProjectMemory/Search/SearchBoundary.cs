namespace ProjectMemory.Search;

using System.Text.Json.Serialization;

/// <summary>
/// Defines the required boundary around a search match.
/// </summary>
internal enum SearchBoundary
{
    /// <summary>
    /// Do not restrict the match boundary.
    /// </summary>
    [JsonStringEnumMemberName("any")]
    Any,

    /// <summary>
    /// Require word boundaries.
    /// </summary>
    [JsonStringEnumMemberName("word")]
    Word,

    /// <summary>
    /// Require a whole-line match.
    /// </summary>
    [JsonStringEnumMemberName("line")]
    Line
}
