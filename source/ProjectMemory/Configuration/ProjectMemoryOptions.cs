namespace ProjectMemory.Configuration;

using System.Diagnostics;
using Serilog.Events;

/// <summary>
/// Contains the server configuration.
/// </summary>
[DebuggerDisplay("ProjectMemoryOptions")]
public sealed class ProjectMemoryOptions
{
    #region Static Fields

    /// <summary>
    /// Gets the configuration section name.
    /// </summary>
    public const string SectionName = "ProjectMemory";

    /// <summary>
    /// Gets the default minimum Serilog event level.
    /// </summary>
    public const string DefaultLogLevel = nameof(LogEventLevel.Warning);

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    /// <summary>
    /// Gets or initializes the minimum Serilog event level.
    /// </summary>
    public string LogLevel { get; init; } = DefaultLogLevel;

    /// <summary>
    /// The directory where the server will store its data, including the SQLite database.
    /// </summary>
    public string DataDirectory { get; init; } = null!;

    /// <summary>
    /// Gets the optional shared MCP bearer token; absent or empty disables token checks.
    /// </summary>
    public string? BearerToken { get; init; }

    /// <summary>
    /// Gets the HTTP base URL of the MCP listener.
    /// </summary>
    public string McpUrl { get; init; } = "http://127.0.0.1:8000";

    /// <summary>
    /// Gets whether the private administration interface is enabled.
    /// </summary>
    public bool EnableWebInterface { get; init; }

    /// <summary>
    /// Gets the HTTP base URL of the separate administration listener.
    /// </summary>
    public string WebInterfaceUrl { get; init; } = "http://127.0.0.1:8080";

    /// <summary>
    /// Gets the server-only administration password.
    /// </summary>
    public string? AdminPassword { get; init; }

    #endregion

    #region Public Methods

    #endregion

    #region Private Methods

    #endregion
}
