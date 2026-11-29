namespace ProjectMemory.Web.Components;

using Microsoft.AspNetCore.Components;
using ProjectMemory.Routing;
using System.Collections.Generic;

/// <summary>
/// Renders a paged project selector without owning the committed project selection.
/// </summary>
public partial class ProjectPicker
{
    #region Static Fields

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    /// <summary>
    /// Gets or sets the current page of project inventory.
    /// </summary>
    [Parameter, EditorRequired]
    public IReadOnlyList<ProjectAdministrationState> Projects { get; set; } = [];

    /// <summary>
    /// Gets or sets the successfully selected project.
    /// </summary>
    [Parameter]
    public ProjectAdministrationState? Selected { get; set; }

    /// <summary>
    /// Gets or sets the zero-based inventory page offset.
    /// </summary>
    [Parameter]
    public int Offset { get; set; }

    /// <summary>
    /// Gets or sets whether project navigation is temporarily unavailable.
    /// </summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>
    /// Gets or sets the callback for opening a project.
    /// </summary>
    [Parameter, EditorRequired]
    public EventCallback<ProjectAdministrationState> OnSelect { get; set; }

    /// <summary>
    /// Gets or sets the callback for loading the previous project page.
    /// </summary>
    [Parameter, EditorRequired]
    public EventCallback OnPrevious { get; set; }

    /// <summary>
    /// Gets or sets the callback for loading the next project page.
    /// </summary>
    [Parameter, EditorRequired]
    public EventCallback OnNext { get; set; }

    #endregion

    #region Public Methods

    #endregion

    #region Private Methods

    #endregion
}
