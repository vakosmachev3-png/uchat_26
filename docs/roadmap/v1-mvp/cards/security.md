# Security & Hashing (`UChat.Security` & Runtime Config) [v1.0 MVP]

← [Docs Hub](../../../README.md) · [MVP Wave Plan](../waves.md) · [Git & Trello Workflow](../../../architecture/git-workflow.md)  
**Related Roles:** [Server](server.md) · [Database](database.md)

---

### Card 1: Security Interfaces & PBKDF2 Password Hashing
* **Wave:** [Wave 1](../waves.md#wave-1-interface-first-merge-gate) *(Priority 1 — unblocks [Server Card 4](server.md#card-4-security-wiring--auth--session-pipeline))*
* **Tasks:**
  * Define `IPasswordHasher` and `ISessionService` interfaces for DI (keeping zero internal project dependencies per [Architecture](../../../architecture/dependencies.md#1-project-reference-graph)).
  * Implement PBKDF2-SHA256 password hashing with a random salt (`RandomNumberGenerator`) and constant-time verification without storing plaintext passwords.
* **Testing Gate (**testing** column):**
  * QA verifies unique salts per hash, valid password acceptance, and invalid password rejection in `UChat.Tests` before merge.

---

### Card 2: Session Token Generation, Validation & Revocation
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Depends on:** [Card 1](#card-1-security-interfaces--pbkdf2-password-hashing)
* **Tasks:**
  * Implement random session token generation on registration/login, token validation on protected requests, and token revocation on logout.
* **Testing Gate (**testing** column):**
  * QA verifies token uniqueness, valid lookup, and immediate invalidation after revocation before merge.

---

### Card 3: URL & Log Secret Hygiene Audit
* **Wave:** [Wave 4](../waves.md#wave-4-persistence-scripts--end-to-end-verification)
* **Depends on:** [Server Card 4](server.md#card-4-security-wiring--auth--session-pipeline), [Protocol Card 2](protocol.md#card-2-uchatapiclient-core-pipeline-bearer-auth--error-handling)
* **Tasks:**
  * Verify across server and client flows that passwords and session tokens never appear in URLs/query strings or application logs ([Secret Hygiene](../../../architecture/dependencies.md#2-layer-isolation-rules)).
* **Testing Gate (**testing** column):**
  * QA inspects server console output and HTTP request logs during auth and chat flows to confirm zero secret leakage.

---

### Card 4: Environment Variables (`UCHAT_DATA` & `UCHAT_SERVER`)
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Tasks:**
  * Configure `UCHAT_DATA` (SQLite database directory/path for [Database Card 2](database.md#card-2-sqlite-configuration--startup-initialization)) and `UCHAT_SERVER` (server URL/bind address alongside `UCHAT_PORT`) with defaults across configuration and scripts.
* **Testing Gate (**testing** column):**
  * QA tests overriding `UCHAT_DATA` and `UCHAT_SERVER` to confirm custom DB paths and ports take effect properly.

---

### Card 5: Linux Launch Scripts & Startup Documentation
* **Wave:** [Wave 4](../waves.md#wave-4-persistence-scripts--end-to-end-verification)
* **Depends on:** [Card 4](#card-4-environment-variables-uchat_data--uchat_server)
* **Tasks:**
  * Verify `run.sh`, `run-with-tests.sh`, `server.sh`, and `client.sh` on Linux and update startup documentation in [README.md](../../../../README.md) with environment variable usage and SQLite database location.
* **Testing Gate (**testing** column):**
  * QA runs `./run.sh` and `./run-with-tests.sh` on Linux in a clean environment before merging into `development`.