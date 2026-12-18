# Contributing to Gufo Manager

Thanks for helping. Gufo Manager is a small Windows app with a few firm rules, so please read this first.

## Before you start

- **Bugs:** open an issue with the bug report form. "Copy diagnostics" (Help) gives the details without your
  user name or tokens.
- **Security problems:** don't open an issue; see [SECURITY.md](SECURITY.md).
- **New features:** open an issue first to talk it through. The planned work is in [ROADMAP.md](ROADMAP.md).

## What every change keeps

- **No clutter.** Each page shows the few things most people need; the rest sits behind a fold, the "..." menu
  or ⓘ. A new feature gets its own page or tab rather than crowding an old one.
- **Nothing happens behind your back.** Anything Gufo Manager changes on its own can be undone or comes with a
  backup, can be turned off, and is written to Activity.
- **Gufo Manager never downloads or installs an engine by itself,** and never picks a model for you.
- **Plain words.** Say what happens, not how it's built.

## Building and testing

Needs the .NET 10 SDK.

```powershell
dotnet build GufoManager.sln -c Release
dotnet test tests\GufoManager.Tests
```

Warnings fail the build (`Directory.Build.props`): fix them, or suppress one with a comment that says why.
The UI tests in `tests\GufoManager.UiTests` start the built app; CI runs them on every pull request and saves
pictures of each page in light and dark, which are worth a look when you change the GUI. To run them yourself, set
`GUFOMANAGER_UI_EXE` to a built copy in a short folder path. `SmallWindowTests` resizes the window to 1280x752 and
1280x672 layout units and fails on controls cut off at the right or on top of each other.

`dotnet publish src\GufoManager.App -c Release -o publish` builds a copy you can run from `publish\`. Don't
publish straight over a copy the setup installed in `%LOCALAPPDATA%\Programs\GufoManager`; to rebuild and
reinstall yours, run this from the repository folder in your own terminal (not from an app that redirects
AppData, such as a Claude session):

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\reinstall.ps1
```

It builds first (a failed build changes nothing), closes Gufo Manager (Gufo servers keep running), copies the new
build in and starts it again. To try things without touching your setup, start any copy with
`GUFOMANAGER_TEST_ROOT` set to an empty folder.

### Where the code is

- `src/GufoManager.Core`: everything that doesn't need a window (Gufo's CLI, servers, models, updates,
  settings), covered by `tests/GufoManager.Tests`.
- `src/GufoManager.App`: the WPF app (Fluent theme with Mica Alt).
- `tests/FakeGufo`: a stand-in gufo.exe that answers from recorded Gufo output, for tests and demo copies.
- `installer/`: the setup program (Inno Setup). The Release workflow builds releases when a `v*` tag is pushed.
- New Gufo releases are checked with [docs/gufo-compatibility.md](docs/gufo-compatibility.md).

## Pull requests

- Work on a branch and open a pull request to `main`. `main` only changes through pull requests that pass CI.
- Add a line to [CHANGELOG.md](CHANGELOG.md) under the next version, written for users.
- Add or update tests for what you change.
- Update the README or [docs/guide.md](docs/guide.md) when something you can see changes.
- By contributing you agree that your work is released under the repository's [license](LICENSE).
