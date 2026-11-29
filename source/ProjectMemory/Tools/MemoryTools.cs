namespace ProjectMemory.Tools;

using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Patching;
using ProjectMemory.Project;
using ProjectMemory.Search;

/// <summary>
/// Exposes exact-path Markdown operations within a revalidated active project.
/// </summary>
/// <param name="manager">The context and project access coordinator.</param>
/// <param name="storeFiles">The bounded Markdown store.</param>
/// <param name="search">The bounded ripgrep search adapter.</param>
/// <param name="patches">The bounded Git patch adapter.</param>
/// <param name="logger">The logger for safe storage diagnostics.</param>
[McpServerToolType]
internal sealed class MemoryTools(MemoryManager manager, MemoryFileStore storeFiles, RipgrepSearchService search, GitPatchService patches, ILogger<MemoryTools> logger)
{
    #region Static Fields

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Lists exact Markdown paths recursively within the selected project folder.
    /// </summary>
    /// <param name="context_id">The exact bound context ID.</param>
    /// <param name="folder">Exact relative folder, or empty for the root.</param>
    /// <param name="offset">Number of sorted paths to skip.</param>
    /// <param name="limit">Maximum number of paths to return.</param>
    /// <param name="cancellationToken">Cancellation while routing and scanning.</param>
    /// <returns>The versioned page or safe error with matching JSON fallback.</returns>
    [McpServerTool(Name = "list_memories", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<MemoryListResult>))]
    [Description("Return the resolved project UUID and recursively list exact Markdown paths in ordinal order. Follow has_more with the next offset. Use error.details on SCAN_LIMIT to narrow the folder; smaller pages alone do not avoid scan limits.")]
    public Task<CallToolResult> ListMemoriesAsync(
        [Description("The exact case-sensitive bound git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Exact project-relative subtree, or empty for the project root."), MaxLength(1024)] string folder = "",
        [Description("Number of paths to skip."), Range(0, int.MaxValue)] int offset = 0,
        [Description("Page size from 1 through 200."), Range(1, 200)] int limit = 50,
        CancellationToken cancellationToken = default) =>
        AdministrationTools.ExecuteAsync(() => manager.RunAsync(context_id, id => storeFiles.List(id, folder, offset, limit, cancellationToken), cancellationToken), logger);

    /// <summary>
    /// Searches scoped Markdown through the bounded ripgrep adapter.
    /// </summary>
    /// <param name="context_id">Exact active binding.</param>
    /// <param name="query">Required primary pattern.</param>
    /// <param name="folder">Optional directory scope.</param>
    /// <param name="file">Optional single memory.</param>
    /// <param name="match">Pattern semantics.</param>
    /// <param name="files">Directory selection filters.</param>
    /// <param name="output">Projection and pagination.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    /// <returns>A versioned page or a typed error.</returns>
    [McpServerTool(Name = "search_memories", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<MemorySearchResult>))]
    [Description("Return the resolved project UUID and search eligible project Markdown using case-insensitive literal matching by default. Use match for regex, files for filters, and output for projections and paging. On SCAN_LIMIT or SEARCH_TIMEOUT, use error.details to choose a narrower scope or adjusted search options; smaller output pages alone do not reduce scan pressure.")]
    public Task<CallToolResult> SearchMemoriesAsync(
        [Description("The exact case-sensitive bound git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Nonblank pattern up to 512 UTF-16 units. Use regex escapes for multiline.")] string query,
        [Description("Exact relative folder, empty for project root. Narrow this scope to reduce traversal.")] string folder = "",
        [Description("Exact .md path, for example from list or search results. Exclusive with a nonempty folder and nondefault directory filters.")] string? file = null,
        [Description("Pattern syntax, case, alternatives and other matching controls.")] SearchMatch? match = null,
        [Description("Directory selection filters, including globs and maximum depth.")] SearchFiles? files = null,
        [Description("Projection, context and result paging; not scan budgets.")] SearchOutput? output = null, CancellationToken cancellationToken = default) =>
        AdministrationTools.ExecuteAsync(() => search.RunAsync(context_id, new SearchRequest(query, folder, file, match ?? new(), files ?? new(), output ?? new()), cancellationToken), logger);

    /// <summary>
    /// Create a Markdown file exclusively at the exact project-relative path.
    /// </summary>
    /// <param name="context_id">The exact case-sensitive bound git:, chat: or local: context ID.</param>
    /// <param name="expected_project_id">Project UUID from a successful search, list, read or resolve_context in the same context; not a project selector.</param>
    /// <param name="path">Exact slash-separated relative .md path, up to 16 components and 1024 UTF-8 bytes.</param>
    /// <param name="content">Complete UTF-8 Markdown text without NUL characters, up to 1048576 bytes.</param>
    /// <param name="cancellationToken">Cancellation before access or commit.</param>
    /// <returns>The versioned tool result with matching JSON text fallback.</returns>
    [McpServerTool(Name = "create_memory", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<MemoryChangeResult>))]
    [Description("Search for an existing note first. Pin the intended project with expected_project_id from the same context. Create only at an absent exact path; ALREADY_EXISTS never overwrites the file. Stop on PROJECT_MISMATCH.")]
    public Task<CallToolResult> CreateMemoryAsync(
        [Description("The exact case-sensitive bound git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Project UUID from a successful search, list, read or resolve_context in the same context; not a project selector.")] string expected_project_id,
        [Description("Exact slash-separated relative .md path, up to 16 components and 1024 UTF-8 bytes."), MaxLength(1024)] string path,
        [Description("Complete UTF-8 Markdown text without NUL characters, up to 1048576 bytes."), MaxLength(MemoryFileStore.MaximumBytes)] string content,
        CancellationToken cancellationToken = default)
    {
        return AdministrationTools.ExecuteAsync(() => manager.RunWriteAsync(context_id, expected_project_id, id => storeFiles.Write(id, path, content, null, cancellationToken), cancellationToken), logger);
    }

    /// <summary>
    /// Read the full file or a line range with optional byte pagination and return the hash of all original bytes.
    /// </summary>
    /// <param name="context_id">The exact case-sensitive bound git:, chat: or local: context ID.</param>
    /// <param name="path">Exact slash-separated relative .md path, up to 16 components and 1024 UTF-8 bytes.</param>
    /// <param name="start_line">First LF-delimited line to return, starting at one. Omit for a full read.</param>
    /// <param name="line_count">Maximum LF-delimited lines in the selected range, including original delimiters.</param>
    /// <param name="byte_offset">Zero-based absolute UTF-8 byte offset within the selected range, or null for its start.</param>
    /// <param name="max_bytes">Maximum returned UTF-8 content bytes, or null for the remaining range. This is not a serialized response limit.</param>
    /// <param name="cancellationToken">Cancellation before access.</param>
    /// <returns>The versioned tool result with matching JSON text fallback.</returns>
    [McpServerTool(Name = "read_memory", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<MemoryReadResult>))]
    [Description("Read the complete Markdown file by default, or select a line range and optionally limit UTF-8 bytes with max_bytes. Follow next_byte_offset using the same line range; verify project_id, path, content_hash and contiguous offsets. The hash covers the whole original file. is_complete describes this response only; obtain complete untruncated content before update_memory. For patch_memory, read the affected text and enough context with the same whole-file hash.")]
    public Task<CallToolResult> ReadMemoryAsync(
        [Description("The exact case-sensitive bound git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Exact slash-separated relative .md path, up to 16 components and 1024 UTF-8 bytes."), MaxLength(1024)] string path,
        [Description("First LF-delimited line to return, starting at one. Omit for a full read."), Range(1, int.MaxValue)] int start_line = 1,
        [Description("Maximum LF-delimited lines in the selected range, including original delimiters. Omit to include all remaining lines."), Range(1, MemoryFileStore.MaximumBytes + 1)] int line_count = MemoryFileStore.MaximumBytes + 1,
        [Description("Absolute zero-based UTF-8 byte offset within the selected range, on a code point boundary. Use next_byte_offset to continue; omit to begin at the range start."), Range(0, MemoryFileStore.MaximumBytes)] int? byte_offset = null,
        [Description("Maximum UTF-8 bytes of returned content, from 4 through 1048576. Omit for no additional limit. Does not bound JSON or transport size."), Range(4, MemoryFileStore.MaximumBytes)] int? max_bytes = null,
        CancellationToken cancellationToken = default)
    {
        if (start_line < 1 || line_count is < 1 or > MemoryFileStore.MaximumBytes + 1 || byte_offset is < 0 or > MemoryFileStore.MaximumBytes || max_bytes is < 4 or > MemoryFileStore.MaximumBytes)
            return AdministrationTools.ExecuteAsync(() => Task.FromResult(AdministrationResponse<MemoryReadResult>.Failure(ErrorCode.InvalidArgument)), logger);
        return AdministrationTools.ExecuteAsync(() => manager.RunAsync(context_id, id => storeFiles.Read(id, path, start_line, line_count, byte_offset, max_bytes), cancellationToken), logger);
    }

    /// <summary>
    /// Replace all content only if the project UUID and current raw bytes match the expected values.
    /// </summary>
    /// <param name="context_id">The exact case-sensitive bound git:, chat: or local: context ID.</param>
    /// <param name="expected_project_id">Project UUID from read_memory for the same context and path; not a project selector.</param>
    /// <param name="expected_content_hash">Whole-file SHA-256 from read_memory for the same context and path, as 64 hexadecimal digits.</param>
    /// <param name="path">Exact slash-separated relative .md path, up to 16 components and 1024 UTF-8 bytes.</param>
    /// <param name="content">Complete UTF-8 Markdown text without NUL characters, up to 1048576 bytes.</param>
    /// <param name="cancellationToken">Cancellation before access or commit.</param>
    /// <returns>The versioned tool result with matching JSON text fallback.</returns>
    [McpServerTool(Name = "update_memory", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<MemoryChangeResult>))]
    [Description("Replace the entire Markdown note using the project UUID and whole-file SHA-256 from a complete read. Read the complete note first, preserve unrelated content and reread and reconcile on CONFLICT. Stop on PROJECT_MISMATCH. Respect client approval requirements.")]
    public Task<CallToolResult> UpdateMemoryAsync(
        [Description("The exact case-sensitive bound git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Project UUID from read_memory for the same context and path; not a project selector.")] string expected_project_id,
        [Description("Whole-file SHA-256 from read_memory for the same context and path, as 64 hexadecimal digits."), RegularExpression("^[0-9a-fA-F]{64}$")] string expected_content_hash,
        [Description("Exact slash-separated relative .md path, up to 16 components and 1024 UTF-8 bytes."), MaxLength(1024)] string path,
        [Description("Complete UTF-8 Markdown text without NUL characters, up to 1048576 bytes."), MaxLength(MemoryFileStore.MaximumBytes)] string content,
        CancellationToken cancellationToken = default)
    {
        if (!MemoryManager.ValidHash(expected_content_hash))
            return AdministrationTools.ExecuteAsync(() => Task.FromResult(AdministrationResponse<MemoryChangeResult>.Failure(ErrorCode.InvalidArgument)), logger);
        return AdministrationTools.ExecuteAsync(() => manager.RunWriteAsync(context_id, expected_project_id, id => storeFiles.Write(id, path, content, expected_content_hash, cancellationToken), cancellationToken), logger);
    }

    /// <summary>
    /// Applies a Git unified diff to one existing Markdown note after verifying the project identity and original raw hash.
    /// </summary>
    /// <param name="context_id">The exact case-sensitive bound git:, chat: or local: context ID.</param>
    /// <param name="expected_project_id">Project UUID from read_memory for the same context and path; not a project selector.</param>
    /// <param name="expected_content_hash">Whole-file SHA-256 from read_memory for the same context and path, as 64 hexadecimal digits.</param>
    /// <param name="path">Exact slash-separated relative .md path, up to 16 components and 1024 UTF-8 bytes.</param>
    /// <param name="patch">A Git unified diff modifying only the existing note, up to 2097152 UTF-8 bytes.</param>
    /// <param name="cancellationToken">Cancellation during admission or before publication.</param>
    /// <returns>The versioned tool result with matching JSON text fallback.</returns>
    [McpServerTool(Name = "patch_memory", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<MemoryChangeResult>))]
    [Description("Apply a Git unified diff to one existing Markdown note using the project UUID and whole-file SHA-256 from read_memory. Read the affected original text and sufficient context; a full read is not required. Use a/ and b/ paths matching path. No file creation, deletion, rename, copy, mode change or binary patch. Git checks applicability before atomic publication. Reread and reconcile on CONFLICT, stop on PROJECT_MISMATCH, and respect client approval requirements.")]
    public Task<CallToolResult> PatchMemoryAsync(
        [Description("The exact case-sensitive bound git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Project UUID from read_memory for the same context and path; not a project selector.")] string expected_project_id,
        [Description("Whole-file SHA-256 from read_memory for the same context and path, as 64 hexadecimal digits."), RegularExpression("^[0-9a-fA-F]{64}$")] string expected_content_hash,
        [Description("Exact slash-separated relative .md path, up to 16 components and 1024 UTF-8 bytes."), MaxLength(1024)] string path,
        [Description("Git unified diff, up to 2097152 UTF-8 bytes, for one existing Markdown file. No command-line options or code fences. Result must be valid UTF-8 without NUL and no larger than 1048576 bytes."), MaxLength(GitPatchService.MaximumPatchBytes)] string patch,
        CancellationToken cancellationToken = default) =>
        AdministrationTools.ExecuteAsync(() => patches.RunAsync(context_id, expected_project_id, expected_content_hash, path, patch, cancellationToken), logger);

    /// <summary>
    /// Moves one existing Markdown note to a free exact path within its project after verifying the original raw hash.
    /// </summary>
    /// <param name="context_id">The exact case-sensitive bound git:, chat: or local: context ID.</param>
    /// <param name="expected_project_id">Project UUID from read_memory for the same context and source path; not a project selector.</param>
    /// <param name="expected_content_hash">Whole-file SHA-256 from read_memory for the source path, as 64 hexadecimal digits.</param>
    /// <param name="path">Exact slash-separated relative source .md path.</param>
    /// <param name="new_path">Exact slash-separated relative destination .md path in the same project.</param>
    /// <param name="cancellationToken">Cancellation before access or move.</param>
    /// <returns>The versioned result containing the destination path and unchanged hash, with matching JSON text fallback.</returns>
    [McpServerTool(Name = "move_memory", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<MemoryChangeResult>))]
    [Description("Move or rename one existing Markdown note within the same project using its project UUID and whole-file SHA-256 from read_memory. A full read is not required. Never overwrite a destination; identical paths are a checked no-op. The result has the new path and unchanged hash. Obtain explicit target-specific user approval. Reconcile CONFLICT, stop on PROJECT_MISMATCH, and verify both paths before retrying an uncertain move.")]
    public Task<CallToolResult> MoveMemoryAsync(
        [Description("The exact case-sensitive bound git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Project UUID from read_memory for the same context and source path; not a project selector.")] string expected_project_id,
        [Description("Whole-file SHA-256 from read_memory for the source path, as 64 hexadecimal digits."), RegularExpression("^[0-9a-fA-F]{64}$")] string expected_content_hash,
        [Description("Exact slash-separated relative source .md path, up to 16 components and 1024 UTF-8 bytes."), MaxLength(1024)] string path,
        [Description("Exact slash-separated relative destination .md path in the same project, up to 16 components and 1024 UTF-8 bytes. Never overwrite an existing note."), MaxLength(1024)] string new_path,
        CancellationToken cancellationToken = default)
    {
        if (!MemoryManager.ValidHash(expected_content_hash))
            return AdministrationTools.ExecuteAsync(() => Task.FromResult(AdministrationResponse<MemoryChangeResult>.Failure(ErrorCode.InvalidArgument)), logger);
        return AdministrationTools.ExecuteAsync(() => manager.RunWriteAsync(context_id, expected_project_id, id => storeFiles.Move(id, path, new_path, expected_content_hash, cancellationToken), cancellationToken), logger);
    }

    /// <summary>
    /// Delete only this Markdown file if the project UUID and current raw bytes match the expected values.
    /// </summary>
    /// <param name="context_id">The exact case-sensitive bound git:, chat: or local: context ID.</param>
    /// <param name="expected_project_id">Project UUID from read_memory for the same context and path; not a project selector.</param>
    /// <param name="expected_content_hash">Whole-file SHA-256 from read_memory for the same context and path, as 64 hexadecimal digits.</param>
    /// <param name="path">Exact slash-separated relative .md path, up to 16 components and 1024 UTF-8 bytes.</param>
    /// <param name="cancellationToken">Cancellation before access or commit.</param>
    /// <returns>The versioned tool result with matching JSON text fallback.</returns>
    [McpServerTool(Name = "delete_memory", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(AdministrationResponse<MemoryChangeResult>))]
    [Description("Permanently delete only the named Markdown note using its project UUID and current whole-file SHA-256. Obtain explicit target-specific user approval and reconcile conflicts before retrying. Stop on PROJECT_MISMATCH.")]
    public Task<CallToolResult> DeleteMemoryAsync(
        [Description("The exact case-sensitive bound git:, chat: or local: context ID."), RegularExpression("^(git|chat|local):[!-~]{1,255}$")] string context_id,
        [Description("Project UUID from read_memory for the same context and path; not a project selector.")] string expected_project_id,
        [Description("Whole-file SHA-256 from read_memory for the same context and path, as 64 hexadecimal digits."), RegularExpression("^[0-9a-fA-F]{64}$")] string expected_content_hash,
        [Description("Exact slash-separated relative .md path, up to 16 components and 1024 UTF-8 bytes."), MaxLength(1024)] string path,
        CancellationToken cancellationToken = default)
    {
        if (!MemoryManager.ValidHash(expected_content_hash))
            return AdministrationTools.ExecuteAsync(() => Task.FromResult(AdministrationResponse<MemoryChangeResult>.Failure(ErrorCode.InvalidArgument)), logger);
        return AdministrationTools.ExecuteAsync(() => manager.RunWriteAsync(context_id, expected_project_id, id => storeFiles.Delete(id, path, expected_content_hash, cancellationToken), cancellationToken), logger);
    }

    #endregion

    #region Private Methods

    #endregion
}

/// <summary>
/// Describes the published, moved or removed file.
/// </summary>
/// <param name="ProjectId">The revalidated project UUID.</param>
/// <param name="Path">The exact project-relative path.</param>
/// <param name="ContentHash">SHA-256 of the published, moved or removed bytes.</param>
internal sealed record MemoryChangeResult(Guid ProjectId, string Path, string ContentHash);

/// <summary>
/// Contains a full or targeted read of a Markdown file with its exact raw-byte extent.
/// </summary>
/// <param name="ProjectId">The revalidated project UUID.</param>
/// <param name="Path">The exact project-relative path.</param>
/// <param name="ContentHash">SHA-256 of the complete original bytes.</param>
/// <param name="Content">The returned text with original bytes preserved when encoded as UTF-8.</param>
/// <param name="TotalBytes">The complete original file size in bytes.</param>
/// <param name="ByteOffset">The absolute zero-based start offset of this response.</param>
/// <param name="ReturnedBytes">The UTF-8 byte length of Content.</param>
/// <param name="IsComplete">Whether this response covers all bytes of the file, not just the selected range.</param>
/// <param name="NextByteOffset">The next absolute byte offset within the selected range, or null when that range ends.</param>
internal sealed record MemoryReadResult(Guid ProjectId, string Path, string ContentHash, string Content,
    [property: Description("Complete original file size in bytes.")] int TotalBytes,
    [property: Description("Absolute zero-based UTF-8 start offset of this response.")] int ByteOffset,
    [property: Description("UTF-8 byte length of returned content.")] int ReturnedBytes,
    [property: Description("True only if this response contains all original file bytes.")] bool IsComplete,
    [property: Description("Absolute next byte offset within the selected range, or null at range end. Null alone does not establish a full-file read.")] int? NextByteOffset);

/// <summary>A live page of project-relative Markdown addresses.</summary>
/// <param name="ProjectId">The revalidated project UUID.</param>
/// <param name="Paths">Exact file paths in ordinal order.</param>
/// <param name="Offset">Number of addresses skipped.</param>
/// <param name="Limit">Requested page capacity.</param>
/// <param name="HasMore">Whether additional paths follow.</param>
internal sealed record MemoryListResult(Guid ProjectId, string[] Paths, int Offset, int Limit, bool HasMore);
