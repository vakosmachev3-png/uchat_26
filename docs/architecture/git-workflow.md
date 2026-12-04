# Git & Trello Workflow

← [Docs Hub](../README.md) · [Module Boundaries](dependencies.md) · [Root README](../../README.md)

---

## 1. Branching Strategy (Git Flow)

We use `development` as our shared integration branch between versions and `main` for stable releases. Both branches are protected and require Pull Requests. Use lowercase letters, numbers, and hyphens (`-`) only.

| Prefix | Target | Format | Example |
| :--- | :--- | :--- | :--- |
| `main` | — | Production releases | `main` |
| `development` | `main` | Active integration branch between versions | `development` |
| `feat/` | `development` | `feat/<card-id>-<desc>` | `feat/14-room-history` |
| `bugfix/` | `development` | `bugfix/<card-id>-<desc>` | `bugfix/27-reconnect-ui` |
| `chore/` | `development` | `chore/<desc>` | `chore/ci-commit-lint` |
| `release/` | `main` & `development` | `release/v<major>.<minor>.<patch>` | `release/v1.0.0` |
| `hotfix/` | `main` & `development` | `hotfix/<card-id>-<desc>` | `hotfix/42-port-crash` |

### Where to Find the Trello Card ID (`<card-id>`)
When creating a `feat/`, `bugfix/`, or `hotfix/` branch, use the **numeric card ID** from Trello:
* **In the Trello Card URL:** Open the card in your browser and check the URL (`https://trello.com/c/<shortLink>/<card-id>-<card-title>`). Use the number right before the card title (e.g., `14` in `.../c/aBc123Xy/14-chat-routes`).
* **On the Card UI (if enabled):** Look for the `#<number>` badge in the top-left corner of the open card window or on the card preview if the *Card Numbers* Power-Up is active.

---

## 2. Trello 8-Column Board Lifecycle

Every implementation card moves through these eight columns:

```text
good to know │ to do ──► in progress ──► testing ──► for check ──► done ──► merged into main
                              ▲             │            │
                              └─────────────┴────────────┘ (failed tests / review / bad ci)
```

| Column | Owner | Entry & Exit Rules |
| :--- | :--- | :--- |
| **good to know** | Team Lead / All | Pinned reference cards, architectural rules, environment variable notes, and shared links (stays in this column). |
| **to do** | Developer | Queued tasks ordered by the active wave ([waves.md](../roadmap/v1-mvp/waves.md)). Pull from the top of your wave. |
| **in progress** | Developer | Branch created from `development` (`feat/<card-id>-<desc>`). Developer is actively writing code and local tests. |
| **testing** | QA Engineer | PR opened against `development` with CI passing. QA pulls the PR branch, writes/runs automated `UChat.Tests` and manual smoke checks **before merge**. If a bug is found, QA comments on the PR and moves the card back to **in progress**. |
| **for check** | Teammates / Lead | QA verification passed. Ready for final code review and architectural boundary check ([dependencies.md](dependencies.md)) before merging into `development`. |
| **bad ci** | Developer | Automated GitHub Actions checks (`dotnet format`, `dotnet build`, or `dotnet test`) failed on the PR. Developer fixes the pipeline and moves the card back to **testing** or **for check**. |
| **done** | Reviewer / Author | PR approved and merged into `development`. Downstream teammates can now pull `development` to unblock dependent cards. |
| **merged into main** | Release Owner | Milestone integration complete (`development` → `release/vX.Y.Z` → `main`). Marks features shipped in a production release. |

---

## 3. Commit & PR Naming (Conventional Commits)

```text
<type>(<optional-scope>): <imperative lowercase description>
```

* **Rules:** Max 72 chars, imperative mood (*"add"*, not *"added"*), lowercase start, no trailing period. Scopes allow `[a-z0-9-]` only (no `+`, `/`, or spaces).
* **Allowed Scopes:** `app`, `server`, `data`, `protocol`, `security`, `tests`, `ci`, `repo` (or omit scope when changes span multiple modules).

### Allowed Types & Where to Use Them

| Type | When to Use | Example |
| :--- | :--- | :--- |
| `feat` | Adding a new user-facing feature, endpoint, DTO, UI screen, repository method, or cryptographic capability. | `feat(server): add session validation middleware` |
| `fix` | Fixing a bug, crash, broken validation, incorrect HTTP status code, or UI state glitch. | `fix(server): bind kestrel to cli port argument` |
| `refactor` | Restructuring or cleaning up existing code without changing external behavior or fixing a bug. | `refactor(app): extract message composer command logic` |
| `perf` | Improving runtime performance, memory allocation, or SQLite query/pragma efficiency. | `perf(data): enable sqlite wal mode and history indexes` |
| `test` | Adding or updating unit tests, `Avalonia.Headless` UI tests, or `WebApplicationFactory` integration tests. | `test(tests): add api client unauthorized error cases` |
| `docs` | Creating or updating Markdown documentation, `PROTOCOL.md`, setup guides, or code comments. | `docs(repo): update git workflow and trello card guide` |
| `chore` | Routine maintenance tasks that do not modify application source or test behavior (e.g., `.gitignore`, `.editorconfig`, launch scripts). | `chore(repo): add execute permissions to launch scripts` |
| `ci` | Adding or modifying GitHub Actions workflows, commit-lint checks, or automated pipeline scripts. | `ci(ci): enforce dotnet format check on pull requests` |
| `build` | Updating `.csproj` files, `uchat.slnx`, NuGet package versions, or .NET SDK target settings. | `build(data): add ef core sqlite design package` |
| `revert` | Reverting a previous commit when a merged change introduces regressions. | `revert: revert "feat(protocol): change auth header format"` |

**Formatting Examples:**
* Valid: `feat(protocol): add DTOs for message editing`
* Valid: `fix(server): bind kestrel to cli port argument`
* Valid: `chore(repo): configure repo layout and launch scripts`
* Invalid: `Fixed login bug` *(missing type, capitalized, past tense)*
* Invalid: `feat(app+server): add chat` *(`+` breaks linters; omit scope and use `feat: add chat`)*

---

## 4. Definition of Done & PR Checklist

A card may move to **done** (merged into `development`) only when:
1. All architectural rules in [dependencies.md](dependencies.md) are respected.
2. Branch is up to date with `development`.
3. CI is green (`dotnet format uchat.slnx --verify-no-changes` and `./run-with-tests.sh` pass with zero errors — never in **bad ci**).
4. QA has signed off on the PR in **testing** and code review is approved in **for check**.
5. All commits and PR title follow Conventional Commits.
6. No secrets, connection strings, or local SQLite DB dumps (`*.db`) are committed.
