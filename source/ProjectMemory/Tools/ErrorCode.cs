namespace ProjectMemory.Tools;

using System.ComponentModel;
using System.Text.Json.Serialization;

/// <summary>
/// Defines the stable application error codes and their safe client-facing messages.
/// </summary>
internal enum ErrorCode
{
    /// <summary>
    /// The supplied context identifier is malformed.
    /// </summary>
    [JsonStringEnumMemberName("INVALID_CONTEXT")]
    [Description("Supply an exact git:, chat: or local: context with 1-255 visible ASCII suffix characters.")]
    InvalidContext,

    /// <summary>
    /// The request violates the tool input contract.
    /// </summary>
    [JsonStringEnumMemberName("INVALID_ARGUMENT")]
    [Description("Arguments do not match the tool contract.")]
    InvalidArgument,

    /// <summary>
    /// No usable route exists for the selected context.
    /// </summary>
    [JsonStringEnumMemberName("CONTEXT_UNBOUND")]
    [Description("The exact context has no active binding.")]
    ContextUnbound,

    /// <summary>
    /// The specified project identity does not exist.
    /// </summary>
    [JsonStringEnumMemberName("PROJECT_NOT_FOUND")]
    [Description("The selected project does not exist.")]
    ProjectNotFound,

    /// <summary>
    /// The resolved project differs from the expected project identity.
    /// </summary>
    [JsonStringEnumMemberName("PROJECT_MISMATCH")]
    [Description("The context no longer selects the expected project. Stop the mutation and verify the intended target.")]
    ProjectMismatch,

    /// <summary>
    /// The project is not active.
    /// </summary>
    [JsonStringEnumMemberName("PROJECT_ARCHIVED")]
    [Description("The selected project is archived.")]
    ProjectArchived,

    /// <summary>
    /// An exclusive creation conflicts with an existing name or path.
    /// </summary>
    [JsonStringEnumMemberName("ALREADY_EXISTS")]
    [Description("The selected name already exists.")]
    AlreadyExists,

    /// <summary>
    /// An operation precondition no longer holds.
    /// </summary>
    [JsonStringEnumMemberName("CONFLICT")]
    [Description("The operation conflicts with the current state.")]
    Conflict,

    /// <summary>
    /// The storage layer cannot complete the operation.
    /// </summary>
    [JsonStringEnumMemberName("STORAGE_UNAVAILABLE")]
    [Description("Storage is unavailable.")]
    StorageUnavailable,

    /// <summary>
    /// A durable deletion intent blocks project access.
    /// </summary>
    [JsonStringEnumMemberName("PROJECT_BLOCKED")]
    [Description("Project deletion is pending.")]
    ProjectBlocked,

    /// <summary>
    /// Project deletion could not be completed and remains recoverable.
    /// </summary>
    [JsonStringEnumMemberName("RECOVERY_REQUIRED")]
    [Description("The project remains blocked. Inspect its deletion state and retry.")]
    RecoveryRequired,

    /// <summary>
    /// A requested memory path violates the path contract.
    /// </summary>
    [JsonStringEnumMemberName("INVALID_PATH")]
    [Description("Supply an exact, valid relative Markdown path.")]
    InvalidPath,

    /// <summary>
    /// Access would violate the managed storage safety rules.
    /// </summary>
    [JsonStringEnumMemberName("UNSAFE_PATH")]
    [Description("The storage entry cannot be accessed safely.")]
    UnsafePath,

    /// <summary>
    /// The requested memory or folder does not exist.
    /// </summary>
    [JsonStringEnumMemberName("MEMORY_NOT_FOUND")]
    [Description("The selected memory does not exist.")]
    MemoryNotFound,

    /// <summary>
    /// A memory exceeds the maximum allowed byte length.
    /// </summary>
    [JsonStringEnumMemberName("CONTENT_TOO_LARGE")]
    [Description("Memory content exceeds the byte limit.")]
    ContentTooLarge,

    /// <summary>
    /// The replacement text contains a forbidden NUL character.
    /// </summary>
    [JsonStringEnumMemberName("INVALID_CONTENT")]
    [Description("Memory content must not contain NUL (U+0000) characters.")]
    InvalidContent,

    /// <summary>
    /// The memory cannot be represented as valid UTF-8.
    /// </summary>
    [JsonStringEnumMemberName("INVALID_ENCODING")]
    [Description("Memory content must be valid UTF-8 text.")]
    InvalidEncoding,

    /// <summary>
    /// Communication with the search process failed.
    /// </summary>
    [JsonStringEnumMemberName("SEARCH_IO")]
    [Description("Search process communication failed.")]
    SearchIo,

    /// <summary>
    /// The search process produced an invalid protocol result.
    /// </summary>
    [JsonStringEnumMemberName("SEARCH_PROTOCOL")]
    [Description("Search returned invalid data.")]
    SearchProtocol,

    /// <summary>
    /// The search exhausted its overall time budget.
    /// </summary>
    [JsonStringEnumMemberName("SEARCH_TIMEOUT")]
    [Description("Search exceeded its deadline. Narrow the selection.")]
    SearchTimeout,

    /// <summary>
    /// The search process did not complete successfully.
    /// </summary>
    [JsonStringEnumMemberName("SEARCH_FAILED")]
    [Description("Search could not complete.")]
    SearchFailed,

    /// <summary>
    /// The required search executable cannot be used.
    /// </summary>
    [JsonStringEnumMemberName("SEARCH_UNAVAILABLE")]
    [Description("The search executable is unavailable.")]
    SearchUnavailable,

    /// <summary>
    /// The supplied pattern or glob was rejected.
    /// </summary>
    [JsonStringEnumMemberName("INVALID_PATTERN")]
    [Description("Invalid search pattern or glob.")]
    InvalidPattern,

    /// <summary>
    /// A bounded scan exhausted one of its resource budgets.
    /// </summary>
    [JsonStringEnumMemberName("SCAN_LIMIT")]
    [Description("Scan limit reached. Narrow the selection or adjust the search options.")]
    ScanLimit,

    /// <summary>
    /// The patch is not applicable or exceeds the allowed operation scope.
    /// </summary>
    [JsonStringEnumMemberName("INVALID_PATCH")]
    [Description("Patch is invalid, not applicable or not a single-file text modification.")]
    InvalidPatch,

    /// <summary>
    /// The patch exhausted its overall time budget.
    /// </summary>
    [JsonStringEnumMemberName("PATCH_TIMEOUT")]
    [Description("Patch exceeded its deadline.")]
    PatchTimeout,

    /// <summary>
    /// The patch exceeded a bounded resource budget.
    /// </summary>
    [JsonStringEnumMemberName("PATCH_LIMIT")]
    [Description("Patch resource limit reached.")]
    PatchLimit,

    /// <summary>
    /// Git could not complete an admitted patch operation.
    /// </summary>
    [JsonStringEnumMemberName("PATCH_FAILED")]
    [Description("Patch could not complete.")]
    PatchFailed,

    /// <summary>
    /// The required Git executable cannot be used.
    /// </summary>
    [JsonStringEnumMemberName("PATCH_UNAVAILABLE")]
    [Description("The patch executable is unavailable.")]
    PatchUnavailable,

    /// <summary>
    /// Removing the binding would leave no active context for its project.
    /// </summary>
    [JsonStringEnumMemberName("LAST_BINDING")]
    [Description("The last active context binding cannot be removed. Bind another context first or delete the project.")]
    LastBinding
}
