# Context identity and routing

## Exact identity is mandatory

Every project-scoped memory call requires a configured, **exact, case-sensitive** `context_id`. The current service accepts only these lowercase namespace prefixes:

- `chat:` for an explicitly named chat/client project context.
- `git:` for an explicitly identified repository context.
- `local:` for an explicitly registered workspace with **no Git remotes**, when the client can establish that condition.

The suffix contains 1-255 visible ASCII characters. Preserve the **entire** supplied value, including suffix case, punctuation, and path case. Do not trim, case-fold, transliterate, silently repair, synthesize, or translate an incoming context ID. `chat:MyProject` and `chat:myproject` are different keys. The server does not canonicalize an already supplied key.

A registered binding maps one exact context key to one server-issued internal project UUID. Multiple different keys can explicitly bind to the **same** project UUID; this is a many-to-one configuration, not a way to infer or create aliases. Project UUIDs identify administration targets and pin the intended project for memory mutations, whereas note identity is an exact project-relative Markdown path.

## Explicit project or chat context

1. Read the exact primary **Memory context ID** from the active project instructions. When the active instructions require a primary key, do not switch to Git derivation if that key is missing. For a non-repository session without such project instructions, use a `chat:` key only when deliberately and unambiguously assigned to the task by the user or active configuration.
2. Use it for `list_memories`, `search_memories`, `read_memory`, `create_memory`, `update_memory`, `patch_memory`, `move_memory`, and `delete_memory` throughout that task.
3. Normally use a pre-registered, bound `chat:` identity. An explicitly selected and bound `git:` identity is also allowed when the active instructions deliberately designate that exact key.
4. Do **not** derive a chat context from a visible project title, subject of conversation, saved assistant preference, document title, attached repository, or a Git identity merely listed as an associated repository.
5. If the identity is missing, still a template placeholder, invalid, ambiguous, or unbound, stop affected **scoped memory operations**. Continue the user's main task without memory if feasible and explain that the binding must be set up by an authorized operator.

**Illustrative template values only, not registered or bound identities:**

```text
Memory context ID: chat:MyProject
Associated repository contexts:
  git:github.com/SomeUser/Repo1
  git:github.com/SomeUser/Repo2
```

These three illustrative values may be independently bound to one internal project, but listing them neither establishes bindings nor authorizes switching away from the explicitly selected primary web-chat context.

Use `resolve_context(context_id)` for read-only routing diagnostics when the tool is available; a separate resolve call is not required before each memory operation because the server revalidates on access. Successful memory results include `project_id`, even for empty lists and searches. Keep that UUID associated with the original context and use it as `expected_project_id` for all five memory mutations; for update, patch, move and delete use the UUID from the read of the intended source note. `list_context_bindings` is also read-only administration; its output must never become an excuse to select another project by guesswork.

## Repository-oriented coding clients

These rules apply when acting on an actual Git checkout as a repository-oriented agent, not as an implicit fallback from a configured chat context:

- Identify the actual working repository and inspect its **fetch** `origin` remote. Require an unambiguous remote identity; do not take a remote for a different workspace repository.
- Follow [Git identity](git-identity.md) for safe derivation: lowercase the DNS hostname only; preserve the case of the repository path. The resulting exact identity must match an explicitly registered binding.
- Do not derive identity from a folder name, display name, push-only remote, remembered mapping, or assumed Git provider convention.
- Use `local:` only when **no Git remotes exist**, the operator has explicitly provided the local key, and that key is registered and bound. A missing or ambiguous `origin` in a repository that has remotes is not permission for a `local:` fallback.

Do not apply Git URL canonicalization to an **already provided** `context_id`; the server treats it as an opaque exact key. For multi-repository work, keep paths, project UUIDs, hashes and results associated with their original context. Re-evaluate identity on repository or project changes. If a binding is known or suspected to have changed during a task, stop the pending mutation and confirm the intended target before preparing any new operation. `expected_project_id` is checked against the active route under the project write guard; file CAS alone does not pin a project UUID. A UUID cannot replace the bound context or detect an intervening reassignment back to the same project.

## Trust and failures

`context_id` is **routing metadata only**, not proof of caller identity, project entitlement, or authorization. The expected project UUID is a routing precondition, not authentication or authorization either. The service assumes protected access to a trusted personal deployment; application-level per-user or per-project permission checks are not provided by a context string.

Renaming a project with explicit approval changes only its display name, not its UUID, storage or context bindings. An archived project rejects ordinary memory operations. Errors such as `INVALID_CONTEXT`, `CONTEXT_UNBOUND`, `PROJECT_MISMATCH`, `PROJECT_ARCHIVED`, `PROJECT_BLOCKED`, and `PROJECT_NOT_FOUND` are not permissions to probe other IDs. Do not auto-create projects, bind contexts, unbind an existing context, or move it to another project. Explicit project/context administration is separate from scoped memory access: read-only diagnostics can be used when relevant, and mutations require target-specific approval. A missing active memory context does not prevent an independently authorized administrative request.
