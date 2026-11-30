# UChat — Internal Team Documentation

Cross-platform real-time desktop messaging app built with .NET 9, Avalonia UI, ASP.NET Core, and SignalR.

## Tech Stack

| Layer | Technology | Role |
| :--- | :--- | :--- |
| **Runtime** | .NET 9 (`net9.0`) | C# 13 runtime across client, server, and shared libraries |
| **Desktop UI** | Avalonia UI (`12.2.0`) | Cross-platform desktop interface (Linux, macOS, Windows) |
| **Client MVVM** | CommunityToolkit.Mvvm (`8.4.2`) | Source-generated `[ObservableProperty]` and `[RelayCommand]` |
| **Server** | ASP.NET Core (`Sdk.Web`) | Kestrel host, DI container, and REST endpoints |
| **Real-Time** | ASP.NET Core SignalR | Bi-directional RPC messaging and room broadcasts |
| **Testing** | xUnit v3 (`3.2.2`) + Avalonia.Headless | Unit, headless UI, and `WebApplicationFactory` integration tests |
| **CI/CD** | GitHub Actions | `dotnet format` checks, Release builds, and test runs |

## Repository Structure

```text
uchat/
├── .github/workflows/ci.yml   # Format, Release build, and test pipeline
├── docs/                      # Architecture notes and protocol specs
├── src/
│   ├── UChat.App/             # Avalonia client (Views, ViewModels, Models)
│   ├── UChat.Data/            # EF Core DbContext, Entities, Migrations
│   ├── UChat.Protocol/        # Shared SignalR contracts, DTOs, error codes
│   ├── UChat.Security/        # Cryptographic helpers
│   └── UChat.Server/          # ASP.NET Core host (outputs uchat_server)
├── tests/
│   └── UChat.Tests/           # xUnit v3 + headless UI & server launch tests
├── run-with-tests.sh          # Runs test suite, then starts server & client
├── run.sh                     # Builds solution, starts server & client
└── uchat.slnx                 # Solution file
```

### Dependency Rules

* **`UChat.Security` / `UChat.Protocol`**: Zero internal dependencies.
* **`UChat.Data`**: May reference `UChat.Protocol` only.
* **`UChat.App`**: References `UChat.Protocol` and `UChat.Security` only.
* **`UChat.Server`**: References `UChat.Protocol`, `UChat.Security`, and `UChat.Data`.

## Getting Started

### Prerequisites

* .NET 9 SDK (`9.0.x`)
* Bash (Linux/macOS, or Git Bash / WSL on Windows)

### Local Commands

```bash
# First-time script permissions
chmod +x run.sh run-with-tests.sh

# Build and run server + client (defaults: 127.0.0.1 5000)
./run.sh
./run.sh 127.0.0.1 8080

# Run tests before launching
./run-with-tests.sh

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

We use **Git Flow**. `main` and `develop` are protected; all changes require a Pull Request. Use lowercase letters, numbers, and hyphens (`-`) only.

| Prefix | Target | Format | Example |
| :--- | :--- | :--- | :--- |
| `main` | — | Production releases | `main` |
| `develop` | `main` | Next-release integration | `develop` |
| `feat/` | `develop` | `feat/<issue-id>-<desc>` | `feat/14-room-history` |
| `bugfix/` | `develop` | `bugfix/<issue-id>-<desc>` | `bugfix/27-reconnect-ui` |
| `chore/` | `develop` | `chore/<desc>` | `chore/ci-commit-lint` |
| `release/` | `main` & `develop` | `release/v<major>.<minor>.<patch>` | `release/v1.0.0` |
| `hotfix/` | `main` & `develop` | `hotfix/<issue-id>-<desc>` | `hotfix/42-port-crash` |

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

1. Branch is rebased/updated with `develop` (or `main` for hotfixes).
2. `dotnet format uchat.slnx --verify-no-changes` and `./run-with-tests.sh` pass with zero errors.
3. All commits and PR title follow Conventional Commits.
4. No secrets, connection strings, or local DB dumps included.