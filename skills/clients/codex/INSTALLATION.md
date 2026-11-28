# Project Memory Skill for Codex

1. Obtain `ProjectMemory-skill-codex.zip` from a release or build it with `bash skills/build-skills.sh` from the repository root. Extract the complete `project-memory/` directory (including `SKILL.md`, local `references/` and agent metadata) into a supported skill location:
   - Repository: `<repository>/.agents/skills/`.
   - User: `~/.agents/skills/`.
2. Copy the entire [shared instruction section](../../common/instructions/repository/INSTRUCTIONS.md), packaged as `instructions/AGENTS.md`, into the appropriate existing `AGENTS.md`. Preserve all other instructions; never overwrite the whole file. When upgrading, replace only the previous Project Memory section.
3. Configure the Project Memory MCP connection in Codex settings or `config.toml`. Use the actual protected `/mcp` endpoint and the authentication required by your deployment. If using a bearer token, Codex supports `bearer_token_env_var`; keep the actual token outside the skill.
4. Refresh or start a session if necessary. Check that the skill, MCP tools and exact intended context binding are available and client permissions are appropriate.

The source entrypoint is [common/SKILL.md](../../common/SKILL.md). These files support both Codex desktop and command-line use; they do not configure the server, establish context bindings or verify a live integration.

## Official documentation

- Skills: https://developers.openai.com/codex/skills/
- Instructions: https://developers.openai.com/codex/guides/agents-md/
- MCP: https://developers.openai.com/codex/mcp/
