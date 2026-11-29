# 🧠 Project Memory MCP

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE) [![GHCR](https://img.shields.io/badge/GHCR-project--memory-blue?logo=github)](https://github.com/ChrSchu90/ProjectMemory/pkgs/container/project-memory) [![Build](https://github.com/ChrSchu90/ProjectMemory/actions/workflows/build.yml/badge.svg)](https://github.com/ChrSchu90/ProjectMemory/actions/workflows/build.yml)

> [!IMPORTANT]
> ProjectMemory is under active development. 
> Automated tests cover the server and MCP workflows, but individual client integrations and deployment environments should be validated before relying on them for important data.

**Lightweight, self-hosted project memory for AI assistants via the Model Context Protocol (MCP).**

ProjectMemory helps AI assistants retain useful context between conversations and work sessions: architectural decisions, implementation details, constraints, open questions, and lessons learned. Its main purpose is to keep that knowledge **attached to the right project**.

Rather than building one large, general-purpose memory of everything an assistant has encountered, ProjectMemory keeps unrelated projects separate. This is especially useful when you work on several complex codebases, each with its own decisions, terminology, and technical assumptions.

## 🛠️ Project-first, not general-purpose memory

A decision that makes sense for one project may be wrong for another. Mixing those notes can lead to misleading answers or suggestions based on the wrong codebase.

With ProjectMemory, each project has its own collection of notes. A chat, Git repository, or local workspace can be **explicitly linked** to a project. Multiple contexts can point to the same project when they belong together, while unrelated projects keep their memories separate.

ProjectMemory does not guess which project a request belongs to. An unknown or unbound context is rejected instead of silently searching a default or global memory.

## 🎯 Simple by design

- **Plain Markdown:** Memories are ordinary, human-readable `.md` files in project folders. No special note database, mandatory metadata headers, or proprietary format.
- **Small local database:** Embedded SQLite stores project information, context bindings, and internal recovery state—not the text of individual memories. No external database server is needed.
- **Direct text search:** [ripgrep](https://github.com/BurntSushi/ripgrep) searches the Markdown files, with simple text queries and optional advanced filters or regular expressions. There are no embeddings, vector databases, or semantic search models.
- **Self-hosted and lightweight:** A single .NET service, suitable for a private Docker deployment. The server does not need a GPU, external AI provider, or separately hosted search service.
- **One endpoint, multiple projects:** Trusted MCP clients can work with different projects through the same service without configuring a separate server for every project.
- **Careful updates:** Project-level coordination, expected project UUIDs and content-hash checks help prevent unintended writes after context reassignment or concurrent file changes. Use ordinary Git unified diffs for targeted edits to an existing note; the server checks and applies them only to a private temporary copy before atomic publication.

The result is a memory store you can understand, inspect, and back up without introducing a complex search or data platform.

## 🏗️ How it works

1. **Create a project with its first binding** using an exact context such as `chat:my-app`, `git:github.com/team/my-app`, or `local:my-app`. Context IDs are explicit and case-sensitive.
2. **Link additional contexts** to the project through a known existing binding when needed.
3. **Use an MCP client** to list, search, read, create, update, patch, move, or delete notes within the selected project.
4. **Return later** from a linked chat or repository and retrieve the same project-specific context.

The same project can have several context bindings. For example, a coding assistant working in a repository and a web chat discussing its architecture can share the project's notes without mixing unrelated notes into a project-scoped search.

ProjectMemory also provides context-scoped administration. `resolve_context` returns the selected project, its status and all its bindings; there is no global project or binding inventory over MCP. Existing-project mutations require the exact context and expected project UUID. At least one active binding must remain until the project is deleted. Archived projects remain administrable while ordinary memory access is blocked. There is no automatic project creation, implicit context switching, or fallback to general memory.

### 📁 Where the data lives

The persistent data directory contains a small SQLite database and separate Markdown trees for each project. For example:

```text
/data/
├── ProjectMemory.db          # Projects and context bindings
└── projects/
    └── <project-id>/
        ├── architecture.md
        └── decisions/
            └── storage.md
```

Notes are identified by their project-relative paths, not by database records. You can inspect the files with ordinary text tools. **Stop the service before editing or moving files directly**, so external changes do not bypass its coordination and safety checks.

## 🐳 Getting started

ProjectMemory runs as a single Docker container. A minimal Compose example and environment template are available under [`examples/`](examples/compose.yml). The example also includes an **optional** OpenAI Secure MCP Tunnel service.

```bash
docker compose --env-file examples/.env -f examples/compose.yml up -d
```

By default, the example publishes the MCP endpoint only on `http://127.0.0.1:8000/mcp` (readiness: `/health/ready`). It uses a persistent Docker volume for `/data`. Choose a suitable image tag, runtime UID/GID and network exposure for your own deployment; the example is not a production infrastructure template.

For a one-off local container without Compose:

```bash
docker run --rm --user 1000:1000 \
  -p 127.0.0.1:8000:8000 \
  -v projectmemory-data:/data \
  ghcr.io/chrschu90/project-memory:1
```

Native Linux and Windows release archives require **ripgrep 15.2.0 or newer with PCRE2 support** and **Git 2.54.1 or newer**, discoverable as `rg` and `git` (or `rg.exe` and `git.exe`) on `PATH`. These archives do not bundle either tool. Install current stable, security-patched versions using a trusted distribution or upstream package; on Windows use Git for Windows rather than WSL. The server refuses startup if its required executable versions or ripgrep PCRE2 support are unavailable. Docker images include both dependencies. Set `ProjectMemory__DataDirectory` to an existing absolute, writable directory when running outside Docker.

Connect a compatible MCP client and explicitly create a project with its initial binding before working with its memories. Client-specific skill sources and instruction templates are available under [`skills/`](skills/README.md); source folders are not standalone installation packages. `read_memory` returns the full note by default (up to 1 MiB); optional UTF-8 byte pagination and explicit read extents let clients reconstruct complete notes from smaller responses. Use `patch_memory` for targeted single-note edits (Git unified diff, at most 2 MiB; resulting note at most 1 MiB). A targeted read with the original text and sufficient context provides the whole-file hash needed for CAS; a full-file replacement still requires the entire original content. Use `move_memory` to move or rename an existing note within its project, preserving its raw content and hash without overwriting another note. `rename_project` changes a project display name without changing its UUID, notes or bindings. Both require explicit user approval. Search, listing and patch budget failures include structured diagnostics. See the [MCP interface](skills/common/references/mcp-interface.md) for the exact contract.

### 🛡️ Operating safely

ProjectMemory is designed for a **private, trusted environment**, not as a multi-user authorization system. A context ID selects a project; it is **not** an authentication credential or a per-client permission boundary. The optional `ProjectMemory__BearerToken` is disabled when empty; otherwise MCP callers must supply it (the tunnel example does not configure an upstream bearer header). Protect any remotely reachable endpoint with an effective private network or external ingress boundary, especially if no token is configured. Cloud-facing connections may use an operator-managed HTTPS gateway or tunnel. The example Compose file does not configure your firewall or external access. Connected AI clients may also send retrieved note content to their own model providers.

Run only one ProjectMemory server per `/data` directory. Use a suitable non-root runtime UID/GID with access to a private, persistent volume. **Stop the service and its child processes before directly editing Markdown, backing up or restoring data**. Back up the **entire** `/data` directory as one offline dataset (SQLite and sidecars, Markdown trees, recovery/quarantine state, and any reserved patch workspaces). The `.patch-workspaces/` subtree is service-owned temporary state outside the projects; abandoned GUID workspaces are cleaned at startup after safety checks. Do not store notes or unrelated files there. Git never applies patches to project trees or their Git repositories. Restore it into an empty suitable data volume while stopped; then restart and verify projects, exact context bindings and note contents. Backups and restores are operator-managed, not MCP tools.
