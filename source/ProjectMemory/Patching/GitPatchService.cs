namespace ProjectMemory.Patching;

using System;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Project;
using ProjectMemory.Tools;

/// <summary>
/// Admits bounded single-note patches and delegates patch interpretation and application to the installed Git CLI.
/// </summary>
internal sealed class GitPatchService : IDisposable
{
    #region Static Fields

    /// <summary>Maximum UTF-8 patch input, including diff headers and context.</summary>
    internal const int MaximumPatchBytes = 2 * 1024 * 1024;

    /// <summary>Minimum supported Git CLI version.</summary>
    internal static readonly Version MinimumGitVersion = new(2, 54, 1);

    private static readonly UTF8Encoding Utf8 = new(false, true);

    #endregion

    #region Private Fields

    private readonly SemaphoreSlim _slots = new(4, 4);
    private readonly MemoryManager _manager;
    private readonly MemoryFileStore _store;
    private readonly ILogger<GitPatchService> _logger;
    private readonly string _executable;
    private readonly TimeSpan _timeout;

    #endregion

    #region Constructors

    /// <summary>
    /// Creates the production patch adapter using the trusted Git executable on PATH.
    /// </summary>
    /// <param name="manager">Exact context routing and project admission.</param>
    /// <param name="store">The bounded managed storage boundary.</param>
    /// <param name="logger">Safe cleanup diagnostics.</param>
    public GitPatchService(MemoryManager manager, MemoryFileStore store, ILogger<GitPatchService> logger)
        : this(manager, store, logger, "git", TimeSpan.FromSeconds(20))
    {
    }

    /// <summary>
    /// Creates an adapter with a trusted executable and deadline for isolated tests.
    /// </summary>
    /// <param name="manager">Exact context routing and project admission.</param>
    /// <param name="store">The bounded managed storage boundary.</param>
    /// <param name="logger">Safe cleanup diagnostics.</param>
    /// <param name="executable">Trusted executable name or path.</param>
    /// <param name="timeout">Overall operation deadline, including admission.</param>
    internal GitPatchService(MemoryManager manager, MemoryFileStore store, ILogger<GitPatchService> logger, string executable, TimeSpan timeout)
    {
        _manager = manager;
        _store = store;
        _logger = logger;
        _executable = executable;
        _timeout = timeout;
    }

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Validates the installed Git version before the host accepts any request.
    /// </summary>
    /// <param name="token">Startup cancellation.</param>
    /// <returns>The asynchronous version query.</returns>
    internal async Task VerifyBinaryAsync(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var result = await new GitProcess(_executable).RunAsync(AppContext.BaseDirectory, ["--version"], ReadOnlyMemory<byte>.Empty, deadline.Token).ConfigureAwait(false);
            if (result.ExitCode != 0 || !SupportsVersion(Utf8.GetString(result.Output)))
                throw new MemoryFileException(ErrorCode.PatchUnavailable);
        }
        catch (Exception ex) when (ex is MemoryFileException or DecoderFallbackException || ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            throw new MemoryFileException(ErrorCode.PatchUnavailable);
        }
    }

    /// <summary>
    /// Recognizes stable Git versions, including the Git for Windows version suffix.
    /// </summary>
    /// <param name="output">The version command's output.</param>
    /// <returns>Whether the reported version meets the minimum.</returns>
    internal static bool SupportsVersion(string output)
    {
        var match = Regex.Match(output.TrimEnd('\r', '\n'), @"\Agit version ([0-9]+\.[0-9]+\.[0-9]+)(?:\.windows\.[0-9]+| \([^\r\n]*\))?\z", RegexOptions.CultureInvariant);
        return match.Success && Version.TryParse(match.Groups[1].Value, out var version) && version >= MinimumGitVersion;
    }

    /// <summary>
    /// Cleans the reserved workspace subtree before the service starts. The previous service and its children must be stopped.
    /// </summary>
    /// <param name="token">Startup cancellation.</param>
    internal void Preflight(CancellationToken token) => PatchWorkspace.Preflight(_store.PatchRoot(), token);

    /// <summary>
    /// Applies a bounded Git patch under the existing exclusive project guard, publishing only through the managed store.
    /// </summary>
    /// <param name="context">The exact bound context.</param>
    /// <param name="expectedProjectId">The previously observed project UUID.</param>
    /// <param name="expectedHash">The whole-file SHA-256 from the original read.</param>
    /// <param name="path">The exact project-relative Markdown path.</param>
    /// <param name="patch">The Git unified diff, not command-line options.</param>
    /// <param name="token">Caller cancellation.</param>
    /// <returns>The versioned mutation result or routing error.</returns>
    internal async Task<AdministrationResponse<MemoryChangeResult>> RunAsync(string context, string expectedProjectId, string expectedHash, string path, string patch, CancellationToken token)
    {
        if (!MemoryManager.ValidHash(expectedHash))
            return AdministrationResponse<MemoryChangeResult>.Failure(ErrorCode.InvalidArgument);
        if (!MemoryFileStore.ValidPath(path))
            return AdministrationResponse<MemoryChangeResult>.Failure(ErrorCode.InvalidPath);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_timeout);
        try
        {
            ValidatePatch(patch);
            await _slots.WaitAsync(deadline.Token).ConfigureAwait(false);
            PatchWorkspace? workspace = null;
            try
            {
                var bytes = Utf8.GetBytes(patch);
                // Acquire the bounded patch slot before the project lock. The lock intentionally covers both Git commands.
                return await _manager.RunWriteOperationAsync(context, expectedProjectId, async id =>
                {
                    var original = _store.ReadForPatch(id, path, expectedHash, deadline.Token);
                    var ownedWorkspace = new PatchWorkspace(_store.PatchRoot(), path, _logger);
                    workspace = ownedWorkspace;
                    ownedWorkspace.Stage(original, deadline.Token);
                    return await ApplyAsync(id, path, expectedHash, bytes, ownedWorkspace, deadline.Token).ConfigureAwait(false);
                }, deadline.Token).ConfigureAwait(false);
            }
            finally
            {
                // The project lock has been released; retain the slot until the operation-owned workspace is cleaned up.
                try
                {
                    workspace?.Dispose();
                }
                finally
                {
                    _slots.Release();
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new MemoryFileException(ErrorCode.PatchTimeout, new(ErrorReason.Deadline, (long)_timeout.TotalMilliseconds, ErrorUnit.Milliseconds));
        }
    }

    /// <summary>
    /// Checks Git's machine-readable numstat record, requiring exactly one text modification and no special-operation summary.
    /// </summary>
    /// <param name="output">The raw combined numstat and summary output.</param>
    /// <param name="path">The exact validated relative memory path.</param>
    /// <returns>Whether the reported operation is in scope.</returns>
    internal static bool IsSingleTextModification(ReadOnlySpan<byte> output, string path)
    {
        if (output.Length == 0 || output[^1] != 0)
            return false;
        var first = output.IndexOf((byte)'\t');
        if (first <= 0 || !AsciiDigits(output[..first]))
            return false;
        output = output[(first + 1)..];
        var second = output.IndexOf((byte)'\t');
        return second > 0 && AsciiDigits(output[..second]) && output[(second + 1)..^1].SequenceEqual(Utf8.GetBytes(path));
    }

    /// <summary>Releases the service's independent patch admission slots after requests have drained.</summary>
    public void Dispose() => _slots.Dispose();

    #endregion

    #region Private Methods

    private async Task<MemoryChangeResult> ApplyAsync(Guid id, string path, string expected, byte[] patch, PatchWorkspace workspace, CancellationToken token)
    {
        var git = new GitProcess(_executable);
        var check = await git.RunAsync(workspace.DirectoryPath, ["apply", "--check", "--numstat", "-z", "--summary", "--whitespace=nowarn", "-p1", "-"], patch, token).ConfigureAwait(false);
        if (check.ExitCode != 0 || !IsSingleTextModification(check.Output, path))
            throw new MemoryFileException(ErrorCode.InvalidPatch);
        var applied = await git.RunAsync(workspace.DirectoryPath, ["apply", "--whitespace=nowarn", "-p1", "-"], patch, token).ConfigureAwait(false);
        if (applied.ExitCode != 0 || applied.Output.Length != 0)
            throw new MemoryFileException(ErrorCode.PatchFailed);
        var result = workspace.ReadResult(token);
        // The same exclusive guard and final raw-byte CAS protect the publication. No cancellation check follows a successful commit.
        return _store.WritePatched(id, path, result, expected, token);
    }

    private static void ValidatePatch(string patch)
    {
        try
        {
            if (patch.Length > MaximumPatchBytes || Utf8.GetByteCount(patch) > MaximumPatchBytes)
                throw new MemoryFileException(ErrorCode.PatchLimit, new(ErrorReason.PatchBytes, MaximumPatchBytes, ErrorUnit.Bytes));
            // Do not pass compressed binary payloads to Git even for metadata inspection. Hunk body lines have their own prefix.
            if (string.IsNullOrWhiteSpace(patch) || patch.Contains('\0') || patch.StartsWith("GIT binary patch", StringComparison.Ordinal)
                || patch.Contains("\nGIT binary patch", StringComparison.Ordinal))
                throw new MemoryFileException(ErrorCode.InvalidPatch);
        }
        catch (EncoderFallbackException)
        {
            throw new MemoryFileException(ErrorCode.InvalidPatch);
        }
    }

    private static bool AsciiDigits(ReadOnlySpan<byte> value)
    {
        foreach (var character in value)
        {
            if (character is < (byte)'0' or > (byte)'9')
                return false;
        }

        return value.Length > 0;
    }

    #endregion
}
