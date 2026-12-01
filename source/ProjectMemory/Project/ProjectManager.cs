namespace ProjectMemory.Project;

using ProjectMemory.Routing;
using ProjectMemory.Tools;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Owns context-scoped project administration and fail-closed routing without implicit binding or project fallback.
/// </summary>
/// <param name="registry">The SQLite registry boundary.</param>
/// <param name="locks">Coordinates project administration with memory operations.</param>
internal sealed class ProjectManager(IProjectRegistry registry, ProjectLocks locks)
{
    #region Static Fields

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Creates an active project and its initial active context binding atomically.
    /// </summary>
    /// <param name="context">The exact initial context ID.</param>
    /// <param name="name">The human-readable display name.</param>
    /// <param name="cancellationToken">The token used to cancel project creation.</param>
    /// <returns>The new project and its binding, or a structured error.</returns>
    public async Task<AdministrationResponse<ProjectContextResult>> CreateProjectAsync(string? context, string? name, CancellationToken cancellationToken = default)
    {
        if (!ContextId.TryParse(context, out var contextId))
            return AdministrationResponse<ProjectContextResult>.Failure(ErrorCode.InvalidContext);
        if (!ValidProjectName(name))
            return AdministrationResponse<ProjectContextResult>.Failure(ErrorCode.InvalidArgument);

        var result = await registry.CreateAsync(Guid.NewGuid(), name!, ProjectStatus.Active, contextId, cancellationToken).ConfigureAwait(false);
        if (result.Error is { } error)
            return Failure<ProjectContextResult>(error);
        var project = result.Value!;
        return AdministrationResponse<ProjectContextResult>.Success(new ProjectContextResult(contextId.ToString(), project.MemoryProjectId, project.MemoryProjectName, project.Status, [new ProjectBindingDetails(contextId.ToString(), true)]));
    }

    /// <summary>
    /// Renames the resolved active or archived project, retaining its identity and bindings.
    /// </summary>
    /// <param name="context">An exact active context binding of the project.</param>
    /// <param name="expectedProjectId">The previously observed project UUID.</param>
    /// <param name="name">The validated new display name.</param>
    /// <param name="cancellationToken">Cancellation during admission and the registry transaction.</param>
    /// <returns>The resulting project snapshot and change flag, or a structured error.</returns>
    public Task<AdministrationResponse<ProjectChangeResult>> RenameProjectAsync(string? context, string? expectedProjectId, string? name, CancellationToken cancellationToken = default)
    {
        if (!ValidProjectName(name))
            return Task.FromResult(AdministrationResponse<ProjectChangeResult>.Failure(ErrorCode.InvalidArgument));
        return ChangeProjectAsync(context, expectedProjectId, id => registry.SetProjectNameAsync(id, name!, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Archives or reactivates the resolved project without changing its identity or bindings.
    /// </summary>
    /// <param name="context">An exact active context binding of the project.</param>
    /// <param name="expectedProjectId">The previously observed project UUID.</param>
    /// <param name="status">The requested lifecycle status.</param>
    /// <param name="cancellationToken">Cancellation during admission and the registry transaction.</param>
    /// <returns>The resulting project snapshot and change flag, or a structured error.</returns>
    public Task<AdministrationResponse<ProjectChangeResult>> SetProjectStatusAsync(string? context, string? expectedProjectId, ProjectStatus status, CancellationToken cancellationToken = default)
    {
        return ChangeProjectAsync(context, expectedProjectId, id => registry.SetProjectStatusAsync(id, status, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Adds or confirms an exact binding to the resolved project without retargeting any other project.
    /// </summary>
    /// <param name="context">An existing active context binding of the project.</param>
    /// <param name="expectedProjectId">The previously observed project UUID.</param>
    /// <param name="newContext">The exact additional context ID.</param>
    /// <param name="cancellationToken">Cancellation during admission and the binding transaction.</param>
    /// <returns>The resulting project snapshot and change flag, or a structured error.</returns>
    public Task<AdministrationResponse<ProjectChangeResult>> BindAsync(string? context, string? expectedProjectId, string? newContext, CancellationToken cancellationToken = default)
    {
        if (!ContextId.TryParse(newContext, out var newContextId))
            return Task.FromResult(AdministrationResponse<ProjectChangeResult>.Failure(ErrorCode.InvalidContext));
        return RunAdministrativeWriteAsync(context, expectedProjectId, async route =>
        {
            var bindings = await ReadBindingsAsync(route.MemoryProjectId, cancellationToken).ConfigureAwait(false);
            var change = await registry.BindAsync(newContextId, route.MemoryProjectId, cancellationToken).ConfigureAwait(false);
            if (change.Error is { } error)
                return Failure<ProjectChangeResult>(error);
            if (change.Changed)
            {
                bindings = bindings.Append(new ProjectBindingDetails(newContextId.ToString(), true)).OrderBy(binding => binding.ContextId, StringComparer.Ordinal).ToArray();
            }

            return AdministrationResponse<ProjectChangeResult>.Success(new ProjectChangeResult(newContextId.ToString(), route.MemoryProjectId, route.MemoryProjectName, route.ProjectRoutingStatus, bindings, change.Changed));
        }, cancellationToken);
    }

    /// <summary>
    /// Removes the exact active binding without leaving its project without an active binding.
    /// </summary>
    /// <param name="context">The exact context binding to remove.</param>
    /// <param name="expectedProjectId">The previously observed owner UUID.</param>
    /// <param name="cancellationToken">Cancellation during admission and the removal transaction.</param>
    /// <returns>The remaining project snapshot and change flag, or a structured error.</returns>
    public Task<AdministrationResponse<ProjectChangeResult>> UnbindAsync(string? context, string? expectedProjectId, CancellationToken cancellationToken = default)
    {
        return RunAdministrativeWriteAsync(context, expectedProjectId, async route =>
        {
            var bindings = await ReadBindingsAsync(route.MemoryProjectId, cancellationToken).ConfigureAwait(false);
            // The source was validated under this project's exclusive guard.
            var contextId = ContextId.TryParse(context, out var parsed) ? parsed : throw new InvalidOperationException("Invalid validated context.");
            var change = await registry.UnbindAsync(contextId, route.MemoryProjectId, cancellationToken).ConfigureAwait(false);
            if (change.Error is { } error)
                return Failure<ProjectChangeResult>(error);
            var remaining = bindings.Where(binding => !string.Equals(binding.ContextId, context, StringComparison.Ordinal)).ToArray();
            return AdministrationResponse<ProjectChangeResult>.Success(new ProjectChangeResult(context!, route.MemoryProjectId, route.MemoryProjectName, route.ProjectRoutingStatus, remaining, change.Changed));
        }, cancellationToken);
    }

    /// <summary>
    /// Resolves an exact active binding and returns only its project's identity, status and bindings.
    /// </summary>
    /// <param name="context">The exact case-sensitive context ID.</param>
    /// <param name="cancellationToken">Cancellation during routing and shared admission.</param>
    /// <returns>The active or archived project snapshot, or a structured routing error.</returns>
    public Task<AdministrationResponse<ProjectContextResult>> ResolveAsync(string? context, CancellationToken cancellationToken = default)
    {
        return RunAdministrativeAsync(context, null, ProjectAccess.Read, false, async route =>
        {
            var bindings = await ReadBindingsAsync(route.MemoryProjectId, cancellationToken).ConfigureAwait(false);
            return AdministrationResponse<ProjectContextResult>.Success(new ProjectContextResult(context!, route.MemoryProjectId, route.MemoryProjectName, route.ProjectRoutingStatus, bindings));
        }, cancellationToken);
    }

    /// <summary>
    /// Performs the lightweight route lookup used by memory tools, without enumerating bindings.
    /// </summary>
    /// <param name="context">The exact context ID used for memory access.</param>
    /// <param name="cancellationToken">Cancellation during route lookup.</param>
    /// <returns>The active route or the existing memory routing error.</returns>
    internal async Task<AdministrationResponse<ProjectRoute>> ResolveMemoryAsync(string? context, CancellationToken cancellationToken = default)
    {
        if (!ContextId.TryParse(context, out var contextId))
            return AdministrationResponse<ProjectRoute>.Failure(ErrorCode.InvalidContext);
        var route = await registry.FindRouteAsync(contextId, cancellationToken).ConfigureAwait(false);
        if (route is null)
            return AdministrationResponse<ProjectRoute>.Failure(ErrorCode.ContextUnbound);
        if (route.ProjectRoutingStatus != ProjectStatus.Active || route.DeletionPending)
            return AdministrationResponse<ProjectRoute>.Failure(ErrorCode.ProjectArchived);
        if (route.BindingStatus != Status.Active)
            return AdministrationResponse<ProjectRoute>.Failure(ErrorCode.ContextUnbound);
        return AdministrationResponse<ProjectRoute>.Success(route);
    }

    /// <summary>
    /// Runs an administrative mutation with the exact route and expected UUID rechecked under exclusive admission.
    /// </summary>
    /// <typeparam name="T">The structured result type.</typeparam>
    /// <param name="context">The exact active context binding.</param>
    /// <param name="expectedProjectId">The previously observed project UUID.</param>
    /// <param name="operation">The mutation performed under the revalidated project guard.</param>
    /// <param name="cancellationToken">Cancellation during routing, admission and mutation.</param>
    /// <param name="allowPendingDeletion">Whether this operation is allowed to resume an existing deletion intent.</param>
    /// <returns>The mutation response or a structured routing error.</returns>
    internal Task<AdministrationResponse<T>> RunAdministrativeWriteAsync<T>(string? context, string? expectedProjectId, Func<ProjectRoute, Task<AdministrationResponse<T>>> operation, CancellationToken cancellationToken, bool allowPendingDeletion = false) where T : class
    {
        if (!ValidProjectId(expectedProjectId, out var id))
            return Task.FromResult(AdministrationResponse<T>.Failure(ErrorCode.InvalidArgument));
        return RunAdministrativeAsync(context, id, ProjectAccess.Write, allowPendingDeletion, operation, cancellationToken);
    }

    /// <summary>
    /// Validates a nonempty hyphenated project UUID without trimming.
    /// </summary>
    /// <param name="value">The supplied identifier.</param>
    /// <param name="id">The parsed identifier.</param>
    /// <returns>Whether the identifier is valid.</returns>
    internal static bool ValidProjectId(string? value, out Guid id)
    {
        return Guid.TryParseExact(value, "D", out id) && value.Length == 36 && id != Guid.Empty;
    }

    /// <summary>
    /// Lists projects for an already authenticated administrative caller.
    /// </summary>
    /// <param name="offset">Inventory offset.</param>
    /// <param name="limit">Inventory page size.</param>
    /// <param name="token">Cancellation during lookup.</param>
    /// <returns>The requested inventory snapshots.</returns>
    internal Task<IReadOnlyList<ProjectAdministrationState>> ListByIdAsync(int offset, int limit, CancellationToken token)
    {
        return registry.ListAdministrationStatesAsync(offset, limit, token);
    }

    /// <summary>
    /// Reads the inventory state of a project independently of the current page, including pending deletion.
    /// </summary>
    /// <param name="id">The immutable project UUID.</param>
    /// <param name="token">Cancellation during lookup.</param>
    /// <returns>The current snapshot, or null if the project no longer exists.</returns>
    internal Task<ProjectAdministrationState?> FindByIdAsync(Guid id, CancellationToken token)
    {
        return registry.FindAdministrationStateAsync(id, token);
    }

    /// <summary>
    /// Runs an explicitly selected administrative operation under the same admission as MCP.
    /// </summary>
    /// <typeparam name="T">Operation result type.</typeparam>
    /// <param name="id">The immutable project selector, never an authorization credential.</param>
    /// <param name="access">Shared or exclusive admission.</param>
    /// <param name="requireActive">Whether archived projects must be refused.</param>
    /// <param name="operation">The operation on the revalidated project.</param>
    /// <param name="token">Cancellation during admission and execution.</param>
    /// <param name="authorize">Optional caller-owned authorization revalidation at admission.</param>
    /// <returns>The operation response or a lifecycle error.</returns>
    internal Task<AdministrationResponse<T>> RunByIdAsync<T>(Guid id, ProjectAccess access, bool requireActive, Func<ProjectAdministrationState, Task<AdministrationResponse<T>>> operation, CancellationToken token, Action? authorize = null) where T : class
    {
        if (id == Guid.Empty)
            return Task.FromResult(AdministrationResponse<T>.Failure(ErrorCode.InvalidArgument));
        return locks.RunAsync(id, access, async () =>
        {
            authorize?.Invoke();
            var project = await registry.FindAdministrationStateAsync(id, token).ConfigureAwait(false);
            if (project is null)
                return AdministrationResponse<T>.Failure(ErrorCode.ProjectNotFound);
            if (project.DeletionPending)
                return AdministrationResponse<T>.Failure(ErrorCode.ProjectBlocked);
            if (project.Status is not ProjectStatus.Active and not ProjectStatus.Archived || requireActive && project.Status != ProjectStatus.Active)
                return AdministrationResponse<T>.Failure(ErrorCode.ProjectArchived);
            token.ThrowIfCancellationRequested();
            authorize?.Invoke();
            return await operation(project).ConfigureAwait(false);
        }, token);
    }

    /// <summary>
    /// Renames an explicitly selected project under exclusive admission.
    /// </summary>
    /// <param name="id">The immutable project UUID.</param>
    /// <param name="name">The requested display name.</param>
    /// <param name="token">Cancellation during admission and commit.</param>
    /// <param name="authorize">Caller-owned session revalidation at admission.</param>
    /// <returns>The resulting project snapshot or a structured error.</returns>
    internal Task<AdministrationResponse<ProjectRouting>> RenameByIdAsync(Guid id, string? name, CancellationToken token, Action authorize)
    {
        if (!ValidProjectName(name))
            return Task.FromResult(AdministrationResponse<ProjectRouting>.Failure(ErrorCode.InvalidArgument));

        return ChangeProjectByIdAsync(id, projectId => registry.SetProjectNameAsync(projectId, name!, token), token, authorize);
    }

    /// <summary>
    /// Archives or reactivates an explicitly selected project under exclusive admission.
    /// </summary>
    /// <param name="id">The immutable project UUID.</param>
    /// <param name="status">The requested lifecycle status.</param>
    /// <param name="token">Cancellation during admission and commit.</param>
    /// <param name="authorize">Caller-owned session revalidation at admission.</param>
    /// <returns>The resulting project snapshot or a structured error.</returns>
    internal Task<AdministrationResponse<ProjectRouting>> SetStatusByIdAsync(Guid id, ProjectStatus status, CancellationToken token, Action authorize)
    {
        if (status is not ProjectStatus.Active and not ProjectStatus.Archived)
            return Task.FromResult(AdministrationResponse<ProjectRouting>.Failure(ErrorCode.InvalidArgument));

        return ChangeProjectByIdAsync(id, projectId => registry.SetProjectStatusAsync(projectId, status, token), token, authorize);
    }

    /// <summary>
    /// Reads exact bindings for an explicitly selected project under shared admission.
    /// </summary>
    /// <param name="id">The immutable project UUID.</param>
    /// <param name="token">Cancellation during admission and query.</param>
    /// <param name="authorize">Optional caller-owned authorization revalidation at admission.</param>
    /// <returns>The binding snapshots or a lifecycle error.</returns>
    internal Task<AdministrationResponse<ProjectBindingDetails[]>> ListBindingsByIdAsync(Guid id, CancellationToken token, Action? authorize = null)
    {
        return RunByIdAsync(id, ProjectAccess.Read, false, async project => AdministrationResponse<ProjectBindingDetails[]>.Success(await ReadBindingsAsync(project.MemoryProjectId, token).ConfigureAwait(false)), token, authorize);
    }

    /// <summary>
    /// Changes an exact context binding under exclusive project admission.
    /// </summary>
    /// <param name="id">The expected immutable owner UUID.</param>
    /// <param name="context">The exact binding to add or remove.</param>
    /// <param name="remove">Whether to remove rather than add the binding.</param>
    /// <param name="token">Cancellation during admission and commit.</param>
    /// <param name="authorize">Optional caller-owned authorization revalidation at admission.</param>
    /// <returns>The registry mutation snapshot or a structured error.</returns>
    internal Task<AdministrationResponse<ContextBinding>> ChangeBindingByIdAsync(Guid id, string? context, bool remove, CancellationToken token, Action? authorize = null)
    {
        if (!ContextId.TryParse(context, out var contextId))
            return Task.FromResult(AdministrationResponse<ContextBinding>.Failure(ErrorCode.InvalidContext));
        return RunByIdAsync(id, ProjectAccess.Write, false, async project =>
        {
            var change = remove ? await registry.UnbindAsync(contextId, project.MemoryProjectId, token).ConfigureAwait(false)
                : await registry.BindAsync(contextId, project.MemoryProjectId, token).ConfigureAwait(false);
            return change.Error is { } error ? Failure<ContextBinding>(error) : AdministrationResponse<ContextBinding>.Success(change.Value!);
        }, token, authorize);
    }

    #endregion

    #region Private Methods

    private async Task<AdministrationResponse<T>> RunAdministrativeAsync<T>(string? context, Guid? expectedProjectId, ProjectAccess access, bool allowPendingDeletion, Func<ProjectRoute, Task<AdministrationResponse<T>>> operation, CancellationToken cancellationToken) where T : class
    {
        if (!ContextId.TryParse(context, out var contextId))
            return AdministrationResponse<T>.Failure(ErrorCode.InvalidContext);
        var initial = await registry.FindRouteAsync(contextId, cancellationToken).ConfigureAwait(false);
        if (initial is null || initial.BindingStatus != Status.Active)
            return AdministrationResponse<T>.Failure(ErrorCode.ContextUnbound);
        if (expectedProjectId.HasValue && initial.MemoryProjectId != expectedProjectId.Value)
            return AdministrationResponse<T>.Failure(ErrorCode.ProjectMismatch);
        return await locks.RunAsync(initial.MemoryProjectId, access, async () =>
        {
            var current = await registry.FindRouteAsync(contextId, cancellationToken).ConfigureAwait(false);
            if (current is null || current.BindingStatus != Status.Active)
                return AdministrationResponse<T>.Failure(ErrorCode.ContextUnbound);
            if (expectedProjectId.HasValue && current.MemoryProjectId != expectedProjectId.Value)
                return AdministrationResponse<T>.Failure(ErrorCode.ProjectMismatch);
            if (current.MemoryProjectId != initial.MemoryProjectId)
                return AdministrationResponse<T>.Failure(ErrorCode.Conflict);
            if (current.DeletionPending && !allowPendingDeletion)
                return AdministrationResponse<T>.Failure(ErrorCode.ProjectBlocked);
            if (current.ProjectRoutingStatus is not ProjectStatus.Active and not ProjectStatus.Archived)
                return AdministrationResponse<T>.Failure(ErrorCode.ProjectArchived);
            cancellationToken.ThrowIfCancellationRequested();
            return await operation(current).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    private Task<AdministrationResponse<ProjectChangeResult>> ChangeProjectAsync(string? context, string? expectedProjectId, Func<Guid, Task<RegistryChange<ProjectRouting>>> operation, CancellationToken cancellationToken)
    {
        return RunAdministrativeWriteAsync(context, expectedProjectId, async route =>
        {
            // Capture unchanged bindings before the commit, under the same exclusive guard.
            var bindings = await ReadBindingsAsync(route.MemoryProjectId, cancellationToken).ConfigureAwait(false);
            var change = await operation(route.MemoryProjectId).ConfigureAwait(false);
            if (change.Error is { } error)
                return Failure<ProjectChangeResult>(error);
            var project = change.Value!;
            return AdministrationResponse<ProjectChangeResult>.Success(new ProjectChangeResult(context!, project.MemoryProjectId, project.MemoryProjectName, project.Status, bindings, change.Changed));
        }, cancellationToken);
    }

    private Task<AdministrationResponse<ProjectRouting>> ChangeProjectByIdAsync(Guid id, Func<Guid, Task<RegistryChange<ProjectRouting>>> operation, CancellationToken token, Action authorize)
    {
        return RunByIdAsync(id, ProjectAccess.Write, false, async project =>
        {
            var change = await operation(project.MemoryProjectId).ConfigureAwait(false);
            return change.Error is { } error ? Failure<ProjectRouting>(error) : AdministrationResponse<ProjectRouting>.Success(change.Value!);
        }, token, authorize);
    }

    private async Task<ProjectBindingDetails[]> ReadBindingsAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var bindings = await registry.ListBindingsPageAsync(projectId, 0, int.MaxValue, cancellationToken).ConfigureAwait(false);
        return bindings.Select(binding => new ProjectBindingDetails(binding.ContextId.ToString(), binding.Status == Status.Active)).OrderBy(binding => binding.ContextId, StringComparer.Ordinal).ToArray();
    }

    private static bool ValidProjectName(string? name)
    {
        return !string.IsNullOrWhiteSpace(name) && name.Length <= 255 && !name.Any(char.IsControl);
    }

    private static AdministrationResponse<TData> Failure<TData>(RegistryError error) where TData : class => AdministrationResponse<TData>.Failure(error switch
    {
        RegistryError.ProjectNotFound => ErrorCode.ProjectNotFound,
        RegistryError.ProjectBlocked => ErrorCode.ProjectBlocked,
        RegistryError.ProjectArchived => ErrorCode.ProjectArchived,
        RegistryError.Conflict => ErrorCode.Conflict,
        RegistryError.AlreadyExists => ErrorCode.AlreadyExists,
        RegistryError.ContextUnbound => ErrorCode.ContextUnbound,
        RegistryError.ProjectMismatch => ErrorCode.ProjectMismatch,
        RegistryError.LastBinding => ErrorCode.LastBinding,
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null)
    });

    #endregion
}
