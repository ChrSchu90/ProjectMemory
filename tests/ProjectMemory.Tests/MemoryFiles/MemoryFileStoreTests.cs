namespace ProjectMemory.Tests.MemoryFiles;

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.Configuration;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Search;
using ProjectMemory.Tools;

/// <summary>
/// Exercises managed file publication, recovery and validation boundaries on private fixtures.
/// </summary>
[TestClass]
public sealed class MemoryFileStoreTests
{
    #region Static Fields

    private const string PathInProject = "nested/file.md";

    #endregion

    #region Private Fields

    private readonly Guid _project = Guid.NewGuid();
    private string _root = null!;
    private string _parent = null!;
    private string _outside = null!;
    private MemoryFileStore _store = null!;
    private Action<LifecycleCheckpoint>? _observe;

    #endregion

    #region Test Constructors

    #endregion

    #region Test Preparation

    /// <summary>
    /// Creates a disposable data root and a separate sentinel directory.
    /// </summary>
    [TestInitialize]
    public void Initialize()
    {
        _root = Directory.CreateTempSubdirectory("pm-store-").FullName;
        _outside = Directory.CreateTempSubdirectory("pm-sentinel-").FullName;
        _parent = Path.Combine(_root, "projects", _project.ToString("D"), "nested");
        Directory.CreateDirectory(_parent);
        File.WriteAllText(Path.Combine(_outside, "file.md"), "outside");
        _store = new MemoryFileStore(Options.Create(new ProjectMemoryOptions { DataDirectory = _root }), point => _observe?.Invoke(point));
    }

    /// <summary>
    /// Removes only the directories created by this test.
    /// </summary>
    [TestCleanup]
    public void Cleanup()
    {
        if (_root is not null)
        {
            Directory.Delete(_root, true);
        }

        if (_outside is not null)
        {
            Directory.Delete(_outside, true);
        }
    }

    #endregion

    #region Tests

    /// <summary>
    /// Verifies that a move preserves raw bytes, including readable legacy NUL content, and creates only missing destination folders.
    /// </summary>
    /// <param name="content">The exact UTF-8 fixture text.</param>
    [TestMethod]
    [DataRow("")]
    [DataRow("\uFEFFa\r\né\nlast  ")]
    [DataRow("legacy\0content")]
    public void MovePreservesBytesAndHash(string content)
    {
        var source = Path.Combine(_parent, "file.md");
        var bytes = Encoding.UTF8.GetBytes(content);
        File.WriteAllBytes(source, bytes);
        var original = _store.Read(_project, PathInProject, 1, int.MaxValue);
        const string destinationPath = "new/deeper/note.md";
        var destination = Path.Combine(_root, "projects", _project.ToString("D"), "new", "deeper", "note.md");
        var unchanged = _store.Move(_project, PathInProject, PathInProject, original.ContentHash.ToUpperInvariant(), default);
        Assert.AreEqual(PathInProject, unchanged.Path);
        Assert.AreEqual(original.ContentHash, unchanged.ContentHash);
        Assert.IsTrue(File.Exists(source));
        var moved = _store.Move(_project, PathInProject, destinationPath, original.ContentHash, default);
        Assert.AreEqual(_project, moved.ProjectId);
        Assert.AreEqual(destinationPath, moved.Path);
        Assert.AreEqual(original.ContentHash, moved.ContentHash);
        Assert.IsFalse(File.Exists(source));
        Assert.IsTrue(Directory.Exists(_parent));
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(destination));
        Assert.AreEqual(original.ContentHash, _store.Read(_project, destinationPath, 1, int.MaxValue).ContentHash);
        Refused(() => _store.Move(_project, PathInProject, destinationPath, original.ContentHash, default), ErrorCode.MemoryNotFound);
    }

    /// <summary>
    /// Verifies that rejected and cancelled moves preserve the original and never overwrite an existing note.
    /// </summary>
    [TestMethod]
    public void MoveRejectsConflictsAndInvalidTargets()
    {
        var original = _store.Write(_project, PathInProject, "original", null, default);
        var other = _store.Write(_project, "nested/occupied.md", "occupied", null, default);
        var source = Path.Combine(_parent, "file.md");
        Refused(() => _store.Move(_project, PathInProject, "new/note.md", new string('0', 64), default), ErrorCode.Conflict);
        Refused(() => _store.Move(_project, PathInProject, PathInProject, new string('0', 64), default), ErrorCode.Conflict);
        Refused(() => _store.Move(_project, PathInProject, "nested/occupied.md", original.ContentHash, default), ErrorCode.AlreadyExists);
        Refused(() => _store.Move(_project, PathInProject, "../escape.md", original.ContentHash, default), ErrorCode.InvalidPath);
        Refused(() => _store.Move(_project, "../file.md", "new/note.md", original.ContentHash, default), ErrorCode.InvalidPath);
        Directory.CreateDirectory(Path.Combine(_parent, "directory.md"));
        Refused(() => _store.Move(_project, PathInProject, "nested/directory.md", original.ContentHash, default), ErrorCode.UnsafePath);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() => _store.Move(_project, PathInProject, "new/note.md", original.ContentHash, cancelled.Token));
        Assert.AreEqual("original", File.ReadAllText(source));
        Assert.AreEqual(other.ContentHash, _store.Read(_project, "nested/occupied.md", 1, 1).ContentHash);
        Assert.IsFalse(Directory.Exists(Path.Combine(_root, "projects", _project.ToString("D"), "new")));
    }

    /// <summary>
    /// Verifies that a case-only move is permitted only if the new spelling is a distinct, absent path on the filesystem.
    /// </summary>
    [TestMethod]
    public void MoveRespectsExactCase()
    {
        var original = _store.Write(_project, PathInProject, "original", null, default);
        var source = Path.Combine(_parent, "file.md");
        var target = Path.Combine(_parent, "File.md");
        if (File.Exists(target))
        {
            Refused(() => _store.Move(_project, PathInProject, "nested/File.md", original.ContentHash, default), ErrorCode.UnsafePath);
            Assert.IsTrue(File.Exists(source));
            CollectionAssert.AreEqual(new[] { source }, Directory.GetFiles(_parent));
        }
        else
        {
            var moved = _store.Move(_project, PathInProject, "nested/File.md", original.ContentHash, default);
            Assert.AreEqual(original.ContentHash, moved.ContentHash);
            Assert.IsFalse(File.Exists(source));
            Assert.AreEqual("original", File.ReadAllText(target));
        }
    }

    /// <summary>
    /// Verifies that invalid UTF-8 and oversized notes cannot be moved even with their actual hashes.
    /// </summary>
    /// <param name="oversized">Whether to use an oversized valid file instead of invalid UTF-8.</param>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void MoveRejectsUnreadableSource(bool oversized)
    {
        var source = Path.Combine(_parent, "file.md");
        var bytes = oversized ? new byte[MemoryFileStore.MaximumBytes + 1] : new byte[] { 0xff };
        File.WriteAllBytes(source, bytes);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        Refused(() => _store.Move(_project, PathInProject, "new/note.md", hash, default), oversized ? ErrorCode.ContentTooLarge : ErrorCode.InvalidEncoding);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(source));
        Assert.IsFalse(Directory.Exists(Path.Combine(_root, "projects", _project.ToString("D"), "new")));
    }

    /// <summary>
    /// Verifies that symlinks, dangling links and directories cannot be read, updated or removed as memories.
    /// </summary>
    /// <param name="kind">The unsafe entry type.</param>
    [TestMethod]
    [DataRow("symlink")]
    [DataRow("dangling")]
    [DataRow("directory")]
    public void RefusesUnsafeLeaf(string kind)
    {
        var file = Path.Combine(_parent, "file.md");
        var outside = Path.Combine(_outside, "file.md");
        switch (kind)
        {
            case "symlink":
                File.CreateSymbolicLink(file, outside);
                break;
            case "dangling":
                File.CreateSymbolicLink(file, Path.Combine(_outside, "missing"));
                break;
            default:
                Directory.CreateDirectory(file);
                break;
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData("outside"u8));
        Refused(() => _store.Read(_project, PathInProject, 1, 1), ErrorCode.UnsafePath);
        Refused(() => _store.Write(_project, PathInProject, "new", hash, default), ErrorCode.UnsafePath);
        Refused(() => _store.Write(_project, PathInProject, "new", null, default), ErrorCode.UnsafePath);
        Refused(() => _store.Delete(_project, PathInProject, hash, default), ErrorCode.UnsafePath);
        Refused(() => _store.Move(_project, PathInProject, "new.md", hash, default), ErrorCode.UnsafePath);
        var safe = _store.Write(_project, "source.md", "source", null, default);
        Refused(() => _store.Move(_project, "source.md", PathInProject, safe.ContentHash, default), ErrorCode.UnsafePath);
        Assert.AreEqual("source", _store.Read(_project, "source.md", 1, 1).Content);
        File.Delete(Path.Combine(_root, "projects", _project.ToString("D"), "source.md"));
        if (kind != "directory")
        {
            Refused(() => _store.List(_project, "", 0, 50, default), ErrorCode.UnsafePath);
            Refused(() => Search("outside", "", 0, 50, default), ErrorCode.UnsafePath);
        }
        Assert.AreEqual("outside", File.ReadAllText(outside));
        Assert.HasCount(1, Directory.GetFileSystemEntries(_parent));
    }

    /// <summary>
    /// Verifies that an open reader retains the whole old file while fresh opens see the complete publication.
    /// </summary>
    [TestMethod]
    public void PublicationSwitchesCompleteFile()
    {
        var file = Path.Combine(_parent, "file.md");
        var before = new string('a', 65536);
        var after = new string('b', 131072);
        _observe = point =>
        {
            if (point == LifecycleCheckpoint.Staged)
            {
                Assert.IsFalse(File.Exists(file));
            }

            if (point == LifecycleCheckpoint.Published)
            {
                Assert.AreEqual(before, File.ReadAllText(file));
            }
        };
        var old = _store.Write(_project, PathInProject, before, null, default);
        using var pinned = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete), Encoding.UTF8);
        _observe = point =>
        {
            if (point == LifecycleCheckpoint.Staged)
            {
                Assert.AreEqual(before, File.ReadAllText(file));
            }

            if (point == LifecycleCheckpoint.Published)
            {
                Assert.AreEqual(after, File.ReadAllText(file));
                throw new IOException("injected after publication");
            }
        };
        Assert.ThrowsExactly<IOException>(() => _store.Write(_project, PathInProject, after, old.ContentHash, default));
        Assert.AreEqual(before, pinned.ReadToEnd());
        Assert.AreEqual(after, File.ReadAllText(file));
        Refused(() => _store.Delete(_project, PathInProject, old.ContentHash, default), ErrorCode.Conflict);
        Assert.HasCount(1, Directory.GetFiles(_parent));
    }

    /// <summary>
    /// Verifies that fresh opens racing replacement return only complete versions and each completed replacement is immediately readable.
    /// </summary>
    /// <returns>The independent reader and writer verification.</returns>
    [TestMethod]
    public async Task FreshOpensDuringReplacementSeeCompleteVersions()
    {
        const int rounds = 32;
        var first = new string('a', 65536);
        var second = new string('b', 131072);
        var hash = _store.Write(_project, PathInProject, first, null, default).ContentHash;
        var file = Path.Combine(_parent, "file.md");
        using var barrier = new Barrier(2);
        void Meet() => Assert.IsTrue(barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
        _observe = point =>
        {
            if (point is LifecycleCheckpoint.Staged or LifecycleCheckpoint.Published)
            {
                Meet();
            }
        };

        var reader = Task.Run(() =>
        {
            for (var i = 0; i < rounds; i++)
            {
                Meet();
                var content = ReadDuringReplacement(file);
                Assert.IsTrue(content == first || content == second);
                Meet();
            }
        });
        var writer = Task.Run(() =>
        {
            for (var i = 0; i < rounds; i++)
            {
                var expected = i % 2 == 0 ? second : first;
                hash = _store.Write(_project, PathInProject, expected, hash, default).ContentHash;
                Assert.AreEqual(expected, File.ReadAllText(file));
            }
        });
        await Task.WhenAll(reader, writer);
    }

    /// <summary>
    /// Verifies that an interruption with a partial staging file remains private and cleanup preserves the original bytes.
    /// </summary>
    [TestMethod]
    public void PartialStagingFileNeverReplacesOriginal()
    {
        var old = _store.Write(_project, PathInProject, "before", null, default);
        var file = Path.Combine(_parent, "file.md");
        _observe = point =>
        {
            if (point != LifecycleCheckpoint.Staged)
                return;
            var staging = Directory.GetFiles(_parent, ".pm-*").Single();
            File.WriteAllText(staging, "part");
            Assert.AreEqual("before", File.ReadAllText(file));
            throw new IOException("Injected write failure");
        };
        Assert.ThrowsExactly<IOException>(() => _store.Write(_project, PathInProject, "after", old.ContentHash, default));
        Assert.AreEqual("before", File.ReadAllText(file));
        Assert.HasCount(1, Directory.GetFiles(_parent));
    }

    /// <summary>
    /// Verifies that cancellation before publication preserves the file and releases all staging resources.
    /// </summary>
    [TestMethod]
    public void CancellationBeforeCommitPreservesOriginal()
    {
        var old = _store.Write(_project, PathInProject, "before", null, default);
        using var cancelled = new CancellationTokenSource();
        _observe = point =>
        {
            if (point == LifecycleCheckpoint.Staged)
            {
                cancelled.Cancel();
            }
        };
        Assert.ThrowsExactly<OperationCanceledException>(() => _store.Write(_project, PathInProject, "after", old.ContentHash, cancelled.Token));
        Assert.AreEqual("before", File.ReadAllText(Path.Combine(_parent, "file.md")));
        Assert.HasCount(1, Directory.GetFileSystemEntries(_parent));
    }

    /// <summary>
    /// Verifies that a cross-volume quarantine rename fails with the complete source still present, including during replay.
    /// </summary>
    /// <param name="replay">Whether the interrupted tree already occupies the quarantine.</param>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void QuarantineRejectsCrossVolume(bool replay)
    {
        if (!OperatingSystem.IsLinux() || !DriveInfo.GetDrives().Any(drive => drive.Name == "/dev/shm")
            || _root.StartsWith("/dev/shm/", StringComparison.Ordinal))
            Assert.Inconclusive("This fixture requires a second writable Linux mount at /dev/shm.");

        var remote = Path.Combine("/dev/shm", "pm-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(remote);
        try
        {
            var local = Path.Combine(_root, _project.ToString("D"));
            var other = Path.Combine(remote, _project.ToString("D"));
            var original = replay ? other : local;
            Directory.CreateDirectory(original);
            File.WriteAllText(Path.Combine(original, "keep.md"), "untouched");
            Assert.Throws<IOException>(() => _store.MoveToQuarantine(local, other));
            Assert.AreEqual("untouched", File.ReadAllText(Path.Combine(original, "keep.md")));
            Assert.IsFalse(Directory.Exists(replay ? local : other));
        }
        finally
        {
            Directory.Delete(remote, recursive: true);
        }
    }

    /// <summary>
    /// Verifies that interruption during the replay rename leaves a state the next purge can finish.
    /// </summary>
    [TestMethod]
    public void ReplayRenameCanResume()
    {
        _store.Write(_project, PathInProject, "note", null, default);
        _observe = point =>
        {
            if (point == LifecycleCheckpoint.Quarantined)
                throw new IOException("interrupt");
        };
        Assert.ThrowsExactly<IOException>(() => _store.Purge(_project, default));
        _observe = point =>
        {
            if (point == LifecycleCheckpoint.ReplayMoved)
                throw new IOException("interrupt replay");
        };
        Assert.ThrowsExactly<IOException>(() => _store.Purge(_project, default));
        Assert.AreEqual("note", File.ReadAllText(Path.Combine(_parent, "file.md")));
        _observe = null;
        _store.Purge(_project, default);
        Assert.IsFalse(Directory.Exists(Path.Combine(_root, "projects", _project.ToString("D"))));
        Assert.IsFalse(Directory.Exists(Path.Combine(_root, "quarantine", _project.ToString("D"))));
    }

    /// <summary>
    /// Verifies that a pre-existing directory link refuses listing and search both at the root and within the selected subtree.
    /// </summary>
    /// <param name="folder">The requested subtree.</param>
    [TestMethod]
    [DataRow("")]
    [DataRow("redirect")]
    public void NavigationRefusesLinkedFolder(string folder)
    {
        Directory.CreateSymbolicLink(Path.Combine(Path.GetDirectoryName(_parent)!, "redirect"), _outside);
        Refused(() => _store.List(_project, folder, 0, 1, default), ErrorCode.UnsafePath);
        Refused(() => Search("outside", folder, 0, 1, default), ErrorCode.UnsafePath);
    }

    /// <summary>
    /// Verifies that cancellation during a scan propagates and the subsequent operation succeeds.
    /// </summary>
    /// <param name="search">Whether to interrupt content retrieval or directory listing.</param>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NavigationCancellation(bool search)
    {
        _store.Write(_project, PathInProject, "needle", null, default);
        using var cancelled = new CancellationTokenSource();
        _observe = point =>
        {
            if (point == (search ? LifecycleCheckpoint.SearchRead : LifecycleCheckpoint.ScanEntry))
            {
                cancelled.Cancel();
            }
        };
        if (search)
        {
            Assert.ThrowsExactly<OperationCanceledException>(() => Search("needle", "", 0, 50, cancelled.Token));
        }
        else
        {
            Assert.ThrowsExactly<OperationCanceledException>(() => _store.List(_project, "", 0, 50, cancelled.Token));
        }

        _observe = null;
        CollectionAssert.AreEqual(new[] { PathInProject }, _store.List(_project, "", 0, 50, default).Paths);
    }

    /// <summary>
    /// Verifies that listing includes unsearchable files and that the searchable match has intact Unicode excerpt boundaries.
    /// </summary>
    [TestMethod]
    public void NavigationSearchBoundsAndSkippedFiles()
    {
        var query = new string('x', 128);
        // The 48-unit lookback and the 384-unit excerpt both cut through an emoji.
        var expectedExcerpt = new string('a', 47) + query + new string('z', 208);
        _store.Write(_project, PathInProject, "first\n🐈" + expectedExcerpt + "🐈trailing text", null, default);
        File.WriteAllBytes(Path.Combine(_parent, "invalid.md"), [.. Encoding.UTF8.GetBytes(query + "\n"), 0xff]);
        File.WriteAllText(Path.Combine(_parent, "large.md"), (query + "\n").PadRight(MemoryFileStore.MaximumBytes + 1, 'a'));

        var page = Search(query, "", 0, 1, default);
        Assert.IsFalse(page.HasMore);
        var hit = page.Matches.Single();
        Assert.AreEqual(PathInProject, hit.Path);
        Assert.AreEqual(2, hit.Line);
        Assert.IsTrue(hit.ExcerptTruncated);
        Assert.AreEqual(expectedExcerpt, hit.Excerpt);
        Assert.HasCount(3, _store.List(_project, "", 0, 50, default).Paths);
    }

    /// <summary>
    /// Verifies that even ignored directory entries consume scan budget and that a smaller subtree remains usable.
    /// </summary>
    [TestMethod]
    public void NavigationEntryBudget()
    {
        var empty = Directory.CreateDirectory(Path.Combine(_parent, "empty"));
        for (var i = 1; i < MemoryFileStore.MaximumEntries; i++)
        {
            File.WriteAllText(Path.Combine(_parent, "." + i), "");
        }

        Assert.IsEmpty(_store.List(_project, "nested", 0, 50, default).Paths);
        File.WriteAllText(Path.Combine(_parent, ".extra"), "");
        var details = new ErrorDetails(ErrorReason.DirectoryEntries, MemoryFileStore.MaximumEntries, ErrorUnit.Entries);
        Refused(() => _store.List(_project, "nested", 0, 50, default), ErrorCode.ScanLimit, details);
        Refused(() => Search("needle", "nested", 0, 50, default), ErrorCode.ScanLimit, details);
        Assert.IsEmpty(_store.List(_project, "nested/" + empty.Name, 0, 50, default).Paths);
    }

    /// <summary>
    /// Verifies that elapsed directory scan time is reported distinctly and that cancellation remains cancellation.
    /// </summary>
    [TestMethod]
    public void NavigationScanTimeBudget()
    {
        File.WriteAllText(Path.Combine(_parent, "one.md"), "needle");
        _observe = point =>
        {
            if (point == LifecycleCheckpoint.ScanEntry)
            {
                Thread.Sleep(TimeSpan.FromMilliseconds(10100));
            }
        };
        Refused(() => _store.List(_project, "nested", 0, 1, default), ErrorCode.ScanLimit, new(ErrorReason.DirectoryScanTime, 10000, ErrorUnit.Milliseconds));

        using var cancelled = new CancellationTokenSource();
        _observe = point =>
        {
            if (point == LifecycleCheckpoint.ScanEntry)
            {
                cancelled.Cancel();
            }
        };
        Assert.ThrowsExactly<OperationCanceledException>(() => _store.List(_project, "nested", 0, 1, cancelled.Token));
    }

    /// <summary>
    /// Verifies that a full page contains the first 200 files in ordinal order and the last file remains reachable.
    /// </summary>
    [TestMethod]
    public void NavigationMaximumPageSize()
    {
        var paths = Enumerable.Range(0, 201).Select(i => $"nested/{i:D3}.md").ToArray();
        foreach (var path in paths.Reverse())
        {
            File.WriteAllText(Path.Combine(_parent, Path.GetFileName(path)), "hit");
        }

        var list = _store.List(_project, "", 0, 200, default);
        var search = Search("hit", "", 0, 200, default);
        Assert.IsTrue(list.HasMore);
        Assert.IsTrue(search.HasMore);
        CollectionAssert.AreEqual(paths[..200], list.Paths);
        CollectionAssert.AreEqual(list.Paths, search.Matches.Select(hit => hit.Path).ToArray());
        list = _store.List(_project, "", 200, 200, default);
        search = Search("hit", "", 200, 200, default);
        Assert.IsFalse(list.HasMore);
        Assert.IsFalse(search.HasMore);
        Assert.AreEqual(paths[^1], list.Paths.Single());
        Assert.AreEqual(paths[^1], search.Matches.Single().Path);
    }

    /// <summary>
    /// Verifies that the aggregate byte budget includes nonmatches and prevents an incomplete negative answer.
    /// </summary>
    [TestMethod]
    public void NavigationSearchByteBudget()
    {
        for (var i = 0; i < (16 * MemoryFileStore.MaximumBytes) / MemoryFileStore.MaximumBytes; i++)
        {
            using var stream = File.Create(Path.Combine(_parent, i + ".md"));
            stream.SetLength(MemoryFileStore.MaximumBytes);
        }

        var exact = Search("needle", "", 0, 1, default);
        Assert.IsEmpty(exact.Matches);
        File.WriteAllText(Path.Combine(_parent, "extra.md"), "a");
        Refused(() => Search("needle", "", 0, 1, default), ErrorCode.ScanLimit, new(ErrorReason.CandidateBytes, 16L * MemoryFileStore.MaximumBytes, ErrorUnit.Bytes));
    }

    /// <summary>
    /// Verifies that limits measure raw UTF-8 bytes and invalid text can still be hash-guardedly removed.
    /// </summary>
    [TestMethod]
    public void ByteAndEncodingLimits()
    {
        var file = Path.Combine(_parent, "file.md");
        var limit = new string('ä', MemoryFileStore.MaximumBytes / 2);
        var created = _store.Write(_project, PathInProject, limit, null, default);
        Assert.AreEqual(MemoryFileStore.MaximumBytes, new FileInfo(file).Length);
        var full = _store.Read(_project, PathInProject, 1, int.MaxValue);
        Assert.AreEqual(limit, full.Content);
        Assert.AreEqual(MemoryFileStore.MaximumBytes, full.TotalBytes);
        Assert.AreEqual(MemoryFileStore.MaximumBytes, full.ReturnedBytes);
        Assert.IsTrue(full.IsComplete);
        Assert.IsNull(full.NextByteOffset);
        Refused(() => _store.Write(_project, PathInProject, limit + "a", created.ContentHash, default), ErrorCode.ContentTooLarge);
        File.AppendAllText(file, "a");
        Refused(() => _store.Read(_project, PathInProject, 1, 1), ErrorCode.ContentTooLarge);
        Refused(() => _store.Read(_project, PathInProject, 1, 1, maxBytes: 4), ErrorCode.ContentTooLarge);
        File.WriteAllBytes(file, [(byte)'a', (byte)'b', (byte)'c', (byte)'\n', 0xff]);
        Refused(() => _store.Read(_project, PathInProject, 1, 1, maxBytes: 4), ErrorCode.InvalidEncoding);
        File.WriteAllBytes(file, [0xff]);
        Refused(() => _store.Read(_project, PathInProject, 1, 1), ErrorCode.InvalidEncoding);
        _store.Delete(_project, PathInProject, Convert.ToHexStringLower(SHA256.HashData(new byte[] { 0xff })), default);
        Assert.IsFalse(File.Exists(file));
        Assert.IsFalse(MemoryFileStore.ValidPath(new string('ä', 127) + ".md"));
        Assert.IsFalse(MemoryFileStore.ValidPath(string.Concat(Enumerable.Repeat("a/", 16)) + "b.md"));
    }

    /// <summary>
    /// Verifies that byte pages cover the original UTF-8 bytes exactly, including BOM, delimiters and legacy NUL content.
    /// </summary>
    /// <param name="budget">The requested maximum UTF-8 content bytes per page.</param>
    [TestMethod]
    [DataRow(4)]
    [DataRow(5)]
    [DataRow(7)]
    [DataRow(32)]
    public void BytePagesReassembleOriginalBytes(int budget)
    {
        const string content = "\ufeffA\r\nä🌍\n漢字\rLast\0";
        var raw = Encoding.UTF8.GetBytes(content);
        File.WriteAllBytes(Path.Combine(_parent, "file.md"), raw);
        var hash = Convert.ToHexStringLower(SHA256.HashData(raw));
        var assembled = new StringBuilder();
        var offset = 0;
        while (offset < raw.Length)
        {
            var page = _store.Read(_project, PathInProject, 1, int.MaxValue, offset, budget);
            Assert.AreEqual(_project, page.ProjectId);
            Assert.AreEqual(PathInProject, page.Path);
            Assert.AreEqual(hash, page.ContentHash);
            Assert.AreEqual(raw.Length, page.TotalBytes);
            Assert.AreEqual(offset, page.ByteOffset);
            Assert.IsTrue(page.ReturnedBytes > 0 && page.ReturnedBytes <= budget);
            var bytes = Encoding.UTF8.GetBytes(page.Content);
            Assert.HasCount(page.ReturnedBytes, bytes);
            CollectionAssert.AreEqual(raw.AsSpan(offset, page.ReturnedBytes).ToArray(), bytes);
            assembled.Append(page.Content);
            var end = offset + page.ReturnedBytes;
            Assert.AreEqual(offset == 0 && end == raw.Length, page.IsComplete);
            Assert.AreEqual<int?>(end < raw.Length ? end : null, page.NextByteOffset);
            offset = end;
        }

        CollectionAssert.AreEqual(raw, Encoding.UTF8.GetBytes(assembled.ToString()));
        Assert.AreEqual(hash, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(assembled.ToString()))));
    }

    /// <summary>
    /// Verifies that explicit byte pagination handles a long single line without imposing a default response limit.
    /// </summary>
    [TestMethod]
    public void LongSingleLineCanBeReadFullyOrInPages()
    {
        var content = new string('a', 32766) + "🌍" + new string('ä', 32768);
        var raw = Encoding.UTF8.GetBytes(content);
        var created = _store.Write(_project, PathInProject, content, null, default);
        var full = _store.Read(_project, PathInProject, 1, int.MaxValue);
        Assert.AreEqual(content, full.Content);
        Assert.AreEqual(created.ContentHash, full.ContentHash);
        Assert.AreEqual(raw.Length, full.TotalBytes);
        Assert.AreEqual(raw.Length, full.ReturnedBytes);
        Assert.AreEqual(0, full.ByteOffset);
        Assert.IsTrue(full.IsComplete);
        Assert.IsNull(full.NextByteOffset);

        var first = _store.Read(_project, PathInProject, 1, int.MaxValue, maxBytes: 32768);
        Assert.AreEqual(32766, first.ReturnedBytes);
        Assert.AreEqual<int?>(32766, first.NextByteOffset);
        Assert.IsFalse(first.IsComplete);
        var rest = _store.Read(_project, PathInProject, 1, int.MaxValue, first.NextByteOffset);
        Assert.AreEqual(raw.Length - first.ReturnedBytes, rest.ReturnedBytes);
        Assert.AreEqual(first.ReturnedBytes, rest.ByteOffset);
        Assert.IsFalse(rest.IsComplete);
        Assert.IsNull(rest.NextByteOffset);
        Assert.AreEqual(first.ContentHash, rest.ContentHash);
        Assert.AreEqual(content, first.Content + rest.Content);
    }

    /// <summary>
    /// Verifies that byte continuations stay inside the selected LF-delimited line range and reject invalid offsets.
    /// </summary>
    [TestMethod]
    public void BytePagesRespectLineRanges()
    {
        const string prefix = "\ufeffhead\r\n";
        const string selected = "ä🌍\n";
        const string content = prefix + selected + "last\r";
        var created = _store.Write(_project, PathInProject, content, null, default);
        var start = Encoding.UTF8.GetByteCount(prefix);
        var end = start + Encoding.UTF8.GetByteCount(selected);
        var first = _store.Read(_project, PathInProject, 2, 1, maxBytes: 4);
        Assert.AreEqual(start, first.ByteOffset);
        Assert.AreEqual("ä", first.Content);
        Assert.AreEqual(2, first.ReturnedBytes);
        Assert.AreEqual<int?>(start + 2, first.NextByteOffset);
        Assert.IsFalse(first.IsComplete);
        var second = _store.Read(_project, PathInProject, 2, 1, first.NextByteOffset, 4);
        Assert.AreEqual("🌍", second.Content);
        Assert.AreEqual(4, second.ReturnedBytes);
        Assert.AreEqual<int?>(end - 1, second.NextByteOffset);
        var last = _store.Read(_project, PathInProject, 2, 1, second.NextByteOffset, 4);
        Assert.AreEqual("\n", last.Content);
        Assert.AreEqual(end - 1, last.ByteOffset);
        Assert.AreEqual(1, last.ReturnedBytes);
        Assert.IsNull(last.NextByteOffset);
        Assert.IsFalse(last.IsComplete);
        Assert.AreEqual(selected, first.Content + second.Content + last.Content);
        foreach (var page in new[] { first, second, last })
        {
            Assert.AreEqual(created.ContentHash, page.ContentHash);
            Assert.AreEqual(Encoding.UTF8.GetByteCount(content), page.TotalBytes);
            Assert.IsFalse(page.IsComplete);
        }

        var exhausted = _store.Read(_project, PathInProject, 2, 1, end, 4);
        Assert.AreEqual(end, exhausted.ByteOffset);
        Assert.AreEqual(0, exhausted.ReturnedBytes);
        Assert.AreEqual("", exhausted.Content);
        Assert.IsFalse(exhausted.IsComplete);
        Assert.IsNull(exhausted.NextByteOffset);
        Refused(() => _store.Read(_project, PathInProject, 2, 1, start - 1, 4), ErrorCode.InvalidArgument);
        Refused(() => _store.Read(_project, PathInProject, 2, 1, start + 1, 4), ErrorCode.InvalidArgument);
        Refused(() => _store.Read(_project, PathInProject, 2, 1, end + 1, 4), ErrorCode.InvalidArgument);
    }

    /// <summary>
    /// Verifies that empty files and reads at or beyond the last line report their exact byte coverage.
    /// </summary>
    /// <param name="content">The file text, with or without a final LF delimiter.</param>
    [TestMethod]
    [DataRow("")]
    [DataRow("end")]
    [DataRow("end\n")]
    [DataRow("\r\n\n")]
    public void ReadExtentAtEndOfFile(string content)
    {
        var created = _store.Write(_project, PathInProject, content, null, default);
        var size = Encoding.UTF8.GetByteCount(content);
        var full = _store.Read(_project, PathInProject, 1, int.MaxValue, maxBytes: 4);
        Assert.AreEqual(content, full.Content);
        Assert.AreEqual(size, full.TotalBytes);
        Assert.AreEqual(size, full.ReturnedBytes);
        Assert.AreEqual(0, full.ByteOffset);
        Assert.IsTrue(full.IsComplete);
        Assert.IsNull(full.NextByteOffset);
        foreach (var empty in new[] { _store.Read(_project, PathInProject, int.MaxValue, 1), _store.Read(_project, PathInProject, 1, int.MaxValue, size, 4) })
        {
            Assert.AreEqual(size, empty.TotalBytes);
            Assert.AreEqual(size, empty.ByteOffset);
            Assert.AreEqual(created.ContentHash, empty.ContentHash);
            Assert.AreEqual(0, empty.ReturnedBytes);
            Assert.AreEqual("", empty.Content);
            Assert.AreEqual(size == 0, empty.IsComplete);
            Assert.IsNull(empty.NextByteOffset);
        }

        Refused(() => _store.Read(_project, PathInProject, 1, int.MaxValue, size + 1, 4), ErrorCode.InvalidArgument);
    }

    /// <summary>
    /// Verifies that NUL-containing writes are refused before creating directories or changing existing bytes.
    /// </summary>
    [TestMethod]
    public void RejectsNulContentWithoutStorageChanges()
    {
        Refused(() => _store.Write(_project, "new/nested/file.md", "before\0after", null, default), ErrorCode.InvalidContent);
        Assert.IsFalse(Directory.Exists(Path.Combine(Path.GetDirectoryName(_parent)!, "new")));

        const string content = "Grüße 🌍\r\n";
        var created = _store.Write(_project, PathInProject, content, null, default);
        var file = Path.Combine(_parent, "file.md");
        var bytes = File.ReadAllBytes(file);
        Refused(() => _store.Write(_project, PathInProject, "\0", created.ContentHash, default), ErrorCode.InvalidContent);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file));
        CollectionAssert.AreEqual(new[] { file }, Directory.GetFiles(_parent));
        var read = _store.Read(_project, PathInProject, 1, int.MaxValue);
        Assert.AreEqual(content, read.Content);
        Assert.AreEqual(created.ContentHash, read.ContentHash);
    }

    /// <summary>
    /// Verifies that existing NUL-containing notes remain readable, repairable and removable despite search exclusion.
    /// </summary>
    [TestMethod]
    public void LegacyNulContentCanBeRepairedOrDeleted()
    {
        var file = Path.Combine(_parent, "file.md");
        var bytes = Encoding.UTF8.GetBytes("before\0after");
        File.WriteAllBytes(file, bytes);
        long consumed = 0;
        Assert.IsFalse(_store.EligibleForSearch(file, ref consumed));
        var original = _store.Read(_project, PathInProject, 1, 1);
        Assert.AreEqual("before\0after", original.Content);
        Assert.AreEqual(Convert.ToHexStringLower(SHA256.HashData(bytes)), original.ContentHash);
        var repaired = _store.Write(_project, PathInProject, "before after", original.ContentHash, default);
        Assert.IsTrue(_store.EligibleForSearch(file, ref consumed));
        Assert.AreEqual("before after", _store.Read(_project, PathInProject, 1, 1).Content);
        _store.Delete(_project, PathInProject, repaired.ContentHash, default);
        Assert.IsFalse(File.Exists(file));

        File.WriteAllBytes(file, bytes);
        _store.Delete(_project, PathInProject, original.ContentHash, default);
        Assert.IsFalse(File.Exists(file));
    }

    /// <summary>
    /// Verifies that Windows device names are rejected as invalid memory paths without changing Linux addressing.
    /// </summary>
    [TestMethod]
    public void ReservedWindowsDeviceNamesAreInvalidPaths()
    {
        foreach (var path in new[] { "CON.md", "nul.md", "prn.md", "AUX.notes.md", "COM1.md", "lpt9.md",
            "notes/NUL.md", "PRN/notes.md", "CON .md" })
        {
            Assert.AreEqual(!OperatingSystem.IsWindows(), MemoryFileStore.ValidPath(path), path);
            if (OperatingSystem.IsWindows())
                Refused(() => _store.Write(_project, path, "text", null, default), ErrorCode.InvalidPath);
        }

        foreach (var folder in new[] { "CON", "notes/COM2", "AUX.notes" })
        {
            Refused(() => _store.List(_project, folder, 0, 1, default),
                OperatingSystem.IsWindows() ? ErrorCode.InvalidPath : ErrorCode.MemoryNotFound);
        }

        // Superscript device suffixes are already excluded by the general letter/digit rule.
        Assert.IsFalse(MemoryFileStore.ValidPath("COM¹.md"));
        Assert.IsFalse(MemoryFileStore.ValidPath("LPT².md"));
        Assert.IsTrue(MemoryFileStore.ValidPath("notes/CONTEXT.md"));
        Assert.IsTrue(MemoryFileStore.ValidPath("COM10.md"));
        Assert.IsTrue(MemoryFileStore.ValidPath("notes/LPT-safe.md"));
    }

    #endregion

    #region Private Methods

    private static string ReadDuringReplacement(string file)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                using var text = new StreamReader(stream);
                return text.ReadToEnd();
            }
            catch (IOException exception) when (OperatingSystem.IsWindows()
                && (exception.HResult == unchecked((int)0x80070020) || exception.HResult == unchecked((int)0x80070002))
                && stopwatch.Elapsed < TimeSpan.FromSeconds(2))
            {
                // Windows replacement can briefly deny sharing or leave the destination name unavailable.
                // Retry only sharing violations and file-not-found errors during the unguarded read.
                Thread.Sleep(2);
            }
        }
    }

    private MemorySearchResult Search(string query, string folder, int offset, int limit, CancellationToken token)
    {
        return RipgrepSearchService.SearchAsync(_store, _project, new(query, folder, null, new(), new(), new(Offset: offset, Limit: limit)), token).GetAwaiter().GetResult();
    }

    private static void Refused(Action operation, ErrorCode code, ErrorDetails? details = null)
    {
        var exception = Assert.ThrowsExactly<MemoryFileException>(operation);
        Assert.AreEqual(code, exception.Code);
        Assert.AreEqual(details, exception.Details);
    }

    #endregion

    #region Test Classes

    #endregion
}
