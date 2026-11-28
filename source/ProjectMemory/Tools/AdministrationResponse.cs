namespace ProjectMemory.Tools;

/// <summary>
/// Defines the versioned administration result shared by JSON and MCP text content.
/// </summary>
/// <typeparam name="TData">The operation-specific data contract serialized on success.</typeparam>
/// <param name="ContractVersion">The response contract version supplied by the response factories.</param>
/// <param name="Ok">Whether the operation succeeded.</param>
/// <param name="Data">The successful operation's payload.</param>
/// <param name="Error">An expected failure, or null on success.</param>
internal sealed record AdministrationResponse<TData>(string ContractVersion, bool Ok, TData? Data, AdministrationError? Error) where TData : class
{
    #region Static Fields

    /// <summary>The version shared by every MCP response and its published output schema.</summary>
    internal const string CurrentContractVersion = "1.0";

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Creates a successful structured response.
    /// </summary>
    /// <param name="data">The operation-specific payload to include in the response.</param>
    /// <returns>A successful response containing the supplied payload and no error.</returns>
    public static AdministrationResponse<TData> Success(TData data) => new(CurrentContractVersion, true, data, null);

    /// <summary>
    /// Creates an unsuccessful response with a safe fixed message.
    /// </summary>
    /// <param name="code">The stable administration error code used to select a safe message.</param>
    /// <param name="details">Safe structured budget diagnostics, or null if not applicable.</param>
    /// <returns>An unsuccessful response containing the error code, message and optional details, with no data payload.</returns>
    public static AdministrationResponse<TData> Failure(ErrorCode code, ErrorDetails? details = null) => new(CurrentContractVersion, false, null, AdministrationError.Create(code, details));

    #endregion

    #region Private Methods

    #endregion
}
