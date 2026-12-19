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
- **Files:** settings, records, logs, backups and `errors.log` in `%LOCALAPPDATA%\GufoManager` (settings were in
  `%APPDATA%\GufoManager` before 0.55.0); `servers.json` stays in `%APPDATA%\GufoManager`.
  `GUFOMANAGER_TEST_ROOT=<folder>` runs a test copy with all of these in that folder.
- Known limit: WPF's pen support fails to load from folders with paths over 260 characters, so run the app from
  its install folder, not from deep build output.

## Principles

- Gufo is the source of truth: read `--version`, `model list --json`, `--help`, the logs and `installed.json`;
  don't duplicate what Gufo reports. When Gufo adds something the app works around, use Gufo's.
- Gufo's recommended setup by default; the user's own changes are shown as changes. Measurements made on the
  user's PC are labelled as such and kept apart from Gufo's recommendations and quality reports.
- Gufo Manager never picks a model or routes requests on its own, and never downloads or installs an engine.
- One release at a time, each on its own branch and PR, merged after CI and a check in a test copy.
- Keep it quiet: notify only for crashes, finished updates and failures.
- Fail loudly, recover easily: clear results with Gufo's output one click away; preview and undo for
  destructive actions; nothing deleted without asking; automated changes written to Activity.
- Connected apps come first: warn before anything interrupts a server.
- No clutter: new features must not crowd a page. Rarely used options go a click deeper (folded or behind ⓘ),
  never removed. Every page is checked at 1280x752 and 1920x1040, light and dark.
- No hard-coded model knowledge where the catalog can say it (components `mtp`, `dflash`, `mmproj`).

## Planned

In this order; small items grouped into one release. Each is checked against the code first.

1. **Cloud cost on Usage**: what the same requests would have cost on a cloud API, as an estimate.
2. **Benchmarks with your own questions**: a quality check from a file of your own prompts and expected answers.
3. **Workload replay**: replay a recorded mix of requests against another model or setting, to compare them.
4. **Unsloth bridge**: closer work with Unsloth Studio, beyond the Connect apps tile.
5. **"Tune for me"**: suggest settings from measurements. Waiting on the user's design decisions.
6. **Multi-GPU readings (ADLX)**: the Hardware page for PCs with more than one AMD GPU. Needs a test PC.
7. **Gateway, deferred items**: a `gateway_status` MCP tool, and "Use the Gateway" on Connect apps.

### Open, the user's decision

- Code signing (SmartScreen warns "unknown publisher" until then): Azure Trusted Signing, SignPath Foundation
  (free for qualifying open-source projects) or a commercial certificate. A draft policy is in PR #51.
- winget package.
- Hermes text to speech and Continue autocomplete in the per-harness setup.

## Done

### Servers

- Text server plus any number of extra servers (speech, voice, embeddings, rerank, image, video), each with its
  own settings, log, Start/Stop and "Start with Gufo Manager"; free ports by kind; port clashes name the program.
- Each server opens its own page (0.59.0), titled with its type and model, with Settings, Log, Benchmarks and Test
  chat tabs.
- Gufo's recommended setup by default; options changed from Gufo's defaults show "changed · reset", with what the
  running server loaded with.
- Speed-up options from the catalog: MTP (from the main weights or the separate file), DFlash2 and DSpark draft
  models; optional model parts offered where they're missing.
- Health line and activity on cards; Stop and Restart wait for or name requests in progress.
- Restart after a crash (at most 3 times in 5 minutes), "Stop it if it hangs", "Stop when unused", prompt cache on
  disk, log roll-over.
- Why a server stopped (0.32.0), read from the end of its log, with what to try and a link to the guide (0.52.0).
- Servers started outside Gufo Manager: listed with who started them and who uses them, View log, Stop, "Manage
  this server"; restarted with their exact command line after a Gufo update.
- A new server opens on its Settings page with Start at the top (0.40.1).
- Exposing a server beyond this PC asks first.

### Strix Halo, the NPU and other engines

- Speech, voice and embedding servers on the Ryzen AI NPU (0.37.0), with measured GPU and NPU numbers.
- Other engines (0.36.0): llama.cpp's llama-server, AMD's Lemonade Server or any program with an OpenAI-style API,
  pointed to by the user, with the same cards, logs, crash restart and memory check.
- AMD driver watch (0.38.0): every speed result records the driver; a speed check after a driver update.
- Other programs using the GPU named under the memory bar (0.39.0).
- GPU memory split advisor (0.40.0) for unified memory.
- Hardware page (0.43.0): the GPU's temperature, power, clock and load through AMD's ADLX, and speed measured per
  power mode with a suggested mode; Gufo Manager never switches the mode.

### Memory, profiles and measuring

- GPU memory bar, a question before a start that would pass the warning, fit hints before downloads.
- Context calculator (0.56.0): the GPU memory a context and number of sessions need, and "Compare contexts".
- Task profiles: named sets of servers, switched from the Server page or the tray after a preview. Starter
  profiles (Chat, Coding, Voice, Search/RAG, Art) with suggested models (0.24.0), which use the models you have
  when they can (0.62.0). New profile... (0.62.0): a profile from your servers and installed models.
- Profile rules (0.53.0): suggest a profile at certain times, on battery or when plugged in; a rule may switch on
  its own, but never stops a server in use.
- "Stop all" on the Server page and in the tray: one question for the servers Gufo Manager runs, a separate one
  for servers other apps started.
- Speed measurement with history per model, labelled by Gufo version, speed-up, context, sessions and power.
- Quality check (0.27.0): Gufo's `gufo eval` (DS4 capability questions), labelled as measured on this PC.
- Benchmarks (0.28.0): speed and quality runs in one table; tick two for a verdict, a like-for-like warning, a
  metrics table and the answers to the questions graded differently.
- Test chat, Compare with a second text server, and a blind A/B test (0.54.0).
- Why is it slow? (0.50.0): heat, power, other programs on the GPU, memory, context and speed-up, read once.
- Keep the PC awake while serving (optional).

### Models

- Installed and "Get models": download, remove, verify after every download, repair, optional parts, update when
  the installed files differ from the pins, disk use per model, a monthly check, links to Gufo's quality reports.
- Newer model files are hard to miss (0.29.0), with a free-space check before updating (0.31.3).
- Ready for what a later Gufo adds (0.30.0): unknown statuses, model types and draft methods work without an
  update.
- Bring your own model (0.41.0): GGUF models outside Gufo's catalog, recognised from each file's header, with
  their engine, speed-up, vision part and samplers. It also searches the Hugging Face cache (where Unsloth Studio
  downloads) and folders you add (0.60.0).
- Models Gufo streams from the SSD (0.60.2): DeepSeek V4.1 Flash runs though it is bigger than GPU memory, so it
  gets no memory warning, and its row says "Streams from the SSD".
- Find duplicate models (0.51.0), compared byte for byte before a copy is removed.
- Nicknames for models (0.59.2): a short name on cards, in the sidebar, in Usage and in notifications.
- The Experimental models view (0.26.0) became Bring your own model in 0.41.0; its list was removed in 0.55.0, when
  its only model joined Gufo's catalog.

### Updates and safety

- Gufo updates with checks (a folder test before installing, 0.59.5), staging, rollback, free-space check, install from ZIP, extension updates.
- Stay on a version, "Install tonight", breaking changes that mention the servers' options, the servers' options
  checked against `--help` after updates; what changed from Gufo X to Y (0.31.0).
- Speed check after each Gufo update, with the offer to roll back.
- Gufo Manager updates itself (0.17.0); Check now also finds Gufo Manager updates (0.31.1). The self-update waits
  for the old copy to close (0.55.2) and no longer reports a false crash at start (0.55.3).
- Settings history in Activity, in words, and a known-good setup to return to (0.35.0).
- Backups of the settings and records on the first start of a new version, "Restore a backup...".
- Undo instead of questions for changes that can be taken back exactly (0.49.0).
- "Is everything OK?" at the top of the Server page (0.48.0).
- Disk space: "Free up disk space..." (0.21.0).
- Moving to a new PC (0.42.0): settings saved to a file with the list of models; loading shows what changes first
  and downloads the missing models.

### Connecting apps

- Connect apps: a tile per app (0.59.1) for VS Code, Continue, Hermes, GitHub Copilot (app and CLI), OpenCode,
  Cline, OpenClaw, Unsloth Studio and other tools; "all roles" setup for Hermes and Continue; Manual setup.
- One-click Connect (0.55.0) for Copilot, OpenCode, Cline and OpenClaw: shows the change, keeps a copy, offers Undo.
- Apps' saved settings checked (0.34.0), with Fix.
- The apps connected now and earlier today; requests and tokens per app (Usage page).
- Your week (0.58.0) at the top of Usage, with an optional Monday notification.
- servers.json, a read-only list of servers for agent tools.
- MCP server (local HTTP on 127.0.0.1 and stdio): read tools on by default (more in 0.33.0), control tools (start,
  stop, switch profile) off until turned on, and then only for apps with the MCP token (0.44.0). "Add to" for
  Copilot, Hermes, Continue and LM Studio.
- Gateway for other devices (0.61.0): devices on this PC's networks or on ranges you add (such as a VPN's) use
  the models through the Gateway, optionally with a key; the servers stay on this PC. They see the models they
  can start too, and the Gateway sends requests under the name each server answers to.
- MCP for other devices (0.62.0): reading tools through the Gateway at `/mcp`, off by default; start, stop and
  switch as a second opt-in that needs the key, each action logged. Limits, redacted paths and a wrong-key
  throttle (0.62.0, 0.62.1).
- Gateway: one address for all servers (stage 1, 0.45.0) with aliases per task profile, and start on demand
  (stage 2, 0.46.0), for the task profile's servers or any of yours ("Which servers", 0.62.0). Off by default;
  never picks a model on its own.
- Privacy page (0.57.0): "Only allow requests from this device", on by default, and a read-only privacy check.

### App

- A calmer redesign (0.59.0): a grouped sidebar (Run, Connect, Insights), page titles, help behind ⓘ, one type
  scale (0.59.1), quieter buttons and a red Stop.
- Windows 11's Mica Alt material and a Theme choice (Same as Windows, Light, Dark) (0.59.2).
- One view with every option (0.59.2): the Simple/Advanced switch (0.47.0) was removed; rarely used options are
  folded or behind ⓘ instead.
- Tray icon by state with a per-server menu; single instance; close to tray; start with Windows.
- First-run window (install or find Gufo), `gufo diagnose` check, setup summary, "Get started".
- Ctrl+K command search, log search and export, context meter on text server cards.
- Help: Check this PC, Copy diagnostics (user name and tokens removed), Activity, errors.log for crashes.
- Setup program (per user, no admin prompt) and ZIP; uninstall asks before removing Gufo Manager's own data.
- Light, dark and contrast themes; keyboard focus outline; names on every control for screen readers, kept by a
  test.
- Fits small and large screens (per-monitor DPI, window kept on screen), touch scrolling, 40 px touch targets.
- UI tests in CI, with pictures of every page in light and dark mode.
- Documentation: the guide (docs/guide.md) and the Gufo compatibility routine with its fixture recorder.

## Not planned

- A phone dashboard, several users, online preset sharing, GPU temperature alerts (heat is shown as text only).
- Translations: English only, unless users ask.
- Home automation (MQTT). Servers themselves on the network with a key, unless Gufo adds key support (other
  devices use the Gateway instead, 0.61.0).
- A custom agent harness.
- Running NPU runtimes other than Gufo (Ryzen AI SDK, ONNX and the like): Gufo Manager manages Gufo.
- A Hugging Face sign-in indicator: none of the models in Gufo 0.42.0's catalog is gated. Revisit if one becomes
  gated.
- AI suggestions from Windows' built-in Phi Silica model: tried 7 Dec 2026 in a throwaway app, nothing built.
  The verdict is no-go for now.
  - It works on a Strix Halo PC (Windows 11 26H2 build 26300). The model is part of Windows, so there's nothing
    to download or bundle. It ran on the NPU: the Radeon GPU stayed idle and its memory was untouched.
  - Speed: about 0.25 s to the first word, about 23 tokens/s, and 1.3 s for a one-word answer.
  - Turning a typed request into an action ("free up some VRAM", "I want to talk with my microphone") was right
    for 18 of 20 requests. Explaining Gufo log errors was weak: plausible but often generic, and 2 of 6 gave wrong
    advice. Gufo Manager's own checks are already more precise.
  - Why not now: Phi Silica only answers apps with package identity and the `systemAIModels` capability, so Gufo
    Manager would need a signed sparse package, which needs code signing first.
  - Revisit after code signing. Then the starting point would be natural language in Ctrl+K, as an extra line
    labelled "AI suggestion": off by default, suggest-only, with the normal confirmations, on this PC only.
