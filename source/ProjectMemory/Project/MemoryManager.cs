namespace ProjectMemory.Project;

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Tools;

/// <summary>
/// Authorizes each file operation under the same project lock as archive, unbind and deletion.
/// </summary>
/// <param name="projects">The exact project resolver.</param>
/// <param name="locks">The service's project locks.</param>
/// <param name="checkpoint">Optional observer for coordination tests.</param>
internal sealed class MemoryManager(ProjectManager projects, ProjectLocks locks, Action<LifecycleCheckpoint>? checkpoint = null)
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
    /// Resolves a context and performs a synchronous read under the revalidated project guard.
    /// </summary>
    /// <param name="context">The exact supplied context ID.</param>
    /// <param name="operation">The bounded read on the revalidated project.</param>
    /// <param name="token">Cancellation before file access.</param>
    /// <returns>The operation result or a closed routing error.</returns>
    internal Task<AdministrationResponse<T>> RunAsync<T>(string context, Func<Guid, T> operation, CancellationToken token) where T : class
    {
        return RunOperationAsync(context, id => Task.FromResult(operation(id)), token);
    }

    /// <summary>
    /// Revalidates the route and retains shared admission until the asynchronous read finishes.
    /// </summary>
    /// <param name="context">Exact bound context.</param>
    /// <param name="operation">Read performed under the guard.</param>
    /// <param name="token">Cancellation during routing or admission.</param>
    /// <returns>The versioned operation result.</returns>
    internal Task<AdministrationResponse<T>> RunOperationAsync<T>(string context, Func<Guid, Task<T>> operation, CancellationToken token) where T : class
    {
        return RunCoreAsync(context, ProjectAccess.Read, null, operation, token);
    }

    /// <summary>
    /// Pins a mutation to the expected project while retaining exact context routing and exclusive admission.
    /// </summary>
    /// <param name="context">Exact bound context.</param>
    /// <param name="expectedProjectId">The previously observed nonempty project UUID in hyphenated form.</param>
    /// <param name="operation">Mutation performed only after the target identity has been revalidated.</param>
    /// <param name="token">Cancellation during routing, admission or mutation.</param>
    /// <returns>The versioned mutation result or a closed validation or routing error.</returns>
    internal Task<AdministrationResponse<T>> RunWriteAsync<T>(string context, string expectedProjectId, Func<Guid, T> operation, CancellationToken token) where T : class
    {
        return RunWriteOperationAsync(context, expectedProjectId, id => Task.FromResult(operation(id)), token);
    }

    /// <summary>
    /// Retains exclusive project admission until an asynchronous mutation has finished.
    /// </summary>
    /// <param name="context">Exact bound context.</param>
    /// <param name="expectedProjectId">The previously observed project UUID.</param>
    /// <param name="operation">Mutation performed under the revalidated guard.</param>
    /// <param name="token">Cancellation during routing, admission or mutation.</param>
    /// <returns>The versioned mutation result or a closed validation or routing error.</returns>
    internal Task<AdministrationResponse<T>> RunWriteOperationAsync<T>(string context, string expectedProjectId, Func<Guid, Task<T>> operation, CancellationToken token) where T : class
    {
        if (!ProjectManager.ValidProjectId(expectedProjectId, out var id))
            return Task.FromResult(AdministrationResponse<T>.Failure(ErrorCode.InvalidArgument));
        return RunCoreAsync(context, ProjectAccess.Write, id, operation, token);
    }

    /// <summary>
    /// Validates an unprefixed SHA-256 hexadecimal digest.
    /// </summary>
    /// <param name="value">The required expected hash.</param>
    /// <returns>Whether the input contains exactly 64 ASCII hex digits.</returns>
    internal static bool ValidHash(string value)
    {
        return value.Length == 64 && value.All(char.IsAsciiHexDigit);
    }

    /// <summary>
    /// Performs an explicitly selected note operation under the shared project admission and lifecycle guard.
    /// </summary>
    /// <typeparam name="T">The operation result type.</typeparam>
    /// <param name="id">The immutable project UUID.</param>
    /// <param name="access">Shared read or exclusive write.</param>
    /// <param name="operation">The bounded operation on the active project.</param>
    /// <param name="token">Cancellation during admission or operation.</param>
    /// <param name="authorize">Optional caller-owned authorization revalidation at admission.</param>
    /// <returns>The operation response or lifecycle error.</returns>
    internal Task<AdministrationResponse<T>> RunByIdAsync<T>(Guid id, ProjectAccess access, Func<Guid, T> operation, CancellationToken token, Action? authorize = null) where T : class
    {
        return RunOperationByIdAsync(id, access, projectId => Task.FromResult(operation(projectId)), token, authorize);
    }

    /// <summary>
    /// Retains the selected active project's admission until an asynchronous note operation finishes.
    /// </summary>
    /// <typeparam name="T">The operation result type.</typeparam>
    /// <param name="id">The immutable project UUID.</param>
    /// <param name="access">Shared read or exclusive write.</param>
    /// <param name="operation">The bounded asynchronous operation on the revalidated project.</param>
    /// <param name="token">Cancellation during admission or execution.</param>
    /// <param name="authorize">Caller-owned authorization revalidation at admission.</param>
    /// <returns>The operation response or a lifecycle error.</returns>
    internal Task<AdministrationResponse<T>> RunOperationByIdAsync<T>(Guid id, ProjectAccess access, Func<Guid, Task<T>> operation, CancellationToken token, Action? authorize = null) where T : class
    {
        return projects.RunByIdAsync(id, access, true, async project => AdministrationResponse<T>.Success(await operation(project.MemoryProjectId).ConfigureAwait(false)), token, authorize);
    }

    #endregion

    #region Private Methods

    private async Task<AdministrationResponse<T>> RunCoreAsync<T>(string context, ProjectAccess access, Guid? expectedProjectId, Func<Guid, Task<T>> operation, CancellationToken token) where T : class
    {
        var initial = await projects.ResolveMemoryAsync(context, token).ConfigureAwait(false);
        if (!initial.Ok)
            return AdministrationResponse<T>.Failure(initial.Error!.Code);
        var id = initial.Data!.MemoryProjectId;
        checkpoint?.Invoke(LifecycleCheckpoint.Routed);
        return await locks.RunAsync(id, access, async () =>
        {
            var current = await projects.ResolveMemoryAsync(context, token).ConfigureAwait(false);
            if (!current.Ok)
                return AdministrationResponse<T>.Failure(current.Error!.Code);
            // The expected UUID is a precondition, never an alternative routing target.
            if (expectedProjectId.HasValue && current.Data!.MemoryProjectId != expectedProjectId.Value)
                return AdministrationResponse<T>.Failure(ErrorCode.ProjectMismatch);
            if (current.Data!.MemoryProjectId != id)
                return AdministrationResponse<T>.Failure(ErrorCode.Conflict);
            token.ThrowIfCancellationRequested();
            return AdministrationResponse<T>.Success(await operation(id).ConfigureAwait(false));
        }, token).ConfigureAwait(false);
    }

    #endregion
}
