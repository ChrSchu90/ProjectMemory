namespace ProjectMemory.Tools;

using System;
using System.Collections.Frozen;
using System.ComponentModel;
using System.Reflection;

/// <summary>
/// Carries a stable error code and a safe explanation without infrastructure details.
/// </summary>
/// <param name="Code">The versioned application error code.</param>
/// <param name="Message">The client-facing explanation.</param>
/// <param name="Details">Safe structured budget diagnostics, or null if not applicable.</param>
internal sealed record AdministrationError(ErrorCode Code, string Message, ErrorDetails? Details)
{
    #region Static Fields

    private static readonly FrozenDictionary<ErrorCode, string> Messages = Enum.GetValues<ErrorCode>()
        .ToFrozenDictionary(code => code, GetDescription);

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Creates an error using the fixed message declared by its error code.
    /// </summary>
    /// <param name="code">The defined application error code.</param>
    /// <param name="details">Safe structured budget diagnostics, or null if not applicable.</param>
    /// <returns>The error with its declared message and optional diagnostics.</returns>
    internal static AdministrationError Create(ErrorCode code, ErrorDetails? details = null)
    {
        if (!Messages.TryGetValue(code, out var message))
            throw new ArgumentOutOfRangeException(nameof(code), code, null);

        return new(code, message, details);
    }

    #endregion

    #region Private Methods

    private static string GetDescription(ErrorCode code)
    {
        var description = typeof(ErrorCode).GetField(code.ToString())?.GetCustomAttribute<DescriptionAttribute>()?.Description;
        if (string.IsNullOrWhiteSpace(description))
            throw new InvalidOperationException($"Error code {code} has no description.");

        return description;
    }

    #endregion
}
