namespace ProjectMemory.Web.Components;

using Microsoft.AspNetCore.Components;

/// <summary>
/// Renders an exact context binding and its available actions.
/// </summary>
public partial class BindingRow
{
    #region Static Fields

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the exact context identifier.
    /// </summary>
    [Parameter, EditorRequired]
    public string ContextId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether the binding is active.
    /// </summary>
    [Parameter]
    public bool Active { get; set; }

    /// <summary>
    /// Gets or sets whether binding actions are temporarily unavailable.
    /// </summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>
    /// Gets or sets whether the binding can be removed.
    /// </summary>
    [Parameter]
    public bool CanRemove { get; set; }

    /// <summary>
    /// Gets or sets the callback for copying the context identifier.
    /// </summary>
    [Parameter, EditorRequired]
    public EventCallback OnCopy { get; set; }

    /// <summary>
    /// Gets or sets the callback for requesting binding removal.
    /// </summary>
    [Parameter, EditorRequired]
    public EventCallback OnRemove { get; set; }

    #endregion

    #region Public Methods

    #endregion

    #region Private Methods

    #endregion
}
