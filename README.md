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

### Endpoint configuration

Configure the internal HTTP endpoints through Project Memory's own startup settings:

| Environment variable | Native default | Docker image default |
|---|---|---|
| `ProjectMemory__McpUrl` | `http://127.0.0.1:8000` | `http://0.0.0.0:8000` |
| `ProjectMemory__WebInterfaceUrl` | `http://127.0.0.1:8080` | `http://0.0.0.0:8080` |

Each setting accepts exactly one HTTP URL with an explicit port (1–65535) and an IPv4 or bracketed IPv6 address, or `localhost`. Use `0.0.0.0` (all IPv4 interfaces), `[::]` (all IPv6 interfaces, with dual-stack behavior depending on the platform), or a specific local IP address for remote access. These are local bind addresses, not public endpoint URLs; clients use the actual reachable server address. Both listener URLs must have no path other than an optional `/`. The MCP endpoint remains `/mcp`; clients must include this path when connecting. Credentials, query strings, fragments and multiple URLs are not supported. The ports must differ when web administration is enabled. Both URLs are validated at startup; changes require a restart.

These settings replace `applicationUrl`, `ASPNETCORE_URLS`, `ASPNETCORE_HTTP_PORTS`, `ASPNETCORE_HTTPS_PORTS`, and the former `ProjectMemory__WebInterfacePort` setting for listener selection. `Kestrel:Endpoints` is rejected rather than creating competing listeners. Direct HTTPS listeners are not supported; TLS termination and network access are operator responsibilities. The MCP and health routes are unchanged. The Docker image healthcheck accesses `127.0.0.1` inside the container on the MCP port from the `ProjectMemory__McpUrl` environment variable. Keep the MCP listener reachable over IPv4 loopback (the default `0.0.0.0` binding supports this). When overriding the MCP port, set `ProjectMemory__McpUrl` as a container environment variable and adjust port publishing and any tunnel/proxy target accordingly. If the listener is not reachable over IPv4 loopback or its port is overridden through another configuration source, provide a matching healthcheck.

Connect a compatible MCP client and explicitly create a project with its initial binding before working with its memories. Client-specific skill sources and instruction templates are available under [`skills/`](skills/README.md); source folders are not standalone installation packages. `read_memory` returns the full note by default (up to 1 MiB); optional UTF-8 byte pagination and explicit read extents let clients reconstruct complete notes from smaller responses. Use `patch_memory` for targeted single-note edits (Git unified diff, at most 2 MiB; resulting note at most 1 MiB). A targeted read with the original text and sufficient context provides the whole-file hash needed for CAS; a full-file replacement still requires the entire original content. Use `move_memory` to move or rename an existing note within its project, preserving its raw content and hash without overwriting another note. `rename_project` changes a project display name without changing its UUID, notes or bindings. Both require explicit user approval. Search, listing and patch budget failures include structured diagnostics. See the [MCP interface](skills/common/references/mcp-interface.md) for the exact contract.

### Optional web administration

The web administration module is disabled by default. It uses the existing service process and data, with a separate Blazor Interactive Server listener. The MCP endpoint and tool contract are unchanged. The web interface can create projects with an initial exact context binding, rename, archive, reactivate and permanently delete projects, manage exact context bindings, and create, read, explicitly save, rename, move and permanently delete notes. Deletion requires typing the exact project name, which is revalidated under the project lock before committing the deletion intent. Archived projects retain notes and bindings but block note access; deletion-pending projects block ordinary administration and must use the existing deletion recovery workflow. New notes are empty Markdown files. Note creation and moves create missing parent folders; renames and moves remain within the selected project and never overwrite existing notes. Rename, move and delete require the loaded note's raw SHA-256, and deletion requires explicit confirmation. Empty folders are not independently managed. The explorer filters note paths and searches saved notes in the selected project using literal case-insensitive text queries with paginated, highlighted results. Clicking a match opens the note and reveals the matching line. The editor also supports searching the local draft.

| Environment variable | Default | Purpose |
|---|---|---|
| `ProjectMemory__EnableWebInterface` | `false` | Opt in to web administration. |
| `ProjectMemory__WebInterfaceUrl` | `http://127.0.0.1:8080` (native), `http://0.0.0.0:8080` (Docker) | Internal HTTP web listener URL; must not share the MCP port when enabled. |
| `ProjectMemory__AdminPassword` | unset | Required when enabled, 4–256 characters, not whitespace-only or containing control characters. Choose a strong unique password and inject it securely. |

The web listener binds to the configured `WebInterfaceUrl` (for example, `http://127.0.0.1:8080/` by default for a native run). HTTP does not encrypt credentials, session cookies or notes; use it only on a trusted local connection. For remote browser access, use a **private HTTPS reverse proxy**. The web listener itself does not terminate TLS or enforce HTTPS; enforcing HTTPS and restricting access to the HTTP upstream are the operator's responsibility. No web routes or web listener are added when disabled. The actual local socket port selects the route boundary: MCP and health endpoints are never available on the web port, and web pages, SignalR and static assets are never available on the MCP port.

Configure the proxy to terminate TLS, preserve the external `Host` header, overwrite `X-Forwarded-Proto` with the actual external scheme, support WebSocket upgrades, and forward only the private web hostname to the web listener. Loopback proxies are trusted by default; for a proxy on a different private address set its exact peer IP, for example `ForwardedHeaders__KnownProxies__0=172.20.0.5` (substitute your actual trusted proxy address). Additional exact addresses can use subsequent indices. Do not use unrestricted automatic forwarded-header trust. Do not route the web interface through the MCP tunnel or expose its upstream listener to untrusted clients; a shared container network can still reach both ports. Use distinct private ingress/network policies and a separate web hostname. The Compose example leaves administration disabled by default. To enable it, set `PROJECT_MEMORY_ENABLE_WEB_INTERFACE=true` and `PROJECT_MEMORY_ADMIN_PASSWORD` in `examples/.env`, then uncomment the loopback web port mapping (or configure private routing to the listener through your reverse proxy). Keep the environment file with actual credentials private.

The web login uses a server-owned revocable session with an eight-hour absolute expiration, HttpOnly/SameSite cookies (Secure on HTTPS requests), antiforgery-protected login/logout, and same-origin checks. Five failed password attempts within a minute temporarily throttle further logins. Sessions and web data protection keys are process-local; restarting requires signing in again. Revocation is checked during each administrative action and at project admission; already executing operations may complete. Existing MCP bearer-token settings are independent. Notes remain in browser memory, not local storage. Explicit saves transmit the full bounded UTF-8 content, retain the original BOM and use the original raw SHA-256 for CAS; changed web notes use LF, while unchanged notes are not rewritten. A stale hash refuses the save without discarding the draft. A unique load identity ties each save to the acknowledged editor model, in addition to the raw hash check. Refreshing the project inventory also refreshes the selected project by UUID; if it was archived or deleted elsewhere, the retained draft remains available for copying rather than being silently discarded. Copy and reconcile any retained draft before reloading after an uncertain operation.

The Markdown editor uses the local Monaco assets supplied by BlazorMonaco and renders preview snapshots with Markdig. Both are restored through NuGet; no Node.js, npm, JavaScript build or CDN is required. Visible previews update after a 500 ms editing pause, without saving the draft, and split view synchronizes scrolling approximately using source-line anchors. Links remain passive and unsupported HTML is escaped. Markdown images and standalone or inline HTML image tags with supported attributes can load directly in the browser from absolute HTTPS URLs only when **Load external images** is enabled for the currently loaded note. The option resets when a note is loaded or the project changes. External image hosts can observe requests from the browser; no server-side fetching is performed. The editor model and undo history stay in the browser and are replaced when another note is loaded.

Validate the native tests, authenticated browser behavior, proxy/port isolation, and published static assets before deploying a build. The optional browser-module regression tests can also be run from the repository root with `node --test tests/JavaScript/note-editor.test.mjs` (Node.js 22 or newer, no npm packages); they exercise the editor protocol with an in-memory DOM/Monaco adapter, not a real browser. MudBlazor, BlazorMonaco, Monaco Editor (MIT) and Markdig (BSD-2-Clause) notices are included in `source/ProjectMemory/ThirdPartyNotices/` and copied to the publish output. Verify the bundled Monaco third-party notices when validating publication.

### 🛡️ Operating safely

ProjectMemory is designed for a **private, trusted environment**, not as a multi-user authorization system. A context ID selects a project; it is **not** an authentication credential or a per-client permission boundary. The optional `ProjectMemory__BearerToken` is disabled when empty; otherwise MCP callers must supply it (the tunnel example does not configure an upstream bearer header). Protect any remotely reachable endpoint with an effective private network or external ingress boundary, especially if no token is configured. Cloud-facing connections may use an operator-managed HTTPS gateway or tunnel. The example Compose file does not configure your firewall or external access. Connected AI clients may also send retrieved note content to their own model providers.

Run only one ProjectMemory server per `/data` directory. Use a suitable non-root runtime UID/GID with access to a private, persistent volume. **Stop the service and its child processes before directly editing Markdown, backing up or restoring data**. Back up the **entire** `/data` directory as one offline dataset (SQLite and sidecars, Markdown trees, recovery/quarantine state, and any reserved patch workspaces). The `.patch-workspaces/` subtree is service-owned temporary state outside the projects; abandoned GUID workspaces are cleaned at startup after safety checks. Do not store notes or unrelated files there. Git never applies patches to project trees or their Git repositories. Restore it into an empty suitable data volume while stopped; then restart and verify projects, exact context bindings and note contents. Backups and restores are operator-managed, not MCP tools.
