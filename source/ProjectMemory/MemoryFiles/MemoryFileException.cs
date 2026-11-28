namespace ProjectMemory.MemoryFiles;

using System.IO;
using ProjectMemory.Tools;

/// <summary>
/// Carries a fixed contract error for a refused filesystem operation.
/// </summary>
/// <param name="code">The safe, stable contract error code.</param>
/// <param name="details">Safe structured budget diagnostics, or null if not applicable.</param>
internal sealed class MemoryFileException(string code, ErrorDetails? details = null) : IOException(code)
{
    #region Static Fields

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    /// <summary>
    /// Gets the contract error code.
    /// </summary>
    internal string Code => Message;

    /// <summary>
    /// Gets the optional safe budget diagnostics.
    /// </summary>
    internal ErrorDetails? Details { get; } = details;

    #endregion

    #region Public Methods

    #endregion

    #region Private Methods

    #endregion
}
