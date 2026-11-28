namespace ProjectMemory.Search;

using System.Text.Json.Serialization;

/// <summary>
/// Defines the projection of a search result page.
/// </summary>
internal enum SearchView
{
    /// <summary>
    /// Return matching records and requested context lines.
    /// </summary>
    [JsonStringEnumMemberName("lines")]
    Lines,

    /// <summary>
    /// Return paths with retained matches.
    /// </summary>
    [JsonStringEnumMemberName("files")]
    Files,

    /// <summary>
    /// Return match record and occurrence counts per file.
    /// </summary>
    [JsonStringEnumMemberName("counts")]
    Counts
}
