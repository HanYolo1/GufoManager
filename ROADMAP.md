# Gufo Manager roadmap

A Windows app (WPF, .NET 10) to install, run, watch, update and configure
[Gufo](https://github.com/gufo-org/gufo). Installed at
`%LOCALAPPDATA%\Programs\GufoManager\GufoManager.exe` (Start menu: Gufo Manager).

## Resume here (6 Dec 2026)

- **State:** Release 1, the portable install, the review steps and the GUI cleanup (steps 1-16 below) are done and
  on main. Also merged: PR #1 (CI on every push and PR, MIT license) and PR #2 (bug report template, release
  workflow, README download note). Since v0.2.0, on main: finger scrolling (an app-wide ScrollViewer
  PanningMode style, and touch through WPF's pointer input, `EnablePointerSupport` in the csproj; the older WISP
  path didn't deliver drags on the Z13), and test copies (GUFOMANAGER_TEST_ROOT) run next to the installed app.
  The installed app (`%LOCALAPPDATA%\Programs\GufoManager`) runs d05430d (reinstalled 6 Dec and started through
  Explorer, so it isn't under Claude's AppData redirect); Qwen4 on 8080 kept serving throughout.
- **Released:** v0.2.0 (tag on ca9a747), published on GitHub with `GufoManager-v0.2.0-win-x64.zip` and its
  `.sha256`. Release flow: push a `v*` tag; the Release workflow tests, publishes and makes a draft; publish the draft by hand.
  v0.2.1 (6 Dec) adds the touch fixes.
- **v0.3 (merged, PR #3):** Add a server, health line on cards, requests in progress in Stop/Restart (Restart
  waits up to 2 min), README screenshots, "unofficial" line.
- **v0.4 (merged, PR #4):** per-server tray menu, status
  line under every page, activity on cards (from Gufo's request log lines; Gufo logs no progress mid-request),
  "Stopped · Undo" instead of a confirmation when nothing is cut off.
- **v0.13.2 (merged, PR #19; released as v0.13.2):** "Add to Hermes..." finds Hermes's config where Hermes keeps it on Windows and adds to an existing mcp_servers section.
- **v0.14.0 (merged, PR #20; released as v0.14.0):** less scrolling: settings in columns that fill the width, explanations behind an ⓘ, rarely used sections folded and remembered, one row per app on Connect apps.
- **v0.15.0 (merged, PR #21; released as v0.15.0):** a safety net for upgrades: settings and records backed up on the first start of a new version (last 5 kept), "Restore a backup..." in Settings, and settings.json from v0.2, v0.6, v0.9 and v0.13 tested to load with nothing lost.
- **v0.16.0 (in progress, branch release-0.16.0):** contrast themes, one focus outline, Esc closes explanations and dialogs, names on every button, section and input, and a test that keeps it so.
- **v0.13.1 (merged, PR #17; tagged v0.13.1):** contract tests against recorded Gufo 0.40.0 output; --sessions only for text and video servers.
- **v0.13.0 (merged, PR #16; tagged v0.13.0):** MCP server for agent tools: local HTTP and stdio, read tools on by default, control tools off until turned on.
- **v0.12.0 (merged, PR #15; tagged v0.12.0):** per-harness setup: "all roles" settings for Hermes and Continue.
- **v0.11.0 (merged, PR #14; released as v0.11.0):** quality wording: what Gufo's quality reports don't cover, and links to them.
- **v0.10.0 (merged, PR #13; released as v0.10.0):** servers.json, the read-only server list for agent harnesses.
- **v0.9.3 (merged, PR #12; released as v0.9.3):** GUI clean-up, step 3: Connect apps shows the apps connected now.
- **v0.9.2 (merged, PR #11; released as v0.9.2):** GUI clean-up, step 2: Models in two views with buttons per model.
- **v0.9.1 (merged, PR #10; released as v0.9.1):** GUI clean-up, step 1: Usage and Help pages.
- **v0.9 (merged, PR #9; released as v0.9.0):** Release 1b: setup program, notification setting, uninstall clean-up.
- **v0.8 (merged, PR #8; released as v0.8.0):** measuring: speed chart per model on the Server page's "Speed and chat"
  (labelled by version, speed-up, context and sessions, power), a test chat for managed text servers, requests
  and tokens per program on Connect apps (matched to the connections open while each request ran; the user
  chose this over a proxy on 6 Dec), and a setup summary after the first start (and from Settings).
- **v0.7 (merged, PR #7; released as v0.7.0):** safer updates: pin the installed Gufo ("Stay on this version"),
  "Install tonight" (3:00, then the first moment no request runs and no app is connected), breaking changes that
  mention the servers' options listed apart (one-word options only count with their dashes), and the servers'
  options checked against `gufo serve <kind> --help` at start-up, after updates and on demand. Not done: the
  self-update check for Gufo Manager (its repo is private, so there's nothing public to check yet) and the
  user's own end-to-end update test through the app (0.39.0 -> 0.40.0 -> rollback, in a scratch folder).
- **v0.6 (merged, PR #6; released as v0.6.0):** task profiles: named sets of managed servers, switched from the Server
  page or the tray after a preview (stops, starts, what's cut off, GPU memory afterwards). Design chosen without
  the user (they were away): a profile only says which servers run, never changes their settings; a different
  text model per task is a second text server. Ask the user whether that's right.
- **v0.5 (merged, PR #5; released as v0.5.0, which also covers 0.3 and 0.4):** GPU memory bar on the Server page (Windows' adapter and per-process
  counters; the total from Gufo's load line, remembered), a question before a start by hand that would pass the
  warning (user-set, default 90%; estimate: measured here last time, else the model's file size), a fit line in the
  download question, keep the PC awake (off by default; while a request runs, or while a server runs), and port
  clashes name the program holding the port.
  Plan after it, one release at a time, each on its own branch and PR. The user said (6 Dec) to keep merging and
  releasing without stopping unless there's a design question: v0.6 task profiles, v0.7 safer updates,
  v0.8 measuring (+ requests and tokens per client, by matching connections: no proxy). Release 1b
  (installer, notification setting, uninstall clean-up) is due before sharing; the user picks its slot.
- **Checked by the user on the undocked Z13 (6 Dec):** finger scrolling works. The rest of the new GUI there: not
  reported yet.
- **Next:** the user's verdict on the new GUI on the Z13. Only after that: the "later GUI ideas" below.
  Release 2+ only when the user asks.
- **Done, in this order (approved by the user; pushed after each step):**
  1. [x] Don't wipe an unreadable settings.json: keep it as settings.corrupt-<time>.json and say so.
  2. [x] Diagnostics: remove the "Fingerprint ID" line (and real pciId values).
  3. [x] Gufo updates and servers started outside Gufo Manager (5 run from C:\Gufo on 8081-8085,
     started by Hermes): before an update or rollback, list every running gufo server not in the
     settings and say "This also stops N servers started by other apps"; afterwards start each
     again with its exact command line (logs to <log folder>\outside-<port>.log, since their
     own redirection can't be read). Test with a fake gufo.exe; don't stop the real ones.
  4. [x] The other review fixes: default model (first installed text model, or none), hardware
     message from diagnose's "Required" values, PATH check including the machine PATH,
     InstallFolderFor only as-is when empty or holding gufo.exe. (The legacy-import comment is done.)
  5. [x] Server page: list servers started elsewhere (kind, model, port, GPU memory, "started
     outside Gufo Manager") with View log, Stop (confirmed) and "Manage this server"; don't
     offer ports already in use.
  6. [x] "Started by" and "Used by" (asked for by the user after step 5): the first time Gufo
     Manager sees a server started elsewhere it records the starter and its parent in
     `%LOCALAPPDATA%\GufoManager\servers-seen.json` (pid + start time); servers whose starter had
     already exited stay "started outside Gufo Manager". Each server, the text server too, shows
     the programs connected to its port now, or the last ones seen; Stop and Restart ask first
     when something is connected. No process-creation auditing (needs admin).
- **Done, in this order (approved by the user 5 Dec 2026; pushed after each step):**
  7. [x] `reinstall.ps1`: build into a temp folder, quit Gufo Manager cleanly (`--quit`, servers keep
     running), copy into `%LOCALAPPDATA%\Programs\GufoManager`, start it again. README mentions it.
     Real self-update stays in Release 4.
  8. [x] Catch fast starters: WMI `__InstanceCreationEvent WITHIN 1` for gufo.exe (no admin; not
     Win32_ProcessStartTrace), read the parent chain in the handler; the 2 s poll stays as a
     fallback. Test with a starter that exits within milliseconds. Result: events arrive about
     0.7 s after the start, so a starter that lives about a second or more is named; one that
     exits within milliseconds (`cmd /c start`) still can't be, by any method without admin.
  9. [x] One place to run servers: extra (managed) servers get crash restart and "Start
     automatically" like the text server; README / Connect apps explain pointing Hermes at Gufo
     Manager's ports instead of letting it start its own. Ask before taking over anything running.
  10. [x] Stop idle extra servers: per managed extra server, off by default, "Stop when unused"
     (15 min to 2 h). Unused = no connection seen and no new log line since the last of those or
     the start; the row then says "stopped after 30 min unused (17:42)" and crash restart doesn't
     undo it. Not offered for the text server.
- **Done: GUI cleanup (waiting for the user's check on the undocked Z13), in this order (plan and mock-up approved by the user 5 Dec 2026;
  push after each step):**
  11. [x] Server page sub-pages: Overview (text server as a wide card, extra servers as wrapping
      small cards: dot, name, model, port, GPU memory, one short line; Start/Stop plus a "..." menu;
      Apply now only when pending; empty state), Settings (changed-from-defaults summary, Model /
      Performance / Reliability, "More options" collapsed), Log (full height), Speed.
      Clicking a card selects the server for Settings and Log. (Sub-pages are one-item ItemsControls so each
      server gets fresh controls; a reused ContentControl blanked the model box when switching.)
  12. [x] Fit every screen: MinWidth/MinHeight, wrapping, icon-only sidebar when narrow, saved
      position clamped to the work area (also on DisplaySettingsChanged), per-monitor DPI checked.
      (Done: app.manifest PerMonitorV2; icons-only navigation below 960 layout units; header rows wrap;
      after placing, and on display changes, the window is fitted to its screen's work area in physical pixels.)
  13. [x] Models page: status icons per row with details on hover; toolbar keeps main actions.
  14. [x] Settings page: Folders, Startup and closing, Updates, Diagnostics and data; less-used collapsed.
  15. [x] Consistency: one button hierarchy, same confirmation wording, empty states.
  16. [x] Before/after screenshots: Z13 (1280x800), 1366x768, 1920x1080 at 125%/150%, 4K, 125% text;
      then ask the user to undock for a real check. (Done as simulations on the docked 4K TV at 300%: the
      window gets the target's work area and GUFOMANAGER_UI_SCALE, which now also goes below 1 (0.4-2),
      gives the layout the target's size in DIP. Still open: the user's own check on the undocked Z13
      after reinstall.ps1; the "later GUI ideas" wait for that.)
- **The approved direction behind it:** The user: "The Server page is definitely too cluttered and needs too much
  scrolling."
  - Server page in sub-pages: Overview (default; one compact card per server with status dot,
    name and model, port, GPU memory, "Used by", Start/Stop; six servers fit on the Z13 screen
    without scrolling), Settings (the selected server's options in Model / Performance /
    Reliability, with a "changed from Gufo default" summary on top), Log (full height, with
    filters), Speed (Measure speed and history). Clicking a card selects the server for Settings
    and Log (prepares Release 2's multiple servers).
  - Less per row: "Started by" and the command line only when expanded or on hover; "Used by" as
    one short line. Start/Stop as the main button; Restart, View log, Manage this server in a
    "..." menu; Apply now shown only while a restart is pending.
  - Models page: compact status icons per row (installed, verified, check failed, update
    available, optional part), details on hover or in an expander; toolbar keeps the main actions.
  - Settings page: sections Folders, Startup and closing, Updates, Diagnostics and data
    (export/import, Copy diagnostics, Reset), the less-used ones collapsed.
  - Consistency: one button hierarchy, the same confirmation wording, empty states ("No other
    servers running").
  - Check at the Z13's resolution and scaling, and at 125% text; before/after screenshots.
  - Every screen size: the screenshots so far (3540x1944) were the 65" 4K TV the Z13 is docked to.
    The app must also fit the Z13's own panel (2560x1600 at the recommended scaling, about
    1280x800 effective) and other sizes:
    - Layout that adapts from about 1024x700 effective up to 4K: cards wrap, sections collapse, the
      sidebar becomes icons only when narrow; no fixed pixel widths; sensible MinWidth/MinHeight.
    - Per-monitor DPI (PerMonitorV2 in the manifest), so moving between the TV and the Z13 stays sharp.
    - Saved window position: if it doesn't fit the current monitors (saved on the TV, now undocked),
      clamp it to the work area or re-centre it at a size that fits; never off-screen. Same when a
      display is disconnected while open (SystemEvents.DisplaySettingsChanged).
    - Test with screenshots, without changing real display settings unless the user agrees:
      Z13 native (1280x800 effective), 1366x768 at 100%, 1920x1080 at 125% and 150%, 4K at
      150%/200%, and 125% text. Ask the user to undock for a real check on the Z13 panel.
- **Later GUI ideas (to plan after the GUI cleanup; not before the user has seen it):**
  - [x] Top picks, done in v0.4: a tray menu that does most of the work (each server's status with
    Start/Stop, Copy base URL, Show in Gufo Manager); activity on server cards (Gufo 0.40 logs no
    progress mid-request, so it shows "Working on 1 request · 45 s" and the last answer's tokens and
    tokens/s); a status line under every page ("2 of 3 servers running · GPU 38.8 / 115.7 GB · Gufo
    0.40.0, up to date"); Undo instead of "Are you sure?" where safe ("Stopped · Undo" for 10 seconds).
  - Others: a compact always-on-top mini view (status dot, tokens/s, GPU memory); Windows toasts
    for non-urgent results, dialogs only for decisions; brand icons for connected apps in Used by
    and Connect apps; subtle state animations (a progress ring while loading) that respect
    Windows' Animation effects setting; an app icon sharp at every size (200% on the TV); tablet
    mode with bigger controls when the keyboard is detached; an optional large density for
    viewing the TV from a distance.
- **After that:** a few days of real use, the "Before sharing" list below, then Releases 2-5,
  each only when the user asks.
- **The user's standing choices:**
  - Qwen4: MTP on, 128k context, 2 sessions; the separate MTP file isn't used.
  - Qwen3.8 27B (qwen27): DFlash2 on.
  - Work passed on by another Claude session needs the user's own yes before it's built or
    committed. Never stop or restart the 8080 server (agents run on it) or the 8081-8085
    servers without asking.
- **Claude sessions on this PC:** the Claude desktop app is an MSIX package, so a program
  started from a Claude session uses `%LOCALAPPDATA%\Packages\Claude_pzs8sxrjxfjjc\LocalCache\...`
  instead of the real AppData folders. The user's real settings were copied out of there on
  5 Dec 2026; don't start the installed Gufo Manager from a Claude session (it would use the old
  copy). Try changes with GUFOMANAGER_TEST_ROOT; the user reinstalls from their own terminal:
  `powershell -ExecutionPolicy Bypass -File .\reinstall.ps1` (it closes and restarts Gufo Manager).
- **Testing note:** a test copy whose Gufo folder is a fake still shows the real 8080 server as
  the text server, with a working Stop button: never press it there.
- **The user's own job:** run "Check all installed models" at a quiet time.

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
  `installed.json`; don't duplicate what Gufo reports. When Gufo adds something the app works
  around (API key support, a status endpoint), drop the workaround and use Gufo's.
- One release at a time, then real use: use each release for a few days and collect the rough
  spots as one batch before starting the next (especially before Releases 2 and 3).
- Keep it quiet: notify only for crashes, finished updates and failures.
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
- Design pass (5 Dec 2026): dark header with state, model and "URL · context" plus Copy;
  left navigation with icons; one soft accent (#4A78D8); status colours only beside labels
  (Running / Loading / Stopped / Crashed); Fluent light and dark themes (set
  GUFOMANAGER_THEME=Light or Dark to check one); window opens fitted to the screen and
  remembers its place. Server: Start/Stop toggle plus Restart, settings saved as you edit
  with "Changes apply on restart" and Apply, friendly model names, context presets; the log
  hides status checks, wraps, colours WARN/ERROR and filters All / Requests / Warnings and
  errors. Models: installed tag, actions enabled only when something fitting is ticked,
  output only once a task runs. Updates: one status card, release notes as the main area,
  "What happened" only from an update until the next check. Connect apps: value rows with
  Copy, an expander per app. Settings: labels above fields, a line under each folder.
- Checked in the app (5 Dec 2026): Stopped, Loading, Crashed (gufo ended from outside),
  "Changes apply on restart" with Apply now (MTP off and back on), light theme on every page.
- Settings page: Gufo Manager's version and path; Reset to defaults (copy of the old settings
  first). Startup check that the settings and log folders can be written to. errors.log notes
  crashes and runs that never closed normally. Pages are visible to UI Automation (Narrator).
- Optional model parts (catalog components with install "optional", e.g. Qwen4's separate MTP
  file): listed per model on the Models page with Add (installed models) or a tick box (new
  downloads), installed with `gufo model install ID --component ROLE`. The Server page says which
  MTP source is used and offers the separate file. Measured 5 Dec 2026 on Qwen4 35B-A3B: same
  speed (about 97 tokens/s, 65% of draft tokens accepted) with either source; the separate file
  uses about 300 MB more GPU memory.
- Download checks: every download, added part, repair or per-model update is followed by
  `gufo model verify ID`; the result shows on the row (kept in `checks.json`), with
  "Download again" for damaged or missing files and a warning before starting a server on a
  model whose last check failed. Multi-file models (entry ".") count their folder as present.
- Recommended setup: the Server page says which MTP source is used and offers a tick box to use
  the main weights' MTP part instead of the separate file.
- Model updates: a model whose installed files differ from what its extension pins now shows
  "Update" (`gufo model update ID`, asking to stop a server that uses it).
- Measure speed on the Server page: fixed prompt, warm-up plus 3 runs, median tokens/s and draft
  acceptance, saved to `speed-history.jsonl` with the Gufo version, MTP source, context and sessions.
- Regular checks: "Check all" on the Models page; a check of every installed model once a month
  when the app has been open 10 minutes and nothing else is running; "Check the model's files"
  offered after a server crash.
- Draft models beyond MTP: the speed-up option uses the model's draft part from its install
  record, so Qwen3.8 27B runs with `--speculative dflash2 --dflash-model <its DFlash2 file>` (it
  ran without a draft model before); DSpark works the same way. A listed draft part that isn't
  downloaded is offered on the Server page. Measured 5 Dec 2026 (Gufo 0.40.0, started from the
  app, 128k context, 2 sessions, same prompt as the Qwen4 test): 13.2 tokens/s with DFlash2
  (43% of draft tokens accepted) against 7.2 tokens/s without, about 1.8x; DFlash2 uses about
  4.7 GB more GPU memory (63.1 vs 58.4 GB).
- Server page options, off by default: "Stop it if it hangs" (`--stall-timeout-ms`, at least
  60 s; moved up from Release 2) and "Keep the prompt cache on disk" (`--cache-disk`, default
  folder "cache" beside the models folder, `--cache-disk-bytes`, 8 GB). The same option typed
  under Extra options wins.
- Gufo's recommended setup by default: a new server passes only port, kind and model, so Gufo's
  own defaults apply (context = the model's own, sessions, sampling, queue, cache). The speed-up
  defaults to on only when the catalog downloads the draft part by default (DFlash2 for Qwen3.8
  27B); with no option Gufo itself runs with speculative=off. The separate MTP file: downloading
  it is opt-in (Gufo's catalog: mtp install "optional"); not using it once installed is our own
  choice from a measurement on this machine (96.3 vs 97.2 tokens/s, about 300 MB more GPU
  memory), not Gufo's recommendation. MTP on for Qwen4 is the user's own change (Gufo: off).
  Settings changed from Gufo's defaults show "changed · reset", the page lists them with
  "Reset to Gufo defaults" and shows what the running server loaded with (from load_completed),
  and Settings → Reset to defaults resets the servers' Gufo options too. Gufo 0.40.0 with no
  options (5 Dec 2026): Qwen4 35B-A3B 1M context, 1 session, 54.2 GB GPU; Qwen3.8 27B 256k
  context, 1 session, 55.8 GB GPU. The user's 128k context, 2 sessions and MTP on are kept as changes.
- Server page layout: a pinned strip (state, Start/Stop, Restart, Apply now) that stays put while
  the settings scroll; settings in Model, Performance and Reliability sections (Reliability starts
  collapsed, with a one-line summary in its header); a plain-language hint under each technical
  option, with the exact Gufo flag only in tooltips. The header shows GPU memory in use from
  Gufo's log ("GPU 38.8 / 115.7 GB") while a server runs.
- Touch targets: buttons, drop-downs and text boxes at least 40 px tall, larger sidebar items
  (set in App.xaml.cs on top of the Fluent styles; check boxes keep the Fluent 32 px, their label
  is part of the target).
- Cut-off check (5 Dec 2026): every page at the smallest window (820×560) and at 125% scale
  (test aid: GUFOMANAGER_UI_SCALE=1.25 scales the whole window, a stricter test than Windows'
  text size). Fixed: Models toolbar and table columns (the table scrolls sideways when narrow),
  Settings repository hint, Updates page (scrolls below 560 so the release notes keep room).
  Measure speed confirmed end to end in the app: Qwen4 MTP from the main weights 100.3 tokens/s,
  65% of draft tokens accepted.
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

Done 5 Dec 2026 (see CHANGELOG.md). Notes: VS Code and Hermes are set up in a dialog, so their
Copy buttons copy the values in the order the dialog asks; Continue gets a config.yaml model
entry; other tools get OPENAI_BASE_URL / OPENAI_API_KEY / OPENAI_MODEL lines. Diagnostics replace
the user's profile folder, user name and token-like values. Import matches servers by id and keeps
the objects in use. Disk use counts each model folder once (blobs are the same files, hardlinked).
The update space check needs the unpacked size beside the Gufo folder (the current folder's size
or three times the ZIP) plus 1 GB, and the download on the cache drive. The tray dot is drawn with
WPF (System.Drawing can't read gufo.ico's PNG-compressed sizes).

### Release 1b: Installing and notifications (v0.9)

Added 6 Dec 2026 at the user's request (items 1 and 2 of their list). Design chosen by the user on 6 Dec.

- [x] A setup program: an Inno Setup wizard (`installer/GufoManager.iss`, built by the Release workflow),
  per user, no admin prompt, into `%LOCALAPPDATA%\Programs\GufoManager` (where reinstall.ps1 and the ZIP
  put it, so those copies upgrade in place). Start menu entry, optional desktop shortcut, Installed apps
  entry. Upgrades close the app with `--quit` (which waits until it's closed); settings are kept. CI
  installs, upgrades and uninstalls it on the runner. Still not code-signed (SmartScreen warns).
  Not done: winget (needs a public repo).
- [x] A notification setting: one switch; with it off, problems still show unless "Including problems"
  is unticked too.
- [x] Uninstall clean-up (item 4): asks, unticked by default, whether to remove Gufo Manager's own data;
  never the models, GGUF files, the Hugging Face cache, Gufo or its backups. A silent uninstall keeps it.

### GUI clean-up (0.9.x)

Asked for by the user on 6 Dec 2026 ("the interface looks a little cluttered"), from mockups they approved.
One step per patch release (0.9.1, 0.9.2, ...), not one v0.10.

- [x] 0.9.1: seven sidebar pages instead of five: Server, Models, Connect apps, Usage (new: "Use by app"
  moved from Connect apps), Updates, Settings (options only), Help (new: Check this PC, Copy diagnostics,
  setup summary, export / import, terminal environment, About). The profile row stays as one row of buttons
  (a dropdown would add a click).
- [x] 0.9.2: Models in two views, "Installed" and "Get models", with buttons on each row instead of tick
  boxes and a bar of "... checked" buttons; output only while a task runs.
- [x] 0.9.3: Connect apps lists the apps connected now (server, since when, requests today) and the ones seen
  earlier today; the setup guides say which apps are connected.

### Before sharing (planned 7 Dec 2026, one release each, in this order)

Checked against the code first. Already done, so not planned again: Gufo Manager's own crash log
(errors.log in %LOCALAPPDATA%\GufoManager gets unhandled exceptions and runs that didn't close normally, and
"Copy diagnostics" includes its last lines, redacted like the rest); following Windows' dark or light mode
(ThemeMode="System").

- **0.15.0: a safety net for upgrades.** (done: see v0.15.0 above)
  - Settings backup: on the first start of a new version, copy settings.json, servers-seen.json and usage.json
    into `%LOCALAPPDATA%\GufoManager\backups\<old version>-<date>\` before anything is rewritten. Keep the last 5.
    Settings > "Restore a backup..." lists them (version, date, what it holds) and restores one after asking,
    saving the current settings first.
  - Settings migration tests: settings.json fixtures in the formats of v0.2, v0.6, v0.9 and v0.13. Each loads
    with nothing lost: folders, servers (with the Qwen4 overrides: MTP on, 128k, 2 sessions), task profiles,
    window and usage.
- **0.16.0: theme and accessibility.** (done: see v0.16.0 above)
  - High contrast: the hard-coded colours (dark header, accent, status dots, chart bars) give way to the system's
    high-contrast colours when Windows' contrast theme is on, and status is never shown by colour alone.
  - Keyboard: every control reachable with Tab and arrow keys in a sensible order, a visible focus outline
    everywhere (the ⓘ, "changed · reset", list rows, expanders), Esc closes dialogs and menus.
  - Screen readers: names on every control, the ⓘ buttons included (they have them since 0.14.0), plus a test
    that fails when a button without text has no AutomationProperties.Name. Checked with Narrator.
- **Pre-public hardening (repo files only, one PR, no app release; must be merged before the repo goes public).**
  A read-only scan of the files and all commits found no email, Windows user name, PC name or real tokens; the
  history stays as it is (the user's choice).
  - ROADMAP.md becomes features only (planned and done, no machine details or session notes). The working notes
    ("Resume here", per-machine test notes) move out of the repo to a local notes file the user keeps. README
    and CHANGELOG checked for the same.
  - SECURITY.md: report privately through GitHub's "Report a vulnerability"; in scope: the MCP endpoint, the
    installer, self-update, and the configs Gufo Manager writes for other apps.
  - GitHub Actions pinned to full commit hashes (version in a comment) in ci.yml and release.yml, including
    softprops/action-gh-release; permissions kept as tight as now or tighter.
  - .github/dependabot.yml: github-actions and nuget, weekly.
  - Go-public checklist for the user, after the visibility change: branch protection on main (require CI, block
    force-push); secret scanning, push protection, private vulnerability reporting and CodeQL turned on.
- **0.17.0: self-update for Gufo Manager.** At start (at most once a day) check GitHub Releases for a newer
  version; offer "Download and install": download setup.exe and its .sha256, check the sum, then run it (it
  upgrades in place; the 0.15.0 backup is taken first). Never installs without asking. Setting: "Check for
  Gufo Manager updates" (on by default). It needs the repo to be public (the user
  agreed on 7 Dec 2026); the user changes the visibility themselves (Settings > General > Danger Zone > Change
  visibility) after a pre-flight check: history scan clean, README says "unofficial, community-made", LICENSE
  present, no secrets in the Actions settings. If a check fails (offline, rate limit), it stays quiet.
- **0.18.0: documentation and the Gufo compatibility routine.**
  - docs/guide.md, linked from the README: servers, task profiles, Models, Connect apps, MCP and updates, with
    screenshots from the demo test copy (no personal paths).
  - docs/gufo-compatibility.md: the steps for each new Gufo release (record its output as fixtures, run the
    contract tests, update "Tested with" in the README), and `tools/record-gufo-fixtures.ps1`, which records
    the fixtures read-only (--version, help texts, `gufo model list --json`, no server started).
  - README: "Tested with Gufo 0.39–0.40".

### Sharing with the Gufo maintainers (after Release 1 and a few days of use)

Gufo is MIT-licensed. Gufo Manager stays a separate community tool, not part of Gufo's code.

Before sharing
- Must:
  - LICENSE (MIT, to match Gufo); there is none yet.
  - README with what it does, screenshots, install steps and requirements (Windows, Gufo
    installed, Strix Halo / gfx1151).
  - Say "unofficial, community-made" at the top of the README and in the About line, and ask
    the maintainers whether the name "Gufo Manager" is OK; rename if they prefer.
  - Make the repo public, or a fresh public copy if the history should stay private.
- Should:
  - ~~Remove machine-specific defaults (C:\Gufo, C:\llm\...)~~ Done 5 Dec 2026. A new install
    (no settings.json) finds gufo.exe on PATH, in %LOCALAPPDATA%\Programs\Gufo or C:\Gufo; puts
    models and the Hugging Face cache where Gufo itself keeps them (GUFO_MODELS_DIR / HF_HOME,
    else %LOCALAPPDATA%\gufo\models, checked with Gufo 0.40, and %USERPROFILE%\.cache\huggingface);
    and puts logs, hand-downloaded GGUFs and the prompt cache under %LOCALAPPDATA%\GufoManager.
    An existing settings.json keeps its folders (a missing prompt cache folder still means "cache"
    beside the models folder). The app only offers to set GUFO_MODELS_DIR / HF_HOME when the
    folder in Settings differs from the one Gufo uses, and says what that changes. Without
    gufo.exe a first-run window offers to install Gufo into a folder the user picks or to find
    gufo.exe (or, if Gufo was moved to a usual place, to use that one). `gufo diagnose` runs once
    per Gufo version; on a PC it calls unsupported, servers don't start and a banner says why
    (only a clear "unsupported" verdict counts). GUFOMANAGER_TEST_ROOT=folder runs the app with
    settings and %LOCALAPPDATA% defaults in that folder, for trying a fresh install. Context and
    sessions follow Gufo's defaults (since 5 Dec 2026); 128k / 2 sessions are this machine's own
    changes.
  - Publish a build as a GitHub Release; note the SmartScreen "unknown publisher" warning (no
    code signing).
  - CI: a GitHub Action that builds and runs the tests on every push.
- Nice to have:
  - The Gufo versions it was tested with (0.39–0.40).
  - A bug-report issue template asking for the "Copy diagnostics" output.

- Code signing (the user's decision; nothing is signed and no account is made until they choose). Without it,
  SmartScreen warns "unknown publisher" until downloads build a reputation. Options, rough prices (check before
  buying):
  - Azure Trusted Signing (Artifact Signing): about 10 USD a month (Basic), identity checked by Microsoft;
    signs in the GitHub release workflow. Open to individuals only in some countries.
  - SignPath Foundation: free for open-source projects that qualify (public repo, OSI licence such as MIT);
    signs in CI with the foundation's certificate.
  - An OV code-signing certificate from a commercial CA: roughly 200–400 USD a year, key on a hardware token or
    cloud HSM. EV costs more and no longer skips the SmartScreen warning by itself.

How to offer it
1. A Discussion or issue on gufo-org/gufo ("Show and tell: a Windows manager app for Gufo")
   with screenshots and a link. The user posts it themselves.
2. Ask to be listed under community tools in their README or docs.
3. Moving it into their organisation, or making it official, only if the maintainers ask.

### Release 2: Several servers (needed by most of what follows)

- Server tab becomes a server list (text, ASR, TTS, embeddings, rerank, image), each
  with its own settings, log, Start/Stop and auto-start; default ports by kind, no clashes.
- Log viewer that understands Gufo's `key=value` lines (errors / requests / loads).
- [x] Health probe (v0.3: "answering" on each running server's card; `--stall-timeout-ms` done earlier).
- [x] Wait for in-progress requests before a restart (v0.3, text server; Stop says what it cuts off).
- [x] Add a server from the app with a free port by kind (v0.3).
- [x] Port clashes with other apps (added 6 Dec, item 3; done in v0.5): when a port is held by
  something other than a Gufo server (LM Studio, Ollama...), name the process. Today Start only says
  "Another program is already using port N", and Add a server skips busy ports without saying why.
  Warn both when adding and when starting. The TCP table (`TcpTable`) already has the listener's pid.

Done when: the installed voice, search and image servers run beside Qwen4 with correct status.

### Release 3: Task profiles and memory planner

- [x] (v0.6) Task profiles (Coding, Writing, Voice, Art): one click stops and starts servers, with a
  preview ("will stop: text server, 1 request in progress").
- [x] (v0.5: bar, warning before a start, remembered measurements; host RAM not yet) GPU memory planner: used / about to be used / free bar from `state_capacity` and
  `gpu_device_used_mib`; warn before overcommitting and suggest what to stop. Include host RAM:
  `gufo diagnose` showed about 9 GB free with Qwen4 loaded, and Gufo's RAM cache takes half
  of free RAM by default (`--cache-ram-bytes`).
- [x] Model fit hints (added 6 Dec, item 6; done in v0.5): before a download or a start,
  say whether the model fits in GPU memory beside what's already running.
- Battery awareness (lighter profile on battery); [x] keep the PC awake while serving (v0.5, a Settings choice)
  (`SetThreadExecutionState`); global hotkey.

Done when: Coding -> Art -> Coding switches without running out of memory, and the planner
matches Gufo's figures.

### Release 4: Safer updates (independent of 2 and 3; any time after 1)

- [x] Release notes checked against the servers' options (flag BREAKING items). (v0.7)
- [x] After an update, validate each server's options against the new `--help`. (v0.7)
- [x] Version pinning, scheduled updates ("tonight", "when idle"). (v0.7) A self-update check for
  Gufo Manager: once its releases are public.
- End-to-end updater test in the app: install 0.39.0 in a scratch folder, update to
  0.40.0, roll back. (The Core update code already passed this in a scratch copy on
  5 Dec 2026, 0.40.0 -> 0.39.0 -> rollback; the user's own test through the app is deferred
  to here.)

### Release 5: Measuring and trying

- [x] Benchmark history: a chart of the saved speed measurements per model, labelled by Gufo version,
  speed-up, context and sessions, and power (plugged in or on battery, Windows' power mode; saved from v0.8 on).
  (v0.8; `gufo bench` could be added as a second source.)
- [x] Quick test chat for a running text server (v0.8, on the Server page's "Speed and chat").
  Servers started elsewhere: not yet.
- [x] Requests and tokens per client (added 6 Dec, item 7; v0.8): counted per program from the logs of the
  servers Gufo Manager runs; each finished request goes to the program connected while it ran ("Shared" when
  two or more were, "Not seen" when it came and went between two checks). Shown on Connect apps.
- Dropped (the user's choice, 6 Dec): the single-port proxy. Per-client counts match connections instead, so
  apps keep their own URLs and nothing breaks when Gufo Manager isn't running.
- [x] First-run summary screen (v0.8): after the first start here, and from Settings, "Setup summary...".

### Server discovery list, read-only (v0.10.0)

Asked for by the user on 6 Dec 2026, for agent work. Agent harnesses (Hermes, VS Code tools, Continue) see
what's available and choose the model themselves: Gufo Manager never routes requests or picks a model for
them. That stays the harness's job, in line with Gufo's principles (one best model per use case, quality
before speed, small footprint). Replaces the dropped single-port proxy idea.

- [x] v0.10.0: servers.json beside settings.json (a file for now; the MCP server comes later), with a format
  number and: each server Gufo Manager knows about; its kind (text, speech, embeddings...); its base URL
  and model name; whether it's running; which servers are outside ones; the active task profile.
- Never include tokens or keys in it.
- Written when something in it changes (checked every 2 s) and on exit, with "managerRunning": false then.
  Connect apps, "All your servers, for agent tools", copies its path.
- Versions after the GUI clean-up (the user's choice, 6 Dec): 0.10.0 discovery list, 0.11.0 quality wording,
  0.12.0 per-harness setup, 0.13.0 MCP server.

### Quality wording, from Gufo's principles (v0.11.0)

Asked for by the user on 6 Dec 2026. Gufo's principle "quality before speed": every model it ships has a
quality report comparing it with an independent reference. Gufo Manager says where that check doesn't
reach, and keeps its own measurements apart from Gufo's recommendations.

- [x] A GGUF file picked by hand (Server settings, Model) and options typed in "Extra options" say "not
  checked by Gufo's quality reports".
- [x] The separate MTP file being off by default is labelled as a speed measurement on this machine, not a
  Gufo recommendation.
- [x] Each model links to Gufo's quality report (Models page, both views; Server settings under Model).
  Checked on 6 Dec 2026: Gufo publishes docs/internal/models/<model>/QUALITY.md for all 13 of its model
  folders (linked from each model page). Links are keyed by the built-in extension; a community extension
  or an unknown one gets no link.

### MCP server and per-harness setup (plan after the discovery list; ask the user before building)

The user's choice on 6 Dec 2026: this "middle path" instead of building their own agent harness.

- [x] v0.13.0: an MCP server for Gufo Manager, so harnesses that support MCP (Hermes, Claude Code and others) know
  about Gufo without a custom harness.
  - Tools: list servers (the same data as the discovery list), show memory use, list task profiles; then
    start or stop a server and switch profile.
  - Read-only by default. The control tools only when the user turns them on in Settings, and they always
    respect the rules for outside servers and requests in progress.
  - Local only, never tokens or keys. Built after the discovery list, sharing its data.
  - The user's answers (6 Dec): both stdio and local HTTP; control tools: start or stop a server and
    switch profile; set-up both by a "Copy MCP settings for..." snippet and by Gufo Manager writing a
    harness's config (with the user's OK each time).
  - Built in v0.13.0: streamable HTTP (plain JSON answers, no sessions) on 127.0.0.1:41180/mcp with Host and
    Origin checks, on by default (the user's choice); "GufoManager.exe --mcp" for stdio, falling back to
    servers.json when the app isn't running; snippets for Claude Code, VS Code (Copilot
    ~/.copilot/mcp-config.json), Hermes (mcp_servers) and Continue (.continue/mcpServers); writing only
    for VS Code (JSON merge) and Hermes (only when it has no mcp_servers yet), each after asking and with a
    backup. Continue's global folder isn't documented, so it gets a snippet only.
- [x] v0.12.0, per-harness setup: "Copy for Hermes, all roles" and "Copy for Continue, all roles" on Connect apps,
  from the servers running now or a task profile. Checked against their docs on 6 Dec 2026:
  - Hermes (~/.hermes/config.yaml): main model (model: provider custom, base_url, default); side tasks
    (auxiliary.compression, title_generation, session_search) each take base_url, api_key and model; stt
    with provider openai and STT_OPENAI_BASE_URL (Gufo's ASR answers /v1/audio/transcriptions). No
    embeddings or reranker setting, so those are left out. The user's choice (6 Dec): side tasks on the
    second text server, subagents (delegation) stay on the main model.
  - Continue (config.yaml): models with roles; chat, edit, apply on the text servers; embed with provider
    openai (apiBase + "embeddings"); rerank with provider cohere at http://127.0.0.1:PORT/v2/ (Continue posts
    to apiBase + "rerank" and sorts by index; Gufo's reranker answers Cohere's /v2/rerank).
  - VS Code's Custom Endpoint takes one model: no role mapping, so it keeps the single-model values.
  - Not done: Hermes text to speech (not checked which voice names Gufo's TTS accepts), Continue autocomplete.

### Not planned now

- Home automation (MQTT, `/status`).
- Network exposure with an API key, unless Gufo adds key support.
- A custom Gufo-aware agent harness. Revisit only if Hermes keeps hitting limits the discovery list, the MCP
  server and per-harness setup can't fix (for example, controlling the prompt cache).
- Translations: English only, unless users ask.
- A Hugging Face sign-in indicator (checked 7 Dec 2026): Gufo downloads through Hugging Face and sends HF_TOKEN
  or the `hf auth login` token for gated models, but none of the 15 repositories in Gufo 0.40.0's catalog is
  gated, so the catalog needs no sign-in. Revisit if a catalog model becomes gated.
