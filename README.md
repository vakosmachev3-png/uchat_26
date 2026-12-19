# UChat — Internal Team Documentation

Cross-platform real-time desktop messaging app built with .NET 9, Avalonia UI, ASP.NET Core, and SignalR.

## Tech Stack

| Layer | Technology | Role |
| :--- | :--- | :--- |
| **Runtime** | .NET 9 (`net9.0`) | C# 13 runtime across client, server, and shared libraries |
| **Desktop UI** | Avalonia UI (`12.2.0`) | Cross-platform desktop interface (Linux, macOS, Windows) |
| **Client MVVM** | CommunityToolkit.Mvvm (`8.4.2`) | Source-generated `[ObservableProperty]` and `[RelayCommand]` |
| **Server** | ASP.NET Core (`Sdk.Web`) | Kestrel host, DI container, and REST endpoints |
| **Database** | EF Core + SQLite | Persistent user accounts and message history (`data/uchat.db`) |
| **Real-Time** | ASP.NET Core SignalR | Bi-directional RPC messaging and live updates |
| **Testing** | xUnit v3 (`3.2.2`) + Avalonia.Headless | Unit, headless UI, and `WebApplicationFactory` integration tests |
| **CI/CD** | GitHub Actions | `dotnet format` checks, Release builds, and test runs |

## Repository Structure

```text
uchat/
├── .github/workflows/ci.yml   # Format, Release build, and test pipeline
├── docs/                      # Modular documentation, specs & versioned roadmaps
│   ├── README.md              # Documentation index & contributor guide
│   ├── architecture/          # Evergreen module boundaries & Git/Trello standards
│   ├── specs/                 # Living API, SignalR & database specifications
│   └── roadmap/               # Versioned milestones (v1-mvp/) & future backlog
├── src/
│   ├── UChat.App/             # Avalonia client (Views, ViewModels, Models)
│   ├── UChat.Data/            # EF Core DbContext, Entities, Migrations
│   ├── UChat.Protocol/        # Shared SignalR contracts, DTOs, UChatApiClient, error codes
│   ├── UChat.Security/        # Cryptographic helpers & session tokens
│   └── UChat.Server/          # ASP.NET Core host (outputs uchat_server)
├── tests/
│   └── UChat.Tests/           # xUnit v3 + headless UI & server launch tests
├── client.sh                  # Builds and starts the Avalonia desktop client
├── run-with-tests.sh          # Runs test suite, then starts server & client
├── run.sh                     # Builds solution, starts server & client
├── server.sh                  # Builds and starts the ASP.NET Core server daemon
└── uchat.slnx                 # Solution file
```

## Documentation & Roadmap

* **[Internal Engineering Hub](docs/README.md)** — Central index for architecture, specs, and active milestones.
* **[Architecture & Boundaries](docs/architecture/dependencies.md)** — Project dependency rules, thin endpoints, and MVVM isolation.
* **[Git & Trello Workflow](docs/architecture/git-workflow.md)** — `development` branching, Conventional Commits, 8-column Trello flow, and Definition of Done.
* **[Active Milestone: v1.0 MVP](docs/roadmap/v1-mvp/waves.md)** — Wave-based parallel execution plan and Trello cards ([Server](docs/roadmap/v1-mvp/cards/server.md) · [Protocol](docs/roadmap/v1-mvp/cards/protocol.md) · [Database](docs/roadmap/v1-mvp/cards/database.md) · [Security](docs/roadmap/v1-mvp/cards/security.md) · [App](docs/roadmap/v1-mvp/cards/app.md)).
* **[Post-MVP Backlog](docs/roadmap/backlog.md)** — Planned expansions beyond v1.0 (rooms, message editing, presence, attachments).

## Getting Started

### Prerequisites

* .NET 9 SDK (`9.0.x`)
* Bash (Linux/macOS, or Git Bash / WSL on Windows)

### Environment Variables

| Variable | Description | Default |
| :--- | :--- | :--- |
| `UCHAT_PORT` | Port Kestrel binds to for `UChat.Server` | `5000` |
| `UCHAT_SERVER` | Server URL/address used by the client and scripts | `http://127.0.0.1:5000` |
| `UCHAT_DATA` | Directory/path for the SQLite database file | `data/uchat.db` |

* **Port priority:** CLI argument → `UCHAT_PORT` → port from `UCHAT_SERVER` → `5000`.
* **SQLite location:** Defaults to `data/uchat.db` in the repo root. If `UCHAT_DATA` points to a directory, the DB is stored at `<UCHAT_DATA>/uchat.db`; if it ends in `.db`/`.sqlite`/`.sqlite3`, that exact file path is used.

### Local Commands

```bash
# First-time script permissions
chmod +x run.sh run-with-tests.sh server.sh client.sh

# Build and run server + client (defaults: 127.0.0.1 5000)
./run.sh
./run.sh 127.0.0.1 8080

# Run tests before launching
./run-with-tests.sh

# Run server as a background daemon (prints PID; requires port or UCHAT_PORT/UCHAT_SERVER)
./server.sh 8100
./server.sh --foreground 8100

# Override SQLite database path and server address
UCHAT_DATA=/tmp/uchat-qa/test.db UCHAT_SERVER=http://127.0.0.1:6001 ./run.sh

# Verify running server daemon process and stop it (Linux/macOS)
ps aux | grep <PID>
kill <PID>

# Run client separately (useful for connecting to a running server or multi-user testing)
./client.sh 127.0.0.1 8100

# Launch a second client instance for multi-user testing
dotnet run --no-build --project src/UChat.App -- 127.0.0.1 5000

# Manual CLI commands
dotnet format uchat.slnx
dotnet build uchat.slnx -c Release
dotnet test uchat.slnx
UCHAT_PORT=5000 dotnet run --no-launch-profile --project src/UChat.Server
dotnet run --project src/UChat.App -- 127.0.0.1 5000
```

## Git Workflow & Branching

We use **Git Flow**. `main` and `development` are protected; all changes require a Pull Request. Use lowercase letters, numbers, and hyphens (`-`) only.

| Prefix | Target | Format | Example |
| :--- | :--- | :--- | :--- |
| `main` | — | Production releases | `main` |
| `development` | `main` | Next-release integration branch | `development` |
| `feat/` | `development` | `feat/<issue-id>-<desc>` | `feat/14-room-history` |
| `bugfix/` | `development` | `bugfix/<issue-id>-<desc>` | `bugfix/27-reconnect-ui` |
| `chore/` | `development` | `chore/<desc>` | `chore/ci-commit-lint` |
| `release/` | `main` & `development` | `release/v<major>.<minor>.<patch>` | `release/v1.0.0` |
| `hotfix/` | `main` & `development` | `hotfix/<issue-id>-<desc>` | `hotfix/42-port-crash` |

## Commit & PR Naming

Follow **Conventional Commits**:

```text
<type>(<optional-scope>): <imperative lowercase description>
```

* **Rules:** Max 72 chars, imperative mood (*"add"*, not *"added"*), lowercase start, no trailing period. Scopes allow `[a-z0-9-]` only (no `+`, `/`, or spaces).
* **Types:** `feat`, `fix`, `refactor`, `perf`, `test`, `docs`, `chore`, `ci`, `build`, `revert`
* **Scopes:** `app`, `server`, `data`, `protocol`, `security`, `tests`, `ci`, `repo`

**Examples:**
* Valid: `feat(protocol): add DTOs for message editing`
* Valid: `fix(server): bind kestrel to cli port argument`
* Valid: `chore(repo-ci): configure repo layout and build workflow`
* Invalid: `Fixed login bug` *(missing type, capitalized, past tense)*
* Invalid: `feat(app+server): add chat` *(`+` breaks linters; use `feat: add chat`)*

## Pull Request Checklist

1. Branch is rebased/updated with `development` (or `main` for hotfixes).
2. `dotnet format uchat.slnx --verify-no-changes` and `./run-with-tests.sh` pass with zero errors (CI green).
3. QA has verified the PR branch during the **testing** Trello stage and peer review is approved in **for check**.
4. All commits and PR title follow Conventional Commits.
5. No secrets, connection strings, or local DB dumps included.