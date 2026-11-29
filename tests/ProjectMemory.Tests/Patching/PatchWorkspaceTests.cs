namespace ProjectMemory.Tests.Patching;

using System;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Patching;
using ProjectMemory.Tools;

/// <summary>Exercises workspace ownership, the exact result boundary and abandoned-tree recovery.</summary>
[TestClass]
public sealed class PatchWorkspaceTests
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
    /// Verifies that two workspaces for the same relative note are independent, private and removed on disposal.
    /// </summary>
    [TestMethod]
    public void IndependentWorkspaces()
    {
        var root = CreateRoot();
        try
        {
            PatchWorkspace.Preflight(root, default);
            using (var first = new PatchWorkspace(root, "docs/note.md", NullLogger.Instance))
            using (var second = new PatchWorkspace(root, "docs/note.md", NullLogger.Instance))
            {
                Assert.AreNotEqual(first.DirectoryPath, second.DirectoryPath);
                Assert.IsTrue(Guid.TryParseExact(Path.GetFileName(first.DirectoryPath), "N", out _));
                first.Stage("first\n"u8.ToArray(), default);
                second.Stage("second\n"u8.ToArray(), default);
                CollectionAssert.AreEqual("first\n"u8.ToArray(), first.ReadResult(default));
                CollectionAssert.AreEqual("second\n"u8.ToArray(), second.ReadResult(default));
                if (!OperatingSystem.IsWindows())
                {
                    Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(first.DirectoryPath));
                    Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(first.DirectoryPath, "docs", "note.md")));
                }

                File.WriteAllText(Path.Combine(first.DirectoryPath, "extra.md"), "unexpected");
                Assert.AreEqual(ErrorCode.PatchFailed, Assert.ThrowsExactly<MemoryFileException>(() => first.ReadResult(default)).Code);
                CollectionAssert.AreEqual("second\n"u8.ToArray(), second.ReadResult(default));
            }

            Assert.HasCount(0, Directory.GetFileSystemEntries(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Verifies that startup recovery removes canonical abandoned workspaces but refuses unknown entries without deleting any workspaces first.
    /// </summary>
    [TestMethod]
    public void StartupCleanupRequiresOwnedNames()
    {
        var root = CreateRoot();
        try
        {
            var abandoned = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"), "docs"));
            var note = Path.Combine(abandoned.FullName, "note.md");
            File.WriteAllText(note, "abandoned");
            var unknown = Path.Combine(root, "unrelated");
            File.WriteAllText(unknown, "preserve");
            Assert.AreEqual(ErrorCode.UnsafePath, Assert.ThrowsExactly<MemoryFileException>(() => PatchWorkspace.Preflight(root, default)).Code);
            Assert.AreEqual("abandoned", File.ReadAllText(note));
            Assert.AreEqual("preserve", File.ReadAllText(unknown));
            File.Delete(unknown);
            PatchWorkspace.Preflight(root, default);
            Assert.HasCount(0, Directory.GetFileSystemEntries(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Verifies that cleanup and result reads refuse symbolic links without following them to an outside file or directory.
    /// </summary>
    [TestMethod]
    public void RejectsLinks()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Inconclusive("This symlink fixture requires the Linux filesystem capability.");
            return;
        }

        var root = CreateRoot();
        var outside = CreateRoot();
        try
        {
            var note = Path.Combine(outside, "note.md");
            File.WriteAllText(note, "outside");
            using (var workspace = new PatchWorkspace(root, "note.md", NullLogger.Instance))
            {
                File.CreateSymbolicLink(Path.Combine(workspace.DirectoryPath, "note.md"), note);
                Assert.AreEqual(ErrorCode.UnsafePath, Assert.ThrowsExactly<MemoryFileException>(() => workspace.ReadResult(default)).Code);
                Assert.AreEqual(ErrorCode.UnsafePath, Assert.ThrowsExactly<MemoryFileException>(() => PatchWorkspace.Preflight(root, default)).Code);
                Assert.AreEqual("outside", File.ReadAllText(note));
                File.Delete(Path.Combine(workspace.DirectoryPath, "note.md"));
            }

            var link = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateSymbolicLink(link, outside);
            Assert.AreEqual(ErrorCode.UnsafePath, Assert.ThrowsExactly<MemoryFileException>(() => PatchWorkspace.Preflight(root, default)).Code);
            Assert.AreEqual("outside", File.ReadAllText(note));
            Directory.Delete(link);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    #endregion

    #region Private Methods

    private static string CreateRoot() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ProjectMemory.Tests", Guid.NewGuid().ToString("N"))).FullName;

    #endregion

    #region Test Classes

    #endregion
}
