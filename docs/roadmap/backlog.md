# Post-MVP Feature Backlog (v1.1 / v2.0+)

← [Docs Hub](../README.md) · [v1.0 MVP Wave Plan](v1-mvp/waves.md)

Features listed below are **intentionally excluded from v1.0 MVP** to guarantee a fast, stable initial release. Once `v1.0 MVP` passes end-to-end verification, promote items from this backlog into versioned roadmap folders (`docs/roadmap/v1.1-.../`).

---

## Candidate v1.1 — Messaging Quality of Life
* **Message Pagination & Infinite Scroll:** Cursor-based pagination (`?before=<messageId>&limit=50`) in `IMessageRepository`, `UChatApiClient`, and the Avalonia message list.
* **Message Editing & Soft Deletion:** `PATCH /api/messages/{id}` and `DELETE /api/messages/{id}` with `EditedAt`/`DeletedAt` columns and real-time SignalR `MessageUpdated` / `MessageDeleted` events.
* **Online Presence & Typing Indicators:** In-memory connection tracking in the SignalR hub broadcasting `UserOnline`, `UserOffline`, and `UserTyping` events to the Avalonia sidebar and chat header.
* **Persistent Sessions in SQLite:** Optional `Sessions` table with sliding expiration so active logins survive server restarts.

## Candidate v2.0 — Group Chats & Rich Media
* **Group Rooms & Channels:** `Rooms` and `RoomMembers` tables, room creation/invite endpoints, and SignalR group broadcasts.
* **Read Receipts & Unread Counters:** Per-conversation last-read message tracking and unread badge counts in the contacts sidebar.
* **File & Image Attachments:** Upload endpoint with size/MIME validation, local disk storage under `UCHAT_DATA/uploads`, and image previews in AvaloniaUI.
* **User Profiles & Avatars:** Display names, status bios, and custom avatar images.