# Gufo Manager roadmap

A Windows app (WPF, .NET 10) to install, run, watch, update and configure
[Gufo](https://github.com/gufo-org/gufo). Installed at
`%LOCALAPPDATA%\Programs\GufoManager\GufoManager.exe` (Start menu: Gufo Manager).

## How it works (as built)

- **Servers** start as `cmd.exe /c "gufo.exe serve ... < nul >> <log> 2>&1"`, so they
  keep running and logging when Gufo Manager closes. The app finds them again by
  scanning `gufo.exe` processes (WMI) and matching `--port`. There is no Windows job
  object: closing the app never stops servers unless "Stop the servers when I quit" is on.
- **Status** comes from the process list plus `/v1/models` (asked while starting, then
  once a minute, so the server log isn't flooded).
- **Updates** download the release ZIP from GitHub, check SHA-256 against both the API
  digest and the `.sha256` asset, unpack to `C:\Gufo.staging`, test the staged
  `gufo.exe` (`--version`, `model list --json`, `serve llm --help`), stop the Gufo
  processes running from `C:\Gufo` only, move `C:\Gufo` to `C:\Gufo.backups\<version>_<time>`,
  move the new version in, carry over the user's own files, test again in place, roll
  back automatically on failure, and restart the servers that were running.
- Settings: `%APPDATA%\GufoManager\settings.json`. Errors: `%LOCALAPPDATA%\GufoManager\errors.log`.
- Known limit: WPF's pen support fails to load from folders with paths over 260
  characters, so run the app from its install folder, not from deep build output.

## Principles

- Gufo is the source of truth: read `--version`, `model list --json`, `--help`, the logs and
  `installed.json`; don't duplicate what Gufo reports.
- Fail loudly, recover easily: clear results with Gufo's output one click away; preview and
  undo for destructive actions.
- Connected apps come first: warn before anything interrupts a server.
- No hard-coded model knowledge where the catalog can say it (components `mtp`, `dflash`,
  `mmproj`, not model names).
- Ship profiles, the memory planner and the updater before any chat UI.

## Done

- Server tab, Models tab (download/remove/verify, progress and speed), Updates tab
  (check, install, install from ZIP, rollback, extension updates), Connect apps, Settings.
- Tray icon, single instance, close to tray, start with Windows (HKCU Run, unelevated).
- MTP option driven by the catalog's `mtp` component (installed MTP file if present,
  else the weights GGUF, which carries the head).
- Gufo started from an administrator window: shown as "running as administrator; stop it
  there", its port treated as busy, and updates refuse to start while it runs.
- Warning banner when Gufo Manager itself runs as administrator.
- Restart a server that stops unexpectedly, at most 3 times in 5 minutes, then notify.
  Per server ("Restart it if it stops unexpectedly", off by default); paused during updates.
- Server logs roll over at the next start once over 50 MB (3 old logs kept).
- Error messages mention Defender Controlled folder access (access denied) and antivirus
  quarantine (file missing after download); folder-lock messages name likely causes.
- Exposing a server with `--host` (not 127.0.0.1) asks first and says to allow Private
  networks only in the Windows Firewall prompt.

## Next (priority order)

1. **Task profiles**: a named set of servers and settings (Coding, Writing, Voice, Art)
   switched with one click, stopping and starting servers as needed. Needs multi-server UI.
2. **GPU memory planner**: loaded / needed / free from `state_capacity` and
   `gpu_device_used_mib` log lines; warn before overcommitting; optionally unload idle models.
3. **Single-port proxy** (optional) routing by model name, so apps use one URL.
4. **Release notes against your setup**: flag BREAKING lines that touch options your
   profiles use.
5. **After an update**, check each profile's options against the new `--help` and flag
   removed or renamed ones.
6. **Benchmark history** per version and settings, as a chart.
7. **Quick test chat** for any running server (after 1 to 3).

Smaller:

- Tray icon colour by state (grey / amber / green / red; the header dot already does this).
- "Copy settings for VS Code / Hermes / Continue" buttons.
- Log viewer that understands Gufo's `key=value` lines (filter errors, requests, loads).
- Disk use per model; warn that deleting files from `blobs` by hand breaks models (hardlinks).
- "Copy diagnostics" bundle (version, `gufo diagnose`, recent logs, settings).
- Export / import settings.

Later:

- Health probe for a running-but-stuck server; consider `--stall-timeout-ms` so it exits
  and the crash restart takes over.
- "Stop when idle": wait for in-progress requests before a restart or update.
- Updates: free-space check before staging, scheduled updates ("tonight", "when idle"),
  version pinning, a self-update check for Gufo Manager.
- Global hotkey; battery awareness (lighter profile on battery); keep the PC awake while
  serving requests (`SetThreadExecutionState`).
- First-run summary (Gufo version, models, servers, imported launcher settings).
- Network exposure as a deliberate switch with an API key, if Gufo supports one.
- Test with a fake `gufo.exe` before each build.

Deferred: home automation (MQTT, `/status`).
