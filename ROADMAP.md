# Gufo Manager roadmap

A Windows app (WPF, .NET 10) to install, run, watch, update and configure
[Gufo](https://github.com/gufo-org/gufo). Unofficial and community-made. This file lists features only: what's
planned and what's done. Changes per version are in [CHANGELOG.md](CHANGELOG.md).

## How it works

- **Servers** start as `cmd.exe /c "gufo.exe serve ... < nul >> <log> 2>&1"`, so they keep running and logging
  when Gufo Manager closes. The app finds them again by scanning `gufo.exe` processes (WMI) and matching
  `--port`. Closing the app never stops servers unless "Stop the servers when I quit" is on.
- **Status** comes from the process list plus `/v1/models` (asked while starting, then once a minute, so the
  server log isn't flooded).
- **Gufo updates** download the release ZIP from GitHub, check SHA-256 against both the API digest and the
  `.sha256` asset, unpack to a staging folder, test the staged `gufo.exe`, stop the Gufo processes running from
  the Gufo folder only, keep the old version as a backup, move the new one in, carry over the user's own files,
  test again in place, roll back automatically on failure, and restart the servers that were running.
- **Files:** settings in `%APPDATA%\GufoManager\settings.json`; records, logs, backups and `errors.log` in
  `%LOCALAPPDATA%\GufoManager`. `GUFOMANAGER_TEST_ROOT=<folder>` runs a test copy with all of these in that folder.
- Known limit: WPF's pen support fails to load from folders with paths over 260 characters, so run the app from
  its install folder, not from deep build output.

## Principles

- Gufo is the source of truth: read `--version`, `model list --json`, `--help`, the logs and `installed.json`;
  don't duplicate what Gufo reports. When Gufo adds something the app works around, use Gufo's.
- Gufo's recommended setup by default; the user's own changes are shown as changes. Measurements made on the
  user's PC are labelled as such and kept apart from Gufo's recommendations and quality reports.
- One release at a time, each on its own branch and PR, merged after CI and a check in a test copy.
- Keep it quiet: notify only for crashes, finished updates and failures.
- Fail loudly, recover easily: clear results with Gufo's output one click away; preview and undo for
  destructive actions; nothing deleted without asking.
- Connected apps come first: warn before anything interrupts a server.
- No hard-coded model knowledge where the catalog can say it (components `mtp`, `dflash`, `mmproj`).

## Planned

In this order; small items grouped into one release. Each was checked against the code first.

### 0.19.0: code health and efficiency

- Stricter compiler warnings, split the largest files (MainViewModel, ServerViewModel), remove dead code; no
  change in behaviour.
- Measure idle CPU and memory while in the tray, then poll less while the window is hidden.

### 0.20.0: protect the setup

- Speed check per text server after each Gufo update (the fixed speed test); warn on a clear slowdown against the
  last measurement and offer the rollback.
- Activity timeline: starts, stops, crashes, updates, profile switches, restores and connected apps, on the Help
  page and in "Copy diagnostics".

### 0.21.0: models and disk space

- Model updates from Gufo's catalog: "update available" when the catalog pins newer files than the ones
  installed (today: only when the installed files differ from the pins), a one-click update followed by a
  verify; never touches a model a running server uses without asking.
- Disk clean-up helper: old Gufo backups, leftover update downloads, Hugging Face cache entries no installed model
  uses, the prompt cache. Sizes shown, nothing deleted unless ticked, models in use never offered.

### 0.22.0: finding things

- Context meter on the text server's card ("41k of 128k") with a warning near the limit.
- Log search: text, errors only, request id, time range; export of just the shown lines.
- Ctrl+K command search: pages, servers, actions (Stop all among them) and settings.

### 0.23.0: everyday helpers

- Side-by-side compare in the test chat: one prompt to two running text servers, with tokens/s and time.
- "What changed for me" at the top of Gufo's release notes (changes touching the user's servers, options and
  models), the full notes behind a link.
- Settings advice from real usage (for example sessions or context actually used), labelled "measured on this
  machine", never applied automatically, apart from Gufo's recommendations.
- Smarter start at login (a delay and/or only when plugged in; to be decided).

### 0.24.0: new users

- First-run wizard: find or install Gufo, hardware check, pick a use, download the recommended model and create
  its servers, connect one app with a test message.
- Starter profiles (Chat, Coding, Voice, Search/RAG, Art) from Gufo's catalog, or a short mapping labelled as
  Gufo Manager's suggestion. Before creating one: downloads, disk space, GPU memory fit and ports. Existing
  servers are reused; the profile is the user's own copy afterwards, never overwritten by catalog changes.

### 0.25.0: documentation

- docs/guide.md, linked from the README: servers, task profiles, Models, Connect apps, MCP and updates, with
  screenshots from a demo test copy.
- Gufo compatibility routine: docs/gufo-compatibility.md (steps for each Gufo release) and a read-only script that
  records Gufo's output as test fixtures (`--version`, help texts, `model list --json`, no server started);
  "Tested with Gufo ..." in the README.
- A draft "Show and tell" post for the Gufo project and a note to its maintainers.

### Open, the user's decision

- Code signing (SmartScreen warns "unknown publisher" until then): Azure Trusted Signing, SignPath Foundation
  (free for qualifying open-source projects) or a commercial certificate.
- winget package (needs the public repo and a few releases).
- Hermes text to speech and Continue autocomplete in the per-harness setup.

## Done

### Servers

- Text server plus any number of extra servers (speech, voice, embeddings, rerank, image, video), each with its
  own settings, log, Start/Stop and "Start automatically"; free ports by kind; port clashes name the program.
- Server page in sub-pages: Overview (a card per server), Settings, Log, Speed and chat.
- Gufo's recommended setup by default; options changed from Gufo's defaults show "changed · reset", with what the
  running server loaded with.
- Speed-up options from the catalog: MTP (from the main weights or the separate file), DFlash2 and DSpark draft
  models; optional model parts offered where they're missing.
- Health line and activity on cards; Stop and Restart wait for or name requests in progress ("Stopped · Undo").
- Restart after a crash (at most 3 times in 5 minutes), "Stop it if it hangs", "Stop when unused" for extra
  servers, prompt cache on disk, log roll-over.
- Servers started outside Gufo Manager: listed with who started them and who uses them, View log, Stop, "Manage
  this server"; restarted with their exact command line after a Gufo update.
- Exposing a server beyond this PC asks first.

### Memory, profiles and measuring

- GPU memory bar, a question before a start that would pass the warning, fit hints before downloads.
- Task profiles: named sets of servers, switched from the Server page or the tray after a preview.
- "Stop all" on the Server page and in the tray (0.18.0): one question for the servers Gufo Manager runs, a
  separate one for servers other apps started.
- Speed measurement (warm-up plus 3 runs) with history and a chart per model, labelled by Gufo version, speed-up,
  context, sessions and power; a test chat for text servers.
- Keep the PC awake while serving (optional).

### Models

- Installed and "Get models" views: download, remove, verify after every download, repair, optional parts,
  update when the installed files differ from the pins, disk use per model, a monthly check, links to Gufo's
  quality reports.

### Updates

- Gufo updates with checks, staging, rollback, free-space check, install from ZIP, extension updates.
- Stay on a version, "Install tonight", breaking changes that mention the servers' options, the servers' options
  checked against `--help` after updates.
- Gufo Manager updates itself (0.17.0): a daily check of its GitHub releases, notify only; "Download and install" checks
  the setup against its published SHA-256 before running it, and Gufo Manager starts again afterwards.
- UI smoke tests in CI (0.18.0): every page opened in a test copy against a stand-in gufo.exe.

### Connecting apps

- Connect apps: values to copy for VS Code, Hermes, Continue and other OpenAI-compatible tools; "all roles" setup
  for Hermes and Continue; the apps connected now and earlier today.
- Requests and tokens per app (Usage page), matched to the connections open while each request ran.
- servers.json, a read-only list of servers for agent tools.
- MCP server (local HTTP on 127.0.0.1 and stdio): read tools on by default, control tools (start, stop, switch
  profile) off until turned on; config snippets and, after asking, writing the config for VS Code and Hermes.

### App

- Tray icon by state with a per-server menu; single instance; close to tray; start with Windows.
- First-run window (install or find Gufo), `gufo diagnose` check, setup summary.
- Settings: folders, startup and closing, notifications, updates, export and import, reset to defaults.
- Backups of the settings and records on the first start of a new version, "Restore a backup...".
- Help: Check this PC, Copy diagnostics (user name and tokens removed), errors.log for crashes.
- Setup program (per user, no admin prompt) and ZIP; uninstall asks before removing Gufo Manager's own data.
- Light, dark and contrast themes; keyboard focus outline; Esc closes dialogs and explanations; names on every
  control for screen readers, kept by a test.
- Fits small and large screens (per-monitor DPI, icons-only navigation when narrow, window kept on screen),
  touch scrolling, 40 px touch targets, explanations behind ⓘ.

## Not planned

- A phone dashboard, several users, online preset sharing, time-of-day profiles, GPU temperature alerts.
- Translations: English only, unless users ask.
- Home automation (MQTT); network exposure with an API key, unless Gufo adds key support.
- A single-port proxy (per-app counts match connections instead) and a custom agent harness.
- A Hugging Face sign-in indicator: none of the models in Gufo 0.40.0's catalog is gated. Revisit if one becomes
  gated.
- The Strix Halo NPU (XDNA 2), researched 7 Dec 2026, nothing built:
  - Gufo 0.40.0 already runs three servers on the NPU with `--npu`: speech-to-text (qwen3-asr), text-to-speech
    (qwen3-tts) and embeddings (embeddinggemma-2). The chat and image servers have no `--npu` option. Today `--npu` can be
    typed into a server's extra options; a "Run on the NPU" switch for those three cards would be a feature for
    the user to decide on.
  - An NPU activity readout in the status line: Windows lists the NPU as a compute accelerator, and its use may be
    readable like the GPU's (GPU Engine counters). Check that before planning it.
  - Running NPU runtimes other than Gufo (Ryzen AI SDK, ONNX and the like) is out of scope: Gufo Manager manages
    Gufo.
