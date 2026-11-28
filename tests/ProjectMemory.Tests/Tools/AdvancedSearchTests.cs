namespace ProjectMemory.Tests.Tools;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Project;
using ProjectMemory.Search;
using ProjectMemory.Tests.Hosting;
using ProjectMemory.Tools;

/// <summary>Exercises the real ripgrep adapter and its process failure boundary on disposable fixtures.</summary>
[TestClass]
public sealed class AdvancedSearchTests : ServerHostTestBase
{
    #region Static Fields

    private const string Context = "chat:Search";

    #endregion

    #region Private Fields

    #endregion

    #region Test Constructors

    #endregion

    #region Test Preparation

    #endregion

    #region Tests

    /// <summary>Verifies real regex engines, literal defaults, OR, word and line boundaries and every projection.</summary>
    /// <returns>The asynchronous fixture verification.</returns>
    [TestMethod]
    public async Task PatternsContextAndProjections()
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        var id = await Register(client);
        await Note(client, id, "a.md", "\ufeffheading\r\nCAT cat\r\ncat\r\ncatfish\r\nend\r\nC++ [x].*\r\nété été\r\n-é\r\n");
        await Note(client, id, "z.md", "other\n");
        async Task<JsonElement> Find(string query, object match, object output) =>
            (await CallToolAsync(client, "search_memories", new { context_id = Context, query, match, output })).GetProperty("data");

        var andContext = await Find("cat", new { boundary = "word", alternatives = new[] { "other" } }, new { before = 1, after = 1 });
        Assert.AreEqual("lines", andContext.GetProperty("view").GetString());
        var rows = andContext.GetProperty("matches").EnumerateArray().ToArray();
        Assert.HasCount(3, rows);
        Assert.AreEqual(2, rows[0].GetProperty("line").GetInt32());
        Assert.AreEqual(2, rows[0].GetProperty("submatches").GetArrayLength());
        Assert.AreEqual(4, rows[0].GetProperty("submatches")[1].GetProperty("start_byte").GetInt32());
        CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, andContext.GetProperty("context").EnumerateArray().Select(c => c.GetProperty("line").GetInt32()).ToArray());
        var countResult = await Find("cat", new { boundary = "word" }, new { view = "counts" });
        Assert.AreEqual("counts", countResult.GetProperty("view").GetString());
        var counts = countResult.GetProperty("counts")[0];
        Assert.AreEqual(2, counts.GetProperty("records").GetInt32());
        Assert.AreEqual(3, counts.GetProperty("occurrences").GetInt32());
        var capped = await Find("cat", new { alternatives = new[] { "other" } }, new { view = "files", limit = 1, max_hits_per_file = 1 });
        Assert.AreEqual("files", capped.GetProperty("view").GetString());
        Assert.IsTrue(capped.GetProperty("limited_by_request").GetBoolean());
        Assert.IsTrue(capped.GetProperty("has_more").GetBoolean());
        Assert.AreEqual("a.md", capped.GetProperty("files")[0].GetString());
        var last = await Find("cat", new { alternatives = new[] { "other" } }, new { view = "files", offset = 1 });
        Assert.AreEqual("z.md", last.GetProperty("files")[0].GetString());
        Assert.IsFalse(last.GetProperty("has_more").GetBoolean());
        var unicode = (await Find("ÉTÉ", new { }, new { })).GetProperty("matches")[0];
        Assert.AreEqual(6, unicode.GetProperty("submatches")[1].GetProperty("start_byte").GetInt32());
        foreach (var pair in new[] { ("CAT", "smart"), ("cat", "sensitive") })
        {
            var exact = await Find(pair.Item1, new { @case = pair.Item2, boundary = "line" }, new { });
            Assert.AreEqual(pair.Item1 == "CAT" ? 0 : 1, exact.GetProperty("matches").GetArrayLength());
        }

        var regex = await Find(@"cat\r?\ncatfish", new { syntax = "regex", multiline = true }, new { });
        var block = regex.GetProperty("matches")[0];
        Assert.AreEqual(3, block.GetProperty("line").GetInt32());
        Assert.AreEqual(4, block.GetProperty("end_line").GetInt32());
        var pcre = await Find(@"(?<=CAT )cat", new { syntax = "regex", engine = "pcre2", @case = "sensitive" }, new { });
        Assert.AreEqual(1, pcre.GetProperty("matches").GetArrayLength());
        var literal = await Find("C++ [x].*", new { }, new { });
        Assert.AreEqual(6, literal.GetProperty("matches")[0].GetProperty("line").GetInt32());
        var inverse = await Find("cat", new { invert = true }, new { view = "counts" });
        Assert.AreEqual(5, inverse.GetProperty("counts")[0].GetProperty("records").GetInt32());
        Assert.AreEqual(0, inverse.GetProperty("counts")[0].GetProperty("occurrences").GetInt32());
        var dash = await Find("-é", new { }, new { });
        Assert.AreEqual(1, dash.GetProperty("matches").GetArrayLength());
    }

    /// <summary>
    /// Verifies that nullable search options and bounded array arguments follow the advertised schema without losing error handling.
    /// </summary>
    /// <returns>A task that completes after successful searches and structured rejections at the array boundary.</returns>
    [TestMethod]
    public async Task NullableSearchOptionsAndArrayBoundaries()
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        var id = await Register(client);
        await Note(client, id, "one.md", "needle\n");

        var nullable = await CallToolAsync(client, "search_memories", new
        {
            context_id = Context, query = "needle", file = (string?)null,
            match = (object?)null, files = (object?)null, output = (object?)null
        });
        Assert.AreEqual("lines", nullable.GetProperty("data").GetProperty("view").GetString());
        Assert.AreEqual(1, nullable.GetProperty("data").GetProperty("matches").GetArrayLength());
        var nestedNull = await CallToolAsync(client, "search_memories", new { context_id = Context, query = "needle", match = new { alternatives = (string[]?)null } });
        Assert.AreEqual(1, nestedNull.GetProperty("data").GetProperty("matches").GetArrayLength());

        var alternatives = Enumerable.Repeat("unmatched", SearchRequest.MaximumListItems).ToArray();
        var maximum = await CallToolAsync(client, "search_memories", new { context_id = Context, query = "needle", match = new { alternatives } });
        Assert.AreEqual(1, maximum.GetProperty("data").GetProperty("matches").GetArrayLength());
        await CallToolAsync(client, "search_memories", new { context_id = Context, query = "needle", match = new { alternatives = alternatives.Append("extra").ToArray() } }, error: "INVALID_ARGUMENT");

        var globs = Enumerable.Repeat("*.md", SearchRequest.MaximumListItems).ToArray();
        var included = await CallToolAsync(client, "search_memories", new { context_id = Context, query = "needle", files = new { include = globs } });
        Assert.AreEqual(1, included.GetProperty("data").GetProperty("matches").GetArrayLength());
        await CallToolAsync(client, "search_memories", new { context_id = Context, query = "needle", files = new { include = globs.Append("extra.md").ToArray() } }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "search_memories", new { context_id = Context, query = "needle", files = new { exclude = globs.Append("extra.md").ToArray() } }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "search_memories", new { context_id = Context, query = (string?)null }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "search_memories", new { context_id = (string?)null, query = "needle" }, error: "INVALID_CONTEXT");
    }

    /// <summary>Verifies selection and ignore intersection across a stopped-volume corpus of 120 nested memories.</summary>
    /// <returns>The asynchronous fixture verification.</returns>
    [TestMethod]
    public async Task CorpusFiltersAndScope()
    {
        var root = Fixture.CreateRoot();
        try
        {
            string project;
            await using (var first = await Fixture.StartAsync(root: root, ownsRoot: false))
            {
                using var client = first.CreateClient();
                project = await Register(client);
            }

            var docs = Path.Combine(root, "projects", project, "docs");
            for (var i = 0; i < 120; i++)
            {
                var dir = Directory.CreateDirectory(Path.Combine(docs, i % 2 == 0 ? "api" : "legacy"));
                await File.WriteAllTextAsync(Path.Combine(dir.FullName, $"note-{i:D3}.md"), $"ADR {i:D3}\nAuthorization: token [{i}]\nRésumé\n");
            }

            await File.WriteAllTextAsync(Path.Combine(docs, ".ignore"), "legacy/\n");
            await File.WriteAllTextAsync(Path.Combine(docs, ".gitignore"), "api/note-000.md\n");
            await File.WriteAllTextAsync(Path.Combine(docs, ".rgignore"), "api/note-002.md\n");
            await File.WriteAllTextAsync(Path.Combine(docs, ".hidden.md"), "Authorization");
            await File.WriteAllTextAsync(Path.Combine(docs, "outside.txt"), "Authorization");
            await File.WriteAllBytesAsync(Path.Combine(docs, "binary.md"), "Authorization\0"u8.ToArray());
            File.WriteAllBytes(Path.Combine(docs, "invalid.md"), [65, 0xff]);
            await File.WriteAllTextAsync(Path.Combine(docs, "large.md"), new string('A', MemoryFileStore.MaximumBytes + 1));
            await using var host = await Fixture.StartAsync(root: root, ownsRoot: false);
            using var api = host.CreateClient();
            async Task<string[]> Files(object filters) =>
                (await CallToolAsync(api, "search_memories", new { context_id = Context, folder = "docs", query = "Authorization",
                    files = filters, output = new { view = "files", limit = 200 } })).GetProperty("data").GetProperty("files").EnumerateArray().Select(v => v.GetString()!).ToArray();
            Assert.HasCount(120, await Files(new { }));
            Assert.IsEmpty(await Files(new { max_depth = 1 }));
            Assert.HasCount(58, await Files(new { respect_ignore_files = true, include = new[] { "**/*.md" } }));
            CollectionAssert.AreEqual(new[] { "docs/api/note-010.md", "docs/api/note-012.md" },
                await Files(new { include = new[] { "**/note-01[0-3].md" }, exclude = new[] { "legacy/**" } }));
            var one = await CallToolAsync(api, "search_memories", new { context_id = Context, file = "docs/api/note-010.md",
                query = @"ADR \d+", match = new { syntax = "regex", alternatives = new[] { "résumé" } }, output = new { after = 1 } });
            Assert.AreEqual(2, one.GetProperty("data").GetProperty("matches").GetArrayLength());
            await CallToolAsync(api, "search_memories", new { context_id = Context, query = "a", file = "../bad.md" }, error: "INVALID_PATH");
            // The exact-case error depends on the directory's actual case sensitivity, not its operating system.
            await CallToolAsync(api, "search_memories", new { context_id = Context, query = "a", file = "docs/API/note-010.md" },
                error: Directory.Exists(Path.Combine(docs, "API")) ? "UNSAFE_PATH" : "MEMORY_NOT_FOUND");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// Verifies that malformed options, out-of-range pages and invalid patterns return their expected search errors.
    /// </summary>
    /// <returns>A task that completes after verifying the error envelopes.</returns>
    [TestMethod]
    public async Task InvalidAdvancedArguments()
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        await Register(client);
        foreach (var options in new object[] { new { syntax = "raw" }, new { engine = "pcre2" }, new { syntax = "regex", multiline = true, invert = true },
            new { alternatives = new string[9] }, new { unknown = true }, new { invert = "true" }, new { alternatives = new[] { 2 } } })
        {
            await CallToolAsync(client, "search_memories", new { context_id = Context, query = "a", match = options }, error: "INVALID_ARGUMENT");
        }

        foreach (var options in new object[] { new { view = "files", after = 1 }, new { before = -1 }, new { limit = 0 }, new { limit = 201 },
            new { offset = -1 }, new { offset = 100001 }, new { offset = 1.5 }, new { max_hits_per_file = 0 } })
        {
            await CallToolAsync(client, "search_memories", new { context_id = Context, query = "a", output = options }, error: "INVALID_ARGUMENT");
        }

        await CallToolAsync(client, "search_memories", new { context_id = Context, query = "a", folder = "x", file = "a.md" }, error: "INVALID_ARGUMENT");
        await CallToolAsync(client, "search_memories", new { context_id = Context, query = "a", files = new { include = new[] { "[oops" } } }, error: "INVALID_PATTERN");
        foreach (var engine in new[] { "default", "pcre2" })
        {
            await CallToolAsync(client, "search_memories", new { context_id = Context, query = "(", match = new { syntax = "regex", engine } }, error: "INVALID_PATTERN");
        }
    }

    /// <summary>
    /// Verifies that search enum arguments require exact supported wire names and malformed values retain the structured error contract.
    /// </summary>
    /// <returns>A task that completes after checking every enum argument against invalid JSON values.</returns>
    [TestMethod]
    public async Task SearchEnumArgumentsRequireExactWireNames()
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        var id = await Register(client);
        await Note(client, id, "one.md", "needle\n");
        var fields = new[] { (Group: "match", Name: "syntax", Valid: "literal"),
            (Group: "match", Name: "engine", Valid: "default"), (Group: "match", Name: "case", Valid: "ignore"),
            (Group: "match", Name: "boundary", Valid: "any"), (Group: "output", Name: "view", Valid: "lines") };
        foreach (var field in fields)
        {
            var arguments = new Dictionary<string, object?> { ["context_id"] = Context, ["query"] = "needle" };
            arguments[field.Group] = new Dictionary<string, object?> { [field.Name] = field.Valid };
            await CallToolAsync(client, "search_memories", arguments);
            foreach (var value in new object?[] { "unknown", field.Valid.ToUpperInvariant(), " " + field.Valid,
                field.Valid + " ", field.Valid + ", " + field.Valid, "0", 0, -1, 1.5, null, false, new[] { field.Valid }, new { } })
            {
                arguments[field.Group] = new Dictionary<string, object?> { [field.Name] = value };
                await CallToolAsync(client, "search_memories", arguments, error: "INVALID_ARGUMENT");
            }
        }
    }

    /// <summary>
    /// Verifies that all installations launch ripgrep from PATH and reject unsupported versions.
    /// </summary>
    [TestMethod]
    public void RipgrepExecutableNameAndVersion()
    {
        Assert.AreEqual("rg", RipgrepSearchService.DefaultExecutable());
        Assert.IsTrue(RipgrepSearchService.SupportsVersion("ripgrep 15.2.0"));
        Assert.IsTrue(RipgrepSearchService.SupportsVersion("ripgrep 16.1.0 (rev abc)"));
        Assert.IsFalse(RipgrepSearchService.SupportsVersion("ripgrep 15.1.0"));
        Assert.IsFalse(RipgrepSearchService.SupportsVersion("ripgrep 14.1.1"));
        Assert.IsFalse(RipgrepSearchService.SupportsVersion("unknown 15.2.0"));
    }

    /// <summary>
    /// Verifies that an available but incompatible command produces the actionable ripgrep startup error.
    /// </summary>
    /// <returns>The asynchronous startup capability validation.</returns>
    [TestMethod]
    public async Task IncompatibleSearchExecutableFailsStartup()
    {
        await using var host = await Fixture.StartAsync();
        using var search = new RipgrepSearchService(host.Services.GetRequiredService<MemoryManager>(),
            host.Services.GetRequiredService<MemoryFileStore>(), "dotnet", TimeSpan.FromSeconds(10));
        var failure = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => search.VerifyBinaryAsync(default));
        Assert.AreEqual(ErrorCode.SearchUnavailable, failure.Code);
    }

    /// <summary>Verifies bounded process and protocol failures, including invalid binary path and excess pipe data.</summary>
    /// <returns>The asynchronous fixture verification.</returns>
    [TestMethod]
    public async Task ProcessFailures()
    {
        var root = Fixture.CreateRoot();
        try
        {
            async Task Fails(string executable, string[] args, ErrorCode code, ErrorDetails? details = null)
            {
                var error = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => new RipgrepProcess(executable)
                    .RunAsync(root, args, 10, _ => { }, default));
                Assert.AreEqual(code, error.Code);
                Assert.AreEqual(details, error.Details);
            }

            await Fails(Path.Combine(root, "missing"), [], ErrorCode.SearchUnavailable);
            if (OperatingSystem.IsLinux())
            {
                await Fails("/bin/sh", ["-c", "exit 2"], ErrorCode.SearchFailed);
                await Fails("/bin/sh", ["-c", "head -c 300000 /dev/zero"], ErrorCode.ScanLimit, new(ErrorReason.RecordBytes, 256 * 1024, ErrorUnit.Bytes));
                await Fails("/bin/sh", ["-c", "head -c 50000 /dev/zero >&2"], ErrorCode.ScanLimit, new(ErrorReason.StderrBytes, 32 * 1024, ErrorUnit.Bytes));
                await Fails("/bin/sh", ["-c", "yes x | head -n 21000"], ErrorCode.ScanLimit, new(ErrorReason.Records, 20000, ErrorUnit.Records));
                await Fails("/bin/sh", ["-c", "awk 'BEGIN { for (i=0;i<5000;i++) printf \"%01024d\\n\", i }'"], ErrorCode.ScanLimit, new(ErrorReason.StdoutBytes, 4 * 1024 * 1024, ErrorUnit.Bytes));
                await Fails("/bin/sh", ["-c", "printf unfinished"], ErrorCode.SearchProtocol);
            }

            var results = new RipgrepResults(Guid.NewGuid(), new("a", "", null, new(), new(), new()));
            foreach (var bad in new[] { "invalid", """{"type":"other","data":{}}""", """{"type":"begin","data":{"path":{"text":"../other.md"}}}""",
                """{"type":"begin","data":{"path":{"bytes":"/w=="}}}""" })
            {
                var batch = results.BeginBatch(["a.md"]);
                var error = Assert.ThrowsExactly<MemoryFileException>(() => batch.Accept(Encoding.UTF8.GetBytes(bad)));
                Assert.AreEqual(ErrorCode.SearchProtocol, error.Code);
            }

            var valid = results.BeginBatch(["a.md"]);
            valid.Accept("""{"type":"begin","data":{"path":{"bytes":"YS5tZA=="}}}"""u8.ToArray());
            valid.Accept("""{"type":"match","data":{"path":{"text":"a.md"},"line_number":1,"absolute_offset":0,"lines":{"bytes":"w6kK"},"submatches":[{"match":{"bytes":"w6k="},"start":0,"end":2}]}}"""u8.ToArray());
            valid.Accept("""{"type":"end","data":{"path":{"text":"a.md"},"binary_offset":null,"stats":{"matches":1}}}"""u8.ToArray());
            valid.Accept("""{"type":"summary","data":{"stats":{"searches":1,"matches":1}}}"""u8.ToArray());
            valid.Complete(0);
            Assert.AreEqual("é", results.Page(default).Matches.Single().Excerpt);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// Verifies that exceeding the context collection budget reports its specific reason and applied limit.
    /// </summary>
    [TestMethod]
    public void ContextBudgetDetails()
    {
        var results = new RipgrepResults(Guid.NewGuid(), new(@"a\n+", "", null, new(Syntax: SearchSyntax.Regex, Multiline: true), new(), new(Before: 1)));
        var batch = results.BeginBatch(["a.md"]);
        batch.Accept("""{"type":"begin","data":{"path":{"text":"a.md"}}}"""u8.ToArray());
        var text = "a" + new string('\n', 20001);
        var record = JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "match",
            data = new
            {
                path = new { text = "a.md" }, line_number = 1, absolute_offset = 0,
                lines = new { text }, submatches = new[] { new { match = new { text }, start = 0, end = text.Length } }
            }
        });
        var error = Assert.ThrowsExactly<MemoryFileException>(() => batch.Accept(record));
        Assert.AreEqual(ErrorCode.ScanLimit, error.Code);
        Assert.AreEqual(new ErrorDetails(ErrorReason.ContextLines, 20000, ErrorUnit.Lines), error.Details);
    }

    /// <summary>
    /// Verifies that overlapping records consume only distinct path and line pairs, exactly 20,000 lines are accepted, and a new line in another file exceeds the shared budget.
    /// </summary>
    [TestMethod]
    public void ContextBudgetCountsDistinctFileLines()
    {
        static byte[] MatchRecord(string path, int line, string text) => JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "match",
            data = new
            {
                path = new { text = path }, line_number = line, absolute_offset = 0,
                lines = new { text }, submatches = new[] { new { match = new { text }, start = 0, end = text.Length } }
            }
        });

        var results = new RipgrepResults(Guid.NewGuid(), new(@"(?s).+", "", null, new(Syntax: SearchSyntax.Regex, Multiline: true), new(), new(Before: 1)));
        var first = results.BeginBatch(["a.md"]);
        first.Accept("""{"type":"begin","data":{"path":{"text":"a.md"}}}"""u8.ToArray());
        // The first record covers lines 1 through 19,999. The second adds only line 20,000.
        first.Accept(MatchRecord("a.md", 1, "a" + new string('\n', 19998) + "a\n"));
        first.Accept(MatchRecord("a.md", 19999, "a\na\n"));
        // An overlapping record at capacity must not consume more context entries.
        first.Accept(MatchRecord("a.md", 19998, "\na\na\n"));
        first.Accept("""{"type":"end","data":{"path":{"text":"a.md"},"binary_offset":null,"stats":{"matches":3}}}"""u8.ToArray());
        first.Accept("""{"type":"summary","data":{"stats":{"searches":1,"matches":3}}}"""u8.ToArray());
        first.Complete(0);
        var page = results.Page(default);
        Assert.HasCount(3, page.Matches);
        Assert.AreEqual(20000, page.Matches[^1].EndLine);
        CollectionAssert.AreEqual(new[] { 19997, 19998 }, page.Context.Select(c => c.Line).ToArray());

        var second = results.BeginBatch(["b.md"]);
        second.Accept("""{"type":"begin","data":{"path":{"text":"b.md"}}}"""u8.ToArray());
        var error = Assert.ThrowsExactly<MemoryFileException>(() => second.Accept(MatchRecord("b.md", 1, "a\n")));
        Assert.AreEqual(ErrorCode.ScanLimit, error.Code);
        Assert.AreEqual(new ErrorDetails(ErrorReason.ContextLines, 20000, ErrorUnit.Lines), error.Details);
    }

    /// <summary>
    /// Verifies that search limit details survive MCP serialization without returning partial results, while normal failures carry null details.
    /// </summary>
    /// <returns>A task that completes after checking the structured and equivalent text results and successful recovery.</returns>
    [TestMethod]
    public async Task SearchBudgetDetailsAndRecovery()
    {
        await using var host = await Fixture.StartAsync();
        using var client = host.CreateClient();
        var id = await Register(client);
        // Small match records keep this fixture below the pipe and record limits while exceeding the submatch budget.
        var text = string.Concat(Enumerable.Repeat(new string('x', 1024) + "\n", 17));
        await Note(client, id, "many.md", text);
        var failed = await CallToolAsync(client, "search_memories", new
        {
            context_id = Context, query = "x", file = "many.md", output = new { limit = 1, max_hits_per_file = 1 }
        }, error: "SCAN_LIMIT");
        AssertDetails(failed, "submatches", 16384, "submatches");
        var recovered = await CallToolAsync(client, "search_memories", new { context_id = Context, query = new string('x', 256), file = "many.md", output = new { view = "counts" } });
        Assert.AreEqual(68, recovered.GetProperty("data").GetProperty("counts")[0].GetProperty("occurrences").GetInt32());
        var invalid = await CallToolAsync(client, "search_memories", new { context_id = Context, query = "" }, error: "INVALID_ARGUMENT");
        Assert.AreEqual(JsonValueKind.Null, invalid.GetProperty("error").GetProperty("details").ValueKind);
    }

    /// <summary>
    /// Verifies that oversized ignore rules return a precise limit diagnostic without disclosing their contents or host path.
    /// </summary>
    /// <returns>A task that completes after verifying the refusal through MCP.</returns>
    [TestMethod]
    public async Task IgnoreFileBudgetDetails()
    {
        var root = Fixture.CreateRoot();
        try
        {
            string project;
            await using (var first = await Fixture.StartAsync(root: root, ownsRoot: false))
            {
                using var client = first.CreateClient();
                project = await Register(client);
                await Note(client, project, "one.md", "needle");
            }

            const string marker = "private-ignore-marker";
            await File.WriteAllTextAsync(Path.Combine(root, "projects", project, ".ignore"), marker + new string('x', 65536));
            await using var host = await Fixture.StartAsync(root: root, ownsRoot: false);
            using var api = host.CreateClient();
            var failed = await CallToolAsync(api, "search_memories", new
            {
                context_id = Context, query = "needle", files = new { respect_ignore_files = true }
            }, error: "SCAN_LIMIT");
            AssertDetails(failed, "ignore_file_bytes", 65536, "bytes");
            Assert.AreEqual("Scan limit reached. Narrow the selection or adjust the search options.", failed.GetProperty("error").GetProperty("message").GetString());
            Assert.IsFalse(failed.GetRawText().Contains(marker, StringComparison.Ordinal));
            Assert.IsFalse(failed.GetRawText().Contains(JsonSerializer.Serialize(root)[1..^1], StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// Verifies four concurrent child slots, queued cancellation, independent project writes and deadline cleanup.</summary>
    /// <returns>The asynchronous fixture verification.</returns>
    [TestMethod]
    public async Task ChildAdmissionAndReaping()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Inconclusive("The process fixture uses the Linux deployment runtime.");
            return;
        }

        var temp = Fixture.CreateRoot();
        try
        {
            var executable = Path.Combine(temp, "wait");
            await File.WriteAllTextAsync(executable, $"#!/bin/sh\n/bin/sleep 60 &\necho $! > '{temp}/pid-'$$.tmp\n/bin/mv '{temp}/pid-'$$.tmp '{temp}/pid-'$$.ready\nwait\n");
            File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            await using var host = await Fixture.StartAsync();
            using var client = host.CreateClient();
            var id = await Register(client);
            await Note(client, id, "one.md", "needle");
            var projects = host.Services.GetRequiredService<ProjectManager>();
            var other = (await projects.CreateProjectAsync("Other")).Data!.Project.ProjectId.ToString();
            await projects.BindAsync("local:other", other);
            var manager = host.Services.GetRequiredService<MemoryManager>();
            var files = host.Services.GetRequiredService<MemoryFileStore>();
            using var search = new RipgrepSearchService(manager, files, executable, TimeSpan.FromSeconds(20));
            var query = new SearchRequest("needle", "", null, new(), new(), new());
            using var stop = new CancellationTokenSource();
            var active = Enumerable.Range(0, 4).Select(_ => search.RunAsync(Context, query, stop.Token)).ToArray();
            using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            while (Directory.GetFiles(temp, "*.ready").Length < 4)
            {
                await Task.Delay(10, watchdog.Token);
            }

            try
            {
                var writer = projects.BindAsync("chat:alias", id);
                Assert.IsFalse(writer.IsCompleted);
                using var waiting = new CancellationTokenSource();
                var extra = search.RunAsync("local:other", query, waiting.Token);
                Assert.IsFalse(extra.IsCompleted);
                Assert.IsTrue((await projects.BindAsync("chat:other", other).WaitAsync(watchdog.Token)).Ok);
                await waiting.CancelAsync();
                await Assert.ThrowsAsync<OperationCanceledException>(() => extra);
                Assert.HasCount(4, Directory.GetFiles(temp, "*.ready"));
                await stop.CancelAsync();
                await Assert.ThrowsAsync<OperationCanceledException>(() => Task.WhenAll(active));
                Assert.IsTrue((await writer.WaitAsync(watchdog.Token)).Ok);
            }
            finally
            {
                await stop.CancelAsync();
            }

            using var shortSearch = new RipgrepSearchService(manager, files, executable, TimeSpan.FromMilliseconds(800));
            var timed = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => shortSearch.RunAsync(Context, query, default));
            Assert.AreEqual(ErrorCode.SearchTimeout, timed.Code);
            Assert.AreEqual(new ErrorDetails(ErrorReason.Deadline, 800, ErrorUnit.Milliseconds), timed.Details);
            Assert.HasCount(5, Directory.GetFiles(temp, "*.ready"));
            foreach (var marker in Directory.GetFiles(temp, "*.ready"))
            {
                var parent = int.Parse(Path.GetFileNameWithoutExtension(marker)[4..]);
                Assert.IsFalse(Directory.Exists($"/proc/{parent}"), "Direct child must have been reaped.");
                var child = (await File.ReadAllTextAsync(marker)).Trim();
                var stat = $"/proc/{child}/stat";
                // WaitForExitAsync reaps the direct child, not its asynchronously terminated descendants.
                var exited = false;
                var state = '?';
                for (var attempt = 0; attempt < 120; attempt++)
                {
                    try
                    {
                        var snapshot = await File.ReadAllTextAsync(stat);
                        var stateIndex = snapshot.LastIndexOf(')') + 2;
                        Assert.IsTrue(stateIndex > 1 && stateIndex < snapshot.Length, "Invalid /proc stat format.");
                        state = snapshot[stateIndex];
                        if (state is 'Z' or 'X' or 'x')
                        {
                            exited = true;
                            break;
                        }
                    }
                    catch (FileNotFoundException)
                    {
                        exited = true;
                        break;
                    }
                    catch (DirectoryNotFoundException)
                    {
                        exited = true;
                        break;
                    }

                    await Task.Delay(25);
                }

                Assert.IsTrue(exited, $"Descendant {child} is still running (state {state}) after the bounded reaping wait.");
            }

            Assert.IsTrue((await projects.BindAsync("chat:after-timeout", id)).Ok);
            await File.WriteAllTextAsync(executable, "#!/bin/sh\nexec rg \"$@\"\n");
            Assert.IsTrue((await search.RunAsync(Context, query, default)).Ok);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    #endregion

    #region Private Methods

    private static void AssertDetails(JsonElement envelope, string reason, long limit, string unit)
    {
        var details = envelope.GetProperty("error").GetProperty("details");
        CollectionAssert.AreEquivalent(new[] { "reason", "limit", "unit" }, details.EnumerateObject().Select(property => property.Name).ToArray());
        Assert.AreEqual(reason, details.GetProperty("reason").GetString());
        Assert.AreEqual(limit, details.GetProperty("limit").GetInt64());
        Assert.AreEqual(unit, details.GetProperty("unit").GetString());
    }

    private static async Task<string> Register(HttpClient client)
    {
        var reply = await CallToolAsync(client, "create_project", new { project_name = "Corpus" });
        var id = reply.GetProperty("data").GetProperty("project").GetProperty("project_id").GetString()!;
        await CallToolAsync(client, "bind_context", new { context_id = Context, project_id = id });
        return id;
    }

    private static Task<JsonElement> Note(HttpClient client, string projectId, string path, string content) =>
        CallToolAsync(client, "create_memory", new { context_id = Context, expected_project_id = projectId, path, content });

    #endregion

    #region Test Classes

    #endregion
}
