# Module Boundaries & Dependency Architecture

← [Docs Hub](../README.md) · [Git Workflow](git-workflow.md) · [Root README](../../README.md)

These architectural rules are **version-independent** and apply to `v1.0 MVP` as well as all future expansions.

---

## 1. Project Reference Graph

```text
UChat.Protocol   (0 internal dependencies)
UChat.Security   (0 internal dependencies)
       ▲                  ▲
       │                  │
       ├── UChat.Data ────┘ (references UChat.Protocol only)
       │        ▲
       ├── UChat.App ────── (references UChat.Protocol & UChat.Security)
       │        │
       └── UChat.Server ─── (references UChat.Protocol, UChat.Security & UChat.Data)
```

* **`UChat.Security` / `UChat.Protocol`:** Zero internal project references. Keep shared contracts and cryptographic primitives completely decoupled from EF Core, ASP.NET Core, or Avalonia.
* **`UChat.Data`:** May reference `UChat.Protocol` only.
* **`UChat.App`:** May reference `UChat.Protocol` and `UChat.Security` only.
* **`UChat.Server`:** Composition root; references `UChat.Protocol`, `UChat.Security`, and `UChat.Data`.
* **`UChat.Tests`:** May reference all projects for unit, headless UI, and `WebApplicationFactory` integration testing.

---

## 2. Layer Isolation Rules

1. **Thin Server Endpoints (`UChat.Server`):**
   * Route handlers and SignalR hubs only validate incoming DTOs, invoke DI interfaces (`IUserRepository`, `IMessageRepository`, `IPasswordHasher`, `ISessionService`, `IMessageNotifier`), and map results to HTTP status codes or hub broadcasts.
   * **Zero SQL queries or cryptographic hashing logic** belong inside endpoints or hubs.
2. **Strict UI Separation (`UChat.App`):**
   * Views and CommunityToolkit.Mvvm ViewModels communicate exclusively through `UChatApiClient` and SignalR services in `UChat.Protocol`—never via raw `HttpClient` calls.
3. **Auth Transport & Secret Hygiene (`UChat.Protocol` & `UChat.Security`):**
   * Session tokens are passed exclusively in the `Authorization: Bearer <token>` HTTP header (and SignalR access token provider), never in URLs or query strings.
   * Passwords, salts, and session tokens must never appear in application logs.
4. **Testability by Design (`UChat.Tests`):**
   * `UChatApiClient` accepts `HttpClient` via constructor injection, and `UChat.Server` resolves all persistence and security services through interfaces so test suites can swap in mocks or in-memory doubles cleanly.