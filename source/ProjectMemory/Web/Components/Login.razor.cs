namespace ProjectMemory.Web.Components;

using Microsoft.AspNetCore.Components;

/// <summary>
/// Renders the administration sign-in form without starting an interactive circuit.
/// </summary>
public partial class Login
{
    #region Static Fields

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the name of the hidden antiforgery form field.
    /// </summary>
    [Parameter]
    public string AntiforgeryFieldName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the request token issued for this sign-in form.
    /// </summary>
    [Parameter]
    public string AntiforgeryToken { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether a previous sign-in attempt failed.
    /// </summary>
    [Parameter]
    public bool SignInFailed { get; set; }

    /// <summary>
    /// Gets or sets whether the effective browser request uses HTTPS.
    /// </summary>
    [Parameter]
    public bool IsHttps { get; set; }

    #endregion

    #region Public Methods

    #endregion

    #region Private Methods

    #endregion
}
