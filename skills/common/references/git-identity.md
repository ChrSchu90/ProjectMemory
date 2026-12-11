# Repository context identity for coding agents

Derive a key only for repository-oriented work outside explicit project/chat routing. The service treats exact context IDs as routing selectors, not credentials or authorization; no server normalization or implicit bindings.

## Read-only identification

1. Locate the task repository (`git rev-parse --show-toplevel` for ordinary repositories); verify ownership in nested repos, submodules or worktrees. Use `git -C <repository>` if needed.
2. Inspect remotes with `git remote` and fetch URLs with `git remote get-url --all origin`. Never use `--push`, `remote.origin.pushurl` or another convenient remote. Investigate Git URL rewrites. Failed/unavailable inspection does not prove zero remotes.
3. Require an unambiguous valid fetch origin. Fail closed for distinct multiple fetch destinations, missing origin with other remotes, unsupported transport, uncertain host equivalence or credentials/rewrites that cannot be safely interpreted. Do not change remote configuration.
4. Under a known or explicitly confirmed host/transport equivalence policy, derive `git:<host>[:<nondefault-port>]/<repository-path>`: lowercase DNS hostname only; preserve owner/path case; remove transport/user-info/syntactic trailing `.git` and standard ports. Never invent host aliases, equate forks/renames, fold path case or normalize a supplied `context_id`.
5. Require the exact key registered and bound to the intended project. Each scoped call revalidates routing; optional `resolve_context` diagnoses a known key, never permits fallback or automatic binding.

Illustrative reviewed GitHub equivalences, not registered bindings:

| Fetch `origin` | Context |
| --- | --- |
| `https://github.com/SomeUser/Repo1.git` | `git:github.com/SomeUser/Repo1` |
| `git@github.com:SomeUser/Repo1.git` | `git:github.com/SomeUser/Repo1` |
| `ssh://git@github.com/SomeUser/Repo2.git` | `git:github.com/SomeUser/Repo2` |

Do not assume arbitrary hosts equate transports/ports; clarify uncertain policies, never probe alternate keys. `git:github.com/someuser/repo1` differs even if upstream ignores case. Never echo credential-bearing URLs into output or notes; redact secrets, preserve sanitized identity spelling.

## Local and multiple repositories

Use `local:` only with no configured remotes at all and an operator-supplied stable registered/bound ID. An `upstream`-only repo or invalid/ambiguous `origin` does not qualify. A non-Git folder requires explicit operator identity and applicability confirmation; never guess. `local:MyOfflineWorkspace` is a placeholder, not a folder/branch/task/title-derived default. If conditions fail, continue without memory and explain configuration needs.

Multiple repositories may have distinct registered keys bound to one UUID; this is not aliasing. Select by actual task repository; do not pool results or switch based on topic. Resolve each independently for multi-repo tasks. Origin rename, fork, relocation or namespace changes may require a new key: obtain approval to bind replacement via a known binding before unbinding old key. `bind_context` never retargets existing keys; `unbind_context` preserves notes and cannot remove the last active binding. Never silently repair/guess.

Read-only Git inspection grants no repository mutation, network access or MCP configuration authority. Respect client prompts and repository policies.
