# Database & Storage Specification

← [Docs Hub](../README.md) · [Protocol Spec](protocol.md) · [Module Boundaries](../architecture/dependencies.md)

This living specification defines the EF Core SQLite storage configuration, schema conventions, file storage, backups, and repository boundaries in `UChat.Data`.

---

## 1. Runtime Configuration

* **Data Directory:** `data/` in the repository root, overridable via `UCHAT_DATA`. `UCHAT_DATA` is a **directory**, not a file path. It contains:
  * `uchat.db` — the SQLite database.
  * `uploads/` — the files attached to messages.
  * `avatars/` — avatar images.
  * `UChatConfig` in `UChat.Security` also accepts a path ending in `.db`, and the `UChat:DataPath` setting. `UChat.Data` supports neither yet: it would create a directory with that name, or ignore the setting. Until the two are aligned, set `UCHAT_DATA` to a directory.
* **Startup Lifecycle:** `SqliteChatRepository.InitializeAsync()` creates the data directory if missing and applies pending EF Core migrations (`db.Database.MigrateAsync()`). `UChat.Server` calls it on boot.
* **Required Connection Pragmas** (set on every connection by `SqlitePragmaInterceptor`):
  * `PRAGMA foreign_keys = ON;` — Enforces referential integrity between all tables.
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
* `AvatarUrl` (`string`, optional — set by `AvatarStorage`, see section 3)
* `CreatedAt` (`DateTimeOffset`, Not Null)

### `Messages`
* `Id` (`Guid`, Primary Key)
* `SenderId` (`FK -> Users.Id`, Indexed, Not Null)
* `RecipientId` (`FK -> Users.Id`, Indexed, optional — filled for direct messages)
* `RoomId` (`FK -> Rooms.Id`, Indexed, optional — filled for room messages)
* `Content` (`string`, optional — `NULL` for messages that contain only a file)
* `SentAt` (`DateTimeOffset`, Indexed, Not Null)
* `IsEdited` (`bool`, Not Null)
* `EditedAt` (`DateTimeOffset`, optional)

Check constraints:
* `CK_Messages_Message_Target` — exactly one of `RecipientId` and `RoomId` is filled: `(RecipientId IS NULL) != (RoomId IS NULL)`. The parentheses are required, SQLite reads the expression differently without them.
* `CK_Messages_Message_Content` — `Content` is either `NULL` or not blank.

A check constraint cannot look into another table, so the rule "a message needs text or at least one file" is enforced by the repository and `AttachmentStorage`.

### `Attachments`
* `Id` (`Guid`, Primary Key — also the file name in `uploads/`)
* `UploaderId` (`FK -> Users.Id`, Indexed, Not Null)
* `MessageId` (`FK -> Messages.Id`, Indexed, optional — `NULL` until the file is sent, deleted together with the message)
* `FileName` (`string`, Not Null — original file name, for display only)
* `ContentType` (`string`, Not Null)
* `SizeBytes` (`long`, Not Null, check constraint: above 0)
* `CreatedAt` (`DateTimeOffset`, Not Null)

### `MessageReactions`
* `MessageId` (`FK -> Messages.Id`, deleted together with the message)
* `UserId` (`FK -> Users.Id`, Indexed, deleted together with the user)
* `Emoji` (`string`, Not Null)
* Primary Key: (`MessageId`, `UserId`, `Emoji`) — a user can add each emoji to a message only once.

### `Contacts`
* `OwnerId` (`FK -> Users.Id`, deleted together with the user)
* `ContactUserId` (`FK -> Users.Id`, Indexed, deleted together with the user)
* Primary Key: (`OwnerId`, `ContactUserId`)
* Check constraint `CK_Contacts_NotSelf` — `OwnerId <> ContactUserId`.

Contacts are one-way: adding somebody does not add you to their contacts.

### `PinnedUsers`
* `OwnerId` (`FK -> Users.Id`, deleted together with the user)
* `PinnedUserId` (`FK -> Users.Id`, Indexed, deleted together with the user)
* `Position` (`int`, Not Null — order of the list)
* Primary Key: (`OwnerId`, `PinnedUserId`)

### `Rooms`
* `Id` (`Guid`, Primary Key)
* `Name` (`string`, Not Null, 1–64 characters, not blank, does not have to be unique)
* `Description` (`string`, optional, up to 256 characters, checked in code)
* `OwnerId` (`FK -> Users.Id`, Indexed, Not Null)
* `IsPublic` (`bool`, Not Null — anyone can join a public room)
* `CreatedAt` (`DateTimeOffset`, Not Null)

### `RoomMembers`
* `RoomId` (`FK -> Rooms.Id`, deleted together with the room)
* `UserId` (`FK -> Users.Id`, Indexed, deleted together with the user)
* Primary Key: (`RoomId`, `UserId`)

### Conventions
* `DateTimeOffset` values are stored as UTC ticks (`INTEGER`), because the SQLite provider cannot order or compare them otherwise.
* SQLite ignores `HasMaxLength`. A limit that must hold needs a check constraint or a check in code.

### Migrations

| Migration | Changes |
| :--- | :--- |
| `InitialCreate` | `Users` and `Messages` |
| `Uchat2.0_Wave1` | Profile and avatar columns, nullable `Content`, `Attachment*` columns with check constraints, `MessageReactions` |
| `Uchat2.0_Wave1_ReactionKeyAndAttachmentIndex` | `MessageReactions` key changed to (`MessageId`, `UserId`, `Emoji`), unique index on `AttachmentUrl` |
| `Uchat2.0_Wave3` | `Contacts`, `PinnedUsers`, `Rooms`, `RoomMembers`, `Attachments`; nullable `RecipientId` and new `RoomId` in `Messages`; `AvatarUrl` instead of `AvatarData` |
| `Uchat2.0_Wave3_RoomDescription` | `Description` in `Rooms` |

`Uchat2.0_Wave3` copies the files of existing messages into `Attachments`. Images stored in `AvatarData` are not kept. Reverting it keeps direct messages, with only the first file of each, and removes room messages, rooms, contacts, pinned users and avatar addresses. Files on disk are left as they are. Make a backup before reverting.

Future schema changes must be added as new migrations without modifying the existing ones. Read a generated migration before using it: EF Core can mistake a removed and an added column for a rename.

---

## 3. Files

### Attachments

`AttachmentStorage` saves files to `<data directory>/uploads` and their details to `Attachments`.

* **Size:** at most 20 MB per file (`AttachmentStorage.MaxFileSizeBytes`, 20 × 1024 × 1024 bytes). The limit is checked while the file is being received, so a larger upload is stopped early and leaves nothing on disk. Exceeding it throws `InvalidDataException`.
* **Several files per message:** a message can have any number of files, but a file belongs to one message only. Files are returned in the order they were uploaded.
* **Names:** files are stored under their id without an extension. The original name is only kept in `FileName`, with any folder path removed, so a file name can never point outside `uploads`.
* **Download access:** `OpenReadAsync` takes the id of the user asking for the file. In every other case than the ones below it returns `null`, so the caller cannot tell whether the file exists.
  * not sent yet: only the uploader;
  * direct message: the sender and the recipient;
  * room message: everyone who is in the room right now, including those who joined after the message. Someone who left the room loses access, even to their own files.
* **Deleting a message:** `DeleteMessageAsync` removes the message, its reactions, its attachments and their files for everyone. Nothing is kept as "deleted". If a file cannot be deleted, the message is kept and the error is thrown. Calling it again finishes the job. Backups made earlier still contain the message.
* **Deleting one file:** `DeleteAsync` works only for the uploader. It returns `false` for the last file of a message without text, because that would leave an empty message: delete the message instead.

Sending a file:
1. Call `IAttachmentStorage.SaveAsync` with the uploaded stream and return the id to the client.
2. Pass the ids to `AddMessageAsync` or `AddRoomMessageAsync`. Only unsent files of the sender are accepted, otherwise `InvalidOperationException` is thrown and nothing is sent.

Files that are uploaded but never sent stay on disk until their uploader deletes them. Nothing cleans them up automatically yet.

### Avatars

`AvatarStorage` saves images to `<data directory>/avatars` and the address `/avatars/<id>.<extension>` to `Users.AvatarUrl`.

* PNG, JPEG, GIF and WebP up to 20 MB. The type is taken from the content type sent by the client, the image itself is not checked.
* A new avatar gets a new URL, and the previous file is deleted.
* `UpdateProfileAsync` does not change the avatar.
* `OpenRead` does not check who is asking. Any signed-in user may see avatars.

### Required from the server
* Register `IContactRepository`, `IRoomRepository` (both are implemented by the shared `SqliteChatRepository`), `IAttachmentStorage`, `IAvatarStorage` and `IBackupService` in `AddUChatServer()`.
* Add a route that returns avatars through `IAvatarStorage.OpenRead`. The protocol does not define one.
* Use the user id from the session for every call, never one sent by the client.
* `AttachmentDto` needs download and preview URLs: build them from `StoredAttachment.Id`. There are no separate preview images.
* Never call `IAttachmentStorage.DeleteFile` from an endpoint: it does not check who is asking. Use `DeleteAsync`.
* Do not trust the content type sent by the client, and send files as downloads rather than displaying them inline.

---

## 4. Backups

`BackupService.CreateBackupAsync` creates `uchat_<UTC timestamp>.zip` in the given directory and returns its path. The archive contains:
* `uchat.db` — a consistent copy made with `VACUUM INTO`, including changes that are still in the WAL file. It is safe to run while the server is working.
* `uploads/` and `avatars/` — all attached files and avatars. Uploads that are still in progress are skipped.

The database is copied before the files. A message deleted while the backup is running can therefore be in the backup without its file.

Backups contain private messages and password hashes: keep them outside the repository, and preferably on another disk. Nothing runs backups automatically yet.

### Restoring
1. Stop the server.
2. Remove `uchat.db`, `uchat.db-wal`, `uchat.db-shm`, `uploads/` and `avatars/` from the data directory.
3. Extract the archive into the data directory.
4. Start the server.

---

## 5. Records Overview

### `ChatMessage`
* `Id` (`Guid`)
* `From` (`Guid`)
* `To` (`Guid` — `Guid.Empty` for room messages)
* `SentAt` (`DateTimeOffset`)
* `Text` (`string` — an empty string for messages that contain only a file, never `null`)
* `IsEdited` (`bool`)
* `EditedAt` (`DateTimeOffset?`)
* `Attachments` (`IReadOnlyList<StoredAttachment>?` — always filled by the repository, empty if there are none)
* `Reactions` (`IReadOnlyList<StoredReaction>?` — always filled by the repository, empty if there are none)
* `RoomId` (`Guid?` — `null` for direct messages)

### `StoredAccount`
* `Id` (`Guid`)
* `Username` (`string`)
* `Password` (`PasswordDigest`)
* `CreatedAt` (`DateTimeOffset`)
* `Email` (`string?`)
* `DisplayName` (`string?`)
* `Bio` (`string?`)
* `AvatarColor` (`string?`)
* `AvatarUrl` (`string?`)

### `StoredUser`
* `Id` (`Guid`)
* `Username` (`string`)
* `DisplayName` (`string?`)
* `AvatarColor` (`string?`)
* `AvatarUrl` (`string?`)

It has no email or password, so it is safe to show to other users.

### `StoredRoom`
* `Id` (`Guid`)
* `Name` (`string`)
* `Description` (`string?`)
* `OwnerId` (`Guid`)
* `IsPublic` (`bool`)
* `CreatedAt` (`DateTimeOffset`)
* `Members` (`IReadOnlyList<StoredUser>` — sorted by username)

### `PasswordDigest`
* `Salt` (`string`)
* `Hash` (`string`)

### `StoredAttachment`
* `Id` (`Guid`)
* `FileName` (`string`)
* `ContentType` (`string`)
* `SizeBytes` (`long`)

### `AttachmentDownload`
* `Content` (`Stream` — must be disposed by the caller)
* `Attachment` (`StoredAttachment`)

### `AvatarDownload`
* `Content` (`Stream` — must be disposed by the caller)
* `ContentType` (`string`)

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

This part demonstrates interfaces and their methods. All of the methods shown here are `Task`s and should be called via `await`, except `IAttachmentStorage.DeleteFile` and `IAvatarStorage.OpenRead`. Besides, every task should be sent with a `CancellationToken` - a proper example can be found in the testing folder.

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
  - parameters: `Guid` - `userId`, `string?` - `newUsername`, `string?` - `displayName`, `string?` - `email`, `string?` - `bio`, `string?` - `avatarColor`, `CancellationToken`
  - returns: `StoredAccount?` - `null` if the user doesn't exist
  - replaces the whole profile: `null` clears a field, except `newUsername`, where `null` keeps the current one
  - `null` or a blank `email` removes the email, so send the current one to keep it
  - throws `InvalidOperationException` if the username or email is taken
* `ListUsernamesAsync`
  - parameters: `Guid`, `CancellationToken`
  - returns: `IReadOnlyList<string>` *(once again, might have to be exchanged for listing ids after the MVP)*
* `GetAllUsersAsync`
  - parameters: `CancellationToken`
  - returns: `IReadOnlyList<StoredAccount>` - includes every email and password digest, so never send it to clients directly
* `SearchUsersAsync`
  - parameters: `string` - `query`, `Guid` - `excludeId`, `CancellationToken`
  - returns: `IReadOnlyList<StoredUser>`
  - matches a part of the username or display name, or the whole email. Partial emails are not matched, because that would let anyone guess an email piece by piece
* `GetPinnedUsersAsync`
  - parameters: `Guid` - `ownerId`, `CancellationToken`
  - returns: `IReadOnlyList<StoredUser>` - in the saved order
* `SetPinnedUsersAsync`
  - parameters: `Guid` - `ownerId`, `IReadOnlyList<Guid>` - `pinnedUserIds`, `CancellationToken`
  - returns: `bool` - `false` if a user doesn't exist, the old list is kept then
  - replaces the whole list

### `IMessageRepository`
* `GetConversationAsync`
  - parameters: `Guid` - `firstUser`, `Guid` - `secondUser`, `CancellationToken`
  - returns: `IReadOnlyList<ChatMessage>`
* `GetRoomMessagesAsync`
  - parameters: `Guid` - `roomId`, `Guid` - `userId`, `CancellationToken`
  - returns: `IReadOnlyList<ChatMessage>` - empty if the user is not in the room
* `SearchMessagesAsync`
  - parameters: `Guid` - `userId`, `string` - `query`, `Guid?` - `roomId`, `Guid?` - `withUserId`, `int` - `limit` (50 by default), `CancellationToken`
  - returns: `IReadOnlyList<ChatMessage>` - newest first
  - finds only direct messages of the user and messages of rooms the user is in. `roomId` limits the search to one room, `withUserId` to the direct messages with one user. Use only one of them, with both nothing is found
  - uses `LIKE` and escapes `%`, `_` and `\` itself, so pass the text exactly as the user typed it. Escaping it beforehand (for example with `SqlLikeEscaper`) would break the search
  - SQLite ignores letter case only for English letters: `HELLO` finds `hello`, but `ПРИВІТ` does not find `привіт`. The same applies to `SearchUsersAsync`
* `GetMessageAsync`
  - parameters: `Guid` - `messageId`, `CancellationToken`
  - returns: `ChatMessage?`
* `AddMessageAsync`
  - parameters: `Guid` - `senderId`, `Guid` - `recipientId`, `string?` - `text`, `IReadOnlyList<Guid>?` - `attachmentIds`, `CancellationToken`
  - a shorter version without `attachmentIds` is available for text messages
  - returns: `ChatMessage?` - `null` if the sender or recipient doesn't exist
* `AddRoomMessageAsync`
  - parameters: `Guid` - `senderId`, `Guid` - `roomId`, `string?` - `text`, `IReadOnlyList<Guid>?` - `attachmentIds`, `CancellationToken`
  - returns: `ChatMessage?` - `null` if the sender is not in the room or the room doesn't exist
* `DeleteMessageAsync`
  - parameters: `Guid` - `messageId`, `Guid` - `senderId`, `CancellationToken`
  - returns: `bool`
  - also deletes the reactions and attached files
* `EditMessageAsync`
  - parameters: `Guid` - `messageId`, `string` - `text`, `Guid` - `senderId`, `CancellationToken`
  - returns: `ChatMessage?`
  - changes only the text, the attached files stay the same
* `ToggleReactionAsync`
  - parameters: `Guid` - `messageId`, `Guid` - `userId`, `string` - `emoji`, `CancellationToken`
  - returns: `IReadOnlyList<StoredReaction>?` - all reactions of the message after the change, `null` if the message or user doesn't exist
  - does not check that the user belongs to the conversation or room, the server has to
  - simultaneous calls are applied one after another, so two identical ones cancel each other out

### `IContactRepository`
* `GetContactsAsync`
  - parameters: `Guid` - `ownerId`, `CancellationToken`
  - returns: `IReadOnlyList<StoredUser>` - sorted by username
* `AddContactAsync`
  - parameters: `Guid` - `ownerId`, `Guid` - `contactUserId`, `CancellationToken`
  - returns: `bool` - `false` for yourself, an existing contact or an unknown user
* `RemoveContactAsync`
  - parameters: `Guid` - `ownerId`, `Guid` - `contactUserId`, `CancellationToken`
  - returns: `bool`

### `IRoomRepository`

Except for `JoinRoomAsync`, these methods do not check whether the caller is allowed to do this, the server has to.

* `CreateRoomAsync`
  - parameters: `Guid` - `ownerId`, `string` - `name`, `string?` - `description`, `bool` - `isPublic`, `CancellationToken`
  - returns: `StoredRoom?` - `null` if the owner doesn't exist
  - the owner becomes the first member
* `GetRoomAsync`
  - parameters: `Guid` - `roomId`, `CancellationToken`
  - returns: `StoredRoom?`
* `GetRoomsAsync`
  - parameters: `Guid` - `userId`, `CancellationToken`
  - returns: `IReadOnlyList<StoredRoom>` - all public rooms and the private rooms the user is in
* `IsRoomMemberAsync`
  - parameters: `Guid` - `roomId`, `Guid` - `userId`, `CancellationToken`
  - returns: `bool`
* `JoinRoomAsync`
  - parameters: `Guid` - `roomId`, `Guid` - `userId`, `CancellationToken`
  - returns: `bool` - `false` if the room is private or unknown, or the user is already in it
* `AddRoomMemberAsync`
  - parameters: `Guid` - `roomId`, `Guid` - `userId`, `CancellationToken`
  - returns: `bool` - `false` if the room or user is unknown, or the user is already in it
* `RemoveRoomMemberAsync`
  - parameters: `Guid` - `roomId`, `Guid` - `userId`, `CancellationToken`
  - returns: `bool` - `false` if the user is not in the room or owns it

### `IAttachmentStorage`
* `SaveAsync`
  - parameters: `Guid` - `uploaderId`, `Stream` - `content`, `string` - `fileName`, `string` - `contentType`, `CancellationToken`
  - returns: `StoredAttachment?` - `null` if the uploader doesn't exist
* `OpenReadAsync`
  - parameters: `Guid` - `attachmentId`, `Guid` - `userId`, `CancellationToken`
  - returns: `AttachmentDownload?` - `null` if the user has no access
* `DeleteAsync`
  - parameters: `Guid` - `attachmentId`, `Guid` - `userId`, `CancellationToken`
  - returns: `bool` - `false` if the user is not the uploader or it is the last file of a message without text
* `DeleteFile`
  - parameters: `Guid` - `attachmentId`
  - returns: `bool`
  - removes only the file from the disk, used by `DeleteMessageAsync`

### `IAvatarStorage`
* `SaveAsync`
  - parameters: `Guid` - `userId`, `Stream` - `content`, `string` - `contentType`, `CancellationToken`
  - returns: `string?` - the new avatar URL, `null` if the user doesn't exist
  - throws `ArgumentException` for an unsupported type
* `OpenRead`
  - parameters: `string` - `url`
  - returns: `AvatarDownload?`
* `DeleteAsync`
  - parameters: `Guid` - `userId`, `CancellationToken`
  - returns: `bool` - `false` if the user doesn't exist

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
| `AvatarStorageTests` | Saving, replacing and removing avatars |
| `ContactAndRoomTests` | Contacts, pinned users, user search, rooms, members and room messages |
| `MessageSearchTests` | `SearchMessagesAsync`: matching, access, order and limit |
| `StartupTests`, `PersistenceTests` | Migrations, schema, reopening the database |
| `PersistenceE2ETests` | The real server on SQLite, started through `WebApplicationFactory` |

### End-to-end scenarios (`PersistenceE2ETests`)

`E2eServer` starts the real server. To prove that data is on disk, each test stops the server and starts a new one on the same data directory before checking the result.
* **Avatar:** the avatar URL, color and image survive a restart, and the avatar stays removed after being deleted.
* **Reactions:** added and removed reactions survive a restart, and deleting the message over HTTP removes its reactions.
* **Attachments:** the name, type, size and exact content of a binary and a text file survive a restart. The sender and recipient can read the file, another user cannot. A message with only a file arrives over HTTP with empty text. Only the sender can delete the message over HTTP, which also deletes the file.

Registration, login, and sending, reading and deleting messages go over HTTP through `ApiClient`. The server has no endpoints yet for profiles, reactions and attachments, so these steps call the repositories of the running server, `AttachmentStorage` and `AvatarStorage` directly. Switch them to HTTP once the endpoints exist.

### QA gate

Before merging into `development`, this must pass on the PR branch. It covers the end-to-end scenarios, self-contacts, the message target constraint and message search:

```bash
dotnet test uchat.slnx --filter "FullyQualifiedName~UChat.Tests.Data"
```
