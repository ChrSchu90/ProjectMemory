namespace ProjectMemory.Tests.Tools;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ModelContextProtocol.Protocol;
using ProjectMemory.Database;
using ProjectMemory.Project;
using ProjectMemory.Tests.Database;
using ProjectMemory.Tests.Hosting;
using ProjectMemory.Tools;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using System;

/// <summary>
/// Tests the administration tools through isolated HTTP hosts and direct storage-failure calls.
/// </summary>
[TestClass]
public sealed class AdministrationToolsTests : ServerHostTestBase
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

    /// <summary>
    /// Verifies that each protocol and token mode supports scoped tool calls and preserves data after rejected mutations.
    /// </summary>
    /// <param name="protocol">The MCP protocol revision used for every request.</param>
    /// <param name="token">The optional bearer token configured on the host and its authorized client.</param>
    /// <returns>A task completing after verifying the retained binding and note.</returns>
    [TestMethod]
    [DataRow("2025-11-25", null)]
    [DataRow("2025-11-25", "test-token")]
    [DataRow("2026-07-28", null)]
    [DataRow("2026-07-28", "test-token")]
    public async Task ToolCallsAcrossProtocolsAndTokenModes(string protocol, string? token)
    {
        const string context = "local:Transport";
        const string path = "note.md";
        await using var host = await Fixture.StartAsync(token);
        using var client = host.CreateClient(token);
        var id = ProjectId(await CallToolAsync(client, "create_project", new { context_id = context, project_name = "transport" }, protocol));
        await CallToolAsync(client, "create_memory", new { context_id = context, expected_project_id = id, path, content = "needle" }, protocol);
        await CallToolAsync(client, "unbind_context", new { context_id = context, expected_project_id = id }, protocol, "LAST_BINDING");

        if (token is not null)
        {
            using var anonymous = host.CreateClient();
            using var create = await SendToolAsync(anonymous, "create_project", new { context_id = "chat:Denied", project_name = "denied" }, protocol);
            Assert.AreEqual(HttpStatusCode.Unauthorized, create.StatusCode);
            using var delete = await SendToolAsync(anonymous, "delete_project", new { context_id = context, expected_project_id = id }, protocol);
            Assert.AreEqual(HttpStatusCode.Unauthorized, delete.StatusCode);
        }

        var resolved = await CallToolAsync(client, "resolve_context", new { context_id = context }, protocol);
        Assert.AreEqual(id, ProjectId(resolved));
        AssertBindings(resolved, context);
        var search = await CallToolAsync(client, "search_memories", new { context_id = context, query = "needle" }, protocol);
        Assert.AreEqual(path, search.GetProperty("data").GetProperty("matches").EnumerateArray().Single().GetProperty("path").GetString());
    }

    /// <summary>
    /// Verifies that malformed administration arguments return the expected structured errors.
    /// </summary>
    /// <param name="tool">The tool whose arguments should be rejected.</param>
    /// <param name="arguments">The malformed JSON argument object.</param>
    /// <param name="error">The expected application error code.</param>
    /// <returns>A task completing after verifying the error envelope.</returns>
    [TestMethod]
    [DataRow("resolve_context", "{}", "INVALID_CONTEXT")]
    [DataRow("resolve_context", "{\"context_id\":null}", "INVALID_CONTEXT")]
    [DataRow("resolve_context", "{\"context_id\":false}", "INVALID_CONTEXT")]
    [DataRow("resolve_context", "{\"contextId\":\"chat:Workspace\"}", "INVALID_ARGUMENT")]
    [DataRow("create_project", "{\"project_name\":\"missing context\"}", "INVALID_CONTEXT")]
    [DataRow("create_project", "{\"context_id\":\"chat:Existing\",\"project_name\":null}", "INVALID_ARGUMENT")]
    [DataRow("create_project", "{\"context_id\":\"chat:Existing\",\"project_name\":12}", "INVALID_ARGUMENT")]
    [DataRow("bind_context", "{\"context_id\":\"chat:Existing\",\"expected_project_id\":\"00000000-0000-0000-0000-000000000001\",\"new_context_id\":null}", "INVALID_CONTEXT")]
    [DataRow("bind_context", "{\"context_id\":\"chat:Existing\",\"expected_project_id\":\"00000000-0000-0000-0000-000000000001\"}", "INVALID_CONTEXT")]
    [DataRow("unbind_context", "{\"context_id\":\"chat:Existing\"}", "INVALID_ARGUMENT")]
    [DataRow("archive_project", "{\"project_id\":\"00000000-0000-0000-0000-000000000001\"}", "INVALID_ARGUMENT")]
    [DataRow("reactivate_project", "{\"context_id\":\"chat:Existing\",\"expected_project_id\":false}", "INVALID_ARGUMENT")]
    public async Task MalformedArgumentsReturnExpectedError(string tool, string arguments, string error)
    {
        await using var fixture = await Fixture.StartAsync();
        using var client = fixture.CreateClient();
        using var document = JsonDocument.Parse(arguments);
        await CallToolAsync(client, tool, document.RootElement, error: error);
    }

    /// <summary>
    /// Verifies that creation persists its initial binding atomically, and duplicate names or contexts leave no orphaned project.
    /// </summary>
    /// <returns>A task completing after checking the response and actual registry rows.</returns>
    [TestMethod]
    public async Task CreationRequiresAvailableNameAndContext()
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        const string context = "chat:Existing";
        var created = await CallToolAsync(client, "create_project", new { context_id = context, project_name = "existing" });
        var id = ProjectId(created);
        AssertBindings(created, context);
        Assert.AreEqual("active", created.GetProperty("data").GetProperty("status").GetString());
        await CallToolAsync(client, "create_project", new { context_id = "chat:Free", project_name = "existing" }, error: "ALREADY_EXISTS");
        await CallToolAsync(client, "create_project", new { context_id = context, project_name = "different" }, error: "CONFLICT");
        await CallToolAsync(client, "create_project", new { context_id = "chat:", project_name = "invalid" }, error: "INVALID_CONTEXT");
        await CallToolAsync(client, "create_project", new { context_id = "chat:Free", project_name = " ", project_path = host.Root }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "resolve_context", new { context_id = "chat:Free" }, error: "CONTEXT_UNBOUND");
        var current = await CallToolAsync(client, "resolve_context", new { context_id = context });
        Assert.IsTrue(JsonElement.DeepEquals(created.GetProperty("data"), current.GetProperty("data")));
        Assert.AreEqual(id, ProjectId(current));
        await using var db = await host.Services.GetRequiredService<IDbContextFactory<ProjectMemoryDbContext>>().CreateDbContextAsync();
        Assert.AreEqual(1, await db.RoutingProjects.CountAsync());
        Assert.AreEqual(1, await db.ContextBindings.CountAsync());
    }

    /// <summary>
    /// Verifies that project renames validate names, retain identity and bindings, and report the resulting archived or active state.
    /// </summary>
    /// <returns>A task completing after verifying the two projects' state.</returns>
    [TestMethod]
    public async Task RenameProjectPreservesIdentityAndValidatesName()
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        const string context = "chat:Rename";
        const string otherContext = "chat:Occupied";
        var id = ProjectId(await CallToolAsync(client, "create_project", new { context_id = context, project_name = "original" }));
        var other = ProjectId(await CallToolAsync(client, "create_project", new { context_id = otherContext, project_name = "occupied" }));
        await CallToolAsync(client, "bind_context", new { context_id = context, expected_project_id = id, new_context_id = "local:Rename" });
        var args = new { context_id = context, expected_project_id = id, project_name = "valid" };
        foreach (var invalid in new[] { "", "  ", "control\nname", new string('a', 256) })
        {
            await CallToolAsync(client, "rename_project", args with { project_name = invalid }, error: "INVALID_ARGUMENT");
        }

        await CallToolAsync(client, "rename_project", args with { expected_project_id = "invalid" }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "rename_project", args with { expected_project_id = other }, error: "PROJECT_MISMATCH");
        await CallToolAsync(client, "rename_project", args with { project_name = "occupied" }, error: "ALREADY_EXISTS");
        var resolved = await CallToolAsync(client, "resolve_context", new { context_id = context });
        Assert.AreEqual("original", resolved.GetProperty("data").GetProperty("project_name").GetString());
        var archived = await CallToolAsync(client, "archive_project", new { context_id = context, expected_project_id = id });
        AssertBindings(archived, context, "local:Rename");
        var renamed = await CallToolAsync(client, "rename_project", args with { project_name = "Original" });
        Assert.AreEqual(id, ProjectId(renamed));
        Assert.IsTrue(renamed.GetProperty("data").GetProperty("changed").GetBoolean());
        Assert.AreEqual("Original", renamed.GetProperty("data").GetProperty("project_name").GetString());
        Assert.AreEqual("archived", renamed.GetProperty("data").GetProperty("status").GetString());
        AssertBindings(renamed, context, "local:Rename");
        var unchanged = await CallToolAsync(client, "rename_project", args with { project_name = "Original" });
        Assert.IsFalse(unchanged.GetProperty("data").GetProperty("changed").GetBoolean());
        var reactivated = await CallToolAsync(client, "reactivate_project", new { context_id = context, expected_project_id = id });
        Assert.AreEqual("active", reactivated.GetProperty("data").GetProperty("status").GetString());
        AssertBindings(reactivated, context, "local:Rename");
        var untouched = await CallToolAsync(client, "resolve_context", new { context_id = otherContext });
        Assert.AreEqual(other, ProjectId(untouched));
        Assert.AreEqual("occupied", untouched.GetProperty("data").GetProperty("project_name").GetString());
        AssertBindings(untouched, otherContext);
    }

    /// <summary>
    /// Verifies that every existing-project mutation requires a matching exact active context and observed project UUID.
    /// </summary>
    /// <param name="tool">The administration mutation to exercise.</param>
    /// <returns>A task completing after verifying both projects remain unchanged.</returns>
    [TestMethod]
    [DataRow("rename_project")]
    [DataRow("archive_project")]
    [DataRow("reactivate_project")]
    [DataRow("bind_context")]
    [DataRow("unbind_context")]
    [DataRow("delete_project")]
    public async Task AdministrativeMutationsRejectUnboundAndMismatchedTargets(string tool)
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        const string context = "chat:Existing";
        const string other = "chat:Other";
        var first = await CallToolAsync(client, "create_project", new { context_id = context, project_name = "existing" });
        var second = await CallToolAsync(client, "create_project", new { context_id = other, project_name = "other" });
        var id = ProjectId(first);
        var otherId = ProjectId(second);
        object Args(string key, string expected) => tool switch
        {
            "rename_project" => new { context_id = key, expected_project_id = expected, project_name = "wrong" },
            "bind_context" => new { context_id = key, expected_project_id = expected, new_context_id = "chat:New" },
            _ => new { context_id = key, expected_project_id = expected }
        };
        await CallToolAsync(client, tool, Args(context, otherId), error: "PROJECT_MISMATCH");
        await CallToolAsync(client, tool, Args("chat:Unknown", id), error: "CONTEXT_UNBOUND");
        await CallToolAsync(client, tool, Args(context, "bad-id"), error: "INVALID_ARGUMENT");
        Assert.IsTrue(JsonElement.DeepEquals(first, await CallToolAsync(client, "resolve_context", new { context_id = context })));
        Assert.IsTrue(JsonElement.DeepEquals(second, await CallToolAsync(client, "resolve_context", new { context_id = other })));
    }

    /// <summary>
    /// Verifies that context-scoped administration returns complete project-local snapshots and preserves the last active binding.
    /// </summary>
    /// <returns>A task completing after creation, binding, archival, reassignment and deletion checks.</returns>
    [TestMethod]
    public async Task AdministrationWorkflow()
    {
        await using var fixture = await Fixture.StartAsync();
        using var client = fixture.CreateClient();
        const string firstContext = "chat:Portal";
        const string secondContext = "chat:portal";
        const string git = "git:github.com/Org/Repo";
        const string otherGit = "git:github.com/org/repo";
        var created = await CallToolAsync(client, "create_project", new { context_id = firstContext, project_name = "a" });
        var a = ProjectId(created);
        var b = ProjectId(await CallToolAsync(client, "create_project", new { context_id = secondContext, project_name = "b" }));
        Assert.AreNotEqual(a, b);
        Assert.AreNotEqual(Guid.Empty, Guid.Parse(a));
        AssertBindings(created, firstContext);
        var args = new { context_id = firstContext, expected_project_id = a };
        var bindArgs = new { args.context_id, args.expected_project_id, new_context_id = git };
        await CallToolAsync(client, "unbind_context", args, error: "LAST_BINDING");
        var first = await CallToolAsync(client, "bind_context", bindArgs);
        Assert.IsTrue(first.GetProperty("data").GetProperty("changed").GetBoolean());
        Assert.AreEqual(git, first.GetProperty("data").GetProperty("context_id").GetString());
        AssertBindings(first, firstContext, git);
        var same = await CallToolAsync(client, "bind_context", bindArgs);
        Assert.IsFalse(same.GetProperty("data").GetProperty("changed").GetBoolean());
        AssertBindings(same, firstContext, git);
        await CallToolAsync(client, "bind_context", bindArgs with { context_id = secondContext, expected_project_id = b }, error: "CONFLICT");
        await CallToolAsync(client, "bind_context", new { context_id = secondContext, expected_project_id = b, new_context_id = otherGit });
        var resolved = await CallToolAsync(client, "resolve_context", new { context_id = git });
        Assert.AreEqual(a, ProjectId(resolved));
        AssertBindings(resolved, firstContext, git);
        await CallToolAsync(client, "resolve_context", new { context_id = "chat:PORTAL" }, error: "CONTEXT_UNBOUND");
        await CallToolAsync(client, "resolve_context", new { context_id = "git:GITHUB.COM/Org/Repo" }, error: "CONTEXT_UNBOUND");
        await CallToolAsync(client, "resolve_context", new { context_id = "LOCAL:Workspace" }, error: "INVALID_CONTEXT");
        var archived = await CallToolAsync(client, "archive_project", args);
        Assert.AreEqual("archived", archived.GetProperty("data").GetProperty("status").GetString());
        AssertBindings(archived, firstContext, git);
        Assert.IsFalse((await CallToolAsync(client, "archive_project", args)).GetProperty("data").GetProperty("changed").GetBoolean());
        resolved = await CallToolAsync(client, "resolve_context", new { context_id = firstContext });
        Assert.AreEqual("archived", resolved.GetProperty("data").GetProperty("status").GetString());
        AssertBindings(resolved, firstContext, git);
        await CallToolAsync(client, "list_memories", new { context_id = firstContext }, error: "PROJECT_ARCHIVED");
        await CallToolAsync(client, "bind_context", bindArgs with { new_context_id = "local:Workspace" });
        var removed = await CallToolAsync(client, "unbind_context", args);
        Assert.AreEqual(firstContext, removed.GetProperty("data").GetProperty("context_id").GetString());
        Assert.AreEqual("archived", removed.GetProperty("data").GetProperty("status").GetString());
        AssertBindings(removed, git, "local:Workspace");
        await CallToolAsync(client, "resolve_context", new { context_id = firstContext }, error: "CONTEXT_UNBOUND");
        await CallToolAsync(client, "unbind_context", new { context_id = "local:Workspace", expected_project_id = a });
        await CallToolAsync(client, "unbind_context", new { context_id = git, expected_project_id = a }, error: "LAST_BINDING");
        await CallToolAsync(client, "bind_context", new { context_id = secondContext, expected_project_id = b, new_context_id = firstContext });
        Assert.AreEqual(b, ProjectId(await CallToolAsync(client, "resolve_context", new { context_id = firstContext })));
        var active = await CallToolAsync(client, "reactivate_project", new { context_id = git, expected_project_id = a });
        Assert.AreEqual("active", active.GetProperty("data").GetProperty("status").GetString());
        AssertBindings(active, git);
        var deleted = await CallToolAsync(client, "delete_project", new { context_id = git, expected_project_id = a });
        Assert.AreEqual(a, ProjectId(deleted));
        Assert.AreEqual("a", deleted.GetProperty("data").GetProperty("project_name").GetString());
        Assert.IsTrue(deleted.GetProperty("data").GetProperty("deleted").GetBoolean());
        await CallToolAsync(client, "resolve_context", new { context_id = git }, error: "CONTEXT_UNBOUND");
        AssertBindings(await CallToolAsync(client, "resolve_context", new { context_id = secondContext }), firstContext, secondContext, otherGit);
    }

    /// <summary>
    /// Verifies that removed global inventory tools cannot be called through the MCP endpoint.
    /// </summary>
    /// <param name="tool">The retired tool name.</param>
    /// <returns>A task completing after checking the rejected invocation.</returns>
    [TestMethod]
    [DataRow("list_projects")]
    [DataRow("list_context_bindings")]
    public async Task GlobalInventoryIsNotCallable(string tool)
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        await CallToolAsync(client, "create_project", new { context_id = "chat:Private", project_name = "private" });
        using var response = await SendToolAsync(client, tool, new { }, "2025-11-25");
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var message = await ReadMessageAsync(response);
        Assert.IsTrue(message.TryGetProperty("error", out _) || message.GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.IsFalse(message.GetRawText().Contains("chat:Private", StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that real host restarts preserve project IDs, bindings and archival restrictions.
    /// </summary>
    /// <param name="archived">Whether the project is archived before restart.</param>
    /// <returns>A task completing after checking the recovered route and note access.</returns>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RestartPreservesRouting(bool archived)
    {
        var root = Fixture.CreateRoot();
        const string context = "local:Restart";
        try
        {
            string id;
            await using (var first = await Fixture.StartAsync(root: root, ownsRoot: false))
            {
                using var client = first.CreateClient();
                id = ProjectId(await CallToolAsync(client, "create_project", new { context_id = context, project_name = "restart" }));
                if (archived)
                {
                    await CallToolAsync(client, "archive_project", new { context_id = context, expected_project_id = id });
                }
            }

            await using (var second = await Fixture.StartAsync(root: root, ownsRoot: false))
            {
                using var client = second.CreateClient();
                var resolved = await CallToolAsync(client, "resolve_context", new { context_id = context });
                Assert.AreEqual(id, ProjectId(resolved));
                Assert.AreEqual(archived ? "archived" : "active", resolved.GetProperty("data").GetProperty("status").GetString());
                AssertBindings(resolved, context);
                await CallToolAsync(client, "list_memories", new { context_id = context }, error: archived ? "PROJECT_ARCHIVED" : null);
                await CallToolAsync(client, "reactivate_project", new { context_id = context, expected_project_id = id });
                Assert.AreEqual(id, ProjectId(await CallToolAsync(client, "resolve_context", new { context_id = context })));
            }
        }
        finally
        {
            ContextOptions.ClearPool(Path.Combine(root, "ProjectMemory.db"));
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// Verifies that registry failures become safe structured errors with identical JSON text and no fallback project.
    /// </summary>
    /// <returns>A task that completes when the test has verified that registry failures become safe structured errors with identical JSON text and no fallback project.</returns>
    [TestMethod]
    public async Task StorageFailureReturnsSafeStructuredError()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        await fixture.CreateProjectAsync("a");
        await using (var context = fixture.CreateContext())
        {
            await context.Database.ExecuteSqlRawAsync("DROP TABLE ContextBindings;");
        }

        var tools = new AdministrationTools(fixture.Services.GetRequiredService<ProjectManager>(), fixture.Services.GetRequiredService<ProjectDeletion>(), NullLogger<AdministrationTools>.Instance);
        var result = await tools.ResolveContextAsync("chat:Missing");

        Assert.IsTrue(result.IsError);
        var content = result.StructuredContent!.Value;
        Assert.AreEqual("STORAGE_UNAVAILABLE", content.GetProperty("error").GetProperty("code").GetString());
        Assert.IsFalse(content.GetProperty("ok").GetBoolean());
        Assert.AreEqual(JsonValueKind.Null, content.GetProperty("data").ValueKind);
        var text = ((TextContentBlock)result.Content.Single()).Text;
        using var json = JsonDocument.Parse(text);
        Assert.IsTrue(JsonElement.DeepEquals(content, json.RootElement));
        Assert.IsFalse(text.Contains(fixture.Root, StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("SQLite", StringComparison.Ordinal));
    }

    #endregion

    #region Private Methods

    private static string ProjectId(JsonElement response) => response.GetProperty("data").GetProperty("project_id").GetString()!;

    private static void AssertBindings(JsonElement response, params string[] expected)
    {
        var bindings = response.GetProperty("data").GetProperty("bindings").EnumerateArray().ToArray();
        CollectionAssert.AreEqual(expected.OrderBy(context => context, StringComparer.Ordinal).ToArray(), bindings.Select(binding => binding.GetProperty("context_id").GetString()).ToArray());
        Assert.IsTrue(bindings.All(binding => binding.GetProperty("active").GetBoolean()));
    }

    #endregion

    #region Test Classes

    #endregion
}
