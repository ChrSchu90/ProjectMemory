namespace ProjectMemory.Web.Services;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Project;
using ProjectMemory.Tools;
using ProjectMemory.Web.Authentication;
using System;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Serves private, bounded downloads of persisted notes using the shared project guards.
/// </summary>
/// <param name="projects">Shared project admission and inventory.</param>
/// <param name="memories">Shared note admission.</param>
/// <param name="files">Shared validated Markdown store.</param>
/// <param name="sessions">The live administration session registry.</param>
/// <param name="logger">Safe error logger.</param>
internal sealed class WebDownloadEndpoints(ProjectManager projects, MemoryManager memories, MemoryFileStore files, AdminSessions sessions, ILogger<WebDownloadEndpoints> logger)
{
    #region Static Fields

    private const long MaximumExportBytes = 64L * 1024 * 1024;
    private static readonly TimeSpan PreparationTimeout = TimeSpan.FromSeconds(30);

    #endregion

    #region Private Fields

    private int _exportActive;

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Registers attachment downloads behind the existing administration listener and session boundary.
    /// </summary>
    /// <param name="app">The administration-enabled host.</param>
    internal static void Map(WebApplication app)
    {
        app.MapGet("/downloads/projects/{id:guid}/note", (HttpContext context, Guid id, string path, WebDownloadEndpoints downloads) => downloads.DownloadNoteAsync(context, id, path)).RequireAuthorization();
        app.MapGet("/downloads/projects/{id:guid}", (HttpContext context, Guid id, WebDownloadEndpoints downloads) => downloads.DownloadProjectAsync(context, id)).RequireAuthorization();
    }

    #endregion

    #region Private Methods

    private Task DownloadNoteAsync(HttpContext context, Guid id, string path)
    {
        return ExecuteAsync(context, async (authorize, token) =>
        {
            var result = await memories.RunByIdAsync(id, ProjectAccess.Read, projectId => files.ReadRaw(projectId, path), token, authorize).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            authorize();
            if (!result.Ok)
            {
                await WriteErrorAsync(context, result.Error!.Code).ConfigureAwait(false);
                return;
            }

            await Results.File(result.Data!, "text/markdown; charset=utf-8", path[(path.LastIndexOf('/') + 1)..]).ExecuteAsync(context).ConfigureAwait(false);
        });
    }

    private Task DownloadProjectAsync(HttpContext context, Guid id)
    {
        return ExecuteAsync(context, async (authorize, token) =>
        {
            // Bound temporary storage and compression work across all administrator sessions.
            if (Interlocked.CompareExchange(ref _exportActive, 1, 0) != 0)
            {
                await Results.Text("Another project export is in progress. Try again when it finishes.", statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(context).ConfigureAwait(false);
                return;
            }

            try
            {
                await using var stream = OpenTemporaryArchive();
                var result = await projects.RunByIdAsync(id, ProjectAccess.Read, true, project =>
                {
                    BuildArchive(stream, project.MemoryProjectId, authorize, token);
                    var name = project.MemoryProjectName;
                    // Project display names need not be valid portable filenames.
                    var filename = !name.Contains('/') && MemoryFileStore.ValidPath(name + ".md") ? name + ".zip" : $"project-{project.MemoryProjectId:D}.zip";
                    return Task.FromResult(AdministrationResponse<string>.Success(filename));
                }, token, authorize).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                authorize();
                if (!result.Ok)
                {
                    await WriteErrorAsync(context, result.Error!.Code).ConfigureAwait(false);
                    return;
                }

                // The complete archive is now independent of the project; the read guard is no longer held.
                stream.Position = 0;
                await Results.File(stream, "application/zip", result.Data!).ExecuteAsync(context).ConfigureAwait(false);
            }
            finally
            {
                Volatile.Write(ref _exportActive, 0);
            }
        });
    }

    private void BuildArchive(Stream stream, Guid id, Action authorize, CancellationToken token)
    {
        var paths = files.ListAllPaths(id, token);
        long totalBytes = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            authorize();
            var bytes = files.ReadRaw(id, path);
            totalBytes += bytes.Length;
            if (totalBytes > MaximumExportBytes)
                throw new MemoryFileException(ErrorCode.ContentTooLarge);
            using var entry = archive.CreateEntry(path, CompressionLevel.Fastest).Open();
            entry.Write(bytes);
        }
    }

    private static FileStream OpenTemporaryArchive()
    {
        var path = Path.Combine(Path.GetTempPath(), "project-memory-export-" + Guid.NewGuid().ToString("N") + ".zip");
        var settings = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None, Options = FileOptions.Asynchronous | (OperatingSystem.IsWindows() ? FileOptions.DeleteOnClose : FileOptions.None) };
        if (!OperatingSystem.IsWindows())
        {
            settings.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var stream = new FileStream(path, settings);
        if (OperatingSystem.IsWindows())
            return stream;

        // Unlink the empty file on Unix before writing private data, including for process crashes.
        try
        {
            File.Delete(path);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private async Task ExecuteAsync(HttpContext context, Func<Action, CancellationToken, Task> operation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        deadline.CancelAfter(PreparationTimeout);
        void Authorize()
        {
            if (!sessions.IsValid(context.User))
                throw new SecurityException("The administration session has ended.");
        }

        try
        {
            Authorize();
            await operation(Authorize, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The requester has disconnected; there is no response to send.
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !context.Response.HasStarted)
        {
            await Results.Text("Download preparation exceeded its time limit.", statusCode: StatusCodes.Status503ServiceUnavailable).ExecuteAsync(context).ConfigureAwait(false);
        }
        catch (SecurityException) when (!context.Response.HasStarted)
        {
            await Results.Unauthorized().ExecuteAsync(context).ConfigureAwait(false);
        }
        catch (MemoryFileException exception) when (!context.Response.HasStarted)
        {
            await WriteErrorAsync(context, exception.Code).ConfigureAwait(false);
        }
        catch (Exception exception) when (!context.Response.HasStarted && exception is (SqliteException or DbUpdateException or IOException or UnauthorizedAccessException))
        {
            logger.LogError("Web download failed ({ErrorType}).", exception.GetType().Name);
            await WriteErrorAsync(context, ErrorCode.StorageUnavailable).ConfigureAwait(false);
        }
    }

    private static Task WriteErrorAsync(HttpContext context, ErrorCode code)
    {
        var status = code switch
        {
            ErrorCode.ProjectNotFound or ErrorCode.MemoryNotFound => StatusCodes.Status404NotFound,
            ErrorCode.ProjectArchived or ErrorCode.ProjectBlocked or ErrorCode.Conflict => StatusCodes.Status409Conflict,
            ErrorCode.ContentTooLarge or ErrorCode.ScanLimit => StatusCodes.Status413PayloadTooLarge,
            ErrorCode.StorageUnavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status400BadRequest
        };
        return Results.Text(AdministrationError.Create(code).Message, statusCode: status).ExecuteAsync(context);
    }

    #endregion
}
