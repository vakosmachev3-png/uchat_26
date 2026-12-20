# Database & Storage Specification

← [Docs Hub](../README.md) · [Protocol Spec](protocol.md) · [Module Boundaries](../architecture/dependencies.md)

This living specification defines the EF Core SQLite storage configuration, schema conventions, file storage, backups, and repository boundaries in `UChat.Data`.

---

## 1. Runtime Configuration

* **Data Directory:** `data/` in the repository root, overridable via `UCHAT_DATA`. `UCHAT_DATA` is a **directory**, not a file path. It contains:
  * `uchat.db` — the SQLite database.
  * `uploads/` — the files attached to messages.
  * `UChatConfig` in `UChat.Security` also accepts a path ending in `.db`, and the `UChat:DataPath` setting. `UChat.Data` supports neither yet: it would create a directory with that name, or ignore the setting. Until the two are aligned, set `UCHAT_DATA` to a directory.
* **Startup Lifecycle:** `SqliteChatRepository.InitializeAsync()` creates the data directory if missing and applies pending EF Core migrations (`db.Database.MigrateAsync()`). `UChat.Server` calls it on boot.
* **Required Connection Pragmas** (set on every connection by `SqlitePragmaInterceptor`):
  * `PRAGMA foreign_keys = ON;` — Enforces referential integrity between `Users`, `Messages` and `MessageReactions`.
  * `PRAGMA journal_mode = WAL;` — Enables concurrent reads while Kestrel writes incoming messages.

---

## 2. Schema Overview

### `Users`
* `Id` (`Guid`, Primary Key)
* `Username` (`string`, Unique Index, Not Null, case-insensitive, 3–32 characters from `A-Z a-z 0-9 _ . -`)
* `PasswordHash` (`string`, Not Null — PBKDF2-SHA256 derived key)
* `PasswordSalt` (`string`, Not Null — per-user random salt)
* `Email` (`string`, Not Null, unique unless empty, case-insensitive — an empty string means "no email")
* `DisplayName` (`string`, optional)
* `Bio` (`string`, optional)
* `AvatarColor` (`string`, optional)
* `AvatarData` (`BLOB`, optional — the avatar image itself, max 20 MB)
* `CreatedAt` (`DateTimeOffset`, Not Null)

The avatar fields match `UserProfileDto` and `UpdateProfileRequest` in the [protocol](protocol.md). There is no avatar URL.

### `Messages`
* `Id` (`Guid`, Primary Key)
* `SenderId` (`FK -> Users.Id`, Indexed, Not Null)
* `RecipientId` (`FK -> Users.Id`, Indexed, Not Null)
* `Content` (`string`, optional — `NULL` for messages that contain only a file)
* `SentAt` (`DateTimeOffset`, Indexed, Not Null)
* `IsEdited` (`bool`, Not Null)
* `EditedAt` (`DateTimeOffset`, optional)
* `AttachmentUrl` (`string`, optional, Unique Index)
* `AttachmentName` (`string`, optional — original file name, for display only)
* `AttachmentContentType` (`string`, optional)
* `AttachmentSizeBytes` (`long`, optional)

Check constraints:
* `CK_Messages_Message_Content` — a message needs non-blank `Content` or an `AttachmentUrl`.
* `CK_Messages_Message_Attachment` — the four `Attachment*` columns are either all empty or all filled, with a size above 0.

### `MessageReactions`
* `MessageId` (`FK -> Messages.Id`, deleted together with the message)
* `UserId` (`FK -> Users.Id`, Indexed, deleted together with the user)
* `Emoji` (`string`, Not Null)
* Primary Key: (`MessageId`, `UserId`, `Emoji`) — a user can add each emoji to a message only once.

### Conventions
* `DateTimeOffset` values are stored as UTC ticks (`INTEGER`), because the SQLite provider cannot order or compare them otherwise.
* SQLite ignores `HasMaxLength`. A limit that must hold needs a check constraint or a check in code.

### Migrations

| Migration | Changes |
| :--- | :--- |
| `InitialCreate` | `Users` and `Messages` |
| `Uchat2.0_Wave1` | Profile and avatar columns, nullable `Content`, `Attachment*` columns with check constraints, `MessageReactions` |
| `Uchat2.0_Wave1_ReactionKeyAndAttachmentIndex` | `MessageReactions` key changed to (`MessageId`, `UserId`, `Emoji`), unique index on `AttachmentUrl` |

*(Future schema additions—such as `Rooms`, `RoomMembers`—must be added via new versioned EF Core migrations without modifying historical migrations.)*

---

## 3. File Attachments

`AttachmentStorage` saves files to `<data directory>/uploads`.

### Rules
* **Size:** at most 20 MB per file (`AttachmentStorage.MaxFileSizeBytes`, 20 × 1024 × 1024 bytes). The limit is checked while the file is being received, so a larger upload is stopped early and leaves nothing on disk. The same limit applies to `AvatarData`. Exceeding it throws `InvalidDataException`.
* **One file per message:** a message holds a single `StoredAttachment`, and the unique index on `AttachmentUrl` stops a file from being used by two messages. Reusing a file throws `InvalidOperationException`.
* **Names:** files are stored under a random id without an extension. The original name is only kept in `AttachmentName`, with any folder path removed, so a file name can never point outside `uploads`.
* **URL:** `/uploads/<id>`. It identifies the file and does not give access to it.
* **Download access:** `OpenReadAsync` takes the id of the user asking for the file and returns it only if that user is the sender or recipient of the message. In every other case (no access, unknown URL, file not sent yet, file missing) it returns `null`, so the caller cannot tell whether the file exists.
* **Deletion:** `DeleteMessageAsync` deletes the message, its reactions and its file. If the file cannot be deleted, the message is kept and the error is thrown.

### Sending a file
1. Call `IAttachmentStorage.SaveAsync` with the uploaded stream.
2. Pass the returned `StoredAttachment` to `IMessageRepository.AddMessageAsync`.
3. If `AddMessageAsync` returns `null` or throws, call `IAttachmentStorage.Delete` with the URL. Otherwise the file stays on disk without a message.

### Required from the server
* Register `IAttachmentStorage` and `IBackupService` in `AddUChatServer()`.
* Add upload and download endpoints. Use the user id from the session for downloads, never one sent by the client.
* Accept only one file per upload request.
* Call `IAttachmentStorage.Delete` only for cleanup after a failed send: it does not check who is asking.
* Do not trust the content type sent by the client, and send files as downloads rather than displaying them inline.

---

## 4. Backups

`BackupService.CreateBackupAsync` creates `uchat_<UTC timestamp>.zip` in the given directory and returns its path. The archive contains:
* `uchat.db` — a consistent copy made with `VACUUM INTO`, including changes that are still in the WAL file. It is safe to run while the server is working.
* `uploads/` — all attached files. Uploads that are still in progress are skipped.

The database is copied before the files. A message deleted while the backup is running can therefore be in the backup without its file.

Backups contain private messages and password hashes: keep them outside the repository, and preferably on another disk. Nothing runs backups automatically yet.

### Restoring
1. Stop the server.
2. Remove `uchat.db`, `uchat.db-wal`, `uchat.db-shm` and `uploads/` from the data directory.
3. Extract the archive into the data directory.
4. Start the server.

---

## 5. Records Overview

### `ChatMessage`
* `Id` (`Guid`)
* `From` (`Guid`)
* `To` (`Guid`)
* `SentAt` (`DateTimeOffset`)
* `Text` (`string` — an empty string for messages that contain only a file, never `null`)
* `IsEdited` (`bool`)
* `EditedAt` (`DateTimeOffset?`)
* `Attachment` (`StoredAttachment?`)
* `Reactions` (`IReadOnlyList<StoredReaction>?` — always filled by the repository, empty if there are none)

### `StoredAccount`
* `Id` (`Guid`)
* `Username` (`string`)
* `Password` (`PasswordDigest`)
* `CreatedAt` (`DateTimeOffset`)
* `Email` (`string?`)
* `DisplayName` (`string?`)
* `Bio` (`string?`)
* `AvatarColor` (`string?`)
* `AvatarData` (`byte[]?`)

### `PasswordDigest`
* `Salt` (`string`)
* `Hash` (`string`)

### `StoredAttachment`
* `Url` (`string`)
* `FileName` (`string`)
* `ContentType` (`string`)
* `SizeBytes` (`long`)

### `AttachmentDownload`
* `Content` (`Stream` — must be disposed by the caller)
* `Attachment` (`StoredAttachment`)

### `StoredReaction`
* `Emoji` (`string`)
* `Count` (`int`)
* `Usernames` (`IReadOnlyList<string>`)

### `MessageReaction`
* `MessageId` (`Guid`)
* `UserId` (`Guid`)
* `Emoji` (`string`)

*(These records might be moved to other directories if needed)*

---

## 6. Interface Overview

This part demonstrates interfaces and their methods. All of the methods shown here are `Task`s and should be called via `await`, except `IAttachmentStorage.Delete`. Besides, every task should be sent with a `CancellationToken` - a proper example can be found in the testing folder.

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
  - returns: `bool` - `false` if the id, username or email is taken
* `UpdateProfileAsync`
  - parameters: `Guid` - `userId`, `string?` - `newUsername`, `string?` - `displayName`, `string?` - `email`, `string?` - `bio`, `string?` - `avatarColor`, `byte[]?` - `avatarData`, `CancellationToken`
  - returns: `StoredAccount?` - `null` if the user doesn't exist
  - replaces the whole profile: `null` clears a field, except `newUsername`, where `null` keeps the current one
  - throws `InvalidOperationException` if the username or email is taken
* `ListUsernamesAsync`
  - parameters: `Guid`, `CancellationToken`
  - returns: `IReadOnlyList<string>` *(once again, might have to be exchanged for listing ids after the MVP)*
* `GetAllUsersAsync`
  - parameters: `CancellationToken`
  - returns: `IReadOnlyList<StoredAccount>` - includes every avatar and password digest, so never send it to clients directly

### `IMessageRepository`
* `GetConversationAsync`
  - parameters: `Guid` - `firstUser`, `Guid` - `secondUser`, `CancellationToken`
  - returns: `IReadOnlyList<ChatMessage>`
* `GetMessageAsync`
  - parameters: `Guid` - `messageId`, `CancellationToken`
  - returns: `ChatMessage?`
* `AddMessageAsync`
  - parameters: `Guid` - `senderId`, `Guid` - `recipientId`, `string?` - `text`, `StoredAttachment?` - `attachment`, `CancellationToken`
  - a shorter version without `attachment` is available for text messages
  - returns: `ChatMessage?` - `null` if the sender or recipient doesn't exist
* `DeleteMessageAsync`
  - parameters: `Guid` - `messageId`, `Guid` - `senderId`, `CancellationToken`
  - returns: `bool`
  - also deletes the attached file
* `EditMessageAsync`
  - parameters: `Guid` - `messageId`, `string` - `text`, `Guid` - `senderId`, `CancellationToken`
  - returns: `ChatMessage?`
  - changes only the text, the attached file stays the same
* `ToggleReactionAsync`
  - parameters: `Guid` - `messageId`, `Guid` - `userId`, `string` - `emoji`, `CancellationToken`
  - returns: `IReadOnlyList<StoredReaction>?` - all reactions of the message after the change, `null` if the message or user doesn't exist
  - does not check that the user belongs to the conversation, the server has to

### `IAttachmentStorage`
* `SaveAsync`
  - parameters: `Stream` - `content`, `string` - `fileName`, `string` - `contentType`, `CancellationToken`
  - returns: `StoredAttachment`
* `OpenReadAsync`
  - parameters: `string` - `url`, `Guid` - `userId`, `CancellationToken`
  - returns: `AttachmentDownload?` - `null` if the user is neither the sender nor the recipient
* `Delete`
  - parameters: `string` - `url`
  - returns: `bool`

### `IBackupService`
* `CreateBackupAsync`
  - parameters: `string` - `destinationDirectory`, `CancellationToken`
  - returns: `string` - path of the created archive

---

## 7. Persistence Tests

All tests are in `tests/UChat.Tests/Data`. Each one uses its own temporary data directory, never `data/`.

| Tests | What they cover |
| :--- | :--- |
| `AccountTests`, `MessageTests`, `ProfileTests`, `ReactionAndAttachmentTests` | Repository methods and database constraints |
| `AttachmentStorageTests`, `AttachmentLifecycleTests` | File limits, download access, deletion, backups |
| `StartupTests`, `PersistenceTests` | Migrations, schema, reopening the database |
| `PersistenceE2ETests` | The real server on SQLite, started through `WebApplicationFactory` |

### End-to-end scenarios (`PersistenceE2ETests`)

`E2eServer` starts the real server. To prove that data is on disk, each test stops the server and starts a new one on the same data directory before checking the result.
* **Avatar:** `AvatarColor` and `AvatarData` survive a restart, and stay empty after being removed.
* **Reactions:** added and removed reactions survive a restart, and deleting the message over HTTP removes its reactions.
* **Attachments:** the name, type, size and exact content of a binary and a text file survive a restart. The sender and recipient can read the file, another user cannot. A message with only a file arrives over HTTP with empty text. Only the sender can delete the message over HTTP, which also deletes the file.

Registration, login, and sending, reading and deleting messages go over HTTP through `ApiClient`. The server has no endpoints yet for profiles, reactions and attachments, so these steps call the repositories of the running server and `AttachmentStorage` directly. Switch them to HTTP once the endpoints exist.

### QA gate

Before merging into `development`, this must pass on the PR branch:

```bash
dotnet test uchat.slnx --filter "FullyQualifiedName~PersistenceE2ETests"
```
