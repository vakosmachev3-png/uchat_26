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
* `Id` (`Guid`, Primary Key)
* `Username` (`string`, Unique Index, Not Null)
* `PasswordHash` (`string`, Not Null — PBKDF2-SHA256 derived key)
* `PasswordSalt` (`string`, Not Null — per-user random salt)
* `Email` (`string`, Unique)
* `CreatedAt` (`DateTimeOffset`, Not Null)

### `Messages`
* `Id` (`Guid` / `int`, Primary Key)
* `SenderId` (`FK -> Users.Id`, Indexed, Not Null)
* `RecipientId` (`FK -> Users.Id`, Indexed, Not Null)
* `Content` (`string`, Not Null, max length enforced by protocol validation)
* `SentAt` (`DateTimeOffset`, Indexed, Not Null)
* `IsEdited` (`bool`, Not Null)
* `EditedAt` (`DateTimeOffset`)

*(Future schema additions—such as `Rooms`, `RoomMembers`—must be added via new versioned EF Core migrations without modifying historical migrations.)*

## 3. Records Overview (v1.0 MVP)

### `ChatMessage`
* `Id` (`Guid`)
* `From` (`Guid`)
* `To` (`Guid`)
* `Content` (`string`)
* `SentAt` (`DateTimeOffset`)
* `IsEdited` (`bool`)
* `EditedAt` (`DateTimeOffset?`)

### `Users`
* `Id` (`Guid`)
* `Username` (`string`)
* `Password` (`PasswordDigest`)
* `Email` (`string`)
* `CreatedAt` (`DateTimeOffset`)

### `PasswordDigest`
* `PasswordSalt` (`string`)
* `PasswordHash` (`string`)

*(These records might be moved to other directories if needed)*

## 4. Interface Overview (v1.0 MVP)

This part demonstrates interfaces and their methods. All of the methods shown here are `Task`s and should be called via `await`. Besides, every task should be sent with a `CancellationToken` - a proper example can be found in the testing folder.

### `IUserRepository`
* `FindAccountByIdAsync`
  - parameters: `Guid`, `CancellationToken`
  - returns: `StoredAccount?`
* `FindAccountByNameAsync`
  - parameters: `string`, `CancellationToken`
  - returns: `StoredAccount?`
* `FindAccountByEmailAsync`
  - parameters: `string`, `CancellationToken`
  - returns: `StoredAccount?`
* `TryCreateAccountAsync`
  - parameters: `StoredAccount`, `CancellationToken`
  - returns: `bool`
* `ListUsernamesAsync`
  - parameters: `Guid`, `CancellationToken`
  - returns: `IReadOnlyList<string>` *(once again, might have to be exchanged for listing ids after the MVP)*

### `IMessageRepository`
* `GetConversationAsync`
  - parameters: `Guid` - `firstUser`, `Guid` - `secondUser`, `CancellationToken`
  - returns: `IReadOnlyList<ChatMessage>`
* `GetMessageAsync`
  - parameters: `Guid` - `messageId`, `CancellationToken`
  - returns: `ChatMessage?`
* `AddMessageAsync`
  - parameters: `Guid` - `senderId`, `Guid` - `recipientId`, `string`, `CancellationToken`
  - returns: `ChatMessage?`
* `DeleteMessageAsync`
  - parameters: `Guid` - `messageId`, `Guid` - `senderId`, `CancellationToken`
  - returns: `bool`
* `EditMessageAsync`
  - parameters: `Guid` - `messageId`, `Guid` - `senderId`, `string`, `CancellationToken`
  - returns: `ChatMessage?`
