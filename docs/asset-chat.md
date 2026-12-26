# Asset Chat

Open **Window → Asset Chat**. The panel starts hidden. Drag its title bar to dock or float it. Use the pin button to toggle automatic docking for each panel. The editor restores your layout when you reopen it.

## Setup

Install Python 3.11 or newer with `python.exe` on PATH. Keep the two scripts in the application's `Chat` directory. Open the gear in Asset Chat to manage accounts and custom instructions.

* **Codex** uses `codex.exe` from PATH or the OpenAI extension for VS Code. Choose **Sign in** and authorize ChatGPT in your browser.
* **GitHub Copilot** uses Microsoft's Python SDK. **Install Copilot SDK** creates a local virtual environment, installs `microsoft-copilot-sdk==2.0.11` and downloads the matching runtime. Use **Sign in** to authorize GitHub in your browser.

**Refresh accounts** reloads available models. The account and model determine which effort levels and Fast options are available. Fast may use more plan allowance. **Sign out** ends the selected login. Signing out of Copilot can affect other applications using that account.

## Conversations

Send a message from the conversation list to start a new thread. Enter sends, Shift+Enter inserts a newline. Attach UTF-8 text or images with **Attach files**, drag and drop, or paste. The limits are 12 files, 5 MB per file and 10 MB per message. Long pasted text becomes a file.

Expand a message's activity to inspect commands, elapsed time and reported token usage. During a response, enter another message to queue it. **Send now** steers the active turn. **Stop** interrupts the current response. The back arrow returns to the list.

The assistant can inspect the current selection, draft, saved appearances, sprite references, rendered frames, proficiencies, bestiary, item sounds and special IDs. Review the proposed changes before choosing **Apply** or **Reject**. For modern objects, the assistant can duplicate objects, edit metadata, flags, frame groups and animation timings, draw pixels or replace individual sprites with matching image attachments. Save your existing draft before applying. Use the editor's undo and redo commands and **File → Compile** as usual.

For modern assets, the assistant can inspect a layer's palette and tint the whole appearance or replace a specific color. Recoloring preserves transparency and shared source sprites. Outfits default to the base layer to preserve color masks. Sprite 0 stays protected. Approve the proposal in the chat and compile as usual.

## Data and access

Project context, messages, requested asset data and attachments go to the provider you select. Switching providers can include excerpts from earlier messages. Send only data you may share. Local chat history and attachments are encrypted with Windows DPAPI for your Windows user under `%LOCALAPPDATA%\Assets Editor\Chat`. Deleting a conversation removes its local history and attachments. Provider tools and online services can retain their own session data separately.

The editor uses separate CLI configuration directories. [Codex](https://developers.openai.com/codex/auth/) is configured for keyring storage. The [Copilot](https://docs.github.com/en/copilot/how-tos/copilot-cli/set-up-copilot-cli/authenticate-copilot-cli) login cancels if the runtime requests permission to store credentials in plaintext. Windows user storage cannot protect against every process running as you. Keep the editor, Python and provider installations in trusted directories.

The built-in MCP connection is automatic. **Copy MCP configuration** is optional. It copies your custom instructions and an invitation for one external local client. The invitation expires after two minutes or one use. The connected client can read project assets including the current draft. It can propose edits for approval in Asset Chat. Chat attachments remain private. Use **Revoke access** or close the project to disconnect it. Hiding the panel keeps the session alive.

## Offline checks

Run `python -I -B tests/test_asset_chat.py` from the repository root. The tests exercise the local MCP protocol, access limits, cancellation and simulated Codex turns without a provider account.
