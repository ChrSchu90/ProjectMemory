# Project Memory client skills

This repository's `skills/` directory is the **maintained source** for the portable Project Memory skill, shared technical references, and client-specific installation guidance and instructions. Its client folders are not self-contained standalone packages. This source layout does **not** change the Project Memory MCP server or configure any connection, credential, project, or binding.

## Client coverage

| Client | Source directory |
| --- | --- |
| ChatGPT Web | `clients/chatgpt-web/` |
| Codex | `clients/codex/` |
| Claude Web | `clients/claude-web/` |
| Claude Code | `clients/claude-code/` |
| Hermes Agent | `clients/hermes/` |
| OpenCode | `clients/opencode/` |

These are source files, not installed client integrations. The entrypoint behavior is portable across agents that can use the skill and MCP schemas; client-specific metadata and installation guidance remain separate. A working integration requires a separately configured MCP connection, correct context bindings, and verification of client permissions and network protection.

## Maintained source structure

```text
skills/
├── README.md
├── build-skills.sh
├── common/
│   ├── SKILL.md
│   ├── assets/icon.svg
│   ├── instructions/AGENTS.md
│   └── references/
└── clients/
    ├── chatgpt-web/
    │   ├── agents/openai.yaml
    │   └── instructions/
    ├── codex/
    │   ├── agents/openai.yaml
    │   └── INSTALLATION.md
    ├── claude-web/
    │   ├── INSTALLATION.md
    │   └── instructions/
    ├── claude-code/
    │   ├── INSTALLATION.md
    │   └── instructions/CLAUDE.md
    ├── hermes/
    │   ├── frontmatter.yaml
    │   ├── INSTALLATION.md
    │   └── instructions/HERMES.md
    └── opencode/
        └── INSTALLATION.md
```

### Shared skill and references

Maintain the complete portable skill in [`common/SKILL.md`](common/SKILL.md), with its standard `name` and `description` frontmatter. Maintain each technical reference **once** in `common/references/`. These files specify the 15 public MCP operations, the `1.0` result envelope, exact context routing, lexical ripgrep search, Markdown file lifecycle, CAS updates, error handling, optional note structure, safety and Git-origin identity. The main text and description are identical in every distribution. Context selection depends on the task environment, not the agent brand.

Client folders contain only client-specific metadata, installation guidance or instructions. Hermes' additional YAML fields are kept in [`clients/hermes/frontmatter.yaml`](clients/hermes/frontmatter.yaml) and inserted into its packaged frontmatter. Codex and OpenCode share [`common/instructions/AGENTS.md`](common/instructions/AGENTS.md), which is included in both packages as `instructions/AGENTS.md`.

Run `bash skills/build-skills.sh` from the repository root to assemble standalone ZIPs under `skills/dist/`. The helper copies the common entrypoint and its local `references/` directory, adds the relevant client metadata and instructions, and checks the archives. The common entrypoint already uses package-local links, so no link rewriting is needed. Do not install a client source folder alone.

The shared icon is available under `common/assets/icon.svg`; include it in clients that support it when packaging.

For another compatible agent, install the standalone `project-memory` skill with its local `references/` directory using that agent's skill discovery mechanism. Use the agent's corresponding instruction file or settings; OpenAI-specific `agents/openai.yaml` is only relevant to agents that support it. Reusing a skill does not establish live compatibility: verify the actual MCP tool discovery, context selection and approval behavior in the target agent.

## Client instructions and installation

### ChatGPT Web

Use the [common skill](common/SKILL.md), [`agents/openai.yaml`](clients/chatgpt-web/agents/openai.yaml), [global instructions](clients/chatgpt-web/instructions/GLOBAL-INSTRUCTIONS.md), and [project instructions](clients/chatgpt-web/instructions/PROJECT-INSTRUCTIONS.md). A standalone skill archive must include local copies of the references and any supported assets. Copy the entire global and project instruction files into the corresponding settings, preserving any existing unrelated instructions. Before using memory, replace the example primary `Memory context ID` with the exact registered, bound key (`chat:` or a deliberately chosen `git:` key), replace or remove the example associated Git IDs, and ensure the intended bindings exist. Listing a Git key does not establish a binding or replace the primary context.

### Codex

Use the [common skill](common/SKILL.md), mergeable [shared `AGENTS.md` section](common/instructions/AGENTS.md), and [installation guidance](clients/codex/INSTALLATION.md). Select the exact repository from an unambiguous fetch `origin`; `local:` may be used only when there are no remotes and it is already explicitly configured and bound.

### Claude Web

Use the [common skill](common/SKILL.md), [account-wide instructions](clients/claude-web/instructions/GLOBAL-INSTRUCTIONS.md), [project instructions](clients/claude-web/instructions/PROJECT-INSTRUCTIONS.md), and [installation guidance](clients/claude-web/INSTALLATION.md). Copy the complete instruction files as for ChatGPT Web, replacing the example IDs before use. Claude's Skills and remote MCP connector are configured separately. A remote cloud connector must be effectively protected; no connection is set up by this source.

### Claude Code

Use the [common skill](common/SKILL.md), mergeable [`CLAUDE.md` section](clients/claude-code/instructions/CLAUDE.md), and [installation guidance](clients/claude-code/INSTALLATION.md). Git context derivation follows the same rules as other repository-oriented agents; the installation paths differ.

### Hermes Agent

Use the [common skill](common/SKILL.md), the optional mergeable [`HERMES.md` project instructions](clients/hermes/instructions/HERMES.md), and [installation notes](clients/hermes/INSTALLATION.md). Hermes uses the active repository's verified Git fetch `origin` for coding tasks, with tightly constrained explicit identities for other task contexts. Do not replace Hermes' global `SOUL.md` with project instructions. The source does not install or verify a Hermes-to-MCP connection. Check actual tool discovery, permissions, and network protection in the target environment.

### OpenCode

Use the [common skill](common/SKILL.md), mergeable [shared `AGENTS.md` section](common/instructions/AGENTS.md), and [OpenCode installation guidance](clients/opencode/INSTALLATION.md). OpenCode uses the same verified Git identity and memory behavior as other repository-oriented agents. The installation guide describes skill discovery paths and protected remote MCP configuration for both OpenCode V1 and V2. Verify the actual client's tools and permissions before use.

## Universal behavior and boundaries

- **No mandatory project methodology:** The skill never requires a planning document, an ADR system, fixed folders, frontmatter, note UUIDs, or a particular project structure. `note-conventions.md` suggests concise topic-oriented Markdown when users do not provide a preference.
- **No conversation language restrictions:** Source instructions/manuals are in English, and clients are guided to write **new or revised durable Project Memory note prose in English**. Technical identifiers and relevant quotations retain their exact spelling. The user may speak any language.
- **Memory handling:** Retrieve relevant context proactively. Save confirmed durable facts and explicitly labeled worthwhile hypotheses. Search before creating; perform full-file updates using the `content_hash` from a complete read as `expected_content_hash`. Do not reread automatically just before each update, but reread and reconcile after conflicts. Obtain explicit approval for deletion, project/context administration, bulk restructuring, and changes to established decisions. Respect real client permissions, including the destructive annotation on `update_memory`.
- **Routing is not access control:** Exact case-sensitive `chat:`, `git:`, and `local:` selectors require existing explicit bindings. Never guess, case-fold, alias, auto-register, or implicitly switch contexts. Unknown contexts fail closed.
- **Source-only status:** These files do not establish a live MCP connection. The service uses bounded lexical ripgrep search, **not** semantic search or reranking. Check real client permissions, context isolation, and protected network access before relying on an integration.

## Repository source and distribution

The `skills/` directory is the maintained source. The release packaging helper creates client-specific `ProjectMemory-skill-<client>.zip` archives in the ignored `skills/dist/` directory. Each ZIP contains a top-level `project-memory/` skill folder with its entrypoint, local references, client instruction files, and supported agent metadata/assets. The GitHub workflow runs the same helper during the build and attaches all six ZIPs alongside the server archives when creating an eligible tagged release. The generated ZIPs are distribution files, not connected or verified client installations.

The source includes English documentation and instruction files, but users may customize their local instructions. It cannot enforce how users install, alter, or run their own agent configuration. No real account, live MCP or system privileges are implied.
