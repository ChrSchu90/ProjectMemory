# Searching Project Memory

## Contents

- [Search strategy](#search-strategy)
- [Inputs and option groups](#inputs-and-option-groups)
- [Output projections](#output-projections)
- [Limits, errors, and completeness](#limits-errors-and-completeness)

## Search strategy

Project-scoped lexical search of eligible Markdown via bounded read-only `rg` (PATH, >=15.2.0 with PCRE2, internal JSONL). No embeddings, semantic ranking, graph, index or shell. Defaults: case-insensitive literal, `lines` view.

Start with meaningful query, alternate English wording/identifiers/acronyms/synonyms; translate search terms as appropriate, not conversation. Use `list_memories` for navigation/unfamiliar terminology, existing overview for topics/links. Many hits: `output.view: files` yields candidate paths once; read relevant notes. Use `counts` for quantities, not relevance. True empty: try alternative terms/broader eligible scope. Read authoritative matches with `read_memory`, not clipped excerpts.

## Inputs and option groups

```json
{
  "context_id": "chat:MyProject",
  "query": "authentication",
  "match": { "syntax": "literal", "case": "ignore" },
  "files": { "include": ["**/*.md"] },
  "output": { "view": "lines", "before": 1, "after": 2, "limit": 20 }
}
```

Illustrative unbound context only; never submit placeholders. Only `context_id` and `query` required. Add options as needed, e.g. `match.alternatives: ["bearer token", "access control"]` (OR, not AND) and `output.view: files` to find candidate notes.

Top-level fields:

| Field | Meaning |
| --- | --- |
| `context_id` | Required, exact bound key. |
| `query` | Required, nonblank pattern (at most 512 UTF-16 code units; no control characters). |
| `folder` | Optional exact subtree, empty string by default. |
| `file` | Optional exact `.md` file path, exclusive with nonempty `folder` and nondefault directory filters. |
| `match` | Optional pattern controls below. |
| `files` | Optional directory filtering controls below. |
| `output` | Optional result projection and pagination below. |

**`match` options** (omitted values are defaults):

| Name | Values / default | Notes |
| --- | --- | --- |
| `syntax` | `literal` (default), `regex` | Literal is the straightforward default. |
| `engine` | `default` (default), `pcre2` | Explicit PCRE2 only with regex; for lookaround or backreferences. |
| `case` | `ignore` (default), `sensitive`, `smart` | Ripgrep smart-case behavior when requested. |
| `boundary` | `any` (default), `word`, `line` | Match anywhere, whole word, or whole line. |
| `alternatives` | Up to 8 OR patterns | Same pattern rules and matching options; max 512 characters each. |
| `invert` | `false` (default) or `true` | Select nonmatching records; incompatible with `multiline=true`. |
| `multiline` | `false` (default) or `true` | Regex only. Use escaped newline expressions where needed. |

**`files` options**:

| Name | Default | Notes |
| --- | --- | --- |
| `include` | Absent | Up to 8 include globs (OR), each at most 256 characters. |
| `exclude` | Absent | Up to 8 exclude globs; exclusion wins. |
| `max_depth` | `16` | Range 1-16 relative to the selected folder. |
| `include_hidden` | `true` | Only eligible addressable files. Dot-prefixed path components remain invalid memory addresses. |
| `respect_ignore_files` | `false` | Opt into selected `.gitignore`, `.ignore`, `.rgignore` files from the search directory. |

**`output` options**:

| Name | Default | Notes |
| --- | --- | --- |
| `view` | `lines` | `lines`, `files`, or `counts`. |
| `before` / `after` | `0` / `0` | 0-8 context lines each; only valid for `lines`. |
| `offset` | `0` | 0-100000, after sorting/projection. |
| `limit` | `50` | 1-200 projected rows per page. |
| `max_hits_per_file` | Unset | Optional cap of 1-1000 **match records per file**, before projection. |

The service validates glob patterns and incompatibilities. Do not pass CLI flags, `rg` commands, raw JSONL, shell expressions, unsafe paths, unrecognized fields, or obsolete legacy pagination fields.

## Output projections

All three views share `data.project_id`, `view`, `offset`, `limit`, `has_more`, and `limited_by_request`:

- **`lines`**: `data.matches` contains objects with `path`, `line`, `end_line`, `excerpt`, `excerpt_truncated`, `submatches`. Each submatch has `start_byte` and `end_byte` as half-open byte offsets **within the original UTF-8 match record**, not absolute file byte offsets. `data.context` contains deduplicated surrounding lines (`path`, `line`, `text`, `truncated`) for this page when requested.
- **`files`**: `data.files` contains matching project-relative path strings, sorted for pagination.
- **`counts`**: `data.counts` contains `{path, records, occurrences}`. `records` counts matching records; `occurrences` counts individual submatches, which may differ. If `max_hits_per_file` is set, counts reflect the retained records, not all possible hits.

`has_more`: more eligible projected rows; `limited_by_request`: per-file cap discarded hits (even `has_more=false` then not exhaustive). Live pages, not snapshots; concurrent writes can alter results. Require same UUID across pages/related reads; stop on change. Advance `offset` by actual row count, same query/options; never silently combine changed queries.

## Limits, errors, and completeness

Bounded scope/path/Markdown selection, four global slots, 20-second deadline including admission. Traversal: 4096 inspected entries, 10 seconds, 16 MiB inspected candidate bytes (including inspected ineligible files). Files over 1 MiB or invalid UTF-8/NUL excluded. Empty success covers eligible scope only; read complete notes instead of clipped excerpts/context.

`INVALID_ARGUMENT`, `INVALID_PATTERN`, `SCAN_LIMIT`, `SEARCH_TIMEOUT`, `SEARCH_UNAVAILABLE`, `SEARCH_IO`, `SEARCH_PROTOCOL`, `SEARCH_FAILED` are failures, not empty results. For oversized responses reduce `output.limit`/context or use files/counts. Projection and per-file cap occur after match collection; do not reliably reduce scan budget. Include/exclude filters follow initial directory selection, so do not prevent traversal limits. For budget failures use actual `error.details.reason`; narrow appropriately, retry only if justified, never claim incomplete/capped results exhaustive. Search cannot mutate notes or bindings.

### Budget-specific recovery

`error.details` reports `reason`, `limit`, and `unit` on budget failures. The thresholds below are the current production defaults; prefer the actual returned value. A failed operation returns no partial data.

| Reason | Limit | Unit | Recovery |
| --- | ---: | --- | --- |
| `directory_entries` | 4096 | `entries` | Narrow `folder`, reduce `files.max_depth` for search, or select an exact `file`. |
| `directory_scan_time` | 10000 | `milliseconds` | Narrow the directory scope. |
| `candidate_bytes` | 16777216 | `bytes` | Narrow the folder or include/exclude selection, or select an exact file. |
| `ignore_file_bytes` | 65536 | `bytes` | Report the oversized ignore rules; do not bypass them without authorization. |
| `stdout_bytes` | 4194304 | `bytes` | Narrow the search scope or use a more selective pattern. |
| `stderr_bytes` | 32768 | `bytes` | Report the process failure; refer persistent failures to the operator. |
| `record_bytes` | 262144 | `bytes` | Read a known relevant file directly (use optional byte pagination when needed), or narrow the pattern/scope. |
| `records` | 20000 | `records` | Narrow the scope or pattern. |
| `submatches` | 16384 | `submatches` | Use a more selective pattern or narrower scope. |
| `context_lines` | 20000 | `lines` | Reduce `output.before`/`output.after`, or narrow the scope/pattern. This is the maximum number of distinct (path, line number) pairs collected for context, including match lines, across the search. Returned context is only the requested page projection. |
| `deadline` | 20000 | `milliseconds` | Narrow the scope, or retry if temporary contention is plausible; the deadline includes slot and project-lock admission. |

All reasons except `deadline` use `SCAN_LIMIT`; `deadline` uses `SEARCH_TIMEOUT`. The stdout and record-count budgets are cumulative over the search's ripgrep invocations, whereas stderr and individual record-size budgets apply per process or record. Directory entry and scan-time reasons also apply to `list_memories`. Never treat a budget error as a successful empty result.
