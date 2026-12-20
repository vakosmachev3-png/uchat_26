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

- `RegisterRequest` contains `Username` and `Password`;
- `LoginRequest` contains `Username` and `Password`;
- `AuthResponse` contains the access token and username;
- `UserDto` contains the username and optional display name and email shown in the user list;
- `UserProfileDto` contains the username, optional display name, email, bio, avatar color, and avatar image;
- `UpdateProfileRequest` contains the profile fields that can be changed;
- `PinnedUsersResponse` contains the usernames pinned by the current account;
- `UpdatePinnedUsersRequest` contains the usernames to pin for the current account;
- `SendMessageRequest` contains the recipient username and message text;
- `MessageDto` contains the message id, sender, recipient, text, sent time, and optional edited time;
- `EditMessageRequest` contains the new message text;
- `MessageDeletedEvent` contains the id of a deleted message;
- `ErrorResponse` contains an error code and message.

email is optional. login and registration use the username and password.

IDs use `Guid`. message times use `DateTimeOffset`. avatar image data is sent as a byte array and serialized as base64 in JSON.

## HTTP client

`ApiClient` provides methods for registration, login, logout, loading users and profiles, updating the signed-in user's profile, loading pinned users, and sending, editing, and deleting messages.

after successful registration or login, `ApiClient` stores the access token and adds it to protected requests. after successful logout, it clears the token.

failed requests are returned as `ApiException`. the exception contains an error code and, when available, the HTTP status code.

## HTTP routes

`ApiClient` uses these routes:

- `POST /api/auth/register` registers an account;
- `POST /api/auth/login` signs in with a username and password;
- `POST /api/auth/logout` ends the current session;
- `GET /api/users` loads the user list;
- `GET /api/users/{username}/profile` loads a user's profile;
- `PUT /api/users/me/profile` updates the signed-in user's profile;
- `GET /api/users/me/pinned` loads the signed-in user's pinned people;
- `PUT /api/users/me/pinned` saves the signed-in user's pinned people;
- `GET /api/messages?withUsername={username}` loads a conversation;
- `POST /api/messages` sends a message;
- `PATCH /api/messages/{id}` edits a message;
- `DELETE /api/messages/{id}` deletes a message.

protected routes require a Bearer token. profile and pinned routes use the signed-in account from this token.

the user list can include an email so the app can search users by username, display name, or email. email is optional.

the profile route returns the same profile fields for the signed-in user and other users. the app allows editing only when the profile belongs to the signed-in user.

the database stores user ids as `Guid`, while message DTOs contain usernames. the server maps between them.

edit and delete calls are defined in protocol. their full behavior also depends on support in the server and database.

## pinned users

the app saves pinned usernames separately for each account.

the app can keep pins in local storage when the server route is unavailable. this local copy is only available on the current device. the server routes are needed to sync pins between devices.

## SignalR

`SignalRClient` connects to `/hubs/chat` and gets its access token from `ApiClient`:

- `ReceiveMessage` carries a new `MessageDto`;
- `MessageUpdated` carries an updated `MessageDto`;
- `MessageDeleted` carries a `MessageDeletedEvent`.

messages are sent, edited, and deleted through HTTP. SignalR delivers updates to connected clients.

`SignalRClient` exposes the connection state and the `Reconnecting`, `Reconnected`, and `Closed` events. automatic reconnect applies after an established connection drops; the app handles errors from the initial connection separately.

after reconnecting, the app reloads the open conversation and avoids displaying duplicate messages. SignalR callbacks may run outside the Avalonia UI thread, so the app switches to the UI thread before updating the interface.

## errors

- server errors use `ErrorResponse` when the response contains an error body;
- connection failures and timeouts are reported as `ApiException`;
- caller-requested cancellation remains a cancellation;
- the app uses the exception code and HTTP status to show an appropriate message.