namespace ProjectMemory.Project;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ProjectMemory.Database;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Routing;
using ProjectMemory.Tools;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Commits an irreversible access block before quarantining a project and finishing the registry cascade.
/// </summary>
/// <param name="factory">The existing SQLite context factory.</param>
/// <param name="projects">The context-scoped project manager.</param>
/// <param name="locks">The service's project locks.</param>
/// <param name="files">UUID-scoped project storage.</param>
/// <param name="logger">Logs safe recovery diagnostics.</param>
/// <param name="checkpoint">Optional observer for interruption tests.</param>
internal sealed class ProjectDeletion(IDbContextFactory<ProjectMemoryDbContext> factory, ProjectManager projects, ProjectLocks locks,
    MemoryFileStore files, ILogger<ProjectDeletion> logger, Action<LifecycleCheckpoint>? checkpoint = null)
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
    /// Deletes the resolved active, archived or deletion-pending project and all of its bindings.
    /// </summary>
    /// <param name="context">An exact active binding of the intended project.</param>
    /// <param name="expectedProjectId">The previously observed project UUID.</param>
    /// <param name="token">Cancellation between durable steps.</param>
    /// <returns>Confirmation of complete deletion or a typed error.</returns>
    internal Task<AdministrationResponse<ProjectDeletionResult>> DeleteAsync(string context, string expectedProjectId, CancellationToken token)
    {
        return projects.RunAdministrativeWriteAsync(context, expectedProjectId, route => DeleteLockedAsync(route.MemoryProjectId, token), token, allowPendingDeletion: true);
    }

    /// <summary>
    /// Deletes an explicitly selected project after verifying its confirmed name under exclusive admission.
    /// </summary>
    /// <param name="id">The immutable UUID of the intended project.</param>
    /// <param name="confirmedName">The exact project name entered by the administrator.</param>
    /// <param name="token">Cancellation between durable steps.</param>
    /// <param name="authorize">Caller-owned session revalidation at admission.</param>
    /// <returns>Confirmation of complete deletion or a structured error.</returns>
    internal Task<AdministrationResponse<ProjectDeletionResult>> DeleteByIdAsync(Guid id, string? confirmedName, CancellationToken token, Action authorize)
    {
        return projects.RunByIdAsync(id, ProjectAccess.Write, false, project =>
        {
            if (!string.Equals(project.MemoryProjectName, confirmedName, StringComparison.Ordinal))
                return Task.FromResult(AdministrationResponse<ProjectDeletionResult>.Failure(ErrorCode.Conflict));

            return DeleteLockedAsync(project.MemoryProjectId, token);
        }, token, authorize);
    }

    /// <summary>
    /// Resumes only persisted intents before the host accepts requests.
    /// </summary>
    /// <param name="inventory">The complete bounded tree inventory from startup preflight.</param>
    /// <param name="token">Cancellation during startup recovery.</param>
    /// <returns>The task completing after every pending intent has been attempted.</returns>
    internal async Task RecoverAsync((HashSet<Guid> Projects, HashSet<Guid> Quarantine) inventory, CancellationToken token)
    {
        await using var db = await factory.CreateDbContextAsync(token).ConfigureAwait(false);
        var ids = await db.RoutingProjects.Where(row => row.DeletionPending)
            .Select(row => row.MemoryProjectId).ToListAsync(token).ConfigureAwait(false);
        if (!inventory.Quarantine.IsSubsetOf(ids))
            throw new MemoryFileException(ErrorCode.UnsafePath);

        // Verify every discovered owner before replaying even the first intent.
        // Projects without a tree are valid until the first memory is created.
        foreach (var batch in inventory.Projects.Chunk(256))
        {
            var known = await db.RoutingProjects.CountAsync(row => batch.Contains(row.MemoryProjectId), token).ConfigureAwait(false);
            if (known != batch.Length)
                throw new MemoryFileException(ErrorCode.UnsafePath);
        }

        foreach (var id in ids)
        {
            await locks.RunAsync(id, ProjectAccess.Write, () => DeleteLockedAsync(id, token), token).ConfigureAwait(false);
        }
    }

    #endregion

    #region Private Methods

    private async Task<AdministrationResponse<ProjectDeletionResult>> DeleteLockedAsync(Guid id, CancellationToken token)
    {
        await using var db = await factory.CreateDbContextAsync(token).ConfigureAwait(false);
        await db.Database.OpenConnectionAsync(token).ConfigureAwait(false);
        // Apply FULL on this connection before the autocommit intent and the final cascade.
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=ON; PRAGMA synchronous=FULL", token).ConfigureAwait(false);
        var name = await db.RoutingProjects.Where(row => row.MemoryProjectId == id).Select(row => row.MemoryProjectName).SingleOrDefaultAsync(token).ConfigureAwait(false);
        if (name is null)
            return AdministrationResponse<ProjectDeletionResult>.Failure(ErrorCode.ProjectNotFound);
        var blocked = await db.RoutingProjects.Where(row => row.MemoryProjectId == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Status, ProjectStatus.Archived)
                .SetProperty(row => row.DeletionPending, true), token).ConfigureAwait(false);
        if (blocked == 0)
            return AdministrationResponse<ProjectDeletionResult>.Failure(ErrorCode.ProjectNotFound);
        try
        {
            checkpoint?.Invoke(LifecycleCheckpoint.IntentCommitted);
            token.ThrowIfCancellationRequested();
            files.Purge(id, token);
            var removed = await db.RoutingProjects.Where(row => row.MemoryProjectId == id && row.DeletionPending)
                .ExecuteDeleteAsync(token).ConfigureAwait(false);
            if (removed != 1)
                throw new IOException("Registry cleanup failed.");
            return AdministrationResponse<ProjectDeletionResult>.Success(new ProjectDeletionResult(id, name, true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            logger.LogWarning("Project {ProjectId} requires deletion recovery ({ErrorType}).", id, ex.GetType().Name);
            return AdministrationResponse<ProjectDeletionResult>.Failure(ErrorCode.RecoveryRequired);
        }
    }

    #endregion
}
