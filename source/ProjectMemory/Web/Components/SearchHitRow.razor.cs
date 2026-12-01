namespace ProjectMemory.Web.Components;

using Microsoft.AspNetCore.Components;
using System.Collections.Generic;

/// <summary>
/// Renders one saved-note search hit without owning navigation or search state.
/// </summary>
public partial class SearchHitRow
{
    #region Static Fields

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the one-based source line number.
    /// </summary>
    [Parameter, EditorRequired]
    public int Line { get; set; }

    /// <summary>
    /// Gets or sets the encoded text fragments and match indicators.
    /// </summary>
    [Parameter, EditorRequired]
    public IEnumerable<(string Text, bool IsMatch)> Parts { get; set; } = [];

    /// <summary>
    /// Gets or sets whether the excerpt was shortened.
    /// </summary>
    [Parameter]
    public bool Truncated { get; set; }

    /// <summary>
    /// Gets or sets whether navigation is temporarily unavailable.
    /// </summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>
    /// Gets or sets the callback for opening the matching note and line.
    /// </summary>
    [Parameter, EditorRequired]
    public EventCallback OnOpen { get; set; }

    #endregion

    #region Public Methods

    #endregion

    #region Private Methods

    #endregion
}
