# 🧠 Project Memory MCP

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE) [![GHCR](https://img.shields.io/badge/GHCR-project--memory-blue?logo=github)](https://github.com/ChrSchu90/ProjectMemory/pkgs/container/project-memory) [![Build](https://github.com/ChrSchu90/ProjectMemory/actions/workflows/build.yml/badge.svg)](https://github.com/ChrSchu90/ProjectMemory/actions/workflows/build.yml)

> [!IMPORTANT]
> Project Memory is under active development. Validate your client integration and deployment environment before relying on it for important data.

**Lightweight, self-hosted project memory for AI assistants via the Model Context Protocol (MCP).**

Project Memory helps AI assistants retain useful context between conversations and work sessions: architectural decisions, implementation details, constraints, open questions, and lessons learned. Its main purpose is to keep that knowledge **attached to the right project**.

## 🧭 Project-first, not general-purpose memory

A decision that makes sense for one project may be wrong for another. With Project Memory, each project has its own collection of notes. A chat, Git repository, or local workspace can be explicitly linked to a project.

Multiple contexts can share the same project when they belong together, while unrelated projects keep their memories separate. Unknown or unbound contexts are rejected instead of falling back to a general-purpose memory.

## 🎯 Simple by design

- **Plain Markdown:** Human-readable notes stored as ordinary `.md` files, without mandatory metadata or a proprietary format.
- **Small local database:** SQLite stores project information and context bindings, not the contents of notes. No external database server is needed.
- **Direct text search:** [ripgrep](https://github.com/BurntSushi/ripgrep) provides fast text search without embeddings or a vector database.
- **Self-hosted:** A single .NET service for Docker or native Linux and Windows installations. No external AI provider or GPU is required.
- **One MCP endpoint, multiple projects:** Trusted clients use the same service for different projects.
- **Careful updates:** Conflict checks help prevent unintended overwrites when notes are changed concurrently.
- **Optional web interface:** Manage projects, bindings and notes directly in your browser.

## 🏗️ How it works

1. **Create a project with its first binding**, for example `chat:my-app`, `git:github.com/team/my-app`, or `local:my-app`. Context IDs are explicit and case-sensitive.
2. **Link additional contexts** if they should share the same project memory.
3. **Use an MCP client** to search, read, create and maintain the project's notes.
4. **Return later** from a linked chat or repository and retrieve the same project-specific knowledge.

Projects and bindings can be managed through MCP or the optional web interface. MCP administration is scoped to a known context; the web interface also provides an overview of all projects. Archived projects retain their notes and bindings, but ordinary note access is blocked until reactivation.

### 📁 Where the data lives

```text
/data/
├── ProjectMemory.db          # Projects and context bindings
└── projects/
    └── <project-id>/
        ├── architecture.md
        └── decisions/
            └── storage.md
```

Notes can be inspected with ordinary text tools. Stop the service before making direct file changes or backing up the data.

## 🐳 Getting started

A minimal Docker Compose example is available in [`examples/`](examples/compose.yml). Configure [`examples/.env`](examples/.env) for your environment and start the memory service:

```bash
docker compose --env-file examples/.env -f examples/compose.yml up -d project-memory
```

The example also includes an OpenAI Secure MCP Tunnel service, which you can start separately after configuring its credentials. The default MCP endpoint is `http://127.0.0.1:8000/mcp`, with data stored in a persistent Docker volume. Adapt the image tag, runtime UID/GID and network exposure to your deployment.

Alternatively, run a local container without Compose:

```bash
docker run --rm --user 1000:1000 \
  -p 127.0.0.1:8000:8000 \
  -v projectmemory-data:/data \
  ghcr.io/chrschu90/project-memory:1
```

### 🖥️ Native installation

Download the appropriate archive from [GitHub Releases](https://github.com/ChrSchu90/ProjectMemory/releases). Native Linux and Windows releases require **ripgrep 15.2.0 or newer with PCRE2 support** and **Git 2.54.1 or newer** on `PATH` (Git for Windows on Windows, not WSL). Docker images include both tools.

Set `ProjectMemory__DataDirectory` to an existing absolute, writable directory before starting the executable.

### 🔧 Configuration

| Environment variable | Default | Purpose |
|---|---|---|
| `ProjectMemory__DataDirectory` | `/data` in Docker; required for native runs | Persistent data directory. |
| `ProjectMemory__McpUrl` | `http://127.0.0.1:8000` | MCP listener address. |
| `ProjectMemory__EnableWebInterface` | `false` | Enable web administration. |
| `ProjectMemory__WebInterfaceUrl` | `http://127.0.0.1:8080` | Separate web listener address. |
| `ProjectMemory__AdminPassword` | unset | Required when web administration is enabled. |
| `ProjectMemory__BearerToken` | unset | Optional shared MCP bearer token. |
| `ProjectMemory__LogLevel` | `Warning` | Minimum log level. |

Docker images bind both listeners to `0.0.0.0` by default, with the same ports. Both URLs accept one HTTP address (`localhost`, IPv4 or bracketed IPv6) with an explicit port and no path other than an optional `/`. Use different ports when the web interface is enabled. These are bind addresses; connect clients using the actual reachable server address, including **`/mcp`** for MCP. The application ignores ASP.NET Core URL/port settings and rejects competing `Kestrel:Endpoints`. Listener changes require a restart.

The MCP listener also serves `/health/live` and `/health/ready`. Docker checks readiness through `127.0.0.1`; keep the MCP listener reachable there. When changing the container's MCP port, set `ProjectMemory__McpUrl` as an environment variable and update port mappings and any tunnel or proxy targets. Provide a matching healthcheck if you use a different binding or configuration source.

### 🔌 Connect your AI assistant

Configure a compatible MCP client with the endpoint URL and, if enabled, the bearer token. Create a project and its first context binding before using its memories.

[Client skills and installation instructions](skills/README.md) are available for ChatGPT, Codex, Claude, Hermes and OpenCode. Download the matching skill archive from a release or build it from the supplied sources. The client source folders are not standalone installation packages. For tool parameters, limits and error responses, see the [MCP interface reference](skills/common/references/mcp-interface.md).

## 🌐 Optional web interface

The web interface gives you direct access to the same projects and notes used by your AI assistants. It runs in the same service on a separate port and is disabled by default.

- Create, rename, archive, reactivate and delete projects; manage their context bindings.
- Browse, create, edit, rename, move and delete Markdown notes.
- Filter note paths, search saved notes across a project and jump to matching lines.
- Edit Markdown with syntax highlighting, live preview, split view and light/dark themes.
- Download a saved note as Markdown or all saved notes of an active project as a ZIP archive.

<img height="600" alt="Webinterface" src="https://github.com/user-attachments/assets/291d6088-3959-4d7f-abf5-86b60b73079f" />

### 🎛️ Enable web administration

For Docker Compose, set the following values in `examples/.env` and uncomment the web port mapping in `examples/compose.yml`:

```dotenv
PROJECT_MEMORY_ENABLE_WEB_INTERFACE=true
PROJECT_MEMORY_ADMIN_PASSWORD=<your-strong-password>
```

For native runs, use `ProjectMemory__EnableWebInterface=true` and `ProjectMemory__AdminPassword` instead. Set a strong, unique password (4–256 characters, without control characters or whitespace-only values) and keep it private.

Open `http://127.0.0.1:8080` and sign in. The MCP and web ports remain separate, and web access does not require the MCP bearer token.

### 📝Working with notes

Changes are saved explicitly; the live preview does not save your edits. If a note has changed elsewhere, a conflicting save is refused and your draft is retained for reconciliation. Refreshing the project list also updates the selected project's status. Copy any retained draft before reloading or leaving the page. Modified notes saved through the web editor use LF line endings.

Downloads contain saved notes only, not unsaved editor changes. Project ZIP exports preserve relative note paths (up to 64 MiB of Markdown content and the existing note-tree scan limits). Only one project export runs at a time. Exports do not include context bindings or the registry and are not a replacement for a data-directory backup.

External HTTPS images in the Markdown preview are disabled by default. Enable **Load external images** for the current note only if you trust the image hosts; they receive requests from your browser. The editor and preview work without a CDN or JavaScript build toolchain.

## 🛡️ Operating safely

Project Memory is designed for **private, trusted environments**, not as a multi-user authorization system. Context IDs select projects; they are not credentials or permission boundaries. Protect both listeners from untrusted access, especially when no MCP bearer token is configured. The tunnel example does not supply an upstream bearer token. Connected AI clients may send retrieved notes to their model providers.

Both listeners use HTTP internally. For remote access, use an operator-managed HTTPS reverse proxy or, for MCP, an appropriate secure tunnel. Do not send passwords, tokens or notes over untrusted HTTP connections. Do not expose the web interface through the MCP tunnel.

For a web reverse proxy, preserve the external `Host` header, set `X-Forwarded-Proto` to the actual external scheme and support WebSocket upgrades. Loopback proxies are trusted by default. For another trusted proxy, configure its exact peer IP, for example `ForwardedHeaders__KnownProxies__0=172.20.0.5`. Trust only known proxies, restrict access to the internal HTTP listeners and keep real credentials out of version control.

Run only one service per data directory. Use a suitable non-root runtime user and private, persistent storage. **Stop the service and its child processes before directly editing, backing up or restoring data.** Back up the entire data directory, including SQLite and its sidecars, notes and recovery state. Restore into an empty data directory and verify the projects, bindings and notes after restarting. Do not place unrelated files in service-owned temporary directories such as `.patch-workspaces/`.

## 🧪 Development and tests

From the repository root, with the .NET SDK and the required native tools installed:

```bash
dotnet test --solution ProjectMemory.slnx
```

The editor regression tests use Node.js 22 or newer and require no npm packages:

```bash
node --test tests/JavaScript/note-editor.test.mjs
```

Node.js is only needed for these tests, not for building or running the application. Validate browser behavior and published static assets when testing releases. Third-party license notices are available under [`source/ProjectMemory/ThirdPartyNotices/`](source/ProjectMemory/ThirdPartyNotices/) and included in published builds.
