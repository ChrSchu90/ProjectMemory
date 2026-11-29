namespace ProjectMemory.Routing;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Provides persistent routing state for memory projects.
/// </summary>
public interface IProjectRegistry
{
    #region Events

    #endregion

    #region Properties

    #endregion

    #region Methods

    /// <summary>
    /// Finds the project route associated with a context.
    /// </summary>
    /// <param name="contextId">The context identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The persisted route, or <see langword="null"/> when no binding exists.</returns>
    Task<ProjectRoute?> FindRouteAsync(ContextId contextId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds a registered project by its immutable server-owned identifier.
    /// </summary>
    /// <param name="memoryProjectId">The immutable server-owned project identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The registered project routing, or <see langword="null"/> when no routing exists.</returns>
    Task<ProjectRouting?> FindByMemoryProjectIdAsync(Guid memoryProjectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a registered project routing and its initial active binding atomically.
    /// </summary>
    /// <param name="memoryProjectId">The immutable server-owned project identifier.</param>
    /// <param name="memoryProjectName">The human-readable project name.</param>
    /// <param name="status">The initial routing status.</param>
    /// <param name="contextId">The exact initial context to bind.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The created project routing or a duplicate-name or binding conflict.</returns>
    Task<RegistryChange<ProjectRouting>> CreateAsync(Guid memoryProjectId, string memoryProjectName, ProjectStatus status, ContextId contextId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds the registered binding for an exact technical context identifier.
    /// </summary>
    /// <param name="contextId">The exact context identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The registered binding, or <see langword="null"/> when no binding exists.</returns>
    Task<ContextBinding?> FindBindingAsync(ContextId contextId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes an exact active binding atomically without removing the last active binding.
    /// </summary>
    /// <param name="contextId">The exact technical context identifier.</param>
    /// <param name="projectId">The expected immutable binding owner.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The removed binding or a structured registry error.</returns>
    Task<RegistryChange<ContextBinding>> UnbindAsync(ContextId contextId, Guid projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists a stable bounded page of projects.
    /// </summary>
    /// <param name="offset">The number of projects to skip in the stable name and identifier ordering.</param>
    /// <param name="limit">The maximum number of projects to return; must be positive.</param>
    /// <param name="cancellationToken">The token used to cancel the database query.</param>
    /// <returns>A task containing the requested page of active and archived projects.</returns>
    Task<IReadOnlyList<ProjectRouting>> ListProjectsPageAsync(int offset, int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists a stable bounded page of bindings, optionally limited to one explicit project.
    /// </summary>
    /// <param name="projectId">The project to filter by, or <see langword="null"/> to include every project.</param>
    /// <param name="offset">The number of bindings to skip in the stable type, exact name and row identifier ordering.</param>
    /// <param name="limit">The maximum number of bindings to return; must be positive.</param>
    /// <param name="cancellationToken">The token used to cancel the database query.</param>
    /// <returns>A task containing the requested exact bindings, including preserved inactive bindings.</returns>
    Task<IReadOnlyList<ContextBinding>> ListBindingsPageAsync(Guid? projectId, int offset, int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically checks project availability and creates or confirms an exact active binding.
    /// </summary>
    /// <param name="contextId">The validated, case-sensitive context key to bind or confirm.</param>
    /// <param name="projectId">The immutable identifier of the active or archived target project.</param>
    /// <param name="cancellationToken">The token used to cancel the transactional operation.</param>
    /// <returns>A task containing the binding snapshot and change flag, or a missing-project, deletion-blocked or binding-conflict error.</returns>
    Task<RegistryChange<ContextBinding>> BindAsync(ContextId contextId, Guid projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically sets project status while preserving IDs and bindings.
    /// </summary>
    /// <param name="projectId">The immutable identifier of the project to archive or reactivate.</param>
    /// <param name="status">The requested active or archived project status.</param>
    /// <param name="cancellationToken">The token used to cancel the transactional operation.</param>
    /// <returns>A task containing the project snapshot and change flag, or a missing-project error.</returns>
    Task<RegistryChange<ProjectRouting>> SetProjectStatusAsync(Guid projectId, ProjectStatus status, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically sets the exact project display name without changing its identity, status or bindings.
    /// </summary>
    /// <param name="projectId">The immutable identifier of the project to rename.</param>
    /// <param name="name">The validated new display name.</param>
    /// <param name="cancellationToken">The token used to cancel the transactional operation.</param>
    /// <returns>A task containing the project snapshot and change flag, or a missing, blocked or duplicate-name error.</returns>
    Task<RegistryChange<ProjectRouting>> SetProjectNameAsync(Guid projectId, string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the full lifecycle state of one explicitly selected project.
    /// </summary>
    /// <param name="projectId">The immutable project UUID.</param>
    /// <param name="cancellationToken">Cancellation of the query.</param>
    /// <returns>The administrative state, or null if the project no longer exists.</returns>
    Task<ProjectAdministrationState?> FindAdministrationStateAsync(Guid projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists project inventory with pending deletion distinguished from archive.
    /// </summary>
    /// <param name="offset">Number of projects to skip.</param>
    /// <param name="limit">Maximum number to return.</param>
    /// <param name="cancellationToken">Cancellation of the query.</param>
    /// <returns>A bounded page of project snapshots.</returns>
    Task<IReadOnlyList<ProjectAdministrationState>> ListAdministrationStatesAsync(int offset, int limit, CancellationToken cancellationToken = default);

    #endregion
}
