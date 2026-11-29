namespace ProjectMemory.Patching;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using Microsoft.Extensions.Logging;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Tools;

/// <summary>
/// Owns one private GUID directory in the reserved data-root subtree. No Git repository is created.
/// </summary>
internal sealed class PatchWorkspace : IDisposable
{
    #region Static Fields

    private const UnixFileMode PrivateDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const int MaximumDepth = 32;
    private const int MaximumEntries = 100_000;
    private static readonly TimeSpan CleanupDuration = TimeSpan.FromSeconds(30);

    #endregion

    #region Private Fields

    private readonly string _directory;
    private readonly string _path;
    private readonly ILogger _logger;
    private bool _disposed;

    #endregion

    #region Constructors

    /// <summary>
    /// Creates a new operation-owned directory without reusing an existing name.
    /// </summary>
    /// <param name="root">The validated private workspace root.</param>
    /// <param name="path">The exact project-relative note path.</param>
    /// <param name="logger">Safe cleanup diagnostics.</param>
    internal PatchWorkspace(string root, string path, ILogger logger)
    {
        if (!MemoryFileStore.ValidPath(path))
            throw new MemoryFileException(ErrorCode.InvalidPath);
        RequireDirectory(root);
        _path = path;
        _logger = logger;
        _directory = Path.Combine(root, Guid.NewGuid().ToString("N"));
        CreatePrivateDirectory(_directory);
    }

    #endregion

    #region Properties

    /// <summary>Gets the unique private working directory for Git.</summary>
    internal string DirectoryPath => _directory;

    #endregion

    #region Public Methods

    /// <summary>
    /// Validates all reserved root entries before removing abandoned workspaces from a stopped service.
    /// </summary>
    /// <param name="root">The validated reserved workspace root.</param>
    /// <param name="token">Startup cancellation.</param>
    internal static void Preflight(string root, CancellationToken token)
    {
        RequireDirectory(root);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(root, PrivateDirectory);
        }

        var started = Stopwatch.GetTimestamp();
        var visited = 0;
        var directories = Directory.EnumerateFileSystemEntries(root);
        // Check the entire reserved tree before deleting any entry. Unknown root names are never adopted.
        var workspaces = new List<string>();
        foreach (var directory in directories)
        {
            CheckBudget(started, ref visited, token);
            var name = Path.GetFileName(directory);
            if (!Guid.TryParseExact(name, "N", out var id) || id == Guid.Empty || name != id.ToString("N"))
                throw new MemoryFileException(ErrorCode.UnsafePath);
            RequireDirectory(directory);
            InspectChildren(directory, 0, started, ref visited, token);
            workspaces.Add(directory);
        }

        foreach (var directory in workspaces)
        {
            token.ThrowIfCancellationRequested();
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// Stages only the original raw bytes at their real project-relative address.
    /// </summary>
    /// <param name="bytes">The bounded validated original note.</param>
    /// <param name="token">Cancellation before staging.</param>
    internal void Stage(byte[] bytes, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        token.ThrowIfCancellationRequested();
        var parts = _path.Split('/');
        var current = _directory;
        foreach (var part in parts[..^1])
        {
            token.ThrowIfCancellationRequested();
            current = Path.Combine(current, part);
            CreatePrivateDirectory(current);
        }

        var settings = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            settings.UnixCreateMode = PrivateFile;
        }

        using var stream = new FileStream(Path.Combine(current, parts[^1]), settings);
        stream.Write(bytes);
    }

    /// <summary>
    /// Requires exactly the original directory chain and one regular result file before reading bounded bytes.
    /// </summary>
    /// <param name="token">Cancellation before result access.</param>
    /// <returns>The exact patched bytes; content validation is owned by the managed store.</returns>
    internal byte[] ReadResult(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var parts = _path.Split('/');
        var current = _directory;
        RequireDirectory(current);
        for (var index = 0; index < parts.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var next = Path.Combine(current, parts[index]);
            var entries = Directory.EnumerateFileSystemEntries(current).Take(2).ToArray();
            if (entries.Length != 1 || !string.Equals(entries[0], next, StringComparison.Ordinal))
                throw new MemoryFileException(ErrorCode.PatchFailed);
            var attributes = SafeAttributes(next);
            if (attributes.HasFlag(FileAttributes.Directory) != (index < parts.Length - 1))
                throw new MemoryFileException(ErrorCode.PatchFailed);
            current = next;
        }

        if (!OperatingSystem.IsWindows())
        {
            // Git may recreate the file with its normal mode. The enclosing directories remain private throughout.
            File.SetUnixFileMode(current, PrivateFile);
        }

        using var stream = new FileStream(current, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MemoryFileStore.MaximumBytes)
            throw new MemoryFileException(ErrorCode.ContentTooLarge);
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        token.ThrowIfCancellationRequested();
        return bytes;
    }

    /// <summary>
    /// Removes only this operation's safe workspace; cleanup failure never overrides a mutation outcome.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try
        {
            RequireDirectory(Path.GetDirectoryName(_directory)!);
            RequireDirectory(_directory);
            var visited = 0;
            InspectChildren(_directory, 0, Stopwatch.GetTimestamp(), ref visited, CancellationToken.None);
            Directory.Delete(_directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            _logger.LogWarning("Patch workspace cleanup failed ({ErrorType}). Restart after resolving storage issues.", ex.GetType().Name);
        }
    }

    #endregion

    #region Private Methods

    private static void CreatePrivateDirectory(string path)
    {
        // Under the single-owner root, an existing name is never reused even on an unlikely GUID collision.
        try
        {
            _ = File.GetAttributes(path);
            throw new MemoryFileException(ErrorCode.UnsafePath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, PrivateDirectory);
        }
    }

    private static FileAttributes SafeAttributes(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new MemoryFileException(ErrorCode.UnsafePath);
        return attributes;
    }

    private static void RequireDirectory(string path)
    {
        if (!SafeAttributes(path).HasFlag(FileAttributes.Directory))
            throw new MemoryFileException(ErrorCode.UnsafePath);
    }

    private static void InspectChildren(string directory, int depth, long started, ref int visited, CancellationToken token)
    {
        if (depth > MaximumDepth)
            throw new MemoryFileException(ErrorCode.UnsafePath);
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            CheckBudget(started, ref visited, token);
            if (SafeAttributes(entry).HasFlag(FileAttributes.Directory))
            {
                InspectChildren(entry, depth + 1, started, ref visited, token);
            }
        }
    }

    private static void CheckBudget(long started, ref int visited, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (++visited > MaximumEntries || Stopwatch.GetElapsedTime(started) >= CleanupDuration)
            throw new MemoryFileException(ErrorCode.StorageUnavailable);
    }

    #endregion
}
