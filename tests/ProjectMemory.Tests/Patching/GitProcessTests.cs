namespace ProjectMemory.Tests.Patching;

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Patching;
using ProjectMemory.Tools;

/// <summary>Exercises the raw process transport and its independent cumulative pipe budgets.</summary>
[TestClass]
public sealed class GitProcessTests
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
    /// Verifies that the process adapter reports a missing executable with the stable patch dependency error.
    /// </summary>
    /// <returns>The asynchronous failure verification.</returns>
    [TestMethod]
    public async Task MissingExecutable()
    {
        var root = CreateRoot();
        try
        {
            var error = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => new GitProcess(Path.Combine(root, "missing"))
                .RunAsync(root, [], ReadOnlyMemory<byte>.Empty, default));
            Assert.AreEqual(ErrorCode.PatchUnavailable, error.Code);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// Verifies that stdin and stdout remain byte-exact and stdout/stderr limits accumulate across invocations.
    /// </summary>
    /// <returns>The asynchronous pipe verification.</returns>
    [TestMethod]
    public async Task RawPipesAndCumulativeBudgets()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Inconclusive("The deterministic process fixture uses a Linux shell.");
            return;
        }

        var root = CreateRoot();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var original = new byte[32 * 1024];
            new Random(42).NextBytes(original);
            var process = new GitProcess("/bin/sh");
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var result = await process.RunAsync(root, ["-c", "/bin/cat"], original, timeout.Token);
                Assert.AreEqual(0, result.ExitCode);
                CollectionAssert.AreEqual(original, result.Output);
            }

            var stdout = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => process.RunAsync(root, ["-c", "printf x"], ReadOnlyMemory<byte>.Empty, timeout.Token));
            Assert.AreEqual(ErrorCode.PatchLimit, stdout.Code);
            Assert.AreEqual(new ErrorDetails(ErrorReason.StdoutBytes, 64 * 1024, ErrorUnit.Bytes), stdout.Details);
            var errors = new GitProcess("/bin/sh");
            Assert.AreEqual(0, (await errors.RunAsync(root, ["-c", "/usr/bin/head -c 16384 /dev/zero >&2"], ReadOnlyMemory<byte>.Empty, timeout.Token)).ExitCode);
            Assert.AreEqual(0, (await errors.RunAsync(root, ["-c", "/usr/bin/head -c 16384 /dev/zero >&2"], ReadOnlyMemory<byte>.Empty, timeout.Token)).ExitCode);
            var stderr = await Assert.ThrowsExactlyAsync<MemoryFileException>(() => errors.RunAsync(root, ["-c", "printf x >&2"], ReadOnlyMemory<byte>.Empty, timeout.Token));
            Assert.AreEqual(ErrorCode.PatchLimit, stderr.Code);
            Assert.AreEqual(new ErrorDetails(ErrorReason.StderrBytes, 32 * 1024, ErrorUnit.Bytes), stderr.Details);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// Verifies that cancellation terminates and reaps a child that does not read its input.
    /// </summary>
    /// <returns>The asynchronous cancellation verification.</returns>
    [TestMethod]
    public async Task CancellationReapsChild()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Inconclusive("The deterministic reaping fixture uses /proc and a Linux shell.");
            return;
        }

        var root = CreateRoot();
        using var stop = new CancellationTokenSource();
        using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var process = new GitProcess("/bin/sh").RunAsync(root, ["-c", "echo $$ > pid; exec /bin/sleep 60"], new byte[1024 * 1024], stop.Token);
        try
        {
            var marker = Path.Combine(root, "pid");
            var pid = 0;
            while (!File.Exists(marker) || !int.TryParse(File.ReadAllText(marker).Trim(), out pid))
            {
                await Task.Delay(10, watchdog.Token);
            }

            await stop.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => process.WaitAsync(watchdog.Token));
            Assert.IsFalse(Directory.Exists($"/proc/{pid}"));
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await process;
            }
            catch (OperationCanceledException) { }
            finally
            {
                Directory.Delete(root, true);
            }
        }
    }

    /// <summary>
    /// Verifies that a real Git apply operation does not discover or operate on an ancestor repository or its attributes.
    /// </summary>
    /// <returns>The asynchronous isolation verification.</returns>
    [TestMethod]
    public async Task DoesNotDiscoverAncestorRepository()
    {
        var root = CreateRoot();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            // Minimal valid repository shape: its config would disable whitespace preservation if it were discovered.
            Directory.CreateDirectory(Path.Combine(root, ".git", "objects"));
            Directory.CreateDirectory(Path.Combine(root, ".git", "refs"));
            File.WriteAllText(Path.Combine(root, ".git", "HEAD"), "ref: refs/heads/main\n");
            File.WriteAllText(Path.Combine(root, ".git", "config"), "[core]\nrepositoryformatversion = 0\n[apply]\nwhitespace = fix\n");
            File.WriteAllText(Path.Combine(root, ".gitattributes"), "*.md text eol=crlf\n");
            var workspace = Directory.CreateDirectory(Path.Combine(root, "workspace")).FullName;
            var outer = Path.Combine(root, "note.md");
            var inner = Path.Combine(workspace, "note.md");
            File.WriteAllBytes(outer, "old\n"u8.ToArray());
            File.WriteAllBytes(inner, "old\n"u8.ToArray());
            var git = new GitProcess("git");
            var input = "--- a/note.md\n+++ b/note.md\n@@ -1 +1 @@\n-old\n+new  \n"u8.ToArray();
            var check = await git.RunAsync(workspace, ["apply", "--check", "--numstat", "-z", "--summary", "--whitespace=nowarn", "-p1", "-"], input, timeout.Token);
            Assert.AreEqual(0, check.ExitCode);
            Assert.IsTrue(GitPatchService.IsSingleTextModification(check.Output, "note.md"));
            CollectionAssert.AreEqual("old\n"u8.ToArray(), File.ReadAllBytes(inner));
            var apply = await git.RunAsync(workspace, ["apply", "--whitespace=nowarn", "-p1", "-"], input, timeout.Token);
            Assert.AreEqual(0, apply.ExitCode);
            CollectionAssert.AreEqual("old\n"u8.ToArray(), File.ReadAllBytes(outer));
            CollectionAssert.AreEqual("new  \n"u8.ToArray(), File.ReadAllBytes(inner));
            Assert.IsFalse(File.Exists(Path.Combine(root, ".git", "index")));
            Assert.HasCount(1, Directory.GetFileSystemEntries(workspace));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    #endregion

    #region Private Methods

    private static string CreateRoot() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ProjectMemory.Tests", Guid.NewGuid().ToString("N"))).FullName;

    #endregion

    #region Test Classes

    #endregion
}
