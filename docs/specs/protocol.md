# uchat protocol

## what this project is for

the project defines how the Avalonia app and the server exchange data

- the app uses `ApiClient` for HTTP requests;
- the server uses shared DTOs for requests and responses;
- the app uses `SignalRClient` to receive live chat updates;
- protocol does not contain database or user interface code.

## files

- `Contracts/ApiContracts.cs` contains request, response, and event types;
- `Routing/ApiRoutes.cs` contains HTTP and SignalR routes;
- `Client/ApiClient.cs` sends HTTP requests and stores the access token;
- `Client/ApiException.cs` describes errors returned by `ApiClient`;
- `SignalR/SignalRClient.cs` manages the SignalR connection and receives chat events.

## contracts

- `RegisterRequest` contains username, password, and optional email;
- `LoginRequest` contains username and password;
- `AuthResponse` contains the access token and username;
- `UserDto` contains username, optional display name, and optional avatar URL; it does not expose email in the user list;
- `UserSearchRequest` contains the search text. The server searches username, display name, and email without putting the email in a URL;
- `UserProfileDto` contains username, display name, email, bio, avatar color, and avatar URL;
- `UpdateProfileRequest` contains the profile fields that can be changed;
- `PinnedUsersResponse` and `UpdatePinnedUsersRequest` load and save pinned usernames for the signed-in account;
- `SendMessageRequest` contains either a recipient username or a room id, optional text, and optional attachment ids;
- `MessageDto` contains the message id, sender, recipient or room, optional text, sent and edited times, deletion state, attachments, and reactions;
- `EditMessageRequest` contains the new message content;
- `MessageDeletedEvent` contains the id of a deleted message;
- `AttachmentDto` contains attachment metadata and download and preview URLs;
- `AvatarResponse` contains the uploaded avatar URL;
- reaction, contact, room, and message-search contracts describe those requests and results.
- `ErrorResponse` contains an error code and message.

IDs use `Guid`. message times use `DateTimeOffset`. email is optional; registration and login use username and password.

## HTTP client

`ApiClient` provides methods for registration, login, logout, loading and searching users, loading and updating profiles, pinned users, messages, attachments, reactions, contacts, rooms, and message search.

after successful registration or login, `ApiClient` stores the access token and adds it to protected requests. after successful logout, it clears the token.

file uploads use multipart form data with a `file` field. attachment and avatar routes return metadata or an avatar URL. message requests carry attachment ids; file bytes are not sent as message JSON.

failed requests are returned as `ApiException`. the exception contains an error code and, when available, the HTTP status code.

## HTTP routes

`ApiClient` uses these routes:

- `POST /api/auth/register` registers an account;
- `POST /api/auth/login` signs in with a username and password;
- `POST /api/auth/logout` ends the current session;
- `GET /api/users` loads the user list;
- `POST /api/users/search` searches users by username, display name, or email;
- `GET /api/users/{username}/profile` loads a user's profile;
- `PUT /api/users/me/profile` updates the signed-in user's profile;
- `GET /api/users/me/pinned` loads the signed-in user's pinned people;
- `PUT /api/users/me/pinned` saves the signed-in user's pinned people;
- `POST /api/users/me/avatar` uploads the signed-in user's avatar;
- `DELETE /api/users/me/avatar` removes the signed-in user's avatar;
- `GET /api/messages?withUsername={username}` loads a private conversation;
- `POST /api/messages` sends a private or room message;
- `PATCH /api/messages/{id}` edits a message;
- `DELETE /api/messages/{id}` deletes a message;
- `POST /api/messages/search` searches messages using a request body;
- `POST /api/messages/{id}/reactions` adds or removes the signed-in user's reaction;
- `POST /api/attachments` uploads an attachment;
- `GET /api/attachments/{id}` downloads an attachment;
- `DELETE /api/attachments/{id}` deletes an attachment;
- `GET /api/contacts` loads contacts;
- `POST /api/contacts` adds a contact;
- `DELETE /api/contacts/{username}` removes a contact;
- `GET /api/rooms` loads rooms;
- `POST /api/rooms` creates a room;
- `GET /api/rooms/{id}` loads a room;
- `POST /api/rooms/{id}/join` joins a public room;
- `POST /api/rooms/{id}/members` adds a room member;
- `DELETE /api/rooms/{id}/members/{username}` removes a room member.

protected routes require a Bearer token. profile and pinned routes use the signed-in account from this token. the email search value is sent in JSON, not in a URL or the public user list.

the database stores user ids as `Guid`, while message DTOs use usernames for direct messages. the server maps between them.

## SignalR

`SignalRClient` connects to `/hubs/chat` and gets its access token from `ApiClient`:

- `ReceiveMessage` carries a new `MessageDto`;
- `MessageUpdated` carries an updated `MessageDto`;
- `MessageDeleted` carries a `MessageDeletedEvent`;
- `MessageReactionUpdated` carries a `MessageReactionUpdatedEvent`;
- `RoomCreatedOrUpdated` carries a `RoomCreatedOrUpdatedEvent`.

messages, reactions, and attachments are changed through HTTP. SignalR delivers updates to connected clients.

`SignalRClient` exposes the connection state and the `Reconnecting`, `Reconnected`, and `Closed` events. automatic reconnect applies after an established connection drops; the app handles errors from the initial connection separately.

after reconnecting, the app reloads the open conversation and avoids displaying duplicate messages. SignalR callbacks may run outside the Avalonia UI thread, so the app switches to the UI thread before updating the interface.

## server and database work

the ZIP currently implements authentication, user listing, and private text messages. the added profile, search, pinned-user, avatar, attachment, reaction, contact, room, and message-search routes need matching server controllers and database work before those features can work against the server.

the database needs avatar URL/profile fields, message room and attachment relationships, attachment metadata, reaction records, contacts, and room/member records. message content must allow null when a message contains attachments only. email remains optional and should be searched on the server without exposing it through the public user list.

## errors

- server errors use `ErrorResponse` when the response contains an error body;
- connection failures and timeouts are reported as `ApiException`;
- caller-requested cancellation remains a cancellation;
- the app uses the exception code and HTTP status to show an appropriate message.
