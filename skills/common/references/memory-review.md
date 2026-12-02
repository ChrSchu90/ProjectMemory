# Memory review and consolidation

Improve the quality, consistency, and retrievability of existing project knowledge. Respect the user's organization and all existing context, mutation, and approval requirements.

## When to review

- During normal project work, address relevant issues in encountered notes without expanding the task into a general cleanup.
- Perform a broader memory review when explicitly requested by the user.
- Treat a review request as read-only unless the user also authorizes corrections or consolidation.

## Review workflow

1. Establish the exact project context and requested review scope.
2. Use `list_memories` to inventory relevant notes and `search_memories` to identify related content.
3. Read the relevant notes and compare their claims with each other and available authoritative evidence.
4. Identify confirmed issues and distinguish them from suspected problems.
5. Report findings with exact note paths, supporting evidence, and proposed corrections.
6. Apply authorized changes using the standard mutation, conflict-handling, and approval rules. Verify actual tool outcomes.

## Review criteria

- **Accuracy:** Incorrect or outdated statements that contradict verified current evidence. Age alone does not make knowledge obsolete.
- **Duplication:** Repeated knowledge that creates unnecessary maintenance or inconsistent copies.
- **Consistency:** Conflicting facts, decisions, or recommendations whose relationship or status is unclear.
- **Uncertainty:** Hypotheses, assumptions, or proposals presented as confirmed facts or accepted decisions.
- **Relevance:** Transient information, redundant logs, or obsolete details with no lasting value.
- **Retrievability:** Unclear filenames, vague headings, inconsistent terminology, or unrelated topics combined in one note.
- **Organization:** Unnecessarily fragmented or oversized notes and broken references to related notes.

## Consolidation rules

- Prefer improving existing notes over creating additional summaries or duplicates.
- Preserve unique useful information, relevant evidence, decision rationale, and meaningful history.
- Read all affected content before consolidating information across notes.
- Do not silently resolve uncertain contradictions or change established decisions.
- Obtain explicit approval before deleting or moving notes, removing significant content, broadly restructuring the collection, or changing established decisions.
- When consolidating multiple notes, verify that retained information has been successfully preserved before performing any approved deletion.
- Do not impose mandatory folders, metadata, tags, or note templates.

## Review results

Report the reviewed scope, confirmed findings, unresolved questions, proposed changes, completed authorized changes, and relevant limitations.

Do not claim an exhaustive review when notes could not be inspected or tool limits prevented complete coverage. If no meaningful issues are found, leave the existing knowledge unchanged.