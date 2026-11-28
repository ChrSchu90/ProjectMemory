# Project Memory Skill for OpenCode

## Install the skill and instructions

1. Obtain `ProjectMemory-skill-opencode.zip` from a release, or run `bash skills/build-skills.sh` from the repository root. Extract its complete `project-memory/` directory into one of the following skill locations:
   - Project: `<repository>/.opencode/skills/`.
   - User: `~/.config/opencode/skills/` (or the configured user config directory).
   - OpenCode also discovers compatible `.agents/skills/` and `.claude/skills/` directories. Avoid duplicate `project-memory` definitions unless intentionally overriding one.
2. Keep `SKILL.md` and `references/` together. The maintained source is [common/SKILL.md](../../common/SKILL.md); the OpenCode client source folder alone is not an installable skill.
3. Merge the complete [shared AGENTS.md instructions](../../common/instructions/AGENTS.md), also included as `instructions/AGENTS.md` in the archive, into the appropriate existing `AGENTS.md`. Use the repository root for project guidance or `~/.config/opencode/AGENTS.md` for user-wide guidance. Preserve unrelated instructions and permissions.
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

## Verify routing and permissions

- Use `opencode mcp list` to check the connection. A connected server alone does not establish correct routing, permission behavior or working tool calls.
- Derive the exact, case-sensitive `git:` key from the actual task repository's verified fetch `origin`; see [Git identity](../../common/references/git-identity.md). Use `local:` only for an explicitly configured, bound no-remotes repository. Require an existing explicit binding. Never automatically create projects or repair a context by switching remotes.
- Check that the selected OpenCode agent can discover the expected tools and that its permissions allow the intended read/write operations. Preserve existing permission policies; do not globally allow all tools. For destructive operations, obtain explicit target-specific user approval and respect actual client permission prompts or denials. The service's tool annotations do not guarantee a confirmation dialog.
- Verify representative read-only operations (`resolve_context`, `list_memories`, `search_memories`, `read_memory`) in an intended bound context before relying on the integration. Exercise writes, hash-CAS conflicts and administration only in an explicitly authorized disposable project; obtain separate approval for destructive actions. Check both tool-level errors and the application `ok` result.

The repository provides OpenCode skill source and distribution support, not evidence of a live verified client installation or MCP interoperability test. Conversation language is unrestricted; new or revised durable memory prose should be in English.

## Official OpenCode documentation

- Skills: https://opencode.ai/docs/skills/
- Instructions: https://opencode.ai/docs/instructions/
- MCP servers: https://opencode.ai/docs/mcp-servers/
- Configuration: https://opencode.ai/docs/config/
- V1 migration: https://opencode.ai/docs/migrate-v1/
