namespace ProjectMemory.Tests.Tools;

using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.Tools;
using DescriptionAttribute = System.ComponentModel.DescriptionAttribute;

/// <summary>
/// Verifies the typed error definitions against the established JSON contract.
/// </summary>
[TestClass]
public sealed class AdministrationErrorTests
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
    /// Verifies that every application error code has explicit metadata and retains its established wire name and message.
    /// </summary>
    [TestMethod]
    public void FailurePreservesAllErrorCodesAndMessages()
    {
        (ErrorCode Code, string Name, string Message)[] expected =
        [
            (ErrorCode.InvalidContext, "INVALID_CONTEXT", "Supply an exact git:, chat: or local: context with 1-255 visible ASCII suffix characters."),
            (ErrorCode.InvalidArgument, "INVALID_ARGUMENT", "Arguments do not match the tool contract."),
            (ErrorCode.ContextUnbound, "CONTEXT_UNBOUND", "The exact context has no active binding."),
            (ErrorCode.ProjectNotFound, "PROJECT_NOT_FOUND", "The selected project does not exist."),
            (ErrorCode.ProjectMismatch, "PROJECT_MISMATCH", "The context no longer selects the expected project. Stop the mutation and verify the intended target."),
            (ErrorCode.ProjectArchived, "PROJECT_ARCHIVED", "The selected project is archived."),
            (ErrorCode.AlreadyExists, "ALREADY_EXISTS", "The selected name already exists."),
            (ErrorCode.Conflict, "CONFLICT", "The operation conflicts with the current state."),
            (ErrorCode.StorageUnavailable, "STORAGE_UNAVAILABLE", "Storage is unavailable."),
            (ErrorCode.ProjectBlocked, "PROJECT_BLOCKED", "Project deletion is pending."),
            (ErrorCode.RecoveryRequired, "RECOVERY_REQUIRED", "The project remains blocked. Inspect its deletion state and retry."),
            (ErrorCode.InvalidPath, "INVALID_PATH", "Supply an exact, valid relative Markdown path."),
            (ErrorCode.UnsafePath, "UNSAFE_PATH", "The storage entry cannot be accessed safely."),
            (ErrorCode.MemoryNotFound, "MEMORY_NOT_FOUND", "The selected memory does not exist."),
            (ErrorCode.ContentTooLarge, "CONTENT_TOO_LARGE", "Memory content exceeds the byte limit."),
            (ErrorCode.InvalidContent, "INVALID_CONTENT", "Memory content must not contain NUL (U+0000) characters."),
            (ErrorCode.InvalidEncoding, "INVALID_ENCODING", "Memory content must be valid UTF-8 text."),
            (ErrorCode.SearchIo, "SEARCH_IO", "Search process communication failed."),
            (ErrorCode.SearchProtocol, "SEARCH_PROTOCOL", "Search returned invalid data."),
            (ErrorCode.SearchTimeout, "SEARCH_TIMEOUT", "Search exceeded its deadline. Narrow the selection."),
            (ErrorCode.SearchFailed, "SEARCH_FAILED", "Search could not complete."),
            (ErrorCode.SearchUnavailable, "SEARCH_UNAVAILABLE", "The search executable is unavailable."),
            (ErrorCode.InvalidPattern, "INVALID_PATTERN", "Invalid search pattern or glob."),
            (ErrorCode.ScanLimit, "SCAN_LIMIT", "Scan limit reached. Narrow the selection or adjust the search options."),
            (ErrorCode.InvalidPatch, "INVALID_PATCH", "Patch is invalid, not applicable or not a single-file text modification."),
            (ErrorCode.PatchTimeout, "PATCH_TIMEOUT", "Patch exceeded its deadline."),
            (ErrorCode.PatchLimit, "PATCH_LIMIT", "Patch resource limit reached."),
            (ErrorCode.PatchFailed, "PATCH_FAILED", "Patch could not complete."),
            (ErrorCode.PatchUnavailable, "PATCH_UNAVAILABLE", "The patch executable is unavailable."),
            (ErrorCode.LastBinding, "LAST_BINDING", "The last active context binding cannot be removed. Bind another context first or delete the project."),
        ];
        CollectionAssert.AreEquivalent(Enum.GetValues<ErrorCode>(), expected.Select(item => item.Code).ToArray());
        var options = AdministrationTools.SerializerOptions;
        foreach (var item in expected)
        {
            var member = typeof(ErrorCode).GetField(item.Code.ToString())!;
            Assert.AreEqual(item.Name, member.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name);
            Assert.AreEqual(item.Message, member.GetCustomAttribute<DescriptionAttribute>()?.Description);
            var response = AdministrationResponse<object>.Failure(item.Code);
            Assert.AreEqual(item.Code, response.Error!.Code);
            var json = JsonSerializer.SerializeToElement(response, options);
            Assert.AreEqual("1.0", json.GetProperty("contract_version").GetString());
            Assert.IsFalse(json.GetProperty("ok").GetBoolean());
            Assert.AreEqual(JsonValueKind.Null, json.GetProperty("data").ValueKind);
            var error = json.GetProperty("error");
            Assert.AreEqual(item.Name, error.GetProperty("code").GetString());
            Assert.AreEqual(item.Message, error.GetProperty("message").GetString());
            Assert.AreEqual(JsonValueKind.Null, error.GetProperty("details").ValueKind);
        }
    }

    /// <summary>
    /// Verifies that all diagnostic reasons and units retain their explicit wire names and round-trip as strings.
    /// </summary>
    [TestMethod]
    public void DiagnosticEnumsPreserveWireNames()
    {
        AssertWireNames(
        [
            (ErrorReason.DirectoryEntries, "directory_entries"),
            (ErrorReason.DirectoryScanTime, "directory_scan_time"),
            (ErrorReason.CandidateBytes, "candidate_bytes"),
            (ErrorReason.IgnoreFileBytes, "ignore_file_bytes"),
            (ErrorReason.StdoutBytes, "stdout_bytes"),
            (ErrorReason.StderrBytes, "stderr_bytes"),
            (ErrorReason.RecordBytes, "record_bytes"),
            (ErrorReason.Records, "records"),
            (ErrorReason.Submatches, "submatches"),
            (ErrorReason.ContextLines, "context_lines"),
            (ErrorReason.Deadline, "deadline"),
            (ErrorReason.PatchBytes, "patch_bytes"),
        ]);
        AssertWireNames(
        [
            (ErrorUnit.Entries, "entries"),
            (ErrorUnit.Milliseconds, "milliseconds"),
            (ErrorUnit.Bytes, "bytes"),
            (ErrorUnit.Records, "records"),
            (ErrorUnit.Submatches, "submatches"),
            (ErrorUnit.Lines, "lines"),
        ]);
    }

    /// <summary>
    /// Verifies that undefined error codes are rejected and diagnostic enums cannot be serialized or deserialized as integers.
    /// </summary>
    [TestMethod]
    public void UndefinedEnumValuesAreRejected()
    {
        var options = AdministrationTools.SerializerOptions;
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => AdministrationResponse<object>.Failure((ErrorCode)int.MaxValue));
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Serialize((ErrorCode)int.MaxValue, options));
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Serialize((ErrorReason)int.MaxValue, options));
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Serialize((ErrorUnit)int.MaxValue, options));
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<ErrorCode>("0", options));
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<ErrorReason>("0", options));
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<ErrorUnit>("0", options));
    }

    #endregion

    #region Private Methods

    private static void AssertWireNames<TEnum>((TEnum Value, string Name)[] expected) where TEnum : struct, Enum
    {
        CollectionAssert.AreEquivalent(Enum.GetValues<TEnum>(), expected.Select(item => item.Value).ToArray());
        var options = AdministrationTools.SerializerOptions;
        foreach (var item in expected)
        {
            var member = typeof(TEnum).GetField(item.Value.ToString())!;
            Assert.AreEqual(item.Name, member.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name);
            var json = JsonSerializer.SerializeToElement(item.Value, options);
            Assert.AreEqual(item.Name, json.GetString());
            Assert.AreEqual(item.Value, JsonSerializer.Deserialize<TEnum>(json, options));
        }
    }

    #endregion

    #region Test Classes

    #endregion
}
