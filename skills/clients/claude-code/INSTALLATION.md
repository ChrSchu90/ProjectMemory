# Project Memory Skill for Claude Code

1. Obtain `ProjectMemory-skill-claude-code.zip` from a release or build it with `bash skills/build-skills.sh` from the repository root. Extract the complete `project-memory/` directory, including local `references/`, into `<repository>/.claude/skills/` or `~/.claude/skills/`.
2. Copy the entire [shared instruction section](../../common/instructions/repository/INSTRUCTIONS.md), packaged as `instructions/CLAUDE.md`, into the appropriate existing `CLAUDE.md`. Preserve all other rules and permissions; never overwrite the whole file. When upgrading, replace only the previous Project Memory section.
3. Configure the MCP connection separately using Claude Code's supported HTTP MCP configuration, pointing to your protected `/mcp` endpoint and supplying authentication as required. Keep actual credentials outside the skill.
4. Check skill and MCP tool discovery, the intended exact context binding and client permissions before use.

The source entrypoint is [common/SKILL.md](../../common/SKILL.md). The skill does not deploy or secure the service, establish bindings or demonstrate a live integration.

## Official documentation

- Skills: https://code.claude.com/docs/en/skills
- Instructions: https://code.claude.com/docs/en/memory
- MCP: https://code.claude.com/docs/en/mcp
