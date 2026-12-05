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

## Releases

Each release is one or more sessions; start one only when asked.

### Release 1: Quick wins (independent, about one session)

- Tray icon colour by state (reuse the header dot logic).
- "Copy settings for VS Code / Hermes / Continue" buttons.
- "Copy diagnostics": version, `gufo diagnose`, log tails, settings (paths only, no secrets).
- Export / import settings.
- Disk use per model, with the warning that deleting files from `blobs` by hand breaks
  models (they are hardlinks).
- Free-space check before an update.
- Project hygiene: README and changelog; keep the project folder and push it to a private
  GitHub repo.

Done when: each is visible in the app, with tests where there is logic.

### Design pass (before Release 2)

Keep Server tab changes compatible with the server list Release 2 brings.

- Bugs first: open centred and sized to the work area, remember position and size
  (clamped to a visible screen); the Server log hides the app's own health checks,
  wraps lines, colours WARN/ERROR, filters All / Requests / Errors, and is smaller.
- Style: dark header bar instead of saturated blue; one softer accent; green / amber /
  red / grey only for status, as labelled states (Running, Loading, Stopped, Crashed);
  monospace only for paths and logs; consistent spacing; brighter hint text; light and
  dark themes following Windows.
- Header: "http://127.0.0.1:8080/v1 · 131k context" with a Copy button; tabs with a clear
  selected state and small icons.
- Server: one Start/Stop toggle plus Restart; settings save as you edit with "Changes
  apply on restart" and an Apply button enabled only when something changed; friendly
  model names with the id in grey; context presets 8k / 32k / 64k / 128k / 256k / custom.
- Models: table full height, output only while a task runs; installed rows in normal
  text with a green "Installed" tag; "Download checked" disabled until something is
  ticked; descriptions wrap or show in a tooltip.
- Updates: one status card ("You're up to date: 0.40.0 · checked 03:33"), release notes as
  the main area, "What happened" only during an update, BREAKING CHANGES in amber.
- Connect apps: each value and its Copy button on one row (API key too), values styled
  read-only; each app's instructions in an expandable section.
- Settings: labels no longer overlap fields; no field focused on open; a one-line
  explanation under each folder.

Done when: screenshots of every tab at the Z13's resolution look right.

### Release 2: Several servers (needed by most of what follows)

- Server tab becomes a server list (text, ASR, TTS, embeddings, rerank, image), each
  with its own settings, log, Start/Stop and auto-start; default ports by kind, no clashes.
- Log viewer that understands Gufo's `key=value` lines (errors / requests / loads).
- Health probe plus `--stall-timeout-ms`, so a stuck server exits and the crash restart
  takes over.
- "Stop when idle": wait for in-progress requests before a restart.

Done when: the installed voice, search and image servers run beside Qwen4 with correct status.

### Release 3: Task profiles and memory planner

- Task profiles (Coding, Writing, Voice, Art): one click stops and starts servers, with a
  preview ("will stop: text server, 1 request in progress").
- GPU memory planner: used / about to be used / free bar from `state_capacity` and
  `gpu_device_used_mib`; warn before overcommitting and suggest what to stop.
- Battery awareness (lighter profile on battery); keep the PC awake while serving
  (`SetThreadExecutionState`); global hotkey.

Done when: Coding -> Art -> Coding switches without running out of memory, and the planner
matches Gufo's figures.

### Release 4: Safer updates (independent of 2 and 3; any time after 1)

- Release notes checked against the profiles' options (flag BREAKING items).
- After an update, validate each profile's options against the new `--help`.
- Version pinning, scheduled updates ("tonight", "when idle"), a self-update check for
  Gufo Manager.
- End-to-end updater test in the app: install 0.39.0 in a scratch folder, update to
  0.40.0, roll back. (The Core update code already passed this in a scratch copy on
  5 Dec 2026, 0.40.0 -> 0.39.0 -> rollback; the user's own test through the app is deferred
  to here.)

### Release 5: Measuring and trying

- Benchmark history (`gufo bench` from the app; chart by version, profile, power mode).
- Quick test chat for any running server.
- Optional single-port proxy routing by model name.
- First-run summary screen.

### Not planned now

- Home automation (MQTT, `/status`).
- Network exposure with an API key, unless Gufo adds key support.