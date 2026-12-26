# Security policy

Gufo Manager is an unofficial, community-made Windows app for [Gufo](https://github.com/gufo-org/gufo).
Problems in Gufo itself belong to the Gufo project.

## Reporting a vulnerability

Please report privately: on this repository's **Security** tab choose **Report a vulnerability**.
Don't open a public issue for a security problem. Say what you found, how to reproduce it, and the Gufo
Manager version (Help → About, or "Copy diagnostics", which leaves out your user name and tokens).

You will get a reply as soon as possible; fixes ship as a new release, with the report credited if you like.

## In scope

- The MCP endpoint (`127.0.0.1:41180/mcp`, and `GufoManager.exe --mcp`): its Host and Origin checks, the
  control tools being off until turned on, and anything that reaches it from outside this PC.
- The Gateway (`127.0.0.1:41100`): the same Host and Origin checks, and its routing to your servers. With
  **Other devices** on (0.61.0, off by default), also its checks of requests from other devices: the allowed
  networks, the optional key, Host, and refusing requests sent by web pages.
- The installer (setup.exe) and the ZIP: what they install, where, and with which rights.
- Updates: Gufo updates (download, SHA-256 checks, staging, rollback) and Gufo Manager's own update check.
- The configs Gufo Manager writes for other apps (VS Code, Hermes, Continue) and its own files
  (settings.json, servers.json, logs, diagnostics): anything that leaks a secret or lets another program
  change what Gufo Manager runs.

## By design

Both endpoints listen on this PC only (127.0.0.1) and refuse web pages, unless you turn on the Gateway's
**Other devices**. Other programs on this PC can:

- use the Gateway, like any local model server (programs on this PC never need its key);
- use the MCP read tools (status, models, usage). The control tools are off for them until you allow them, and then
  need the MCP token unless you took that away.

What agents may do is set in one place, **Connect > Connections**, for each caller apart: a connection has its own
permission; programs on this PC without a connection have theirs (`McpControl`, `McpManage`); and devices with the
shared key have theirs (`GatewayMcp`, `GatewayMcpControl`, `GatewayManage`, `GatewayRest`). None of them changes
another. **Agent tools (MCP)** there turns the tools off for all of them. Older settings tied what those devices
could do to what programs on this PC could; when they're first read, whatever was ticked but not in effect because of
that is turned off, so no caller gets more than it had (`AgentAccess.Migrate`).

With **Other devices** on, the Gateway also listens on this PC's network addresses. A device may use it only when
its address is in this PC's own networks (Private or Domain in Windows, at most /16; Public networks are never
trusted on their own) or a range you added, and, when **Require a key** is on (the default), when it sends the
Gateway's key. Requests web pages send (with an Origin or Sec-Fetch header) are refused; over plain HTTP a browser
sends neither for an address typed in, so that gets the key check like any app, and a page can't read the answer. An allowed device can use every model that's running, and start
a stopped server of the task profile (or any of Gufo Manager's servers, with **Any of your servers**) if "Start it
when an app asks for it" is on, like a program on this PC. With
agent tools allowed for the shared key (**Existing devices**, off by default), such a device can also POST MCP requests
to the Gateway's `/mcp`: the control tools (start, stop, switch group) aren't listed for it and are refused even with the
MCP token, unless you allow those too (off by default, confirmed when turned
on). That takes effect only while the Gateway asks for its key and one is set; the
Gateway's key then stands in for the MCP token. Every control call, refused ones included, is written to Activity
with the device's address and its own result, from inside the MCP dispatcher, batches included. From other devices
an MCP request is at most 1 MB (checked while reading), 20 messages a batch and 3 control calls; every answer
to them, refusals and errors included, passes through one filter (`McpRedact`, 0.65.3; before that, only
`recent_errors` and `list_servers` did): full file paths (with a drive or a network share, written with \ or, from
0.67.1, /) become the file's name, command lines are left out, and so is
your user name in free text. Names you gave setups and profiles stay, because the device needs them. After 5 wrong keys within a minute, the Gateway
refuses that address for a minute (429). The MCP endpoint itself stays on 127.0.0.1. The REST API (`/gufo/v1`, off by default for the shared key, never without the tools) turns each request into the same MCP tool call through the same dispatcher, so it has the same name rule, control gate, redaction and Activity lines; it always needs the key (also to read), refuses web pages the same way, answers only other devices, and reads at most 1 MB. Control results and failures sent to other devices go through `McpRedact` too. Creating, editing and deleting profiles and setups (`create_profile` ... `set_default_setup`, and the REST routes under `/gufo/v1/profiles` and `/gufo/v1/setups`) needs its own permission: `McpManage` (on top of `McpControl`) for programs on this PC, `GatewayManage` (on top of `GatewayMcpControl`, in effect only with the key) for devices with the shared key; a connection never changes setups. Both are off by default, confirmed when turned on, and never taken from an imported settings file. Those tools change only a setup's name and safe settings (context, sessions, MTP, NPU, restart on crash, idle stop: `SetupEdits`), never its engine, extra options, paths, folders, port, keys or network, never a running setup, at most 3 a request, and at most 100 profiles and 200 setups in all; each is written to Activity, refused ones too, and Undo puts back only what that change changed. Names with control, format (bidi, zero-width) or line-break characters are refused, and anything a caller sent is shown in Activity and Recent requests with such characters escaped and cut to length (`SafeText`). A REST body with a key given twice gets 400. The
Gufo servers themselves keep listening on 127.0.0.1. Other devices get at most 16 connections of their own, and a
device that isn't allowed is turned away before anything is read. An address blocked under Connect > Other devices (0.65.0) is refused
whatever key it sends. Blocking is by exact address: a device can come back with another
one (a new Wi-Fi or VPN address), so making a new key is the sure way to cut a device off. Blocked addresses aren't
put in a saved settings file. The wrong-key limit counts IPv6 addresses per /64, so on a home network, where every
device shares one /64, five wrong keys from one IPv6 device hold back the others for that minute too. A right key clears the count only when
all the wrong ones came from that same address (0.65.3). When a request can't be routed, another device is told only
that the model isn't available, not which servers and profiles there are.

Loading a settings file never changes who may come in, what agent tools may do, where Gufo updates come from, which
programs other engines run (both from 0.65.3) or which folder gufo.exe runs from (0.67.1): those stay as this PC has
them, and the Load window says so. The Gufo folder changes only when you pick another one in that window.

Each endpoint serves at most 32 connections at once and refuses large requests (MCP 1 MB, Gateway 100 MB),
so a local program can't tie it up.

## Out of scope

- Gufo and the models it serves.
- A server you chose to expose on the network (`--host`); Gufo has no API key support.
- The SmartScreen "unknown publisher" warning: builds aren't code-signed yet.

## Supported versions

Only the latest release gets fixes.
