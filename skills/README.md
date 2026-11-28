# Project Memory client skills

This directory maintains one portable `project-memory` skill and client-specific distribution metadata. Use the skill with a separately configured Project Memory MCP connection. Source client folders are not standalone skills.

## Source and distributions

```text
skills/
├── README.md
├── build-skills.sh
├── common/
│   ├── SKILL.md
│   ├── assets/icon.svg
│   ├── references/
│   └── instructions/
│       ├── repository/INSTRUCTIONS.md
│       └── web/
│           ├── GLOBAL-INSTRUCTIONS.md
│           └── PROJECT-INSTRUCTIONS.md
└── clients/
    ├── chatgpt-web/
    ├── codex/
    ├── claude-web/
    ├── claude-code/
    ├── hermes/
    └── opencode/
```

Maintain the [skill](common/SKILL.md), eight technical references and instruction sections once under `common/`. Keep the shared description within 200 characters for broad client compatibility. The main skill text is identical across all clients; [Hermes metadata](clients/hermes/frontmatter.yaml) extends only the packaged frontmatter. Context selection follows the actual task environment, not the agent brand.

Run `bash skills/build-skills.sh` from the repository root to create `ProjectMemory-skill-<client>.zip` archives under the ignored `skills/dist/` directory, or obtain the appropriate archive from a release. Each contains one `project-memory/` folder with `SKILL.md`, local `references/`, mergeable instruction sections and any supported client metadata/assets. The GitHub workflow uses the same builder and attaches the archives to eligible tagged releases. Do not install a client source folder by itself.

| Client | Packaged instruction sections | Installation guidance |
| --- | --- | --- |
| ChatGPT Web | `GLOBAL-INSTRUCTIONS.md`, `PROJECT-INSTRUCTIONS.md` | See below |
| Codex | `AGENTS.md` | [Codex](clients/codex/INSTALLATION.md) |
| Claude Web | `GLOBAL-INSTRUCTIONS.md`, `PROJECT-INSTRUCTIONS.md` | [Claude Web](clients/claude-web/INSTALLATION.md) |
| Claude Code | `CLAUDE.md` | [Claude Code](clients/claude-code/INSTALLATION.md) |
| Hermes Agent | `SOUL.md` | [Hermes](clients/hermes/INSTALLATION.md) |
| OpenCode | `AGENTS.md` | [OpenCode](clients/opencode/INSTALLATION.md) |

The same skill can be used by other compatible agents with the appropriate discovery mechanism, local references and actual MCP tool schemas. Client-specific metadata is optional for agents that do not use it.

## Merge the instruction sections

**The supplied instructions are additions, not complete replacement files.** Copy the entire relevant section into the existing instruction field or active instruction file. Preserve existing user preferences, agent identity, repository rules, and permissions. If updating an earlier Project Memory section, replace only that section; do not append duplicate or conflicting versions. Do not copy a packaged instruction file over an existing configuration.

- **Web clients:** Use the [global section](common/instructions/web/GLOBAL-INSTRUCTIONS.md) in global instructions and the [project section](common/instructions/web/PROJECT-INSTRUCTIONS.md) in the intended project's instructions. Replace the example primary `Memory context ID` with the actual exact bound `chat:` or deliberately selected `git:` key; replace or remove the example associated Git IDs. These do not establish bindings or select an alternative context. For ChatGPT Web, upload the complete ChatGPT Web skill archive and configure the MCP connection separately.
- **Repository-oriented clients:** Copy the [shared section](common/instructions/repository/INSTRUCTIONS.md) into the appropriate active `AGENTS.md` or `CLAUDE.md`. For Hermes, optionally append it to the existing global `SOUL.md` when Project Memory should be used across sessions. Keep project-specific guidance in the active project context file; do not create a new `HERMES.md` solely to enable the skill, as this could shadow existing rules.

## Scope and behavior

The skill describes exact context routing, proactive retrieval, selective durable notes, bounded lexical search, whole-file hash-CAS and explicit approval requirements. Conversation language is unrestricted; new or revised durable note prose should be English. See [SKILL.md](common/SKILL.md) for the workflow and reference links.

Deployment, network protection, credentials, connector configuration and explicit context bindings are the operator's responsibility. The skill does not establish or secure a connection, change permissions, or provision bindings. Never expose unauthenticated MCP to an untrusted network. Verify actual tool discovery, correct routing and permissions in the chosen client; packaged skills are not proof of live interoperability.
