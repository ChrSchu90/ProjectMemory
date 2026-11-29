namespace ProjectMemory.Tools;

using System.Text.Json.Serialization;

/// <summary>
/// Identifies the specific server-side budget that was exceeded.
/// </summary>
internal enum ErrorReason
{
    /// <summary>
    /// The number of directory entries inspected exceeded the scan budget.
    /// </summary>
    [JsonStringEnumMemberName("directory_entries")]
    DirectoryEntries,

    /// <summary>
    /// The directory traversal exceeded its time budget.
    /// </summary>
    [JsonStringEnumMemberName("directory_scan_time")]
    DirectoryScanTime,

    /// <summary>
    /// The bytes of candidate file content exceeded the scan budget.
    /// </summary>
    [JsonStringEnumMemberName("candidate_bytes")]
    CandidateBytes,

    /// <summary>
    /// An ignore file exceeded its size limit.
    /// </summary>
    [JsonStringEnumMemberName("ignore_file_bytes")]
    IgnoreFileBytes,

    /// <summary>
    /// The accumulated standard output exceeded its byte budget.
    /// </summary>
    [JsonStringEnumMemberName("stdout_bytes")]
    StdoutBytes,

    /// <summary>
    /// A search or patch exceeded its standard error byte budget.
    /// </summary>
    [JsonStringEnumMemberName("stderr_bytes")]
    StderrBytes,

    /// <summary>
    /// A search output record exceeded its byte limit.
    /// </summary>
    [JsonStringEnumMemberName("record_bytes")]
    RecordBytes,

    /// <summary>
    /// The accumulated search output exceeded its record budget.
    /// </summary>
    [JsonStringEnumMemberName("records")]
    Records,

    /// <summary>
    /// The collected submatches exceeded the match budget.
    /// </summary>
    [JsonStringEnumMemberName("submatches")]
    Submatches,

    /// <summary>
    /// The context collection exceeded its line budget.
    /// </summary>
    [JsonStringEnumMemberName("context_lines")]
    ContextLines,

    /// <summary>
    /// The search or patch exceeded its overall time budget.
    /// </summary>
    [JsonStringEnumMemberName("deadline")]
    Deadline,

    /// <summary>
    /// The UTF-8 patch input exceeded its byte budget.
    /// </summary>
    [JsonStringEnumMemberName("patch_bytes")]
    PatchBytes
}
