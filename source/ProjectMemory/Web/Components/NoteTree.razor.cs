namespace ProjectMemory.Web.Components;

using Microsoft.AspNetCore.Components;
using System.Collections.Generic;

/// <summary>
/// Renders the recursive items of the project note tree without owning the editor selection.
/// </summary>
public partial class NoteTree
{
    #region Static Fields

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the nodes at this level.
    /// </summary>
    [Parameter, EditorRequired]
    public IReadOnlyList<NoteTreeNode> Nodes { get; set; } = [];

    /// <summary>
    /// Gets or sets the currently loaded exact path.
    /// </summary>
    [Parameter]
    public string? SelectedPath { get; set; }

    /// <summary>
    /// Gets or sets whether navigation is temporarily unavailable.
    /// </summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>
    /// Gets or sets the callback for opening a note.
    /// </summary>
    [Parameter, EditorRequired]
    public EventCallback<string> OnOpen { get; set; }

    #endregion

    #region Public Methods

    #endregion

    #region Private Methods

    #endregion
}
