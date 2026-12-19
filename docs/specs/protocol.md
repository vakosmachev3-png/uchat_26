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
- `UserDto` contains the username shown in the user list;
- `SendMessageRequest` contains the recipient username and message text;
- `MessageDto` contains the message id, sender, recipient, text, and timestamps;
- `EditMessageRequest` contains the new message text;
- `MessageDeletedEvent` contains the id of a deleted message;
- `ErrorResponse` contains an error code and message.

IDs use `Guid`. message times use `DateTimeOffset`.

## HTTP client

`ApiClient` provides methods for registration, login, logout, loading users and conversation history, and sending, editing, and deleting messages.

after successful registration or login, `ApiClient` stores the access token and adds it to protected requests. after successful logout, it clears the token.

failed requests are returned as `ApiException`. the exception contains an error code and, when available, the HTTP status code.

## HTTP routes

`ApiClient` uses these routes:

- `POST /api/auth/register` registers an account;
- `POST /api/auth/login` signs in with a username and password;
- `POST /api/auth/logout` ends the current session;
- `GET /api/users` loads the user list;
- `GET /api/messages?withUsername={username}` loads a conversation;
- `POST /api/messages` sends a message;
- `PATCH /api/messages/{id}` edits a message;
- `DELETE /api/messages/{id}` deletes a message.

protected routes require a Bearer token. the protocol client uses `/api/messages?withUsername={username}` for conversation history.

the database stores user ids as `Guid`, while `MessageDto` contains usernames. the server maps between them.

edit and delete calls are defined in protocol. their full behavior also depends on support in the server and database.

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