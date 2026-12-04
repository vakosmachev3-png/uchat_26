# v1.0 MVP — Wave-Based Execution Plan

← [Docs Hub](../../README.md) · [Git & Trello Workflow](../../architecture/git-workflow.md) · [Post-MVP Backlog](../backlog.md)

To eliminate cross-team waiting during the **v1.0 MVP** build, development is divided into four sequential waves driven by interface-first Pull Requests targeting `development`.

| Wave | Goal | [Server](cards/server.md) | [Protocol](cards/protocol.md) | [Database](cards/database.md) | [Security](cards/security.md) | [App](cards/app.md) | Pre-Merge QA Gate (**testing**) |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **[Wave 1](#wave-1-interface-first-merge-gate)** | Unblock compilation via interface/DTO PRs to `development` | [Card 1](cards/server.md#card-1-basic-server-setup--di) *(Done)*<br>[Card 2](cards/server.md#card-2-storage-wiring--protocol-contracts) | **[Card 1](cards/protocol.md#card-1-api-contracts-dtos--documentation)** *(P1)* | **[Card 1](cards/database.md#card-1-schema-repository-interfaces--initial-migration)** *(P1)* | **[Card 1](cards/security.md#card-1-security-interfaces--pbkdf2-password-hashing)** *(P1)* | [Card 1](cards/app.md#card-1-uchatapiclient-wiring--mvvm-architecture) | Review `protocol.md`, DTOs & interface contracts before merge |
| **[Wave 2](#wave-2-parallel-core-build)** | Implement internal module logic using interfaces and stubs | [Card 3](cards/server.md#card-3-chat-routes--validation-with-temporary-user-context) | [Card 2](cards/protocol.md#card-2-uchatapiclient-core-pipeline-bearer-auth--error-handling)<br>[Card 3](cards/protocol.md#card-3-authentication-methods-in-uchatapiclient)<br>[Card 4](cards/protocol.md#card-4-chat-methods--signalr-client) | [Card 2](cards/database.md#card-2-sqlite-configuration--startup-initialization)<br>[Card 3](cards/database.md#card-3-user-repository-implementation)<br>[Card 4](cards/database.md#card-4-message-repository-implementation) | [Card 2](cards/security.md#card-2-session-token-generation-validation--revocation)<br>[Card 4](cards/security.md#card-4-environment-variables-uchat_data--uchat_server) | [Card 2](cards/app.md#card-2-login--registration-screen-with-error-handling)<br>[Card 3](cards/app.md#card-3-contacts-list--conversation-switching)<br>[Card 4](cards/app.md#card-4-private-message-history--composer) | Verify `UChatApiClient` (mock handler), SQLite migrations & stubbed chat routes |
| **[Wave 3](#wave-3-layer-wiring--integration)** | Swap stubs for real implementations & connect SignalR | [Card 4](cards/server.md#card-4-security-wiring--auth--session-pipeline) | Assist SignalR hub/client wiring | Assist DI wiring & query edge cases | Assist session middleware & `401` checks | [Card 5](cards/app.md#card-5-real-time-incoming-messages-signalr)<br>[Card 6](cards/app.md#card-6-loading-connection-loss--logout-states) | Verify auth flows, `401`/`400`/`404` API tests (`WebApplicationFactory`) & live SignalR |
| **[Wave 4](#wave-4-persistence-scripts--end-to-end-verification)** | Verify persistence, env configs, Linux scripts & release readiness | Bugfixes & [standards](../../architecture/dependencies.md) review | Finalize [protocol.md](../../specs/protocol.md) | [Card 5](cards/database.md#card-5-restart-persistence-verification) | [Card 3](cards/security.md#card-3-url--log-secret-hygiene-audit)<br>[Card 5](cards/security.md#card-5-linux-launch-scripts--startup-documentation) | UI polish & reconnect testing | Full-stack E2E smoke test before `release/v1.0.0` → **merged into main** |

---

## Wave 1: Interface-First Merge Gate
Owners open lightweight PRs targeting `development` containing **public interfaces, DTOs, and models** (moving cards through **testing** and **for check** into **done**):
* **[Protocol — Card 1](cards/protocol.md#card-1-api-contracts-dtos--documentation):** Merges DTOs, routes, status codes, and [specs/protocol.md](../../specs/protocol.md).
* **[Database — Card 1](cards/database.md#card-1-schema-repository-interfaces--initial-migration):** Merges `IUserRepository`, `IMessageRepository`, and entities so `UChat.Server` can register them in DI immediately.
* **[Security — Card 1](cards/security.md#card-1-security-interfaces--pbkdf2-password-hashing):** Merges `IPasswordHasher` and `ISessionService` signatures.
* **[Server — Card 2](cards/server.md#card-2-storage-wiring--protocol-contracts) & [App — Card 1](cards/app.md#card-1-uchatapiclient-wiring--mvvm-architecture):** Wire DI shells and MVVM base classes.

Once these PRs reach **done** (merged into `development`), every developer pulls `development` and can compile against real project types.

## Wave 2: Parallel Core Build
Each teammate works independently on a `feat/<issue-id>-<desc>` branch off `development`:
* **[Server — Card 3](cards/server.md#card-3-chat-routes--validation-with-temporary-user-context):** Implements `/users` and `/messages` endpoints against repository interfaces using a temporary `ICurrentUser` stub (`X-User-Id` header).
* **[Protocol — Cards 2–4](cards/protocol.md):** Builds `UChatApiClient` (Bearer auth, error handling) and the SignalR client wrapper.
* **[Database — Cards 2–4](cards/database.md):** Configures SQLite (`WAL`, foreign keys), initial migration, startup DB creation, and both repositories.
* **[Security — Cards 2 & 4](cards/security.md):** Implements PBKDF2-SHA256 hashing, session tokens, and `UCHAT_DATA` / `UCHAT_SERVER` config.
* **[App — Cards 2–4](cards/app.md):** Builds Login/Register, Contacts sidebar, and Private Chat views wired to `UChatApiClient`.
* **QA On-the-Go (**testing** column):** Verifies each PR branch (including `UChatApiClient` unit tests and endpoint validation) before **for check** and merge into `development`.

## Wave 3: Layer Wiring & Integration
Once Wave 2 PRs are in **done**, stubs are replaced with production implementations:
* **[Server — Card 4](cards/server.md#card-4-security-wiring--auth--session-pipeline):** Wires real EF Core repositories, `IPasswordHasher`, `ISessionService`, `/register`, `/login`, `/logout`, session middleware (`401`), and SignalR message notifications.
* **[App — Cards 5–6](cards/app.md):** Connects live incoming SignalR events and loading, connection-loss, and logout states.
* **QA On-the-Go (**testing** column):** Runs `WebApplicationFactory<Program>` integration tests and multi-client SignalR checks on the wiring PRs before merge.

## Wave 4: Persistence, Scripts & Release (`merged into main`)
* **[Database — Card 5](cards/database.md#card-5-restart-persistence-verification):** Verifies account and message persistence in `data/uchat.db` across server restarts.
* **[Security — Cards 3 & 5](cards/security.md):** Audits URLs/logs for secret leaks, verifies Linux scripts (`run.sh`, `server.sh`, `client.sh`), and updates startup docs.
* **Release Gate:** Once all Wave 4 cards reach **done** in `development` and pass full-stack E2E smoke testing via `./run-with-tests.sh`, cut `release/v1.0.0`, merge into `main`, and move cards to **merged into main**.