# Protocol (`UChat.Protocol` — Contracts, HTTP Client & SignalR) [v1.0 MVP]

← [Docs Hub](../../../README.md) · [MVP Wave Plan](../waves.md) · [Protocol Spec](../../../specs/protocol.md)  
**Related Roles:** [Server](server.md) · [App](app.md)

---

### Card 1: API Contracts, DTOs & Documentation
* **Wave:** [Wave 1](../waves.md#wave-1-interface-first-merge-gate) *(Priority 1 — unblocks [Server](server.md) and [App](app.md))*
* **Tasks:**
  * Finalize DTOs (`RegisterRequest`, `LoginRequest`, `AuthResponse`, `UserDto`, `SendMessageRequest`, `MessageDto`, `ErrorResponse`).
  * Lock in route paths and HTTP status codes with Server and document JSON request/response examples in [docs/specs/protocol.md](../../../specs/protocol.md).
* **Testing Gate (**testing** column):**
  * QA reviews DTO schemas, status codes, and contract examples for completeness before merging into `development`.

---

### Card 2: `UChatApiClient` Core Pipeline (Bearer Auth & Error Handling)
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Depends on:** [Card 1](#card-1-api-contracts-dtos--documentation)
* **Tasks:**
  * Configure base `HttpClient` setup (accepting `HttpClient` via constructor for `UChat.Tests` mock handlers).
  * Automatically attach the session token via `Authorization: Bearer <token>` header (never in URLs — see [Auth Transport](../../../architecture/dependencies.md#2-layer-isolation-rules)).
  * Centralize handling for timeouts, unreachable server errors, and non-2xx responses deserialized into `ErrorResponse`.
* **Testing Gate (**testing** column):**
  * QA tests Bearer header injection, `ErrorResponse` parsing, timeouts, and offline server exceptions using a mocked `HttpMessageHandler` before merge.

---

### Card 3: Authentication Methods in `UChatApiClient`
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Depends on:** [Card 2](#card-2-uchatapiclient-core-pipeline-bearer-auth--error-handling)
* **Tasks:**
  * Implement registration, login (storing the active Bearer token), and logout (clearing the token) in `UChatApiClient`.
* **Testing Gate (**testing** column):**
  * QA verifies token storage on login/register and token clearance on logout in `UChat.Tests` before merge.

---

### Card 4: Chat Methods & SignalR Client
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Depends on:** [Card 2](#card-2-uchatapiclient-core-pipeline-bearer-auth--error-handling)
* **Tasks:**
  * Implement user list, message history, and send-message methods in `UChatApiClient`.
  * Implement the SignalR real-time message subscription wrapper for [Server Card 3](server.md#card-3-chat-routes--validation-with-temporary-user-context) and [App Card 5](app.md#card-5-real-time-incoming-messages-signalr).
* **Testing Gate (**testing** column):**
  * QA verifies DTO serialization/deserialization for user/message calls and SignalR event subscription behavior before merge.