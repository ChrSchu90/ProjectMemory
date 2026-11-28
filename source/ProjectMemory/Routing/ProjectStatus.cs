namespace ProjectMemory.Routing;

using System.Text.Json.Serialization;

/// <summary>
/// Defines the lifecycle of a registered project independently of legacy binding state.
/// </summary>
public enum ProjectStatus
{
    /// <summary>
    /// The project can be resolved and accept new bindings.
    /// </summary>
    [JsonStringEnumMemberName("active")]
    Active,

    /// <summary>
    /// The project and bindings are preserved but ordinary access is blocked.
    /// </summary>
    [JsonStringEnumMemberName("archived")]
    Archived
}
