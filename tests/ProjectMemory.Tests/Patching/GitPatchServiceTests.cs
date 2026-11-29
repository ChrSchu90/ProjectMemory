namespace ProjectMemory.Tests.Patching;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.Configuration;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Patching;
using ProjectMemory.Project;
using ProjectMemory.Routing;
using ProjectMemory.Tests.Database;
using ProjectMemory.Tools;

/// <summary>Exercises bounded patch operations through the real store, project coordinator and Git adapter.</summary>
[TestClass]
public sealed class GitPatchServiceTests
{
    #region Static Fields

    private const string Context = "chat:Patch";
    private const string Note = "docs/note.md";
    private const string Original = "old\n";
    private const string Replacement = "new\n";
    private const string Change = "@@ -1 +1 @@\n-old\n+new\n";

    #endregion

    #region Private Fields

    #endregion

    #region Test Constructors

    #endregion

    #region Test Preparation

    #endregion

    #region Tests

    /// <summary>
    /// Verifies that version validation accepts stable supported Git and Git for Windows versions but rejects older or malformed versions.
    /// </summary>
    /// <param name="output">The version command's output.</param>
    /// <param name="supported">The expected compatibility decision.</param>
    [TestMethod]
    [DataRow("git version 2.54.1\n", true)]
    [DataRow("git version 2.54.1.windows.1\r\n", true)]
    [DataRow("git version 2.56.1", true)]
    [DataRow("git version 3.0.0", true)]
    [DataRow("git version 2.54.0", false)]
    [DataRow("git version 2.53.9.windows.9", false)]
    [DataRow("git version 2.56.0-rc0", false)]
    [DataRow("git version 2.54.1\nother", false)]
    [DataRow("other 2.54.1", false)]
    public void SupportedVersion(string output, bool supported) => Assert.AreEqual(supported, GitPatchService.SupportsVersion(output));

    /// <summary>
    /// Verifies that an unavailable executable fails startup validation using the fixed dependency error.
    /// </summary>
    /// <returns>The asynchronous dependency verification.</returns>
    [TestMethod]
    public async Task MissingGitFailsStartup()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        using var service = CreateService(fixture, executable: Path.Combine(fixture.Root, "missing-git"));
        var error = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => service.VerifyBinaryAsync(default));
        Assert.AreEqual(ErrorCode.PatchUnavailable, error.Code);
        Assert.IsFalse(Directory.Exists(Path.Combine(fixture.Root, ".patch-workspaces")));
    }

    /// <summary>
    /// Verifies that metadata validation accepts only one exact text record without a special-operation summary.
    /// </summary>
    [TestMethod]
    public void MetadataScope()
    {
        Assert.IsTrue(GitPatchService.IsSingleTextModification(Encoding.UTF8.GetBytes("12\t3\tdocs/Übersicht.md\0"), "docs/Übersicht.md"));
        Assert.IsTrue(GitPatchService.IsSingleTextModification("0\t0\tdocs/note.md\0"u8, Note));
        foreach (var output in new[] { "", "1\t1\tdocs/note.md", "-\t-\tdocs/note.md\0", "\t1\tdocs/note.md\0",
            "1\t+1\tdocs/note.md\0", "1\t1\tdocs/Note.md\0", "1\t1\t../docs/note.md\0", "1\t1\t\0docs/note.md\0docs/other.md\0",
            "1\t1\tdocs/note.md\0" + "1\t0\textra.md\0", "1\t1\tdocs/note.md\0 mode change 100644 => 100755 docs/note.md\n" })
        {
            Assert.IsFalse(GitPatchService.IsSingleTextModification(Encoding.UTF8.GetBytes(output), Note));
        }
    }

    /// <summary>
    /// Verifies that regular and abbreviated text patches preserve exact bytes, including empty files and unchanged results.
    /// </summary>
    /// <param name="original">The original UTF-8 text.</param>
    /// <param name="hunks">The unified diff hunks.</param>
    /// <param name="expected">The exact expected content.</param>
    /// <param name="fullHeader">Whether to include the Git file header.</param>
    /// <returns>The asynchronous patch verification.</returns>
    [TestMethod]
    [DataRow("old\n", Change, "new\n", false)]
    [DataRow("one\ntwo\n", "@@ -1,2 +1,3 @@\n one\n two\n+three\n", "one\ntwo\nthree\n", true)]
    [DataRow("one\nthree\n", "@@ -1,2 +1,3 @@\n one\n+two\n three\n", "one\ntwo\nthree\n", true)]
    [DataRow("one\ntwo\nthree\n", "@@ -1,3 +1,2 @@\n one\n-two\n three\n", "one\nthree\n", true)]
    [DataRow("", "@@ -0,0 +1 @@\n+first\n", "first\n", true)]
    [DataRow("old\n", "@@ -1 +0,0 @@\n-old\n", "", true)]
    [DataRow("old\n", "@@ -1 +1 @@\n-old\n+old\n", "old\n", true)]
    [DataRow("\uFEFFHeading\r\nold\r\nend", "@@ -1,3 +1,3 @@\n \uFEFFHeading\r\n-old\r\n+new  \r\n end\n\\ No newline at end of file\n", "\uFEFFHeading\r\nnew  \r\nend", true)]
    [DataRow("head\na\nb\nc\nd\ne\nf\ng\ntail\n", "@@ -1,2 +1,2 @@\n-head\n+start\n a\n@@ -8,2 +8,2 @@\n g\n-tail\n+end\n", "start\na\nb\nc\nd\ne\nf\ng\nend\n", true)]
    public async Task AppliesExactBytes(string original, string hunks, string expected, bool fullHeader)
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        using var service = CreateService(fixture);
        await service.VerifyBinaryAsync(default);
        service.Preflight(default);
        var id = await RegisterAsync(fixture, Context);
        var store = fixture.Services.GetRequiredService<MemoryFileStore>();
        var created = store.Write(id, Note, original, null, default);
        var file = FilePath(fixture, id, Note);
        File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var before = File.GetLastWriteTimeUtc(file);
        var result = await service.RunAsync(Context, id.ToString(), created.ContentHash, Note, Diff(hunks, fullHeader), default);
        Assert.IsTrue(result.Ok);
        Assert.AreEqual(id, result.Data!.ProjectId);
        Assert.AreEqual(Note, result.Data.Path);
        var bytes = Encoding.UTF8.GetBytes(expected);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file));
        Assert.AreEqual(Hash(bytes), result.Data.ContentHash);
        if (original == expected)
        {
            Assert.AreEqual(before, File.GetLastWriteTimeUtc(file));
        }
        else
        {
            var conflict = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => service.RunAsync(Context, id.ToString(), created.ContentHash, Note, Diff(hunks, fullHeader), default));
            Assert.AreEqual(ErrorCode.Conflict, conflict.Code);
        }

        AssertClean(fixture);
    }

    /// <summary>
    /// Verifies that Git-quoted Unicode and space-containing paths address exactly the named Markdown note.
    /// </summary>
    /// <returns>The asynchronous path verification.</returns>
    [TestMethod]
    public async Task QuotedUnicodePath()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        using var service = CreateService(fixture);
        await service.VerifyBinaryAsync(default);
        service.Preflight(default);
        var id = await RegisterAsync(fixture, Context);
        const string note = "docs/Übersicht note.md";
        const string quoted = "docs/\\303\\234bersicht note.md";
        var patch = $"diff --git \"a/{quoted}\" \"b/{quoted}\"\n--- \"a/{quoted}\"\n+++ \"b/{quoted}\"\n" + Change;
        var created = fixture.Services.GetRequiredService<MemoryFileStore>().Write(id, note, Original, null, default);
        var result = await service.RunAsync(Context, id.ToString(), created.ContentHash, note, patch, default);
        Assert.IsTrue(result.Ok);
        Assert.AreEqual(Replacement, File.ReadAllText(FilePath(fixture, id, note)));
        AssertClean(fixture);
    }

    /// <summary>
    /// Verifies that operations outside the single-note text scope never change the original or create persistent extra files.
    /// </summary>
    /// <returns>The asynchronous scope and atomicity verification.</returns>
    [TestMethod]
    public async Task RejectsOutOfScopePatches()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        using var service = CreateService(fixture);
        await service.VerifyBinaryAsync(default);
        service.Preflight(default);
        var id = await RegisterAsync(fixture, Context);
        var created = fixture.Services.GetRequiredService<MemoryFileStore>().Write(id, Note, Original, null, default);
        var addition = "diff --git a/docs/extra.md b/docs/extra.md\nnew file mode 100644\n--- /dev/null\n+++ b/docs/extra.md\n@@ -0,0 +1 @@\n+extra\n";
        foreach (var patch in new[] { addition, Diff(Change) + addition,
            "diff --git a/docs/note.md b/docs/note.md\ndeleted file mode 100644\n--- a/docs/note.md\n+++ /dev/null\n@@ -1 +0,0 @@\n-old\n",
            "diff --git a/docs/note.md b/docs/renamed.md\nsimilarity index 100%\nrename from docs/note.md\nrename to docs/renamed.md\n",
            "diff --git a/docs/note.md b/docs/copy.md\nsimilarity index 100%\ncopy from docs/note.md\ncopy to docs/copy.md\n",
            "diff --git a/docs/note.md b/docs/note.md\nold mode 100644\nnew mode 100755\n",
            "diff --git a/docs/note.md b/docs/note.md\nold mode 100644\nnew mode 120000\n--- a/docs/note.md\n+++ b/docs/note.md\n" + Change,
            "diff --git a/docs/note.md b/docs/note.md\nGIT binary patch\nliteral 1\nX\n",
            Diff(Change).Replace(Note, "../note.md", StringComparison.Ordinal),
            Diff(Change).Replace(Note, "docs/Note.md", StringComparison.Ordinal),
            Diff(Change).Replace(Note, "docs/missing.md", StringComparison.Ordinal),
            Diff(Change).Replace("-old", "-not present", StringComparison.Ordinal),
            Diff(Change) + Diff(Change), "", "not a patch", Diff(Change) + "\0" })
        {
            var failure = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => service.RunAsync(Context, id.ToString(), created.ContentHash, Note, patch, default));
            Assert.AreEqual(ErrorCode.InvalidPatch, failure.Code, patch);
            Assert.AreEqual(Original, File.ReadAllText(FilePath(fixture, id, Note)));
            Assert.HasCount(1, Directory.GetFiles(Path.Combine(fixture.Root, "projects", id.ToString()), "*", SearchOption.AllDirectories));
            AssertClean(fixture);
        }
    }

    /// <summary>
    /// Verifies that stale identity, archived projects, missing notes, invalid input and size limits fail without publishing bytes.
    /// </summary>
    /// <returns>The asynchronous validation verification.</returns>
    [TestMethod]
    public async Task PreconditionsAndLimits()
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        using var service = CreateService(fixture);
        await service.VerifyBinaryAsync(default);
        service.Preflight(default);
        var id = await RegisterAsync(fixture, Context);
        var other = await RegisterAsync(fixture, "chat:OtherPatch");
        var store = fixture.Services.GetRequiredService<MemoryFileStore>();
        var created = store.Write(id, Note, Original, null, default);
        var hash = created.ContentHash;
        var mismatch = await service.RunAsync(Context, other.ToString(), hash, Note, Diff(Change), default);
        Assert.AreEqual(ErrorCode.ProjectMismatch, mismatch.Error!.Code);
        Assert.AreEqual(ErrorCode.InvalidArgument, (await service.RunAsync(Context, id.ToString(), "bad", Note, Diff(Change), default)).Error!.Code);
        Assert.AreEqual(ErrorCode.InvalidPath, (await service.RunAsync(Context, id.ToString(), hash, "../note.md", Diff(Change), default)).Error!.Code);
        var missing = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => service.RunAsync(Context, id.ToString(), hash, "missing.md", Diff(Change), default));
        Assert.AreEqual(ErrorCode.MemoryNotFound, missing.Code);
        var tooLarge = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => service.RunAsync(Context, id.ToString(), hash, Note, new string('é', GitPatchService.MaximumPatchBytes / 2 + 1), default));
        Assert.AreEqual(ErrorCode.PatchLimit, tooLarge.Code);
        Assert.AreEqual(new ErrorDetails(ErrorReason.PatchBytes, GitPatchService.MaximumPatchBytes, ErrorUnit.Bytes), tooLarge.Details);
        var oversizedResult = Diff("@@ -1 +1 @@\n-old\n+" + new string('x', MemoryFileStore.MaximumBytes) + "\n");
        var resultLimit = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => service.RunAsync(Context, id.ToString(), hash, Note, oversizedResult, default));
        Assert.AreEqual(ErrorCode.ContentTooLarge, resultLimit.Code);
        Assert.AreEqual(Original, File.ReadAllText(FilePath(fixture, id, Note)));
        var projects = fixture.Services.GetRequiredService<ProjectManager>();
        Assert.IsTrue((await projects.SetProjectStatusAsync(id.ToString(), ProjectStatus.Archived)).Ok);
        Assert.AreEqual(ErrorCode.ProjectArchived, (await service.RunAsync(Context, id.ToString(), hash, Note, Diff(Change), default)).Error!.Code);
        Assert.IsTrue((await projects.SetProjectStatusAsync(id.ToString(), ProjectStatus.Active)).Ok);
        foreach (var legacy in new[] { new byte[] { 0 }, new byte[] { 0xff } })
        {
            File.WriteAllBytes(FilePath(fixture, id, Note), legacy);
            var invalid = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => service.RunAsync(Context, id.ToString(), Hash(legacy), Note, Diff(Change), default));
            Assert.AreEqual(legacy[0] == 0 ? ErrorCode.InvalidContent : ErrorCode.InvalidEncoding, invalid.Code);
            CollectionAssert.AreEqual(legacy, File.ReadAllBytes(FilePath(fixture, id, Note)));
        }

        AssertClean(fixture);
    }

    /// <summary>
    /// Verifies that a waiting same-project reader observes the committed patch, another project remains readable, and cancellation before commit preserves the original.
    /// </summary>
    /// <param name="cancel">Whether to cancel at the managed publication checkpoint.</param>
    /// <returns>The asynchronous lock and commit verification.</returns>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ExclusiveLockCoversPublication(bool cancel)
    {
        await using var fixture = await DatabaseFixture.CreateAsync();
        var id = await RegisterAsync(fixture, Context);
        var other = await RegisterAsync(fixture, "chat:OtherPatch");
        var store = fixture.Services.GetRequiredService<MemoryFileStore>();
        var hash = store.Write(id, Note, Original, null, default).ContentHash;
        store.Write(other, Note, Original, null, default);
        using var release = new ManualResetEventSlim();
        var staged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();
        var observed = new MemoryFileStore(Options.Create(new ProjectMemoryOptions { DataDirectory = fixture.Root }), point =>
        {
            if (point != LifecycleCheckpoint.Staged)
                return;
            staged.SetResult();
            Assert.IsTrue(release.Wait(TimeSpan.FromSeconds(10)));
        });
        using var service = CreateService(fixture, observed);
        await service.VerifyBinaryAsync(default);
        service.Preflight(default);
        var manager = Manager(fixture);
        var patch = Task.Run(() => service.RunAsync(Context, id.ToString(), hash, Note, Diff(Change), stop.Token));
        using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try
        {
            await staged.Task.WaitAsync(watchdog.Token);
            var reader = manager.RunAsync(Context, project => store.Read(project, Note, 1, int.MaxValue), watchdog.Token);
            Assert.IsFalse(reader.IsCompleted);
            var otherRead = await manager.RunAsync("chat:OtherPatch", project => store.Read(project, Note, 1, int.MaxValue), watchdog.Token);
            Assert.AreEqual(Original, otherRead.Data!.Content);
            Assert.AreEqual(Original, File.ReadAllText(FilePath(fixture, id, Note)));
            if (cancel)
            {
                await stop.CancelAsync();
            }

            release.Set();
            if (cancel)
                await Assert.ThrowsAsync<OperationCanceledException>(() => patch);
            else
                Assert.IsTrue((await patch).Ok);
            Assert.AreEqual(cancel ? Original : Replacement, (await reader.WaitAsync(watchdog.Token)).Data!.Content);
            AssertClean(fixture);
        }
        finally
        {
            release.Set();
            await stop.CancelAsync();
            try
            {
                await patch;
            }
            catch (OperationCanceledException) { }
        }
    }

    /// <summary>
    /// Verifies that four independent patches own distinct workspaces, a queued fifth patch does not lock its project, and cancellation reclaims every slot and workspace.
    /// </summary>
    /// <returns>The asynchronous process-admission verification.</returns>
    [TestMethod]
    public async Task AdmissionAndDeadlineCleanup()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Inconclusive("The deterministic child fixture uses a Linux shell.");
            return;
        }

        await using var fixture = await DatabaseFixture.CreateAsync();
        var executable = Path.Combine(fixture.Root, "wait-git");
        await File.WriteAllTextAsync(executable, "#!/bin/sh\n/bin/cat >/dev/null\nexec /bin/sleep 60\n");
        File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        using var service = CreateService(fixture, executable: executable);
        service.Preflight(default);
        var store = fixture.Services.GetRequiredService<MemoryFileStore>();
        var ids = new List<Guid>();
        var hashes = new List<string>();
        for (var index = 0; index < 5; index++)
        {
            var id = await RegisterAsync(fixture, $"chat:Patch{index}");
            ids.Add(id);
            hashes.Add(store.Write(id, Note, Original, null, default).ContentHash);
        }

        using var stop = new CancellationTokenSource();
        using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var active = Enumerable.Range(0, 4).Select(index => service.RunAsync($"chat:Patch{index}", ids[index].ToString(), hashes[index], Note, Diff(Change), stop.Token)).ToArray();
        var root = Path.Combine(fixture.Root, ".patch-workspaces");
        try
        {
            while (Directory.GetDirectories(root).Length != 4)
            {
                await Task.Delay(10, watchdog.Token);
            }

            using var waiting = new CancellationTokenSource();
            var extra = service.RunAsync("chat:Patch4", ids[4].ToString(), hashes[4], Note, Diff(Change), waiting.Token);
            Assert.IsFalse(extra.IsCompleted);
            var read = await Manager(fixture).RunAsync("chat:Patch4", id => store.Read(id, Note, 1, int.MaxValue), watchdog.Token);
            Assert.AreEqual(Original, read.Data!.Content);
            await waiting.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => extra);
            Assert.HasCount(4, Directory.GetDirectories(root));
            await stop.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => Task.WhenAll(active));
            AssertClean(fixture);
            using var shortService = CreateService(fixture, executable: executable, timeout: TimeSpan.FromMilliseconds(800));
            var failure = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => shortService.RunAsync("chat:Patch0", ids[0].ToString(), hashes[0], Note, Diff(Change), default));
            Assert.AreEqual(ErrorCode.PatchTimeout, failure.Code);
            Assert.AreEqual(new ErrorDetails(ErrorReason.Deadline, 800, ErrorUnit.Milliseconds), failure.Details);
            AssertClean(fixture);
            foreach (var id in ids)
            {
                Assert.AreEqual(Original, File.ReadAllText(FilePath(fixture, id, Note)));
            }
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await Task.WhenAll(active);
            }
            catch (OperationCanceledException) { }
        }
    }

    #endregion

    #region Private Methods

    private static MemoryManager Manager(DatabaseFixture fixture) => new(fixture.Services.GetRequiredService<ProjectManager>(), fixture.Services.GetRequiredService<ProjectLocks>());

    private static GitPatchService CreateService(DatabaseFixture fixture, MemoryFileStore? store = null, string executable = "git", TimeSpan? timeout = null) =>
        new(Manager(fixture), store ?? fixture.Services.GetRequiredService<MemoryFileStore>(), NullLogger<GitPatchService>.Instance, executable, timeout ?? TimeSpan.FromSeconds(20));

    private static async Task<Guid> RegisterAsync(DatabaseFixture fixture, string context)
    {
        var projects = fixture.Services.GetRequiredService<ProjectManager>();
        var created = await projects.CreateProjectAsync(context);
        Assert.IsTrue(created.Ok);
        var id = created.Data!.Project.ProjectId;
        Assert.IsTrue((await projects.BindAsync(context, id.ToString())).Ok);
        return id;
    }

    private static string Diff(string hunks, bool full = true) => (full ? $"diff --git a/{Note} b/{Note}\n" : "") + $"--- a/{Note}\n+++ b/{Note}\n" + hunks;

    private static string FilePath(DatabaseFixture fixture, Guid id, string path) => Path.Combine(fixture.Root, "projects", id.ToString(), path.Replace('/', Path.DirectorySeparatorChar));

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static void AssertClean(DatabaseFixture fixture) => Assert.HasCount(0, Directory.GetFileSystemEntries(Path.Combine(fixture.Root, ".patch-workspaces")));

    #endregion

    #region Test Classes

    #endregion
}
