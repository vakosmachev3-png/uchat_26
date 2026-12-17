# Server (`UChat.Server` — ASP.NET Core) [v1.0 MVP]

← [Docs Hub](../../../README.md) · [MVP Wave Plan](../waves.md) · [Git & Trello Workflow](../../../architecture/git-workflow.md)  
**Related Roles:** [Protocol](protocol.md) · [Database](database.md) · [Security](security.md)

---

### Card 1: Basic Server Setup & DI
* **Wave:** [Wave 1](../waves.md#wave-1-interface-first-merge-gate) *(Done)*
* **Tasks:**
  * Build the ASP.NET Core server (`UChat.Server`) using DI.
  * Keep and verify the `/health` endpoint.

---

### Card 2: Storage Wiring & Protocol Contracts
* **Wave:** [Wave 1](../waves.md#wave-1-interface-first-merge-gate)
* **Depends on:** [Protocol Card 1](protocol.md#card-1-api-contracts-dtos--documentation), [Database Card 1](database.md#card-1-schema-repository-interfaces--initial-migration)
* **Tasks:**
  * Connect `UChat.Server` to `IUserRepository` and `IMessageRepository` in DI (use an in-memory stub if needed before SQLite queries finish).
  * Define shared error DTO responses and lock in HTTP status code mappings (`200`, `201`, `400`, `401`, `404`, `409`) per [Protocol Spec](../../../specs/protocol.md).
* **Testing Gate (**testing** column):**
  * Verify DI container resolves all services cleanly on startup without missing registrations.

---

### Card 3: Chat Routes & Validation (with Temporary User Context)
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Depends on:** [Card 2](#card-2-storage-wiring--protocol-contracts)
* **Tasks:**
  * Implement `GET /api/users`, `GET /api/chats/{userId}/messages`, and `POST /api/messages` against the repository interfaces.
  * Validate recipient existence (`404`) and non-empty / max message length (`400`) before saving.
  * Use a temporary `ICurrentUser` stub (`X-User-Id` header) for the sender ID until `UChat.Security` is wired.
  * Trigger a notifier abstraction (`IMessageNotifier`) after saving a message for SignalR delivery ([Protocol Card 4](protocol.md#card-4-chat-methods--signalr-client)).
* **Testing Gate (**testing** column):**
  * QA verifies `200`/`201` happy paths and `400`/`404` validation errors on the PR branch before merging into `development`.

---

### Card 4: Security Wiring & Auth / Session Pipeline
* **Wave:** [Wave 3](../waves.md#wave-3-layer-wiring--integration)
* **Depends on:** [Card 3](#card-3-chat-routes--validation-with-temporary-user-context), [Security Card 1](security.md#card-1-security-interfaces--pbkdf2-password-hashing), [Security Card 2](security.md#card-2-session-token-generation-validation--revocation)
* **Tasks:**
  * Register real EF Core SQLite repositories, `IPasswordHasher`, and `ISessionService` in DI.
  * Implement `POST /api/auth/register`, `POST /api/auth/login`, and `POST /api/auth/logout` using repository and security interfaces.
  * Add session verification middleware/filter on protected routes (`401 Unauthorized` on missing/invalid tokens) and replace the temporary user stub with the authenticated user ID.
  * Verify compliance with [Thin Server Endpoints](../../../architecture/dependencies.md#2-layer-isolation-rules) (no SQL or hashing in route handlers).
* **Testing Gate (**testing** column):**
  * QA runs `WebApplicationFactory<Program>` tests verifying `/register`, `/login`, `/logout`, `401` rejection without valid Bearer tokens, and live SignalR triggers before merge.