namespace ProjectMemory.Tests.Web;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.Configuration;
using ProjectMemory.Database;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Project;
using ProjectMemory.Routing;
using ProjectMemory.Search;
using ProjectMemory.Tests.Database;
using ProjectMemory.Tools;
using ProjectMemory.Web.Authentication;
using ProjectMemory.Web.Services;
using System;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Verifies UUID administration through the same SQLite, lock and file services as MCP.
/// </summary>
[TestClass]
public sealed class WebAdministrationTests
{
    #region Static Fields

    private const string Password = "test-password-123";
    private const string Context = "local:example";
    private const string Path = "folder/note.md";

    #endregion

    #region Private Fields

    #endregion

    #region Test Constructors

    #endregion

    #region Test Preparation

    #endregion

    #region Tests

    /// <summary>
    /// Verifies that project search uses the same literal case-insensitive paging as MCP and never returns other projects' notes.
    /// </summary>
    /// <returns>A task completing after both search entry points and the selected project have been checked.</returns>
    [TestMethod]
    public async Task WebSearchSharesMcpPagingAndProjectIsolation()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var first = await fixture.CreateProjectAsync("first", Context);
        var second = await fixture.CreateProjectAsync("second", "local:other");
        var (web, manager, files, _, _) = CreateService(fixture);
        var search = fixture.Services.GetRequiredService<RipgrepSearchService>();
        var token = CancellationToken.None;
        const string query = "[Needle]";
        var content = string.Join("\n", Enumerable.Repeat("préface [NEEDLE]", SearchRequest.DefaultPageLimit + 1));
        Assert.IsTrue((await manager.RunWriteAsync(Context, first.MemoryProjectId.ToString(), p => files.Write(p, Path, content, null, token), token)).Ok);
        Assert.IsTrue((await manager.RunWriteAsync(Context, first.MemoryProjectId.ToString(), p => files.Write(p, "plain.md", "Needle", null, token), token)).Ok);
        Assert.IsTrue((await manager.RunWriteAsync("local:other", second.MemoryProjectId.ToString(), p => files.Write(p, "other.md", "[needle]", null, token), token)).Ok);

        var result = await web.SearchNotesAsync(first.MemoryProjectId, query, 0, token);
        Assert.IsTrue(result.Ok);
        var page = result.Data!;
        Assert.AreEqual(first.MemoryProjectId, page.ProjectId);
        Assert.AreEqual(SearchView.Lines, page.View);
        Assert.HasCount(SearchRequest.DefaultPageLimit, page.Matches);
        Assert.IsTrue(page.HasMore);
        Assert.IsTrue(page.Matches.All(hit => hit.Path == Path));
        Assert.AreEqual(1, page.Matches[0].Line);
        Assert.AreEqual("préface [NEEDLE]", page.Matches[0].Excerpt);
        Assert.AreEqual(9, page.Matches[0].Submatches.Single().StartByte);

        var mcp = await search.RunAsync(Context, new SearchRequest(query, string.Empty, null, new(), new(), new()), token);
        Assert.IsTrue(mcp.Ok);
        CollectionAssert.AreEqual(mcp.Data!.Matches.Select(hit => (hit.Path, hit.Line, hit.Excerpt)).ToArray(), page.Matches.Select(hit => (hit.Path, hit.Line, hit.Excerpt)).ToArray());
        var last = await web.SearchNotesAsync(first.MemoryProjectId, query, page.Limit, token);
        Assert.IsTrue(last.Ok);
        Assert.HasCount(1, last.Data!.Matches);
        Assert.AreEqual(page.Limit + 1, last.Data.Matches[0].Line);
        Assert.IsFalse(last.Data.HasMore);
        var other = await web.SearchNotesAsync(second.MemoryProjectId, query, 0, token);
        Assert.IsTrue(other.Ok);
        Assert.HasCount(1, other.Data!.Matches);
        Assert.AreEqual("other.md", other.Data.Matches[0].Path);
        var missing = await web.SearchNotesAsync(first.MemoryProjectId, "not present", 0, token);
        Assert.IsTrue(missing.Ok);
        Assert.HasCount(0, missing.Data!.Matches);
    }

    /// <summary>
    /// Verifies that invalid query text and out-of-range search offsets are refused before a scan is started.
    /// </summary>
    /// <returns>A task completing after the shared request limits are checked.</returns>
    [TestMethod]
    public async Task WebSearchRejectsInvalidRequests()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var project = await fixture.CreateProjectAsync("example", Context);
        var (web, _, _, _, _) = CreateService(fixture);
        var id = project.MemoryProjectId;
        var token = CancellationToken.None;
        Assert.AreEqual(ErrorCode.InvalidArgument, (await web.SearchNotesAsync(id, " ", 0, token)).Error!.Code);
        Assert.AreEqual(ErrorCode.InvalidArgument, (await web.SearchNotesAsync(id, new string('x', SearchRequest.MaximumPatternLength + 1), 0, token)).Error!.Code);
        Assert.AreEqual(ErrorCode.InvalidArgument, (await web.SearchNotesAsync(id, "two\nlines", 0, token)).Error!.Code);
        Assert.AreEqual(ErrorCode.InvalidArgument, (await web.SearchNotesAsync(id, "text", -1, token)).Error!.Code);
        Assert.AreEqual(ErrorCode.InvalidArgument, (await web.SearchNotesAsync(id, "text", SearchRequest.MaximumOffset + 1, token)).Error!.Code);
    }

    /// <summary>
    /// Verifies that a search queued behind an exclusive project operation revalidates a revoked administrator session before reading notes.
    /// </summary>
    /// <returns>A task completing after the queued search is rejected and the project guard is released.</returns>
    [TestMethod]
    public async Task QueuedWebSearchRevalidatesSession()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var project = await fixture.CreateProjectAsync("example", Context);
        var (web, _, _, sessions, principal) = CreateService(fixture);
        var id = project.MemoryProjectId;
        var token = CancellationToken.None;
        var locks = fixture.Services.GetRequiredService<ProjectLocks>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = locks.RunAsync(id, ProjectAccess.Write, async () =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        }, token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var waiting = web.SearchNotesAsync(id, "needle", 0, token);
            Assert.IsFalse(waiting.IsCompleted);
            sessions.Revoke(principal);
            release.TrySetResult();
            await Assert.ThrowsAsync<SecurityException>(() => waiting);
        }
        finally
        {
            release.TrySetResult();
            await holder;
        }
    }

    /// <summary>
    /// Verifies that the web adapter preserves the original hash on unchanged saves and honors MCP write conflicts.
    /// </summary>
    [TestMethod]
    public async Task WebAndMcpUseTheSameRawCas()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var project = await fixture.CreateProjectAsync("example", Context);
        var (web, manager, files, _, _) = CreateService(fixture);
        var id = project.MemoryProjectId;
        var original = await manager.RunWriteAsync(Context, id.ToString(), p => files.Write(p, Path, "\uFEFFa\r\nb\nc", null, CancellationToken.None), CancellationToken.None);
        Assert.IsTrue(original.Ok);
        var read = (await web.ReadAsync(id, Path, CancellationToken.None)).Data!;
        Assert.IsTrue(read.IsComplete);
        Assert.AreEqual(original.Data!.ContentHash, read.ContentHash);
        var unchanged = await web.SaveAsync(id, Path, read.ContentHash, "a\nb\nc", CancellationToken.None);
        Assert.AreEqual(read.ContentHash, unchanged.Data!.ContentHash);
        var changed = await web.SaveAsync(id, Path, read.ContentHash, "a\nb\nd", CancellationToken.None);
        Assert.IsTrue(changed.Ok);
        var mcp = (await manager.RunAsync(Context, p => files.Read(p, Path, 1, MemoryFileStore.MaximumBytes + 1), CancellationToken.None)).Data!;
        Assert.AreEqual("\uFEFFa\nb\nd", mcp.Content);
        Assert.AreEqual(changed.Data!.ContentHash, mcp.ContentHash);
        var agentWrite = await manager.RunWriteAsync(Context, id.ToString(), p => files.Write(p, Path, "agent edit", mcp.ContentHash, CancellationToken.None), CancellationToken.None);
        Assert.IsTrue(agentWrite.Ok);
        var conflict = await web.SaveAsync(id, Path, mcp.ContentHash, "stale edit", CancellationToken.None);
        Assert.AreEqual(ErrorCode.Conflict, conflict.Error!.Code);
        Assert.AreEqual("agent edit", (await web.ReadAsync(id, Path, CancellationToken.None)).Data!.Content);
    }

    /// <summary>
    /// Verifies that web creation produces an empty note in the selected project, rejects invalid paths and never replaces an existing note.
    /// </summary>
    /// <returns>A task completing after MCP visibility and project isolation checks.</returns>
    [TestMethod]
    public async Task WebNoteCreationIsExclusiveAndProjectScoped()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var first = await fixture.CreateProjectAsync("first", Context);
        var second = await fixture.CreateProjectAsync("second", "local:other");
        var (web, manager, files, _, _) = CreateService(fixture);
        var id = first.MemoryProjectId;
        var token = CancellationToken.None;
        Assert.AreEqual(ErrorCode.InvalidPath, (await web.CreateNoteAsync(id, "../note.md", token)).Error!.Code);
        Assert.AreEqual(ErrorCode.InvalidPath, (await web.CreateNoteAsync(id, "note.txt", token)).Error!.Code);
        var created = await web.CreateNoteAsync(id, Path, token);
        Assert.IsTrue(created.Ok);
        Assert.AreEqual(id, created.Data!.ProjectId);
        Assert.AreEqual(Path, created.Data.Path);
        var read = await manager.RunAsync(Context, p => files.Read(p, Path, 1, MemoryFileStore.MaximumBytes + 1), token);
        Assert.IsTrue(read.Ok);
        Assert.IsTrue(read.Data!.IsComplete);
        Assert.AreEqual(string.Empty, read.Data.Content);
        Assert.AreEqual(0, read.Data.TotalBytes);
        Assert.AreEqual(created.Data.ContentHash, read.Data.ContentHash);
        Assert.IsTrue((await manager.RunWriteAsync(Context, id.ToString(), p => files.Write(p, Path, "MCP content", read.Data.ContentHash, token), token)).Ok);
        Assert.AreEqual(ErrorCode.AlreadyExists, (await web.CreateNoteAsync(id, Path, token)).Error!.Code);
        Assert.AreEqual("MCP content", (await web.ReadAsync(id, Path, token)).Data!.Content);
        Assert.IsTrue((await web.CreateNoteAsync(second.MemoryProjectId, Path, token)).Ok);
        Assert.AreEqual(string.Empty, (await web.ReadAsync(second.MemoryProjectId, Path, token)).Data!.Content);
        CollectionAssert.AreEqual(new[] { Path }, (await web.ListNotesAsync(id, token)).Data!);
    }

    /// <summary>
    /// Verifies that web renames and moves preserve raw content and hash, refuse occupied destinations and delete only the selected note.
    /// </summary>
    /// <returns>A task completing after the source, destination and unrelated project have been checked.</returns>
    [TestMethod]
    public async Task WebNoteMoveAndDeletePreserveSharedStorageRules()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var first = await fixture.CreateProjectAsync("first", Context);
        var second = await fixture.CreateProjectAsync("second", "local:other");
        var (web, manager, files, _, _) = CreateService(fixture);
        var id = first.MemoryProjectId;
        var token = CancellationToken.None;
        const string content = "\uFEFFfirst\r\nsecond\nlast";
        const string renamedPath = "folder/renamed.md";
        const string movedPath = "new/sub/renamed.md";
        var original = await manager.RunWriteAsync(Context, id.ToString(), p => files.Write(p, Path, content, null, token), token);
        Assert.IsTrue(original.Ok);
        var hash = original.Data!.ContentHash;
        Assert.IsTrue((await web.CreateNoteAsync(id, "occupied.md", token)).Ok);
        Assert.IsTrue((await web.CreateNoteAsync(second.MemoryProjectId, movedPath, token)).Ok);
        Assert.AreEqual(ErrorCode.AlreadyExists, (await web.MoveNoteAsync(id, Path, "occupied.md", hash, token)).Error!.Code);
        Assert.AreEqual(ErrorCode.InvalidPath, (await web.MoveNoteAsync(id, Path, "../outside.md", hash, token)).Error!.Code);
        Assert.AreEqual(content, (await web.ReadAsync(id, Path, token)).Data!.Content);
        Assert.AreEqual(string.Empty, (await web.ReadAsync(id, "occupied.md", token)).Data!.Content);
        var renamed = await web.MoveNoteAsync(id, Path, renamedPath, hash, token);
        Assert.IsTrue(renamed.Ok);
        Assert.AreEqual(renamedPath, renamed.Data!.Path);
        Assert.AreEqual(hash, renamed.Data.ContentHash);
        Assert.AreEqual(ErrorCode.MemoryNotFound, (await web.ReadAsync(id, Path, token)).Error!.Code);
        var moved = await web.MoveNoteAsync(id, renamedPath, movedPath, hash, token);
        Assert.IsTrue(moved.Ok);
        Assert.AreEqual(id, moved.Data!.ProjectId);
        Assert.AreEqual(movedPath, moved.Data.Path);
        Assert.AreEqual(hash, moved.Data.ContentHash);
        var read = await manager.RunAsync(Context, p => files.Read(p, movedPath, 1, MemoryFileStore.MaximumBytes + 1), token);
        Assert.IsTrue(read.Ok);
        Assert.AreEqual(content, read.Data!.Content);
        Assert.AreEqual(hash, read.Data.ContentHash);
        Assert.AreEqual(ErrorCode.MemoryNotFound, (await web.ReadAsync(id, renamedPath, token)).Error!.Code);
        CollectionAssert.AreEquivalent(new[] { "occupied.md", movedPath }, (await web.ListNotesAsync(id, token)).Data!);
        var deleted = await web.DeleteNoteAsync(id, movedPath, hash, token);
        Assert.IsTrue(deleted.Ok);
        Assert.AreEqual(hash, deleted.Data!.ContentHash);
        Assert.AreEqual(ErrorCode.MemoryNotFound, (await web.ReadAsync(id, movedPath, token)).Error!.Code);
        CollectionAssert.AreEqual(new[] { "occupied.md" }, (await web.ListNotesAsync(id, token)).Data!);
        Assert.AreEqual(string.Empty, (await web.ReadAsync(second.MemoryProjectId, movedPath, token)).Data!.Content);
    }

    /// <summary>
    /// Verifies that invalid hashes and stale web move or delete requests cannot modify a note changed through MCP.
    /// </summary>
    /// <returns>A task completing after the intervening bytes and the unchanged tree have been checked.</returns>
    [TestMethod]
    public async Task WebNoteMutationsRejectStaleAndInvalidHashes()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var project = await fixture.CreateProjectAsync("example", Context);
        var (web, manager, files, _, _) = CreateService(fixture);
        var id = project.MemoryProjectId;
        var token = CancellationToken.None;
        var created = await web.CreateNoteAsync(id, Path, token);
        Assert.IsTrue(created.Ok);
        var hash = created.Data!.ContentHash;
        Assert.IsTrue((await manager.RunWriteAsync(Context, id.ToString(), p => files.Write(p, Path, "MCP edit", hash, token), token)).Ok);
        Assert.AreEqual(ErrorCode.InvalidArgument, (await web.MoveNoteAsync(id, Path, "moved.md", "bad", token)).Error!.Code);
        Assert.AreEqual(ErrorCode.InvalidArgument, (await web.DeleteNoteAsync(id, Path, "bad", token)).Error!.Code);
        Assert.AreEqual(ErrorCode.Conflict, (await web.MoveNoteAsync(id, Path, "moved.md", hash, token)).Error!.Code);
        Assert.AreEqual(ErrorCode.Conflict, (await web.DeleteNoteAsync(id, Path, hash, token)).Error!.Code);
        Assert.AreEqual("MCP edit", (await web.ReadAsync(id, Path, token)).Data!.Content);
        CollectionAssert.AreEqual(new[] { Path }, (await web.ListNotesAsync(id, token)).Data!);
    }

    /// <summary>
    /// Verifies that a session revoked while a web note mutation awaits exclusive admission cannot create, move or delete a note.
    /// </summary>
    /// <param name="operation">The queued note operation.</param>
    /// <returns>A task completing after the rejected mutation and preserved content are verified.</returns>
    [TestMethod]
    [DataRow("create")]
    [DataRow("move")]
    [DataRow("delete")]
    public async Task QueuedWebNoteMutationRevalidatesSession(string operation)
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var project = await fixture.CreateProjectAsync("example", Context);
        var (web, manager, files, sessions, principal) = CreateService(fixture);
        var id = project.MemoryProjectId;
        var token = CancellationToken.None;
        var original = await manager.RunWriteAsync(Context, id.ToString(), p => files.Write(p, Path, "original", null, token), token);
        Assert.IsTrue(original.Ok);
        var hash = original.Data!.ContentHash;
        var locks = fixture.Services.GetRequiredService<ProjectLocks>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = locks.RunAsync(id, ProjectAccess.Write, async () =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        }, token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var waiting = operation switch
            {
                "create" => web.CreateNoteAsync(id, "created.md", token),
                "move" => web.MoveNoteAsync(id, Path, "moved.md", hash, token),
                "delete" => web.DeleteNoteAsync(id, Path, hash, token),
                _ => throw new ArgumentOutOfRangeException(nameof(operation))
            };
            Assert.IsFalse(waiting.IsCompleted);
            sessions.Revoke(principal);
            release.TrySetResult();
            await Assert.ThrowsAsync<SecurityException>(() => waiting);
            var read = await manager.RunAsync(Context, p => files.Read(p, Path, 1, MemoryFileStore.MaximumBytes + 1), token);
            Assert.AreEqual(hash, read.Data!.ContentHash);
            CollectionAssert.AreEqual(new[] { Path }, (await manager.RunAsync(Context, p => files.ListAllPaths(p, token), token)).Data!);
        }
        finally
        {
            release.TrySetResult();
            await holder;
        }
    }

    /// <summary>
    /// Verifies that binding removal is owner-pinned, cannot remove the last active binding and remains visible to MCP.
    /// </summary>
    [TestMethod]
    public async Task BindingAdministrationUsesExactOwnership()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var first = await fixture.CreateProjectAsync("first", Context);
        var second = await fixture.CreateProjectAsync("second", "local:other");
        var (web, _, _, _, _) = CreateService(fixture);
        Assert.AreEqual(ErrorCode.LastBinding, (await web.ChangeBindingAsync(first.MemoryProjectId, Context, true, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.Conflict, (await web.ChangeBindingAsync(first.MemoryProjectId, "local:other", false, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectMismatch, (await web.ChangeBindingAsync(first.MemoryProjectId, "local:other", true, CancellationToken.None)).Error!.Code);
        Assert.IsTrue((await web.ChangeBindingAsync(first.MemoryProjectId, "chat:Example", false, CancellationToken.None)).Ok);
        Assert.IsTrue((await web.ChangeBindingAsync(first.MemoryProjectId, Context, true, CancellationToken.None)).Ok);
        var projects = fixture.Services.GetRequiredService<ProjectManager>();
        Assert.AreEqual(ErrorCode.ContextUnbound, (await projects.ResolveAsync(Context)).Error!.Code);
        Assert.AreEqual(first.MemoryProjectId, (await fixture.Registry.FindRouteAsync(DatabaseFixture.ParseContext("chat:Example")))!.MemoryProjectId);
        Assert.AreEqual(second.MemoryProjectId, (await fixture.Registry.FindRouteAsync(DatabaseFixture.ParseContext("local:other")))!.MemoryProjectId);
        Assert.HasCount(1, (await web.ListBindingsAsync(first.MemoryProjectId, CancellationToken.None)).Data!);
    }

    /// <summary>
    /// Verifies that web creation validates the exact context and unique name and creates a project with its initial binding atomically.
    /// </summary>
    /// <returns>A task completing after validation and MCP visibility checks.</returns>
    [TestMethod]
    public async Task WebCreationUsesAtomicInitialBinding()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var (web, _, _, _, _) = CreateService(fixture);
        var projects = fixture.Services.GetRequiredService<ProjectManager>();
        Assert.AreEqual(ErrorCode.InvalidArgument, (await web.CreateProjectAsync(" ", Context, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.InvalidContext, (await web.CreateProjectAsync("example", "local: invalid", CancellationToken.None)).Error!.Code);
        Assert.IsEmpty((await web.ListProjectsAsync(0, CancellationToken.None)).Data!);
        var created = await web.CreateProjectAsync("example", Context, CancellationToken.None);
        Assert.IsTrue(created.Ok);
        var id = created.Data!.ProjectId;
        Assert.AreNotEqual(Guid.Empty, id);
        Assert.AreEqual(ProjectStatus.Active, created.Data.Status);
        Assert.AreEqual(Context, created.Data.Bindings.Single().ContextId);
        Assert.IsTrue(created.Data.Bindings.Single().Active);
        Assert.AreEqual(id, (await projects.ResolveAsync(Context)).Data!.ProjectId);
        Assert.AreEqual(ErrorCode.Conflict, (await web.CreateProjectAsync("another", Context, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.AlreadyExists, (await web.CreateProjectAsync("example", "local:unused", CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ContextUnbound, (await projects.ResolveAsync("local:unused")).Error!.Code);
        Assert.AreEqual(id, (await web.ListProjectsAsync(0, CancellationToken.None)).Data!.Single().MemoryProjectId);
    }

    /// <summary>
    /// Verifies that a selected project can be refreshed by UUID after MCP lifecycle changes even when absent from the current inventory page.
    /// </summary>
    /// <returns>A task completing after rename, archive, reactivation and deletion are observed.</returns>
    [TestMethod]
    public async Task SelectedProjectRefreshObservesExternalLifecycleChanges()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var project = await fixture.CreateProjectAsync("example", Context);
        var (web, _, _, _, _) = CreateService(fixture);
        var projects = fixture.Services.GetRequiredService<ProjectManager>();
        var id = project.MemoryProjectId;
        var token = CancellationToken.None;
        Assert.IsEmpty((await web.ListProjectsAsync(WebAdminService.ProjectPageSize, token)).Data!);
        Assert.AreEqual(id, (await web.GetProjectAsync(id, token)).Data!.MemoryProjectId);
        Assert.IsTrue((await projects.RenameProjectAsync(Context, id.ToString(), "renamed", token)).Ok);
        Assert.AreEqual("renamed", (await web.GetProjectAsync(id, token)).Data!.MemoryProjectName);
        Assert.IsTrue((await projects.SetProjectStatusAsync(Context, id.ToString(), ProjectStatus.Archived, token)).Ok);
        Assert.AreEqual(ProjectStatus.Archived, (await web.GetProjectAsync(id, token)).Data!.Status);
        Assert.IsTrue((await projects.SetProjectStatusAsync(Context, id.ToString(), ProjectStatus.Active, token)).Ok);
        Assert.AreEqual(ProjectStatus.Active, (await web.GetProjectAsync(id, token)).Data!.Status);
        Assert.IsTrue((await fixture.Services.GetRequiredService<ProjectDeletion>().DeleteAsync(Context, id.ToString(), token)).Ok);
        Assert.AreEqual(ErrorCode.ProjectNotFound, (await web.GetProjectAsync(id, token)).Error!.Code);
    }

    /// <summary>
    /// Verifies that web rename, archive and reactivation share MCP lifecycle rules without changing project identity, bindings or raw note bytes.
    /// </summary>
    /// <returns>A task completing after both access paths observe each lifecycle transition.</returns>
    [TestMethod]
    public async Task WebLifecyclePreservesIdentityBindingsAndNotes()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var first = await fixture.CreateProjectAsync("first", Context);
        var other = await fixture.CreateProjectAsync("other", "local:other");
        var (web, manager, files, _, _) = CreateService(fixture);
        var projects = fixture.Services.GetRequiredService<ProjectManager>();
        var id = first.MemoryProjectId;
        var original = await manager.RunWriteAsync(Context, id.ToString(), p => files.Write(p, Path, "a\r\nb", null, CancellationToken.None), CancellationToken.None);
        Assert.IsTrue(original.Ok);
        Assert.IsTrue((await web.ChangeBindingAsync(id, "chat:Example", false, CancellationToken.None)).Ok);
        Assert.AreEqual(ErrorCode.InvalidArgument, (await web.RenameProjectAsync(id, " ", CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.AlreadyExists, (await web.RenameProjectAsync(id, "other", CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectNotFound, (await web.RenameProjectAsync(Guid.NewGuid(), "missing", CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.InvalidArgument, (await web.SetProjectStatusAsync(id, (ProjectStatus)int.MaxValue, CancellationToken.None)).Error!.Code);
        var renamed = await web.RenameProjectAsync(id, "renamed", CancellationToken.None);
        Assert.IsTrue(renamed.Ok);
        Assert.AreEqual(id, renamed.Data!.MemoryProjectId);
        Assert.AreEqual("renamed", (await projects.ResolveAsync(Context)).Data!.ProjectName);
        var archived = await web.SetProjectStatusAsync(id, ProjectStatus.Archived, CancellationToken.None);
        Assert.IsTrue(archived.Ok);
        Assert.AreEqual(ProjectStatus.Archived, archived.Data!.Status);
        Assert.AreEqual(ProjectStatus.Archived, (await projects.ResolveAsync("chat:Example")).Data!.Status);
        Assert.AreEqual(ErrorCode.ProjectArchived, (await web.ReadAsync(id, Path, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectArchived, (await manager.RunAsync(Context, p => files.Read(p, Path, 1, MemoryFileStore.MaximumBytes + 1), CancellationToken.None)).Error!.Code);
        Assert.IsTrue((await web.RenameProjectAsync(id, "archived-name", CancellationToken.None)).Ok);
        Assert.HasCount(2, (await web.ListBindingsAsync(id, CancellationToken.None)).Data!);
        var active = await web.SetProjectStatusAsync(id, ProjectStatus.Active, CancellationToken.None);
        Assert.IsTrue(active.Ok);
        Assert.AreEqual(ProjectStatus.Active, active.Data!.Status);
        Assert.AreEqual(id, active.Data.MemoryProjectId);
        Assert.AreEqual("archived-name", (await projects.ResolveAsync(Context)).Data!.ProjectName);
        var note = await web.ReadAsync(id, Path, CancellationToken.None);
        Assert.IsTrue(note.Ok);
        Assert.AreEqual(original.Data!.ContentHash, note.Data!.ContentHash);
        Assert.AreEqual("a\r\nb", note.Data.Content);
        Assert.AreEqual(other.MemoryProjectId, (await projects.ResolveAsync("local:other")).Data!.ProjectId);
    }

    /// <summary>
    /// Verifies that permanent web deletion checks the current exact name and immutable UUID, then removes only the intended project's notes and bindings.
    /// </summary>
    /// <param name="archived">Whether the project is archived before deletion.</param>
    /// <returns>A task completing after deletion and unrelated-project isolation checks.</returns>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task WebDeletionRequiresCurrentNameAndRemovesOnlySelectedProject(bool archived)
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var first = await fixture.CreateProjectAsync("first", Context);
        var other = await fixture.CreateProjectAsync("other", "local:other");
        var (web, manager, files, _, _) = CreateService(fixture);
        var projects = fixture.Services.GetRequiredService<ProjectManager>();
        var id = first.MemoryProjectId;
        Assert.IsTrue((await manager.RunWriteAsync(Context, id.ToString(), p => files.Write(p, Path, "delete me", null, CancellationToken.None), CancellationToken.None)).Ok);
        Assert.IsTrue((await manager.RunWriteAsync("local:other", other.MemoryProjectId.ToString(), p => files.Write(p, Path, "keep me", null, CancellationToken.None), CancellationToken.None)).Ok);
        Assert.IsTrue((await web.ChangeBindingAsync(id, "chat:Example", false, CancellationToken.None)).Ok);
        Assert.AreEqual(ErrorCode.Conflict, (await web.DeleteProjectAsync(id, "First", CancellationToken.None)).Error!.Code);
        Assert.IsTrue((await projects.RenameProjectAsync(Context, id.ToString(), "renamed")).Ok);
        Assert.AreEqual(ErrorCode.Conflict, (await web.DeleteProjectAsync(id, "first", CancellationToken.None)).Error!.Code);
        Assert.AreEqual("delete me", (await web.ReadAsync(id, Path, CancellationToken.None)).Data!.Content);
        Assert.HasCount(2, (await web.ListBindingsAsync(id, CancellationToken.None)).Data!);
        if (archived)
        {
            Assert.IsTrue((await web.SetProjectStatusAsync(id, ProjectStatus.Archived, CancellationToken.None)).Ok);
        }

        var deleted = await web.DeleteProjectAsync(id, "renamed", CancellationToken.None);
        Assert.IsTrue(deleted.Ok);
        Assert.IsTrue(deleted.Data!.Deleted);
        Assert.AreEqual(id, deleted.Data.ProjectId);
        Assert.IsFalse(Directory.Exists(System.IO.Path.Combine(fixture.Root, "projects", id.ToString("D"))));
        Assert.IsFalse(Directory.Exists(System.IO.Path.Combine(fixture.Root, "quarantine", id.ToString("D"))));
        Assert.AreEqual(ErrorCode.ContextUnbound, (await projects.ResolveAsync(Context)).Error!.Code);
        Assert.AreEqual(ErrorCode.ContextUnbound, (await projects.ResolveAsync("chat:Example")).Error!.Code);
        Assert.AreEqual(other.MemoryProjectId, (await web.ListProjectsAsync(0, CancellationToken.None)).Data!.Single().MemoryProjectId);
        Assert.AreEqual("keep me", (await web.ReadAsync(other.MemoryProjectId, Path, CancellationToken.None)).Data!.Content);
        var replacement = await web.CreateProjectAsync("renamed", Context, CancellationToken.None);
        Assert.IsTrue(replacement.Ok);
        Assert.AreNotEqual(id, replacement.Data!.ProjectId);
        Assert.AreEqual(ErrorCode.ProjectNotFound, (await web.DeleteProjectAsync(id, "renamed", CancellationToken.None)).Error!.Code);
        Assert.AreEqual(replacement.Data.ProjectId, (await projects.ResolveAsync(Context)).Data!.ProjectId);
    }

    /// <summary>
    /// Verifies that session revocation while a lifecycle mutation waits for project admission prevents the mutation.
    /// </summary>
    /// <param name="delete">Whether to queue permanent deletion instead of a rename.</param>
    /// <returns>A task completing after the waiting mutation is rejected and the project remains unchanged.</returns>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task QueuedWebLifecycleMutationRevalidatesSession(bool delete)
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var project = await fixture.CreateProjectAsync("example", Context);
        var (web, _, _, sessions, principal) = CreateService(fixture);
        var locks = fixture.Services.GetRequiredService<ProjectLocks>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = locks.RunAsync(project.MemoryProjectId, ProjectAccess.Write, async () =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        }, CancellationToken.None);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Task waiting = delete ? web.DeleteProjectAsync(project.MemoryProjectId, "example", CancellationToken.None) : web.RenameProjectAsync(project.MemoryProjectId, "renamed", CancellationToken.None);
            Assert.IsFalse(waiting.IsCompleted);
            sessions.Revoke(principal);
            release.TrySetResult();
            await Assert.ThrowsAsync<SecurityException>(() => waiting);
            Assert.AreEqual("example", (await fixture.Registry.FindByMemoryProjectIdAsync(project.MemoryProjectId))!.MemoryProjectName);
            Assert.IsFalse((await fixture.Registry.FindAdministrationStateAsync(project.MemoryProjectId))!.DeletionPending);
        }
        finally
        {
            release.TrySetResult();
            await holder;
        }
    }

    /// <summary>
    /// Verifies that an interrupted web deletion persists the existing access block and can be recovered by the context-scoped deletion service.
    /// </summary>
    /// <returns>A task completing after the durable intent and recovery have been verified.</returns>
    [TestMethod]
    public async Task InterruptedWebDeletionUsesExistingRecoveryWorkflow()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var project = await fixture.CreateProjectAsync("example", Context);
        var projects = fixture.Services.GetRequiredService<ProjectManager>();
        var locks = fixture.Services.GetRequiredService<ProjectLocks>();
        var files = fixture.Services.GetRequiredService<MemoryFileStore>();
        var factory = fixture.Services.GetRequiredService<IDbContextFactory<ProjectMemoryDbContext>>();
        var deletion = new ProjectDeletion(factory, projects, locks, files, NullLogger<ProjectDeletion>.Instance, point =>
        {
            if (point == LifecycleCheckpoint.IntentCommitted)
                throw new IOException("Isolated deletion interruption.");
        });
        var (web, manager, _, _, _) = CreateService(fixture, deletion);
        var id = project.MemoryProjectId;
        Assert.IsTrue((await manager.RunWriteAsync(Context, id.ToString(), p => files.Write(p, Path, "pending", null, CancellationToken.None), CancellationToken.None)).Ok);
        Assert.AreEqual(ErrorCode.RecoveryRequired, (await web.DeleteProjectAsync(id, "example", CancellationToken.None)).Error!.Code);
        var blocked = (await web.ListProjectsAsync(0, CancellationToken.None)).Data!.Single();
        Assert.IsTrue(blocked.DeletionPending);
        Assert.AreEqual(ProjectStatus.Archived, blocked.Status);
        Assert.AreEqual(blocked, (await web.GetProjectAsync(id, CancellationToken.None)).Data);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.RenameProjectAsync(id, "other", CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.SetProjectStatusAsync(id, ProjectStatus.Active, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.DeleteProjectAsync(id, "example", CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await projects.ResolveAsync(Context)).Error!.Code);
        Assert.IsTrue(File.Exists(System.IO.Path.Combine(fixture.Root, "projects", id.ToString("D"), Path)));
        var recovered = await fixture.Services.GetRequiredService<ProjectDeletion>().DeleteAsync(Context, id.ToString(), CancellationToken.None);
        Assert.IsTrue(recovered.Ok);
        Assert.IsEmpty((await web.ListProjectsAsync(0, CancellationToken.None)).Data!);
        Assert.AreEqual(ErrorCode.ContextUnbound, (await projects.ResolveAsync(Context)).Error!.Code);
        Assert.IsFalse(Directory.Exists(System.IO.Path.Combine(fixture.Root, "projects", id.ToString("D"))));
    }

    /// <summary>
    /// Verifies that archive blocks note access while pending deletion also blocks binding and lifecycle administration.
    /// </summary>
    /// <returns>A task completing after all blocked UUID operations are checked.</returns>
    [TestMethod]
    public async Task LifecycleGuardAppliesToUuidAccess()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var project = await fixture.CreateProjectAsync("example", Context);
        var id = project.MemoryProjectId;
        var (web, _, _, _, _) = CreateService(fixture);
        var created = await web.CreateNoteAsync(id, Path, CancellationToken.None);
        Assert.IsTrue(created.Ok);
        var hash = created.Data!.ContentHash;
        await fixture.Registry.SetProjectStatusAsync(id, ProjectStatus.Archived);
        Assert.AreEqual(ErrorCode.ProjectArchived, (await web.ListNotesAsync(id, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectArchived, (await web.SearchNotesAsync(id, "text", 0, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectArchived, (await web.CreateNoteAsync(id, "new.md", CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectArchived, (await web.MoveNoteAsync(id, Path, "new.md", hash, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectArchived, (await web.DeleteNoteAsync(id, Path, hash, CancellationToken.None)).Error!.Code);
        Assert.IsTrue((await web.ListBindingsAsync(id, CancellationToken.None)).Ok);
        await using (var context = fixture.CreateContext())
        {
            await context.RoutingProjects.Where(row => row.MemoryProjectId == id).ExecuteUpdateAsync(update => update.SetProperty(row => row.DeletionPending, true));
        }

        Assert.IsTrue((await web.ListProjectsAsync(0, CancellationToken.None)).Data!.Single().DeletionPending);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.ListBindingsAsync(id, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.ChangeBindingAsync(id, "chat:new", false, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.ReadAsync(id, Path, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.SearchNotesAsync(id, "text", 0, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.RenameProjectAsync(id, "blocked", CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.SetProjectStatusAsync(id, ProjectStatus.Active, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.DeleteProjectAsync(id, "example", CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.CreateNoteAsync(id, "new.md", CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.MoveNoteAsync(id, Path, "new.md", hash, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectBlocked, (await web.DeleteNoteAsync(id, Path, hash, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectNotFound, (await web.ListNotesAsync(Guid.NewGuid(), CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectNotFound, (await web.SearchNotesAsync(Guid.NewGuid(), "text", 0, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectNotFound, (await web.CreateNoteAsync(Guid.NewGuid(), Path, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectNotFound, (await web.MoveNoteAsync(Guid.NewGuid(), Path, "new.md", hash, CancellationToken.None)).Error!.Code);
        Assert.AreEqual(ErrorCode.ProjectNotFound, (await web.DeleteNoteAsync(Guid.NewGuid(), Path, hash, CancellationToken.None)).Error!.Code);
    }

    /// <summary>
    /// Verifies that a revoked circuit cannot list or mutate even while retaining its earlier authenticated principal.
    /// </summary>
    /// <returns>A task completing after the rejected operations leave registry state unchanged.</returns>
    [TestMethod]
    public async Task RevokedCircuitCannotUseAdministration()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var project = await fixture.CreateProjectAsync("example", Context);
        var (web, _, _, sessions, principal) = CreateService(fixture);
        var created = await web.CreateNoteAsync(project.MemoryProjectId, Path, CancellationToken.None);
        Assert.IsTrue(created.Ok);
        var hash = created.Data!.ContentHash;
        sessions.Revoke(principal);
        await Assert.ThrowsAsync<SecurityException>(() => web.ListProjectsAsync(0, CancellationToken.None));
        await Assert.ThrowsAsync<SecurityException>(() => web.GetProjectAsync(project.MemoryProjectId, CancellationToken.None));
        await Assert.ThrowsAsync<SecurityException>(() => web.SearchNotesAsync(project.MemoryProjectId, "text", 0, CancellationToken.None));
        await Assert.ThrowsAsync<SecurityException>(() => web.ChangeBindingAsync(project.MemoryProjectId, "chat:new", false, CancellationToken.None));
        await Assert.ThrowsAsync<SecurityException>(() => web.CreateProjectAsync("new", "chat:new", CancellationToken.None));
        await Assert.ThrowsAsync<SecurityException>(() => web.RenameProjectAsync(project.MemoryProjectId, "renamed", CancellationToken.None));
        await Assert.ThrowsAsync<SecurityException>(() => web.SetProjectStatusAsync(project.MemoryProjectId, ProjectStatus.Archived, CancellationToken.None));
        await Assert.ThrowsAsync<SecurityException>(() => web.DeleteProjectAsync(project.MemoryProjectId, "example", CancellationToken.None));
        await Assert.ThrowsAsync<SecurityException>(() => web.CreateNoteAsync(project.MemoryProjectId, "new.md", CancellationToken.None));
        await Assert.ThrowsAsync<SecurityException>(() => web.MoveNoteAsync(project.MemoryProjectId, Path, "new.md", hash, CancellationToken.None));
        await Assert.ThrowsAsync<SecurityException>(() => web.DeleteNoteAsync(project.MemoryProjectId, Path, hash, CancellationToken.None));
        Assert.IsNull(await fixture.Registry.FindBindingAsync(DatabaseFixture.ParseContext("chat:new")));
    }

    #endregion

    #region Private Methods

    private static (WebAdminService Web, MemoryManager Manager, MemoryFileStore Files, AdminSessions Sessions, ClaimsPrincipal Principal) CreateService(DatabaseFixture fixture, ProjectDeletion? deletion = null)
    {
        var projects = fixture.Services.GetRequiredService<ProjectManager>();
        var manager = fixture.Services.GetRequiredService<MemoryManager>();
        var files = fixture.Services.GetRequiredService<MemoryFileStore>();
        var sessions = new AdminSessions(Options.Create(new ProjectMemoryOptions { AdminPassword = Password }), TimeProvider.System);
        var principal = sessions.SignIn(Password).Principal!;
        deletion ??= fixture.Services.GetRequiredService<ProjectDeletion>();
        var search = fixture.Services.GetRequiredService<RipgrepSearchService>();
        var web = new WebAdminService(new TestAuthentication(principal), sessions, projects, deletion, manager, files, search, NullLogger<WebAdminService>.Instance);
        return (web, manager, files, sessions, principal);
    }

    #endregion

    #region Test Classes

    private sealed class TestAuthentication(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        /// <inheritdoc />
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(principal));
    }

    #endregion
}
