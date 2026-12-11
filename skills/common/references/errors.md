# Errors and recovery

## Read the application result

Check MCP `isError` when exposed and actual structured/JSON-text envelope (illustrative, not executed):

```json
{"contract_version":"1.0","ok":false,"data":null,"error":{"code":"CONTEXT_UNBOUND","message":"The exact context has no active binding.","details":null}}
```

Transport success is not application success. `details` is null except budget diagnostics (`reason`, `limit`, `unit`). Null data is not empty success. Use identifiable inner application `error.code` when clients wrap it; never infer a hidden code or fabricate fields. Disagreeing structured/text results are ambiguous.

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

Budget details identify the refusing check and applied threshold, not measured usage, total work or all possible limits. E.g. `SCAN_LIMIT`, `candidate_bytes`, 16777216, `bytes` (illustrative). See [Search](search.md); directory reasons also apply to list. `PATCH_LIMIT` reasons: `patch_bytes` 2097152, `stdout_bytes` 65536, `stderr_bytes` 32768 (all bytes; output cumulative across both Git calls). `PATCH_TIMEOUT`: `deadline` 20000 milliseconds including admission/lock waiting. Note size uses `CONTENT_TOO_LARGE`; Git diagnostics not exposed. Hidden details/older schema: recover conservatively from visible code, do not infer reason.

## Safe recovery patterns

**Hash conflict:** Reread same-context current note in original UUID (complete for update, affected text/context for patch, source and destination suitability for move). Reconcile concurrent edits before new hash/safe retry; incompatible decisions/uncertain authority require user input. See [Note operations](notes.md).

**Mismatch:** Stop obsolete-route mutations, confirm intended project with user/trusted configuration. A new UUID requires newly justified operation, not retry.

**Ambiguous mutation:** Timeout/disconnect is not failure proof. Inspect exact target via read/resolve, verify original UUID and current state. Changed/unavailable binding leaves outcome unknown. Move: check both paths/UUID/hash. Rename/status/bind/unbind: resolve still-known active key and inspect UUID/state. Deletion: unbound alone not success; pending deletion may resume only with same approved context/UUID. No blind retry or unverified success.

**Unbound/archived:** Stop scoped memory; continue main task without it when feasible. Resolve exact known key to inspect state.

**Search:** Use reported reason to narrow scope/pattern/context; retry only if justified in same context, or report issue. For response size alone use fewer rows/compact projection. On true empty success try alternatives/broader eligible scope or list; never create duplicates from one narrow query. `has_more` is pagination, `limited_by_request` per-file cap; neither capped/partial results nor failed scans are exhaustive. See [Search](search.md).

**Approval:** Respect refusals/missing permissions; no retry via another provider/tool. Destructive update/patch can require client confirmation even for routine edits. Project deletion is one destructive call without built-in confirmation; client dialogs not guaranteed. See [Safety](safety.md).
