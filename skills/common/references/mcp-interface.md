# Current Project Memory MCP interface (contract 1.0)

## Contents

- [Envelope and transport](#envelope-and-transport)
- [Eight project-scoped memory tools](#eight-project-scoped-memory-tools)
- [Eight administrative tools](#eight-administrative-tools)
- [Result payloads](#result-payloads)
- [Use restrictions](#use-restrictions)

## Envelope and transport

The current .NET service exposes **exactly 16 public MCP tools**: 8 memory tools and 8 administrative tools. It uses a versioned structured application envelope, serialized with snake_case fields, and a matching JSON text fallback:

```json
{
  "contract_version": "1.0",
  "ok": true,
  "data": { "...": "tool-specific fields" },
  "error": null
}
```

The object above illustrates the **shape**, not a recorded invocation. On failure `ok` is `false`, `data` is `null`, and `error` contains `code`, a safe `message`, and nullable `details`. Budget failures include `details.reason`, `details.limit`, and `details.unit`; other errors have `details: null`. The MCP `isError` flag is set for application failures. Check both the MCP result (including `isError` when the client exposes it) and `ok`; successful transport alone does not establish a successful operation. Prefer structured content, use the equivalent JSON text fallback only if necessary, and never fabricate missing fields. See [Errors](errors.md) for client-wrapped failures and ambiguous outcomes.

Input objects are closed; do not send unknown fields, legacy parameters, or raw CLI flags. Tool discovery in a connected client is authoritative at runtime. Identify the configured Project Memory connection and match the operation to its actual exposed tool name and input schema. Namespaces, display names and prefixes may differ across agents; do not hardcode a prefix or use a same-named tool from another server. Use the arguments as specified by that client schema. If a required operation or compatible schema is unavailable, explain the limitation rather than inventing an invocation.

## Eight project-scoped memory tools

All eight require the same exact, already bound `context_id` for the active project. Every successful memory result includes the revalidated `data.project_id`. Mutations additionally require `expected_project_id`, the nonempty hyphenated UUID previously obtained in that context. It is a precondition, not a replacement for context routing. A different active project returns `PROJECT_MISMATCH` before file access; stop and verify the intended target instead of retrying with the new UUID.

| Tool | Required inputs | Supported optional inputs | Purpose |
| --- | --- | --- | --- |
| `list_memories` | `context_id` | `folder=""`, `offset=0`, `limit=50` | List exact paths recursively in ordinal order. Page size 1-200. |
| `search_memories` | `context_id`, `query` | `folder=""`, `file`, `match`, `files`, `output` | Bounded lexical search with typed options. |
| `read_memory` | `context_id`, `path` | `start_line=1`, `line_count=1048577`, `byte_offset=null`, `max_bytes=null` | Read full text by default, or a 1-based LF-delimited line range with optional UTF-8 byte pagination; always hash the entire original file. |
| `create_memory` | `context_id`, `expected_project_id`, `path`, `content` | None | Exclusively create an absent Markdown file. |
| `update_memory` | `context_id`, `expected_project_id`, `expected_content_hash`, `path`, `content` | None | Replace the **entire** file using SHA-256 CAS. |
| `patch_memory` | `context_id`, `expected_project_id`, `expected_content_hash`, `path`, `patch` | None | Apply a Git unified diff to one existing note using SHA-256 CAS. |
| `move_memory` | `context_id`, `expected_project_id`, `expected_content_hash`, `path`, `new_path` | None | Move one existing note within the same project without overwriting; explicit approval required. |
| `delete_memory` | `context_id`, `expected_project_id`, `expected_content_hash`, `path` | None | Delete only the named file using SHA-256 CAS; requires user approval. |

`path` is an exact project-relative, forward-slash-separated `.md` path, not a UUID, title, permalink, host path, or absolute project root. File paths have at most 16 components and 1,024 UTF-8 bytes overall; individual components have additional restrictions. New and replacement Markdown content is at most 1,048,576 UTF-8 bytes and must not contain NUL (U+0000) characters. The expected hash is the complete raw file's SHA-256 digest, exactly 64 hexadecimal digits; use the returned hash rather than re-encoding or hashing a trimmed excerpt.

For `list_memories`, handle the `has_more` flag by following pages as needed, requiring the same `project_id` across related pages.

### Targeted patch input

`patch` is an ordinary Git unified diff string (at most 2,097,152 UTF-8 bytes), not a command or a list of options. Git checks applicability and reports the operation scope before it applies the same diff to a private copy. The server requires one exact existing Markdown file, a text-only modification and no special-operation summary. Both full Git diffs and ordinary abbreviated diffs are supported when Git reports that scope. Use the full `diff --git` header when emptying a note; the file remains present. File creation, deletion, rename, copy, mode changes and binary patches are not supported. Git's normal context matching and hunk relocation apply; do not rely on line numbers alone. Supply sufficient unambiguous context and use the whole-file hash from a read of the original affected text. The resulting bytes must be valid UTF-8 without NUL and at most 1,048,576 bytes. A byte-identical result succeeds with the same hash. See [Note operations](notes.md) for the workflow and [Errors](errors.md) for bounded patch diagnostics.

### Note moves

`new_path` follows the same exact path rules as `path`. `move_memory` preserves the whole raw content and hash, creates missing destination folders and leaves empty source folders in place. The destination must be free, except that identical exact source and destination paths succeed without a change after validation and CAS. Case-only renames are permitted only on case-sensitive paths where the destination is absent; case aliases are rejected. The returned `path` is the destination. No cross-project move, overwrite, folder move, content conversion or automatic Markdown link repair is supported. See [Note operations](notes.md) for approval and recovery.

### Read extents and optional pagination

`read_memory(context_id, path)` returns the entire note up to the existing 1 MiB file limit. There is **no additional default read limit**. Line selection uses 1-based `start_line` (1 through 2147483647) and `line_count` (1 through 1048577) with LF delimiters, preserving original line endings. The optional byte controls apply within that selected range:

- `byte_offset`: absolute zero-based offset in the original UTF-8 file, not relative to the selected line range and not a character or token index. Omit or use null to begin at the selected range's start. An explicit offset must be within the selected range, including its end, and at a UTF-8 code point boundary (0 through 1048576). Otherwise the call fails with `INVALID_ARGUMENT`.
- `max_bytes`: maximum original UTF-8 bytes to return (4 through 1048576). Omit or use null to read the remaining selected range without an additional limit. This bounds content bytes, not JSON serialization, transport size or model tokens. A page may contain fewer bytes to avoid splitting a UTF-8 code point.

Every successful read includes the whole-file `content_hash`, `total_bytes` (original file length), `byte_offset` (actual page start), `returned_bytes` (UTF-8 byte length of `content`), `is_complete` (this response covers all original bytes), and `next_byte_offset` (the next absolute offset within the selected range, or null at range end). The whole-file hash and size include any UTF-8 BOM. Concatenate pages without trimming or adding delimiters; even a CRLF pair can span pages. A read at the end of a range, or a line range starting beyond the file, returns empty content at the applicable end offset. An empty file is complete with zero returned bytes. A final partial page can have `next_byte_offset=null` and `is_complete=false`.

For continuation, keep the exact context, path and original line selection; use the returned `next_byte_offset` as `byte_offset`. Choose a smaller `max_bytes` if a client truncates the response. Each call reads the current file, not a server-side snapshot. Require the same project UUID, path, hash and total byte size, with no gaps or overlaps. For a full-file update, prefer an untruncated default read or assemble every byte from offset zero through `total_bytes`. See [Note operations](notes.md) for safe recovery and completeness checks.

## Eight administrative tools

| Tool | Required inputs | Supported optional inputs | Effect / approval |
| --- | --- | --- | --- |
| `resolve_context` | `context_id` | None | Read-only project status and all bindings for one exact active binding. |
| `create_project` | `context_id`, `project_name` | None | Creates an active project and its initial active binding atomically; explicit approval required. |
| `rename_project` | `context_id`, `expected_project_id`, `project_name` | None | Changes only the exact display name; explicit approval required. |
| `archive_project` | `context_id`, `expected_project_id` | None | Archives a project, preserving files/bindings; explicit approval required. |
| `reactivate_project` | `context_id`, `expected_project_id` | None | Reactivates an archived project; explicit approval required. |
| `bind_context` | `context_id`, `expected_project_id`, `new_context_id` | None | Adds or confirms another exact binding to the selected project; explicit approval required. |
| `unbind_context` | `context_id`, `expected_project_id` | None | Removes the named binding, retaining at least one active binding; explicit approval required. |
| `delete_project` | `context_id`, `expected_project_id` | None | **Single-call, permanently destructive** project deletion; specific explicit approval required. |

The exact context selects the project. `expected_project_id` pins existing-project mutations to the previously observed server-issued UUID; it cannot select a project by itself. `project_name` is a display name of 1-255 characters, not a host path. Creation and rename use the same case-sensitive name uniqueness rules (`ALREADY_EXISTS`); a context already registered to a project prevents creation (`CONFLICT`). All active and archived projects can be administered through an active binding. Ordinary memory tools still reject archived projects. Pending deletion blocks other administration (`PROJECT_BLOCKED`); the same context and expected UUID may resume that deletion. No global project or binding inventory is exposed over MCP.

To add a binding, resolve a known context of the intended project, then supply the exact additional `new_context_id` with the verified UUID. Binding an already active key of that project succeeds with `changed: false`; another owner or inactive existing registration returns `CONFLICT` without reassignment. To remove a binding, use that exact key as `context_id` and the expected UUID. Removing the last active binding returns `LAST_BINDING`; add a replacement first or explicitly delete the project. Inactive bindings do not count toward the minimum. An unbound context cannot select an existing project for administration. Identical rename/status changes succeed with `changed: false`.

**Annotations from the current source:** `update_memory`, `patch_memory`, `move_memory`, `delete_memory`, `unbind_context`, and `delete_project` are marked `Destructive = true`; `delete_project` has **no second server-side confirmation challenge** and the client may not show a dialog. Other project lifecycle, rename and binding modifications are not marked destructive by the MCP tool but still require explicit user authorization under this skill's policy. Never treat an annotation as the only authorization rule.

## Result payloads

The code declares these exact snake_case success field groups:

- `list_memories`: `data.project_id`, `paths` (string array), `offset`, `limit`, `has_more`.
- `read_memory`: `data.project_id`, `path`, `content_hash`, `content`, `total_bytes`, `byte_offset`, `returned_bytes`, `is_complete`, `next_byte_offset` (integer or null).
- `create_memory`, `update_memory`, `patch_memory`, `move_memory`, `delete_memory`: `data.project_id`, `path`, `content_hash`.
- `search_memories`: `data.project_id`, `view`, `matches`, `files`, `counts`, `context`, `offset`, `limit`, `has_more`, `limited_by_request`. See [Search](search.md) for nested records.
- `resolve_context`, `create_project`: `data.context_id`, `project_id`, `project_name`, `status` (`active` or `archived`), `bindings` (all bindings of that project, sorted by exact context ID; each has `context_id`, `active`).
- `rename_project`, `archive_project`, `reactivate_project`, `bind_context`, `unbind_context`: the same project snapshot plus `changed`. For bind/unbind, the top-level `context_id` identifies the affected binding (which is absent from the remaining binding list after unbind). The snapshot reflects the completed operation; a separate resolve call is unnecessary.
- `delete_project`: `data.project_id`, `project_name`, `deleted`. Success means files, project and bindings have all been removed (`deleted: true`). An unsuccessful or incomplete deletion has `ok: false` and `data: null`; an unbound context alone does not prove a previous deletion succeeded.

The search output contains only the selected projection and uses project-relative paths; no server-side note title, frontmatter schema, graph metadata, or semantic score is available.

## Use restrictions

- Scope every memory operation with the **exact** active bound `context_id` determined by the active task environment; do not silently switch between contexts.
- Context IDs are routing selectors, not authentication or permission grants.
- Do not provision a project or binding from a missing context without a separately authorized administrative request.
- Do not assume a client's separate native memory feature is disabled or confuse it with this MCP service.
- Do not invent other section-edit, cross-project move or merge tools, title selectors, alternative checksum inputs, unrestricted file paths, semantic retrieval, or raw ripgrep or Git commands.
