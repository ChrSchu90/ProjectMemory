# Project Memory for Claude Web - Source and setup guidance

## Status and scope

This directory contains Claude Web-specific instructions and setup guidance, not an installed skill or connected MCP connector. Shared references live in `skills/common/references/`; a standalone `project-memory/` skill must contain local copies under `references/`. Use `skills/build-skills.sh` from the repository root to assemble standalone packages.

These files do not establish a live Claude Web-to-MCP connection. Configure the skill and remote connector separately, then verify tool discovery, permissions, context isolation, and protected access before use.

## Agent instructions

- [`instructions/GLOBAL-INSTRUCTIONS.md`](instructions/GLOBAL-INSTRUCTIONS.md): copy the entire file into the account-wide Claude instructions under **Settings > Your Claude > Instructions**, if available. Do not erase existing personalization.
- [`instructions/PROJECT-INSTRUCTIONS.md`](instructions/PROJECT-INSTRUCTIONS.md): replace the example primary and associated context IDs (remove unused associated IDs), then copy the entire file under **Project instructions** in the appropriate Claude Project. The files contain only agent-facing instructions; no text needs to be omitted.
- [`skills/common/SKILL.md`](../../common/SKILL.md): portable skill entrypoint. The complete distributable skill must also contain the shared technical references and any supported assets.

## Installation approach

1. Obtain `ProjectMemory-skill-claude-web.zip` from a release or run `bash skills/build-skills.sh` from the repository root. Check that the archive contains a **standalone** `project-memory/` skill folder with `SKILL.md` and its local `references/`. Do not upload this repository client source directory directly as a complete skill.
2. Follow Claude's supported custom Skill upload flow through **Customize > Skills**. Claude's current custom-skill flow uses a ZIP containing the skill directory and may require enabling code execution. Exact UI and account permissions must be checked at installation time.
3. Configure the **separate remote MCP custom connector** via Claude's supported connector settings. Claude Web connects from Anthropic cloud infrastructure; an accessible and effectively protected external HTTPS route is required for cloud usage. Do not expose the private HTTP backend directly or invent a tunnel/credential setup.
4. Have an authorized operator explicitly register and bind the exact primary `chat:` (or deliberately chosen bound `git:`) context. Associated Git IDs are informational: they do not replace the primary ID or create bindings.
5. Verify actual connector discovery, permission prompts, search results, context isolation, and negative-access behavior in the configured client. **These source files do not perform those tests.**

## Project Memory conventions

Conversation language is unrestricted. Persist **new or revised durable notes in English**. The skill promotes selective proactive retrieval and careful hash-CAS updates, with explicit user authorization for deletion, administration, bulk reorganization, and changes to established decisions. A `context_id` is a routing selector, not authorization.

## Official client documentation

- Claude custom Skills: https://support.claude.com/en/articles/12512198-how-to-create-custom-skills
- Claude personalization: https://support.claude.com/en/articles/10185728-understanding-claude-s-personalization-features
- Claude Projects: https://support.claude.com/en/articles/9519177-how-can-i-create-and-manage-projects
- Claude remote MCP connectors: https://support.claude.com/en/articles/11175166-get-started-with-custom-connectors-using-remote-mcp
