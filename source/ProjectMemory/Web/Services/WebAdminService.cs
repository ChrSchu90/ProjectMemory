namespace ProjectMemory.Web.Services;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Project;
using ProjectMemory.Routing;
using ProjectMemory.Search;
using ProjectMemory.Tools;
using ProjectMemory.Web.Authentication;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Authorizes every administration operation using the live session registry and shared application services.
/// </summary>
/// <param name="authentication">The circuit's server-side authentication state.</param>
/// <param name="sessions">The authoritative session registry.</param>
/// <param name="projects">Shared project administration.</param>
/// <param name="deletion">Shared durable project deletion.</param>
/// <param name="memories">Shared note admission.</param>
/// <param name="files">Shared bounded Markdown store.</param>
/// <param name="search">Shared bounded ripgrep search service.</param>
/// <param name="logger">Safe error logger.</param>
internal sealed class WebAdminService(AuthenticationStateProvider authentication, AdminSessions sessions, ProjectManager projects, ProjectDeletion deletion, MemoryManager memories, MemoryFileStore files, RipgrepSearchService search, ILogger<WebAdminService> logger)
{
    #region Static Fields

    internal const int ProjectPageSize = 100;

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Lists a bounded inventory page for the authenticated administrator.
    /// </summary>
    /// <param name="offset">Inventory page offset.</param>
    /// <param name="token">Cancellation during query.</param>
    /// <returns>The page of project snapshots or a structured error.</returns>
    internal Task<AdministrationResponse<IReadOnlyList<ProjectAdministrationState>>> ListProjectsAsync(int offset, CancellationToken token)
    {
        return ExecuteAsync(async authorize => AdministrationResponse<IReadOnlyList<ProjectAdministrationState>>.Success(await projects.ListByIdAsync(offset, ProjectPageSize, token)), token);
    }

    /// <summary>
    /// Refreshes the selected project's inventory state independently of pagination.
    /// </summary>
    /// <param name="id">The immutable project UUID.</param>
    /// <param name="token">Cancellation during lookup.</param>
    /// <returns>The current snapshot, including pending deletion, or a structured error.</returns>
    internal Task<AdministrationResponse<ProjectAdministrationState>> GetProjectAsync(Guid id, CancellationToken token)
    {
        return ExecuteAsync(async authorize =>
        {
            authorize();
            var project = await projects.FindByIdAsync(id, token);
            authorize();
            return project is null
                ? AdministrationResponse<ProjectAdministrationState>.Failure(ErrorCode.ProjectNotFound)
                : AdministrationResponse<ProjectAdministrationState>.Success(project);
        }, token);
    }

    /// <summary>
    /// Creates an active project and its exact initial binding in one transaction.
    /// </summary>
    /// <param name="name">The requested project name.</param>
    /// <param name="context">The exact initial context ID.</param>
    /// <param name="token">Cancellation during creation.</param>
    /// <returns>The created project and binding or a structured error.</returns>
    internal Task<AdministrationResponse<ProjectContextResult>> CreateProjectAsync(string? name, string? context, CancellationToken token)
    {
        return ExecuteAsync(authorize =>
        {
            authorize();
            return projects.CreateProjectAsync(context, name, token);
        }, token);
    }

    /// <summary>
    /// Renames the selected active or archived project.
    /// </summary>
    /// <param name="id">The selected immutable project UUID.</param>
    /// <param name="name">The requested display name.</param>
    /// <param name="token">Cancellation during admission and commit.</param>
    /// <returns>The updated project snapshot or a structured error.</returns>
    internal Task<AdministrationResponse<ProjectRouting>> RenameProjectAsync(Guid id, string? name, CancellationToken token)
    {
        return ExecuteAsync(authorize => projects.RenameByIdAsync(id, name, token, authorize), token);
    }

    /// <summary>
    /// Archives or reactivates the selected project without changing its bindings or files.
    /// </summary>
    /// <param name="id">The selected immutable project UUID.</param>
    /// <param name="status">The requested lifecycle status.</param>
    /// <param name="token">Cancellation during admission and commit.</param>
    /// <returns>The updated project snapshot or a structured error.</returns>
    internal Task<AdministrationResponse<ProjectRouting>> SetProjectStatusAsync(Guid id, ProjectStatus status, CancellationToken token)
    {
        return ExecuteAsync(authorize => projects.SetStatusByIdAsync(id, status, token, authorize), token);
    }

    /// <summary>
    /// Permanently deletes the selected project and all of its notes and bindings.
    /// </summary>
    /// <param name="id">The selected immutable project UUID.</param>
    /// <param name="confirmedName">The exact project name typed for confirmation.</param>
    /// <param name="token">Cancellation between durable deletion steps.</param>
    /// <returns>Confirmation of complete deletion or a structured error.</returns>
    internal Task<AdministrationResponse<ProjectDeletionResult>> DeleteProjectAsync(Guid id, string? confirmedName, CancellationToken token)
    {
        return ExecuteAsync(authorize => deletion.DeleteByIdAsync(id, confirmedName, token, authorize), token);
    }

    /// <summary>
    /// Lists bindings for the selected project.
    /// </summary>
    /// <param name="id">The selected immutable project UUID.</param>
    /// <param name="token">Cancellation during admission and lookup.</param>
    /// <returns>The current bindings or a structured error.</returns>
    internal Task<AdministrationResponse<ProjectBindingDetails[]>> ListBindingsAsync(Guid id, CancellationToken token)
    {
        return ExecuteAsync(authorize => projects.ListBindingsByIdAsync(id, token, authorize), token);
    }

    /// <summary>
    /// Changes one exact binding using the registry's existing transactional invariants.
    /// </summary>
    /// <param name="id">The selected immutable owner UUID.</param>
    /// <param name="context">The exact binding ID.</param>
    /// <param name="remove">Whether to unbind instead of bind.</param>
    /// <param name="token">Cancellation during admission and mutation.</param>
    /// <returns>The binding snapshot or a structured error.</returns>
    internal Task<AdministrationResponse<ContextBinding>> ChangeBindingAsync(Guid id, string context, bool remove, CancellationToken token)
    {
        return ExecuteAsync(authorize => projects.ChangeBindingByIdAsync(id, context, remove, token, authorize), token);
    }

    /// <summary>
    /// Lists the bounded note tree under one shared project admission.
    /// </summary>
    /// <param name="id">The selected project UUID.</param>
    /// <param name="token">Cancellation during admission and scan.</param>
    /// <returns>The complete path list or a structured error.</returns>
    internal Task<AdministrationResponse<string[]>> ListNotesAsync(Guid id, CancellationToken token)
    {
        return ExecuteAsync(authorize => memories.RunByIdAsync(id, ProjectAccess.Read, projectId => files.ListAllPaths(projectId, token), token, authorize), token);
    }

    /// <summary>
    /// Searches stored Markdown in the selected active project using the shared literal search defaults.
    /// </summary>
    /// <param name="id">The selected immutable project UUID.</param>
    /// <param name="query">The literal case-insensitive pattern.</param>
    /// <param name="offset">The offset of the requested match page.</param>
    /// <param name="token">Cancellation during admission or search.</param>
    /// <returns>The bounded page of matching lines or a structured error.</returns>
    internal Task<AdministrationResponse<MemorySearchResult>> SearchNotesAsync(Guid id, string query, int offset, CancellationToken token)
    {
        var request = new SearchRequest(query, string.Empty, null, new(), new(), new(Offset: offset));
        return ExecuteAsync(authorize => search.RunByIdAsync(id, request, authorize, token), token);
    }

    /// <summary>
    /// Reads the whole note and original raw content hash.
    /// </summary>
    /// <param name="id">The selected project UUID.</param>
    /// <param name="path">The exact relative Markdown path.</param>
    /// <param name="token">Cancellation before read.</param>
    /// <returns>The complete read or a structured error.</returns>
    internal Task<AdministrationResponse<MemoryReadResult>> ReadAsync(Guid id, string path, CancellationToken token)
    {
        return ExecuteAsync(authorize => memories.RunByIdAsync(id, ProjectAccess.Read, projectId => files.Read(projectId, path, 1, MemoryFileStore.MaximumBytes + 1), token, authorize), token);
    }

    /// <summary>
    /// Creates an empty Markdown note exclusively under the active project write guard.
    /// </summary>
    /// <param name="id">The selected immutable project UUID.</param>
    /// <param name="path">The exact relative Markdown path to create.</param>
    /// <param name="token">Cancellation during admission or creation.</param>
    /// <returns>The created note address and raw hash or a structured error.</returns>
    internal Task<AdministrationResponse<MemoryChangeResult>> CreateNoteAsync(Guid id, string path, CancellationToken token)
    {
        return ExecuteAsync(authorize => memories.RunByIdAsync(id, ProjectAccess.Write, projectId => files.Write(projectId, path, string.Empty, null, token), token, authorize), token);
    }

    /// <summary>
    /// Moves or renames one existing note without replacing another file or changing its raw bytes.
    /// </summary>
    /// <param name="id">The selected immutable project UUID.</param>
    /// <param name="path">The exact loaded source note path.</param>
    /// <param name="newPath">The exact destination path within the same project.</param>
    /// <param name="expectedHash">The whole raw hash from the loaded source note.</param>
    /// <param name="token">Cancellation during admission or before the move.</param>
    /// <returns>The destination address and unchanged raw hash or a structured error.</returns>
    internal Task<AdministrationResponse<MemoryChangeResult>> MoveNoteAsync(Guid id, string path, string newPath, string expectedHash, CancellationToken token)
    {
        return ExecuteAsync(authorize => memories.RunByIdAsync(id, ProjectAccess.Write, projectId =>
        {
            if (!MemoryManager.ValidHash(expectedHash))
                throw new MemoryFileException(ErrorCode.InvalidArgument);

            return files.Move(projectId, path, newPath, expectedHash, token);
        }, token, authorize), token);
    }

    /// <summary>
    /// Permanently deletes the loaded note only if its current raw bytes match the observed hash.
    /// </summary>
    /// <param name="id">The selected immutable project UUID.</param>
    /// <param name="path">The exact loaded note path.</param>
    /// <param name="expectedHash">The whole raw hash from the loaded note.</param>
    /// <param name="token">Cancellation during admission or before deletion.</param>
    /// <returns>The deleted note address and verified raw hash or a structured error.</returns>
    internal Task<AdministrationResponse<MemoryChangeResult>> DeleteNoteAsync(Guid id, string path, string expectedHash, CancellationToken token)
    {
        return ExecuteAsync(authorize => memories.RunByIdAsync(id, ProjectAccess.Write, projectId =>
        {
            if (!MemoryManager.ValidHash(expectedHash))
                throw new MemoryFileException(ErrorCode.InvalidArgument);

            return files.Delete(projectId, path, expectedHash, token);
        }, token, authorize), token);
    }

    /// <summary>
    /// Applies a complete web edit using original raw hash CAS, with no write for an unchanged editor.
    /// </summary>
    /// <param name="id">The immutable project UUID associated with the loaded note.</param>
    /// <param name="path">The exact loaded note path.</param>
    /// <param name="expectedHash">The whole original raw-file hash.</param>
    /// <param name="edited">The complete received editor text.</param>
    /// <param name="token">Cancellation during admission or commit.</param>
    /// <returns>The published hash or a structured error.</returns>
    internal Task<AdministrationResponse<MemoryChangeResult>> SaveAsync(Guid id, string path, string expectedHash, string edited, CancellationToken token)
    {
        return ExecuteAsync(
            authorize => memories.RunByIdAsync(
                id,
                ProjectAccess.Write,
                projectId =>
                {
                    if (!MemoryManager.ValidHash(expectedHash))
                        throw new MemoryFileException(ErrorCode.InvalidArgument);
                    var original = files.Read(projectId, path, 1, MemoryFileStore.MaximumBytes + 1);
                    if (!original.IsComplete || !string.Equals(original.ContentHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                        throw new MemoryFileException(ErrorCode.Conflict);
                    var replacement = WebNoteContent.PrepareSave(original.Content, edited);
                    // Compare against the exact original, not against a reconstructed CRLF/BOM representation.
                    if (string.Equals(original.Content, replacement, StringComparison.Ordinal))
                        return new MemoryChangeResult(projectId, path, original.ContentHash);
                    authorize();
                    return files.Write(projectId, path, replacement, expectedHash, token);
                },
                token,
                authorize),
            token);
    }

    /// <summary>
    /// Requires a live session, including when a caller resumes after a browser-side transfer.
    /// </summary>
    /// <param name="token">Cancellation before access.</param>
    /// <returns>A task that completes only for an authenticated active administrator session.</returns>
    internal async Task RequireSessionAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        CheckSession((await authentication.GetAuthenticationStateAsync()).User);
    }

    #endregion

    #region Private Methods

    private void CheckSession(ClaimsPrincipal principal)
    {
        if (!sessions.IsValid(principal))
            throw new SecurityException("The administration session has ended.");
    }

    private async Task<AdministrationResponse<T>> ExecuteAsync<T>(Func<Action, Task<AdministrationResponse<T>>> operation, CancellationToken token) where T : class
    {
        // Capture the server-provided principal and recheck its session at admission, even after a queued wait.
        token.ThrowIfCancellationRequested();
        var principal = (await authentication.GetAuthenticationStateAsync()).User;
        CheckSession(principal);
        try
        {
            return await operation(() => CheckSession(principal));
        }
        catch (MemoryFileException exception)
        {
            return AdministrationResponse<T>.Failure(exception.Code, exception.Details);
        }
        catch (Exception exception) when (exception is SqliteException or DbUpdateException or IOException or UnauthorizedAccessException)
        {
            logger.LogError("Web storage operation failed ({ErrorType}).", exception.GetType().Name);
            return AdministrationResponse<T>.Failure(ErrorCode.StorageUnavailable);
        }
    }

    #endregion
}
