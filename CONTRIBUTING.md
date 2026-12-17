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
pictures of each page in light and dark, which are worth a look when you change the GUI.

## Pull requests

- Work on a branch and open a pull request to `main`. `main` only changes through pull requests that pass CI.
- Add a line to [CHANGELOG.md](CHANGELOG.md) under the next version, written for users.
- Add or update tests for what you change.
- Update the README or [docs/guide.md](docs/guide.md) when something you can see changes.
- By contributing you agree that your work is released under the repository's [license](LICENSE).
