# App (`UChat.App` — AvaloniaUI Frontend) [v1.0 MVP]

← [Docs Hub](../../../README.md) · [MVP Wave Plan](../waves.md) · [Git & Trello Workflow](../../../architecture/git-workflow.md)  
**Related Roles:** [Protocol](protocol.md)

---

### Card 1: `UChatApiClient` Wiring & MVVM Architecture
* **Wave:** [Wave 1](../waves.md#wave-1-interface-first-merge-gate)
* **Depends on:** [Protocol Card 1](protocol.md#card-1-api-contracts-dtos--documentation)
* **Tasks:**
  * Register `UChatApiClient` and SignalR client in DI.
  * Set up CommunityToolkit.Mvvm base ViewModels (`[ObservableProperty]`, `[RelayCommand]`) so UI code never constructs raw HTTP requests directly ([Strict UI Separation](../../../architecture/dependencies.md#2-layer-isolation-rules)).
* **Testing Gate (**testing** column):**
  * QA verifies Avalonia application boots cleanly and DI resolves main ViewModels (`Avalonia.Headless` smoke check) before merge.

---

### Card 2: Login & Registration Screen with Error Handling
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Depends on:** [Card 1](#card-1-uchatapiclient-wiring--mvvm-architecture), [Protocol Card 3](protocol.md#card-3-authentication-methods-in-uchatapiclient)
* **Tasks:**
  * Build the Avalonia authentication screen with Login/Registration mode switching, wired to `UChatApiClient` with user-friendly error display.
* **Testing Gate (**testing** column):**
  * QA verifies mode switching, validation error rendering on `400`/`401`/`409`, and navigation on success before merging into `development`.

---

### Card 3: Contacts List & Conversation Switching
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Depends on:** [Card 1](#card-1-uchatapiclient-wiring--mvvm-architecture), [Protocol Card 4](protocol.md#card-4-chat-methods--signalr-client)
* **Tasks:**
  * Fetch and display the user list in the sidebar and handle switching between active conversation partners.
* **Testing Gate (**testing** column):**
  * QA verifies contacts render properly and switching partners updates the active conversation state cleanly before merge.

---

### Card 4: Private Message History & Composer
* **Wave:** [Wave 2](../waves.md#wave-2-parallel-core-build)
* **Depends on:** [Card 3](#card-3-contacts-list--conversation-switching), [Protocol Card 4](protocol.md#card-4-chat-methods--signalr-client)
* **Tasks:**
  * Render chronological message history (author, text, timestamp) and wire the message input and Send command to `UChatApiClient`.
* **Testing Gate (**testing** column):**
  * QA verifies empty messages cannot be sent and sent messages append with author and timestamp before merge.

---

### Card 5: Real-Time Incoming Messages (SignalR)
* **Wave:** [Wave 3](../waves.md#wave-3-layer-wiring--integration)
* **Depends on:** [Card 4](#card-4-private-message-history--composer), [Protocol Card 4](protocol.md#card-4-chat-methods--signalr-client)
* **Tasks:**
  * Subscribe the chat ViewModel to incoming SignalR message events so new messages appear live in the active conversation.
* **Testing Gate (**testing** column):**
  * QA launches two client instances and verifies live incoming messages render immediately without manual refresh before merge.

---

### Card 6: Loading, Connection-Loss & Logout States
* **Wave:** [Wave 3](../waves.md#wave-3-layer-wiring--integration)
* **Depends on:** [Card 2](#card-2-login--registration-screen-with-error-handling), [Card 4](#card-4-private-message-history--composer)
* **Tasks:**
  * Add loading indicators during API calls, display a connection-loss state when the server is unreachable, and implement Logout to clear the session and return to the auth screen.
* **Testing Gate (**testing** column):**
  * QA tests stopping the server mid-session (verifying offline UI feedback) and logging out (verifying session reset and redirect to login) before merge.