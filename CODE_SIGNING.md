# Code signing policy

Gufo Manager is applying to [SignPath Foundation](https://signpath.org) for free code signing for open source
projects. Releases are not signed yet; Windows SmartScreen shows "unknown publisher" until they are.

Once SignPath Foundation accepts the project:

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by
[SignPath Foundation](https://signpath.org).

The certificate is issued to SignPath Foundation, so signed files name **SignPath Foundation** as the
publisher, not this project or its maintainer.

## What gets signed

Only files from this repository's [GitHub releases](https://github.com/HanYolo1/GufoManager/releases):

- `GufoManager.exe`, the app.
- `GufoManager-vX.Y.Z-setup.exe`, the setup program, and the uninstaller it installs.

Nothing else is signed with this certificate: no files from other projects, and no builds made outside the
release workflow. Each file's product name is "Gufo Manager" and its version is the release's version.

## How releases are built

- Releases are built only by the [release workflow](.github/workflows/release.yml) on GitHub Actions, from the
  public source at a tagged commit (`v*`). The workflow runs the tests, publishes the app and builds the setup
  program.
- Nothing is built or signed on a personal PC.
- Every signing request is approved by hand before it's signed.

## Team roles

Gufo Manager has one maintainer.

- Committers and reviewers: [HanYolo1](https://github.com/HanYolo1). Changes reach `main` through pull
  requests that must pass CI (build, tests and CodeQL); pull requests from anyone else are reviewed by
  HanYolo1 before merging.
- Approvers: [HanYolo1](https://github.com/HanYolo1), the repository owner.

Team members use multi-factor authentication for GitHub and SignPath.

## Privacy policy

Gufo Manager collects no data about you and has no telemetry. It contacts other systems only for these
things:

- **GitHub**, to check for and download new versions of Gufo and Gufo Manager. Checking at startup can be
  turned off in Settings.
- **Hugging Face**, to download an experimental model when you choose to install one.

Gufo, which Gufo Manager runs, downloads the models you ask it for; see [Gufo](https://github.com/gufo-org/gufo)
for what it does. The servers Gufo Manager starts, and its MCP server, listen on this PC (127.0.0.1) unless you
choose otherwise. GitHub's and Hugging Face's own privacy policies apply to those downloads.

## Reporting a problem

See the [security policy](SECURITY.md). To report a signed file that breaks SignPath Foundation's
[code of conduct](https://signpath.org/terms), write to support@signpath.io.
