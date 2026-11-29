namespace ProjectMemory.Project;

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ProjectMemory.Routing;
using ProjectMemory.Tools;

/// <summary>
/// Owns validated project administration and fail-closed routing without implicit binding or project fallback.
/// </summary>
/// <param name="registry">The existing SQLite registry boundary.</param>
/// <param name="locks">Coordinates changes to project access with memory operations.</param>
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
    /// Creates an active project with a fresh server-issued immutable ID.
    /// </summary>
    /// <param name="name">The human-readable name to validate and register without deriving a storage path.</param>
    /// <param name="cancellationToken">The token used to cancel project creation.</param>
    /// <returns>A task containing the new project or an argument-validation or duplicate-name error.</returns>
    public async Task<AdministrationResponse<ProjectResult>> CreateProjectAsync(string? name, CancellationToken cancellationToken = default)
    {
        if (!ValidProjectName(name))
            return AdministrationResponse<ProjectResult>.Failure(ErrorCode.InvalidArgument);
        try
        {
            var project = await registry.CreateAsync(Guid.NewGuid(), name!, ProjectStatus.Active, cancellationToken).ConfigureAwait(false);
            return AdministrationResponse<ProjectResult>.Success(new ProjectResult(Describe(project)));
        }
        catch (ProjectRegistryConflictException)
        {
            return AdministrationResponse<ProjectResult>.Failure(ErrorCode.AlreadyExists);
        }
    }

    /// <summary>
    /// Lists projects, including archived projects, using stable bounded pagination.
    /// </summary>
    /// <param name="offset">The non-negative number of projects to skip.</param>
    /// <param name="limit">The requested page size, from 1 through 200.</param>
    /// <param name="cancellationToken">The token used to cancel the project query.</param>
    /// <returns>A task containing the project page and pagination metadata, or an invalid-argument error.</returns>
    public async Task<AdministrationResponse<ProjectListResult>> ListProjectsAsync(int offset = 0, int limit = 50, CancellationToken cancellationToken = default)
    {
        if (!ValidPage(offset, limit))
            return AdministrationResponse<ProjectListResult>.Failure(ErrorCode.InvalidArgument);
        var rows = await registry.ListProjectsPageAsync(offset, limit + 1, cancellationToken).ConfigureAwait(false);
        return AdministrationResponse<ProjectListResult>.Success(new ProjectListResult(rows.Take(limit).Select(Describe).ToArray(), offset, limit, rows.Count > limit));
    }

    /// <summary>
    /// Lists exact bindings globally or for an explicitly selected project, including archived projects.
    /// </summary>
    /// <param name="projectId">The project UUID in hyphenated form, or <see langword="null"/> to list bindings across projects.</param>
    /// <param name="offset">The non-negative number of bindings to skip.</param>
    /// <param name="limit">The requested page size, from 1 through 200.</param>
    /// <param name="cancellationToken">The token used to cancel project validation and the binding query.</param>
    /// <returns>A task containing the binding page and pagination metadata, or an invalid-argument or missing-project error.</returns>
    public async Task<AdministrationResponse<ContextBindingListResult>> ListBindingsAsync(string? projectId = null, int offset = 0, int limit = 50, CancellationToken cancellationToken = default)
    {
        if (!ValidPage(offset, limit))
            return AdministrationResponse<ContextBindingListResult>.Failure(ErrorCode.InvalidArgument);
        Guid? selected = null;
        if (projectId is not null)
        {
            if (!ValidProjectId(projectId, out var id))
                return AdministrationResponse<ContextBindingListResult>.Failure(ErrorCode.InvalidArgument);
            if (await registry.FindByMemoryProjectIdAsync(id, cancellationToken).ConfigureAwait(false) is null)
                return AdministrationResponse<ContextBindingListResult>.Failure(ErrorCode.ProjectNotFound);
            selected = id;
        }

        var rows = await registry.ListBindingsPageAsync(selected, offset, limit + 1, cancellationToken).ConfigureAwait(false);
        return AdministrationResponse<ContextBindingListResult>.Success(new ContextBindingListResult(rows.Take(limit).Select(binding => new ContextBindingDetails(binding.ContextId.ToString(), binding.MemoryProjectId, binding.Status == Status.Active)).ToArray(), offset, limit, rows.Count > limit));
    }

    /// <summary>
    /// Renames a project without changing its immutable ID, status, bindings or files.
    /// </summary>
    /// <param name="projectId">The immutable project UUID in hyphenated form.</param>
    /// <param name="name">The new exact display name, subject to the creation name rules.</param>
    /// <param name="cancellationToken">The token used to cancel admission and the transactional name change.</param>
    /// <returns>A task containing the project and change flag, or a structured validation or registry error.</returns>
    public async Task<AdministrationResponse<ProjectRenameResult>> RenameProjectAsync(string? projectId, string? name, CancellationToken cancellationToken = default)
    {
        if (!ValidProjectId(projectId, out var id) || !ValidProjectName(name))
            return AdministrationResponse<ProjectRenameResult>.Failure(ErrorCode.InvalidArgument);
        var change = await locks.RunAsync(id, ProjectAccess.Write, () => registry.SetProjectNameAsync(id, name!, cancellationToken), cancellationToken).ConfigureAwait(false);
        return change.Error is { } error ? Failure<ProjectRenameResult>(error) : AdministrationResponse<ProjectRenameResult>.Success(new ProjectRenameResult(Describe(change.Value!), change.Changed));
    }

    /// <summary>
    /// Archives or reactivates a project idempotently without modifying its bindings.
    /// </summary>
    /// <param name="projectId">The immutable project UUID in hyphenated form.</param>
    /// <param name="status">The active or archived project status requested by the administration tool.</param>
    /// <param name="cancellationToken">The token used to cancel the transactional status change.</param>
    /// <returns>A task containing the project and change flag, or an invalid-argument or missing-project error.</returns>
    public async Task<AdministrationResponse<ProjectStatusResult>> SetProjectStatusAsync(string? projectId, ProjectStatus status, CancellationToken cancellationToken = default)
    {
        if (!ValidProjectId(projectId, out var id))
            return AdministrationResponse<ProjectStatusResult>.Failure(ErrorCode.InvalidArgument);
        var change = await locks.RunAsync(id, ProjectAccess.Write, () => registry.SetProjectStatusAsync(id, status, cancellationToken), cancellationToken).ConfigureAwait(false);
        return change.Error is { } error ? Failure<ProjectStatusResult>(error) : AdministrationResponse<ProjectStatusResult>.Success(new ProjectStatusResult(Describe(change.Value!), change.Changed));
    }

    /// <summary>
    /// Creates or confirms an exact active binding without silently changing its owner.
    /// </summary>
    /// <param name="context">The exact case-sensitive context ID with a supported namespace.</param>
    /// <param name="projectId">The immutable UUID of the target project in hyphenated form.</param>
    /// <param name="cancellationToken">The token used to cancel validation and the binding transaction.</param>
    /// <returns>A task containing the binding and change flag, or a validation, project-availability or binding-conflict error.</returns>
    public async Task<AdministrationResponse<ContextBindingResult>> BindAsync(string? context, string? projectId, CancellationToken cancellationToken = default)
    {
        if (!ContextId.TryParse(context, out var contextId))
            return AdministrationResponse<ContextBindingResult>.Failure(ErrorCode.InvalidContext);
        if (!ValidProjectId(projectId, out var id))
            return AdministrationResponse<ContextBindingResult>.Failure(ErrorCode.InvalidArgument);
        var change = await locks.RunAsync(id, ProjectAccess.Write, () => registry.BindAsync(contextId, id, cancellationToken), cancellationToken).ConfigureAwait(false);
        return change.Error is { } error ? Failure<ContextBindingResult>(error) : AdministrationResponse<ContextBindingResult>.Success(new ContextBindingResult(contextId.ToString(), id, change.Changed));
    }

    /// <summary>
    /// Removes only the explicitly named binding; an unknown context is an error without side effects.
    /// </summary>
    /// <param name="context">The exact case-sensitive context ID whose binding should be removed.</param>
    /// <param name="cancellationToken">The token used to cancel the binding removal.</param>
    /// <returns>A task confirming removal or reporting invalid, unbound or deletion-blocked state.</returns>
    public async Task<AdministrationResponse<ContextUnbindingResult>> UnbindAsync(string? context, CancellationToken cancellationToken = default)
    {
        if (!ContextId.TryParse(context, out var contextId))
            return AdministrationResponse<ContextUnbindingResult>.Failure(ErrorCode.InvalidContext);
        var binding = await registry.FindBindingAsync(contextId, cancellationToken).ConfigureAwait(false);
        if (binding is null)
            return AdministrationResponse<ContextUnbindingResult>.Failure(ErrorCode.ContextUnbound);
        return await locks.RunAsync(binding.MemoryProjectId, ProjectAccess.Write, async () =>
        {
            var current = await registry.FindBindingAsync(contextId, cancellationToken).ConfigureAwait(false);
            if (current?.MemoryProjectId != binding.MemoryProjectId)
                return AdministrationResponse<ContextUnbindingResult>.Failure(ErrorCode.ContextUnbound);

            // With the owner rechecked under its exclusive lease, the remaining
            // delete predicate is the durable deletion block.
            if (!await registry.TryRemoveBindingAsync(contextId, cancellationToken).ConfigureAwait(false))
                return AdministrationResponse<ContextUnbindingResult>.Failure(ErrorCode.ProjectBlocked);
            return AdministrationResponse<ContextUnbindingResult>.Success(new ContextUnbindingResult(contextId.ToString(), true));
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves only the exact active project/binding pair, with no normalization or fallback.
    /// </summary>
    /// <param name="context">The exact case-sensitive context ID to resolve without normalization.</param>
    /// <param name="cancellationToken">The token used to cancel the persisted route lookup.</param>
    /// <returns>A task containing the resolved project identity, or an invalid-context, unbound-context or archived-project error.</returns>
    public async Task<AdministrationResponse<ContextResolutionResult>> ResolveAsync(string? context, CancellationToken cancellationToken = default)
    {
        if (!ContextId.TryParse(context, out var contextId))
            return AdministrationResponse<ContextResolutionResult>.Failure(ErrorCode.InvalidContext);
        var route = await registry.FindRouteAsync(contextId, cancellationToken).ConfigureAwait(false);
        if (route is null)
            return AdministrationResponse<ContextResolutionResult>.Failure(ErrorCode.ContextUnbound);
        if (route.ProjectRoutingStatus != ProjectStatus.Active)
            return AdministrationResponse<ContextResolutionResult>.Failure(ErrorCode.ProjectArchived);
        if (route.BindingStatus != Status.Active)
            return AdministrationResponse<ContextResolutionResult>.Failure(ErrorCode.ContextUnbound);

        return AdministrationResponse<ContextResolutionResult>.Success(new ContextResolutionResult(contextId.ToString(), route.MemoryProjectId, route.MemoryProjectName));
    }

    /// <summary>
    /// Validates a nonempty hyphenated project UUID without trimming.
    /// </summary>
    /// <param name="value">The supplied identifier.</param>
    /// <param name="id">The parsed identifier.</param>
    /// <returns>Whether the identifier is valid.</returns>
    internal static bool ValidProjectId(string? value, out Guid id)
    {
        return Guid.TryParseExact(value, "D", out id) && value!.Length == 36 && id != Guid.Empty;
    }

    #endregion

    #region Private Methods

    private static bool ValidProjectName(string? name)
    {
        return !string.IsNullOrWhiteSpace(name) && name.Length <= 255 && !name.Any(char.IsControl);
    }

    private static bool ValidPage(int offset, int limit)
    {
        return offset >= 0 && limit is >= 1 and <= 200;
    }

    private static ProjectDetails Describe(ProjectRouting project)
    {
        return new ProjectDetails(project.MemoryProjectId, project.MemoryProjectName, project.Status);
    }

    private static AdministrationResponse<TData> Failure<TData>(RegistryError error) where TData : class => AdministrationResponse<TData>.Failure(error switch
    {
        RegistryError.ProjectNotFound => ErrorCode.ProjectNotFound,
        RegistryError.ProjectBlocked => ErrorCode.ProjectBlocked,
        RegistryError.ProjectArchived => ErrorCode.ProjectArchived,
        RegistryError.Conflict => ErrorCode.Conflict,
        RegistryError.AlreadyExists => ErrorCode.AlreadyExists,
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null)
    });

    #endregion
}
