namespace ProjectMemory.Tests.Project;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.Project;
using ProjectMemory.Routing;
using ProjectMemory.Tools;

/// <summary>
/// Verifies exact, fail-closed context resolution through <see cref="ProjectManager"/>.
/// </summary>
[TestClass]
public sealed class ProjectManagerResolutionTests
{
    #region Static Fields

    private const string TestContext = "git:github.com/ChrSchu90/ProjectMemory";

    #endregion

    #region Private Fields

    #endregion

    #region Test Constructors

    #endregion

    #region Test Preparation

    #endregion

    #region Tests

    /// <summary>
    /// Verifies that an unknown context cannot resolve a project.
    /// </summary>
    /// <returns>A task that completes after checking the context-resolution behavior.</returns>
    [TestMethod]
    public async Task ResolveMemoryAsyncReturnsContextUnboundWhenRouteDoesNotExist()
    {
        var manager = CreateManager(null);

        var result = await manager.ResolveMemoryAsync(TestContext);

        Assert.IsFalse(result.Ok);
        Assert.AreEqual(ErrorCode.ContextUnbound, result.Error!.Code);
        Assert.IsNull(result.Data);
    }

    /// <summary>
    /// Verifies that malformed context identifiers fail before the registry is queried.
    /// </summary>
    /// <returns>A task that completes after checking the context-resolution behavior.</returns>
    [TestMethod]
    public async Task ResolveMemoryAsyncRejectsInvalidContext()
    {
        var manager = CreateManager(null);

        var result = await manager.ResolveMemoryAsync("git:");

        Assert.IsFalse(result.Ok);
        Assert.AreEqual(ErrorCode.InvalidContext, result.Error!.Code);
    }

    /// <summary>
    /// Verifies that an archived project cannot be reached through an active binding.
    /// </summary>
    /// <returns>A task that completes after checking the context-resolution behavior.</returns>
    [TestMethod]
    public async Task ResolveMemoryAsyncRejectsArchivedProject()
    {
        var manager = CreateManager(new ProjectRoute(Guid.NewGuid(), "project", ProjectStatus.Archived, Status.Active));

        var result = await manager.ResolveMemoryAsync(TestContext);

        Assert.IsFalse(result.Ok);
        Assert.AreEqual(ErrorCode.ProjectArchived, result.Error!.Code);
        Assert.IsNull(result.Data);
    }

    /// <summary>
    /// Verifies that an inactive binding cannot expose an active project.
    /// </summary>
    /// <returns>A task that completes after checking the context-resolution behavior.</returns>
    [TestMethod]
    public async Task ResolveMemoryAsyncRejectsInactiveBinding()
    {
        var manager = CreateManager(new ProjectRoute(Guid.NewGuid(), "project", ProjectStatus.Active, Status.Inactive));

        var result = await manager.ResolveMemoryAsync(TestContext);

        Assert.IsFalse(result.Ok);
        Assert.AreEqual(ErrorCode.ContextUnbound, result.Error!.Code);
        Assert.IsNull(result.Data);
    }

    /// <summary>
    /// Verifies that an active route resolves to the exact registered project identity.
    /// </summary>
    /// <returns>A task that completes after checking the context-resolution behavior.</returns>
    [TestMethod]
    public async Task ResolveMemoryAsyncReturnsActiveProject()
    {
        var id = Guid.NewGuid();
        var manager = CreateManager(new ProjectRoute(id, "project", ProjectStatus.Active, Status.Active));

        var result = await manager.ResolveMemoryAsync(TestContext);

        Assert.IsTrue(result.Ok);
        Assert.AreEqual(id, result.Data!.MemoryProjectId);
        Assert.AreEqual("project", result.Data.MemoryProjectName);
    }

    /// <summary>
    /// Verifies that cancelled route lookups propagate cancellation without producing a fallback result.
    /// </summary>
    /// <returns>A task that completes after checking the context-resolution behavior.</returns>
    [TestMethod]
    public async Task ResolveMemoryAsyncPropagatesCancellation()
    {
        var registry = new StubProjectRegistry(static (_, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<ProjectRoute?>(null);
        });
        var manager = new ProjectManager(registry, new ProjectLocks());
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => manager.ResolveMemoryAsync(TestContext, cancellation.Token));
    }

    /// <summary>
    /// Verifies that an unsupported persisted project status cannot authorize a context.
    /// </summary>
    /// <returns>A task that completes after checking the context-resolution behavior.</returns>
    [TestMethod]
    public async Task ResolveMemoryAsyncRejectsUnknownProjectStatus()
    {
        var manager = CreateManager(new ProjectRoute(Guid.NewGuid(), "project", (ProjectStatus)int.MaxValue, Status.Active));

        var result = await manager.ResolveMemoryAsync(TestContext);

        Assert.AreEqual(ErrorCode.ProjectArchived, result.Error!.Code);
    }

    /// <summary>
    /// Verifies that an unsupported persisted binding status cannot authorize a context.
    /// </summary>
    /// <returns>A task that completes after checking the context-resolution behavior.</returns>
    [TestMethod]
    public async Task ResolveMemoryAsyncRejectsUnknownBindingStatus()
    {
        var manager = CreateManager(new ProjectRoute(Guid.NewGuid(), "project", ProjectStatus.Active, (Status)int.MaxValue));

        var result = await manager.ResolveMemoryAsync(TestContext);

        Assert.AreEqual(ErrorCode.ContextUnbound, result.Error!.Code);
    }

    /// <summary>
    /// Verifies that every defined registry error retains its established administration code.
    /// </summary>
    /// <param name="error">The registry error returned by a rejected binding.</param>
    /// <param name="expectedCode">The corresponding stable administration error code.</param>
    /// <returns>A task that completes after checking the error mapping.</returns>
    [TestMethod]
    [DataRow(RegistryError.ProjectNotFound, "PROJECT_NOT_FOUND")]
    [DataRow(RegistryError.ProjectBlocked, "PROJECT_BLOCKED")]
    [DataRow(RegistryError.ProjectArchived, "PROJECT_ARCHIVED")]
    [DataRow(RegistryError.Conflict, "CONFLICT")]
    [DataRow(RegistryError.AlreadyExists, "ALREADY_EXISTS")]
    [DataRow(RegistryError.ContextUnbound, "CONTEXT_UNBOUND")]
    [DataRow(RegistryError.ProjectMismatch, "PROJECT_MISMATCH")]
    [DataRow(RegistryError.LastBinding, "LAST_BINDING")]
    public async Task BindAsyncMapsKnownRegistryErrors(RegistryError error, string expectedCode)
    {
        var id = Guid.NewGuid();
        var manager = CreateManager(new ProjectRoute(id, "project", ProjectStatus.Active, Status.Active), error);

        var result = await manager.BindAsync(TestContext, id.ToString("D"), "chat:New");

        Assert.IsFalse(result.Ok);
        Assert.AreEqual(expectedCode, JsonSerializer.SerializeToElement(result.Error!, AdministrationTools.SerializerOptions).GetProperty("code").GetString());
    }

    /// <summary>
    /// Verifies that an unrecognized registry error fails explicitly instead of masquerading as a conflict.
    /// </summary>
    /// <returns>A task that completes after checking the unsupported error.</returns>
    [TestMethod]
    public async Task BindAsyncRejectsUnknownRegistryError()
    {
        var id = Guid.NewGuid();
        var manager = CreateManager(new ProjectRoute(id, "project", ProjectStatus.Active, Status.Active), (RegistryError)int.MaxValue);

        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(
            () => manager.BindAsync(TestContext, id.ToString("D"), "chat:New"));
    }

    /// <summary>
    /// Verifies that a route reassigned during administrative admission cannot mutate the replacement project.
    /// </summary>
    /// <returns>A task completing after verifying the guarded recheck.</returns>
    [TestMethod]
    public async Task AdministrativeMutationRechecksExpectedProjectUnderGuard()
    {
        var id = Guid.NewGuid();
        var replacement = Guid.NewGuid();
        var calls = 0;
        var manager = new ProjectManager(new StubProjectRegistry((_, _) => Task.FromResult<ProjectRoute?>(new ProjectRoute(++calls == 1 ? id : replacement, "project", ProjectStatus.Active, Status.Active))), new ProjectLocks());
        var result = await manager.SetProjectStatusAsync(TestContext, id.ToString("D"), ProjectStatus.Archived);
        Assert.AreEqual(ErrorCode.ProjectMismatch, result.Error!.Code);
        Assert.AreEqual(2, calls);
    }

    #endregion

    #region Private Methods

    private static ProjectManager CreateManager(ProjectRoute? route, RegistryError? bindError = null)
    {
        return new ProjectManager(new StubProjectRegistry((_, _) => Task.FromResult(route), bindError), new ProjectLocks());
    }

    #endregion

    #region Test Classes

    private sealed class StubProjectRegistry(Func<ContextId, CancellationToken, Task<ProjectRoute?>> findRoute, RegistryError? bindError = null) : IProjectRegistry
    {
        #region Static Fields

        #endregion

        #region Private Fields

        #endregion

        #region Test Constructors

        #endregion

        #region Test Preparation

        #endregion

        #region Tests

        /// <inheritdoc />
        public Task<ProjectRoute?> FindRouteAsync(ContextId contextId, CancellationToken cancellationToken = default) => findRoute(contextId, cancellationToken);

        /// <inheritdoc />
        public Task<ProjectAdministrationState?> FindAdministrationStateAsync(Guid projectId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IReadOnlyList<ProjectAdministrationState>> ListAdministrationStatesAsync(int offset, int limit, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<ProjectRouting?> FindByMemoryProjectIdAsync(Guid memoryProjectId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<RegistryChange<ProjectRouting>> CreateAsync(Guid memoryProjectId, string memoryProjectName, ProjectStatus status, ContextId contextId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<ContextBinding?> FindBindingAsync(ContextId contextId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<RegistryChange<ContextBinding>> UnbindAsync(ContextId contextId, Guid projectId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IReadOnlyList<ProjectRouting>> ListProjectsPageAsync(int offset, int limit, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<IReadOnlyList<ContextBinding>> ListBindingsPageAsync(Guid? projectId, int offset, int limit, CancellationToken cancellationToken = default) =>
            bindError.HasValue ? Task.FromResult<IReadOnlyList<ContextBinding>>(Array.Empty<ContextBinding>()) : throw new NotSupportedException();

        /// <inheritdoc />
        public Task<RegistryChange<ContextBinding>> BindAsync(ContextId contextId, Guid projectId, CancellationToken cancellationToken = default) =>
            bindError is { } error ? Task.FromResult(new RegistryChange<ContextBinding>(null, Error: error)) : throw new NotSupportedException();

        /// <inheritdoc />
        public Task<RegistryChange<ProjectRouting>> SetProjectStatusAsync(Guid projectId, ProjectStatus status, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<RegistryChange<ProjectRouting>> SetProjectNameAsync(Guid projectId, string name, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        #endregion

        #region Private Methods

        #endregion

        #region Test Classes

        #endregion
    }

    #endregion
}
