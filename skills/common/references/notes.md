# Markdown note operations and safe updates

## Contents

- [Storage model](#storage-model)
- [Create without duplicates](#create-without-duplicates)
- [Reading complete notes in byte pages](#reading-complete-notes-in-byte-pages)
- [Targeted CAS patch](#targeted-cas-patch)
- [Full-file CAS update](#full-file-cas-update)
- [Moving or renaming a note](#moving-or-renaming-a-note)
- [Deletion and uncertain outcomes](#deletion-and-uncertain-outcomes)

## Storage model

Notes are plain UTF-8 `.md` files addressed by exact project-relative paths under a server-owned UUID root. Slash-separated paths: at most 16 components, 1,024 UTF-8 bytes total, 255 UTF-8 bytes/component. No empty components, leading/trailing dots/spaces; use permitted letters, numbers, spaces, dots, hyphens, underscores. Avoid Windows reserved device names (`CON.md`, `NUL.md`, `COM1.md`, parent `AUX`), invalid on Windows. No absolute paths, `..`, host roots, title/UUID/permalink selectors.

Keep notes small (max 1,048,576 UTF-8 bytes). Create/update and patch source/result reject NUL (U+0000) with `INVALID_CONTENT`. Legacy/imported NUL notes are not searchable or patchable; may be read, repaired by valid full replacement, moved byte-identically or explicitly deleted with UUID/hash. No required frontmatter, observation schema, note index/graph/lifecycle/ranking. Follow [Note conventions](note-conventions.md) for quality, user organization and durable English prose.

## Create without duplicates

1. Select the correct bound context; retain only durable useful material, no chat transcripts, transient guesses, redundant source copies or secrets. Search/list first; use verified same-context `data.project_id` (or `resolve_context`). Read and improve a suitable existing note instead of duplicating it.
2. Otherwise choose a descriptive valid relative path; call `create_memory(context_id, expected_project_id, path, content)` with complete NUL-free English Markdown within size limit. Check envelope and returned UUID. `ALREADY_EXISTS`: inspect/reconcile, never blindly overwrite. `PROJECT_MISMATCH`: stop and verify target, never substitute UUID to retry.

## Reading complete notes in byte pages

Prefer default full read (omit line selection and byte controls). If response too large, use e.g. `read_memory(context_id, path, max_bytes=32768)` or smaller (example, not server default/token limit).

1. For a full read start at byte zero, follow each actual `next_byte_offset` with the same context/path/line selection (if any) and suitable `max_bytes`. Never compute offsets from characters or assume full budget used.
2. Check each successful result: identical `project_id`, `path`, whole `content_hash`, `total_bytes`; contiguous offsets, next offset advances by `returned_bytes`. Preserve BOM, CRLF, LF and absent final newline; concatenate without separators. Verify reconstructed raw UTF-8 byte lengths/SHA-256 when programmatic verification is actually available.
3. For replacement require complete coverage from zero to `total_bytes`, no gaps/overlap. `is_complete` describes one response; final partial page can be incomplete. Null continuation means selected range ended, not necessarily file. Metadata/CAS cannot prove received or retained content.
4. If hidden/truncated, retry affected read with smaller budget when safe. Changed hash/size: discard assembly, restart from zero within original project. Changed UUID: stop and verify target. Never mix versions or replace without full untruncated text.

See [MCP interface](mcp-interface.md) for exact read extent/parameter bounds.

## Targeted CAS patch

Prefer `patch_memory(context_id, expected_project_id, expected_content_hash, path, patch)` for append/insert/replace/remove within one existing note; full replacement via update, file move via move, no merge tool.

1. Read affected original and sufficient surrounding context via `read_memory` in exact context/path. Range or byte pages suffice; whole raw SHA-256 returned even for partial reads. Verify same UUID/path/hash/total size across pages; no truncated/stale hunks.
2. Build ordinary Git unified diff with matching project-relative `a/` and `b/` paths. Include sufficient unambiguous context (normally three lines each side where available); Git can relocate hunks, so read more if ambiguous. No synthetic blob hashes required.
   - Prefix each body line with one ASCII space for unchanged context (even empty lines), `-` for removed, `+` for added.
   - Old hunk count = context + removed; new = context + added. Match header counts to body.
   - Preserve exact original BOM, text, trailing whitespace and LF/CRLF in context/removed lines. Never normalize patch body.
   - For a final line lacking newline, put `\ No newline at end of file` immediately after corresponding hunk line; marker not included in counts.
3. Send source-read UUID/hash as preconditions and raw diff (not fenced text, CLI flags or shell command). Multiple hunks allowed in one file only; no create/delete/rename/copy/mode/binary changes. To empty a note, use full `diff --git` header with both original paths, not `/dev/null`.
4. Check envelope and returned UUID/path/whole hash. Git checks scope/applicability and applies on a private copy under continuous project write guard through atomic publication. Byte-identical result returns same hash. Respect destructive confirmation.
5. `CONFLICT`/`INVALID_PATCH`: reread affected current text/context in original UUID, reconcile/rebuild; no stale hunks/new hash. Stop on mismatch/suspected reassignment. For input cap use smaller independently justified edits or full-read update within approval. If reliable patch impossible, use update only with complete current text and preservation of unrelated content; otherwise stop/report. Verify uncertain outcomes before retry.

Illustrative diff (not executed):

```diff
diff --git a/architecture/context-routing.md b/architecture/context-routing.md
--- a/architecture/context-routing.md
+++ b/architecture/context-routing.md
@@ -1,2 +1,3 @@
 # Context routing
-Use an exact context ID.
+Use the exact case-sensitive context ID.
+Verify the bound project UUID before mutations.
```

Diff max 2 MiB (2,097,152 UTF-8 bytes including headers/context/removals); source/result max 1 MiB, valid UTF-8, no NUL. Legacy NUL repair requires full replacement. See [Errors](errors.md) for diagnostics.

## Full-file CAS update

`update_memory` replaces all file bytes; preserve unrelated valid content. Prefer patch for targeted changes.

1. `read_memory(context_id, path)` with no optional parameters; obtain complete current content/UUID/hash. Check `is_complete`, `byte_offset`, `returned_bytes`, `total_bytes` and client truncation; assemble pages as above if needed. Whole-file hash of a partial response does not prove completeness.
2. Prepare coherent full replacement in English, preserving unrelated content, exact technical literals, evidence and meaningful supersession rationale; never silently change accepted decisions.
3. Call `update_memory(context_id, expected_project_id, expected_content_hash, path, content)` with the UUID and raw SHA-256 from the complete read (not normalized text, excerpt or regenerated Markdown). Never submit placeholder IDs/hashes or pseudo-call notation. No ritual immediate reread: server checks route/UUID/CAS under write guard.
4. On `CONFLICT`, reread entire current file in same context/path and original UUID; compare/reconcile with concurrent edits, use new hash only with fresh reconciled content. Stop on mismatch, persistent conflict or suspected reassignment; ask about incompatible edits/decisions. Never mix notes/contexts or blindly overwrite/retry stale hash.
5. Check actual MCP/application result and UUID/hash; read back important or uncertain changes, not routine unambiguous successes. Honor destructive confirmation.

## Moving or renaming a note

`move_memory(context_id, expected_project_id, expected_content_hash, path, new_path)`: one existing readable note in same project, explicit approval of both exact paths. Read source UUID/whole hash (targeted read sufficient). Destination valid and free; no overwrite, cross-project/folder move or conversion. Managed move under exclusive guard, not client create/delete. Creates missing destination folders; leaves empty source folders and Markdown links unchanged; failed/cancelled move may leave empty destination folders. No arbitrary-filesystem crash-atomicity guarantee.

Result: destination path and unchanged hash. Identical exact paths are checked no-op. Case-only rename requires distinct absent path on case-sensitive storage; otherwise choose different destination or consult operator. On `CONFLICT` reread/reconcile original source; `ALREADY_EXISTS` inspect destination, never overwrite/delete to bypass. On `PROJECT_MISMATCH` stop. Uncertain outcome: verify both paths and original UUID/hash; absent source alone is not success. Never auto-retry with changed paths.

## Deletion and uncertain outcomes

`delete_memory(context_id, expected_project_id, expected_content_hash, path)` removes one exact file. Obtain explicit approval of named file and intended loss, then source-read UUID/current whole hash. Reconcile changed target; confirm again if materially different content would be lost. Refuse ambiguous bulk deletion/unapproved reorganization. Project deletion is distinct, one irreversible call removing notes/bindings, requiring approval of actual UUID.

Timeout/disconnection/ambiguous confirmation does not prove failure or success. Before any mutation retry, inspect exact path/list in same context and original UUID when possible, compare visible state, discuss ambiguity. Changed/unavailable route prevents original-target verification; report unknown. See [Errors](errors.md) for administrative recovery. Manual edits/imports/backup/restore of `/data` are operator-only with service fully stopped; no live storage edits.
