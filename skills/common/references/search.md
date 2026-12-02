# Searching Project Memory

## Contents

- [Search strategy](#search-strategy)
- [Inputs and option groups](#inputs-and-option-groups)
- [Output projections](#output-projections)
- [Limits, errors, and completeness](#limits-errors-and-completeness)

## Search strategy

`search_memories` performs **project-scoped lexical full-text search** over eligible ordinary Markdown files. It is implemented by a bounded read-only ripgrep (`rg`) subprocess resolved through the server's `PATH`, using an internal JSONL stream. The server requires ripgrep 15.2.0 or later with PCRE2 support. It does **not** provide embeddings, semantic search, reranking, a note graph, an index service, or an arbitrary command shell.

Start simply with `context_id` and a meaningful `query`; the defaults use **case-insensitive literal** matching and a `lines` view. Search for alternate English wording, identifiers, acronyms, and relevant synonyms; translate natural-language search terms as appropriate without changing the user's communication language. Use `list_memories` when filename navigation is more effective or when unfamiliar project terminology makes focused searches difficult. If an overview note exists, use it to identify relevant topics, search terms, and related notes. When a query returns too many matches, request `output.view: files` to identify candidate notes once per path, then read only relevant ones. Use `counts` for quantitative questions, not as a relevance score. When a query returns no matches, try useful alternative terms or a broader eligible scope before concluding no relevant note exists. Read authoritative matches through `read_memory` rather than treating clipped excerpts as complete documents.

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

**Illustrative input only:** `chat:MyProject` is an unbound example, not an asserted working connection. Do not submit a placeholder as an actual context. The basic call needs only `context_id` and `query`; omit optional groups unless they help. For a topic with multiple names, set `match.alternatives` to additional terms (OR, not AND). For example, a query of `authentication` with `alternatives: ["bearer token", "access control"]` and `output.view: files` finds candidate note paths without returning every matching line.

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

`has_more` means there are additional **eligible projected rows** beyond this page. `limited_by_request` means the per-file record cap discarded matches; a page with `has_more=false` is **not** necessarily exhaustive if this flag is true. Paging queries are live and are not immutable snapshots: concurrent authorized writes may change results between pages. Require the same project UUID across pages and subsequent related reads; stop if the project changes. When more rows are needed, advance `offset` by the number of rows actually returned for the same query and options; avoid silently combining changed queries or treating pages as a stable snapshot.

## Limits, errors, and completeness

Search is bounded by project scope, exact path validation, Markdown-only selection, file-size and scan budgets, a twenty-second deadline (including search admission), and four concurrent search slots. The source currently limits full scan traversal to 4,096 inspected directory entries, a ten-second directory scan budget, and 16 MiB of inspected candidate bytes (including inspected files that are ineligible). Individual Markdown files exceeding 1 MiB or containing invalid UTF-8/NUL bytes are not searchable. Therefore even a successful empty result only describes eligible files within the requested scope. Excerpts and context lines may be clipped; always use `read_memory` for complete content.

`INVALID_ARGUMENT`, `INVALID_PATTERN`, `SCAN_LIMIT`, `SEARCH_TIMEOUT`, `SEARCH_UNAVAILABLE`, `SEARCH_IO`, `SEARCH_PROTOCOL`, and `SEARCH_FAILED` are tool failures, **not** proof of an empty search result. For oversized responses, reduce `output.limit` or context lines, or use `output.view: files` or `counts`. Output projection and `max_hits_per_file` are applied after collecting matches; they do not reliably reduce the scan budget. For `SCAN_LIMIT` or `SEARCH_TIMEOUT`, use `error.details.reason` to select an appropriate recovery step (see below). Include/exclude filters can reduce candidate text search but are applied after the initial managed directory selection, so they do not prevent a directory traversal limit. Retry only when appropriate. Never imply an incomplete scan or a capped result is exhaustive. Read-only search cannot change any Markdown file or create a binding.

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
