# Protocol & API Specification

← [Docs Hub](../README.md) · [Database Spec](database.md) · [Module Boundaries](../architecture/dependencies.md)

This living specification defines the HTTP routes, status codes, DTO contracts, and SignalR events shared between `UChat.Server`, `UChat.Protocol`, and `UChat.App`.

---

## 1. Authentication & Transport

* **Header:** Protected endpoints require `Authorization: Bearer <token>`.
* **Content-Type:** `application/json` for all request and response bodies.
* **Standard HTTP Status Codes:**
  * `200 OK` — Successful read, login, or logout.
  * `201 Created` — Account registered or message persisted.
  * `400 Bad Request` — Validation failure (empty/oversized message, weak/invalid input).
  * `401 Unauthorized` — Invalid credentials or missing/expired Bearer token.
  * `404 Not Found` — Target recipient or resource does not exist.
  * `409 Conflict` — Username/login already registered.

---

## 2. REST Endpoints (v1.0 MVP)

| Method | Route | Auth | Request DTO | Success Response | Error Codes |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `GET` | `/health` | Public | — | `200 OK` | — |
| `POST` | `/api/auth/register` | Public | `RegisterRequest` | `201 Created` (`AuthResponse`) | `400`, `409` |
| `POST` | `/api/auth/login` | Public | `LoginRequest` | `200 OK` (`AuthResponse`) | `400`, `401` |
| `POST` | `/api/auth/logout` | Bearer | — | `200 OK` | `401` |
| `GET` | `/api/users` | Bearer | — | `200 OK` (`UserDto[]`) | `401` |
| `GET` | `/api/chats/{userId}/messages` | Bearer | — | `200 OK` (`MessageDto[]`) | `401`, `404` |
| `POST` | `/api/messages` | Bearer | `SendMessageRequest` | `201 Created` (`MessageDto`) | `400`, `401`, `404` |

*(Update this table when adding future endpoints such as `/api/rooms` or `PATCH /api/messages/{id}` in post-MVP releases.)*

---

## 3. SignalR Hub Events

* **Hub Route:** `/hubs/chat` (authenticated via Bearer token).
* **Server → Client Events:**
  * `ReceiveMessage(MessageDto message)` — Pushed to the recipient (and sender's active sessions) immediately after `POST /api/messages` persists to SQLite.