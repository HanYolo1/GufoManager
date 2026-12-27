# Gufo Manager

[![Latest release](https://img.shields.io/github/v/release/HanYolo1/GufoManager)](https://github.com/HanYolo1/GufoManager/releases/latest)
[![CI](https://github.com/HanYolo1/GufoManager/actions/workflows/ci.yml/badge.svg)](https://github.com/HanYolo1/GufoManager/actions/workflows/ci.yml)

A Windows app for running [Gufo](https://github.com/gufo-org/gufo) on your own PC: start and stop its servers,
switch between groups of models, download and check models, install Gufo updates safely, and connect your apps and
agent tools to it. Unofficial and community-made; not part of Gufo.

**[Download the latest release](https://github.com/HanYolo1/GufoManager/releases/latest)** ·
**[Read the guide](docs/guide.md)** · Tested with Gufo 0.44.0

![The Server page in dark mode: "All good: 3 servers running, 65.0 GB free, no updates" with Stop all beside it; the text server, nicknamed Qwen 27 Main, running with a 128k context and working on a request, with a red Stop; the GPU memory bar at 31.0 of 96.0 GB with the 90% warning line; speech-to-text and embeddings servers running, an image server and a second text server stopped. The sidebar groups the pages under Run, Connect and Insights (sample data in a test copy)](docs/screenshots/overview-dark.png)

## Why Gufo Manager

- **No command line for everyday use.** Starting servers, installing and checking models, and updating Gufo are
  buttons, not `gufo` commands with flags; rare options still have an "Extra options" box.
- **Gufo's recommended setup by default.** New servers use Gufo's defaults; anything you change is marked
  "changed · reset", and one click resets it.
- **Careful updates.** Gufo downloads are checked against their SHA-256 and tried in a staging folder before
  they're swapped in. The previous version is kept for rollback, and the speed is measured again afterwards.
- **GPU memory kept in check.** Starting a server that would go past your memory warning asks first, and a
  group switch stops servers before it starts new ones.
- **One place for every server**, including ones started by agents such as Hermes, with a restart if one stops
  unexpectedly.
- **Made for Strix Halo.** Speech, voice and embedding servers can run on the Ryzen AI NPU, other programs using
  the GPU are named, and an AMD driver update triggers a speed check.
- **Not only Gufo.** Models Gufo doesn't run can use llama.cpp, AMD's Lemonade Server or another engine you
  point to, with the same server cards.
- **Ready for agents.** One-click setup for your apps, `servers.json`, and an MCP server for Claude Code,
  Copilot, Hermes, LM Studio and others.
- **Your phone and other PCs too.** Through the Gateway, devices on your network or VPN can chat with your
  models, start the one they pick, and (if you allow it) use the MCP tools, with a key.
- **Local and private.** No telemetry. Gufo Manager only contacts GitHub, for Gufo and Gufo Manager releases;
  everything it serves stays on 127.0.0.1 unless you turn on the Gateway's Other devices.
- **Safe to try.** Changes can be undone, settings are backed up with each new version, and uninstalling never
  removes Gufo or your models.

## Quick start

1. **Install.** Download `GufoManager-vX-setup.exe` from the
   [latest release](https://github.com/HanYolo1/GufoManager/releases/latest) and run it. It installs for your
   user only, with no admin prompt.
2. **First run.** Gufo Manager finds Gufo (or offers to install it into a folder you pick) and runs
   `gufo diagnose` once to check the PC.
3. **Say what it's for.** Tick chatting, coding, voice, documents or images: Gufo Manager suggests the models and
   shows their size (20 to 50 GB for most, so the first download can take a while). Nothing downloads until you
   press Create and download. Or skip it and pick any model on the Models page.
4. **Run it.** On the Run page, press Start on the group, or Run beside a model under Ready to run.
5. **Connect your app.** On Connect, pick your app's tile: Connect sets it up for you, or Copy gives you its
   settings to paste.

## Features

**Run**
- [Servers](docs/guide.md#servers): every installed model ready to run, in two-line rows with one button, recently
  used first; a status line that turns amber only when something needs you.
- [Context calculator](docs/guide.md#servers): the GPU memory a context and sessions need, before you start.
- [Groups](docs/guide.md#groups): switch sets of models in one click, after a one-line preview; Help
  me pick suggests your models for each use, and starter groups suggest what to download; export and import without
  keys or addresses.
- [Benchmarks](docs/guide.md#benchmarks): speed and Gufo's quality check in one table, with run-to-run comparison.
- [Blind A/B test](docs/guide.md#blind-ab-test): two servers answer the same message; pick the better one unseen.
- [Why is it slow?](docs/guide.md#why-is-it-slow): heat, power mode, other programs, a full context, in plain words.
- [On the NPU](docs/guide.md#on-the-npu): speech and embedding servers on the Ryzen AI NPU.
- [Other engines](docs/guide.md#other-engines): llama.cpp, Lemonade Server or any OpenAI-style server.

**Models**
- [Gufo's catalog](docs/guide.md#models): download, update and verify models, with nicknames for long names.
- [Bring your own model](docs/guide.md#bring-your-own-model): GGUF fine-tunes and quants from LM Studio, the
  Hugging Face cache or any folder.

**Connect**
- [Connections](docs/guide.md#connections): each device, app and agent with its own key, permission and groups.
- [Work](docs/guide.md#work-agents-and-tasks): what your agents do, and tasks you start here or from a trusted device.
- [Connect apps](docs/guide.md#connect-apps): VS Code, Continue, Hermes, GitHub Copilot, OpenCode, Cline and
  more, set up in one click with Undo.
- [Gateway](docs/guide.md#gateway): one address for all your models; apps name a setup or a model, and a
  stopped one can start when asked (by its group's rules). Other devices on your network or VPN
  can use it too, with an optional key; wrong keys are slowed down.
- [Privacy](docs/guide.md#privacy): Gufo's servers stay on this PC, and a check of what's reachable, including
  other devices using the Gateway.
- [Agent tools (MCP)](docs/guide.md#agent-tools-mcp): read tools always; start and stop only when you allow it.
  Other devices can use them through the Gateway: reading, and control only if you turn it on.

**Keep it running**
- [Updates](docs/guide.md#updates): Gufo and Gufo Manager, checked, staged, with rollback and a known-good setup.
- [Monitor](docs/guide.md#monitor): live, requests, speed, usage and activity in one place.
- [Usage and Your week](docs/guide.md#connect-apps): requests and tokens per app, and a weekly summary.
- [Hardware](docs/guide.md#hardware-power-and-heat): GPU heat, power and speed per watt in each power mode.
- [Undo](docs/guide.md#undo), [Moving to a new PC](docs/guide.md#moving-to-a-new-pc) and
  [Ctrl+K to find anything](docs/guide.md#finding-things).

![Connect apps: a tile for each app (VS Code, Continue, Hermes, GitHub Copilot, OpenCode, Cline, OpenClaw, Unsloth Studio, Other tools), Connected now, and Manual setup with the base URL, model name and API key to copy (sample data)](docs/screenshots/connect-apps.png)

## Requirements

- Windows 11 (x64). The setup also runs on Windows 10 1607 or later.
- Gufo for Windows and its hardware: an AMD Strix Halo GPU (gfx1151). Gufo Manager checks this on first run.
- **Tested with Gufo 0.44.0.** Each Gufo release is checked with
  [docs/gufo-compatibility.md](docs/gufo-compatibility.md).

The setup upgrades an existing copy in place (servers keep running, settings are kept). For a portable copy, unzip
`GufoManager-vX-win-x64.zip`. Windows SmartScreen may warn about an "unknown publisher" because the app isn't
code-signed yet: click More info, then Run anyway. [Where things are](docs/guide.md#where-things-are) lists its
files.

## Links

- [Guide](docs/guide.md): how to use it, page by page.
- [CHANGELOG.md](CHANGELOG.md): changes by version.
- [ROADMAP.md](ROADMAP.md): how it works, what's done and what's planned.
- [CONTRIBUTING.md](CONTRIBUTING.md): building, testing and pull requests.
- [SECURITY.md](SECURITY.md): how to report a security problem privately.
- [LICENSE](LICENSE): MIT.
