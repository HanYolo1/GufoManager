# Gufo Manager

[![Latest release](https://img.shields.io/github/v/release/HanYolo1/GufoManager)](https://github.com/HanYolo1/GufoManager/releases/latest)
[![CI](https://github.com/HanYolo1/GufoManager/actions/workflows/ci.yml/badge.svg)](https://github.com/HanYolo1/GufoManager/actions/workflows/ci.yml)

A Windows app for running [Gufo](https://github.com/gufo-org/gufo) on your own PC: start and stop its servers,
switch between task profiles, download and check models, install Gufo updates safely, and connect your apps and
agent tools to it. Unofficial and community-made; not part of Gufo.

**[Download the latest release](https://github.com/HanYolo1/GufoManager/releases/latest)** ·
**[Read the guide](docs/guide.md)** · Tested with Gufo 0.42.0

![The Server page in dark mode: "All good: 3 servers running, 65.0 GB free, no updates" with Stop all beside it; the text server, nicknamed Qwen 27 Main, running with a 128k context and working on a request, with a red Stop; the GPU memory bar at 31.0 of 96.0 GB with the 90% warning line; speech-to-text and embeddings servers running, an image server and a second text server stopped. The sidebar groups the pages under Run, Connect and Insights (sample data in a test copy)](docs/screenshots/overview-dark.png)

## Why Gufo Manager

- **No command line for everyday use.** Starting servers, installing and checking models, and updating Gufo are
  buttons, not `gufo` commands with flags; rare options still have an "Extra options" box.
- **Gufo's recommended setup by default.** New servers use Gufo's defaults; anything you change is marked
  "changed · reset", and one click resets it.
- **Careful updates.** Gufo downloads are checked against their SHA-256 and tried in a staging folder before
  they're swapped in. The previous version is kept for rollback, and the speed is measured again afterwards.
  You can stay on a version or install overnight.
- **GPU memory kept in check.** Starting a server that would go past your memory warning asks first, and a
  profile switch stops servers before it starts new ones. Servers other than the text server can stop
  automatically when unused (off until you choose a time).
- **One place for every server**, including ones started by agents such as Hermes: Gufo Manager can take them
  over and restart them if they stop unexpectedly.
- **Made for Strix Halo.** Speech, voice and embedding servers can run on the Ryzen AI NPU, other programs using
  the GPU are named, an AMD driver update triggers a speed check, and the GPU memory split gets advice.
- **Not only Gufo.** Models Gufo doesn't run can use llama.cpp, AMD's Lemonade Server or another engine you
  point to, with the same server cards.
- **Ready for agents.** OpenAI-compatible settings to copy, `servers.json`, and an MCP server for Claude Code,
  Copilot, Hermes, LM Studio and others.
- **Local and private.** No telemetry. Gufo Manager itself only contacts GitHub, to check for and download Gufo
  and Gufo Manager releases, and Hugging Face for an experimental model you install; Gufo downloads the models
  you ask for. The MCP server listens on 127.0.0.1 only, and "Copy diagnostics" removes your user name and
  tokens.
- **Safe to try.** Settings are backed up the first time each new version starts and can be restored, a test
  copy can run in its own folder, and uninstalling never removes Gufo or your models.
- **Feels at home on Windows 11.** Mica Alt material, the Fluent theme, light or dark (or Windows' choice), and
  rarely used options kept a click deeper instead of crowding the page.

## Quick start

1. **Install.** Download `GufoManager-vX-setup.exe` from the
   [latest release](https://github.com/HanYolo1/GufoManager/releases/latest) and run it. It installs for your
   user only, with no admin prompt.
2. **First run.** Gufo Manager finds Gufo (or offers to install it into a folder you pick) and runs
   `gufo diagnose` once to check the PC.
3. **Get started.** Pick what you'll use Gufo for first (Chat, Coding, Voice, Search/RAG or Art). Gufo Manager
   shows the servers, profile and downloads it would add, with their size, and adds nothing until you say Yes.
   A starter downloads about 20 to 50 GB (Gufo's largest models are over 100 GB), so the first download can take
   a while.
4. **Connect your app.** On Connect apps, pick your app's tile (VS Code, Continue, Hermes, GitHub Copilot,
   OpenCode, Cline, OpenClaw, Unsloth Studio and others): Connect sets it up for you, or Copy gives you its settings
   to paste. Agent tools that support MCP can connect to Gufo Manager itself.

## Features

One or two lines each; [the guide](docs/guide.md) has the details.

### Servers and profiles

- **"Is everything OK?"** at the top of the Server page: one line ("All good: 2 servers running, 18.0 GB free, no
  updates"), which turns amber only when something needs you, with a button to where each thing is fixed.
- A card for each server (text, speech to text, text to speech, embeddings, reranker, image, video) with Start
  and Stop (red, so it's never pressed by mistake), and what it's doing now: "Loading", "Working on 1 request ·
  45 s", or its last answer's speed. The text server shows how much of its context the last request filled.
- **Each server opens its own page**, titled with its type and model ("Text · Qwen 27 Main"), with Settings, Log,
  Benchmarks and Test chat tabs. The sidebar's foot shows the text server's state, one click from its page.
- **Nicknames**: give a model with a long file name a short one ("Qwen 27 Main"). Cards, the sidebar, Usage and
  notifications use it; files and the name apps use stay as they are.
- **Context calculator** in a text server's Settings: the GPU memory the context and sessions need, whether that
  fits under your warning, and "Compare contexts" for other sizes side by side; a click sets one.
- New servers use Gufo's recommended setup; anything you change is marked "changed · reset".
- Task profiles (named sets of servers such as Coding or Voice) switch in one click, after a preview of what
  stops, what starts and the GPU memory afterwards. Starter profiles create one for a common use, with suggested
  models.
- **Stop all...** stops every server Gufo Manager runs, after one confirmation. A GPU memory bar shows each
  server's share, and starting a server that would go past your warning level asks first.
- **Profile rules**: suggest a profile at certain times, on battery or when plugged in. A rule only suggests
  unless you let that rule switch on its own, and even then it never stops a server in use; every switch can be
  switched back.
- Servers that other apps started are listed with who started them, and Gufo Manager can take them over.
- **Other engines**: register llama.cpp's llama-server, AMD's Lemonade Server or any program with an
  OpenAI-style API (Settings > Other engines; Gufo Manager never downloads or installs one). Their servers get the
  same card, log, crash restart, Test chat, Connect apps and memory check, are marked "not a Gufo model", and stay
  out of Gufo bug reports.
- **Runs on: NPU**: speech to text, text to speech and embedding servers can run on the Ryzen AI NPU instead of
  the GPU (where Gufo offers it), so they slow the text server less. GPU stays the default.

### Models

- Gufo's catalog with search and a type filter; one Download button per model, and a note when a model is bigger
  than the GPU's memory.
- Installed models with the servers that use them, Update and Download again; optional parts (such as a separate
  MTP file) and nicknames are in each model's "..." menu. Files are checked (`gufo model verify`) after a download
  and once a month.
- Each model links to Gufo's quality report, where Gufo publishes one.
- **Bring your own model**: GGUF models outside Gufo's catalog (a fine-tune, another quant, a model you got for
  LM Studio), recognised by reading the file's header. Each keeps its engine, speed-up (the file's own MTP block or
  a DFlash2 drafter of the same shape), vision part and sampler settings, used by its servers at every start. Not
  provided or supported by Gufo, and left out of Gufo bug reports.
- **Newer model files** are hard to miss: a count on Models, a note and Update button on the card of each server
  using the model, and one notification per update.

### Updates, for Gufo and the app itself

- Gufo updates are checked against their SHA-256, tried in a staging folder, then swapped in. The previous
  version is kept for rollback, and you can stay on a version or schedule the install for tonight.
- "What changed for you" lists first the release-note lines that mention your servers' options, models or kinds
  of server. After an update, the text server's speed is measured again, with a rollback offer if it got slower.
- Gufo Manager (0.17.0 and later) checks its own releases once a day (or when you press Check now) and upgrades
  in place, after checking the setup's SHA-256. It never installs anything without asking.

### Connect apps and agents

- A tile per app (VS Code, Continue, Hermes, GitHub Copilot, OpenCode, Cline, OpenClaw, Unsloth Studio, other
  tools) with ready-to-paste settings, and "all roles" settings that give a model per role. Copy fills in the
  server's real context, so apps compact in time. **Manual setup** has the base URL, model name and API key for
  anything else.
- **Connect** (GitHub Copilot, OpenCode, Cline, OpenClaw, when installed): writes the text server into the app's
  settings file in one click. It shows the entry and where it goes first, keeps a copy of the file, changes only
  Gufo's own entry, and offers Undo.
- **Apps' saved settings** checks the settings files of those apps (the check only reads them): is a server still
  on that port, with that model and a context no larger than the server's? A notification says when one stops
  matching, and **Fix...** connects the app again.
- `servers.json` lists every server with its kind, address, model and state, for agent tools to read.
- An MCP server (`http://127.0.0.1:41180/mcp` or `GufoManager.exe --mcp`) for Claude Code, Copilot, Hermes,
  Continue and LM Studio. Read tools (servers, recent errors, benchmark results, model updates, settings advice)
  are always on; start, stop and profile switching stay off until you turn them on, and then only for apps with
  the MCP token. **Add to** writes it into Copilot, Hermes, Continue or LM Studio in one click (after showing the
  change, with Undo), and brings an older entry up to date.
- **Gateway** (optional, off by default): one address, `http://127.0.0.1:41100/v1`, for all your servers. Apps name
  a model or one of your aliases (`code`, `fast`) and the request goes to the server running it. It never picks a
  model on its own and listens on this PC only. Optionally it starts a stopped server of your task profile when an
  app asks for it (after the GPU memory check), and stops it again once unused.
- Connect apps shows which programs are connected now; Usage counts requests and tokens per program and server.
- **Your week** (top of Usage): this week or last in a few lines: requests per app, reply speed against the week
  before, unexpected stops, updates, disk space and models unused for 30 days. Optionally a notification on Mondays.

![Connect apps: a tile for each app (VS Code, Continue, Hermes, GitHub Copilot, OpenCode, Cline, OpenClaw, Unsloth Studio, Other tools), Connected now, and Manual setup with the base URL, model name and API key to copy (sample data)](docs/screenshots/connect-apps.png)

![The Usage page: Your week (2,394 requests, 5.8 million tokens, most from VS Code and Hermes; speed as the week before; no unexpected stops) and Use by app for the last 7 days (sample data)](docs/screenshots/usage.png)

### Privacy

- **Privacy** page: "Only allow requests from this device" (on by default) keeps every server on this PC
  (127.0.0.1), whatever its own settings say. Turning it off asks first.
- **Privacy check** reads, and changes nothing: the address each server listens on, whether another device is
  connected, Windows Firewall, and what Gufo Manager itself sends over the internet (only update checks, when on).

![The Privacy page: "Only allow requests from this device" ticked, and a privacy check where every server listens on this PC only, no other device is connected, Windows Firewall is on and prompts and replies stay on this PC (sample data)](docs/screenshots/privacy.png)

### Safety and backups

- Settings and records are backed up on the first start of each new version (the last 5 are kept); Settings >
  Updates > "Restore a backup..." restores one.
- Gufo Manager keeps its own error log (`errors.log`), which also notes when a previous run didn't close
  normally. "Copy diagnostics" includes it, with your user name and tokens removed.
- When a server stops by itself, its card says why (out of GPU memory, a driver reset, a missing or damaged
  model, a taken port, a rejected option) and what to try, read from the end of its log, with a link to the
  guide's section on that cause.
- **Undo** instead of a question for changes that can be put back exactly (deleting or changing a profile,
  resetting a server's options, clearing usage, removing an engine): a bar says what changed, with Undo or Ctrl+Z.
  Deleting files still asks first. Settings can bring the questions back.
- The Activity list (Help page) shows what happened lately: starts, stops, crashes, profile switches, updates,
  restores and settings changes, in words ("Text model: context 64k → 128k").
- **Moving to a new PC**: Help > Your settings > "Save to a file..." includes your models. Loading it on the new
  PC shows first what it changes, keeps that PC's own folders, and downloads the missing models after.
- **Known-good setup** (Updates page): mark a setup that works, and later return to it. It puts back the settings
  and the Gufo version (when it's still kept), and names any models that changed since.
- Downloads and updates are verified (SHA-256, `gufo model verify`), and server options are checked against the
  installed Gufo's `--help`.
- Windows contrast themes, keyboard navigation and screen readers are supported: every control has a name.
- **Theme** (Settings, General): Same as Windows, Light or Dark, applied at once. The window uses Windows 11's
  Mica Alt material; Windows 10, or transparency effects turned off, gives a solid background.

### Runs in the background

- An icon in the notification area shows the text server's state; its menu starts and stops each server,
  switches task profiles and has Stop all, without opening the window.
- Windows notifications when a server is ready or stops on its own, an update is out, or a download finishes;
  clicking one opens the page it's about. One switch in Settings turns them off, with an option to keep showing
  problems.
- It can start when you sign in to Windows; servers that start automatically then wait 60 seconds, and
  optionally until the PC is plugged in. It can also keep the PC awake while servers are working.

### Everyday tools

- **Ctrl+K** finds any page, server, profile, setting or action.
- Server logs coloured by level, with search, time ranges and export.
- Compare two text servers with one message, side by side, or **blind**: the answers as A and B, with names and
  speed hidden until you pick the better one.
- **Why is it slow?** (Benchmarks, or the card's menu) reads heat, power, Windows' power mode, other programs on
  the GPU, memory spilling out of the GPU, a full context, the speed-up and a driver change, and lists the likely
  reasons with what to do. It changes nothing.
- **Benchmarks**: speed measurements and Gufo's `gufo eval` quality check (its DS4 capability questions) in one
  table. Tick two runs to compare them: a one-line verdict, a warning when the runs aren't like for like, a
  metrics table, and the questions graded differently, with both answers. Results are measured on your PC,
  separately from Gufo's published quality reports. With Gufo 0.40.0 and
  0.41.0 the quality check needs a one-time fix, because `gufo eval` looks for its questions in the wrong folder on
  Windows; [the guide](docs/guide.md#benchmarks) shows how.
- "Suggest settings from usage" reads a server's log and suggests a context and number of sessions.
- **For Strix Halo's shared memory and GPU:**
  - "Also using the GPU" under the memory bar names other programs busy on the GPU or holding its memory, since
    they slow the servers down.
  - **AMD driver watch:** every speed result records the driver. After a driver update the text server is
    measured again, and a clear slowdown gets a notice with the old and new numbers.
  - **Hardware page**: the GPU's temperature, power, clock and load, read through AMD's ADLX. Measure the text
    server once in each power mode (Silent, Performance, Turbo) to see speed per watt and a suggested mode;
    Gufo Manager never switches the mode itself. A slower speed result says when heat explains it.
  - **GPU memory split** (Settings) shows how memory is shared between the GPU and Windows, and advises from what
    your servers used. Gufo Manager never changes it; it says where it's set.
- **Free up disk space...** lists old Gufo versions, downloads, unfinished files and caches that can be deleted.
- **Find duplicate models...** finds the same model file in Gufo's models folder, the GGUF folder and LM Studio's,
  and offers the extra copies (compared byte for byte before each is removed). The same model in other quants is
  listed for information only.

## Requirements

- Windows 11 (x64). The setup also runs on Windows 10 1607 or later.
- Gufo for Windows, and Gufo's own hardware requirements: an AMD Strix Halo GPU (gfx1151). Gufo Manager checks
  this on first run. It is developed on a Radeon 8060S.
- Gufo Manager finds Gufo on PATH, in `%LOCALAPPDATA%\Programs\Gufo` or in `C:\Gufo`; if it isn't there, the
  first-run window installs it into a folder you pick or lets you find gufo.exe.
- Models and the Hugging Face cache follow Gufo: `GUFO_MODELS_DIR` and `HF_HOME` if they're set, otherwise
  Gufo's defaults (`%LOCALAPPDATA%\gufo\models` and `%USERPROFILE%\.cache\huggingface`).
- **Tested with Gufo 0.42.0.** Each Gufo release is checked with the routine in
  [docs/gufo-compatibility.md](docs/gufo-compatibility.md).

The setup upgrades an existing copy in place (servers keep running, settings are kept). Uninstalling from
Installed apps asks whether to also remove Gufo Manager's settings and logs; Gufo, its models and the Hugging
Face cache are never removed. For a portable copy, unzip `GufoManager-vX-win-x64.zip` and run
`GufoManager.exe`. Windows SmartScreen may warn about an "unknown publisher" because the app isn't code-signed
yet: click More info, then Run anyway.

## Where things are

- Settings: `%LOCALAPPDATA%\GufoManager\settings.json` (Help > Your settings > Save to a file makes a copy; load it on a new PC to move there).
  Before 0.55.0 it was in `%APPDATA%\GufoManager`. 0.55.0 copies it to the new place once and leaves the old file
  as it was, so an older version still finds settings (as they were then) after a downgrade.
- Gufo Manager's own files: `%LOCALAPPDATA%\GufoManager`: `errors.log`, the activity list (`activity.jsonl`),
  speed history, model checks, and settings backups in `backups`.
- Server logs, your own GGUF files and the prompt cache: the folders on the Settings page (on a new install,
  under `%LOCALAPPDATA%\GufoManager`).
- `servers.json`: its path is on Connect apps (it stays in `%APPDATA%\GufoManager`).
- To try things without touching your setup, start Gufo Manager with `GUFOMANAGER_TEST_ROOT` set to an empty
  folder: its settings and files go there.

## For developers

Needs the .NET 10 SDK.

```powershell
dotnet test tests\GufoManager.Tests
dotnet publish src\GufoManager.App -c Release -o publish
```

This builds into `publish\`; run `publish\GufoManager.exe` from there. Don't publish straight into
`%LOCALAPPDATA%\Programs\GufoManager` over a copy the setup installed: use `scripts\reinstall.ps1` (below) for that.

The UI tests (`tests\GufoManager.UiTests`) start a built copy of the app; set `GUFOMANAGER_UI_EXE` to a copy in a
short folder path. `SmallWindowTests` resizes the window to 1280x752 and 1280x672 layout units and fails on controls
cut off at the right or on top of each other.

To rebuild and reinstall your copy after pulling changes, run this from the repository folder in your own
terminal (not from an app that redirects AppData, such as a Claude session):

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\reinstall.ps1
```

It builds first (a failed build changes nothing), closes Gufo Manager (Gufo servers keep running), copies the
new build into `%LOCALAPPDATA%\Programs\GufoManager` and starts it again. Users install and update with the
setup instead.

- `src/GufoManager.Core`: everything that doesn't need a window (Gufo's CLI, servers, models, updates,
  settings), covered by `tests/GufoManager.Tests`.
- `src/GufoManager.App`: the WPF app (Fluent theme with Mica Alt; light, dark or Windows' choice).
- `tests/FakeGufo`: a stand-in gufo.exe that answers from recorded Gufo output, for tests and demo copies.
- `installer/`: the setup program (Inno Setup). Releases are built by the Release workflow when a `v*` tag is
  pushed.
- New Gufo releases are checked with [docs/gufo-compatibility.md](docs/gufo-compatibility.md);
  `scripts/record-gufo-fixtures.ps1` records a Gufo release's output as test fixtures.

## Links

- [Guide](docs/guide.md): how to use it, page by page.
- [CHANGELOG.md](CHANGELOG.md): changes by version.
- [ROADMAP.md](ROADMAP.md): how it works, what's done and what's planned.
- [SECURITY.md](SECURITY.md): how to report a security problem privately.
- [Code signing policy](CODE_SIGNING.md): what will be signed, how releases are built, who approves signing,
  and the privacy policy.
- [LICENSE](LICENSE): MIT.
