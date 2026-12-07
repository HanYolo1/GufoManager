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

### Open, the user's decision

- Code signing (SmartScreen warns "unknown publisher" until then): Azure Trusted Signing, SignPath Foundation
  (free for qualifying open-source projects) or a commercial certificate.
- winget package (needs the public repo and a few releases).
- Hermes text to speech and Continue autocomplete in the per-harness setup.

## Done

### Servers

- Text server plus any number of extra servers (speech, voice, embeddings, rerank, image, video), each with its
  own settings, log, Start/Stop and "Start automatically"; free ports by kind; port clashes name the program.
- Server page in sub-pages: Overview (a card per server), Settings, Log, Benchmarks, Test chat.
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
- Code health (0.19.0): recommended analyzers with warnings as errors, no unused code, smaller view models;
  polls every 6 s instead of 2 while hidden in the tray and quiet.
- Protect the setup (0.20.0): speed check of the text server after each Gufo update with the offer to roll back;
  activity timeline on the Help page and in "Copy diagnostics".
- Disk space (0.21.0): "Free up disk space..." on the Models page (old Gufo versions, release downloads,
  unfinished downloads, Hugging Face cache, prompt caches; nothing deleted unless ticked).
- Finding things (0.22.0): Ctrl+K command search, context meter on text server cards, log search and export.
- Everyday helpers (0.23.0): compare two text servers in the test chat, "what changed for you" in Gufo's release
  notes, settings advice from usage, and a delay and plugged-in check for servers started at login.
- New users (0.24.0): starter profiles (Chat, Coding, Voice, Search/RAG, Art) with suggested models, and a
  "Get started" step on first run.
- Documentation (0.25.0): the guide (docs/guide.md), the Gufo compatibility routine and its fixture recorder.
- Experimental models (0.26.0): an Experimental view on the Models page for models not in Gufo's catalog, tested
  to load with Gufo. Each has its own server and is clearly labelled as not provided by Gufo, and its downloads
  are checked against their SHA-256. The list is in a data file; the first entry is Qwen4 35B-A3B Q8_0.
- Quality check (0.27.0): Gufo's `gufo eval` (DS4 capability questions) against a text server, from the Server
  page, with saved results and a question-by-question comparison of two runs; labelled as measured on this PC.
- Benchmarks (0.28.0): speed and quality runs in one table on their own sub-page; tick two for a verdict, a
  like-for-like warning, a metrics table and the answers to the questions graded differently.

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
- AI suggestions from Windows' built-in Phi Silica model: tried 7 Dec 2026 in a throwaway app, nothing built.
  The verdict is no-go for now.
  - It works on a Strix Halo PC (Windows 11 26H2 build 26300). The model is part of Windows, so there's nothing
    to download or bundle. It ran on a separate compute adapter (the NPU): the Radeon GPU stayed idle and its memory
    was untouched.
  - Speed: about 0.25 s to the first word, about 23 tokens/s, and 1.3 s for a one-word answer.
  - Turning a typed request into an action ("free up some VRAM", "I want to talk with my microphone") was right
    for 18 of 20 requests.
  - Explaining Gufo log errors was weak. The explanations were plausible but often generic, and 2 of 6 gave
    wrong advice: for an unknown option it suggested passing it after `--`. Gufo Manager's own checks (port
    holder named, options checked against `--help`) are already more precise.
  - Why not now:
    - Phi Silica only answers apps with package identity and the `systemAIModels` capability. Gufo Manager is a
      plain installed app, so it would need a signed sparse package, which needs code signing first.
    - The feature unlock it needs reported "available without a token" on this build; that could change.
  - Revisit after code signing (see "Open, the user's decision"). Then the starting point would be natural
    language in Ctrl+K, as an extra line labelled "AI suggestion". It would be off by default, suggest-only, keep
    the normal confirmations, and run on this PC only.
  - The NPU's activity shows in Windows' GPU Engine counters, on its own adapter with no dedicated memory. That
    suggests the readout above is possible; confirm which adapter is the NPU first.
