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
- The installer (setup.exe) and the ZIP: what they install, where, and with which rights.
- Updates: Gufo updates (download, SHA-256 checks, staging, rollback) and Gufo Manager's own update check.
- The configs Gufo Manager writes for other apps (VS Code, Hermes, Continue) and its own files
  (settings.json, servers.json, logs, diagnostics): anything that leaks a secret or lets another program
  change what Gufo Manager runs.

## Out of scope

- Gufo and the models it serves.
- A server you chose to expose on the network (`--host`); Gufo has no API key support.
- The SmartScreen "unknown publisher" warning: builds aren't code-signed yet.

## Supported versions

Only the latest release gets fixes.
