# UChat — Simple Messenger

> A cross-platform desktop messaging application built with .NET 9, Avalonia UI, ASP.NET Core, and SignalR.

## About

### Purpose

Uchat is a lightweight cross-platform messaging application that operates on desktop with modern and cozy stylization. It`s purpose is connecting people, letting them chat and share files with most security.

### Main Features

- **[Group chats]** — [Rooms that can act as a place where several users can send messages to and recieve messages from all the other users.]
- **[File sending]** — [Lets users attach files to their messages and download sent files.]
- **[Emoji reactions]** — [Lets users attach emoticons to messages of other users.]
- **[Pinned Contacts]** — [Let users pin their favorite and most used contacts.]

## Technology Stack

| Layer | Technology | Role |
| :--- | :--- | :--- |
| **Runtime** | .NET 9 (`net9.0`) | C# 13 runtime across client, server, and shared libraries |
| **Desktop UI** | Avalonia UI (`12.2.0`) | Cross-platform desktop interface (Linux, macOS, Windows) |
| **Client MVVM** | CommunityToolkit.Mvvm (`8.4.2`) | Source-generated `[ObservableProperty]` and `[RelayCommand]` |
| **Server** | ASP.NET Core (`Sdk.Web`) | Kestrel host, DI container, and REST endpoints |
| **Database** | EF Core + SQLite | Persistent user accounts and message history (`data/uchat.db`) |
| **Real-Time** | ASP.NET Core SignalR | Bi-directional RPC messaging and live updates |
| **Testing** | xUnit v3 (`3.2.2`) + Avalonia.Headless | Unit, headless UI, and `WebApplicationFactory` integration tests |

## Project Structure

```text
uchat/
├── src/
│   ├── UChat.App/             # Avalonia desktop client (Views, ViewModels, Models)
│   ├── UChat.Data/            # EF Core DbContext, Entities, Migrations
│   ├── UChat.Protocol/        # Shared SignalR contracts, DTOs, API client, error codes
│   ├── UChat.Security/        # Cryptographic helpers and session tokens
│   └── UChat.Server/          # ASP.NET Core backend
└── uchat.sln                 # Solution file
```

## Application Components

The application is divided into several main parts:

- **UChat.App** — desktop interface and client-side interaction.
- **UChat.Server** — backend host, endpoints, and server-side logic.
- **UChat.Protocol** — shared data-transfer objects and communication contracts.
- **UChat.Data** — database entities and persistence through EF Core and SQLite.
- **UChat.Security** — cryptographic helpers and session-token handling.
- **UChat.Tests** — automated tests for the application.

## Getting Started

### Prerequisites

- .NET 9 SDK (`9.0.x`)
- Bash (Linux/macOS, or Git Bash / WSL on Windows)

### Run the Application

Clone the repository:

```bash
git clone ssh://git@git.green-lms.app:22022/challenge-664/vkosmachov-12766.git
cd uchat
```

Make the scripts executable if necessary:

```bash
dotnet build uchat.sln -c Release -m
```

Build and start the server:

```bash
./run.sh 127.0.0.1 8080
```
Build and start the user:

```bash
ps -aux | grep -E {uchat_server_id} - Linux
Get-Process -Id {uchat_server_id} - Windows Powershell
```

To use a custom address and port:

```bash
./run.sh 127.0.0.1 8080
```

### Environment Variables

| Variable | Description | Default |
| :--- | :--- | :--- |
| `UCHAT_PORT` | Port used by the server | `5000` |
| `UCHAT_SERVER` | Server URL used by the client and scripts | `http://127.0.0.1:5000` |
| `UCHAT_DATA` | SQLite database path | `data/uchat.db` |

## Team Contributions

The work is divided by the application's main technical components:

| Area | Responsibility | Related project |
| :--- | :--- | :--- |
| **Server** | Backend host, endpoints, and server-side logic | `UChat.Server` |
| **Protocol** | Shared DTOs, SignalR contracts, API client, and error codes | `UChat.Protocol` |
| **Database** | Entities, EF Core configuration, migrations, and data persistence | `UChat.Data` |
| **Security** | Cryptographic helpers and session-token handling | `UChat.Security` |
| **Application** | Desktop interface, Views, ViewModels, and client-side interaction | `UChat.App` |
| **Testing** | Unit, UI, and integration tests | `UChat.Tests` |

### Contributors

| Team member | Contribution |
| :--- | :--- |
| `[Bezus Oleksii]` | `[Server creation, asynchronous programming, backend]` |
| `[Druzhynina Sofiia]` | `[Security, encryption]` |
| `[Kaba Diana]` | `[Front-end, user functionality, design]` |
| `[Kosmachov Volodymyr]` | `[Data layer]` |
| `[Yukhno Kira]` | `[Server-client connection, protocol]` |
