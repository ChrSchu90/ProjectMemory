namespace ProjectMemory.Tests.Tools;

using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Project;
using ProjectMemory.Routing;
using ProjectMemory.Tests.Hosting;
using ProjectMemory.Tools;

/// <summary>
/// Exercises the complete memory contract against isolated HTTP hosts, SQLite and real directories.
/// </summary>
[TestClass]
public sealed class MemoryToolsTests : ServerHostTestBase
{
    #region Static Fields

    private const string Context = "chat:Alpha";
    private const string Note = "Sub Folder/Nested/Case.md";

    #endregion

    #region Private Fields

    #endregion

    #region Test Constructors

    #endregion

    #region Test Preparation

    #endregion

    #region Tests

    /// <summary>
    /// Verifies that a move requires the original project and hash, preserves both projects on rejection and publishes only the new path on success.
    /// </summary>
    /// <returns>A task completing after checking MCP results, routing and unchanged note bytes.</returns>
    [TestMethod]
    public async Task MoveMemoryChecksScopeAndHash()
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        var id = await ProjectAsync(client, Context);
        const string otherContext = "chat:MoveOther";
        var otherId = await ProjectAsync(client, otherContext);
        const string content = "\uFEFFmove me\r\nlast";
        var hash = await CreateAsync(client, Context, id, content);
        var otherHash = await CreateAsync(client, otherContext, otherId, content);
        Assert.AreEqual(hash, otherHash);
        const string destination = "moved/new.md";
        var arguments = new { context_id = Context, expected_project_id = id, expected_content_hash = hash, path = Note, new_path = destination };
        await CallToolAsync(client, "move_memory", arguments with { expected_project_id = otherId }, error: "PROJECT_MISMATCH");
        await CallToolAsync(client, "move_memory", arguments with { expected_content_hash = new string('0', 64) }, error: "CONFLICT");
        await CallToolAsync(client, "move_memory", arguments with { context_id = "chat:UnboundMove" }, error: "CONTEXT_UNBOUND");
        await CallToolAsync(client, "move_memory", new { arguments.context_id, arguments.expected_project_id, arguments.expected_content_hash, arguments.path }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "archive_project", new { context_id = Context, expected_project_id = id });
        await CallToolAsync(client, "move_memory", arguments, error: "PROJECT_ARCHIVED");
        await CallToolAsync(client, "reactivate_project", new { context_id = Context, expected_project_id = id });
        Assert.AreEqual(hash, HashFrom(await CallToolAsync(client, "read_memory", new { context_id = Context, path = Note })));
        await CallToolAsync(client, "read_memory", new { context_id = Context, path = destination }, error: "MEMORY_NOT_FOUND");
        var unchanged = await CallToolAsync(client, "move_memory", arguments with { new_path = Note });
        Assert.AreEqual(Note, unchanged.GetProperty("data").GetProperty("path").GetString());
        var moved = await CallToolAsync(client, "move_memory", arguments);
        Assert.AreEqual(id, ProjectIdFrom(moved));
        Assert.AreEqual(destination, moved.GetProperty("data").GetProperty("path").GetString());
        Assert.AreEqual(hash, HashFrom(moved));
        var listed = await CallToolAsync(client, "list_memories", new { context_id = Context });
        Assert.AreEqual(destination, listed.GetProperty("data").GetProperty("paths").EnumerateArray().Single().GetString());
        await CallToolAsync(client, "read_memory", new { context_id = Context, path = Note }, error: "MEMORY_NOT_FOUND");
        var read = await CallToolAsync(client, "read_memory", new { context_id = Context, path = destination });
        Assert.AreEqual(content, read.GetProperty("data").GetProperty("content").GetString());
        Assert.AreEqual(hash, HashFrom(read));
        Assert.AreEqual(otherHash, HashFrom(await CallToolAsync(client, "read_memory", new { context_id = otherContext, path = Note })));
        await CallToolAsync(client, "read_memory", new { context_id = otherContext, path = destination }, error: "MEMORY_NOT_FOUND");
        await CallToolAsync(client, "move_memory", arguments, error: "MEMORY_NOT_FOUND");
    }

    /// <summary>
    /// Verifies that two authorized reads of the same file overlap and binding waits for both.
    /// </summary>
    /// <returns>The parallel MCP and registry verification.</returns>
    [TestMethod]
    public async Task SameFileReadersOverlap()
    {
        using var release = new ManualResetEventSlim();
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readers = 0;
        await using var host = await StartWithCheckpointAsync(point =>
        {
            if (point != LifecycleCheckpoint.Reading)
                return;
            if (Interlocked.Increment(ref readers) == 2)
            {
                both.SetResult();
            }

            Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(15)));
        });
        using var client = host.CreateClient();
        var id = await ProjectAsync(client, Context);
        var hash = await CreateAsync(client, Context, id, "parallel");
        Task<JsonElement> ReadAsync() => CallToolAsync(client, "read_memory", new { context_id = Context, path = Note });
        var reads = Task.WhenAll(ReadAsync(), ReadAsync());
        try
        {
            await both.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var list = await CallToolAsync(client, "list_memories", new { context_id = Context }).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(Note, list.GetProperty("data").GetProperty("paths")[0].GetString());
            var search = await CallToolAsync(client, "search_memories", new { context_id = Context, query = "parallel" }).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(Note, search.GetProperty("data").GetProperty("matches")[0].GetProperty("path").GetString());
            var bind = host.Services.GetRequiredService<ProjectManager>().BindAsync(Context, id, "local:alias");
            Assert.IsFalse(bind.IsCompleted);
            release.Set();
            Assert.IsTrue((await bind).Ok);
            foreach (var read in await reads)
            {
                Assert.AreEqual(hash, HashFrom(read));
            }
        }
        finally
        {
            release.Set();
        }
    }

    /// <summary>
    /// Verifies that a waiting writer precedes later readers, cancellation removes a waiter,
    /// and an unrelated project proceeds while the first project is occupied.
    /// </summary>
    /// <returns>The asynchronous queue verification.</returns>
    [TestMethod]
    public async Task ProjectQueueAdmitsInOrder()
    {
        var locks = new ProjectLocks();
        var id = Guid.NewGuid();
        var reader = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = locks.RunAsync(id, ProjectAccess.Read, () => reader.Task, default);
        using var cancelled = new CancellationTokenSource();
        var abandoned = locks.RunAsync(id, ProjectAccess.Write, () => Task.FromResult(0), cancelled.Token);
        var exclusive = locks.RunAsync(id, ProjectAccess.Write, () =>
        {
            writing.SetResult();
            return writer.Task;
        }, CancellationToken.None);
        var last = locks.RunAsync(id, ProjectAccess.Read, () => Task.FromResult(3), default);
        await cancelled.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => abandoned);
        Assert.IsFalse(writing.Task.IsCompleted);
        Assert.IsFalse(last.IsCompleted);
        Assert.AreEqual(4, await locks.RunAsync(Guid.NewGuid(), ProjectAccess.Write, () => Task.FromResult(4), default));
        reader.SetResult(1);
        await writing.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsFalse(last.IsCompleted);
        writer.SetException(new IOException("injected"));
        await Assert.ThrowsExactlyAsync<IOException>(() => exclusive);
        Assert.AreEqual(1, await first);
        Assert.AreEqual(3, await last.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    /// <summary>
    /// Verifies that navigation observes live nested files, stable pages and literal search results.
    /// </summary>
    /// <returns>A task that completes after verifying the workflow through MCP.</returns>
    [TestMethod]
    public async Task NavigationReadsLiveSubtree()
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        var id = await ProjectAsync(client, Context);
        var root = Path.Combine(host.Root, "projects", id);
        var list = new { context_id = Context, folder = "Notes", limit = 1 };
        var search = new { list.context_id, list.folder, output = new { list.limit }, query = "C++ [x].*" };
        var empty = await CallToolAsync(client, "list_memories", new { list.context_id });
        Assert.AreEqual(id, ProjectIdFrom(empty));
        Assert.AreEqual(0, empty.GetProperty("data").GetProperty("paths").GetArrayLength());
        var emptySearch = await CallToolAsync(client, "search_memories", new { list.context_id, search.query });
        Assert.AreEqual(id, ProjectIdFrom(emptySearch));
        Assert.AreEqual(0, emptySearch.GetProperty("data").GetProperty("matches").GetArrayLength());
        Assert.IsFalse(Directory.Exists(root));
        await CallToolAsync(client, "list_memories", list, error: "MEMORY_NOT_FOUND");

        await CallToolAsync(client, "create_memory", new { list.context_id, expected_project_id = id, path = "Outside.md", content = search.query });
        var nested = await CallToolAsync(client, "create_memory", new { list.context_id, expected_project_id = id, path = "Notes/deep/new.md", content = "Second file: " + search.query });
        var first = await CallToolAsync(client, "create_memory", new { list.context_id, expected_project_id = id, path = "Notes/A.md", content = "heading\r\nUse c++ [X].* here.\r\n" + search.query });

        var page = (await CallToolAsync(client, "list_memories", list)).GetProperty("data");
        Assert.AreEqual("Notes/A.md", page.GetProperty("paths")[0].GetString());
        Assert.IsTrue(page.GetProperty("has_more").GetBoolean());
        var next = (await CallToolAsync(client, "list_memories", new { list.context_id, list.folder, list.limit, offset = 1 })).GetProperty("data");
        Assert.AreEqual("Notes/deep/new.md", next.GetProperty("paths")[0].GetString());
        Assert.IsFalse(next.GetProperty("has_more").GetBoolean());
        var found = (await CallToolAsync(client, "search_memories", search)).GetProperty("data");
        Assert.IsTrue(found.GetProperty("has_more").GetBoolean());
        Assert.AreEqual("lines", found.GetProperty("view").GetString());
        var hit = found.GetProperty("matches")[0];
        Assert.AreEqual("Notes/A.md", hit.GetProperty("path").GetString());
        Assert.AreEqual(2, hit.GetProperty("line").GetInt32());
        Assert.AreEqual("Use c++ [X].* here.", hit.GetProperty("excerpt").GetString());
        Assert.IsFalse(hit.GetProperty("excerpt_truncated").GetBoolean());
        var last = (await CallToolAsync(client, "search_memories", new { search.context_id, search.query, search.folder, output = new { list.limit, offset = 2 } })).GetProperty("data");
        Assert.AreEqual("Notes/deep/new.md", last.GetProperty("matches")[0].GetProperty("path").GetString());
        Assert.IsFalse(last.GetProperty("has_more").GetBoolean());

        await CallToolAsync(client, "delete_memory", new { list.context_id, expected_project_id = id, path = "Notes/deep/new.md", expected_content_hash = HashFrom(nested) });
        var moved = await CallToolAsync(client, "create_memory", new { list.context_id, expected_project_id = id, path = "Notes/moved.md", content = search.query });
        await CallToolAsync(client, "update_memory", new { list.context_id, expected_project_id = id, path = "Notes/A.md", content = "replacement", expected_content_hash = HashFrom(first) });
        found = (await CallToolAsync(client, "search_memories", search)).GetProperty("data");
        Assert.AreEqual("Notes/moved.md", found.GetProperty("matches")[0].GetProperty("path").GetString());
        Assert.IsFalse(found.GetProperty("has_more").GetBoolean());
        await CallToolAsync(client, "delete_memory", new { list.context_id, expected_project_id = id, path = "Notes/moved.md", expected_content_hash = HashFrom(moved) });
        found = (await CallToolAsync(client, "search_memories", search)).GetProperty("data");
        Assert.AreEqual(0, found.GetProperty("matches").GetArrayLength());
        page = (await CallToolAsync(client, "list_memories", list)).GetProperty("data");
        Assert.AreEqual("Notes/A.md", page.GetProperty("paths")[0].GetString());
        Assert.IsFalse(page.GetProperty("has_more").GetBoolean());
    }

    /// <summary>
    /// Verifies that only the exact active binding selects a project's paths and content, including case variants and aliases.
    /// </summary>
    /// <param name="tool">The scoped navigation tool.</param>
    /// <returns>The asynchronous isolation verification.</returns>
    [TestMethod]
    [DataRow("list_memories")]
    [DataRow("search_memories")]
    public async Task NavigationRequiresExactBinding(string tool)
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        var first = await ProjectAsync(client, "git:host/Org/Repo");
        var second = await ProjectAsync(client, "git:host/org/repo");
        await CallToolAsync(client, "bind_context", new { context_id = "git:host/Org/Repo", expected_project_id = first, new_context_id = "local:Work" });
        foreach (var (context, projectId, path) in new[] { ("git:host/Org/Repo", first, "One.md"), ("git:host/org/repo", second, "Two.md") })
        {
            await CallToolAsync(client, "create_memory", new { context_id = context, expected_project_id = projectId, path, content = "needle " + path });
        }

        foreach (var (context, projectId, path) in new[] { ("git:host/Org/Repo", first, "One.md"), ("git:host/org/repo", second, "Two.md"), ("local:Work", first, "One.md") })
        {
            var response = await CallToolAsync(client, tool, NavigationArguments(tool, context));
            var data = response.GetProperty("data");
            Assert.AreEqual(projectId, data.GetProperty("project_id").GetString());
            var results = data.GetProperty(tool == "list_memories" ? "paths" : "matches");
            Assert.AreEqual(1, results.GetArrayLength());
            Assert.AreEqual(path, tool == "list_memories" ? results[0].GetString() : results[0].GetProperty("path").GetString());
        }

        foreach (var context in new[] { "local:work", "git:HOST/Org/Repo", "git:host/org/Repo", "chat:Work" })
        {
            await CallToolAsync(client, tool, NavigationArguments(tool, context), error: "CONTEXT_UNBOUND");
        }

        await CallToolAsync(client, tool, NavigationArguments(tool, "local:"), error: "INVALID_CONTEXT");
        await CallToolAsync(client, tool, tool == "list_memories" ? new { } : new { query = "needle" }, error: "INVALID_CONTEXT");
        await CallToolAsync(client, "archive_project", new { context_id = "git:host/Org/Repo", expected_project_id = first });
        await CallToolAsync(client, tool, NavigationArguments(tool, "local:Work"), error: "PROJECT_ARCHIVED");
    }

    /// <summary>
    /// Verifies that invalid subtree, paging and query arguments receive safe versioned errors.
    /// </summary>
    /// <returns>The asynchronous contract verification.</returns>
    [TestMethod]
    public async Task NavigationRejectsInvalidInputs()
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        await ProjectAsync(client, Context);
        foreach (var folder in new[] { "../other", "/absolute", "notes//a", "notes/", "a\\b", ".private", new string('ä', 128), string.Join('/', Enumerable.Repeat("a", 16)) })
        {
            await CallToolAsync(client, "list_memories", new { context_id = Context, folder }, error: "INVALID_PATH");
            await CallToolAsync(client, "search_memories", new { context_id = Context, query = "needle", folder }, error: "INVALID_PATH");
        }

        await CallToolAsync(client, "list_memories", new { context_id = Context, folder = "missing" }, error: "MEMORY_NOT_FOUND");
        await CallToolAsync(client, "search_memories", new { context_id = Context, query = "needle", folder = "missing" }, error: "MEMORY_NOT_FOUND");
        foreach (var arguments in new object[] { new { context_id = Context, limit = 0 }, new { context_id = Context, limit = 201 },
            new { context_id = Context, offset = -1 }, new { context_id = Context, offset = 1.5 }, new { context_id = Context, project_id = "foreign" } })
        {
            await CallToolAsync(client, "list_memories", arguments, error: "INVALID_ARGUMENT");
        }

        await CallToolAsync(client, "search_memories", new { context_id = Context, query = "needle", limit = 1 }, error: "INVALID_ARGUMENT");
        var list = await CallToolAsync(client, "list_memories", new { context_id = Context, offset = int.MaxValue, limit = 200 });
        var search = await CallToolAsync(client, "search_memories", new { context_id = Context, query = "needle", output = new { offset = 100000, limit = 200 } });
        Assert.IsFalse(list.GetProperty("data").GetProperty("has_more").GetBoolean());
        Assert.IsFalse(search.GetProperty("data").GetProperty("has_more").GetBoolean());

        foreach (var query in new[] { "", "   ", "two\nlines", new string('x', 513) })
        {
            await CallToolAsync(client, "search_memories", new { context_id = Context, query }, error: "INVALID_ARGUMENT");
        }

        await CallToolAsync(client, "search_memories", new { context_id = Context }, error: "INVALID_ARGUMENT");
    }

    /// <summary>
    /// Verifies that a storage failure during navigation discards the result and keeps private diagnostics out of MCP.
    /// </summary>
    /// <param name="tool">The navigation operation.</param>
    /// <returns>The asynchronous error-envelope verification.</returns>
    [TestMethod]
    [DataRow("list_memories")]
    [DataRow("search_memories")]
    public async Task NavigationStorageFailureIsSafe(string tool)
    {
        await using var host = await StartWithCheckpointAsync(point =>
        {
            if (point == LifecycleCheckpoint.ScanEntry)
                throw new IOException("private-host-diagnostic");
        });
        using var client = host.CreateClient();
        var id = await ProjectAsync(client, Context);
        await CreateAsync(client, Context, id, "needle");
        var result = await CallToolAsync(client, tool, NavigationArguments(tool, Context), error: "STORAGE_UNAVAILABLE");
        Assert.IsFalse(result.GetRawText().Contains("private-host-diagnostic", StringComparison.Ordinal));
        Assert.IsFalse(result.GetRawText().Contains(host.Root, StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that MCP rejects NUL-containing creates and updates with a typed error and preserves existing content.
    /// </summary>
    /// <returns>A task that completes after checking the MCP results and stored bytes.</returns>
    [TestMethod]
    public async Task NulContentReturnsInvalidContent()
    {
        await using var fixture = await Fixture.StartAsync();
        using var client = fixture.CreateClient();
        var id = await ProjectAsync(client, Context);
        var args = new { context_id = Context, path = Note };
        var file = Path.Combine(fixture.Root, "projects", id, Note);
        var rejected = await CallToolAsync(client, "create_memory", new { args.context_id, expected_project_id = id, args.path, content = "before\0after" }, error: "INVALID_CONTENT");
        Assert.AreEqual("Memory content must not contain NUL (U+0000) characters.", rejected.GetProperty("error").GetProperty("message").GetString());
        Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(file)!));
        const string content = "Grüße 🌍\r\n";
        var created = await CallToolAsync(client, "create_memory", new { args.context_id, expected_project_id = id, args.path, content });
        await CallToolAsync(client, "update_memory", new { args.context_id, expected_project_id = id, args.path, content = "\0", expected_content_hash = HashFrom(created) }, error: "INVALID_CONTENT");
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(content), await File.ReadAllBytesAsync(file));
        var read = await CallToolAsync(client, "read_memory", args);
        Assert.AreEqual(content, read.GetProperty("data").GetProperty("content").GetString());
        Assert.AreEqual(HashFrom(created), HashFrom(read));
    }

    /// <summary>
    /// Verifies that conditional Markdown operations and project deletion preserve file contents and project isolation.
    /// </summary>
    /// <returns>A task that completes after verifying the workflow through MCP.</returns>
    [TestMethod]
    public async Task MemoryWorkflow()
    {
        await using var fixture = await Fixture.StartAsync();
        using var client = fixture.CreateClient();
        var id = await ProjectAsync(client, Context);
        var sibling = await ProjectAsync(client, "chat:alpha");
        await CallToolAsync(client, "bind_context", new { context_id = Context, expected_project_id = id, new_context_id = "local:alias" });
        var args = new { context_id = Context, path = Note };
        var file = Path.Combine(fixture.Root, "projects", id, Note);
        var created = await CallToolAsync(client, "create_memory", new { args.context_id, expected_project_id = id, args.path, content = "first" });
        Assert.AreEqual(id, ProjectIdFrom(created));
        Assert.AreEqual(Hash("first"u8.ToArray()), HashFrom(created));
        await CallToolAsync(client, "create_memory", new { args.context_id, expected_project_id = id, args.path, content = "other" }, error: "ALREADY_EXISTS");
        Assert.AreEqual("first", await File.ReadAllTextAsync(file));
        await CallToolAsync(client, "read_memory", new { context_id = "chat:alpha", path = Note }, error: "MEMORY_NOT_FOUND");
        await CallToolAsync(client, "read_memory", new { context_id = "chat:ALPHA", path = Note }, error: "CONTEXT_UNBOUND");
        await CallToolAsync(client, "read_memory", new { context_id = "CHAT:Alpha", path = Note }, error: "INVALID_CONTEXT");

        var raw = Encoding.UTF8.GetBytes("\ufeffone\r\ntwö\nfinal");
        await CallToolAsync(client, "update_memory", new { args.context_id, expected_project_id = id, args.path, content = Encoding.UTF8.GetString(raw), expected_content_hash = HashFrom(created) });
        var targeted = await CallToolAsync(client, "read_memory", new { context_id = "local:alias", path = Note, start_line = 2, line_count = 1 });
        Assert.AreEqual(id, ProjectIdFrom(targeted));
        Assert.AreEqual("twö\n", targeted.GetProperty("data").GetProperty("content").GetString());
        Assert.AreEqual(Hash(raw), HashFrom(targeted));
        var targetedData = targeted.GetProperty("data");
        Assert.AreEqual(raw.Length, targetedData.GetProperty("total_bytes").GetInt32());
        Assert.AreEqual(Encoding.UTF8.GetByteCount("\ufeffone\r\n"), targetedData.GetProperty("byte_offset").GetInt32());
        Assert.AreEqual(Encoding.UTF8.GetByteCount("twö\n"), targetedData.GetProperty("returned_bytes").GetInt32());
        Assert.IsFalse(targetedData.GetProperty("is_complete").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, targetedData.GetProperty("next_byte_offset").ValueKind);
        var range = new { context_id = "local:alias", path = Note, start_line = 2, line_count = 1, max_bytes = 4 };
        var firstPage = (await CallToolAsync(client, "read_memory", range)).GetProperty("data");
        Assert.AreEqual("twö", firstPage.GetProperty("content").GetString());
        Assert.AreEqual(4, firstPage.GetProperty("returned_bytes").GetInt32());
        var nextOffset = firstPage.GetProperty("next_byte_offset").GetInt32();
        Assert.AreEqual(targetedData.GetProperty("byte_offset").GetInt32() + 4, nextOffset);
        var lastPage = (await CallToolAsync(client, "read_memory", new { range.context_id, range.path, range.start_line, range.line_count, range.max_bytes, byte_offset = nextOffset })).GetProperty("data");
        Assert.AreEqual("\n", lastPage.GetProperty("content").GetString());
        Assert.AreEqual(1, lastPage.GetProperty("returned_bytes").GetInt32());
        Assert.IsFalse(lastPage.GetProperty("is_complete").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, lastPage.GetProperty("next_byte_offset").ValueKind);
        await CallToolAsync(client, "read_memory", new { range.context_id, range.path, range.start_line, range.line_count, range.max_bytes, byte_offset = 0 }, error: "INVALID_ARGUMENT");
        var full = await CallToolAsync(client, "read_memory", args);
        Assert.AreEqual(id, ProjectIdFrom(full));
        Assert.AreEqual(Encoding.UTF8.GetString(raw), full.GetProperty("data").GetProperty("content").GetString());
        await CallToolAsync(client, "update_memory", new { args.context_id, expected_project_id = id, args.path, expected_content_hash = HashFrom(created), content = "lost" }, error: "CONFLICT");
        await CallToolAsync(client, "delete_memory", new { args.context_id, expected_project_id = id, args.path, expected_content_hash = HashFrom(created) }, error: "CONFLICT");
        CollectionAssert.AreEqual(raw, await File.ReadAllBytesAsync(file));
        var updated = await CallToolAsync(client, "update_memory", new { args.context_id, expected_project_id = id, args.path, content = "replacement", expected_content_hash = Hash(raw) });
        Assert.AreEqual(id, ProjectIdFrom(updated));
        Assert.AreEqual("replacement", await File.ReadAllTextAsync(file));
        var deleted = await CallToolAsync(client, "delete_memory", new { args.context_id, expected_project_id = id, args.path, expected_content_hash = HashFrom(updated) });
        Assert.AreEqual(id, ProjectIdFrom(deleted));
        Assert.IsFalse(File.Exists(file));
        await CallToolAsync(client, "read_memory", args, error: "MEMORY_NOT_FOUND");

        await CallToolAsync(client, "create_memory", new { context_id = "chat:alpha", expected_project_id = sibling, path = Note, content = "sibling" });
        await CallToolAsync(client, "archive_project", new { context_id = Context, expected_project_id = id });
        await CallToolAsync(client, "create_memory", new { args.context_id, expected_project_id = id, args.path, content = "denied" }, error: "PROJECT_ARCHIVED");

        await CallToolAsync(client, "delete_project", new { context_id = Context, expected_project_id = id, confirm = true }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "delete_project", new { context_id = Context, expected_project_id = id });
        await CallToolAsync(client, "delete_project", new { context_id = Context, expected_project_id = id }, error: "CONTEXT_UNBOUND");
        await CallToolAsync(client, "read_memory", args, error: "CONTEXT_UNBOUND");
        await CallToolAsync(client, "resolve_context", new { context_id = "local:alias" }, error: "CONTEXT_UNBOUND");
        Assert.IsFalse(Directory.Exists(Path.Combine(fixture.Root, "projects", id)));
        Assert.IsFalse(Directory.Exists(Path.Combine(fixture.Root, "quarantine", id)));
        Assert.AreEqual("sibling", await File.ReadAllTextAsync(Path.Combine(fixture.Root, "projects", sibling, Note)));
    }

    /// <summary>
    /// Verifies that default reads return all bytes and explicit pagination reconstructs the exact file through the MCP result and text fallback.
    /// </summary>
    /// <returns>A task that completes after verifying the read extents and reconstructed content.</returns>
    [TestMethod]
    public async Task ReadMemorySupportsOptionalBytePages()
    {
        await using var fixture = await Fixture.StartAsync();
        using var client = fixture.CreateClient();
        var id = await ProjectAsync(client, Context);
        var args = new { context_id = Context, path = Note };
        var content = new string('x', 32766) + "🌍\r\n" + new string('y', 32766) + "ä\nlast";
        var raw = Encoding.UTF8.GetBytes(content);
        var hash = await CreateAsync(client, Context, id, content);
        var full = (await CallToolAsync(client, "read_memory", args)).GetProperty("data");
        Assert.AreEqual(content, full.GetProperty("content").GetString());
        Assert.AreEqual(raw.Length, full.GetProperty("total_bytes").GetInt32());
        Assert.AreEqual(raw.Length, full.GetProperty("returned_bytes").GetInt32());
        Assert.AreEqual(0, full.GetProperty("byte_offset").GetInt32());
        Assert.IsTrue(full.GetProperty("is_complete").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, full.GetProperty("next_byte_offset").ValueKind);
        var explicitlyUnlimited = (await CallToolAsync(client, "read_memory", new { args.context_id, args.path, byte_offset = (int?)null, max_bytes = (int?)null })).GetProperty("data");
        Assert.IsTrue(JsonElement.DeepEquals(full, explicitlyUnlimited));

        const int budget = 32768;
        var page = await CallToolAsync(client, "read_memory", new { args.context_id, args.path, max_bytes = budget });
        Assert.AreEqual(32766, page.GetProperty("data").GetProperty("next_byte_offset").GetInt32());
        var offset = 0;
        var assembled = new StringBuilder();
        while (true)
        {
            var data = page.GetProperty("data");
            Assert.AreEqual(id, ProjectIdFrom(page));
            Assert.AreEqual(Note, data.GetProperty("path").GetString());
            Assert.AreEqual(hash, HashFrom(page));
            Assert.AreEqual(raw.Length, data.GetProperty("total_bytes").GetInt32());
            Assert.AreEqual(offset, data.GetProperty("byte_offset").GetInt32());
            Assert.IsFalse(data.GetProperty("is_complete").GetBoolean());
            var chunk = data.GetProperty("content").GetString()!;
            var count = data.GetProperty("returned_bytes").GetInt32();
            Assert.IsTrue(count > 0 && count <= budget);
            CollectionAssert.AreEqual(raw.AsSpan(offset, count).ToArray(), Encoding.UTF8.GetBytes(chunk));
            assembled.Append(chunk);
            offset += count;
            var next = data.GetProperty("next_byte_offset");
            if (next.ValueKind == JsonValueKind.Null)
                break;

            Assert.AreEqual(offset, next.GetInt32());
            Assert.IsLessThan(raw.Length, offset);
            page = await CallToolAsync(client, "read_memory", new { args.context_id, args.path, byte_offset = next.GetInt32(), max_bytes = budget });
        }

        Assert.AreEqual(raw.Length, offset);
        Assert.AreEqual(content, assembled.ToString());
        Assert.AreEqual(hash, Hash(Encoding.UTF8.GetBytes(assembled.ToString())));
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, byte_offset = 32767, max_bytes = budget }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, byte_offset = raw.Length + 1 }, error: "INVALID_ARGUMENT");
    }

    /// <summary>
    /// Verifies that consecutive pages expose changed whole-file hashes and changed project identities instead of representing a stable snapshot.
    /// </summary>
    /// <returns>A task that completes after verifying file changes and explicit reassignment between reads.</returns>
    [TestMethod]
    public async Task ReadPagesExposeChangesBetweenRequests()
    {
        await using var fixture = await Fixture.StartAsync();
        using var client = fixture.CreateClient();
        const string otherContext = "local:Other";
        const string original = "head\noriginal";
        const string changed = "head\nchanged!";
        var first = await ProjectAsync(client, Context);
        var second = await ProjectAsync(client, otherContext);
        await CreateAsync(client, Context, first, original);
        await CreateAsync(client, otherContext, second, changed);
        var args = new { context_id = Context, path = Note, max_bytes = 5 };
        var initial = await CallToolAsync(client, "read_memory", args);
        var next = initial.GetProperty("data").GetProperty("next_byte_offset").GetInt32();
        Assert.AreEqual(5, next);
        Assert.AreEqual(first, ProjectIdFrom(initial));
        var updated = await CallToolAsync(client, "update_memory", new { args.context_id, expected_project_id = first, args.path, content = changed, expected_content_hash = HashFrom(initial) });
        var continuation = await CallToolAsync(client, "read_memory", new { args.context_id, args.path, args.max_bytes, byte_offset = next });
        Assert.AreEqual(first, ProjectIdFrom(continuation));
        Assert.AreNotEqual(HashFrom(initial), HashFrom(continuation));
        Assert.AreEqual(HashFrom(updated), HashFrom(continuation));
        Assert.AreEqual("chang", continuation.GetProperty("data").GetProperty("content").GetString());
        await CallToolAsync(client, "bind_context", new { args.context_id, expected_project_id = first, new_context_id = "local:retained" });
        await CallToolAsync(client, "unbind_context", new { args.context_id, expected_project_id = first });
        await CallToolAsync(client, "bind_context", new { context_id = otherContext, expected_project_id = second, new_context_id = args.context_id });
        var reassigned = await CallToolAsync(client, "read_memory", new { args.context_id, args.path, args.max_bytes, byte_offset = next });
        Assert.AreEqual(second, ProjectIdFrom(reassigned));
        Assert.AreEqual(HashFrom(continuation), HashFrom(reassigned));
    }

    /// <summary>
    /// Verifies that a changed binding rejects all stale mutations even when the new project contains identical file bytes.
    /// </summary>
    /// <returns>A task that completes after verifying the rejection and both projects' contents.</returns>
    [TestMethod]
    public async Task ReassignedContextRejectsStaleMutations()
    {
        await using var fixture = await Fixture.StartAsync();
        using var client = fixture.CreateClient();
        const string otherContext = "local:Other";
        const string original = "identical content";
        const string absent = "New Folder/new.md";
        var first = await ProjectAsync(client, Context);
        var second = await ProjectAsync(client, otherContext);
        await CreateAsync(client, Context, first, original);
        await CreateAsync(client, otherContext, second, original);
        var read = await CallToolAsync(client, "read_memory", new { context_id = Context, path = Note });
        var priorProject = ProjectIdFrom(read);
        var hash = HashFrom(read);
        Assert.AreEqual(first, priorProject);
        var otherRead = await CallToolAsync(client, "read_memory", new { context_id = otherContext, path = Note });
        Assert.AreEqual(second, ProjectIdFrom(otherRead));
        Assert.AreEqual(hash, HashFrom(otherRead));

        await CallToolAsync(client, "bind_context", new { context_id = Context, expected_project_id = first, new_context_id = "local:retained" });
        await CallToolAsync(client, "unbind_context", new { context_id = Context, expected_project_id = first });
        await CallToolAsync(client, "update_memory", new { context_id = Context, expected_project_id = first, path = Note, content = "wrong", expected_content_hash = hash }, error: "CONTEXT_UNBOUND");
        await CallToolAsync(client, "bind_context", new { context_id = otherContext, expected_project_id = second, new_context_id = Context });
        await CallToolAsync(client, "create_memory", new { context_id = Context, expected_project_id = priorProject, path = absent, content = "wrong" }, error: "PROJECT_MISMATCH");
        await CallToolAsync(client, "update_memory", new { context_id = Context, expected_project_id = priorProject, path = Note, content = "wrong", expected_content_hash = hash }, error: "PROJECT_MISMATCH");
        await CallToolAsync(client, "delete_memory", new { context_id = Context, expected_project_id = priorProject, path = Note, expected_content_hash = hash }, error: "PROJECT_MISMATCH");
        foreach (var id in new[] { first, second })
        {
            var root = Path.Combine(fixture.Root, "projects", id);
            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(original), await File.ReadAllBytesAsync(Path.Combine(root, Note)));
            Assert.IsFalse(Directory.Exists(Path.Combine(root, "New Folder")));
        }

        var current = await CallToolAsync(client, "read_memory", new { context_id = Context, path = Note });
        Assert.AreEqual(second, ProjectIdFrom(current));
        var update = await CallToolAsync(client, "update_memory", new { context_id = Context, expected_project_id = ProjectIdFrom(current), path = Note, content = "correct", expected_content_hash = HashFrom(current) });
        Assert.AreEqual(second, ProjectIdFrom(update));
        Assert.AreEqual(original, await File.ReadAllTextAsync(Path.Combine(fixture.Root, "projects", first, Note)));
        Assert.AreEqual("correct", await File.ReadAllTextAsync(Path.Combine(fixture.Root, "projects", second, Note)));
    }

    /// <summary>
    /// Verifies that every mutation requires a valid, nonempty project UUID and does not create storage for invalid arguments.
    /// </summary>
    /// <param name="tool">The mutation to validate.</param>
    /// <returns>A task that completes after checking the required argument and UUID validation.</returns>
    [TestMethod]
    [DataRow("create_memory")]
    [DataRow("update_memory")]
    [DataRow("delete_memory")]
    public async Task MutationRequiresExpectedProject(string tool)
    {
        await using var fixture = await Fixture.StartAsync();
        using var client = fixture.CreateClient();
        var id = await ProjectAsync(client, Context);
        var hash = new string('0', 64);
        object missing = tool switch
        {
            "create_memory" => new { context_id = Context, path = Note, content = "new" },
            "update_memory" => new { context_id = Context, path = Note, content = "new", expected_content_hash = hash },
            _ => new { context_id = Context, path = Note, expected_content_hash = hash }
        };
        await CallToolAsync(client, tool, missing, error: "INVALID_ARGUMENT");
        foreach (var invalid in new object?[] { null, 123, "", "bad-id", Guid.Empty.ToString(), Guid.Parse(id).ToString("N"), " " + id })
        {
            object arguments = tool switch
            {
                "create_memory" => new { context_id = Context, expected_project_id = invalid, path = Note, content = "new" },
                "update_memory" => new { context_id = Context, expected_project_id = invalid, path = Note, content = "new", expected_content_hash = hash },
                _ => new { context_id = Context, expected_project_id = invalid, path = Note, expected_content_hash = hash }
            };
            await CallToolAsync(client, tool, arguments, error: "INVALID_ARGUMENT");
        }

        Assert.IsFalse(Directory.Exists(Path.Combine(fixture.Root, "projects")));
    }

    /// <summary>
    /// Verifies that addressing rejects ambiguous or escaping paths without creating project files.
    /// </summary>
    /// <param name="path">The refused path.</param>
    /// <returns>The asynchronous verification.</returns>
    [TestMethod]
    [DataRow("../outside.md")]
    [DataRow("ok/../outside.md")]
    [DataRow("/outside.md")]
    [DataRow("C:/outside.md")]
    [DataRow("a\\b.md")]
    [DataRow("a//b.md")]
    [DataRow("a/./b.md")]
    [DataRow(".pm-note.md")]
    [DataRow(".git/config.md")]
    [DataRow("Bad /note.md")]
    [DataRow("note.MD")]
    [DataRow("note.md/")]
    public async Task PathsFailClosed(string path)
    {
        await using var fixture = await Fixture.StartAsync();
        using var client = fixture.CreateClient();
        var id = await ProjectAsync(client, Context);
        await CallToolAsync(client, "create_memory", new { context_id = Context, expected_project_id = id, path, content = "x" }, error: "INVALID_PATH");
        Assert.IsFalse(Directory.Exists(Path.Combine(fixture.Root, "projects")));
    }

    /// <summary>
    /// Verifies that a storage error reports failure with the version visible at the injected publication boundary.
    /// </summary>
    /// <param name="published">Whether the fault follows the publication move.</param>
    /// <returns>The asynchronous verification.</returns>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task PublicationFailureReturnsStorageError(bool published)
    {
        var fail = false;
        await using var fixture = await StartWithCheckpointAsync(point =>
        {
            if (fail && point == (published ? LifecycleCheckpoint.Published : LifecycleCheckpoint.Staged))
                throw new IOException("private-host-diagnostic");
        });
        using var client = fixture.CreateClient();
        var id = await ProjectAsync(client, Context);
        var old = await CreateAsync(client, Context, id, "original");
        fail = true;
        var result = await CallToolAsync(client, "update_memory", new { context_id = Context, expected_project_id = id, path = Note, content = "new", expected_content_hash = old }, error: "STORAGE_UNAVAILABLE");
        var file = Path.Combine(fixture.Root, "projects", id, Note);
        Assert.AreEqual(published ? "new" : "original", await File.ReadAllTextAsync(file));
        Assert.HasCount(1, Directory.GetFileSystemEntries(Path.GetDirectoryName(file)!));
        Assert.IsFalse(result.GetRawText().Contains("private-host-diagnostic", StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that a pending deletion can resume through the original binding and UUID without affecting another project.
    /// </summary>
    /// <returns>A task completing after checking the durable retry and remaining project.</returns>
    [TestMethod]
    public async Task PendingDeletionResumesThroughOriginalContext()
    {
        var interrupted = false;
        await using var host = await StartWithCheckpointAsync(point =>
        {
            if (point == LifecycleCheckpoint.IntentCommitted && !interrupted)
            {
                interrupted = true;
                throw new IOException("isolated interruption");
            }
        });
        using var client = host.CreateClient();
        const string alias = "git:Host/Org/Delete";
        const string otherContext = "chat:Keep";
        var id = await ProjectAsync(client, Context);
        var other = await ProjectAsync(client, otherContext);
        await CallToolAsync(client, "bind_context", new { context_id = Context, expected_project_id = id, new_context_id = alias });
        await CreateAsync(client, Context, id, "pending");
        await CreateAsync(client, otherContext, other, "keep");
        var args = new { context_id = Context, expected_project_id = id };
        await CallToolAsync(client, "delete_project", args, error: "RECOVERY_REQUIRED");
        await CallToolAsync(client, "resolve_context", new { context_id = alias }, error: "PROJECT_BLOCKED");
        await CallToolAsync(client, "delete_project", args with { expected_project_id = other }, error: "PROJECT_MISMATCH");
        Assert.IsTrue(File.Exists(Path.Combine(host.Root, "projects", id, Note)));
        var result = (await CallToolAsync(client, "delete_project", args)).GetProperty("data");
        Assert.AreEqual(id, result.GetProperty("project_id").GetString());
        Assert.AreEqual(Context, result.GetProperty("project_name").GetString());
        Assert.IsTrue(result.GetProperty("deleted").GetBoolean());
        await CallToolAsync(client, "resolve_context", new { context_id = alias }, error: "CONTEXT_UNBOUND");
        await CallToolAsync(client, "resolve_context", new { context_id = Context }, error: "CONTEXT_UNBOUND");
        Assert.IsFalse(Directory.Exists(Path.Combine(host.Root, "projects", id)));
        Assert.IsFalse(Directory.Exists(Path.Combine(host.Root, "quarantine", id)));
        var retained = (await CallToolAsync(client, "read_memory", new { context_id = otherContext, path = Note })).GetProperty("data");
        Assert.AreEqual(other, retained.GetProperty("project_id").GetString());
        Assert.AreEqual("keep", retained.GetProperty("content").GetString());
    }

    /// <summary>
    /// Verifies that a stopped dataset including an interrupted deletion restores into a fresh root and recovers.
    /// </summary>
    /// <param name="at">The durable deletion boundary to interrupt.</param>
    /// <returns>The asynchronous restore verification.</returns>
    [TestMethod]
    [DataRow("IntentCommitted")]
    [DataRow("Quarantined")]
    [DataRow("PurgeEntry")]
    [DataRow("Purged")]
    public async Task FullColdRestoreResumesInterruptedDeletion(string at)
    {
        var original = Fixture.CreateRoot();
        var backup = Fixture.CreateRoot();
        var restored = Fixture.CreateRoot();
        try
        {
            var stop = Enum.Parse<LifecycleCheckpoint>(at);
            var raw = Encoding.UTF8.GetBytes("\ufeffRestored ä\r\n");
            string keep, archived, deleting;
            await using (var host = await StartWithCheckpointAsync(point =>
            {
                if (point == stop)
                    throw new IOException("isolated interruption");
            }, original, false))
            {
                using var client = host.CreateClient();
                keep = await ProjectAsync(client, Context);
                archived = await ProjectAsync(client, "chat:alpha");
                deleting = await ProjectAsync(client, "local:delete");
                await CallToolAsync(client, "bind_context", new { context_id = Context, expected_project_id = keep, new_context_id = "git:Host/Owner/Repo" });
                await CreateAsync(client, Context, keep, "seed");
                await CreateAsync(client, "chat:alpha", archived, "archived");
                await CallToolAsync(client, "archive_project", new { context_id = "chat:alpha", expected_project_id = archived });
                await CreateAsync(client, "local:delete", deleting, "doomed");
                await CallToolAsync(client, "create_memory", new { context_id = "local:delete", expected_project_id = deleting, path = "second.md", content = "doomed too" });
                await CallToolAsync(client, "delete_project", new { context_id = "local:delete", expected_project_id = deleting }, error: "RECOVERY_REQUIRED");
                await CallToolAsync(client, "unbind_context", new { context_id = "local:delete", expected_project_id = deleting }, error: "PROJECT_BLOCKED");
                await CallToolAsync(client, "reactivate_project", new { context_id = "local:delete", expected_project_id = deleting }, error: "PROJECT_BLOCKED");
                await CallToolAsync(client, "bind_context", new { context_id = "local:delete", expected_project_id = deleting, new_context_id = "local:new" }, error: "PROJECT_BLOCKED");
                await CallToolAsync(client, "read_memory", new { context_id = "local:delete", path = Note }, error: "PROJECT_ARCHIVED");
                await CallToolAsync(client, "list_memories", new { context_id = "local:delete" }, error: "PROJECT_ARCHIVED");
                await CallToolAsync(client, "search_memories", new { context_id = "local:delete", query = "doomed" }, error: "PROJECT_ARCHIVED");
            }

            Assert.AreEqual(1L, Scalar(original, "SELECT COUNT(*) FROM ProjectRoutings WHERE DeletionPending=1 AND Status='Archived'"));
            Assert.AreEqual(stop == LifecycleCheckpoint.IntentCommitted, Directory.Exists(Path.Combine(original, "projects", deleting)));
            Assert.AreEqual(stop is LifecycleCheckpoint.Quarantined or LifecycleCheckpoint.PurgeEntry, Directory.Exists(Path.Combine(original, "quarantine", deleting)));
            Directory.CreateDirectory(Path.Combine(original, "operator", "empty"));
            File.WriteAllBytes(Path.Combine(original, "operator", ".marker"), [0, 255]);
            await File.WriteAllBytesAsync(Path.Combine(original, "projects", keep, Note), raw);
            CopyColdDataset(original, backup);
            CopyColdDataset(backup, restored);
            await using var restarted = await Fixture.StartAsync(root: restored, ownsRoot: false);
            using var recovered = restarted.CreateClient();
            Assert.IsTrue(Directory.Exists(Path.Combine(restored, "operator", "empty")));
            CollectionAssert.AreEqual(new byte[] { 0, 255 }, await File.ReadAllBytesAsync(Path.Combine(restored, "operator", ".marker")));
            var active = await CallToolAsync(recovered, "resolve_context", new { context_id = Context });
            Assert.AreEqual(keep, active.GetProperty("data").GetProperty("project_id").GetString());
            await CallToolAsync(recovered, "resolve_context", new { context_id = "chat:ALPHA" }, error: "CONTEXT_UNBOUND");
            var read = await CallToolAsync(recovered, "read_memory", new { context_id = "git:Host/Owner/Repo", path = Note });
            Assert.AreEqual(Hash(raw), HashFrom(read));
            Assert.AreEqual(Encoding.UTF8.GetString(raw), read.GetProperty("data").GetProperty("content").GetString());
            await CallToolAsync(recovered, "read_memory", new { context_id = "chat:alpha", path = Note }, error: "PROJECT_ARCHIVED");
            var reactivated = await CallToolAsync(recovered, "reactivate_project", new { context_id = "chat:alpha", expected_project_id = archived });
            Assert.AreEqual(archived, reactivated.GetProperty("data").GetProperty("project_id").GetString());
            var archivedRead = await CallToolAsync(recovered, "read_memory", new { context_id = "chat:alpha", path = Note });
            Assert.AreEqual("archived", archivedRead.GetProperty("data").GetProperty("content").GetString());
            await CallToolAsync(recovered, "resolve_context", new { context_id = "local:delete" }, error: "CONTEXT_UNBOUND");
            await CallToolAsync(recovered, "delete_project", new { context_id = "local:delete", expected_project_id = deleting }, error: "CONTEXT_UNBOUND");
            Assert.AreEqual(2L, Scalar(restored, "SELECT COUNT(*) FROM ProjectRoutings"));
            Assert.AreEqual(3L, Scalar(restored, "SELECT COUNT(*) FROM ContextBindings"));
            Assert.AreEqual(0L, Scalar(restored, "SELECT COUNT(*) FROM ProjectRoutings WHERE DeletionPending"));
            Assert.IsFalse(Directory.Exists(Path.Combine(restored, "projects", deleting)));
            Assert.IsFalse(Directory.Exists(Path.Combine(restored, "quarantine", deleting)));
        }
        finally
        {
            Directory.Delete(original, true);
            Directory.Delete(backup, true);
            Directory.Delete(restored, true);
        }
    }

    /// <summary>
    /// Verifies that failed startup deletion replay keeps its project blocked while other projects remain usable,
    /// and that a later restart can finish the persisted deletion.
    /// </summary>
    /// <returns>The asynchronous recovery and access-isolation verification.</returns>
    [TestMethod]
    public async Task FailedDeletionReplayKeepsProjectBlockedAndOtherProjectsAvailable()
    {
        var root = Fixture.CreateRoot();
        const string healthyContext = "local:healthy";
        const string deletingContext = "local:pending";
        try
        {
            string pendingId;
            await using (var host = await StartWithCheckpointAsync(point =>
            {
                if (point == LifecycleCheckpoint.IntentCommitted)
                    throw new IOException("interrupt initial deletion after durable intent");
            }, root, false))
            {
                using var client = host.CreateClient();
                pendingId = await ProjectAsync(client, deletingContext);
                var healthyId = await ProjectAsync(client, healthyContext);
                await CreateAsync(client, deletingContext, pendingId, "pending content");
                await CreateAsync(client, healthyContext, healthyId, "healthy content");
                await CallToolAsync(client, "delete_project", new { context_id = deletingContext, expected_project_id = pendingId }, error: "RECOVERY_REQUIRED");
            }

            Assert.AreEqual(1L, Scalar(root, "SELECT COUNT(*) FROM ProjectRoutings WHERE DeletionPending=1 AND Status='Archived'"));

            await using (var replay = await StartWithCheckpointAsync(point =>
            {
                if (point == LifecycleCheckpoint.Quarantined)
                    throw new IOException("interrupt startup deletion replay");
            }, root, false))
            {
                using var client = replay.CreateClient();
                var healthy = await CallToolAsync(client, "read_memory", new { context_id = healthyContext, path = Note });
                Assert.AreEqual("healthy content", healthy.GetProperty("data").GetProperty("content").GetString());
                await CallToolAsync(client, "read_memory", new { context_id = deletingContext, path = Note }, error: "PROJECT_ARCHIVED");
                await CallToolAsync(client, "resolve_context", new { context_id = deletingContext }, error: "PROJECT_BLOCKED");
                await CallToolAsync(client, "reactivate_project", new { context_id = deletingContext, expected_project_id = pendingId }, error: "PROJECT_BLOCKED");
                await CallToolAsync(client, "unbind_context", new { context_id = deletingContext, expected_project_id = pendingId }, error: "PROJECT_BLOCKED");
                await CallToolAsync(client, "bind_context", new { context_id = deletingContext, expected_project_id = pendingId, new_context_id = "local:replacement" }, error: "PROJECT_BLOCKED");

                Assert.AreEqual(1L, Scalar(root, "SELECT COUNT(*) FROM ProjectRoutings WHERE DeletionPending=1 AND Status='Archived'"));
                Assert.AreEqual(2L, Scalar(root, "SELECT COUNT(*) FROM ContextBindings"));
                Assert.IsTrue(Directory.Exists(Path.Combine(root, "quarantine", pendingId)));
            }

            await using (var recovered = await Fixture.StartAsync(root: root, ownsRoot: false))
            {
                using var client = recovered.CreateClient();
                await CallToolAsync(client, "delete_project", new { context_id = deletingContext, expected_project_id = pendingId }, error: "CONTEXT_UNBOUND");
                await CallToolAsync(client, "resolve_context", new { context_id = deletingContext }, error: "CONTEXT_UNBOUND");
                var healthy = await CallToolAsync(client, "read_memory", new { context_id = healthyContext, path = Note });
                Assert.AreEqual("healthy content", healthy.GetProperty("data").GetProperty("content").GetString());
                Assert.AreEqual(0L, Scalar(root, "SELECT COUNT(*) FROM ProjectRoutings WHERE DeletionPending=1"));
                Assert.AreEqual(1L, Scalar(root, "SELECT COUNT(*) FROM ContextBindings"));
                Assert.IsFalse(Directory.Exists(Path.Combine(root, "quarantine", pendingId)));
            }
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// Verifies that an obsolete resolved route cannot authorize access after archive, rebind or deletion.
    /// </summary>
    /// <param name="operation">The intervening registry change.</param>
    /// <param name="tool">The operation paused after initial routing.</param>
    /// <returns>The asynchronous race verification.</returns>
    [TestMethod]
    [DataRow("archive", "create_memory")]
    [DataRow("delete", "create_memory")]
    [DataRow("rebind", "create_memory")]
    [DataRow("archive", "list_memories")]
    [DataRow("delete", "list_memories")]
    [DataRow("rebind", "list_memories")]
    [DataRow("archive", "search_memories")]
    [DataRow("delete", "search_memories")]
    [DataRow("rebind", "search_memories")]
    public async Task RevalidatesPreviouslyResolvedProject(string operation, string tool)
    {
        using var release = new ManualResetEventSlim(false);
        var routed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await StartWithCheckpointAsync(point =>
        {
            if (point == LifecycleCheckpoint.Routed)
            {
                routed.TrySetResult();
                Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(10)));
            }
        });
        using var client = fixture.CreateClient();
        var id = await ProjectAsync(client, Context);
        var other = await ProjectAsync(client, "local:sibling");
        if (operation == "rebind")
        {
            await CallToolAsync(client, "bind_context", new { context_id = Context, expected_project_id = id, new_context_id = "local:retained" });
        }

        var error = operation switch { "archive" => "PROJECT_ARCHIVED", "delete" => "CONTEXT_UNBOUND", _ => tool == "create_memory" ? "PROJECT_MISMATCH" : "CONFLICT" };
        var arguments = tool == "create_memory" ? new { context_id = Context, expected_project_id = id, path = Note, content = "obsolete" } : NavigationArguments(tool, Context);
        var waiting = CallToolAsync(client, tool, arguments, error: error);
        try
        {
            await routed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (operation == "rebind")
            {
                await CallToolAsync(client, "unbind_context", new { context_id = Context, expected_project_id = id });
                await CallToolAsync(client, "bind_context", new { context_id = "local:sibling", expected_project_id = other, new_context_id = Context });
            }
            else
            {
                await CallToolAsync(client, operation + "_project", new { context_id = Context, expected_project_id = id });
            }
        }
        finally
        {
            release.Set();
        }

        await waiting;
        Assert.IsFalse(File.Exists(Path.Combine(fixture.Root, "projects", id, Note)));
        Assert.IsFalse(File.Exists(Path.Combine(fixture.Root, "projects", other, Note)));
    }

    /// <summary>
    /// Verifies that an unsafe stopped dataset prevents replay of an independent intent before any tree is moved.
    /// </summary>
    /// <param name="kind">The unsafe entry introduced while stopped.</param>
    /// <returns>The startup and persisted-state verification.</returns>
    [TestMethod]
    [DataRow("hidden-dangling")]
    [DataRow("orphan-project")]
    [DataRow("unexpected-quarantine")]
    [DataRow("duplicate-tree")]
    [DataRow("invalid-root-name")]
    [DataRow("depth-budget")]
    [DataRow("database-link")]
    public async Task PreflightPrecedesAllRecovery(string kind)
    {
        var root = Fixture.CreateRoot();
        try
        {
            string id, other;
            await using (var host = await StartWithCheckpointAsync(point =>
            {
                if (point == LifecycleCheckpoint.IntentCommitted)
                    throw new IOException("stop before move");
            }, root, false))
            {
                using var client = host.CreateClient();
                id = await ProjectAsync(client, Context);
                other = await ProjectAsync(client, "local:keep");
                await CreateAsync(client, Context, id, "doomed");
                await CallToolAsync(client, "delete_project", new { context_id = Context, expected_project_id = id }, error: "RECOVERY_REQUIRED");
            }

            var keep = Path.Combine(root, "projects", other);
            switch (kind)
            {
                case "hidden-dangling":
                    var hidden = Directory.CreateDirectory(Path.Combine(keep, ".offline"));
                    File.CreateSymbolicLink(Path.Combine(hidden.FullName, ".pm-dangling"), Path.Combine(root, "missing"));
                    break;
                case "orphan-project":
                    Directory.CreateDirectory(Path.Combine(root, "projects", Guid.NewGuid().ToString("D")));
                    break;
                case "unexpected-quarantine":
                    Directory.CreateDirectory(Path.Combine(root, "quarantine", other));
                    break;
                case "duplicate-tree":
                    Directory.CreateDirectory(Path.Combine(root, "quarantine", id));
                    break;
                case "invalid-root-name":
                    Directory.CreateDirectory(Path.Combine(root, "projects", "unknown"));
                    break;
                case "depth-budget":
                    Directory.CreateDirectory(Path.Combine(keep, string.Join('/', Enumerable.Repeat("d", 129))));
                    break;
                case "database-link":
                    File.CreateSymbolicLink(Path.Combine(root, "ProjectMemory.db.migrate"), Path.Combine(root, "missing"));
                    break;
            }

            var failure = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => Fixture.StartAsync(root: root, ownsRoot: false));
            Assert.AreEqual(ErrorCode.UnsafePath, failure.Code);
            Assert.AreEqual("doomed", await File.ReadAllTextAsync(Path.Combine(root, "projects", id, Note)));
            Assert.AreEqual(1L, Scalar(root, "SELECT COUNT(*) FROM ProjectRoutings WHERE DeletionPending=1"));
            Assert.AreEqual(2L, Scalar(root, "SELECT COUNT(*) FROM ContextBindings"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// Verifies that restart preserves ordinary offline additions, hidden remnants and lazy project roots.
    /// </summary>
    /// <returns>The stopped-volume navigation verification.</returns>
    [TestMethod]
    public async Task PreflightPreservesOfflineFiles()
    {
        var root = Fixture.CreateRoot();
        try
        {
            string project, lazy, oldHash;
            await using (var first = await Fixture.StartAsync(root: root, ownsRoot: false))
            {
                using var client = first.CreateClient();
                project = await ProjectAsync(client, Context);
                lazy = await ProjectAsync(client, "local:empty");
                oldHash = await CreateAsync(client, Context, project, "before");
            }

            var tree = Directory.CreateDirectory(Path.Combine(root, "projects", project)).FullName;
            File.Move(Path.Combine(tree, Note), Path.Combine(tree, "new.md"));
            foreach (var name in new[] { ".pm-leftover", "manual.txt", "upper.MD", "invalid!.md", "new.md" })
            {
                await File.WriteAllTextAsync(Path.Combine(tree, name), "offline");
            }

            await using var restarted = await Fixture.StartAsync(root: root, ownsRoot: false);
            using var recovered = restarted.CreateClient();
            var list = await CallToolAsync(recovered, "list_memories", new { context_id = Context });
            Assert.AreEqual("new.md", list.GetProperty("data").GetProperty("paths").EnumerateArray().Single().GetString());
            await CallToolAsync(recovered, "read_memory", new { context_id = Context, path = Note }, error: "MEMORY_NOT_FOUND");
            var read = await CallToolAsync(recovered, "read_memory", new { context_id = Context, path = "new.md" });
            Assert.AreEqual("offline", read.GetProperty("data").GetProperty("content").GetString());
            await CallToolAsync(recovered, "update_memory", new { context_id = Context, expected_project_id = project, path = "new.md", content = "stale", expected_content_hash = oldHash }, error: "CONFLICT");
            var hits = await CallToolAsync(recovered, "search_memories", new { context_id = Context, query = "offline" });
            Assert.AreEqual("new.md", hits.GetProperty("data").GetProperty("matches").EnumerateArray().Single().GetProperty("path").GetString());
            Assert.HasCount(5, Directory.GetFiles(tree));
            Assert.IsFalse(Directory.Exists(Path.Combine(root, "projects", lazy)));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// Verifies that failures in the private quarantine keep the project blocked across restart and permit a safe retry.
    /// </summary>
    /// <returns>The asynchronous recovery verification.</returns>
    [TestMethod]
    public async Task UnsafeQuarantineRequiresOperatorRepair()
    {
        var root = Fixture.CreateRoot();
        var sentinel = Fixture.CreateRoot();
        try
        {
            var outside = Path.Combine(sentinel, "outside.md");
            await File.WriteAllTextAsync(outside, "preserve");
            string id;
            await using (var host = await Fixture.StartAsync(root: root, ownsRoot: false))
            {
                using var client = host.CreateClient();
                id = await ProjectAsync(client, Context);
                await CreateAsync(client, Context, id, "note");
                var link = Path.Combine(root, "projects", id, "unsafe.md");
                File.CreateSymbolicLink(link, outside);
                await CallToolAsync(client, "delete_project", new { context_id = Context, expected_project_id = id }, error: "RECOVERY_REQUIRED");
            }

            var failure = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => Fixture.StartAsync(root: root, ownsRoot: false));
            Assert.AreEqual(ErrorCode.UnsafePath, failure.Code);
            Assert.AreEqual(1L, Scalar(root, "SELECT COUNT(*) FROM ProjectRoutings WHERE DeletionPending=1 AND Status='Archived'"));
            Assert.AreEqual(1L, Scalar(root, "SELECT COUNT(*) FROM ContextBindings"));
            Assert.AreEqual("preserve", await File.ReadAllTextAsync(outside));

            // The operator inspects and removes only the offending link while stopped.
            File.Delete(Path.Combine(root, "quarantine", id, "unsafe.md"));
            await using var repaired = await Fixture.StartAsync(root: root, ownsRoot: false);
            using var recovered = repaired.CreateClient();
            await CallToolAsync(recovered, "delete_project", new { context_id = Context, expected_project_id = id }, error: "CONTEXT_UNBOUND");
            Assert.AreEqual(0L, Scalar(root, "SELECT COUNT(*) FROM ContextBindings"));
            Assert.IsFalse(Directory.Exists(Path.Combine(root, "quarantine", id)));
            Assert.AreEqual("preserve", await File.ReadAllTextAsync(outside));
        }
        finally
        {
            Directory.Delete(root, true);
            Directory.Delete(sentinel, true);
        }
    }

    /// <summary>
    /// Verifies that an in-flight authorized file operation completes before archive or project cleanup takes effect.
    /// </summary>
    /// <param name="admin">The administrative operation racing with the write.</param>
    /// <returns>The asynchronous coordination verification.</returns>
    [TestMethod]
    [DataRow("archive_project")]
    [DataRow("delete_project")]
    public async Task AdministrationWaitsForAuthorizedWrite(string admin)
    {
        using var release = new ManualResetEventSlim();
        var staged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var fixture = await StartWithCheckpointAsync(point =>
        {
            if (point == LifecycleCheckpoint.Staged)
            {
                staged.TrySetResult();
                Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(10)));
            }
        });
        using var client = fixture.CreateClient();
        var id = await ProjectAsync(client, Context);
        var write = CreateAsync(client, Context, id, "completed");
        await staged.Task.WaitAsync(TimeSpan.FromSeconds(10));
        async Task<bool> ChangeAsync()
        {
            if (admin == "archive_project")
                return (await fixture.Services.GetRequiredService<ProjectManager>().SetProjectStatusAsync(Context, id, ProjectStatus.Archived)).Ok;
            return (await fixture.Services.GetRequiredService<ProjectDeletion>().DeleteAsync(Context, id, CancellationToken.None)).Ok;
        }

        // Both manager entry points must acquire the project lock before mutating state.
        var change = ChangeAsync();
        try
        {
            Assert.IsFalse(change.IsCompleted);
            Assert.AreEqual(1L, Scalar(fixture.Root, "SELECT COUNT(*) FROM ProjectRoutings WHERE Status='Active' AND DeletionPending=0"));
        }
        finally
        {
            release.Set();
        }

        Assert.AreEqual(Hash("completed"u8.ToArray()), await write);
        Assert.IsTrue(await change);
        var file = Path.Combine(fixture.Root, "projects", id, Note);
        if (admin == "archive_project")
        {
            Assert.AreEqual("completed", await File.ReadAllTextAsync(file));
            await CallToolAsync(client, "read_memory", new { context_id = Context, path = Note }, error: "PROJECT_ARCHIVED");
        }
        else
        {
            Assert.IsFalse(File.Exists(file));
            Assert.AreEqual(0L, Scalar(fixture.Root, "SELECT COUNT(*) FROM ContextBindings"));
        }
    }

    /// <summary>
    /// Verifies that invalid parameters and missing trees have deterministic outcomes without implicit state creation.
    /// </summary>
    /// <returns>The asynchronous contract verification.</returns>
    [TestMethod]
    public async Task ValidatesMutationAndRangeArguments()
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        var id = await ProjectAsync(client, Context);
        var args = new { context_id = Context, path = Note };
        await CallToolAsync(client, "delete_project", new { context_id = Context, expected_project_id = Guid.Empty }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "delete_project", new { context_id = Context, expected_project_id = "bad-id" }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "delete_project", new { context_id = Context, expected_project_id = Guid.NewGuid() }, error: "PROJECT_MISMATCH");
        await CallToolAsync(client, "delete_memory", new { args.context_id, expected_project_id = id, args.path }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "delete_memory", new { args.context_id, expected_project_id = id, args.path, expected_content_hash = "bad" }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "update_memory", new { args.context_id, expected_project_id = id, args.path, content = "" }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "create_memory", new { expected_project_id = id, args.path, content = "no context" }, error: "INVALID_CONTEXT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, start_line = 0 }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, line_count = 1.5 }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, line_count = 0 }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, max_bytes = 0 }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, max_bytes = 3 }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, max_bytes = MemoryFileStore.MaximumBytes + 1 }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, max_bytes = 4.5 }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, max_bytes = "4" }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, byte_offset = -1 }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, byte_offset = MemoryFileStore.MaximumBytes + 1 }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, byte_offset = 1.5 }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "read_memory", new { args.context_id, args.path, byte_offset = "0" }, error: "INVALID_ARGUMENT");
        Assert.IsFalse(Directory.Exists(Path.Combine(host.Root, "projects")));
        await CallToolAsync(client, "delete_project", new { context_id = Context, expected_project_id = id });
        Assert.AreEqual(0L, Scalar(host.Root, "SELECT COUNT(*) FROM ProjectRoutings"));
        Assert.AreEqual(0L, Scalar(host.Root, "SELECT COUNT(*) FROM ContextBindings"));
    }

    /// <summary>
    /// Verifies that competing conditional operations on an exact path have at most one winner.
    /// </summary>
    /// <param name="second">The second conditional operation.</param>
    /// <returns>The asynchronous race verification.</returns>
    [TestMethod]
    [DataRow("update_memory")]
    [DataRow("delete_memory")]
    public async Task ConditionalOperationsSerialize(string second)
    {
        await using var fixture = await Fixture.StartAsync();
        using var client = fixture.CreateClient();
        var id = await ProjectAsync(client, Context);
        var hash = await CreateAsync(client, Context, id, "old");
        async Task<JsonElement> Compete(string tool, string content)
        {
            object arguments = tool == "delete_memory" ? new { context_id = Context, expected_project_id = id, path = Note, expected_content_hash = hash }
                : new { context_id = Context, expected_project_id = id, path = Note, expected_content_hash = hash, content };
            var json = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 32, method = "tools/call", @params = new { name = tool, arguments } });
            using var response = await SendAsync(client, json);
            return (await ReadResultAsync(response)).GetProperty("structuredContent");
        }

        var results = await Task.WhenAll(Compete("update_memory", "first"), Compete(second, "second"));
        var winner = results.Single(result => result.GetProperty("ok").GetBoolean());
        var loser = results.Single(result => !result.GetProperty("ok").GetBoolean());
        var file = Path.Combine(fixture.Root, "projects", id, Note);
        if (File.Exists(file))
        {
            Assert.AreEqual("CONFLICT", loser.GetProperty("error").GetProperty("code").GetString());
            Assert.AreEqual(Hash(await File.ReadAllBytesAsync(file)), HashFrom(winner));
        }
        else
        {
            Assert.AreEqual("delete_memory", second);
            Assert.AreEqual(hash, HashFrom(winner));
            Assert.AreEqual("MEMORY_NOT_FOUND", loser.GetProperty("error").GetProperty("code").GetString());
        }
    }

    #endregion

    #region Private Methods

    private static object NavigationArguments(string tool, string context) => tool == "list_memories"
        ? new { context_id = context } : new { context_id = context, query = "needle" };

    private static long Scalar(string root, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(root, "ProjectMemory.db"), Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = sql;
        return (long)query.ExecuteScalar()!;
    }

    private static void CopyColdDataset(string source, string destination)
    {
        Assert.IsEmpty(Directory.GetFileSystemEntries(destination));
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, dir)));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            File.Copy(file, target);
            CollectionAssert.AreEqual(File.ReadAllBytes(file), File.ReadAllBytes(target));
        }
    }

    private static Task<Fixture> StartWithCheckpointAsync(Action<LifecycleCheckpoint> callback, string? root = null, bool ownsRoot = true) =>
        Fixture.StartAsync(root: root, ownsRoot: ownsRoot, configure: services => services.AddSingleton(callback));

    private static async Task<string> ProjectAsync(HttpClient client, string context)
    {
        var project = await CallToolAsync(client, "create_project", new { context_id = context, project_name = context });
        var id = project.GetProperty("data").GetProperty("project_id").GetString()!;
        return id;
    }

    private static async Task<string> CreateAsync(HttpClient client, string context, string projectId, string content) =>
        HashFrom(await CallToolAsync(client, "create_memory", new { context_id = context, expected_project_id = projectId, path = Note, content }));

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string HashFrom(JsonElement response) => response.GetProperty("data").GetProperty("content_hash").GetString()!;

    private static string ProjectIdFrom(JsonElement response) => response.GetProperty("data").GetProperty("project_id").GetString()!;

    #endregion

    #region Test Classes

    #endregion
}
