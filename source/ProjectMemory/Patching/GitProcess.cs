namespace ProjectMemory.Patching;

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Tools;

/// <summary>
/// Runs Git with bounded raw pipes and an isolated process environment. An instance owns one operation's cumulative output budgets.
/// </summary>
/// <param name="executable">The trusted executable name or path selected by the server.</param>
internal sealed class GitProcess(string executable)
{
    #region Static Fields

    private const int MaxStdout = 64 * 1024;
    private const int MaxStderr = 32 * 1024;

    #endregion

    #region Private Fields

    private int _stdoutBytes;
    private int _stderrBytes;

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Runs one server-selected Git command, concurrently draining both output pipes while sending the exact input bytes.
    /// </summary>
    /// <param name="directory">A private workspace, or the application directory for the version query.</param>
    /// <param name="arguments">The trusted argument vector, never constructed from patch text.</param>
    /// <param name="input">The bounded UTF-8 patch bytes, or empty for the version query.</param>
    /// <param name="token">The operation's shared cancellation and deadline token.</param>
    /// <returns>The exit code and bounded raw standard output; diagnostics are never exposed.</returns>
    internal async Task<(int ExitCode, byte[] Output)> RunAsync(string directory, string[] arguments, ReadOnlyMemory<byte> input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory, UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false)
        };
        start.Environment.Clear();
        if (OperatingSystem.IsWindows())
        {
            if (Environment.GetEnvironmentVariable("SystemRoot") is { Length: > 0 } systemRoot)
            {
                start.Environment["SystemRoot"] = systemRoot;
            }
        }
        else
        {
            start.Environment["LC_ALL"] = "C";
        }

        // No user/system configuration, attributes, index or ancestor repository. The private workspace contains only the note.
        // The explicit nonexistent GIT_DIR also prevents discovery when a ceiling path contains a path-list separator.
        var disabled = Path.Combine(directory, ".pm-disabled-" + Guid.NewGuid().ToString("N"));
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = disabled;
        start.Environment["GIT_ATTR_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_COUNT"] = "1";
        start.Environment["GIT_CONFIG_KEY_0"] = "core.attributesFile";
        start.Environment["GIT_CONFIG_VALUE_0"] = disabled;
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(directory)) ?? directory;
        start.Environment["GIT_DIR"] = disabled;
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var child = new Process { StartInfo = start };
        try
        {
            if (!child.Start())
                throw new MemoryFileException(ErrorCode.PatchUnavailable);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            throw new MemoryFileException(ErrorCode.PatchUnavailable);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var onStop = stop.Token.Register(() =>
        {
            try
            {
                child.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) { /* Already exited. */ }
            catch (Win32Exception) { /* Retry termination in finally; do not throw from a cancellation callback. */ }
        });
        using var output = new MemoryStream();
        async Task DrainAsync(Stream pipe, bool stdout)
        {
            try
            {
                var buffer = new byte[8192];
                int count;
                while ((count = await pipe.ReadAsync(buffer, stop.Token).ConfigureAwait(false)) != 0)
                {
                    if (stdout)
                    {
                        _stdoutBytes += count;
                        if (_stdoutBytes > MaxStdout)
                            throw new MemoryFileException(ErrorCode.PatchLimit, new(ErrorReason.StdoutBytes, MaxStdout, ErrorUnit.Bytes));
                        output.Write(buffer, 0, count);
                    }
                    else
                    {
                        _stderrBytes += count;
                        if (_stderrBytes > MaxStderr)
                            throw new MemoryFileException(ErrorCode.PatchLimit, new(ErrorReason.StderrBytes, MaxStderr, ErrorUnit.Bytes));
                    }
                }
            }
            catch
            {
                await stop.CancelAsync().ConfigureAwait(false);
                throw;
            }
        }

        async Task<bool> SendAsync()
        {
            try
            {
                await child.StandardInput.BaseStream.WriteAsync(input, stop.Token).ConfigureAwait(false);
                child.StandardInput.Close();
                return true;
            }
            catch (IOException)
            {
                // Git can reject a patch and close stdin early. Preserve its nonzero status rather than masking it as a pipe failure.
                return false;
            }
            catch
            {
                await stop.CancelAsync().ConfigureAwait(false);
                throw;
            }
            finally
            {
                try
                {
                    child.StandardInput.Close();
                }
                catch (IOException) { /* The pipe is already closed. */ }
            }
        }

        try
        {
            var stdout = DrainAsync(child.StandardOutput.BaseStream, true);
            var stderr = DrainAsync(child.StandardError.BaseStream, false);
            var sent = SendAsync();
            var tasks = Task.WhenAll(stdout, stderr, sent, child.WaitForExitAsync(stop.Token));
            try
            {
                await tasks.ConfigureAwait(false);
            }
            catch
            {
                token.ThrowIfCancellationRequested();
                if (tasks.Exception?.Flatten().InnerExceptions.OfType<MemoryFileException>().FirstOrDefault() is { } fault)
                    throw fault;
                throw new MemoryFileException(ErrorCode.PatchFailed);
            }

            token.ThrowIfCancellationRequested();
            if (child.ExitCode == 0 && !await sent.ConfigureAwait(false))
                throw new MemoryFileException(ErrorCode.PatchFailed);
            return (child.ExitCode, output.ToArray());
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            try
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException) { /* Already exited. */ }
            catch (Win32Exception) { /* If termination fails, waiting is safer than deleting a live workspace. */ }

            // Do not return to the workspace owner while Git still holds or modifies the copy.
            await child.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    #endregion

    #region Private Methods

    #endregion
}
