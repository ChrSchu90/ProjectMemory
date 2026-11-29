# Errors and recovery

## Read the application result

A tool can be delivered over MCP successfully while the **application** operation fails. Check the MCP `isError` flag when exposed and the structured or JSON-text envelope:

```json
{
  "contract_version": "1.0",
  "ok": false,
  "data": null,
  "error": {
    "code": "CONTEXT_UNBOUND",
    "message": "The exact context has no active binding.",
    "details": null
  }
}
```

This is an **illustrative documented error shape**, not a recorded invocation. `error.details` is null for failures without budget diagnostics. For `SCAN_LIMIT` or `SEARCH_TIMEOUT`, it contains a fixed `reason`, the applied numeric `limit`, and its `unit`. Do not treat `data=null` as a successful empty result or invent additional tool fields. Some clients wrap application failures in a connector exception with its own code. If the actual Project Memory response is identifiable inside the wrapper, use its `error.code` for recovery rather than assuming the outer code describes the application failure. Do not infer an inner code if the client hides it. If the structured and text representations disagree, treat the result as ambiguous.

## Fixed application codes from the current source

| Error code | Meaning / safe response |
| --- | --- |
| `INVALID_CONTEXT` | Missing, malformed, or unsupported exact context; do not repair or guess an alternative. |
| `CONTEXT_UNBOUND` | No active binding for the supplied key; no implicit provisioning or fallback. |
| `PROJECT_NOT_FOUND` | Target project does not exist; ask an authorized operator to investigate. |
| `PROJECT_MISMATCH` | The active binding selects a different project from `expected_project_id`; stop the pending mutation and verify the intended target. Never substitute a new UUID to retry an old mutation. |
| `PROJECT_ARCHIVED` | Ordinary memory operations disabled; reactivation requires approval. |
| `PROJECT_BLOCKED` | Project deletion is pending; stop ordinary operations. An explicitly approved deletion may resume with the same context and expected UUID. |
| `LAST_BINDING` | Removing the last active binding is forbidden. Bind a replacement first or explicitly delete the project. |
| `RECOVERY_REQUIRED` | Deletion recovery remains blocked; refer to operator. |
| `INVALID_ARGUMENT` | Invalid or incompatible tool parameters; correct against the documented schema. For read continuations, use the returned byte offset and the original line range. |
| `ALREADY_EXISTS` | Creation, destination-path or project-name collision; inspect the exact target and reconcile instead of overwriting. |
| `CONFLICT` | Current file hash or state differs, or the requested context is already registered incompatibly; reconcile before safe retry. |
| `INVALID_PATH` | Invalid exact project-relative Markdown path; correct deliberately. |
| `UNSAFE_PATH` | Unsafe storage entry or path; stop and escalate, do not bypass validation. |
| `MEMORY_NOT_FOUND` | Exact note absent; check scope/name with user, not another project. |
| `CONTENT_TOO_LARGE` | Content over the 1 MiB UTF-8 limit; split coherently when appropriate. |
| `INVALID_CONTENT` | Creation, replacement or patch source/result contains NUL (U+0000); correct the content before writing. |
| `INVALID_ENCODING` | Markdown must be valid UTF-8 text; investigate content. |
| `STORAGE_UNAVAILABLE` | Server/storage problem; report without exposing infrastructure details. |
| `INVALID_PATTERN` | Search pattern or glob invalid; simplify/correct it. |
| `SCAN_LIMIT` | Scan budget reached; use `error.details.reason` to choose an appropriate adjustment. Smaller output pages alone do not prevent a scan limit. |
| `SEARCH_TIMEOUT` | Search deadline exceeded; narrow scope or retry if temporary contention is plausible. |
| `SEARCH_UNAVAILABLE` | Required ripgrep executable unavailable; notify operator. |
| `SEARCH_IO` | Search process communication error; not an empty result. |
| `SEARCH_PROTOCOL` | Search returned invalid protocol data; not an empty result. |
| `SEARCH_FAILED` | Search process failure; do not claim a completed search. |
| `INVALID_PATCH` | Git rejected the diff or the reported operation is outside the single-note text scope. Reread the affected text and rebuild a valid in-scope diff. |
| `PATCH_TIMEOUT` | Patch deadline exceeded; use the same scope and verify state before a justified retry. |
| `PATCH_LIMIT` | A patch resource budget was exceeded; use the reported reason. |
| `PATCH_FAILED` | Git process communication, application or result verification failed; verify the target and report persistent failures. |
| `PATCH_UNAVAILABLE` | Required Git executable unavailable; notify operator. |

Other failures may be transport, cancellation, client approval, authentication, or connectivity errors; do not reinterpret them as data absence. No such error grants permission to switch to another context or memory provider.

## Budget diagnostics

For example, an exceeded candidate-byte budget produces the following error object (illustrative, not a recorded invocation):

```json
{
  "code": "SCAN_LIMIT",
  "message": "Scan limit reached. Narrow the selection or adjust the search options.",
  "details": {
    "reason": "candidate_bytes",
    "limit": 16777216,
    "unit": "bytes"
  }
}
```

The reason identifies the particular check that refused the operation, not the total work performed or an exhaustive diagnosis of other limits. The limit is the applied threshold, not the measured usage. These fields contain only fixed server-side diagnostics. See the reason-specific recovery guidance in [Search](search.md). The directory reasons also apply to `list_memories`. Patch budgets use `PATCH_LIMIT` with `patch_bytes` (2,097,152 bytes), `stdout_bytes` (65,536 bytes) or `stderr_bytes` (32,768 bytes); output budgets are cumulative across both Git invocations. `PATCH_TIMEOUT` uses `deadline` (20,000 milliseconds), including admission and lock waiting. The note-size limit uses `CONTENT_TOO_LARGE`. Git diagnostics are not exposed. If a client hides details or exposes an older schema, do not infer a reason: use the visible application code and recover conservatively.

## Safe recovery patterns

**Hash conflict:** For a full replacement, reread the exact entire note; for a patch, reread all affected text and sufficient context; for a move, reread the source and verify the intended destination remains appropriate. Stay in the same context and verify that its `project_id` matches the originally intended project. Compare its updated content with the intended revision, merge carefully, obtain a new `content_hash`, and retry only if the combined change is justified. Incompatible decisions or uncertain authority require user input.

**Project mismatch:** Stop scoped mutations based on the obsolete route. Verify the intended project with the user or trusted task configuration. A new UUID requires a newly justified operation, not an automatic retry.

**Ambiguous mutation outcome:** A timeout or disconnected response is not proof that a create/update/patch/move/delete or project rename failed. Inspect the exact target via `read_memory` or `resolve_context` when possible and verify both the original project UUID and current state. If the binding changed or cannot be resolved, the original mutation outcome remains unknown. For a move, verify both paths and the original UUID/hash. For a project rename or status/binding change, resolve a still-known active binding and verify the UUID and actual project state. For deletion, an unbound context alone is not proof of success; if pending, resume only with the same context and expected UUID after approval. Do not blindly repeat a mutation or claim it succeeded.

**Unbound/archived context:** Stop scoped memory operations in that context and continue the user's main task without memory if practical. Use `resolve_context` for the exact known context to inspect project state.

**Search limit or failure:** Use the reported reason to narrow the scan scope or pattern, reduce requested context where appropriate, or report the issue to the operator. Retry only when justified, under the same context, or describe the limitation. For response size alone, request fewer rows or a compact projection. See [Search](search.md). For a genuinely successful empty search, try different wording, remove unnecessary filters, or use `list_memories` when further retrieval would be useful. Do not create duplicate notes based only on one narrowly worded query. `has_more` indicates paginated results; `limited_by_request` indicates a requested per-file hit cap. Neither a partial result nor a failed scan is exhaustive.

**Client approval prompts:** Respect them. A rejection or missing required permission is not a reason to retry through another provider or tool. The `update_memory` and `patch_memory` tools are annotated destructive; approval may be required even for ordinary CAS updates. The service's `delete_project` is a single destructive call with no built-in confirmation step, and client dialogs are not guaranteed.
