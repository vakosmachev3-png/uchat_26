# Database (`UChat.Data` — EF Core SQLite) [v1.0 MVP]

← [Docs Hub](../../../README.md) · [MVP Wave Plan](../waves.md) · [Database Spec](../../../specs/database.md)  
**Related Roles:** [Server](server.md) · [Security](security.md)

---

### Card 1: Schema, Repository Interfaces & Initial Migration
* **Wave:** [Wave 1](../waves.md#wave-1-interface-first-merge-gate) *(Priority 1 — unblocks [Server Card 2](server.md#card-2-storage-wiring--protocol-contracts))*
* **Tasks:**
  * Approve `Users` and `Messages` tables, primary/foreign keys, constraints, and indexes in [docs/specs/database.md](../../../specs/database.md).
  * Expose `IUserRepository` and `IMessageRepository` interfaces for `UChat.Server` DI.
  * Generate and verify the versioned initial EF Core migration (`uchat.slnx`).
* **Testing Gate (**testing** column):**
  * QA verifies migration applies cleanly on an empty SQLite database before merging into `development`.

---

### Card 2: SQLite Configuration & Startup Initialization
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Depends on:** [Card 1](#card-1-schema-repository-interfaces--initial-migration)
* **Tasks:**
  * Configure `AppDbContext` with `PRAGMA foreign_keys = ON` and `PRAGMA journal_mode = WAL`.
  * Auto-create the target directory (`data/` or `UCHAT_DATA` from [Security Card 4](security.md#card-4-environment-variables-uchat_data--uchat_server)) and `uchat.db` on first startup and apply pending migrations.
* **Testing Gate (**testing** column):**
  * QA verifies `PRAGMA foreign_keys` and `WAL` mode are active and automatic directory/DB creation succeeds on a fresh start.

---

### Card 3: User Repository Implementation
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Depends on:** [Card 2](#card-2-sqlite-configuration--startup-initialization)
* **Tasks:**
  * Implement EF Core queries for creating accounts, looking up users by ID or credentials, and listing registered users.
* **Testing Gate (**testing** column):**
  * QA verifies duplicate username constraint errors and user lookup queries against SQLite in `UChat.Tests` before merge.

---

### Card 4: Message Repository Implementation
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Depends on:** [Card 2](#card-2-sqlite-configuration--startup-initialization)
* **Tasks:**
  * Implement EF Core queries for saving private messages and reading chronological dialog history between two users.
* **Testing Gate (**testing** column):**
  * QA verifies foreign-key enforcement and chronological ordering of private dialogs between two users before merge.

---

### Card 5: Restart Persistence Verification
* **Wave:** [Wave 4](../waves.md#wave-4-persistence-scripts--end-to-end-verification)
* **Depends on:** [Server Card 4](server.md#card-4-security-wiring--auth--session-pipeline)
* **Tasks:**
  * Verify that registered accounts and sent messages are persisted in `data/uchat.db` and remain available after restarting `UChat.Server`.
* **Testing Gate (**testing** column):**
  * QA executes a server stop/restart smoke test confirming accounts and chat history reload intact before cutting `release/v1.0.0`.