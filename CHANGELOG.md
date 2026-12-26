# Changelog

## Not released: the redesign

- **Five pages**: Run, Connect, Work, Monitor and Models, with Privacy in Settings.
- **Groups** replace task profiles: sets of models that run together, on the Run page. A model can be in several.
  Your profiles become groups. **Going back to 0.67.1 or older loses groups made or changed since.**
- **Starter groups** replace the starter profiles: Chatting, Coding, Voice, Documents and Images, under New group on the
  Run page and at the first start. They use your models where they fit and suggest one to download where you have none;
  nothing is added or downloaded before you press Create, and Undo takes it back. Contexts are no longer set per use.
- A group whose models aren't all downloaded says so on its card, and switching to it asks first.
- **Starting on request**: each group says what happens when an app asks for a model that isn't running or doesn't
  fit: start it, ask you, make room or refuse. Requests wait in a queue.
- **Connections**: each device, app and agent has its own key, permission (use, start, or also edit groups) and
  models. The key every device shared keeps working, as Existing devices.
- **What agents may do is in one place**, Connect > Connections. The agent switches in Settings and under Other devices
  are now two rows there: **Programs without a connection** and **Existing devices**, each with its own permission.
  **Agent tools (MCP)** turns the tools off for everyone. Nobody may do more than before: a tick that had no effect
  is turned off, and Activity says so.
- **Work**: what your agents do, step by step, and **tasks**: a goal for Claude Code or Codex in a folder you
  approved. Trusted devices can start Claude Code once you allow it (off by default, over a VPN, one at a time).
- **Monitor**: live, requests, speed, usage, hardware and activity in one place.
- **Models**: one library of Gufo's and your own models, recommended settings with reasons, and Move to Gufo.
- **Privacy** lists what Gufo Manager keeps, each with Clear. What's asked and answered is never stored.

## 0.67.1

- **Loading a settings file** never changes which Gufo runs: the Gufo folder stays as this PC has it, even when the
  file's folder has a gufo.exe, and the Load window shows both, with **Change...** to pick another.
- **MCP from other devices**: paths written with forward slashes (D:/My Models/..., //nas/...) and folder names with
  an apostrophe are now left out whole too.

## 0.67.0

- **Music servers.** Gufo's YuE 2 music models have their own server type, "Music and sound" (`gufo serve
  audio-generation`, port 8088). Install `yue2-3b` on the Models page, then Add a server. Apps send requests to
  `/v1/audio/music`; Gufo calls this endpoint experimental. Needs Gufo 0.43.0 or later.

## 0.66.0

- **NemoChonk Nano starts.** Gufo Manager gave Gufo the main model file where its separate MTP file belongs, and Gufo
  refused to load it. It now uses the speed-up part Gufo downloads with each model, so models a later Gufo adds work the
  same way. Flash-Next had the same mistake. Qwen4 35B-A3B Q4 now uses Gufo's default, DFlash2, instead of MTP when that
  part is installed; tick "Use the separate MTP file" to keep MTP if you have that file.
- **Models that stream from the SSD** are read from Gufo's own help instead of a fixed list, so NemoChonk Nano (from Gufo
  0.45.0) and later ones get no "too big" note or memory warning. The download question says they stream, too.
- **A model that isn't on this PC** is said so before the start: a model not installed (Gufo 0.45.0 would start
  downloading it unseen) or a GGUF file that's gone.
- **Speed-up Off** is passed to Gufo, which from 0.45.0 turns a model's default speed-up on by itself.

## 0.65.4

- **Updating Gufo**: nothing can start a Gufo server while the update or a rollback swaps versions. Before, an app
  asking through the Gateway, an agent (MCP), a profile rule or a click could start one just then, and so could the
  next queued download, which could make the update fail. App requests and queued downloads now wait for the update;
  the others are told to try again.

## 0.65.3

- **Loading a settings file** never changes where Gufo updates come from or which programs your other engines run.
  Both stay as this PC has them, and the Load window says so. An engine this PC doesn't have is added without its
  program, for you to pick.
- **MCP from other devices**: every answer now leaves out this PC's file paths and user name, including benchmark
  results, start/stop/switch messages and errors. Folder names with spaces are removed whole.
- **Gateway, other devices**: routing errors no longer name your servers and profiles (Recent requests has the full
  reason), and one device's right key no longer clears another's wrong tries on the same IPv6 network.
- **Cancelling a Gufo update late** (after the switch) says that the previous Gufo is back and servers were restarted,
  instead of reporting a failed check. A cancelled first install leaves no unchecked Gufo behind.
- The local MCP endpoint refuses a wrong Host or Origin before reading the request, and Gufo Manager's own update
  takes its checksum only from GitHub.

## 0.65.2

- **Gufo 0.44.0**: NemoChonk Nano 95B-A7B (new in Gufo 0.44.0, reads images too) runs as a text server, instead of
  showing as a new type to pick a server for. Its quality report is linked, and so is YuE 2's.

## 0.65.1

- **Sort** the Installed and Get models lists by name, size or type (the suggested order stays the default); the
  choice is kept.
- **Benchmarks**: Copy the results (the table as shown, tab-separated) and Clear the speed history... (asks, with
  Undo; the old file is kept as .bak), in the "..." menu.
- **Ctrl+F** goes to the page's search box (Models, a server's log); **Ctrl+,** opens Settings.
- **Find models on this PC** counts the files as it goes and has **Cancel**.
- Screen readers: the "what it found" window names its list and OK button.

## 0.65.0

- **Gateway: devices and blocking.** Under Other devices, a Devices list shows each device that used the Gateway
  since Gufo Manager started (address, requests, last time; the 50 most recent). **Block** refuses its address whatever
  key it sends; Unblock undoes it. Saved (not in a saved settings file), and
  written to Activity. A device can come back with another address; a new key is the sure way to cut it off.
- **Clear** for the Gateway's Recent requests and for Connect apps' "Seen earlier today". Chat already has New chat.
- **Profile switches** show each step ("2 of 3: starting Voice") and have **Cancel**, which stops before the next
  step and says after how many. One notification for a switch, once the servers it started have loaded.
- **Uninstall**: Keep my data (and Esc) continues without removing anything of yours.
- **Notifications** when a speed measure, quality check, power mode measure, profile switch or a long model load
  (over 30 seconds) finishes, only while Gufo Manager isn't the window in front.
- **Cancel a download, delete its part**: it now deletes only the files that download added or wrote to (compared
  with what was there when it started), so another model's part you kept a moment before stays. If the download
  ended on its own before it could be stopped, it says nothing was deleted.

## 0.64.0

- **Quit asks first** while a download or another model task runs (it stops; a download carries on from there
  next time), and, with "Stop the servers when I quit" on, says how many servers run and offers
  **Quit, keep servers running**.
- **Cancel** for Measure speed (Benchmarks) and Measure this mode (Hardware); nothing is saved.
- **Loading time** on a server's card while its model loads, also when the Gateway starts it; Stop works meanwhile.
- **Try again** and **Open log** when servers don't start after a profile switch or Switch back; each retry is
  written to Activity.
- When Gufo Manager restarts itself (an update, Restore), a running download stops without asking and carries on
  next time.
- Quit waits up to 10 seconds for a cancelled download to stop. A gufo download that is stuck may keep running
  after that; it shows on the Models page as started elsewhere the next time, where Cancel stops it.

## 0.63.0

- **Cancel downloads.** On the Models page, Cancel beside the progress stops the running task. For a download
  you choose to keep what's downloaded, so downloading it again carries on from there, or delete it to free the
  space (it says how much). Only that download's files are deleted, before the next queued download starts;
  parts other models kept stay. It also stops a download started outside Gufo Manager, after checking it is still
  the same process. If the task finished while you were deciding, it says so and changes nothing.
- **Remove** takes a queued download off the queue before it starts.
- Each cancel and removal is written to Activity.

## 0.62.2

- **A server's "--host" counts every 127.x address as this PC**, so Extra options such as `--host 127.0.0.2`
  no longer look like opening it to the network.
- **Diagnostics hide your user name in forward-slash paths too**, now that they share one step with MCP answers.
- Clean-up: shared IP helpers, an old comment, and README, ROADMAP, guide and SECURITY brought up to 0.62.1.

## 0.62.1

- **Other devices see less of this PC.** Error text sent to them no longer shows your user name, even in paths
  with spaces, and the server list shows a model's file name instead of its full path.
- **Wrong keys from IPv6 devices** count per network (/64), so changing address doesn't get around the one-minute
  wait, and a flood of other addresses no longer frees a device that is waiting.
- **Activity says when an action may still have happened**: a start or stop the device hung up on after it began
  is listed as "cancelled ... it may have completed" instead of refused.

## 0.62.0

- **New profile...** (Server page, the "..." menu beside Stop all, and Ctrl+K) makes a task profile from the
  servers you have and new servers for models you have, your own models included, with a model and context per
  server. Nothing is downloaded. Creating it is written to Activity, with an Undo.
- **Starter profiles use the models you have.** A starter now takes your model of the same kind instead of a
  download (Q8 when it suggests Q4; for text, the largest of yours that fits), and opens the same window, filled
  in, so each model can be changed before the profile is created. Only models you have none of are downloaded.
- **Apps can start any of your servers.** Under "Start it when an app asks for it" on the Gateway page, **Which
  servers** can now be **Any of your servers** instead of the task profile's: apps such as a phone's chat app then
  list every server whose model is installed and start the one you pick (the memory check still applies).
- **Other devices can read the MCP tools.** On the Gateway page, under Other devices, **Let them read Gufo
  Manager's MCP tools** (off by default) gives an app on a phone or laptop that speaks MCP the reading tools
  (servers, models, GPU memory, profiles, errors, benchmarks) at the Gateway's address ending in `/mcp`, with the
  same networks and key. **Also let them start, stop and switch profiles** (off by default, asks first) adds the
  control tools, only while the key is required and MCP control is on in Settings; each action is written to
  Activity with the device's address, refused ones too. Each request appears in Recent requests. Requests from
  other devices are limited (1 MB, 20 messages, 3 starts or stops), and error excerpts leave out file paths.
- **Wrong keys are slowed down.** A device that sends a wrong Gateway key 5 times within a minute is refused for a
  minute.

## 0.61.0

- **Other devices can use your models through the Gateway.** On the Gateway page, **Other devices** lets PCs,
  laptops and phones on this PC's own networks, or on ranges you add (such as your VPN's: `100.64.0.0/10` for
  NetBird or Tailscale, a WireGuard subnet), use the models running here with one base URL. A key is asked for by
  default and is optional. Your servers themselves stay on this PC only; each request from another device is checked
  (address, key, no web pages), the key isn't passed on to the servers, and Recent requests shows the device's
  address. The Privacy check lists devices using the Gateway and says whether a key is asked for. Turning it on asks
  first; changes are written to Activity.
- With "Start it when an app asks for it" on, the Gateway's model list also names the task profile's stopped
  models (marked `"gufo_running": false`), so an app on another device can pick one and start it. A server whose
  model isn't installed isn't offered or started (the app is told why at once), and a server that stops while
  starting for an app is reported at once with Gufo's reason, in the answer and in Activity. A server other than
  the main text server is ready for the app once it answers with its model list, and requests go to it under the
  name it answers to (Gufo names models its own way, such as Qwen4-35B-A3B for qwen4-35b-a3b-q8).
- Checked by a security review before release: "This PC's network" trusts only networks Windows calls Private or
  Domain, up to /16 (a café's Wi-Fi or a company VPN's 10.0.0.0/8 is listed but not trusted unless you add it); a
  device that isn't allowed is cut off before anything is read, and other devices get 16 connections of their own;
  requests web pages send are refused (Origin and Sec-Fetch headers), and only this PC's own names are accepted as its address; a key asked
  for but missing refuses everyone until one is made; other devices get no error details; loading a settings file
  keeps this PC's networks and key setting; without IPv6, the Gateway listens on IPv4 only.

## 0.60.3

- Get models: the DeepSeek V4.1 Flash rows say just "Streams from the SSD", in grey beside the size, instead of a
  long yellow line that wrapped differently on each row; pointing at it explains (bigger than the GPU, the dense part
  stays in GPU memory, the experts come from the SSD, slower).
- Gufo 0.43.0's YuE2 music models show as "Music and sound" instead of "New type: yue2". Gufo Manager has no music
  server yet, so they have no server type, like LFM3.

## 0.60.2

- **DeepSeek V4.1 Flash no longer looks like it can't run.** Gufo runs it even though it's bigger than GPU memory:
  it keeps the dense part in memory and streams the experts from the SSD, more slowly. Get models now says that
  instead of only "Bigger than this GPU's 96 GB"; starting it no longer asks "Start anyway?" because of its 300+ GB
  of files (or because of what it took last time, which is simply the memory that was free then); agents can start
  it through MCP like other servers; its model updates are offered again; and the context calculator explains it
  instead of adding up the files.
- **Checked against Gufo 0.43.0**: its server options and catalog only add things (a disk-cache age limit, TP=2
  options for two PCs, steering vectors, YuE2 music, new DeepSeek V4.1 Flash models), so nothing changes for you.
  Its log and quality-check output are recorded once a server has run on it.
- The README is a short first read, with one line per feature linking to the guide; the details, the old version
  notes and where Gufo Manager keeps its files are in the guide, and building and testing in CONTRIBUTING.md.

## 0.60.1

- Gufo Manager's version is back in the sidebar, without taking room: point at the server row at the bottom of the
  sidebar and its tooltip ends with "Gufo Manager 0.60.1". It's still on Help, About too.

## 0.60.0

- **Bring your own model finds models in the Hugging Face cache**, where Unsloth Studio and `huggingface-cli`
  download to (the HF home in Settings, or `%USERPROFILE%\.cache\huggingface`). Their rows say which model they
  are, such as "Hugging Face: unsloth/DeepSeek-V4.1-Flash-1214-GGUF", instead of the snapshot folder's long path.
  Folders are searched six levels down instead of four, so a quant in its own folder inside a download is found.
- **Add a folder...** beside Add a file...: one more folder for Find models on this PC to look in, folders inside it
  included. It's kept in Settings and listed under the buttons; **Stop looking here** takes it off again (models
  already on your list stay, and no files are changed). Both are logged to Activity. A folder already searched
  isn't added twice. Also in Ctrl+K.
- The empty list's text no longer reads "No models yet" just below the models that were found.

## 0.59.5

- **Gufo updates work again when Gufo is in C:\Gufo.** Since 0.55.0 the check before an update wrote a test file in
  the folder above Gufo's. Windows lets people make folders in C:\ but not files, so the check refused with
  "can't write to C:\" although the update itself, which only makes and renames folders beside Gufo's, would have
  worked. The check now makes, renames and deletes a test folder instead: what the update does.

## 0.59.4

Security hardening from a review of the code and the repository; nothing you use changes.

- **Agent tools (MCP) and the Gateway serve at most 32 connections at once.** One more is told "busy, try again"
  (503) at once, so a program on this PC can't tie them up or use up memory by opening connections and leaving
  them open. Request size limits stay as they were (MCP 1 MB, Gateway 100 MB).
- **Update downloads check the file name first.** A Gufo or Gufo Manager release file is only saved if its name is
  a plain .zip or .exe name that stays in the download folder (no folders, no ".."). GitHub doesn't allow such
  names anyway; this makes sure.
- SECURITY.md says what other programs on this PC can reach (the Gateway, and the MCP read tools) and what they
  can't. New CONTRIBUTING.md and CODEOWNERS; a compiler warning now fails the build.
- The screenshots show a normal Gufo folder (C:\Gufo) instead of the test build's path.

## 0.59.3

Code clean-up after the redesign; nothing you use changes.

- Removed code the redesign left unused: the Simple/Advanced view switch (ViewMode), the old dark header's button
  style and its colours, an unused red button style, the old per-model speed chart (Benchmarks' Trend replaced it),
  Settings' Save command (settings save as you go), and a few properties nothing showed (OutsideSelected,
  StateText, QualityIdle, ConsoleBuffer.LastLine, BenchmarkComparison.ChangedQuestions, CmdLaunch.Unsafe).
- Older settings files still load: the old view setting is kept, so going back to 0.59.1 or earlier still knows it.
- The README, the guide and the roadmap are up to date for 0.59.x, with new screenshots.

## 0.59.2

- **Nicknames for models**: give any model, such as a fine-tune with a long GGUF file name, a short name (Nickname...
  in its ... menu on Models, or beside Model in a server's Settings). Server cards, the sidebar, Usage and
  notifications show it; Models shows the full name with the nickname beside it. It's kept in settings (and in the
  move-to-a-new-PC file), files aren't renamed, and apps and the API still use the name the server answers to. Each
  change is logged to Activity; an empty nickname shows the model's own name again.
- **Copy buttons say so**: for a moment each one reads "Copied" with a check mark. Before, a Copy that worked gave
  no sign, and when it couldn't copy, the reason showed at the very bottom of the page.
- **Copy works while the server is stopped**: Gufo Manager remembers the model name the server answered to the last
  time it ran (such as Qwen4-35B-A3B), and copies that. The Manual setup box shows it too.
- **No more false "settings no longer match"** for an app while its server is stopped. The check compared the app's
  model name with the install id (qwen4-35b-a3b-q8) instead of the name the server answers to.
- **The Gateway finds a stopped server by that name too**, so with "start servers apps ask for" on, an app asking for
  Qwen4-35B-A3B gets its server started.
- **Connect apps** says what it's for in one line, and the "All roles" choice sits in Continue and Hermes, the two
  apps that use it.
- **Sidebar foot**: the text server is one row shaped like the page items above it: a status dot, the model (or its
  nickname) and, under it, Running or Stopped. A click opens its page; a long name ends in "..." and shows whole in
  its tooltip. The copy button shows only while the server runs. Gufo Manager's version moved to Help, About.
- **Stop is red** on every server (Start keeps the accent colour). Stop all... stays plain: it asks first.
- **Server page**: the text server is the large card; the other servers are compact rows under it, one per line. A
  running server's card no longer repeats its address. Every card is titled by its type ("Text", "Embeddings") with
  the model on the line under it; long names end in "..." with the full name in a tooltip. Stop all... and the
  profile tools moved up beside the status line, so the cards start higher.
- **GPU memory bar**: when Windows reports less in use than the text server's own log says it took, the bar uses the
  log's figure (it could show 0.0 GB beside a card saying 31 GB).
- **Usage**: apps by their proper names (VS Code, Hermes), the Server column wide enough for its names, and the total
  names its period ("Last 7 days, in all"), so it isn't read against "Your week" (Monday to Sunday).
- **One view**: the Simple/Advanced switch is gone. Every option shows where it belongs, and the rarely changed ones
  stay folded (Folders, Updates, Other engines, GPU split, and now agent tools' port and token). The server's
  Sessions, Speed-up, Benchmarks and Test chat always show. ⓘ buttons on Settings stay beside their text.
- **A server's own page** has one title, its type and model ("Text · Qwen 27 Main"), with a small "All servers" link
  and its tabs under it. The server list's cards no longer have an accent border, and every card says "Running"
  (the once-a-minute check shows only when a server isn't answering).
- **Calmer red**: the compact server rows' Stop is red text and outline; the text server's card keeps the solid red.
- **Settings**: shorter labels ("Start with Windows", "Keep running when I close the window"), the detail behind ⓘ.
  Agent tools' "Port and token" is a plain link that shows them. On a server's settings, the group names (Model,
  Performance) are larger.
- **"Every option is at Gufo's default"** no longer sits beside what Gufo chose: with nothing changed and the server
  running, one line says "Running with Gufo's defaults: 128k context, ...".
- **Models**: the tab says "Installed (8)"; the line under it no longer repeats the banner; optional parts such as a
  separate MTP file are added from the row's ... menu (Add an optional part).
- **Theme**: Settings, General has a Theme choice: Same as Windows (as before), Light or Dark. It applies at once.
- **Mica Alt**: the window takes Windows 11's Mica Alt material (a stronger tint of the wallpaper than Mica), with the
  pages on a layer, as in Windows' own Settings. Windows 10, and Windows 11 with transparency effects off, keep a
  solid background.
- **Connect apps**: servers.json moved under Manual setup: it's a file, not an app.
- **Wording**: grammar fixes across the app ("was on on the other PC" and a few comma splices), and a crash
  hint now names the real "Restart if it stops" box.

## 0.59.1

Finishing touches to the new look.

- **Connect apps**: a tile for each app. Pick one for its steps and its one main button: Connect where Gufo Manager can
  set the app up for you (with a preview, a backup and Undo), otherwise Copy. The app you picked is remembered, and
  a green dot marks an app that's connected now.
- **One type scale** on every page: page titles, section headings, body text and small print, nothing in between.
- Checked in dark mode and with several servers running: CI now also takes the page pictures that way.

## 0.59.0

A calmer, more refined look. Nothing was taken away: every button and setting is still there, some one click deeper.

- **Sidebar** in three quiet groups: Run (Server, Models), Connect (Connect apps, Gateway, Privacy) and Insights
  (Usage, Hardware). Updates, Settings and Help sit at the bottom. Privacy moved up, next to the Gateway.
- **Page titles**: every page opens with its name in large type.
- **The text server at a glance** moved from the strip across the top of every page to the foot of the sidebar,
  with its Copy button for the base URL. Pages get that room back.
- **Server page**: a list of your servers. A click on one opens its own page, with "All servers" to go back and its
  Settings, Log, Benchmarks and Test chat as tabs. "Save as a profile", "Starter profiles" and "Profile rules" share
  one "…" menu; Stop all shows only while something runs.
- **Tabs** are underlined text instead of a row of buttons. Solid blue now marks only a page's main action.
- **One status**: the bar along the bottom of the window is gone. It said the same as the server status at the foot
  of the sidebar, which shows its line (servers, GPU memory, Gufo's version) when pointed at.
- **A server's settings** come in three groups: Model, Performance and When it runs. A model with missing files says
  how much there is to download ("Needs 33.5 GB of downloads"), with the list behind ⓘ.
- **Quieter buttons**: Copy and "…" buttons have no frame until pointed at, and "…" is a proper icon.
- **Explanations** that took a paragraph keep one short line; the rest opens from the ⓘ beside it.
- **Models**: when several models need files, one banner says how much there is to download, with **Download all**
  (one question lists them first). Each row has a small "Not fully downloaded" tag instead of an orange line. Update
  all shows only when there are updates; Check all models' files and each model's quality report moved into the
  "…" menus.
- **Connect apps** starts with Set up an app. What's connected now and the manual details (base URL, model name,
  API key, now called Manual setup) follow.
- **Hardware**: Start, then the mode and Measure, one step at a time; the table shows once a mode is measured.
- **A server that needs you** puts a red "!" on Server in the sidebar, and the status there turns red.
- In the **Simple view**, Benchmarks and Test chat are under Advanced.
- Plainer part names: "Image input" and "speed-up model (DFlash2)".
- Roomier cards and page edges, and slightly larger section headings.

## 0.58.0

Three features in one release: the context calculator (0.56.0), the Privacy page (0.57.0) and the weekly summary.

- **Your week**, at the top of the Usage page: this week or last week in a few lines. Requests per app, reply speed
  against the week before, unexpected stops, updates, disk space, and models with no requests in 30 days. On Mondays,
  last week's summary is also a notification; untick "Tell me about last week on Mondays" to stop it. Everything comes
  from files already on this PC (usage, Activity, the models folder).
- Usage now also keeps how long replies took to generate, so the summary can show real speed. Gufo Manager's own
  updates are written to Activity, like Gufo's.

## 0.57.0

- **Privacy**, a new page in the sidebar.
  - **Only allow requests from this device**, on by default. Servers then listen only on this PC (127.0.0.1),
    whatever a server's address or extra options say. Gufo already listens on this PC only when no address is given,
    so servers that don't set one are unchanged. If a server already asked for a network address when you update,
    the switch starts off so it keeps working, and Activity says so. Turning it off asks first.
  - **The privacy check**, which only reads: the address each running server listens on, any other device connected
    now, Windows Firewall (on or off, and rules that let other devices reach Gufo), Gufo Manager's own addresses
    (the Gateway and agent tools are always on this PC only), and what Gufo Manager itself sends over the internet.
    A server open to the network gets a "Restart it on this PC only" button.

## 0.56.0

- **Context calculator**, under Context and Sessions on a text server's Settings page: how much GPU memory those
  settings need, as the model's part plus the cache for the context and sessions, and whether that fits under your
  GPU memory warning. "Compare contexts" opens a table of other contexts and session counts; a click on one sets it
  (it applies at the next restart). The model's part is what it used when it last ran here; the cache per token comes
  from the model file's header (22.5 KB per token per session for Qwen4 35B-A3B, which matches Gufo's own numbers on
  a Strix Halo). Before a model has run here, the estimate uses its file size and says it's rough.
- The question before a start that would pass your GPU memory warning now uses the same estimate, so it follows the
  server's context and sessions.

## 0.55.3

- The Text model's card no longer shows "Crashed" every time Gufo Manager opens. At start, Gufo Manager runs
  `gufo serve llm --help` to read Gufo's options. That command names no port, so it was taken for a server on the
  default port 8080, and when it ended a moment later the server on 8080 was reported as stopped by itself. Nothing
  had actually started or crashed.

## 0.55.2

- Updating Gufo Manager from the Updates page no longer depends on the old copy closing within 20 seconds. The setup
  now waits until the program file is free, up to a minute more. Before, a slower close made the silent update give
  up, and Gufo Manager wasn't running afterwards. If the file is still in use after that, the setup stops before
  changing anything and the running copy keeps running.

## 0.55.1

Fixes found while retaking the screenshots.

- Usage, "Used by" and Connect apps no longer count another running Gufo Manager (for example a test copy beside the
  installed one) as a program using your servers. It checks the same servers, so its checks showed as "GufoManager",
  and a request from an app that connected only briefly could be credited to it.
- Usage shows "Gufo Manager" and "GufoManager" as one row (earlier days included).
- Updates: on a short window the release notes kept only their heading, with "What changed for you" and nothing
  under it. The page now keeps room for them and scrolls instead.

## 0.55.0

One-click Connect.

- Connect apps: GitHub Copilot, OpenCode, Cline and OpenClaw get a **Connect** button next to Copy when they're
  installed. It shows the entry and the file first, keeps a copy of the file beside it, adds or replaces only
  Gufo's own entry (everything else stays exactly as it was; a change that would touch more is refused), records
  it in Activity and offers Undo, which puts the file back unless the app changed it since.
- Files with comments or an unexpected shape are left alone; the settings go to the clipboard instead.
- Apps' saved settings: a problem in one of those four apps' files has **Fix...**, which runs the same Connect
  with the text server.

Also in 0.55.0 (follow-ups and a safety review of 0.49 to 0.55):

- "Why is it slow?" names an AMD driver change since the model's last speed measurement, and gives the date of
  that measurement (one older than 30 days isn't listed as a reason). "Check again" shows read errors.
- Find duplicate models also lists the **same model in different versions** (quantizations), read from the GGUF
  header, for information only. One file reached two ways (a linked folder, a hard link) is never offered as a
  copy of itself, parts of a split model are offered only when every folder has the whole set, and files named in
  a server's Extra options count as in use.
- Stop reasons' "What this means" opens the guide of the release you have installed; the tooltip says it opens
  GitHub in your browser.
- Connect follows a linked settings file (dotfiles) instead of replacing the link, leaves the file alone if the
  app saved it while the question was open, shows Gufo's old entry it replaces, and refuses files with a key
  written twice. Activity says "Not undone" when Undo leaves a file the app changed since.
- Profile rules: right after Gufo Manager starts, a rule only suggests. After a rule switches on its own, a
  "Switch back..." stays by the profile buttons until dismissed, and its Undo never replaces one you're waiting on.
- Ctrl+Z in a text field stays with the field.

From the GUI review of 0.55.0:

- Connect and Fix never write a 0-token context: they use what the server reports, its setting, or the model
  file's trained context, and otherwise say why they can't. Apps' saved settings no longer compares with an
  unknown context.
- Connect is the row's main button, greyed out with the reason (start the text server first) instead of a message
  at the bottom of the page; Ctrl+K has "Connect <app>". The preview is an app window in your theme, with the entry
  in a monospace box, where it goes in the file, and the entry it replaces. A refused file asks before copying the
  settings to the clipboard, and Undo also removes the copy it made.
- One Fix per app in Apps' saved settings, and the wording mentions Fix.
- The Undo bar is announced to screen readers ("... Undo with Ctrl+Z"), and stays while the pointer or the keyboard
  is on it. Undo of a rule's switch is recorded only once the servers have switched back.
- A profile suggestion is quieter (hint style) and announced. Settings: "Ask before changes that can be undone"
  no longer splits "Show notifications" from its sub-option.
- "Why is it slow?" treats a server running elsewhere as running. A test copy's duplicate scan uses its own home
  folder, never the real LM Studio folder. A blind comparison where a server didn't answer isn't blind or counted.
- Screen readers read profile buttons, rules, slow-check reasons, findings and other servers by name.
- README: the 0.49 to 0.55 features.
- Add to Hermes updates an entry from an older Gufo Manager: when its address, MCP token or command differs, it
  shows the entry now and after (tokens hidden), changes only those settings (Hermes's "enabled" stays), keeps a
  copy and offers Undo. An entry that matches says Hermes is already connected, instead of "left it as it is".
- Add to also has Continue... (the mcpServers list in ~/.continue/config.yaml) and LM Studio... (mcp.json in LM
  Studio's folder, following its home pointer), with the same preview, update, copy and Undo; Ctrl+K has both.

From a review of how Gufo Manager runs on other Windows PCs:

- Starter profiles fit the PC: before any server has run, the GPU memory is estimated from Windows, and when it
  isn't known the smaller text model (and a 64k context for Coding) is suggested. Starter models missing from the
  installed Gufo are swapped for a similar one or left out, with a note.
- Folders with & ^ | < > or brackets (a user name like "R&D") no longer stop servers from starting.
- A Gufo update checks first that it can write beside Gufo's folder (not Program Files, not a drive's root).
- A settings file another program is holding gives default settings for that run and is never overwritten.
- Background checks record failures in errors.log instead of stopping silently.
- Daylight saving ending no longer pauses profile rules, scheduled updates and keep-awake for an hour.
- A port Windows reserves (Hyper-V, WSL, Docker) is named as such. Setup needs Windows 10 1607 or later.
- WPF's own DLLs ship beside GufoManager.exe instead of being unpacked to %TEMP% at each start, which some
  managed PCs block.
- settings.json moves to %LOCALAPPDATA%\GufoManager, since it holds this PC's folders and GPU: it's copied there
  once, and Activity says so. The old file in %APPDATA%\GufoManager is left as it was and no longer changed, so an
  older version still finds settings after a downgrade (without changes made since). servers.json stays there too.
- The Experimental (tested downloads) list is gone: its one model is in Gufo's catalog. A copy on disk keeps
  running and points at Gufo's build; once unused, Free up disk space offers its files.

## 0.54.0

Blind A/B test in Test chat.

- Tick **Blind** next to Compare. The two answers come back together as "Answer A" and "Answer B" in a random
  order, without who answered, tokens or time. Pick **A**, **B** or **About the same**: both answers then show who
  gave them and their numbers, and Test chat keeps a count ("Blind votes so far: ...") for this session.
- Sending another message before voting shows the names without counting a vote. Nothing is saved or sent anywhere.

## 0.53.0

Profile rules: by time or power.

- Server page, next to the profiles: **Rules...** (and Ctrl+K). A rule names a profile and when it fits: a time
  window (past midnight works, every day, weekdays or weekends), on battery, or plugged in.
- By default a rule only suggests: when it starts to apply, a line by the profile buttons says so, with
  **Switch...** (the usual preview and question) and **Not now**, and a notification says the same (no buttons in it).
  Each rule suggests once when it starts, not again while it still applies.
- Tick **Switch on its own** on a rule to let it switch without asking. It still won't if that would stop a server
  that's answering requests or being used, or push GPU memory past your warning; it suggests instead and says why.
  Every switch is written to Activity and offers Undo, which runs what ran before again.
- Untick a rule to keep it without using it. Saving the rules offers Undo too. Rules loaded from another PC's
  settings only suggest until you allow switching again here.

## 0.52.0

Stop reasons link to the guide.

- When a server stops by itself, its card now has a **What this means** link under the cause. It opens the
  matching section of the guide (on GitHub, in your browser): the port in use, an option Gufo didn't accept, a file
  Gufo doesn't run, a missing or damaged model, a driver reset, GPU memory, an internal error, a shutdown request,
  or no reason in the log. The address shows when you point at the link.
- The guide's Troubleshooting has a new "Why a server stopped" part with what each cause means and what to do.

## 0.51.0

Find duplicate models.

- Models page, "..." menu (and Ctrl+K): **Find duplicate models...** looks for the same model file in Gufo's models
  folder, the GGUF folder and LM Studio's models folder. Files count as the same when their size and three samples
  match; nothing is read in full until you remove one.
- The copy Gufo manages, any copy a server or one of your models uses, or (when none is) the first one found is
  kept and never listed. The extra copies are listed with their size, nothing ticked, in the usual clean-up window,
  and removing them asks the usual question.
- Before a copy is deleted it's compared in full with the kept one; if they differ, it isn't deleted. Removals are
  written to Activity with their paths. "Free up disk space..." lists duplicates too.

## 0.50.0

"Why is it slow?"

- On a text server's Benchmarks tab, in its card's "..." menu and in Ctrl+K. It reads, once, what Gufo Manager
  already watches: the GPU's heat and power, Windows' power state, other programs on the GPU, the server's GPU
  memory against the GPU's own, GPU memory past your warning, requests being answered at once, the context the last
  request filled, the speed-up, and whether the last speed measurement was slower because of heat or power.
- It lists the likely reasons, most likely first, each with what to do and a button to the page where it's done,
  plus what was checked (so "nothing stands out" is believable). It changes nothing.

## 0.49.0

Undo instead of questions, for changes that can be taken back exactly.

- Deleting a profile, changing a profile to run what runs now, putting a server's options back to Gufo's defaults,
  clearing usage, removing an engine and no longer managing a server now happen at once. A bar at the bottom says
  what changed, with **Undo** (or Ctrl+Z) for 15 seconds. Both the change and its undo are written to Activity.
- Deleting files (models, cleanup, a quality check), downloads, starts, stops, updates and anything that reaches
  other apps still ask first, as before.
- Settings, "Ask before changes that can be undone" brings the questions back. Ctrl+K: "Undo the last change".

## 0.48.0

"Is everything OK?" at the top of the Overview.

- One line: "All good: 2 servers running, 18.0 GB free, no updates." Available updates are named in it.
- Only when something needs you does it turn amber and list each thing with a button to where it's fixed: GPU
  memory past your warning, apps whose settings no longer match your servers, models that failed their file
  check, a nearly full models drive (under 10 GB).

## 0.47.0

Simple and Advanced views.

- Settings, new "View" switch at the top: Simple or Advanced. A new install starts in Simple; an existing one stays
  in Advanced, so nothing you use disappears.
- Simple hides the expert options: the server's Speed-up, Sessions and "Runs on" (NPU) tiles, its Advanced options
  (hang timeout, prompt cache, extra options), the log filters, and the samplers of your own models. They keep
  their settings and still apply; Advanced shows them again.
- In Simple, the server's settings end with one line saying what's in Advanced, with "Show all options".
- Ctrl+K: "Show all options (Advanced view)".

## 0.46.0

Gateway, stage 2: start on demand. Off until you tick it.

- Gateway page, new card "When a model isn't running": "Start it when an app asks for it, if it's in the task
  profile". Then a request for a stopped server of the task profile starts it, and the request waits.
  - Only servers of the task profile start: the active one, or the one you last switched to.
  - Before starting, the GPU memory warning is checked. If the start would pass it, the request waits for memory to
    free up instead. Nothing is stopped to make room, except the Gateway's own idle servers (below).
  - Streaming apps get a comment line every 5 s while the model loads, so they don't time out.
  - "Wait up to" (1, 2 or 5 minutes; default 2) is how long a request waits. After that it gets a clear error.
  - Two apps asking for the same stopped server share one start.
- "Stop it again" (default after 15 minutes unused): servers the Gateway started stop again once unused. Servers
  you started yourself are never stopped. A server with a request open isn't stopped.
- Every start and stop is in Activity, with the app that caused it ("Gateway: started Text model for Hermes").
- Aliases now also work when what runs matches no task profile: they use the profile you last switched to.

## 0.45.0

Gateway, stage 1: one address for all your Gufo servers. Optional and off until you turn it on.

- New **Gateway** side tab (after Connect apps). Off, it's one card with "Turn on". On, apps use
  `http://127.0.0.1:41100/v1` as their base URL and name a model. Gufo Manager passes each request to the Gufo
  server running that model, changing only the request's model name to the one that server answers to.
- **Never picks a model on its own:** only the model the app names, or an alias you set. An unknown or stopped
  model gets a clear error that lists what's available now. Nothing is started for the app (that's stage 2).
- **Aliases** per task profile (such as `code` or `fast`), edited on the Gateway page. They work while that profile
  is the active one, so switching profile changes where an alias goes. `GET /v1/models` lists the names that work
  now.
- Answers stream back as they come. When an app hangs up, the request to Gufo is cancelled too. Every answer
  says who gave it in an `X-Gufo-Served-By` header.
- Local only (127.0.0.1; requests from web pages are refused). Nothing that's asked or answered is stored. The
  page shows the last 30 requests (app, name asked, server, time), in memory only.
- Quitting while requests are being answered through the Gateway asks first.
- Port 41100, changeable on the page. Servers' own addresses keep working as before.

Review fixes (14 Dec):

- Changing the port asks first while requests are being answered, and is written to Activity.
- A server that stops mid-answer shows in Recent requests ("stopped while answering"), with the server's name; an
  app hanging up keeps the request's model and server in the record; an unexpected error answers 500 and is
  recorded instead of just closing the connection.
- Requests from web pages or to another Host are refused before their body is read. HEAD, 204 and 304 answers go
  out without a body. The Gateway's connections are released when it's turned off or moved.
- Page: with no server running, "Names apps can use now" says so, with "Go to servers". The address shows once,
  Port is a plain row (not a drop-down), Copy is named for screen readers, and no focus frame surrounds the page
  after Turn on.
- Not built yet, kept for later: the `gateway_status` MCP read tool and "Use the Gateway" settings on Connect apps.
- A loaded settings file never turns the Gateway on; the Load window says when the other PC had it on.
- README: the Gateway and the MCP token.

## 0.44.0

MCP token for the control tools.

- Settings, Agent tools: when "Let them start and stop servers and switch profiles" is turned on, a new
  "Only for apps with the token" box turns on with it. Gufo Manager then makes a random token and the control
  tools (start_server, stop_server, switch_profile) refuse requests without "Authorization: Bearer <token>".
  The reading tools stay open on 127.0.0.1.
- Connect apps, Agent tools: the settings it copies or writes for Claude Code, VS Code (Copilot), Hermes,
  LM Studio and Continue carry the token as a header. Apps that start Gufo Manager with --mcp need nothing:
  it reads the token itself. "Copy token" is beside the setting, for an app set up by hand.
- The token is never in a saved settings file (Help, Save to a file) or in diagnostics.
- If control was already on before this version, nothing changes until you tick the new box.

Review fixes (14 Dec):

- **Security:** when the token is required but missing (a hand-edited settings.json), control is refused instead
  of allowed, and Gufo Manager makes a new token at start and after loading settings.
- **Make a new token...** beside Copy token: replaces it, after saying that apps with the old one lose control.
- The agent-control question says that only apps with the token can control, and that apps set up earlier need
  setting up again.
- Turning agent control or its token on or off is written to Activity, in words.
- Guide: the token, and that it's stored in plain text in settings.json.

## 0.43.0

Power and heat (AMD GPUs; tuned for the ROG Flow Z13).

- New Hardware page (side bar, between Usage and Updates):
  - GPU now: temperature, power, clock and how busy it is, read every 2 seconds through AMD's ADLX library
    (installed with the AMD driver), plus Windows' power mode.
  - Power modes: measure the text server once in Silent, Performance and Turbo (switch the mode in Armoury
    Crate or with Fn+F5 first; Gufo Manager never changes it). The table shows speed, watts, temperature and
    speed per watt, and suggests the quietest mode within 10% of the fastest for while a server is busy.
- Heat watch, as an explanation only: Measure speed now records the GPU's hottest temperature and average power
  during the runs. When a result is clearly slower than the last one of the same setup, the line under it says
  why, if the numbers show it ("Speed fell 25% since 13 Dec: the GPU was at 96 °C (74 °C then)..."). No alerts,
  no notifications.

Review fixes (14 Dec):

- AMD's monitoring library is only called when it's ADLX 1.x, whose layout Gufo Manager knows; another version
  shows a note instead of readings (a wrong layout would close the app, which no error handler can catch). Its
  interfaces are released when the app closes, and an idle GPU shows "0% busy".
- Hardware: "Start the text server to measure", with a Start button, when Measure is greyed out. The first power
  mode is labelled as a guess, "Measured with" shows only after a measurement, and a result that can't be saved
  says so.
- Guide: "Hardware: power and heat".

## 0.42.0

Moving to a new PC.

- Help, Your settings: "Save to a file..." now also lists your Gufo models (and the optional parts you have,
  such as the MTP file). "Load from a file..." opens a window that shows what loading does on this PC first:
  - Folders the file names that aren't on this PC keep this PC's own; "Change..." picks another.
  - Your own models (Bring your own model) are looked for again by file name in the GGUF and models folders.
  - The other PC's models that aren't here are listed with their sizes, ticked (unless they don't all fit on
    the drive), and download one at a time after loading.
  - What's left by hand is listed: own models whose files aren't here, other engines whose program isn't here.
  - "What changes" (the list the old confirmation showed) is folded away with a count.
- The file now has parts. Your settings are always in it. "Which apps are connected" is optional and asked
  when saving (ticked by default): it lists the apps on this PC set up for Gufo and what they use, never paths or
  their files. Loading lists those apps under what's left by hand ("set it up on Connect apps"); no app's files
  are changed.
- A part this version doesn't know (from a newer Gufo Manager) is skipped with a note, so versions read each
  other's files.
- The old Export and Import buttons are these two, renamed; files saved by older versions still load.
- Checked against Gufo 0.42.0: nothing Gufo Manager reads changed. Notes from the check:
  - Gufo 0.42.0 refuses a chat request whose model name isn't the one it serves (for example "Qwen4-35B-A3B").
    Gufo Manager's own requests and the app setups on Connect apps already use that name; other apps set up by
    hand with the catalog id (qwen4-35b-a3b-q4) need the served name.
  - Qwen4's MTP works with or without `--mtp-model` pointing at the model's own file; Gufo Manager keeps passing
    it, so Gufo 0.40.0 and 0.41.0 still work.
  - New in Gufo, not used by Gufo Manager yet: experimental server kinds (audio generation, frame upscaling and
    interpolation, 3D objects) with no catalog models, LoRA adapters for text models (`--lora`), and a default
    step count for the image server (`--steps-default`).
  - `gufo eval` still looks for its questions under Program Files (x86); the quality check's fix still applies.

Review fixes (14 Dec):

- Load settings: models come first, and the button shows how much it downloads ("Load and download 77.7 GB").
- A loaded file never turns agent tools (MCP) or agent control on; the window says when the other PC had them on.
- Loading a file is written to Activity, with the backup's name.
- Screen readers hear the folder and model rows by name, with each model's size. The Load button is the main
  one, and the scrollbar no longer covers the Change... buttons.
- Guide: "Moving to a new PC".

## 0.41.1: second GUI review

- Screen readers: Ctrl+K lines read their title and kind (not the item's type name); each server card's Start, Stop
  and "More actions" say which server they belong to.
- Light theme: secondary text and the "Used by" badge are darker (4.5:1 or more on the tinted window), and the top
  and bottom bars take light colours instead of staying near-black.
- The **Settings** page saves as you change it, like a server's settings; the Save button is gone. A value that
  can't be saved (an empty folder, a bad port) says so beside "Reset to defaults...".
- The Models page's **Installed** count leaves out models whose files are missing ("Installed (0, 7 need files)"),
  "Missing:" sits on its own line, and **Add a server** says "files missing" instead of "no model installed".
- A stopped server's Settings page doesn't offer **Start** for a Gufo model that isn't downloaded: it says so, with
  **Download...**.
- **Benchmarks** says why Measure speed is greyed out while the server is stopped, with a Start button.
- **Other engines** says "No other engines yet" and labels the type list; "Add an engine..." is one wording.
- Less repetition: the text server's status line is hidden on the Server page (its card says the same), the GPU
  memory split's how-to and Linux note fold away, the Usage and GPU memory notes are one sentence, a card with no
  model says "no model chosen", and "Stop all..." is greyed out when nothing runs.
- Smaller fixes: "servers haven't run here yet" grammar; Help and Usage use the full width; placeholders in Ctrl+K
  and Test chat; New chat and Copy (model name) are greyed out with nothing to act on; Ctrl+K's close button is the
  normal one; clearer wording for problem notifications, "Fill 'All roles' with" and the Gufo options check.

## 0.41.0: bring your own model

- The Models page's **Experimental** view is now **Bring your own model**: GGUF models that aren't in Gufo's
  catalog (a fine-tune, another quant, a model you got for LM Studio), with what goes with each one.
- **Find models on this PC** looks through your GGUF folder (Settings) and LM Studio's models folder; **Add a
  file...** takes any GGUF on disk. Gufo Manager reads each file's header, not its name: architecture, layers,
  experts, quant, size, trained context, and whether it carries its own MTP block. Vision parts and DFlash2
  drafters are recognised and not listed as models.
- Each model keeps its **engine** (Gufo or one of your other engines), **speed-up** (off, the file's own MTP block,
  or a DFlash2 drafter), **vision part** and **sampler settings** (temperature, top K, top P, min P, repeat and
  presence penalty). Samplers are filled from the file's own recommendation when it has one.
- DFlash2 offers only drafters made for the model's shape (the same width), found in Gufo's models folder and your
  GGUF folder, so a fine-tune of Qwen4 35B-A3B can borrow Gufo's Qwen4 35B-A3B drafter. Browse... takes another
  one, with a warning when its shape differs.
- **Add a server** makes a stopped text server of its own on a spare port. The server uses the model's speed-up,
  vision part and samplers at every start (llama.cpp gets the samplers by its own names); a change on the model's
  card applies at the server's next start. Its Settings page says so.
- Your models and their servers are left out of Gufo bug reports (Copy diagnostics), like other engines.
- The tested downloads of the old Experimental view are a section below, shown while there's one to offer.
- Vision parts named "…-mmproj.gguf" (not only "mmproj-…") are recognised beside a model.
- Gufo runs Qwen3.8 GGUFs only with a chat template it knows, and fine-tunes often change it. Such a file is flagged
  in the list and on its card ("Gufo won't run this file... llama.cpp runs it"), is added on your first other engine
  when you have one, and a server that fails this way says why instead of "The model didn't load".

## 0.40.1: start a new server where you set it up

- A stopped server's Settings page has **Start** at the top. A new server opens on its Settings page, so it can be
  set up and started there, without going back to the Overview first; Start then returns to the Overview to show
  it loading.

## 0.40.0: GPU memory split advisor

- New in Settings, **GPU memory split**: how memory is shared between the GPU and Windows on a PC with unified
  memory (Strix Halo), read from Windows: "The GPU has 96.0 GB to itself and can borrow up to 15.8 GB more from
  Windows, which has 31.6 GB."
- Under it, advice from what the servers used when they last ran: whether the split suits them, a smaller GPU share
  that gives Windows more room when the servers need much less, or a larger one when they spill into Windows'
  share. It never suggests leaving Windows less than 16 GB.
- Gufo Manager never changes the split, and says where it's set (AMD Software, the BIOS, Armoury Crate). Also in
  Ctrl+K.
- Fix: a speech, voice or embedding server that was still loading showed "not answering" for a minute. It now
  reads "loading, not answering yet" and is checked again every 10 s until it answers.

## 0.39.0: other programs using the GPU

- The Server page names other programs using the GPU, under the memory bar: "Also using the GPU: llama-server
  100% · 67.7 GB". It lists programs busy on the GPU 5% of the time or more, or holding 1 GB or more of its memory;
  the servers themselves and Windows' desktop are left out.
- When one of them is busy (20% or more), it adds that the servers answer more slowly meanwhile: they all share the
  GPU's memory bandwidth.

## 0.38.0: AMD driver watch

- Every speed measurement now records the AMD driver (AMD Software's version and the driver's own). Benchmarks shows
  it, and comparing two runs on different drivers says "not like for like".
- When the driver changes, Activity says so. If the text server was measured on this Gufo with the old driver, it's
  measured again once it runs, and a clear slowdown (more than 15%) gets a notice with the old and new numbers.
  The setting is the existing "Check the text server's speed after a Gufo or AMD driver update".
- The check after a Gufo update no longer compares with a run on another driver, so a driver change isn't blamed on
  Gufo.

## 0.37.0: speech, voice and embedding servers on the NPU

- Speech, voice and embedding servers can run on the Ryzen AI NPU instead of the GPU: choose **Runs on: NPU** in the
  server's Settings (Gufo's --npu). GPU stays the default; it's the user's choice. Measured on a Strix Halo with a
  Qwen4 35B text server: on the NPU each job is slower (speech to text 8x real time instead of 10-21x, speech 0.8x
  instead of 1.1x, embeddings 159 notes/s instead of 336/s) and it takes 3-9 GB of Windows' memory instead of the
  GPU's, but speech to text beside the text server cut its speed from 26 to 14 tokens/s on the GPU and only to 21 on
  the NPU. Embeddings barely touch the text server either way.
- The switch shows only where the installed Gufo offers --npu for that model (Gufo 0.40.0 and later: Qwen3-ASR, Qwen3-TTS and
  EmbeddingGemma 2), and under it Gufo's own NPU check says whether the NPU is ready.
- New and existing servers run on the GPU until you choose the NPU. The card says
  "on the NPU", and "Changed from Gufo's defaults" lists it.

## 0.36.0: other engines

- Gufo Manager can now run models with other programs too: llama.cpp's llama-server, AMD's Lemonade Server, or
  any program with an OpenAI-style API (a custom command). Register one under Settings > **Other engines** by
  pointing to its .exe; Gufo Manager never downloads or installs an engine.
- Then **Add a server** on the Server page offers "On llama.cpp" (and each engine you registered), and every text
  server's Settings has an **Engine** choice at the top (Gufo or a registered engine, with "Add an engine...").
  Its model can be any GGUF file or model folder, or a Lemonade model name.
- Split GGUF models: picking any part uses the first one (the engine loads the rest), and the memory check counts
  every part. Picking a vision part (mmproj) uses the model beside it, and for llama.cpp can add it with --mmproj.
- These servers get Gufo's server card: Start/Stop, log, status check, crash restart with its limit, "why it
  stopped", stop when unused, Test chat, Connect apps and the GPU memory check. The card says "not a Gufo model".
- Gufo-only options (speed-up, sessions, hang timeout, prompt cache, quality check) are hidden for them, and
  their problems stay out of "Copy diagnostics" and Gufo's notifications.
- llama.cpp servers pass `--alias`, so apps see a short model name instead of the file's path. While one loads, the
  card says a large model can take a few minutes.
- When no Gufo server has reported the GPU's size yet, a registered llama.cpp engine is asked (`--list-devices`), so
  the GPU memory bar and the check before starting work on their own.

## 0.35.0: settings history and a known-good setup

- Settings changes now show in the Activity list (Help), in words: "Settings changed: Text model: context 64k →
  128k, sessions Gufo's default → 2". Saves a few seconds apart, such as typing a number, make one line.
- New on the Updates page, **Known-good setup**: when everything works as you want, press "Mark as known good". It
  keeps the settings (servers, options, profiles), the Gufo version and which model files are installed.
- "Return to known good..." shows what changed since, then puts it back. Gufo goes back to the marked version when
  that version is among the previous versions kept, and Gufo Manager restarts to put the settings back (the
  current ones are kept as a backup). Models can't be put back, since Gufo keeps only each model's current files,
  so the list names the ones that changed.
- Both are also in Ctrl+K.

## 0.34.2: easier to read and less crowded

- Buttons, selected tabs and badges in the accent colour use a darker blue, so their white text is easy to read
  (at least 4.5:1, Windows' minimum for text).
- The bar at the top is one line instead of two, so every page has more room.
- Test chat says "Start the text server to chat", with a Start button, while the server is stopped.
- Settings: the GPU memory and agent tools sections share the right column, and several lines are shorter and
  clearer ("Warn before starting a server would use more than 90% of GPU memory", "Turn on agent tools (MCP)
  for apps on this PC", "Wait 60 s, then start the auto-start servers").
- Updates: "Previous versions" follows the Gufo card when there are no release notes to show.
- Help: the terminal environment is one line with Fix and Details, instead of a block of paths.
- Server: the other servers' cards share the row's width.
- Wording: "context: model default", "About 17 minutes", "Same answer every run (greedy)", "hang timeout: off",
  a shorter Models summary ("1 update · 7 to download again · checked today 17:37"), "separate MTP file", "More
  actions" on the "..." menus, and a "Search the log" placeholder.

## 0.34.1: fixes from a code review

- The window no longer freezes while Gufo Manager reads Gufo's options or model list (right after a Gufo update,
  for example): on the window's thread it uses what it read last and reads again in the background.
- "Copy the questions file there..." no longer freezes the window while Windows' administrator prompt is open.
- The quality check finds Gufo's questions file in Program Files (x86) on the drive Windows is on, not always C:.
- The MCP endpoint answers a malformed request body with an error (400) instead of dropping the connection.
- A status update that keeps failing is now written to errors.log (once per kind of error), and a failure after a
  model download no longer stops the downloads still queued.
- Links only open web addresses, and a file or folder Windows can't open says so instead of failing silently.
- Usage counts, quality results, the activity list, Gufo's option list and settings backups are written the same
  safe way as settings.json, so a crash mid-write can't leave half a file.
- Servers aren't started when Gufo's folder or the log folder has a % or " in its path (cmd.exe would misread it);
  the card says why.
- Unused code removed.

## 0.34.0: do your apps still match?

- Connect apps has a new card, "Apps' saved settings". Gufo Manager reads the settings files of the apps it sets
  up (VS Code's custom models, GitHub Copilot, Continue, Hermes, OpenCode, Cline, OpenClaw, LM Studio) and checks
  each Gufo address in them: is there still a server on that port, does the app name the model it serves (Gufo
  refuses requests for any other model), was it told a context no larger than the server's, and do Gufo
  Manager's tools point at the MCP port in use. It only reads the files.
- It checks when Connect apps opens, on "Check again", a minute after start and every 30 minutes after that,
  and sends a notification when something stops matching (once per change; "Show notifications" and
  "Including problems" in Settings still turn it off).
- Clicking a notification now opens the page it's about: a server stopping opens the Server page, a model
  update the Models page, a Gufo update the Updates page, an app that stopped matching Connect apps.

## 0.33.0: more agent apps, more for agents to read

- Connect apps has rows for the GitHub Copilot app and Copilot CLI, OpenCode, Cline and OpenClaw, the top
  coding agents on the Harness Leaderboard. Copy gives the file each keeps its models in (Copilot's
  providers.json, opencode.json, Cline's models.json, OpenClaw's openclaw.json) with the server's real context
  and a reply limit, so the app compacts in time instead of guessing the model's size. Copilot needs no GitHub
  sign-in or plan for your own models; OpenClaw's entry turns on sending the model's reasoning back.
- Gufo Manager's MCP tools: LM Studio gets a Copy button (its mcp.json), for its own models to use the tools.
  "VS Code" is now "Copilot" there, since VS Code, the Copilot app and Copilot CLI share the same file.
- Four new read-only MCP tools: `recent_errors` (why each server stopped, in the same words as its card, and
  its last errors and warnings), `benchmark_results` (your latest speed and quality runs), `model_updates`
  (pending model updates and what they download) and `settings_advice` (context and sessions advice from the
  server's own log). They change nothing.

## 0.32.0: why a server stopped

- When a server stops by itself, its card now says why instead of "The end of the log says why", and what to
  try. Gufo Manager reads the end of its log for what Gufo 0.41.0 writes when the GPU runs out of memory, the
  graphics driver resets the GPU, the model isn't installed or its files can't be read, another program holds
  the port, an option isn't accepted, or Gufo stops with an internal error. Anything else shows Gufo's last error
  line; a log with nothing in it says so. Point at the text to see the log line it was read from.
- "Check the model's files" is offered only when damaged files could be the cause.
- The notification and the Activity list say the same, for the servers on the Server page and those started
  elsewhere that Gufo Manager manages. Only the last run's lines count, so an older error isn't blamed.
- A server that exits at once when started (a misspelled option, a model that isn't installed) used to go back
  to "Stopped" without a word; it now shows as crashed, with the reason.

## 0.31.3: model updates check for disk space first

- **Update...** on a model and **Update all** now check that the models drive has room for the download
  (plus 1 GB to spare) before they start. A model update can be large (Qwen4's is up to 39.4 GB); before, it would
  fail partway through on a full drive. Downloads and Gufo updates already checked.
- The message when `gufo eval` can't find its questions file no longer says this happens only in Gufo 0.40.0.

## 0.31.2: the Update button sits by its note

- On a server card, the button for a model note ("Update...", "Show it") now follows the note. It used to sit at
  the far right next to Start, lower than it and away from the note it belongs to.

## 0.31.1: Check now finds Gufo Manager updates; less clutter

- **Check now** on the Updates page also checks for a newer Gufo Manager. Before, Gufo Manager looked for its own
  updates only once a day, so a release that came out later the same day didn't show until the next day. The card
  says "Gufo Manager X is the latest version" when there's nothing newer.
- A server card with newer model files says so in one line ("Newer files for this model, up to 39.4 GB to
  download"). The details are in its tooltip and on the Models page.
- On the Installed list, a model with an update shows what changed in plain text under its "Update available"
  label, instead of a second sentence saying there's an update.
- Updates page: "Install from ZIP file...", "Update extensions", "Check server options" and "Open Gufo folder" are
  under "...". The release notes card appears once there are notes to show.
- The disk-use line under the Installed list is one line; the note about hardlinks is in its tooltip.

## 0.31.0: what changed in Gufo

- After Gufo is updated, by Gufo Manager or any other way, the Updates page shows **What changed from Gufo X to Y**.
  It compares the new Gufo's model list and server help with the version before, so it doesn't depend on release
  notes. It lists new and removed models, new model types, new draft methods and new or removed server options,
  for example "2 new models, new draft method: eagle3, 1 server option no longer listed".
- An option your servers pass that the new Gufo no longer lists comes first, with one notification: that server
  may not start.
- The card stays until you dismiss it. Gufo Manager reads Gufo again only when its version changes.

## 0.30.0: ready for what a later Gufo adds

What a later Gufo adds no longer needs a Gufo Manager update to work:
- **A model status Gufo Manager doesn't know** is shown in Gufo's words ("Gufo says: ..."). The model counts as
  installed when Gufo reports every required part on disk, so a new word never hides a model that serves. (Gufo
  0.41.0's "update available" needed 0.28.1 for this.)
- **A new draft method** (speed-up) is read from the installed Gufo's `gufo serve llm --help`. A part whose name
  or option matches one of the `--speculative` modes listed there is used as that draft model.
- **A new type of model** (Gufo extension) is labelled "New type" and says which Gufo it came with. Until you pick
  the server type it needs (once, on the Models page), it's offered to text servers as before. "Pick its server
  type again" in its "..." menu undoes the choice.
- Types, draft methods and statuses Gufo Manager knows keep their friendly names; the lists of them are now only
  extras.
- Tests: a made-up later Gufo (an unknown status, model type, draft method and part) checks that nothing breaks.

## 0.29.0: newer model files, and Gufo's own builds

- When Gufo pins newer files for an installed model that fits the GPU, it's hard to miss now:
  - a count on **Models** in the navigation (its tooltip, and Narrator, say what it counts);
  - the model comes first in **Installed**, with an "Update available" badge, a line saying what changes
    ("newer weights, separate MTP file and image input (mmproj); adds DFlash2 draft model (up to 39.4 GB to
    download)") and a highlighted **Update...** button;
  - the card of each server that uses it says the same, with its own **Update...** button (it asks first);
  - one Windows notification for each new set of files (if notifications are on), not one each time the app
    starts.
  Models too big for the GPU aren't counted.
- An experimental model is no longer offered once Gufo's catalog has its own build of it. With Gufo 0.41.0, the
  experimental Qwen4 35B-A3B Q8_0 gives way to Gufo's qwen4-35b-a3b-q8 (UD-Q8_K_XL): it leaves the Experimental
  list unless its files are on disk. A copy on disk keeps working and can be removed; it says Gufo has its own
  build and offers **Show Gufo's build** instead of Download and Add a server. Servers set up with it say so too.
  With Gufo 0.40.0, which has no such build, it's offered as before.
- On the Models page, models with the same name (Gufo's Q4 and Q8 builds) show their quantization:
  "Qwen4 35B-A3B · UD-Q4_K_XL".
- A part that newer pinned files add (Gufo 0.41.0's DFlash2 draft model) is no longer listed as missing.

## 0.28.1: Gufo 0.41.0

- Checked against Gufo 0.41.0.
- Fixed: a model for which Gufo 0.41.0 pins newer files ("update available" in Gufo's catalog) counted as not
  installed, so its server couldn't be picked or started. It now counts as installed; the Models page says
  newer files are available and offers Update.
- Fixed: "Measure speed" saved a prompt speed of 0 and a time to first token of a few ms, from the runs whose
  prompt Gufo answered from its cache. Only runs that processed their prompt count now.
- The experimental Qwen4 35B-A3B Q8_0 tested again with Gufo 0.41.0: it loads and runs as before.
- DeepSeek V4.1 Flash (new in Gufo 0.41.0) is recognised as a text model and linked to its quality report.

## 0.28.0: benchmarks

- The Server page's sub-pages are now Overview, Settings, Log, **Benchmarks** and **Test chat**. Benchmarks holds
  "Measure speed" and the quality check, with every run in one table, newest first.
  - Tick one run to see it, two to compare. A comparison opens with a verdict line ("Q8_0 vs UD-Q4_K_XL: +1
    question (3 gained, 2 lost), same speed, +9.6 GiB"), warns when the runs aren't like for like (settings,
    Gufo version, speed vs quality, questions only one asked), and lists score, answers cut off, time and tokens
    per question (median and middle half), generation and prompt speed, time to first token, draft tokens
    accepted, GPU memory, total time, Gufo version and settings.
  - "N questions graded differently" shows each run's verdict; **Answers** opens both answers side by side,
    with the thinking folded away.
  - A trend of the model's runs, built only while open. "More" holds import, the results folder, the speed
    history file and "Suggest settings from usage".
- Speed measurements now also record prompt speed, time to first token, quantization and GPU memory in use;
  quality checks record their speed figures and GPU memory. Older results are read as before; a quality check
  saved by 0.27.0 gets its speed figures from gufo eval's own output once.
- Lighter: the table keeps only summaries in memory; a run's questions and answers are read from disk when
  picked. Removed: the separate speed chart.
- Ctrl+K: "Benchmarks: speed and quality checks" and "Test chat with the text server".
- Tests: the comparison checked against two real 75-question runs, and a UI test that opens every page at
  1280x752 and 1280x672 and fails on controls cut off at the right or on top of each other.

## 0.27.0: quality check

- The Server page has a fifth sub-page, **Quality check**, for text servers. It runs Gufo's own `gufo eval`:
  Gufo's pinned DS4 capability questions (from antirez/ds4), asked one at a time and graded by Gufo. It's
  labelled "Gufo's DS4 capability questions · measured on this PC" and kept apart from Gufo's quality reports.
  - 20 or 75 questions; greedy (temperature 0) is on by default. The time it should take is shown first: from
    the model's earlier runs, otherwise about 50 seconds a question.
  - It asks first and says the server stays busy for the whole run. One check runs at a time; progress counts
    questions as Gufo grades them, and Cancel stops it without saving.
  - Each run is saved with the date, Gufo version, model, quantization, server settings, score, each question's
    result and gufo eval's own JSON. Pick one run to see every question, or two to see them side by side.
  - "Import a result file..." adds a `gufo eval --output` file run by hand.
  - When Gufo can't find its questions file ("cannot open evaluation data"), the page says where Gufo 0.40.0
    looks for it on Windows (`C:\Program Files (x86)\gufo\share\gufo\eval`) and offers to copy it there from the
    Gufo folder, which needs administrator rights.
- Ctrl+K: "Quality check (gufo eval)", "Run a quality check on the text server...", "Import a gufo eval
  result..." and "Open the quality check results folder".
- Tests: a contract test against a real 3-question `gufo eval` result of Gufo 0.40.0, `eval` in the stand-in
  Gufo for the UI tests, and a UI test that opens each Server sub-page. The Gufo compatibility routine now
  records `gufo eval` too.

## 0.26.0: experimental models

- The Models page has a third view, **Experimental**, for models that are **not in Gufo's catalog and not
  provided, supported or quality-checked by Gufo**. A banner says so, and every entry carries the label
  "Experimental: not in Gufo's catalog, not covered by Gufo's quality reports" and the Gufo version Gufo Manager
  tested it with.
- The first entry is Qwen4 35B-A3B Q8_0 (60 GB, from unsloth/Qwen4-35B-A3B-GGUF at the revision Gufo pins for
  its Q4). Tested with Gufo 0.40.0, at 32k context and 1 session:
  - it loads with Gufo's Qwen4 support, and MTP from the main weights works;
  - it uses 44.3 GB of GPU memory, against 30.8 GB for Gufo's Q4;
  - it runs at about 69 tokens/s, the same as the Q4;
  - six coding, reasoning and instruction prompts showed no quality difference from the Q4.

  The UD-Q8_K_XL file from the same repository doesn't load: Gufo 0.40.0 rejects its BF16 expert weights.
- Gufo Manager downloads an experimental model itself, from Hugging Face at a pinned revision, into a folder
  inside your GGUF folder. Each file is checked against its published SHA-256 before it gets its real name, and a
  stopped download resumes. "Check its files" checks them again; Remove deletes them after asking.
- "Add a server" adds a new server of its own on a spare port, with the tested settings. It never changes a
  server that runs a model from Gufo's catalog. Server cards and the model list name the model "(experimental)",
  and its Settings page says it isn't provided or supported by Gufo.
- Ctrl+K: "Experimental models".
- The list is a small data file, documented in [docs/experimental-models.md](docs/experimental-models.md) with
  how to test a model before adding it. The Gufo compatibility routine now tests these models again with each
  new Gufo.

## 0.25.0: documentation

- A guide, [docs/guide.md](docs/guide.md), linked from the README: getting started, servers, task and starter
  profiles, models, Connect apps, agent tools (MCP), updates, settings, Ctrl+K and troubleshooting, with a new
  screenshot of the Updates page.
- The routine for checking each new Gufo release, [docs/gufo-compatibility.md](docs/gufo-compatibility.md), and
  `scripts/record-gufo-fixtures.ps1`, which records a Gufo's output as test fixtures. It is read-only: only
  `--version`, help texts and `model list --json`; no server is started and nothing is downloaded. The README now
  says "Tested with Gufo 0.40.0".
- Fixed: "What changed for you" missed notes about your model when Gufo names its family ("qwen4-35b-a3b: ...")
  rather than the installed id ("qwen4-35b-a3b-q4"). It now matches the id without its quantisation part too.
  The count reads "1 change mentions..." for one.
- Ctrl+K finds every command that works without picking a row first: besides the starter profiles and "Suggest
  settings from usage", it now has saving a profile, restarting the text server and opening its log, the Connect
  apps copy buttons, updating all models, the Gufo update actions, export and import of settings, restoring a
  backup and opening the app's folders. A test lists every command of the app against the Ctrl+K entries, so a
  new one fails the tests until it has an entry or a stated reason not to.
- `reinstall.ps1` moved to `scripts/reinstall.ps1`, and says it's for developers building from source; users
  install and update with the setup.

## 0.24.0: new users

- Starter profiles ("Starter profiles..." on the Server page): Chat, Coding, Voice, Search/RAG and Art, with
  Gufo Manager's suggested models (Qwen4 35B-A3B for text, or Qwen3.8 27B Q4 on GPUs under 24 GB; Qwen3-ASR and
  Qwen3-TTS for voice; EmbeddingGemma 2 and Qwen3-Reranker for search; Qwen-Image 2.1 Turbo for art). Before
  anything is added it shows the servers it reuses and adds (with their ports), the downloads and the free disk
  space; the servers are added stopped and the downloads queue on the Models page. The profile is yours
  afterwards: it isn't changed when the suggestions change.
- First run: after finding or installing Gufo and the check of the PC, "Get started" asks what you'll use Gufo
  for first and sets up that starter profile (or Skip), then shows where to connect your apps.

## 0.23.0: everyday helpers

- Compare in the test chat: with another text server running, "Compare with" sends the message to both at once
  (as a one-off question) and shows both answers with tokens, time and tokens/s.
- What changed for you: the Updates page shows first the lines of Gufo's release notes that mention an option
  your servers pass, one of their models or a kind of server you run; "Show all notes" shows the rest.
- "Suggest settings from usage" on a text server's Speed page: from Gufo's log, the largest request and the most
  requests at once, with a suggested context and sessions, labelled as measured on this machine. Nothing is
  changed for you.
- Smarter start at login: when Gufo Manager starts with Windows, the servers that start automatically wait 60
  seconds (0 to 600, in Settings), so signing in isn't slowed down; with "Only when plugged in", on battery they
  start once the PC is plugged in. Starting them by hand is never held back.

## 0.22.0: finding things

- Ctrl+K (or "Find a command (Ctrl+K)..." on the Help page): type to find a page, a server to start, stop or
  show, a profile to switch to, an action (Stop all, measure speed, check for updates, free up disk space, check
  this PC, copy diagnostics...) or a group of settings; Enter runs it. Actions still ask as they always do.
- Context meter on a text server's card: "Last request: 41k of 128k context (32%)", from Gufo's log (the last
  request's prompt and answer), in the caution colour from 85% with a hint about what happens at the limit.
- Log search: a search box (any case; a request id such as r21 shows that request's lines only), a time range
  (last 15 minutes, last hour, today) and "Export shown lines..." with the search and filters applied.

## 0.21.0: free up disk space

- "Free up disk space..." (Models page, the "..." menu) lists what can go, with sizes, nothing ticked: old Gufo
  versions kept for rollback, downloaded Gufo and Gufo Manager release files, Gufo's unfinished model downloads
  (only while no download runs), the Hugging Face cache (shared with other apps, which download again when
  needed), and prompt caches of servers that aren't running. Installed models are never listed. "Delete
  ticked..." asks once more, listing what goes; it's deleted for good and noted in the activity timeline.
- Model updates were already there (the Update button and "Update all" move a model to the files Gufo pins, the
  files are checked afterwards, and a server using the model is only stopped after asking); the ROADMAP item is
  closed with this release.

## 0.20.0: speed check after Gufo updates, and an activity timeline

- After a new Gufo is installed, Gufo Manager waits for the text server to answer again and, if it was measured
  before on another Gufo version, runs the speed test once. When it's clearly slower (below 85% of the last
  measurement of the same model, speed-up, context, sessions and power source), the Updates page says so with
  "Roll back to Gufo X..." (it asks first, as always) and "Keep this version", and a notification appears.
  Settings > Updates: "Check the text server's speed after a Gufo update" (on).
- Activity timeline on the Help page: starts, stops, crashes, updates, profile switches, Stop all, restored
  backups and apps connecting (once a day per app and port), newest first. "Copy diagnostics" adds the latest 40.
  Kept in activity.jsonl (the latest 1000 entries); restoring a settings backup doesn't rewrite it.

## 0.19.0: lighter in the tray, stricter code

- Hidden in the tray with nothing going on (no task or download, no server starting, no app connected), Gufo
  Manager looks at its servers every 6 seconds instead of every 2; opening the window goes back to 2 at once. The
  job output timer only runs while a job runs. Measured on a test copy hidden in the tray: 0.78% of one CPU core
  before, 0.35% after.
- Numbers passed to Gufo, read from Windows and written to servers.json no longer depend on the Windows region
  settings (servers.json's timestamp was invalid where the time separator isn't ":"); numbers and dates on
  screen follow them explicitly.
- Code health: .NET's recommended analyzers on the app's code, any warning fails the build; unused code
  removed and kept out; the two largest view models split into smaller files; test packages updated (Test SDK
  18, xunit runner 4, coverlet 10).
- ROADMAP: what Gufo already runs on the NPU (speech to text, speech, embeddings with --npu).

## 0.18.0: Stop all, and the app tested page by page

- "Stop all..." on the Server page (beside the profiles) and "Stop all servers..." in the tray menu. One question
  lists every server Gufo Manager runs that will stop, marks the ones answering a request or used by an app, and
  says what stopping cuts off. Servers other apps started are left out of it; if any run, a second question asks
  about them (with the same warning as stopping one of them alone), so "No" keeps them running.
- UI smoke tests: CI starts the built app as a test copy against a stand-in gufo.exe (it answers from Gufo 0.40.0's
  recorded output and never serves a model), opens every page through UI Automation, checks each page's main
  control is there, every visible button has a name, and nothing lands in errors.log.
- CI uses the Node 24 versions of its GitHub Actions (still pinned to commit hashes).

## 0.17.0: Gufo Manager updates itself

- Gufo Manager checks GitHub once a day for a newer version of itself (at start, and once a day while it runs).
  When there is one, the Updates page says so at the top, and a notification says it once per version. It never
  downloads or installs anything by itself. Settings > Updates: "Check for Gufo Manager updates" (on by default).
  Offline, or GitHub limiting requests: it stays quiet and tries again another day.
- "Download and install" downloads the setup program and checks it against the release's published SHA-256 (the
  .sha256 file is required, and GitHub's own checksum, when it gives one, must agree). Only then it runs the setup,
  without the wizard: Gufo Manager closes, upgrades and starts again. Servers keep running, and the settings are
  backed up first (since 0.15.0). Older downloaded setup programs are removed.
- "What's new" opens the release page.

## 0.16.0: contrast themes, keyboard and screen readers

- Windows contrast themes: while one is on, Gufo Manager's own colours (the accent, the dark header, status dots,
  chart bars, the GPU memory warning line) give way to the theme's, and switch back when it's turned off. Status
  dots always have words beside them; in a contrast theme the dots take the text colour and the words carry the
  status. Chart bars and the GPU memory bar alternate the theme's colours, and their labels say which is which.
- Keyboard: one clear outline shows which control has focus, on the app's own controls too (the ⓘ, "changed ·
  reset", the page list on the left, the header's Copy, log lines). Esc closes an explanation opened from an ⓘ,
  and closes the setup and uninstall windows (the same as "Later" and keeping your data).
- Screen readers: every button, checkbox, section and input now has a name. Before, the header's Copy, the
  sections that fold (Advanced, Folders, Updates, and the VS Code and Hermes rows on Connect apps), the two choices
  on the setup window, two lists and a few text boxes were read without one.
- Tests: the app's XAML is scanned, and a button, section or input that Windows would read without a name fails
  the build's tests.

## 0.15.0: a safety net for upgrades

- The first time a new version of Gufo Manager starts, it copies its settings (settings.json) and its records
  (usage, servers seen, model checks, speed history) into %LOCALAPPDATA%\GufoManager\backups\ before anything
  rewrites them. Each copy is named after the version that wrote the files and the time; the last 5 are kept.
  Settings written before this version are kept as "before 0.15.0".
- Settings > Updates > "Restore a backup...": pick a copy, see which files it holds, and Gufo Manager restarts with
  them. The files it replaces are backed up first ("before a restore"), so a restore can be undone the same way.
  Running servers keep running. "Open folder" shows the backups.
- settings.json is now marked with the version that last saved it.
- Fixed: a test copy (GUFOMANAGER_TEST_ROOT) wrote its errors.log and running marker into the real
  %LOCALAPPDATA%\GufoManager, so ending one could add "didn't close normally" notes to the real log. They now
  stay in the test folder.
- Tests: settings.json as v0.2, v0.6, v0.9 and v0.13 wrote it loads with nothing lost (folders, servers with
  their own context, sessions and speed-up, task profiles, the window, options, usage), survives a save, and is
  backed up on the first start.

## 0.14.0: less scrolling

- Server settings, Connect apps and Settings lay their settings out in columns that fill the width: up to four
  on a large screen, fewer on a laptop, one in a narrow window or with large text, so nothing is cut off.
- Explanations moved from under each setting into an ⓘ beside its label. It opens on hover, keyboard focus, click
  or tap, and Narrator reads it. Short status lines ("Gufo's default for this model: on") stay in view.
- Rarely used options are folded: on a server's Settings, the hang timeout, prompt cache on disk and extra options
  are under "Advanced"; on Settings, Folders and Updates. Gufo Manager remembers which sections you open or close.
- Connect apps: one row per app, with its copy buttons beside its name; open the row for the steps. The MCP
  card has one "Copy for" row and one "Add to" row. Its tooltips name Hermes's folder on Windows.
- Models: slimmer rows, with the size, the last check and the quality report on one line.
- Tighter spacing in cards and page margins, shorter labels and MTP lines ("MTP: from the main weights").

## 0.13.2: Add to Hermes on Windows

- Fixed: "Add to Hermes..." looked for Hermes's settings in ~\.hermes, but Hermes on Windows keeps them in
  %LOCALAPPDATA%\hermes (or wherever HERMES_HOME points). It now looks there first, then in ~\.hermes, and names
  both when it finds neither.
- "Add to Hermes..." now adds Gufo Manager's entry to an mcp_servers section that already exists, indented like
  the entries there, and says so when a gufo-manager entry is already in it. It still leaves the file alone when
  the section is written on one line or indented with tabs, and puts the setting on the clipboard instead.
- "Copy for Hermes" and the "all roles" settings name the right folder for Windows.
- The text server's speed-up line no longer reads like a warning: "You turned this on (Gufo's default: off)" when
  your choice differs from Gufo's, a plain line when it doesn't. Its hint no longer claims the output stays the
  same, which Gufo's documentation doesn't say.

## 0.13.1: checked against Gufo 0.40.0

- Fixed: speech to text, text to speech, embeddings, reranker, image and decision servers no longer get
  --sessions, which Gufo 0.40.0 refuses for them ("unexpected argument"). Only text and video servers take it.
- Contract tests run against output recorded from a real Gufo 0.40.0 (--version, the serve help for every
  kind, model list --json and text server log lines, with personal paths removed). A change in Gufo's options,
  model list or log format now fails a test instead of breaking the app.

## 0.13.0: an MCP server for agent tools

- Gufo Manager answers agent tools over MCP at http://127.0.0.1:41180/mcp (this PC only; on by default; port
  in Settings). Requests from web pages and other hosts are turned away.
- Read tools: list_servers (what servers.json holds), memory_use (GPU memory now and the warning level),
  list_profiles.
- Control tools: start_server, stop_server and switch_profile, off until turned on in Settings. Even then
  Gufo Manager refuses servers started elsewhere, busy servers, and starts or switches that would pass the GPU
  memory warning, and shows a notification when an agent does one.
- "GufoManager.exe --mcp" is the same server over stdio, for tools that start their MCP servers as programs. It
  passes requests to the running Gufo Manager, or answers from the last servers.json (read-only) when it
  isn't running.
- Connect apps, "Gufo Manager for agents (MCP)": copy settings for Claude Code, VS Code (Copilot), Hermes
  and Continue, by local address or as a program; "Add to VS Code..." and "Add to Hermes..." write the
  setting after asking, keep a copy of the file first, and leave other settings alone (Hermes only when its
  config has no mcp_servers section yet).
- Speaks MCP 2024-11-05 to 2025-11-25, and answers 2026-07-28 clients' requests too.

## 0.12.0: per-harness setup

- Connect apps has "Copy for Hermes, all roles" and "Copy for Continue, all roles", from the servers running
  now or a task profile (picked above the app list).
- Hermes gets config.yaml lines for the main model, side tasks (compression, titles, search summaries) on a
  second text server when there is one, and speech to text. Subagents stay on the main model. Hermes has no
  setting for embeddings or a reranker, so those are left out.
- Continue gets a models: list with chat, edit and apply on the text servers, embed on the embeddings server
  and rerank on the reranker (Cohere format, which Gufo answers).
- VS Code keeps its single-model values: its Custom Endpoint takes one model.

## 0.11.0: quality wording

- Each model links to Gufo's quality report (Models page, both views, and the server's settings under
  Model), where Gufo publishes one: all 13 of its models today. Community extensions get no link.
- A GGUF file you picked yourself and options typed in "Extra options" are marked "not checked by Gufo's
  quality reports".
- The separate MTP file being off by default is labelled as a speed measurement on this machine, not a
  Gufo recommendation.

## 0.10.0: a server list for agent tools

- Gufo Manager keeps servers.json beside its settings: every server it knows about with its kind, base URL,
  model name, whether it is running and whether it was started elsewhere, plus the task profiles and which
  one is active, and a format number. Agent tools (Hermes, VS Code tools, Continue) can read it to see
  what is available and choose the model themselves; Gufo Manager never routes requests or picks a model.
- It is updated as things change and on exit, and never holds tokens or keys.
- Connect apps, "All your servers, for agent tools": copy the file's path or open it.

## 0.9.3: see which apps are connected

- Connect apps has a "Connected now" card: each program with a connection open to one of your servers, which
  server, how many connections, since when and how many requests it made today. Below it, "Seen earlier
  today" lists the ones that have disconnected, with when they were last seen. Connections from other
  computers show as one line per server.
- The VS Code and Hermes setup guides say "connected now" in their heading while that app is connected.
- Connections are checked every 2 seconds, so an app that connects and disconnects in between can be missed.

## 0.9.2: a clearer Models page

- The Models page has two views. "Installed" lists your models with the servers that use them, whether
  newer files are available or files are damaged, and buttons on each model: Update, Download again, Add
  an optional part, and in its "..." menu Check its files, Open its folder and Remove.
- "Get models" lists what you can download, with a search box (words from the name or description) and a
  type filter, a warning when a model is bigger than the GPU's memory, and a Download button per model
  (tick optional parts on the model first). It opens by itself when nothing is installed yet.
- The tick boxes and the "Download checked", "Remove checked" and "Verify checked" buttons are gone.

## 0.9.1: tidier pages

- Two new pages in the sidebar, so the others scroll less: Usage (the requests and tokens per program that
  were on Connect apps) and Help (Check this PC, Copy diagnostics, the setup summary, export and import of
  settings, the terminal environment and About, which were at the bottom of Settings).
- New page order: Server, Models, Connect apps, Usage, Updates, Settings, Help.

## 0.9.0: installer and notifications

- A setup program (`GufoManager-v0.9.0-setup.exe`) beside the ZIP: installs for your user only (no admin
  prompt) into `%LOCALAPPDATA%\Programs\GufoManager`, with a Start menu entry, an optional desktop shortcut and
  an entry in Installed apps. Running a newer setup upgrades in place: it closes Gufo Manager first (Gufo servers
  keep running) and keeps your settings.
- Uninstalling stops Gufo Manager starting with Windows and asks whether to also remove its settings, logs,
  usage counts and prompt cache, with their size and folders. The box is unticked: they're kept unless you tick
  it. Gufo, its models, your own GGUF files and the Hugging Face cache are never removed.
- Settings, "Show notifications": off hides notices such as a server being ready or an update being found.
  Problems (a server stopping by itself, keeps stopping or can't start, damaged model files, an update that
  failed) still show unless you also untick "Including problems".
- `GufoManager.exe --quit` now waits until the running copy has closed.

## 0.8.0: measuring

- Speed history as a chart on the Server page ("Speed and chat"): each measurement of a model as a bar, labelled
  with the Gufo version, speed-up (coloured: MTP, a draft model, or off), context and sessions, and whether the
  PC was plugged in and in which Windows power mode (saved with measurements from now on).
- Test chat on the same page: ask a running text server something and see its answer, tokens and speed.
- "Use by app" on Connect apps: requests, prompt tokens and generated tokens per program and server (today, 7,
  30 or 90 days), for the servers Gufo Manager runs. Gufo's log doesn't say who sent a request, so each one goes
  to the program connected to that server while it ran; "Shared" when two or more were, "Not seen" when it came
  and went between two checks. Gufo Manager's own test chat and speed measurements count as its own.
- After the first start, a summary of what Gufo Manager found: Gufo, GPU memory, models, servers running, the
  text server's setup and where things are. Settings, "Setup summary...", shows it again.
- The speed history of a test copy (GUFOMANAGER_TEST_ROOT) now stays in the test copy's folder.

## 0.7.0: safer updates

- "Stay on this version" on the Updates page pins the installed Gufo: newer releases are still listed but not
  offered or announced until you allow updates again. Rollback and Install from ZIP still work. The status line
  says "(pinned)".
- "Install tonight...": the update installs at 3:00, once no server is answering a request and no app is
  connected (if that isn't so at 3:00, it waits for the next quiet moment). Gufo Manager must be running then;
  "Don't install" cancels it. A notification says how it went.
- Breaking changes that mention an option your servers use (such as `--speculative`) are listed apart, so you
  check them before updating.
- Server options are checked against Gufo's own `--help` at start-up, after every update and with "Check server
  options": options Gufo doesn't list are named per server, since that server may not start.

## 0.6.0: task profiles

- Profiles on the Server page (and a Profiles submenu in the tray menu): a profile is a named set of the servers
  Gufo Manager runs, such as Coding (the text server) or Voice (speech to text and text to speech). "Save as a
  profile..." remembers what runs now; right-click a profile to update it to what runs now, rename or delete it.
  The profile that matches what runs now has a tick.
- Switching shows first what it stops (and what that cuts off: requests in progress, connected apps), what it
  starts (with its expected GPU memory) and the GPU memory afterwards, with a warning sign when it cuts something
  off or passes your memory warning. Stops go first, then starts.
- Profiles don't change a server's settings: for a different text model per task, add a second text server.
  Servers started elsewhere are left alone. Profiles travel with exported settings.

## 0.5.0: memory planner

- GPU memory bar on the Server page: each Gufo server's share, other programs and what's free, with a line at your
  warning. Use comes from Windows' GPU counters; the GPU's total from Gufo's log when the text server loads (Windows
  doesn't report it for this GPU), and is remembered.
- Before you start a server (Start or Undo), Gufo Manager asks first if it would take GPU memory past the warning:
  how much the model needs, how full that makes the GPU, and what uses memory now. The estimate is what that model
  used on this PC the last time it ran (kept apart from Gufo's own numbers), else the size of its files. Automatic
  starts and crash restarts don't ask.
- Settings, "GPU memory and sleep": the warning level (50 to 99%, default 90%), and "Keep the PC awake": never
  (default), while a server is answering a request, or while any server runs. The status line says when it's
  keeping the PC awake.
- The download question says how the largest model compares with the GPU's memory and what's free now.
- Port clashes name the program: "Port 8083 is held by LM Studio (lms.exe, PID 1234), not by a Gufo server."
  Add a server says when a kind's usual port was taken by another program, and by which.

## 0.4.0: tray and status

- Tray menu: every server (the text server, managed ones and ones started elsewhere) with a coloured dot and
  its state; each has Start or Stop (where Gufo Manager can), Copy base URL and Show in Gufo Manager. The
  tooltip counts the servers ("2 of 3 servers running").
- A status line under every page: how many servers run, the text server's GPU memory (as Gufo reported at
  load) and whether Gufo is up to date.
- Activity on server cards, from Gufo's log: "Working on 1 request · 45 s" while requests run, else "Last
  answer at 16:49: 530 tokens, 68 tokens/s". Gufo logs a request when it arrives and when it ends, so there's
  no live speed while it runs.
- "Stopped · Undo": stopping a managed server that nothing is connected to and that has no request in progress
  no longer asks "Are you sure?"; the card offers Undo for 10 seconds instead. It still asks when stopping
  would cut something off, and always for servers started elsewhere (Gufo Manager can't start those again).

## 0.3.0: servers finished

- "Add a server..." on the Server page: pick a kind (speech to text, text to speech, embeddings, reranker,
  image, ...); kinds with no installed model are greyed out. The new server gets an installed model and a
  free port (8080 + kind if free, else the first free one from 8090) and its Settings page opens. It isn't
  started.
- Other server cards show whether a running server answers ("answering (12:26)"), checked at most once a
  minute while the Server page is open.
- Stopping a server says when a request is in progress ("1 request in progress (since 12:26:58): stopping
  now cuts it off."), read from Gufo's log.
- Restarting the text server with a request in progress asks to wait for it: the card shows "Waiting" and
  when it restarts at the latest; after 2 minutes it restarts anyway.
- About (Settings page): says Gufo Manager is unofficial and community-made, and open source under MIT.
- README: screenshots of the Server and Models pages.

## 0.1.0 (unreleased)

First version, used day to day on one PC.

### GUI cleanup (5 Dec 2026)

- Server page split into Overview, Settings, Log and Speed. The Overview shows the text server as a wide
  card and other servers as small cards (Start/Stop and a "..." menu); click a card to pick the server
  that Settings, Log and Speed show. Settings lists what differs from Gufo's defaults, then Model,
  Performance, Reliability and a folded "More options". The log uses the full height.
- Fits small and mixed screens: sharp text on each screen at its own scaling (per-monitor DPI), icons-only
  navigation when the window is narrow, a header that wraps, and after docking, undocking or a resolution
  change the window is moved and shrunk back onto its screen.
- Models: the status column shows small icons (file check passed or failed, update available, parts
  missing) with the details on hover; a failed check still says "Files damaged" next to Download again.
  The toolbar keeps Update all, Check all and refresh; Open models folder and Diagnose moved to "...".
- With no models installed, the Models page says so instead of "Installed models use  on C:".
- The file-check history (checks.json) lives in the app's data folder, so a test copy keeps its own.
- Settings page in four sections: Startup and closing first; Folders and Updates folded (the Gufo folder
  shows in the Folders header); then Save; then Diagnostics and data (export and import, Copy diagnostics,
  Check this PC, the terminal environment, and where settings and the app live).
- Consistency: one blue (main) button per page; questions that delete files, open a server to the network
  or change environment variables show a warning sign and name the action in their title; an empty Models
  table and an empty log say why they're empty.
- Layout check: GUFOMANAGER_UI_SCALE also takes values below 1 (0.4 to 2), so a small screen can show the
  layout a larger one gets.
- Touch: pages, lists and the Models table scroll with a finger (they ignored touch drags); a test copy
  (GUFOMANAGER_TEST_ROOT) runs next to the installed Gufo Manager instead of just showing it.
- Touch goes through Windows' pointer input (WPF's EnablePointerSupport): on the Z13, WPF's older tablet input
  didn't deliver finger drags, so pages still didn't scroll with a finger.

### Review fixes (5 Dec 2026)

- An unreadable settings.json is kept as settings.corrupt-<time>.json, and Gufo Manager says so.
- Copy diagnostics hides the machine fingerprint and PCI ids.
- Gufo updates and rollbacks warn about servers started by other apps (for example an agent),
  and start them again afterwards with the same options (output to `outside-<port>.log`).
- Server page: an "Other servers" list with kind, model, port and GPU memory, View log, Stop
  (asks first) and "Manage this server"; the text server's port check skips ports they use.
- Server page: "started by hermes.exe (seen at 16:40)" for servers started elsewhere while Gufo
  Manager was running, and "used by Hermes (2)" / "last used by Hermes, 5 min ago" for every
  server. Stop and Restart ask first when programs are connected. New gufo servers are noticed
  within about a second (a Windows event), so short-lived starters are named more often.
- Managed extra servers: "Start with Gufo Manager" and "Restart it if it stops unexpectedly" in
  their row (crash restart within the same limits as the text server). README and Connect apps
  explain letting Gufo Manager run an agent's servers.
- Managed extra servers can stop by themselves when unused (15 minutes to 2 hours; off by
  default), to free GPU memory; the row says when.
- `reinstall.ps1` rebuilds and reinstalls Gufo Manager (servers keep running); `GufoManager.exe --quit`
  closes a running Gufo Manager without stopping servers.
- A new text server picks the first installed text model; the hardware message uses
  `gufo diagnose`'s required values; the PATH check includes the machine PATH.

### Any Windows PC with Gufo (5 Dec 2026)

- New installs no longer assume this PC's folders: gufo.exe is looked for on PATH,
  in `%LOCALAPPDATA%\Programs\Gufo` and in `C:\Gufo`; models and the Hugging Face cache follow
  Gufo (`GUFO_MODELS_DIR` / `HF_HOME`, else Gufo's own defaults); logs, your GGUF files and the
  prompt cache go under `%LOCALAPPDATA%\GufoManager`. Existing settings keep their folders.
- First-run window when Gufo isn't found: install it into a folder you pick, or find gufo.exe.
- Settings: a prompt cache folder; "Check this PC" (`gufo diagnose`, also run once per Gufo
  version). On a PC Gufo doesn't support, servers don't start and a banner says why.
- The terminal-environment offer only appears when a folder in Settings differs from the one
  Gufo uses, and says what changing it affects.

### Release 1 (5 Dec 2026)

- Tray icon shows the text server's state with a coloured dot.
- Connect apps: "Copy for VS Code / Continue / Hermes" and "Copy environment variables" buttons.
- Settings: "Copy diagnostics" (versions, server state, disk space, settings, `gufo diagnose`, log
  ends; user name and tokens removed), and export / import of settings (shows what changes and
  keeps a copy of the current settings first).
- Models: disk use per installed model and in total, with free space and a warning not to delete
  files from `blobs` by hand; a free-space check before downloads.
- Updates: a free-space check before installing a Gufo update.
- README and this changelog.

### Before Release 1

- Server page: start, stop, restart, apply; model, port, context, sessions, speed-up (MTP,
  DFlash2, DSpark), separate MTP file, hang timeout, prompt cache on disk, extra options.
  Gufo's recommended setup by default, with changes marked and a reset. Sections with a pinned
  action strip; plain-language hints.
- Header: state, model, connection line, context and GPU memory in use.
- Measure speed with a history.
- Models: catalog, downloads with progress, remove, update, optional parts, `gufo model verify`
  after downloads and monthly.
- Updates: GitHub releases, SHA-256 check, staging test, swap, rollback, install from ZIP,
  extension updates.
- Crash restart, log rollover, starting with Windows, closing to the tray, single instance.
- Touch targets of at least 40 px; checked at the smallest window size and at 125% scale.
