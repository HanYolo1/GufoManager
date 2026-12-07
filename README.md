# Gufo Manager

[![CI](https://github.com/HanYolo1/GufoManager/actions/workflows/ci.yml/badge.svg)](https://github.com/HanYolo1/GufoManager/actions/workflows/ci.yml)

A Windows app for running [Gufo](https://github.com/gufo-org/gufo) on your own PC: start and stop
its servers, download and check models, install Gufo updates safely, and connect your apps to it.
Unofficial and community-made; not part of Gufo.

**[Read the guide](docs/guide.md)** for how to use it, page by page.

![The Server page: the text server and a speech server running, an embeddings server stopped, task profiles and the GPU memory bar](docs/screenshots/overview.png)

## What it does

- **Server**: start, stop and restart Gufo's text (LLM) server; choose the model, port, context,
  sessions and speed-up (MTP, DFlash2). New servers use Gufo's own recommended setup; anything you
  change is marked "changed · reset". Shows what the running server loaded with and how much GPU
  memory it uses (from Gufo's log), and measures generation speed, with a chart of past measurements
  and a test chat.
- **Other servers**: "Add a server..." adds a speech, voice, embeddings, reranker or image server
  with an installed model and a free port. Each card shows whether the server is answering.
  Stopping a server says when a request is in progress; restarting the text server can wait for
  it to finish (up to 2 minutes).
- **Models**: two views. Installed shows each model with the servers that use it, newer files or damaged
  files, and its own buttons (Update, Download again, Add an optional part; Check files, Open folder and
  Remove in its "..." menu). Get models searches Gufo's catalog by words and type, says when a model is
  bigger than the GPU's memory, and downloads with one button per model. Files are checked
  (`gufo model verify`) after downloads and monthly. Each model links to Gufo's quality report, and a GGUF
  file you pick yourself or options you type are marked "not checked by Gufo's quality reports".

  ![The Models page: installed models, the servers that use them, and links to Gufo's quality reports](docs/screenshots/models.png)
- **Updates**: checks Gufo's GitHub releases, verifies the download's SHA-256, tests the new version
  in a staging folder, then swaps it in and restarts the servers. Previous versions are kept for
  rollback. Checks free disk space first. You can stay on a version, have an update install tonight once
  nothing is using the servers, and see which breaking changes mention options your servers use. Server
  options are checked against Gufo's `--help`.
  Gufo Manager updates itself too (0.17.0 and later): once a day it checks its own releases, says when a
  newer one is out, and on "Download and install" checks the setup against its published SHA-256 before
  running it.
- **Connect apps**: the base URL, model name and API key, with ready-to-paste settings for VS Code,
  Continue, Hermes and other OpenAI-compatible tools, and which programs are connected to your servers now
  or were earlier today. Agent tools can read servers.json (path on Connect apps) to see every server, its
  model and whether it runs, and choose for themselves. "Copy for Hermes, all roles" and "Copy for Continue, all
  roles" give a model per role (main, side tasks, embeddings, reranker, speech to text) from the servers
  running now or a task profile.
  Agent tools that support MCP (Claude Code, VS Code, Hermes, Continue) can connect to Gufo Manager itself:
  at http://127.0.0.1:41180/mcp, or by starting "GufoManager.exe --mcp". They can list servers, GPU memory
  and task profiles; starting, stopping and switching profiles is off until you turn it on in Settings.

  ![Connect apps: settings for agent tools that support MCP](docs/screenshots/connect-apps.png)
- **Usage**: how many requests and tokens each program used, per server, over a day to 90 days.
- **Settings**: folders, starting with Windows, closing to the notification area, notifications, GPU
  memory warning and keeping the PC awake.

  ![The Settings page](docs/screenshots/settings.png)
- **Help**: "Check this PC", "Copy diagnostics" for bug reports (your user name and tokens are
  removed), the setup summary, export / import of settings, and the terminal environment.
- A notification-area icon whose dot shows the text server's state (green running, amber loading,
  red crashed). Its menu lists every server with Start/Stop and Copy base URL.
- A status line under every page (servers running, GPU memory, Gufo up to date), and on each
  server card what it's doing ("Working on 1 request · 45 s", or its last answer's tokens and speed).
  Stopping a server nothing is using offers Undo instead of asking first.
- A GPU memory bar on the Server page (each server, other programs, free) and a question before a start
  that would take memory past your warning (90% unless you change it). Optionally keeps the PC awake while
  serving. When a port is taken, it names the program holding it.
- Starter profiles (Chat, Coding, Voice, Search/RAG, Art) set up the servers and downloads for one use, with
  Gufo Manager's suggested models, after showing what they add; a new install offers one on first run.
- Ctrl+K finds any page, server, profile, action or setting. Logs can be searched and exported.
- Compare two text servers side by side in the test chat; settings advice from how a server is really used;
  a speed check after each Gufo update, with rollback if it got slower; a disk clean-up for old versions and caches.
- Task profiles (Coding, Voice...): named sets of servers, switched in one click from the Server page or
  the tray menu, after a preview of what stops, what starts and the GPU memory afterwards.

## Requirements

- Windows 11 (x64).
- Gufo for Windows. Gufo Manager finds it on PATH, in `%LOCALAPPDATA%\Programs\Gufo` or in
  `C:\Gufo`; if it isn't there, the first-run window installs it into a folder you pick or lets
  you find gufo.exe.
- Models and the Hugging Face cache follow Gufo: `GUFO_MODELS_DIR` and `HF_HOME` if they're set,
  otherwise Gufo's defaults (`%LOCALAPPDATA%\gufo\models` and the usual
  `%USERPROFILE%\.cache\huggingface`).
- Gufo's own hardware requirements: an AMD Strix Halo GPU (gfx1151). Gufo Manager checks this
  on first run. It is developed on a Radeon 8060S.
- **Tested with Gufo 0.40.0.** Each Gufo release is checked with the routine in
  [docs/gufo-compatibility.md](docs/gufo-compatibility.md) (its recorded output is in the tests).

## First run

- **Finding Gufo:** Gufo Manager looks for gufo.exe in the places above. If it isn't there, a
  window offers to install the latest Gufo from GitHub into a folder you choose, to pick an
  existing gufo.exe, or to decide later (the Updates page can install it any time).
- **Hardware check:** it runs `gufo diagnose` once, and again after each Gufo update. If Gufo
  says the PC isn't supported, servers don't start, and a banner at the top of the window says
  what's missing. Help → "Check this PC" runs the check again, for example after a driver
  update.
- **Upgrading:** an existing `settings.json` keeps its folders and server settings. Only a new
  install gets the defaults above.

## Build and install

Needs the .NET 10 SDK.

```powershell
dotnet test tests\GufoManager.Tests
dotnet publish src\GufoManager.App -c Release -o "$env:LOCALAPPDATA\Programs\GufoManager"
```

For developers: to update an installed copy after pulling changes, run this from the repository
folder in your own terminal (not from an app that redirects AppData, such as a Claude session).
Users install and update with the setup from the releases instead.

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\reinstall.ps1
```

It builds first (a failed build changes nothing), closes Gufo Manager (`GufoManager.exe --quit`;
Gufo servers keep running), copies the new build into `%LOCALAPPDATA%\Programs\GufoManager` and
starts it again.

The published app is self-contained (one `GufoManager.exe`, no .NET install needed to run it).
Start it as a normal user, not "Run as administrator".

### Download

From the Releases page, download `GufoManager-vX-setup.exe` and run it. It installs for your user
only (no admin prompt) into `%LOCALAPPDATA%\Programs\GufoManager`, adds a Start menu entry and an
entry in Installed apps, and upgrades an existing copy in place (it closes Gufo Manager first; Gufo
servers keep running; settings are kept). Uninstalling from Installed apps asks whether to also
remove Gufo Manager's settings, logs, usage counts and prompt cache (kept unless you tick the box);
Gufo, its models and the Hugging Face cache are never removed.

From 0.17.0 on, newer versions are offered in the app (Updates page; Settings > Updates turns the
check off). Copies before 0.17.0 need one manual install of the new setup.

The ZIP is still there for a portable copy: unzip it and run `GufoManager.exe`.
Windows SmartScreen may warn about an "unknown publisher" because neither is code-signed: click
More info → Run anyway.

## Agents and other servers

Agents such as Hermes can start their own gufo servers (speech, voice, embeddings, rerank,
images). Gufo Manager lists those on the Server page under "Other servers", with who started them
(when it saw the start) and what is connected. Better: let Gufo Manager run them. Choose
"Manage this server" (it keeps running), tick "Start with Gufo Manager" and "Restart it if it
stops unexpectedly", and point the agent at `http://127.0.0.1:<port>/v1` instead of letting it
start its own. They then survive Gufo updates and crashes in one place. "Stop when unused" in
their row frees their GPU memory when nothing has used them for a while.

## Where things are

- Settings: `%APPDATA%\GufoManager\settings.json` (Settings → Export settings makes a copy).
- Gufo Manager's own error log, speed history and model checks: `%LOCALAPPDATA%\GufoManager`.
- Server logs, your GGUF files and the prompt cache: the folders on the Settings page (on a new
  install, under `%LOCALAPPDATA%\GufoManager`).
- To try a fresh install without touching your settings, start it with
  `GUFOMANAGER_TEST_ROOT` set to an empty folder: settings and the app's own folders go there.

## Project

- `src/GufoManager.Core`: everything that doesn't need a window (Gufo's CLI, servers, models,
  updates, settings); covered by `tests/GufoManager.Tests`.
- `src/GufoManager.App`: the WPF app (Fluent theme, follows Windows' light or dark mode).
- [ROADMAP.md](ROADMAP.md): how it works, what's done and what's planned.
- [SECURITY.md](SECURITY.md): how to report a security problem privately.
- [CHANGELOG.md](CHANGELOG.md): changes by version.

## License

MIT, see [LICENSE](LICENSE).
