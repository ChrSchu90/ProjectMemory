# Durable note conventions

Apply quality requirements when creating or revising notes; organization/format defaults yield to user conventions. These are agent guidance, not server schema or a project-management method. Never restructure solely for conformity.

## Language and quality

- Write new/revised persistent prose in **English**, regardless of chat language. Preserve exact code, identifiers, repository names/paths, commands, APIs, error text and relevant quotations. No wholesale translation of historical notes without explicit approval; otherwise revise only intended content.
- Use precise terminology and natural synonyms/acronyms for lexical retrieval, not artificial keyword lists or repetition.
- Store durable reusable knowledge, not conversation history or routine activity. Make notes self-contained: essential finding/current state, relevant context/components/constraints, useful technical details, reasoning, evidence, meaningful open issues and reusable investigation checkpoints. Avoid vague conclusions, unexplained prior-work references, entire source copies and raw logs.
- Be concise but sufficient for future work. Update existing knowledge instead of appending duplicates. Put current valid state before clearly marked history (superseded facts/versions/decisions, resolved defects). Keep one authoritative location for frequently changing information; link rather than duplicate values.

## Default organization and format

- One coherent subject per note; stable descriptive English `kebab-case` filenames (e.g. `context-routing.md`), topical folders when useful (`architecture/context-routing.md`, `operations/backup-restore.md`, `investigations/search-limits.md`). Search before creating. Link existing related notes with ordinary relative Markdown links; no invented references or placeholder notes.
- When independent topics make a note unwieldy, propose or create focused notes as appropriate, subject to approvals. No fixed folder structure.
- Begin new notes with a descriptive Markdown title and concise self-contained essential knowledge. For complex topics add meaningful headings as useful: Summary; Confirmed findings/behavior; Decisions and rationale (constraints/trade-offs); Evidence and verification (sources/versions/results/methods); Open questions (labeled hypotheses/pending checks); Related notes. A title and paragraph may suffice. No empty sections, arbitrary tags, mandatory frontmatter or placeholders.

## Evidence and uncertainty

Distinguish verified facts, accepted decisions, observations, hypotheses and proposals; explicitly label unverified findings provisional. Never invent citations, test/execution results or acceptance statuses. Include relevant known paths, dates, versions and validation evidence for reproducibility. Record accepted decisions with reasons/constraints; distinguish observed symptoms, confirmed causes, applied solutions and actual verification. For explicit supersession retain meaningful rationale and current decision. Preserve unresolved questions without declaring confirmed defects.

## Planning and development progress

Maintain a planning note or established planning document when persistent planning/progress tracking is requested or an existing plan is relevant to ongoing work.

- Prefer one authoritative plan per scope; reference existing repo plans/issue trackers and retain only useful additional knowledge. Keep scope, accepted milestones, meaningful progress, blockers and next steps understandable across sessions.
- Distinguish proposals from accepted plans, implementation from verification, technical completion from user acceptance/release approval. Use user status conventions or clear labels: Proposed, Planned, In progress, Blocked, Implemented (unverified), Verified, Deferred, Cancelled.
- Record meaningful status changes from actual evidence, with verification scope and known date/version/commit. Never invent progress or infer verification from implementation reports. Stored progress is last known state; reconcile authoritative evidence before current-status claims.
- Update relevant existing plans when completed work, defects, blockers or approved decisions materially affect them; reopen completed work when invalidated. Keep plans consistent with relevant notes; reference detailed decisions/investigations/verification rather than duplicate them. Preserve scope-change/supersession rationale; approval required to change established decisions.
- No new progress note per session or routine activity without lasting value. No required persistent plan, milestone format, task tracker, status schema or separate progress note.

## Optional overview

For larger projects use an existing equivalent note or concise overview (e.g. `overview.md`) when it adds lasting value: purpose, key concepts, terminology and links to relevant existing notes. Avoid duplicated details/exhaustive index. No required filename or overview.

## Before saving

Check accuracy, relevance, comprehensibility, scope, retrievability, uncertainty/decision status, preservation of unrelated valid content and absence of secrets/needless duplicates. When findings or approved changes affect other relevant notes, inspect and reconcile within authorized scope; prefer links over copies. Report remaining inconsistency if related update fails. Avoid unrelated formatting changes or reorganization. No forced ADRs, formal planning documents, folders, decision records or management methodology.
