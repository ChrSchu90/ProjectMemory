# Markdown note operations and safe updates

## Contents

- [Storage model](#storage-model)
- [Create without duplicates](#create-without-duplicates)
- [Targeted CAS patch](#targeted-cas-patch)
- [Full-file CAS update](#full-file-cas-update)
- [Moving or renaming a note](#moving-or-renaming-a-note)
- [Deletion and uncertain outcomes](#deletion-and-uncertain-outcomes)
- [Durable documentation](#durable-documentation)

## Storage model

Every memory is a plain UTF-8 `.md` file addressed by its **exact project-relative path** within a selected server-owned project UUID root. Valid file paths are slash-separated, at most 16 components and 1,024 UTF-8 bytes in total; no component may be empty or start/end with a dot or space, and components use permitted letters, numbers, spaces, dots, hyphens, and underscores. Each component is at most 255 UTF-8 bytes. Prefer portable names that avoid Windows reserved device names such as `CON.md`, `NUL.md`, `COM1.md` or a parent folder named `AUX`; these are invalid on Windows. Do not supply absolute paths, `..`, a host storage root, titles, note UUIDs, or permalinks as selectors.

Keep notes reasonably small. Creation, updates and patch results reject NUL (U+0000) characters with `INVALID_CONTENT`. Existing or offline-imported NUL-containing files remain excluded from search and cannot be patched; they may still be read, repaired with NUL-free replacement content, moved without changing their bytes, or explicitly deleted using the project UUID and hash checks. No mandatory frontmatter, structured observation schema, database note index, graph, note lifecycle state, or server-side note ranking exists. User documentation conventions take priority; see [Note conventions](note-conventions.md) for optional defaults.

## Create without duplicates

1. Work only in the correctly bound context selected according to the active task's identity rules.
2. Identify durable content worth retaining; do not store the chat transcript, transient guesses, redundant copies of external source documents, or secrets.
3. Search/list for existing notes on the subject. Keep the `data.project_id` from the verified results in this context (or obtain it using `resolve_context`). Read an appropriate existing note and **update** it instead of creating a near duplicate.
4. If no suitable note exists, choose a descriptive topic-based relative `.md` path that fits the user's conventions and call `create_memory(context_id, expected_project_id, path, content)` with complete English Markdown without NUL characters, at most 1,048,576 UTF-8 bytes.
5. Check the application envelope for success and the returned `project_id`. On `PROJECT_MISMATCH`, stop and verify the intended target; never replace the UUID just to retry. `ALREADY_EXISTS` means the name now exists; inspect it and decide whether to incorporate the new finding, not overwrite blindly.

## Reading complete notes in byte pages

Prefer the default full-file read. If the client cannot reliably deliver a large response, request `read_memory(context_id, path, max_bytes=32768)` or a smaller suitable UTF-8 byte budget; this value is only an example, not a server default or a client token limit. For a complete read, omit line selection parameters.

1. Start at byte offset zero. Follow each returned `next_byte_offset` with the same context and path, the same line selection (if any), and a suitable `max_bytes`. Do not calculate offsets from character counts or assume every page uses the entire budget.
2. Check the actual successful result, require the same `project_id`, `path`, `content_hash` and `total_bytes` on every page, and require contiguous offsets. Each non-final page must advance by `returned_bytes` to `next_byte_offset`. Preserve the content exactly, including BOM, CRLF, LF and a missing final newline. Do not insert separators when joining pages. When programmatic verification is available, verify UTF-8 byte lengths and the reconstructed raw SHA-256 against the metadata.
3. For an update, verify that the collected pages cover all bytes from zero through `total_bytes` with no gaps or overlap. `is_complete` describes only one response, so the last page of a multi-page read can correctly be incomplete. A null continuation means the selected range ended, not necessarily the file.
4. If the client truncates or hides any part, retry the affected read with a smaller budget when safe. Discard the assembly on a hash or size change and restart from zero within the original project; on a project UUID change, stop and verify the intended target. Never combine pages from different file versions or proceed when complete untruncated content cannot be established. Page metadata and CAS cannot prove that an agent received or retained the entire content.

See [MCP interface](mcp-interface.md) for parameter bounds and exact read extent semantics.

## Targeted CAS patch

Use `patch_memory(context_id, expected_project_id, expected_content_hash, path, patch)` for a targeted append, insert, replacement or removal within one existing note. Full-file replacement remains available through `update_memory`; use `move_memory` for a file move rather than a patch. No merge operation is provided.

1. Read the original affected text and sufficient surrounding context via `read_memory` in the exact same context and path. A line range or byte pages may suffice; the read returns the full original raw SHA-256 even for a partial range. Verify matching project UUID, path, hash and total size across any pages used, and do not reconstruct hunks from truncated or stale excerpts.
2. Build an ordinary Git unified diff with the same project-relative `a/` and `b/` path. Include sufficient unambiguous context (normally three lines on each side where available). Git may relocate a hunk based on matching context, not just its declared line number. If the context is ambiguous, read more before generating the diff. No synthetic blob hashes are required.
   - Prefix each hunk body line with one ASCII space for unchanged context (including empty context lines), `-` for removed lines, or `+` for added lines.
   - Ensure each hunk header's old and new line counts match its body: context plus removed lines for the old count, context plus added lines for the new count.
   - Preserve exact original text, BOM, trailing whitespace, and LF/CRLF line endings in context and removed lines. Do not normalize the patch body.
   - For a final line without a newline, place the standard `\ No newline at end of file` marker immediately after the corresponding hunk line. The marker does not count towards hunk line totals.
3. Send the original `project_id` and `content_hash` as `expected_project_id` and `expected_content_hash`. Send the raw diff, not Markdown code fences, CLI flags or a shell command. The diff may have multiple hunks but may modify only the one existing file; no file creation, deletion, rename, copy, mode change or binary patch. To empty an existing note use a full Git diff with a `diff --git` header and both original paths (not `/dev/null`).
4. Check the actual application envelope and returned project UUID, path and whole-file hash. Git's applicability check and application run on a private copy; the server holds the project's write guard through atomic publication. A byte-identical result returns the same hash. Client confirmation may be required because the tool is annotated destructive.
5. On `CONFLICT` or `INVALID_PATCH`, reread and reconcile the relevant current text and enough context within the original project before rebuilding the diff. Do not attach a new hash to stale hunks. Stop on `PROJECT_MISMATCH` or suspected reassignment. If a patch would exceed the input budget, use smaller independently justified edits or a full-read `update_memory` as appropriate, respecting the original approval boundary. Verify uncertain outcomes before retrying. If a valid patch cannot be constructed reliably, consider `update_memory` only after obtaining the complete current note and ensuring that unrelated content can be preserved. Otherwise, stop the mutation and report the limitation.

**Illustrative diff only** for `architecture/context-routing.md`:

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

The `patch` input limit is 2 MiB (including headers, context and removed text); the original and final file limits remain 1 MiB. Patches require valid UTF-8 original and resulting content without NUL. For legacy NUL-containing notes use the existing full replacement repair procedure instead. See [Errors](errors.md) for patch failures and recovery guidance.

## Full-file CAS update

`update_memory` replaces **all** file bytes. The agent must preserve any unrelated valid content that should remain. Prefer `patch_memory` for targeted changes.

1. Use `read_memory(context_id, path)` for the **complete** current content, `project_id` and `content_hash`; omit all optional parameters for a full read. Check `is_complete`, `byte_offset`, `returned_bytes` and `total_bytes`, and ensure the client has not truncated the content. If necessary, use the byte pagination procedure above. A whole-file hash from a partial response does not establish completeness. Do not update unless the entire original content is available.
2. Prepare the full, coherent replacement in English, preserving unrelated content, exact technical literals, evidence, and any important supersession rationale. Avoid silent changes to confirmed project decisions.
3. Call `update_memory(context_id, expected_project_id, expected_content_hash, path, content)` with **the project UUID and hash from that complete read**. The hash represents SHA-256 of the original raw bytes, not a hash of normalized text, a line excerpt, or regenerated Markdown.
4. Do **not** perform a redundant second read immediately before each update merely as a ritual: the server checks the active binding, expected project UUID and CAS while holding the project's write guard. Another writer changing the file will yield `CONFLICT`.
5. On `CONFLICT`, reread the full current file in the same context and path, require the original project UUID, compare with the intended change, reconcile without losing others' edits, and use the new hash for any safe retry. Stop on `PROJECT_MISMATCH`, persistent conflicts or suspected reassignment; never replace the UUID just to retry an old mutation; never combine a hash and content from different notes or contexts. Ask when incompatible edits or changed decisions require judgement. Never retry by reusing a stale hash or replace content blindly.
6. Inspect the actual MCP result, `ok`, `error`, and returned `project_id` and `content_hash`. Read back when the change is important or a result is uncertain. A successful write with an unambiguous result does not require a routine verification read. A client confirmation may still be required because the current tool is marked destructive, even for a routine document update.

**Example procedure only, not an executed call:**

```text
read_memory(context_id="chat:MyProject", path="architecture/context-routing.md")
  -> data.project_id, data.content and data.content_hash (from the entire file)
update_memory(context_id="chat:MyProject",
              expected_project_id=<UUID returned by full read>,
              expected_content_hash=<hash returned by full read>,
              path="architecture/context-routing.md",
              content=<complete revised English Markdown>)
```

Do not submit placeholder context IDs, placeholder UUIDs or hash strings, or the pseudo-call notation verbatim.

## Moving or renaming a note

Use `move_memory(context_id, expected_project_id, expected_content_hash, path, new_path)` for one existing readable note within the same project. Obtain explicit user approval for both exact paths. Read the source with `read_memory` to obtain its project UUID and whole-file hash; a targeted read is sufficient because the bytes are not replaced. The destination must be a valid free path; never simulate an overwrite or cross-project move. Missing destination directories are created, but empty source directories and Markdown links in other notes are left unchanged.

The result reports the destination `path` and unchanged `content_hash`. Identical source and destination paths succeed without a physical change only after the source validation and CAS checks. Case-only renames work only where the new spelling is a distinct absent path; on case-insensitive filesystems use a different destination or consult the operator. The server uses a managed filesystem move under the exclusive project guard, not a client-side create/delete sequence. It does not guarantee crash-atomic moves on all filesystems. A failed or cancelled move may leave empty destination directories.

On `CONFLICT`, reread and reconcile the source within the original project. On `ALREADY_EXISTS`, inspect the destination; do not overwrite it or delete it to bypass the refusal. On `PROJECT_MISMATCH` stop. After an uncertain outcome, check **both** paths and the expected project UUID/hash before considering any further mutation; an absent source alone does not prove success. Do not automatically retry with a new source or destination.

## Deletion and uncertain outcomes

`delete_memory(context_id, expected_project_id, expected_content_hash, path)` deletes one exact file after verifying the expected project and raw-byte CAS. Obtain explicit user approval for the **named file** and intended loss; then ensure the exact target, project UUID and current full-file hash are known from `read_memory`. Reconcile a changed target and confirm again if the authorized deletion would now remove materially different content. Refuse ambiguous bulk deletion or unapproved reorganization. Project deletion is a distinct single destructive administrative call and permanently removes all notes and bindings; approval must identify the actual target project UUID.

If a call times out, the client disconnects, or confirmation is ambiguous, **do not assume success or failure and blindly repeat** a creation, replacement, patch, move, or deletion. Where possible, reread the exact path or list in the same context, verify the original project UUID, and check the visible state and discuss ambiguity before further mutation. A changed or unavailable binding prevents verification of the original target. Failure to verify means the outcome remains unknown.

Manual edits, bulk imports, backup and restore of the private `/data` volume are **operator tasks performed only when the service is fully stopped**. Do not suggest editing service storage concurrently with a running service.

## Durable documentation

Store confirmed findings, constraints, decisions with rationale, meaningful open issues, and useful investigation checkpoints in English. Relevant unresolved hypotheses may be recorded **clearly as provisional**, not as accepted facts. An agent may not independently replace a previously accepted architectural decision with a newly suggested one.

Prefer smaller, topic-oriented notes over a growing single document when no user convention exists. Never force a project plan, an ADR methodology, metadata tags, or a repository layout as a prerequisite to using memory.
