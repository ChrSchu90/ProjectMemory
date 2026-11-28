namespace ProjectMemory.Tools;

using System.Text.Json.Serialization;

/// <summary>
/// Defines the units used to report exceeded server-side budgets.
/// </summary>
internal enum ErrorUnit
{
    /// <summary>
    /// Directory entries.
    /// </summary>
    [JsonStringEnumMemberName("entries")]
    Entries,

    /// <summary>
    /// Milliseconds.
    /// </summary>
    [JsonStringEnumMemberName("milliseconds")]
    Milliseconds,

    /// <summary>
    /// Bytes.
    /// </summary>
    [JsonStringEnumMemberName("bytes")]
    Bytes,

    /// <summary>
    /// Search output records.
    /// </summary>
    [JsonStringEnumMemberName("records")]
    Records,

    /// <summary>
    /// Submatches.
    /// </summary>
    [JsonStringEnumMemberName("submatches")]
    Submatches,

    /// <summary>
    /// Lines of context.
    /// </summary>
    [JsonStringEnumMemberName("lines")]
    Lines
}
