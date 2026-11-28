namespace ProjectMemory.Search;

using System.Text.Json.Serialization;

/// <summary>
/// Selects the supported ripgrep regular expression engine.
/// </summary>
internal enum SearchEngine
{
    /// <summary>
    /// Use the default regular expression engine.
    /// </summary>
    [JsonStringEnumMemberName("default")]
    Default,

    /// <summary>
    /// Use PCRE2 for supported advanced regular expressions.
    /// </summary>
    [JsonStringEnumMemberName("pcre2")]
    Pcre2
}
