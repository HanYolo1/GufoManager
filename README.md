# Gufo Manager

A Windows app for running [Gufo](https://github.com/gufo-org/gufo) on your own PC: start and stop
its servers, download and check models, install Gufo updates safely, and connect your apps to it.
Unofficial and community-made; not part of Gufo.

## What it does

- **Server**: start, stop and restart Gufo's text (LLM) server; choose the model, port, context,
  sessions and speed-up (MTP, DFlash2). New servers use Gufo's own recommended setup; anything you
  change is marked "changed · reset". Shows what the running server loaded with and how much GPU
  memory it uses (from Gufo's log), and measures generation speed.
- **Models**: Gufo's catalog with download, remove, update and file checks (`gufo model verify`,
  also monthly), optional parts such as a separate MTP file, and disk use per model.
- **Updates**: checks Gufo's GitHub releases, verifies the download's SHA-256, tests the new version
  in a staging folder, then swaps it in and restarts the servers. Previous versions are kept for
  rollback. Checks free disk space first.
- **Connect apps**: the base URL, model name and API key, with ready-to-paste settings for VS Code,
  Continue, Hermes and other OpenAI-compatible tools.
- **Settings**: folders, starting with Windows, closing to the notification area, export / import
  of settings, and "Copy diagnostics" for bug reports (your user name and tokens are removed).
- A notification-area icon whose dot shows the server's state (green running, amber loading,
  red crashed).

## Requirements

- Windows 11 (x64).
- Gufo for Windows. Gufo Manager finds it on PATH, in `%LOCALAPPDATA%\Programs\Gufo` or in
  `C:\Gufo`; if it isn't there, the first-run window installs it into a folder you pick or lets
  you find gufo.exe. Models stay where Gufo keeps them (`GUFO_MODELS_DIR`, else Gufo's default).
- Gufo's own hardware requirements. Gufo Manager is developed and tested on an AMD Strix Halo
  (Radeon 8060S, gfx1151) with Gufo 0.39–0.40.

## Build and install

Needs the .NET 10 SDK.

```powershell
dotnet test tests\GufoManager.Tests
dotnet publish src\GufoManager.App -c Release -o "$env:LOCALAPPDATA\Programs\GufoManager"
```

The published app is self-contained (one `GufoManager.exe`, no .NET install needed to run it).
Start it as a normal user, not "Run as administrator".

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
- [CHANGELOG.md](CHANGELOG.md): changes by version.
