# Context identity and routing

## Exact identity

Every scoped call requires the exact case-sensitive `context_id`: lowercase `chat:`, `git:` or `local:` prefix followed by 1-255 visible ASCII characters. Preserve the entire supplied key (including suffix/path case and punctuation); never trim, case-fold, transliterate, repair, synthesize or translate it. `chat:MyProject` and `chat:myproject` are distinct. The server does not canonicalize supplied keys.

One exact active binding maps to one internal project UUID; multiple explicitly registered keys can map to that UUID, not inferred aliases. UUID pins mutations; notes use exact relative Markdown paths. Neither context nor UUID authenticates callers or grants project permissions in this protected single-user deployment.

## Explicit project/chat routing

- Use only the active instructions' primary `Memory context ID` for all eight memory tools: normally a bound `chat:`, or a deliberately designated bound `git:`. If a required primary is missing, do not derive Git identity instead. Outside repository work without such instructions, use a `chat:` key only if explicitly and unambiguously assigned to the task by the user or active configuration.
- Never derive context from a project/document title, chat subject, saved preference, attached repository or associated Git ID. A missing, placeholder, invalid, ambiguous, unbound or inaccessible identity stops affected scoped operations; continue the main task without memory when feasible and explain the required operator configuration.

Illustrative unbound values only:

```text
Memory context ID: chat:MyProject
Associated repository contexts:
  git:github.com/SomeUser/Repo1
  git:github.com/SomeUser/Repo2
```

Listing these values neither establishes bindings nor authorizes switching from the primary context. They may independently bind to the same project.

## Repository agents

Only when acting on an actual checkout outside explicit project/chat routing, inspect the task repository's unambiguous **fetch** `origin` per [Git identity](git-identity.md). Lowercase DNS hostname only; preserve repository path case. No derivation from folder/display name, push remote, remembered mapping or assumed host equivalence. Use explicitly supplied and bound `local:` only when there are no Git remotes; missing/ambiguous origin with remotes is not a local fallback. Never canonicalize an already supplied context ID.

Establish each repository's context independently; keep paths, results, UUIDs and hashes associated with it and re-evaluate on task changes. On known/suspected reassignment, stop pending mutation and confirm target before any new operation. The server revalidates UUID under the write guard before file access; file CAS alone does not pin project identity. UUID cannot replace context or detect intervening reassignment back to the same project.

## Resolve and administer

`resolve_context(context_id)` inspects a known active binding, project status and complete project-local bindings; no routine resolve is required before each memory call. Every successful memory result, including empty list/search, supplies `project_id`. Use same-context observed UUID for all five memory mutations; update/patch/move/delete require the UUID from the intended note's read.

All administrative mutations require explicit target-specific approval. Existing-project changes require a known binding and verified UUID; create with the initial binding, add others via an existing key, add replacement before unbinding the last active key. Archived projects refuse ordinary memory but remain administrable through active bindings; missing/invalid/unbound/blocked context stops affected memory operations. Never auto-create or change bindings. See [MCP interface](mcp-interface.md) and [Errors](errors.md).
