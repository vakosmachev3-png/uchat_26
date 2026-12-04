# Database & Storage Specification

← [Docs Hub](../README.md) · [Protocol Spec](protocol.md) · [Module Boundaries](../architecture/dependencies.md)

This living specification defines the EF Core SQLite storage configuration, schema conventions, and repository boundaries in `UChat.Data`.

---

## 1. SQLite Runtime Configuration

* **Default File Path:** `data/uchat.db` (overridable via `UCHAT_DATA`).
* **Startup Lifecycle:** On server boot, `UChat.Data` creates the target directory if missing and applies pending EF Core migrations (`db.Database.MigrateAsync()`).
* **Required Connection Pragmas:**
  * `PRAGMA foreign_keys = ON;` — Enforces referential integrity between `Messages` and `Users`.
  * `PRAGMA journal_mode = WAL;` — Enables concurrent reads while Kestrel writes incoming messages.

---

## 2. Schema Overview (v1.0 MVP)

### `Users`
* `Id` (`Guid` / `int`, Primary Key)
* `Username` (`string`, Unique Index, Not Null)
* `PasswordHash` (`string`, Not Null — PBKDF2-SHA256 derived key)
* `PasswordSalt` (`string`, Not Null — per-user random salt)
* `CreatedAt` (`DateTimeOffset`, Not Null)

### `Messages`
* `Id` (`Guid` / `int`, Primary Key)
* `SenderId` (`FK -> Users.Id`, Indexed, Not Null)
* `RecipientId` (`FK -> Users.Id`, Indexed, Not Null)
* `Content` (`string`, Not Null, max length enforced by protocol validation)
* `SentAt` (`DateTimeOffset`, Indexed, Not Null)

*(Future schema additions—such as `Rooms`, `RoomMembers`, `EditedAt`, or `DeletedAt`—must be added via new versioned EF Core migrations without modifying historical migrations.)*