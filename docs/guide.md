# Gufo Manager guide

How to do the everyday things in Gufo Manager: run servers, switch between groups, get models, connect
your apps and agent tools, and keep Gufo up to date. For installing Gufo Manager itself, see the
[README](../README.md).

Gufo Manager is unofficial and community-made. It runs [Gufo](https://github.com/gufo-org/gufo)'s own commands
(`gufo serve`, `gufo model ...`, `gufo diagnose`); it doesn't serve models itself and never changes Gufo's files
except when you install or roll back an update.

**Contents:** [Getting started](#getting-started) · [Servers](#servers) · [Groups](#groups) ·
[Models](#models) · [Connect apps](#connect-apps) · [Connections](#connections) · [Gateway](#gateway) · [Work](#work-agents-and-tasks) · [Privacy](#privacy) ·
[Agent tools (MCP)](#agent-tools-mcp) · [Monitor](#monitor) · [Updates](#updates) · [Settings and Help](#settings-and-help) ·
[Finding things](#finding-things) · [Where things are](#where-things-are) · [Troubleshooting](#troubleshooting)

## Getting started

The first start finds Gufo (on PATH, in `%LOCALAPPDATA%\Programs\Gufo` or in `C:\Gufo`), or offers to install
the latest Gufo into a folder you pick. It then runs `gufo diagnose` once to check the PC, and shows a summary of
what it found: Gufo's version, GPU memory, installed models, servers already running and where things are.

**What will you use Gufo for?** comes next: tick one or more uses (chatting, coding, voice, documents, images) and
Gufo Manager shows the [starter group](#starter-groups) it would make, with the size of each download. Nothing is
added or downloaded until you press **Create and download**; **Skip** leaves everything as it is, and you can get any
model on the Models page instead. Every model you install can run at once: Gufo Manager makes a setup for it by
itself, with Gufo's recommended settings.

**Finding your way.** The sidebar has five pages: **Run** (your models and groups), **Connect** (apps, agents and
devices), **Work** (what your agents do), **Monitor** (live, requests, speed, usage, hardware, activity) and
**Models**, with Settings and Help below. A dot on Settings means an update is ready (Settings > Updates). The
sidebar's foot shows the model apps use; click it to open its page. Help for a control is behind its ⓘ.

Then:

1. Wait for the downloads on the **Models** page to finish.
2. On the **Run** page, press **Start** on your group, or **Run** beside a model under "Ready to run".
3. Open its "..." menu > **Test chat** and send a message to check it answers.
4. On **Connect**, pick your app's tile, or copy the address.

## Servers

![The Server page: "All good: 3 servers running, no updates" with Stop all beside it; the text server, nicknamed Qwen 27 Main, running with a red Stop; speech-to-text and embeddings servers running with outlined red Stop buttons; an image server and a second text server with a long GGUF file name stopped (sample data in a test copy)](screenshots/overview.png)

The **Run** page has three parts. At the top, one line says whether everything is OK (it turns amber only when
something needs you, with a button to where each thing is fixed), with **Stop all...** and the group picker.
Then:

- **Running**: each model that runs, in two lines: its name and type, then what it's doing ("Running",
  "Loading · 0:12 of about 0:40"), its GPU memory and the apps using it. A note to act on (newer model files)
  takes the second line, in the accent colour. **Stop** is the one button; stopping one nothing uses offers
  "Undo" instead of asking, and stopping one that's busy says so first. The "..." menu has Test chat, Settings,
  Log, Benchmarks, Connect an app, Copy the address, Why is it slow?, Restart, and for a server another program
  started, Manage this server. Click a row to open its page.
- **GPU memory**: the bar, and "Also using the GPU" for other programs that keep the GPU busy or hold 1 GB or more
  (they share its memory bandwidth, so the servers answer more slowly meanwhile).
- **Ready to run**: every installed model that isn't running, the ones you used most recently first, with "Show
  all" for the rest, a search box and a type filter. Each row says its size, whether it fits in free GPU memory
  ("Stop Voice first to fit") and how long it took to load last time ("Loads in about 40 s"). **Run** starts it;
  › opens its settings. A model with more than one setup shows a setup picker beside Run.

A model's page is titled with its name and has the tabs **Settings**, **Log**, **Benchmarks** and **Test chat**
(the last two for text models). **All servers** goes back.

- **Setups.** A setup is a model with its settings (context, sessions, speed-up). Each model gets one by itself; add
  another for the same model with different settings (for example a long-context one) in its Settings. Apps and
  agent tools use a setup's nickname, or the model's name for its default setup.
- **Settings** for a server: model, port, context, sessions and speed-up (MTP, DFlash2). A new server uses
  Gufo's recommended setup; anything you change shows "changed · reset", and the line at the top says what the
  running server loaded with ("Running with Gufo's defaults: 128k context, 2 sessions..."). Rarely used options
  (hang timeout, prompt cache, extra options) are folded under **Advanced**.
- **Context calculator** (text servers, under Context and Sessions): the GPU memory those settings need, as the
  model's part plus the cache for the context and sessions, and whether that fits under your warning. **Compare
  contexts** shows other contexts and session counts side by side; a click on one sets it for the next restart.
  For a model Gufo can stream from the SSD (DeepSeek V4.1 Flash, NemoChonk Nano) it says so instead: when it doesn't
  fit, its experts fill whatever memory is free.
- **Nickname...** (beside Model) gives the model a short name for cards, the sidebar, Usage and notifications,
  such as "Qwen 27 Main" for a fine-tune with a long file name. The file and the name apps use stay as they are;
  an empty nickname goes back to the model's own name. The same is in each model's "..." menu on the Models
  page.

![A text server's own page, "Text · Qwen 27 Main", with All servers to go back and the tabs Settings, Log, Benchmarks and Test chat; Settings shows "Every option is at Gufo's default", the Engine, the Model with Browse... and Nickname..., and Port, Context, Sessions and Speed-up (sample data)](screenshots/server-settings.png)
- **Log**: Gufo's log for that server, coloured by level. Search it (any case; a request id such as `r21`
  shows only that request), pick a time range (last 15 minutes, last hour, today), and "Export shown lines..."
  saves what you see.
- **Test chat** (text servers) asks the server something. With a second text server running, **Compare with**
  sends one message to both at once and shows both answers with their tokens, time and tokens per second.

### Music and sound

Gufo's YuE 2 models (`yue2-3b`, about 8 GB with its decoder) write songs from a description and, if you like, lyrics.
Install one on the Models page, then press **Run** beside it on the Run page. It needs Gufo 0.43.0 or later. Gufo
Manager starts and stops the model but has no page for making songs: an app or script sends requests to
`/v1/audio/music` at its address (**Copy the address** in its "..." menu; usually `http://127.0.0.1:8088`), which
Gufo calls experimental, so it may change.

- Gufo keeps finished songs in the `media-jobs` folder in its own folder and deletes them after an hour, so save the
  ones you want. `--ttl <seconds>` and `--root <folder>` under **Extra options** change that.
- YuE 2's license (CC BY-NC 4.0) doesn't allow commercial use.

### On the NPU

Speech, voice and embedding servers can run on the Ryzen AI NPU (with the CPU) instead of the GPU: set **Runs on**
to NPU in the server's Settings. GPU is Gufo's default and stays the default. Measured on a Strix Halo with a Qwen4
35B text server:

| | GPU | NPU |
|---|---|---|
| Speech to text (81 s clip) | 4-8 s | 10-11 s |
| Speech (7 s of audio) | 6.8 s | 8.5 s |
| Embeddings (64 notes) | 0.19 s | 0.40 s |
| Memory | 1-7 GB of the GPU's | 3-9 GB of Windows' |
| Text server while speech to text runs | 26 → 14 tokens/s | 26 → 21 tokens/s |
| Text server while embeddings run | 26 → 25 tokens/s | 26 → 25 tokens/s |

So the NPU is worth it for speech to text that runs while you chat with the text model, or when the GPU's memory is
full; embeddings are fast and light on the GPU either way. The choice shows only for models the installed Gufo can
run there (Gufo 0.43.0: Qwen3-ASR, Qwen3-TTS and EmbeddingGemma 2); under it, Gufo's own NPU check says whether the
NPU is ready. A change takes effect when the server next starts.

### Benchmarks

A text model's **Benchmarks** tab measures the running model. The runs of every model are saved and listed on the
**Speed** tab of Monitor, newest first; **See its runs** on the tab opens it filtered to that model:

- **Measure speed** sends the same short prompt 4 times and records generation and prompt speed, time to first
  token, draft tokens accepted and the GPU memory in use. **Cancel** stops it; nothing is saved. The **...** menu
  beside it can **Copy the results** (the table as shown, for a spreadsheet) and **Clear the speed history...**
  (every server's measurements, with Undo; quality checks stay).
- **Quality check...** runs Gufo's own `gufo eval`: Gufo's pinned DS4 capability questions (hard science,
  maths and reasoning questions from [antirez/ds4](https://github.com/antirez/ds4)), asked one at a time and
  graded by Gufo. It's labelled "Gufo's DS4 capability questions · measured on this PC" and kept apart from
  Gufo's quality reports, which stay on the Models page.
  - Pick **20 questions** (the first 20) or **75** (all). **Greedy** (temperature 0) is on by default, so two
    runs differ only by what you changed. Before a run, Gufo Manager shows how long it should take: from the
    same model's earlier runs, otherwise about 50 seconds a question (Qwen4 35B-A3B Q4 took 64 minutes for all 75).
  - A run keeps the server busy, so apps using it get slower answers; the question before the run says so.
    One measurement runs at a time; the progress bar counts questions as Gufo grades them, and **Cancel** stops
    it without saving anything.
  - Each run is saved with the date, Gufo version, model, quantization, the server's settings, the score, each
    question's result and speed, next to gufo eval's own JSON ("Open gufo eval's output").

**Reading the results.** Tick one run in the table to see its numbers, or two to compare them (ticking a third
unticks the oldest). A comparison starts with one line, for example "Q8_0 vs UD-Q4_K_XL: +1 question (3 gained,
2 lost), same speed, +9.6 GiB", then a table: score, answers cut off at the token limit, time and tokens per
question (median, with the middle half), generation and prompt speed, time to first token, draft tokens
accepted, GPU memory, total time, Gufo version and settings. Speed within 3% shows as "same speed".

- When the two runs aren't like for like (other settings, another Gufo, a speed run against a quality run, or
  questions only one run asked), a line starting "Not like for like" says what differs.
- **N questions graded differently** lists the questions the two runs graded differently, with each run's
  verdict. **Answers** opens both runs' answers side by side, with the thinking folded away; they're read from
  disk only then.
- **Trend** shows the model's runs over time; it's built only while open.
- **More**: "Import a gufo eval result..." adds a `gufo eval --output` file you ran by hand (its Gufo version and
  settings show as "not recorded"); the results folder; the speed history file; and **Suggest settings from
  usage**, which reads the server's log (the largest request and how many ran at once) and suggests a context
  and number of sessions. It's labelled "measured on this machine" and changes nothing; Gufo's own
  recommendations still apply.
- If Gufo says "cannot open evaluation data": Gufo 0.40.0 and 0.41.0 on Windows look for their questions at
  `C:\Program Files (x86)\gufo\share\gufo\eval\antirez-ds4.json`, while they are installed in the Gufo folder
  (`share\gufo\eval`). **Copy the questions file there...** copies it after asking; Windows asks for
  administrator rights.

**GPU memory.** The bar on the Run page shows each server's share, other programs and what's free, with a
line at your warning level (90% unless you change it). Starting a server that would pass it asks first, with
the model's expected size (what it used last time on this PC, else its file size).

**Servers other apps started** (Hermes, for example) show under "Other servers" with who started them. "Manage
this server" lets Gufo Manager run it from then on, with the same options; it keeps running. A managed server
can start with Gufo Manager, restart if it stops unexpectedly, and stop when nothing has used it for a while.

**Stop all...** stops every server Gufo Manager runs after one question listing them. Servers other apps started
are asked about separately, so "No" keeps them running. The tray menu has the same.

### Other engines

Gufo Manager can also run models with another program: llama.cpp's llama-server, AMD's Lemonade Server, or any
program with an OpenAI-style API. It never downloads or installs one: you point to a program already on the PC.

1. Settings > **Other engines**: pick llama.cpp, Lemonade or "Custom command", press **Add an engine...** and choose
   its .exe. The command line has `{model}`, `{port}`, `{context}` and `{host}`, filled in for each server; it
   must have `{port}`. An option whose value is left empty (context at the engine's default) is left out.
2. Open a text model's page (Run page, ›) and switch its **Engine** at the top of its Settings (while it's stopped; "Add an engine..." beside it opens step 1). Its
   model can be a GGUF file, a model folder, or for Lemonade a model name from Lemonade's own list. For a split
   model pick any of its parts; picking its vision part (mmproj-*.gguf) uses the model beside it, and for
   llama.cpp the vision part can go along with --mmproj.

The server gets a card like Gufo's: Start/Stop, its log, the status check, restart if it stops unexpectedly,
stop when unused, Test chat and Connect apps. Before it starts, Gufo Manager checks that its port is free and
that the model fits in free GPU memory beside Gufo's servers. The card says "not a Gufo model". Gufo's own
options (speed-up, sessions, hang timeout, prompt cache, quality check) don't apply: put the engine's own
options in its command line or the server's "Extra options". Its problems stay out of "Copy diagnostics", which
is for reports about Gufo, and usage counts from Gufo's logs don't cover it.

## Groups

A group is a named set of models that run together, such as Coding (a text model and embeddings) or Voice (text,
speech to text and text to speech). A model can be in several groups. Groups are cards on the **Run** page: each
shows its models, the GPU memory they need and about how long they take to load, with one button to run it or
switch to it; its "..." menu has Edit, Rename, Duplicate, Export, Start with Gufo Manager, Move and Delete (with
Undo).

- **Switching** stops what isn't in the group, then starts what is. First a short question says what happens
  ("Stops Voice, starts Coding and Embeddings, about 1 minute"). Untick **Ask before switching** (the "..." menu)
  to switch at once; a switch that would cut off a request or pass your GPU memory warning always asks.
- **New group**: **Help me pick** asks what it's for and suggests one of your installed models for each need, with
  the memory that takes and, where you measured them, their speed and quality on this PC. **Copy what's running**
  saves what runs now; **Start empty** opens the editor. **Starter groups** suggest downloads too (see below).
- **When an app asks for one of these models** (in the group's editor) says what happens if it isn't running (start
  it, ask you, or refuse), if it doesn't fit in GPU memory (ask, stop the least recently used, or refuse) and if
  you don't answer. Requests wait in a queue meanwhile. **Wait for my answer** and **Apps may stop models I
  started** are in the "..." menu.
- **Export and import.** A group's file holds its name and each model's run settings, never keys, addresses,
  ports, folders, engines or extra options. Importing starts nothing and can be undone.

### Starter groups

**New group > Starter groups** makes a group for one use when you don't have the models for it yet. It opens the same
window as Help me pick, with that use ticked. Your own models come first; a need none of them can do (you have none of
that type, or none that fits the GPU) gets one to download. Gufo's catalog doesn't say which model suits which use, so
these are Gufo Manager's suggestions, not Gufo's:

| Starter | Models, where you have none |
| --- | --- |
| Chatting, Coding | Text: Qwen4 35B-A3B (Q4) |
| Voice | Text, speech to text: Qwen3-ASR, text to speech: Qwen3-TTS |
| Documents | Text, embeddings: EmbeddingGemma 2, reranker: Qwen3-Reranker 0.6B |
| Images | Image: Qwen-Image 2.1 Turbo |

When the whole group wouldn't fit the GPU with it, or the GPU's memory isn't known yet, the text model is Qwen3.8 27B
(Q4) instead. Change any model, or pick **Leave out** to skip a download. The window says how much is downloaded and
how much space is free. **Create and download** adds the group and queues the downloads on the Models page; nothing
starts by itself, and your other groups and model settings stay as they are. **Undo** takes the group back and stops
its downloads. Until a model is there, the group's card says it isn't downloaded.

## Models

![The Models page, Installed (8): a banner to download the missing files of all eight models, then each model with its type, size and the server that uses it; the Qwen3.8 27B model shows its nickname, "Qwen 27 Main" (sample data in a test copy)](screenshots/models.png)

- **Library** lists every model on this PC, Gufo's and your own, with the servers that use them, and whether newer files are available or files
  are damaged. Each has Update or Download again where needed; its "..." menu has Nickname..., Add an optional
  part (such as a separate MTP file), Check files, Open folder and Remove. Models with the same name (Gufo's Q4 and Q8 builds) show their quantization.
- **What a later Gufo adds.** A model status Gufo Manager doesn't know is shown as "Gufo says: ...". A new type of
  model is labelled "New type" with the Gufo version it came with, and asks once which server type runs it
  (until then text servers offer it; "Pick its server type again" in its "..." menu undoes the choice). New
  draft methods are read from the installed Gufo's help, so they work without a Gufo Manager update.
- **Newer files.** When Gufo pins newer files for an installed model that fits the GPU, **Models** in the
  navigation shows a count, the model comes first with "Update available" and what changes, and the card of each
  server using it offers **Update...** too. You get one Windows notification for each new set of files.
  Updating asks first and downloads only what changed.
- **Get models** lists Gufo's catalog with a search box and a type filter. It says when a model is bigger than
  the GPU's memory. Some run anyway, such as DeepSeek V4.1 Flash: Gufo keeps the dense part in GPU memory and streams the rest
  from the SSD, more slowly, so its row says "Streams from the SSD", and starting it doesn't warn from its file size. One Download button per model; tick optional parts on the model first.
- Downloads run one after another (`gufo model install`), and files are checked (`gufo model verify`) after a
  download and once a month. **Cancel**, beside the progress at the bottom, stops the running task. For a
  download you choose to keep what's downloaded (downloading it again carries on from there) or delete it to free
  the space; a download started outside Gufo Manager can be stopped the same way. A download still waiting has
  **Remove** on its row. Each is written to Activity.
- Each model links to Gufo's quality report where Gufo publishes one. A GGUF file you pick yourself, or options
  you type in "Extra options", are marked "not checked by Gufo's quality reports".
- **Free up disk space...** (in the "..." menu) lists what can go: old Gufo versions kept for rollback,
  downloaded release files, unfinished model downloads (only while none runs), the Hugging Face cache and
  prompt caches of stopped servers. Nothing is ticked; each line says what deleting it means. Installed models
  are never in the list.

### Move to Gufo

A model another engine runs gets **Move to Gufo** when Gufo's own check says it can load the file: Gufo Manager then
runs it with Gufo. **Move back to** its engine, in the row's "..." menu, undoes it.

### Recommended settings

A model's Settings say what Gufo Manager recommends for context, sessions and speed-up on this PC, from its free
GPU memory and your own measurements, and why. Each line has its own **Use**; nothing changes by itself.

### Bring your own model

**Bring your own model** (Models page) runs GGUF models that aren't in Gufo's catalog: a fine-tune, another quant,
a model you downloaded for LM Studio. They're yours: not provided, supported or quality-checked by Gufo, and left
out of Gufo bug reports.

1. **Find models on this PC** looks through your GGUF folder (Settings), LM Studio's models folder, the Hugging
   Face cache (where Unsloth Studio and `huggingface-cli` download to: the HF home in Settings, or
   `%USERPROFILE%\.cache\huggingface`) and the folders you added (it counts the files as it goes; **Cancel** stops
   it), and lists the GGUF models there; **Add** puts one
   on your list. Models from the Hugging Face cache show their name there, such as `unsloth/DeepSeek-V4.1-Flash-1214-GGUF`.
   **Add a folder...** adds one more folder to look in, folders inside it included; **Stop looking here** takes it
   off again (models already on your list stay, and no files are changed). **Add a file...** takes any GGUF on
   disk (any part of a split model). Gufo Manager reads each file's header, not its name: architecture, layers, experts, quant, size,
   trained context, and whether it has its own MTP block.
2. On its card, choose:
   - **Engine**: Gufo, or one of your other engines (Settings > Other engines).
   - **Speed-up**: off, **MTP** (the file's own MTP block; Gufo drafts from it), or **DFlash2** with a drafter
     file. Only drafters made for the model's shape are offered, so a fine-tune of Qwen4 35B-A3B can borrow
     Gufo's own Qwen4 35B-A3B drafter. A drafter made for the base model usually drafts less well for a fine-tune:
     measure it. llama.cpp ignores both.
   - **Vision part**: the mmproj file found beside it, another one, or None.
   - **Samplers**: filled from the file's own recommendation when it has one; type the values from the model's
     page otherwise. Empty means the engine's default. Options typed under a server's Extra options win.
3. It then shows on the Run page under Ready to run, with a setup of its own; **Settings** opens it. Changes
   apply when it next starts.

Gufo runs Qwen3.8 GGUFs only with a chat template it knows. Fine-tunes often change the template; such a file is
flagged "Gufo won't run this file". Run it on llama.cpp instead (Settings > Other engines, then its card's Engine).

"Take it off the list" (the "..." menu) leaves the files where they are.

#### Old Experimental downloads

Versions before 0.55.0 offered tested downloads of models that weren't in Gufo's catalog. The only one, Qwen4
35B-A3B Q8_0, is in Gufo's catalog since Gufo 0.41.0 (qwen4-35b-a3b-q8), so the list is gone. If you downloaded it:

- Servers set up with it keep running, and their card says Gufo has its own build, with **Show it**.
- Once no server uses its files, **Free up disk space...** offers them under "Old Experimental downloads".

**Find duplicate models...** (Models page, "..." menu) looks for the same model file in Gufo's models folder, the
GGUF folder and LM Studio's models folder (size plus three samples). Gufo's own copy, copies a server or your own
model uses, or the first one found are kept and never offered. The others are listed in the clean-up window with
nothing ticked; removing asks first, and each copy is compared byte for byte with the kept one before it goes (if
they differ, it stays). LM Studio no longer lists a copy removed from its folder.

It also lists the **same model in different versions** (for example a Q8_0 in the GGUF folder and Gufo's
UD-Q8_K_XL), matched from each file's header: architecture, layers, experts, trained context and the model's name
or base model. That list is information only: sizes, folders and which servers use each. Nothing is ticked or
removed there; remove the one you don't use the usual way (Models page, Bring your own model, or LM Studio).

## Connections

**Connect > Connections** lists the devices, apps and agents that may use your models. Each has its own key and its
own permission. **Add a connection...** asks what it is, what it may do and with which models:

- **What it may do**: use models that run; also start and stop them; or also make, change and delete groups. A
  connection that edits groups can use only the models it may use itself, and never changes a model's settings.
- **Which models**: some of your groups, or all models. It isn't told about any others.
- A **device** can also be allowed to run tasks (see [Work](#work-agents-and-tasks)), and be limited to one address.

The key shows once, with a QR code for phones; Gufo Manager keeps only its hash, so a lost key is replaced (**New
key...**), not shown again. **Pause** stops one connection at once and **Remove** ends it. Connections aren't part of
settings backups or exported settings.

This page is the one place that says what agents may do. Each row has its own permission, and changing one doesn't
change another. Below the connections are:

- **Existing devices**: the one key every device shared before. **Edit** chooses what those devices may do with the
  [agent tools](#agent-tools-mcp): nothing, see, also start and stop models, or also change groups and model
  settings, and whether the same works as a REST API. Starting, changing and the REST API need **Require a key**
  (Other devices). With that off, this row is **Devices without a key**.
- **Programs without a connection**: any program on this PC that uses the agent tools without a key of its own.
  **Edit** has the same choices (they can always see), the token and the port.
- **Agent tools (MCP)** turns the tools off for every row at once, tasks from devices included. Models still
  work, and programs that start `GufoManager.exe --mcp` still read the saved list of servers.

## Connect apps

On the **Connect** page, **On this PC**. (**Other devices** is the [Gateway](#gateway).)

![Connect apps: a tile for each app (VS Code, Continue, Hermes, GitHub Copilot, OpenCode, Cline, OpenClaw, Unsloth Studio, Other tools), Connected now, and Manual setup with the base URL, model name and API key to copy (sample data)](screenshots/connect-apps.png)

**Set up an app** has a tile per app: VS Code, Continue, Hermes, GitHub Copilot, OpenCode, Cline, OpenClaw,
Unsloth Studio and Other tools. Pick one for its steps: Gufo Manager sets it up for you (**Connect**) or gives you
its settings to paste (**Copy**). **Manual setup** has the base URL (`http://127.0.0.1:<port>/v1`), model name and
API key that any OpenAI-compatible app needs. Copy buttons say "Copied" when they've worked, and work while the
server is stopped too.

- **GitHub Copilot app and Copilot CLI, OpenCode, Cline, OpenClaw** (0.33.0): Copy gives the file each one keeps
  its models in, with the server's real context and a reply limit (a quarter of the context, at most 32,768
  tokens), so the app compacts the conversation before it's full. Copilot needs no GitHub sign-in or plan for
  your own models. OpenClaw's entry also sends the model's earlier reasoning back to it.
  - **Connect** (0.55.0) appears next to Copy when the app is installed (its settings folder exists). It shows the
    entry it will write and where, keeps a copy of the file beside it (`.gufo-backup-<date>`), then adds or
    replaces only Gufo's own entry: other providers, models and settings stay exactly as they were. A file with
    comments, or a shape Gufo Manager doesn't expect, is left alone and the settings go to the clipboard instead.
    The Undo bar puts the file back (unless the app changed it since). Each Connect is in Activity.
- **Copy for Hermes, all roles** and **Copy for Continue, all roles** give a model per role (main model, side
  tasks, embeddings, reranker, speech to text) from the servers running now or from a group.
- **Apps' saved settings** (0.34.0) reads the settings files of the apps above and says, per app, which server
  it uses and whether anything no longer matches: a port with no server, a model name the server doesn't serve
  (Gufo refuses it), a context larger than the server's, or Gufo Manager's tools on an old port. It only reads
  the files, checks every 30 minutes and notifies you when something stops matching. For Copilot, OpenCode, Cline
  and OpenClaw a problem has **Fix...**: Connect with the text server again, with the same preview, copy and Undo.
  - **From Gufo 0.42.0** a server answers only to its served name (for example `Qwen4-35B-A3B`), not the
    catalog id. An app you set up by hand with the catalog id now gets an error: this check lists it as "a model
    name the server doesn't serve"; copy the app's settings again from this page.
- **Connected now** lists programs with a connection open to your servers; **Seen earlier today** the ones that
  left (**Clear** forgets them; the Usage tab's counts stay). Connections are checked every 2 seconds, so a very
  short one can be missed.
- **servers.json** (path on this page) lists every server with its kind, address, model, whether it runs and the
  groups. Agent tools can read it to choose a model themselves. To give apps one address instead, see Gateway.

The **Usage** tab of Monitor shows requests and tokens per program and server, over a day to 90 days. Gufo's log doesn't
say who sent a request, so each one counts for the program connected to that server at the time.

**Your week**, at the top of Usage, sums up this week or last week in a few lines: requests per app, reply speed
against the week before, unexpected stops, updates, disk space, and models with no requests in 30 days. Tick
"Tell me about last week on Mondays" for a notification.

![The Usage page: Your week (2,394 requests, 5.8 million tokens, most from VS Code and Hermes; speed as the week before; no unexpected stops) and Use by app for the last 7 days (sample data)](screenshots/usage.png)

## Gateway

![Connect > Other devices while it's on: its address http://127.0.0.1:41100/v1 with Copy and Turn off, the port, and Other devices: "Let other devices use your models" ticked, This PC's network (none trusted right now), a NetBird range 100.64.0.0/10, and Require a key with the key partly hidden (sample data)](screenshots/gateway.png)

Optional, off until you press **Turn on** on the **Connect** page, **Other devices**. Apps then use one base URL,
`http://127.0.0.1:41100/v1`, and name a model. Gufo Manager passes each request to the Gufo server running that
model, changing only the model name to the one that server answers to.

- It never picks a model on its own: only the setup the app names, by its **name** (shown on its page; rename it
  with **Name...**), or a model's own name for that model's default setup. An unknown or stopped model gets an
  error listing the names that work now. `GET /v1/models` lists the names that work now.
- Answers stream back as they come, and an app hanging up cancels its request. The `X-Gufo-Served-By` header
  names the server that answered.
- It listens on this PC only (unless you let other devices in, below) and stores nothing that's asked or answered. The page lists the last 30 requests
  (names and times only) until Gufo Manager closes; **Clear** empties the list. Quitting while requests are being
  answered asks first.
- The port (41100) can be changed beside **Port**; while requests are being answered it asks first, and the move
  is written to Activity. Servers' own addresses keep working.
- A server that stops while answering ends that answer early; Recent requests shows it as "stopped while
  answering". Requests from web pages, and to another Host, are refused before their body is read.
- An app should keep its connection open until the answer ends: closing its sending side early counts as hanging
  up, which cancels the request (common SDKs don't do this).
- **When a model isn't running** (off by default): tick "Start it when an app asks for it" and a request for a
  stopped server of the group (the active one, or the one you last switched to) starts it and waits. If
  the start would pass your GPU memory warning, the request waits for memory instead, up to the time you set.
  Servers the Gateway started stop again after the time you set unused; yours are never stopped. While it's on,
  the model list apps see (`/v1/models`) includes those stopped models too (`"gufo_running": false`), so an app,
  on a phone for example, can pick one and start it. **Which servers** decides which: those **In the group**
  (the default), or **Any of your servers**, so an app lists and can start every server Gufo Manager runs whose
  model is installed. Servers started outside Gufo Manager are never started.

### Other devices

Other PCs, laptops and phones on your network or your VPN (NetBird, Tailscale, WireGuard and the like) can use the
models running here through the Gateway. Your servers themselves stay on this PC only.

- Tick **Let other devices use your models** under **Other devices** (it asks first). The line under it says
  "Listening on your network" and how many devices are connected now, and the Gateway gets a dot in the sidebar.
- **Who can connect:**
  - **This PC's network**, with the range filled in (such as `192.168.1.0/24`): networks Windows calls Private or
    Domain, up to /16. Public networks (a café's Wi-Fi, a hotspot, often a VPN's adapter) and wider ones are never
    trusted on their own; the page lists them, and you can add one below if you mean it.
  - **Add a network**: a range such as `100.64.0.0/10` (NetBird's and Tailscale's addresses) or `10.8.0.0/24` (a
    WireGuard server's clients), or one address, with an optional label such as "VPN clients". Each shows as a tag
    you can remove. Ranges wider than /8 aren't accepted.
- **Require a key** (on by default, optional): devices send it where their app asks for an API key. **Copy key**
  copies it; **New key...** replaces it (devices with the old one stop getting answers). Programs on this PC never
  need it, and it isn't passed on to the servers or saved in settings files you export.
- **Address to use on the other device** lists each address of this PC that the networks above allow, by adapter
  (such as "Wi-Fi 192.168.1.20" and "NetBird 100.92.1.5"), with its full base URL and Copy, plus this PC's name,
  which keeps working when the router hands out another address (alone, with .local, or with this PC's DNS suffix,
  which may include your VPN's). The list follows network changes (Connect >
  On this PC, Manual setup, links to it). The model is a name from **Names apps can use now**.
- Windows asks whether Gufo Manager may use the network the first time: allow it for the network types you mean.
  If devices on a VPN can't connect, check which network type Windows gave the VPN's adapter, and that Gufo Manager
  is allowed on it.
- If "Start it when an app asks for it" is on, allowed devices can start a stopped server too (of the group, or any of yours, as Which servers says).
- **Agent tools on other devices**: a device with its own connection has what its connection allows. For devices with
  the shared key, choose it on **Connections**, **Existing devices**, **Edit** (nothing by default). Seeing covers servers, models, GPU memory, groups, errors and benchmarks. The address appears with the others,
  ending in `/mcp`, and it takes the same key. Requests
  from other devices are limited to 1 MB and 20 messages, and error excerpts they get leave out file paths and
  command lines.
- **Also start and stop models, and switch groups** (asks first) works for them only while **Require a key** is on.
  What programs on this PC may do makes no difference. The memory check and busy checks apply as on this PC, and
  each action is written to Activity with the device's address, refused ones too. At most 3 such actions go in
  one request.
- **REST API** (other devices, optional): a connection can use it as it is; for the shared key, tick **Also as a REST
  API** in the same window. It always needs the key, sent as `Authorization: Bearer <key>`. `GET /gufo/v1/models` lists the
  models and their setups; `POST /gufo/v1/models/{name}/start` and `/stop` start or stop one (a setup's name, or a
  model's name for its default setup); `POST /gufo/v1/groups/{name}/switch` switches group. Starting, stopping and
  switching work only for a device that may do that, and each is written to Activity
  with the device's address. A refusal answers 403 (not allowed) or 409 (refused, with the reason). Requests from web
  pages are refused, as for the rest of the Gateway. For the shared key with **Also make and change groups and model
  settings** (a connection that may edit gets the group ones only):
  `GET /gufo/v1/groups`; `POST /gufo/v1/groups` with a JSON body (`name`, `setups`, `context`); `PATCH` and
  `DELETE /gufo/v1/groups/{name}`; `POST /gufo/v1/setups` (`from`, `name`); `PATCH` and `DELETE
  /gufo/v1/setups/{name}` (a `PATCH` body takes `name`, `context`, `sessions`, `mtp`, `npu`, `restartOnCrash`,
  `stopWhenIdleMinutes`); `POST /gufo/v1/setups/{name}/default`. They're the group and setup tools of
  [Agent tools](#agent-tools-mcp), with the same limits.
- Requests from a device that isn't allowed, without the key, or sent by a web page are refused (a device that
  isn't allowed is cut off before anything is read). An address typed into a phone's browser gets the same key
  check as an app, so it answers "Unauthorized" without the key: a quick way to see the device can reach this PC. A device that sends a wrong key 5 times within a minute is
  refused for a minute. Other devices get at most 16 connections of their own; Activity gets one line
  a minute with how many and from where. Recent requests shows each device's address, and the Privacy tab in Settings lists
  devices using the Gateway now. Turning it on or off, the networks and new keys are written to Activity.
- **Devices** lists each device that used the Gateway since Gufo Manager started, with its requests and when it
  was last seen (the 50 most recent; blocked ones always stay). **Block** refuses its address whatever key it
  sends; **Unblock** undoes it. Blocking is saved and written to Activity. A device can
  come back with another address, so a new key is still the sure way to cut one off.

## Work: agents and tasks

**Work** shows what your agents do: each task with its steps, the models each step used, its requests and how long
it took. An agent with its own connection can say what it works on with the `report_progress` tool; one that says
nothing has its requests grouped by time. Names and counts are kept, never what was asked or answered.

**Start a task...** gives an agent on this PC a goal, a folder to work in and, if you like, a group whose models
start first. The goal and the answer show on the task until Gufo Manager closes; its name stays in the list. A
task may take an hour at most. **Stop** ends one and **Stop all** ends every one, and quitting Gufo Manager stops
them too.

**Task settings...** (the "..." menu) has what tasks may use:

- **Agents**: Claude Code and Codex, when their own Windows programs (`claude.exe`, `codex.exe`) are found. They
  are allowed as they are then: one that changed since, such as by an update, runs again once you tick it again. They
  use their own permissions and their own choice of model. Codex only reads files unless its settings allow more.
- **Folders**: add only ones you trust. For tasks you start here, Claude Code runs the hooks and tool servers a
  folder's own settings name, without asking. Folders with Gufo's or Gufo Manager's own files can't be added.
- **Let devices start tasks** (off by default): then a device whose connection has **Run tasks with your agents**
  can start one, one at a time and ten an hour at most, choosing from the agents and folders above by name. It can't send a program, an
  option or a path. It works over a VPN (100.64.0.0/10, which NetBird and Tailscale use) only, unless you also
  allow your own network, where the key and the goal travel unencrypted. Turning any of this off, or pausing the
  connection, stops its task. Devices can start Claude Code only: it then gets no tool servers, can't read
  outside the folder (Claude Code 2.1.257 or later), and does only what your own Claude Code settings
  always allow. The folder's own settings don't count, so a task can't give the next one more rights. (Codex could read any file on this PC and use its own tool servers.)
- **Tasks from devices may change files here** (a tick for each folder, off by default): such a task may then change
  and delete files in that folder and its subfolders without asking. Gufo Manager can't undo that, so keep a copy or
  use Git. Claude Code still protects folders such as `.git` and `.claude`, and other commands still need your
  own Claude Code settings to allow them. Taking the tick away stops a task that was started with it.

  While a device's task runs, apps on this PC without a connection can't start, stop or change anything through the agent tools.

Every start and end is in Activity. Devices use the MCP tools `task_choices`, `start_task`, `list_tasks` and
`stop_task`, or `GET /gufo/v1/task-choices`, `GET` and `POST /gufo/v1/tasks` and `POST /gufo/v1/tasks/{id}/stop`.

## Privacy

![The Privacy page: "Only allow requests from this device" ticked, and a privacy check that says the Gateway is open to 100.64.0.0/10 with a key required, every server listens on this PC only, no other device is connected, Windows Firewall is on and prompts and replies stay on this PC (sample data)](screenshots/privacy.png)

- **Only allow requests from this device** (on by default): servers listen only on this PC (127.0.0.1), whatever a
  server's address or extra options say. Turning it off asks first, and only servers that ask for a network
  address then accept other devices, after their next start. Gufo servers have no password.
- The Gateway's **Other devices** setting is separate: it lets devices you choose use your models through the
  Gateway while the servers stay on this PC, and the privacy check says so.
- **Privacy check** only reads, and changes nothing: the address each server listens on, whether another device is
  connected now, Windows Firewall's settings for the networks this PC is on, Gufo Manager's own addresses, agent
  tools without a token, and what Gufo Manager sends over the internet (update checks, when they're on). Your
  prompts and replies stay on this PC.

## Agent tools (MCP)

Agent tools that speak MCP (Claude Code, GitHub Copilot in VS Code, the Copilot app and Copilot CLI, Hermes,
Continue, LM Studio) can connect to Gufo Manager itself, at `http://127.0.0.1:41180/mcp` (this PC only) or by
starting `GufoManager.exe --mcp`. Connect apps has copy buttons for each tool, and "Add to Copilot..." and
"Add to Hermes..." write the setting after asking (keeping a copy of the file first). LM Studio gets the tools
only: it can't load Gufo's models. Apps on other devices (a phone's chat app, another PC) reach the same tools
through the Gateway at its address ending in `/mcp`, once you allow it: see [Gateway](#gateway), Other devices.

What each caller may do is on **Connect > Connections**: a connection has its own permission, and so have **Programs
without a connection** and **Existing devices**. See [Connections](#connections).

- **Read tools**, always on: `list_models` (every model and its setups, with whether they run), `memory_use`,
  `list_groups` (each group's setups, memory and load time, and what a switch would stop and start), and (0.33.0) `recent_errors` (why a
  server stopped, in plain words, and its last errors), `benchmark_results` (your speed and quality runs),
  `model_updates` (pending model updates) and `settings_advice` (context and sessions advice from usage). They
  only read; they need Gufo Manager running.
- **Control tools**, off until you allow them there: `start_model` and `stop_model` (a setup's nickname, or
  a model's name for its default setup) and `switch_group`.
  Even then Gufo Manager refuses servers other apps started, busy servers, and starts that would pass the GPU
  memory warning, and shows a notification when an agent does something.
- **Group and setup tools**, off until you allow **Also make and change groups and model settings** (a connection that
  may edit groups gets the group tools only): `create_group`, `edit_group` (name, setups, context per setup), `delete_group`,
  `add_setup` (a copy of a setup with its own name), `edit_setup`, `delete_setup` and `set_default_setup`. An agent
  can change a setup's name, context, sessions, MTP, NPU, restart on crash and idle stop, never its engine, extra
  options, paths, folders or port, and never while it runs. Names follow the same rules as in the app. At most 3
  changes go in one request; each is written to Activity (refused ones too) and can be undone in Gufo Manager.
- **MCP token** (0.44.0), for programs without a connection: letting them start models also ticks **Only with the
  token**. Apps set up from Connect apps get the token; others can read but not control. **Copy token** gives it for an app set up by hand
  (`Authorization: Bearer <token>`); **New token...** replaces it, so apps with the old one lose control
  until set up again. If the token is required but missing, control is refused until Gufo Manager makes a new one.
  Changing what they may do is written to Activity. The token is stored in plain text in
  settings.json, like your other settings: it keeps other apps from controlling servers by accident or from a web
  page, not from a program already running as you, which could read the file.

## Monitor

- **Live**: what each running model does now, and GPU memory.
- **Requests**: each request's app, model, time and whether it failed, never what was asked or answered.
- **Speed**: every speed measurement and quality check run on this PC, for all models. Tick a run to see it, two to
  compare, and filter by model. Measure a model on its own page (Run, ›, Benchmarks), where **See its runs** opens
  this page filtered to it.
- **Usage**: requests and tokens per app, and Your week.
- **Hardware**: see [Hardware](#hardware-power-and-heat).
- **Activity**: what Gufo Manager did, newest first: starts, stops, crashes, updates, group switches, settings
  changes, tasks and apps connecting. Show all or only problems, search, **Copy** what's shown, or **Clear...**
  (Undo brings it back).

## Updates

Updates are in **Settings > Updates**. A dot on Settings in the sidebar means one is ready.

![The Settings > Updates: Gufo 0.42.0 with Check now, Release page and Stay on this version, all servers' options working with it; the known-good setup with Mark as known good; and previous versions kept for rollback (sample data)](screenshots/updates.png)

**Gufo.** Settings > Updates checks Gufo's GitHub releases. An update is downloaded, its SHA-256 checked, tested
in a staging folder, then swapped in; servers restart afterwards. The previous version is kept for rollback.

- **What changed for you**: the release notes show first the lines that mention an option your servers pass,
  one of their models or a kind of server you run. "Show all notes" shows the rest. Breaking changes that
  mention your options are listed apart, so you check them before updating.
- **Stay on this version** pins Gufo; **Install tonight...** installs at 3:00 once nothing uses the servers.
- **After an update**, Gufo Manager measures the text server's speed again (Settings > Updates, on by
  default). If it got clearly slower with the same setup, a banner offers to roll back.
- **After an AMD driver update**, the same check runs once the text server is running (if it was measured on this
  Gufo with the old driver). The change goes into Activity, and a clear slowdown gets a notice with the old and new
  numbers. Gufo Manager can't put the old driver back; AMD's website has it. Every speed measurement records the
  driver (Benchmarks shows it, and comparing two runs on different drivers says so).
- **What changed from Gufo X to Y**: after Gufo is updated, by Gufo Manager or any other way, the page
  compares the new Gufo's model list and server help with the version before. It lists new and removed models,
  new model types, new draft methods and new or removed server options. An option your servers pass that the
  new Gufo no longer lists comes first, with a notification. Dismiss hides the card until the next version.
- **Known-good setup** (0.35.0): when everything works as you want, press **Mark as known good**. It keeps the
  settings, the Gufo version and which model files are installed. **Return to known good...** lists what changed
  since and puts back the settings and, when that version is among the previous versions kept, Gufo. Models can't
  be put back (Gufo keeps only each model's current files), so it names the ones that changed.
- **Previous versions** lists the kept versions with Roll back.
- Server options are checked against the new Gufo's `--help`, so an option it dropped shows before a start
  fails.

**Gufo Manager** (0.17.0 and later) checks its own releases once a day and says when one is out; **Check now** on
Settings > Updates checks for both Gufo and Gufo Manager (0.31.1 and later). "Download and
install" checks the setup against its published SHA-256, then upgrades in place; servers keep running and
settings are backed up first. It never installs anything without asking.

## Blind A/B test

In Test chat, when two text servers run, tick **Blind** next to **Compare**. Both answers arrive at the same time
as "Answer A" and "Answer B", in a random order and without names, tokens or time, so only the text can be judged.
Pick **A**, **B** or **About the same** to see which server gave which; Test chat counts the votes for this
session. A model that shows its reasoning and one that doesn't can still be told apart by that.

## Why is it slow?

On a text server's **Benchmarks** tab (or its card's **...** menu, or Ctrl+K), **Why is it slow?** reads what's
going on now and lists likely reasons, most likely first, each with what to do:

- the GPU is hot (90 °C or more) and slows itself down; the PC is on battery or set to best power efficiency;
- other programs are keeping the GPU busy;
- the server holds more memory than the GPU has to itself, so part of it sits in slower shared memory; GPU memory
  is past your warning;
- it's answering several requests at once; the last request filled most of the context;
- the model's speed-up is off; the last speed measurement was slower because of heat or power.

"What was checked" lists every reading, including the AMD driver version. It only reads: nothing is changed.

## Hardware: power and heat

The **Hardware** tab of Monitor reads the AMD GPU's temperature, power, clock and use through AMD's own monitoring library
(ADLX, installed with the AMD driver), read-only, every 2 seconds while the page shows. If the library is missing
or a version Gufo Manager doesn't know, the page says so and shows no readings.

**Power modes**: Gufo Manager never changes the power mode. Switch it in Armoury Crate (or with Fn+F5), pick the
same mode on the page (the first pick is a guess from Windows' power mode, and says so), then **Measure this
mode**: the text server answers the speed test's short prompt 4 times (about 20 seconds). Measure two or more
modes to see what each one costs in power and heat, and which one gives the most tokens per watt. The text server
must be running; the page has a Start button when it isn't.

During a speed test the GPU's power and heat are recorded too. If the GPU gets hot, the result says so; nothing
is slowed down or stopped because of heat.

## Settings and Help

There's one view with every option: rarely used ones are folded away (a server's Advanced options, Settings'
Folders, Updates, Other engines and GPU memory split) or behind an ⓘ, never hidden. (0.47.0 to 0.59.1 had a
Simple/Advanced switch; 0.59.2 removed it.)

- **Theme** (Settings, General): **Same as Windows**, **Light** or **Dark**, applied at once. The window uses
  Windows 11's Mica Alt material, with the pages on a layer as in Windows' own Settings; Windows 10, or Windows 11
  with transparency effects off, gives a solid background.
- **Settings**: folders, starting with Windows, closing to the notification area, notifications, the GPU memory
  warning, keeping the PC awake and update checks. Changes save as you make
  them (0.41.1). The file is `%LOCALAPPDATA%\GufoManager\settings.json`. Before 0.55.0 it was in
  `%APPDATA%\GufoManager`, which can roam to other PCs; 0.55.0 copies it once (Activity says so) and leaves the old
  file as it was, for an older version after a downgrade. Changes made since aren't in that old file.
  - **GPU memory split** (PCs with unified memory, such as Strix Halo) shows how memory is shared between the GPU
    and Windows, and whether that suits your servers, from what each used when it last ran here. It may suggest a
    smaller GPU share to give Windows more, or a larger one when servers spill into Windows' share. Gufo Manager
    never changes it: that's AMD Software, the BIOS or Armoury Crate, after a restart. Reports that a small GPU
    share is faster come from Linux; on Windows the GPU can borrow only half of Windows' share.
  - **Stop the servers when I quit**: Quit then says how many servers run and offers **Quit, keep servers
    running** for this time. Quitting while a download or another model task runs asks first too.
  - **Start with Windows** starts Gufo Manager in the notification area. The servers that start
    automatically then wait 60 seconds (0 to 600), so signing in isn't slowed down. With **Only when plugged
    in**, on battery they wait until the PC is plugged in. Starting a server by hand is never held back.
  - What agents may do isn't here: see [Connections](#connections).
  - **Restore a backup...** (under Updates): the settings and records are backed up on the first start of
    each new version (the last 5 are kept); pick one to go back to it.
- **Your settings** (at the end of Settings > Options): save them to a file, load them from one, or open the
  settings folder.
- **Help**: **Troubleshoot** (Check this PC, which runs `gufo diagnose` again; Copy diagnostics for bug reports, with
  your user name, tokens and this PC's ids removed; the setup summary; the terminal environment), Find a command,
  the guide, shortcuts and About.
- **Accessibility**: Windows contrast themes, keyboard navigation and screen readers work throughout; every
  control has a name a screen reader reads.

![The Settings page: General (Start with Windows, Keep running when I close the window, notifications, Ask before changes that can be undone, and Theme: Same as Windows), GPU memory and sleep, Agent tools (MCP) with Port and token, and folded sections for Folders, Updates, Other engines and GPU memory split (sample data)](screenshots/settings.png)

## Moving to a new PC

1. On the old PC: **Settings, Save to a file...** (under Your settings) Your settings, servers and folders are always saved. You
   can also include which apps are connected (ticked). The file lists your models but holds no model files, no
   paths of apps' own files and no MCP token.
2. On the new PC: install Gufo and Gufo Manager, then **Settings, Load from a file...** Before anything
   changes, a window shows:
   - **Models the other PC had**, ticked to download, with the total. The button says how much it will download
     ("Load and download 77.7 GB"); untick models to load the settings only. Models you added yourself are looked
     for again in this PC's folders.
   - **What changes** in the settings, and **folders that stay as they are here**: those that aren't on this PC, and
     Gufo's own folder, which a file never changes (pick another if your files are elsewhere).
   - **To do by hand**: apps to set up again on Connect, and anything else Gufo Manager can't do for you.
3. Your current settings are saved first (Settings, Restore a backup... goes back to them), and the load is
   written to Activity. What agents may do stays as this PC has it: a file never allows more.
   Where Gufo updates come from and the programs of your other engines stay as they are here too; an engine this PC
   doesn't have is added without its program, for you to pick in Settings > Other engines.

## Undo

Changes that can be taken back exactly happen without a question: deleting or changing a group, putting a
server's options back to Gufo's defaults, clearing usage, removing an engine, no longer managing a server. A bar at
the bottom of the window says what changed, with **Undo** (or Ctrl+Z, when you're not typing in a box) for 15
seconds; a newer change replaces the offer. Activity lists both the change and the undo. Anything that deletes
files, downloads, starts or stops servers, or touches other apps still asks first. To be asked every time instead,
tick **Ask before changes that can be undone** in Settings.

## Finding things

Press **Ctrl+K** anywhere (or "Find a command (Ctrl+K)..." on the Help page) and type a few letters: a page, a
model to start, stop or show, a group to switch to, a group of settings, or any action
that doesn't need a row picked first: Stop all, measure speed, suggest settings, restart the text server, copy
an address or an MCP setting, update all models, update Gufo, export or import settings, free up disk space,
check this PC, copy diagnostics and more. Enter runs it; actions still ask first as they always do.
**Ctrl+F** goes to the search box of the page shown (Models, a server's log), and **Ctrl+,** opens Settings.

## Where things are

- **Settings**: `%LOCALAPPDATA%\GufoManager\settings.json`. Help > Your settings > **Save to a file...** makes a
  copy; load it on a new PC to move there ([Moving to a new PC](#moving-to-a-new-pc)).
- **Gufo Manager's own files**, in `%LOCALAPPDATA%\GufoManager`: its error log (`errors.log`, which also notes when
  a previous run didn't close normally; Copy diagnostics includes it), the Activity list (`activity.jsonl`), speed
  history, model checks, and settings backups in `backups`.
- **Server logs, your own GGUF files and the prompt cache**: the folders on the Settings page (on a new install,
  under `%LOCALAPPDATA%\GufoManager`).
- **`servers.json`**, every server for agent tools to read: its path is on Connect apps (it stays in
  `%APPDATA%\GufoManager`).
- **Gufo, its models and the Hugging Face cache** follow Gufo: `GUFO_MODELS_DIR` and `HF_HOME` if they're set,
  otherwise `%LOCALAPPDATA%\gufo\models` and `%USERPROFILE%\.cache\huggingface`. Uninstalling Gufo Manager never
  removes them.

## Troubleshooting

- **A server stopped by itself.** Its card says why, read from the end of its log: the GPU ran out of memory,
  the graphics driver reset the GPU, its model isn't installed or its files are damaged, another program holds
  its port, Gufo didn't accept an option, or Gufo stopped with an internal error. It also says what to try, and
  the log line it read shows when you point at the text. The notification and the Activity list say the same.
- **A server won't start.** Its Log tab usually says why. A port held by another program is named in the
  message. "Check server options" (Settings > Updates, under "...") names options the installed Gufo doesn't know.
- **"This PC isn't supported"** comes from `gufo diagnose`: Gufo needs an AMD Strix Halo GPU (gfx1151) and a
  recent driver. Help > Troubleshoot > Check this PC runs it again after a driver update.
- **An update made things worse.** Updates > Previous versions > Roll back. For Gufo Manager's own settings:
  Settings > Updates > Restore a backup. If you marked a known-good setup, Updates > Return to known good puts
  both back.
- **Asking for help.** Help > Copy diagnostics, then paste it into an issue. Check it first; your user name and
  tokens are already replaced.
- **Trying things safely.** Start a copy with `GUFOMANAGER_TEST_ROOT` set to an empty folder: its settings and
  logs go there, and your real setup is left alone.

### Why a server stopped

When a server stops by itself, its card names the cause and has a **What this means** link to the matching part
below (on GitHub, in your browser, for the version you have installed). Pointing at the card's text shows the log line the cause was read from.

#### Its port is in use

Another program (often another server, or a second copy of one) holds the port. Change the port in the server's
settings, or stop the program that holds it: the Run page also lists servers other apps started.

#### Gufo didn't accept an option

An option in the server's **Extra options** is misspelled or doesn't exist in the installed Gufo. Updates > "..." >
**Check server options** names the ones the installed Gufo doesn't know. Removing them from Extra options fixes it.

#### Gufo doesn't run this file

Some model families (Qwen3.8) run on Gufo only with a chat template Gufo knows, and fine-tunes often change it. Run
the file on llama.cpp instead: choose the engine on its card in Models > Bring your own model (Settings > Other
engines adds one). Gufo Manager doesn't download or install engines itself.

#### Its model is missing or damaged

The model isn't installed, or one of its files is missing or doesn't match Gufo's checksum (an interrupted copy or
download). **Check the model's files** on the card runs `gufo model verify`; a damaged part is downloaded again.
A model that isn't installed can be downloaded on the Models page, or the server pointed at another model.

#### The graphics driver reset the GPU

Windows reset the GPU while the model was working (a driver timeout or fault). Start the server again. If it keeps
happening, update the AMD graphics driver, or go back to the one that worked; Hardware shows the driver version
and the GPU's heat, which can also lead to resets.

#### The GPU ran out of memory

The model, its context and its sessions didn't fit in the GPU's memory next to what else was using it. Stop
another server, or lower the context or sessions in the server's settings. The GPU memory card shows what uses it,
and **Why is it slow?** on the Benchmarks tab shows memory that spilled into shared memory.

#### Gufo stopped with an internal error

Gufo hit a bug it couldn't recover from. Start it again. If it keeps happening, check Settings > Updates for a newer
Gufo, and Help > Copy diagnostics gives what an issue report needs.

#### Something asked it to shut down

Another program or a command typed elsewhere stopped it. If that's expected, untick **Restart if it stops** in
the server's settings so it isn't treated as a crash.

#### It ended without a reason

The log has no cause, or only an error Gufo Manager doesn't recognize (the card quotes it). Windows may have
stopped it, for example when the PC was low on memory. Start it again; the server's Log tab shows its last lines.
