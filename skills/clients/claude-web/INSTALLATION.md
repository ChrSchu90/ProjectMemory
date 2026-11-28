# Project Memory Skill for Claude Web

1. Obtain `ProjectMemory-skill-claude-web.zip` from a release or build it with `bash skills/build-skills.sh` from the repository root. Upload the complete archive through Claude's supported custom Skill upload flow (code execution and account permissions may be required).
2. Copy the entire [global instruction section](../../common/instructions/web/GLOBAL-INSTRUCTIONS.md) into account-wide instructions, if available. In the [project section](../../common/instructions/web/PROJECT-INSTRUCTIONS.md), replace the example primary ID and replace or remove the associated Git IDs, then copy the entire section into the intended project's instructions. Both sections are packaged under `instructions/`. Preserve all existing unrelated instructions; when upgrading, replace only the previous Project Memory sections.
3. Configure the remote MCP connector separately using Claude's supported connector settings. Supply an effectively protected reachable HTTPS endpoint and authentication supported by your deployment and client. Keep actual credentials outside the skill.
4. Check skill and MCP tool discovery, the intended exact context binding and client permissions before use.

The source entrypoint is [common/SKILL.md](../../common/SKILL.md). The skill does not deploy or secure the service, establish bindings or demonstrate a live integration.

## Official documentation

- Custom Skills: https://support.claude.com/en/articles/12512198-how-to-create-custom-skills
- Personalization: https://support.claude.com/en/articles/10185728-understanding-claude-s-personalization-features
- Projects: https://support.claude.com/en/articles/9519177-how-can-i-create-and-manage-projects
- MCP connectors: https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp
