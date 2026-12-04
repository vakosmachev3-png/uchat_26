# UChat Internal Engineering Hub

← [Back to Root README](../README.md)

This documentation is organized into **three modular layers** so evergreen engineering rules stay separate from evolving technical specs and versioned release roadmaps:

1. **`architecture/`** — Project boundaries, dependency rules, Git branching (`development` / `main`), and our 8-column Trello workflow.
2. **`specs/`** — Living technical contracts (REST/SignalR protocol and database schema) updated incrementally as features ship.
3. **`roadmap/`** — Version-scoped execution plans (`v1-mvp/`, future `v1.1/`, `v2.0/`) and a post-MVP feature backlog.

---

## Documentation Index

### 1. Evergreen Architecture & Standards
* **[Module Boundaries & Dependencies](architecture/dependencies.md)** — Allowed project references, thin server endpoints, MVVM separation, and secret hygiene.
* **[Git & Trello Workflow](architecture/git-workflow.md)** — `development` branching, Conventional Commits, 8-column Trello board lifecycle, and Definition of Done.

### 2. Living Technical Specifications
* **[Protocol & API Specification](specs/protocol.md)** — REST routes, HTTP status codes, DTO contracts, and SignalR hub events.
* **[Database & Storage Specification](specs/database.md)** — SQLite configuration (`WAL`, foreign keys), entity schema, and repository contracts.

### 3. Release Roadmaps & Trello Cards
* **[v1.0 MVP — Wave Execution Plan](roadmap/v1-mvp/waves.md)** — Four-wave parallel schedule with on-the-go QA gates before merging into `development`:
  * [Server (`UChat.Server`)](roadmap/v1-mvp/cards/server.md)
  * [Protocol (`UChat.Protocol`)](roadmap/v1-mvp/cards/protocol.md)
  * [Database (`UChat.Data`)](roadmap/v1-mvp/cards/database.md)
  * [Security (`UChat.Security`)](roadmap/v1-mvp/cards/security.md)
  * [App (`UChat.App`)](roadmap/v1-mvp/cards/app.md)
* **[Post-MVP Feature Backlog](roadmap/backlog.md)** — Scoped enhancements queued for `v1.1` and `v2.0` once MVP ships.

---

## How to Add a New Release Milestone

When `v1.0 MVP` is merged into `main` and you are ready to expand:
1. Create a new folder under `docs/roadmap/` (e.g., `docs/roadmap/v1.1-groups/`).
2. Promote target features from [roadmap/backlog.md](roadmap/backlog.md) into a new `waves.md` and role card files inside that milestone folder.
3. Extend [specs/protocol.md](specs/protocol.md) and [specs/database.md](specs/database.md) with the new DTOs, routes, and EF Core migrations while keeping [architecture/dependencies.md](architecture/dependencies.md) intact.