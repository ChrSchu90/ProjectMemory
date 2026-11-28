# Project Memory Skill for Hermes Agent

1. Obtain `ProjectMemory-skill-hermes.zip` from a release or build it with `bash skills/build-skills.sh` from the repository root. Extract the complete `project-memory/` directory (including local `references/` and the Hermes frontmatter) into `~/.hermes/skills/` or a supported trusted project skill location such as `<repository>/.hermes/skills/` or `<repository>/.agents/skills/`. Avoid multiple active copies of the same skill.
2. For instance-wide behavior, optionally append the entire [shared instruction section](../../common/instructions/repository/INSTRUCTIONS.md), packaged as `instructions/SOUL.md`, to the existing `SOUL.md` under `HERMES_HOME` (normally `~/.hermes/`). **This is only an additive section, not an agent identity or a replacement SOUL file.** Preserve the existing personality and other instructions. When upgrading, replace only the previous Project Memory section. For project-only behavior, merge the section into the already active project instruction instead; do not create a new `HERMES.md` or `.hermes.md` merely to enable Project Memory, since Hermes prioritizes its own project context files over `AGENTS.md` and `CLAUDE.md`.
3. Configure the MCP connection separately under `mcp_servers` in the active Hermes configuration. Use the protected `/mcp` endpoint and required authentication; do not store actual credentials in the skill.
4. Check skill and MCP tool discovery, the intended exact context binding and client permissions before use.

The source entrypoint is [common/SKILL.md](../../common/SKILL.md), extended during packaging with [Hermes metadata](frontmatter.yaml). The skill does not deploy or secure the service, establish bindings or demonstrate a live integration.

## Official documentation

- Skills: https://hermes-agent.nousresearch.com/docs/user-guide/features/skills
- Context files: https://hermes-agent.nousresearch.com/docs/user-guide/features/context-files
- SOUL.md: https://hermes-agent.nousresearch.com/docs/guides/use-soul-with-hermes
- MCP: https://hermes-agent.nousresearch.com/docs/user-guide/features/mcp
