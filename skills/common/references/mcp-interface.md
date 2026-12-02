# Current Project Memory MCP interface (contract 1.0)

## Contents

- [Envelope and transport](#envelope-and-transport)
- [Eight project-scoped memory tools](#eight-project-scoped-memory-tools)
- [Eight administrative tools](#eight-administrative-tools)
- [Result payloads](#result-payloads)
- [Use restrictions](#use-restrictions)

## Envelope and transport

16 public tools (8 memory, 8 admin). Structured snake_case envelope and equivalent JSON text fallback, illustrative only:

```json
{"contract_version":"1.0","ok":true,"data":{"...":"tool-specific fields"},"error":null}
```

Failure: `ok=false`, `data=null`, `error` with `code`, safe `message`, nullable `details` (`reason`, `limit`, `unit` for budget failures; otherwise null); MCP `isError` set. Check both actual application and MCP outcomes. Prefer structured content, use text fallback if needed; transport success is insufficient. See [Errors](errors.md).

Closed input objects: no unknown/legacy fields or raw CLI flags. Discover actual configured connection, matching tool name/schema (prefixes/names vary); never use a same-named foreign tool or invent missing fields/calls. Report incompatible or unavailable operations. Live discovery is authoritative.

## Eight project-scoped memory tools

All eight require exact bound `context_id` for an active project. Every successful memory result includes revalidated `data.project_id`; all mutations require same-context observed nonempty hyphenated UUID as `expected_project_id`. Mismatch fails before file access; stop, never substitute UUID for retry.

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

Paths are exact relative slash-separated `.md` addresses (not title/UUID/permalink/host path), max 16 components/1,024 UTF-8 bytes; further restrictions in [Note operations](notes.md). Create/update max 1,048,576 UTF-8 bytes, no NUL. Expected hash = returned whole raw SHA-256 (64 hex digits), not normalized text/excerpt. List pagination follows `has_more`, same UUID across pages.

### Targeted patch input

Raw ordinary Git unified diff, max 2,097,152 UTF-8 bytes, not command/options. Git checks applicability and reports scope, then applies identical diff to private copy: one exact existing file, text only, no special-operation summary. Full and abbreviated diffs supported if Git reports that scope; full `diff --git` header to empty file without deleting it. No create/delete/rename/copy/mode/binary changes; normal hunk relocation applies. Read original affected text/context and whole hash; source/result valid UTF-8, NUL-free, max 1 MiB; byte-identical result same hash. Follow [Note operations](notes.md) and [Errors](errors.md).

### Note moves

`new_path` follows `path` rules. Same-project single note only, preserves raw bytes/hash, creates destination folders, leaves empty source folders. Free destination or checked identical-path no-op; case-only rename only if distinct absent path, case aliases rejected. Result path is destination. No cross-project/folder move, overwrite, conversion or automatic link repair. Follow [Note operations](notes.md) for approval/recovery.

### Read extents and optional pagination

Default `read_memory(context_id, path)` returns entire note up to 1 MiB, no extra default cap. Line selection: 1-based LF-delimited `start_line` 1-2147483647, `line_count` 1-1048577; preserve line endings. Within selected range:

- `byte_offset`: absolute zero-based original UTF-8 offset (0-1048576), not character/token or range-relative index. Omit/null = range start. Must be within range (end inclusive), at code point boundary; otherwise `INVALID_ARGUMENT`.
- `max_bytes`: 4-1048576 original UTF-8 content bytes (not JSON/transport/tokens); omit/null = remaining range. Pages may be shorter to avoid splitting code points.

Each read returns whole `content_hash`, `total_bytes` (both include BOM), actual `byte_offset`, `returned_bytes` (UTF-8 length), `is_complete` (single response covers whole file), `next_byte_offset` (absolute continuation or null at range end). Preserve bytes without separators; even CRLF may span pages. At range end or beyond last line, empty content at applicable end offset. Empty file complete with zero bytes; final partial page may have null continuation and `is_complete=false`.

Each read is live, not a snapshot. Continue with same context/path/line selection and returned offset; smaller budget for truncation. Same UUID/path/hash/size, contiguous pages. Full replacement requires untruncated full read or coverage from zero to `total_bytes`; follow [Note operations](notes.md).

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

Context selects project; observed UUID pins existing-project mutation, never selects by itself. `project_name`: 1-255 character display name, not host path; case-sensitive uniqueness for create/rename (`ALREADY_EXISTS`), registered initial context `CONFLICT`. Active/archived projects administrable via active binding; ordinary archived memory blocked. Pending deletion blocks other admin (`PROJECT_BLOCKED`); same approved context/UUID may resume deletion. No global MCP project/binding inventory.

Resolve known context before adding exact `new_context_id` with verified UUID. Same active key/project = `changed:false`; foreign or inactive registration = `CONFLICT`, no retarget. Unbind exact key via `context_id` and UUID; last active binding = `LAST_BINDING` (inactive keys do not count); add replacement first or explicitly delete project. Unbound key cannot select existing project. Identical rename/status = `changed:false`.

Destructive annotations: `update_memory`, `patch_memory`, `move_memory`, `delete_memory`, `unbind_context`, `delete_project`. Other admin changes also require explicit approval despite annotation. Delete project has no second server challenge/guaranteed dialog. Annotations are not authorization.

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

Exact bound routing only; no implicit provisioning, native-memory assumptions or permission grants from context. No invented section-edit, cross-project move or merge tool, title selector, alternate checksum, unrestricted path, semantic search or raw ripgrep/Git commands. Follow [Safety](safety.md).
