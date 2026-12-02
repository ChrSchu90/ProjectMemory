# Durable note conventions

Follow the quality requirements in this document when creating or revising persistent notes. Apply the default organization and formatting conventions unless the user has established different conventions.

These rules guide agent behavior. They are not a server-enforced schema or a project-management methodology. Do not restructure existing notes merely to conform to these defaults.

## Language and precision

Write all **new and revised persistent memory prose in English** irrespective of the conversation language.

Keep code, exact identifiers, repository names and paths, commands, APIs, original error text, and relevant literal quotations unchanged. Do not silently translate entire historical collections; adapt only material being intentionally revised.

Use precise, unambiguous terminology. Include meaningful synonyms, alternative names, and acronyms naturally where they improve lexical retrieval. Avoid artificial keyword lists and unnecessary repetition.

## Content quality

- Record durable, reusable project knowledge rather than conversation history or routine activity.
- Make each note understandable without access to the original conversation. Include the relevant context, affected components, and important constraints.
- State the essential finding or current knowledge directly. Avoid vague conclusions and unexplained references to previous work.
- Preserve relevant technical details, reasoning, and evidence without duplicating entire source documents or raw logs.
- Keep notes concise but sufficiently complete to support future work.
- Update existing knowledge instead of repeatedly appending equivalent findings or creating redundant notes.
- Present the current valid state before historical context. Clearly identify superseded facts, previous versions, resolved defects, and outdated decisions as historical.
- Maintain one authoritative location for frequently changing information. Reference it from related notes instead of duplicating its current values.

## Default organization

- Keep one coherent subject per note.
- Choose stable, descriptive English filenames in `kebab-case` for new notes, for example `context-routing.md` or `backup-restore.md`.
- Use topical folders where they improve navigation, for example `architecture/context-routing.md`, `operations/backup-restore.md`, or `investigations/search-limits.md`.
- Search for suitable existing notes before creating new ones.
- Use ordinary Markdown relative links to existing related notes when useful. Do not invent references or create placeholder notes.
- When independent subjects make an existing note unwieldy, propose or create focused notes as appropriate, respecting the applicable approval requirements.

No specific folder structure is required.

## Default note structure

Start new notes with a descriptive Markdown title followed by a concise, self-contained statement of the essential knowledge.

For more complex topics, organize supporting information under meaningful headings. Include the following elements when applicable:

- **Summary:** Essential knowledge and relevant context.
- **Confirmed findings or behavior:** Established facts and observations.
- **Decisions and rationale:** Accepted decisions, reasons, constraints, and relevant trade-offs.
- **Evidence and verification:** Relevant sources, versions, observed results, or validation methods.
- **Open questions:** Unresolved issues, explicitly labeled hypotheses, or pending verification.
- **Related notes:** Useful references to existing notes.

Use only the elements that add value. A short note may consist of a title and a single paragraph. Do not create empty sections, arbitrary tags, mandatory frontmatter, or placeholder content.

### Illustrative example

```markdown
# Context Routing

## Summary
The memory service routes operations using an exact bound context ID.

## Confirmed Behavior
- Context IDs are case-sensitive.
- Missing bindings do not trigger project creation or fallback.

## Rationale
Explicit routing prevents accidental cross-project selection.

## Open Questions
- Confirm how routing errors are presented by the installed agent.

## Related Notes
- [Memory Operations](../operations/memory-operations.md)
```

This example is not a required template, confirmed live-client result, or evidence that the referenced file exists.

## Represent evidence and uncertainty

- Clearly distinguish verified facts, accepted decisions, observations, hypotheses, and proposals.
- Explicitly label unverified findings as provisional. Never present an assumption or recommendation as an established fact.
- Record relevant known source paths, dates, versions, or validation evidence when needed to establish or reproduce a finding.
- Never invent citations, test results, execution outcomes, or acceptance statuses.
- Record accepted decisions together with their rationale and relevant constraints.
- For investigations, distinguish observed symptoms, confirmed causes, applied solutions, and actual verification results.
- When a decision is explicitly superseded, document the current decision and retain meaningful supersession rationale.
- Preserve relevant unresolved questions without presenting them as confirmed defects.

## Planning and development progress

When the user requests persistent planning or progress tracking, or when an existing plan is relevant to ongoing work, maintain a coherent topic-oriented planning note or the user's established planning document.

- Prefer one authoritative plan per related scope. Do not duplicate an existing repository plan, issue tracker, or other authoritative planning source; reference it and retain only useful additional knowledge.
- Keep the current scope, accepted milestones, meaningful progress, unresolved blockers, and relevant next steps understandable across sessions.
- Distinguish proposed work from accepted plans, implementation from verification, and technical completion from user acceptance or release approval.
- Use clear status terminology, such as **Proposed**, **Planned**, **In progress**, **Blocked**, **Implemented (unverified)**, **Verified**, **Deferred**, or **Cancelled**, unless the user has established different conventions.
- Record meaningful status changes based on actual evidence. Include the verification scope and relevant date, version, or commit when known. Do not invent progress or mark work as verified merely because implementation was reported.
- Update the relevant existing plan when completed work, discovered defects, blockers, or approved decisions materially affect it. Reopen previously completed work when new evidence invalidates its status.
- Keep the current plan consistent with relevant knowledge notes. Reference detailed decisions, investigations, and verification evidence instead of maintaining redundant copies.
- Preserve meaningful scope-change and supersession rationale. Obtain explicit approval before changing established decisions.
- Treat stored progress as the last known state, not proof of the current implementation. Reconcile it with available authoritative evidence before making current-status claims.
- Do not create a new progress note for every session or record routine activity without lasting value.

No persistent plan, fixed milestone format, task tracker, status schema, or separate progress note is required for every project.

## Optional project overview

For larger or complex projects, a concise overview note (for example, `overview.md`) can provide a useful entry point.

- Summarize the project purpose, key concepts, terminology, and links to relevant existing notes.
- Prefer an existing equivalent note over creating a duplicate.
- Keep the overview concise and avoid duplicating detailed knowledge or maintaining an exhaustive index.
- Create or update an overview only when it provides lasting value. No specific filename or overview note is required.

## Before saving

Check that the intended note content is accurate, relevant, understandable, appropriately scoped, and searchable. Verify that uncertainty and decision status are represented correctly, unrelated valid information is preserved, and no secrets or unnecessary duplicate content are introduced.

When a finding or approved change affects knowledge recorded in other relevant notes, inspect and reconcile those notes within the authorized scope. Prefer references over duplicated current-state information. If a necessary related update fails, report the remaining inconsistency rather than claiming that knowledge maintenance is complete.

Do not perform unrelated formatting changes or reorganize existing knowledge solely to satisfy these conventions.

## No mandatory workflow

Do not impose formal planning documents, ADRs, fixed folders, decision records, or a specific project-management method. The Project Memory skill guides safe storage, maintenance, and retrieval of durable project knowledge.