# Project Memory Skill for OpenCode

## Install the skill and instructions

1. Obtain `ProjectMemory-skill-opencode.zip` from a release, or run `bash skills/build-skills.sh` from the repository root. Extract its complete `project-memory/` directory into one of the following skill locations:
   - Project: `<repository>/.opencode/skills/`.
   - User: `~/.config/opencode/skills/` (or the configured user config directory).
   - OpenCode also discovers compatible `.agents/skills/` and `.claude/skills/` directories. Avoid duplicate `project-memory` definitions unless intentionally overriding one.
2. Keep `SKILL.md` and `references/` together. The maintained source is [common/SKILL.md](../../common/SKILL.md); the OpenCode client source folder alone is not an installable skill.
3. Copy the entire [shared instruction section](../../common/instructions/repository/INSTRUCTIONS.md), packaged as `instructions/AGENTS.md`, into the appropriate existing `AGENTS.md`. Use the repository root for project guidance or `~/.config/opencode/AGENTS.md` for user-wide guidance. Never overwrite the whole file. When upgrading, replace only the previous Project Memory section. Preserve unrelated instructions and permissions.
4. Start or refresh the agent session if needed. Verify that the `project-memory` skill is discoverable and can be loaded, including its local reference files. Check the selected agent's skill permissions if discovery fails.

## Configure the MCP connection

The skill does not configure an endpoint, credentials, project or binding. Merge the following example into the appropriate existing OpenCode `opencode.json` or `opencode.jsonc` configuration; do not replace unrelated settings. Use a user-wide config if the same service is shared across repositories. Replace the example URL with the actual protected `/mcp` endpoint. The following uses a bearer token provided through the OpenCode process environment, not stored in the config file.

### OpenCode V2

```json
{
  "$schema": "https://opencode.ai/config.json",
  "mcp": {
    "servers": {
      "project-memory": {
        "type": "remote",
        "url": "https://memory.example.com/mcp",
        "oauth": false,
        "headers": {
          "Authorization": "Bearer {env:PROJECT_MEMORY_TOKEN}"
        },
        "protocol": "legacy",
        "codemode": false,
        "timeout": {
          "catalog": 30000,
          "execution": 30000
        }
      }
    }
  }
}
```

This configuration requests classic MCP protocol negotiation and direct tool exposure rather than Code Mode for this server. The longer execution timeout accommodates bounded server search and transport overhead. Use the actual discovered tool names and schemas, not a guessed client-specific prefix.

### OpenCode V1

V1 uses server entries directly under `mcp` and a single numeric timeout. Do not use the V2-only fields in V1 configuration. V2 also supports the documented legacy config format, but prefer the native V2 form for a new V2 setup.

```json
{
  "$schema": "https://opencode.ai/config.json",
  "mcp": {
    "project-memory": {
      "type": "remote",
      "url": "https://memory.example.com/mcp",
      "enabled": true,
      "oauth": false,
      "headers": {
        "Authorization": "Bearer {env:PROJECT_MEMORY_TOKEN}"
      },
      "timeout": 30000
    }
  }
}
```

The examples assume the optional Project Memory bearer token is configured. For a token-disabled service on a private or otherwise effectively protected network, omit the authorization header rather than sending an empty token. If a protected gateway requires OAuth or different credentials, use its documented client configuration instead. Never expose an unauthenticated endpoint to an untrusted network or commit actual secrets.

## Verify the integration

Check MCP discovery with `opencode mcp list`, verify the selected agent can load the skill and tools, and check the intended exact context binding and permissions. Preserve existing permission policies. The shared skill explains routing, retrieval and approval behavior. The skill does not deploy or secure the service, establish bindings or demonstrate a live integration.

## Official OpenCode documentation

- Skills: https://opencode.ai/docs/skills/
- Instructions: https://opencode.ai/docs/instructions/
- MCP servers: https://opencode.ai/docs/mcp-servers/
- Configuration: https://opencode.ai/docs/config/
- V1 migration: https://opencode.ai/docs/migrate-v1/
