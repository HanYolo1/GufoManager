# Checking a new Gufo release

Gufo Manager runs Gufo's own commands and reads its output: `--version`, the `--help` of `gufo serve` and each
server kind, `gufo model list --json`, and the server logs. When a Gufo release changes one of these, the
contract tests (`tests/GufoManager.Tests/GufoContractTests.cs`) should fail before users notice. This is the
routine for each new Gufo release.

## 1. Read the release notes

Check Gufo's release notes for changes to:

- server options (`gufo serve <kind> --help`): renamed, removed, or with new defaults;
- server kinds (a new `gufo serve` subcommand, or one removed);
- the model catalog (`gufo model list --json`: new fields, renamed ids, components);
- log lines Gufo Manager reads (`event=load_completed`, `request=... event=completed`, `prompt_tokens`,
  `generated_tokens`, `decode_tps`);
- `gufo diagnose`, `gufo model install/verify/update`, the release ZIP's layout;
- `gufo eval`: its options, its progress lines (`[3/20] Source/id: passed (stop)`), the `--output` schema (`gufo.eval-result.v1`) and where it looks for its questions file.

Breaking changes go first. Gufo Manager already lists the ones that mention options a user's servers pass.

## 2. Record the new output

With the new Gufo installed (or unpacked into a folder of its own):

```powershell
powershell -ExecutionPolicy Bypass -File scripts\record-gufo-fixtures.ps1 -Gufo C:\path\to\gufo.exe
```

The script is read-only: it runs only `--version`, the help texts and `model list --json`, and never starts a
server, downloads a model or changes Gufo's files. It writes `tests\GufoManager.Tests\Fixtures\gufo-<version>\`
with your user folder and user name replaced.

For the log format, start a text server once with the new Gufo (from Gufo Manager is fine), send one message in
the test chat, and record its log too. For `gufo eval`, record a 3-question run against that server as `eval-result.json` and its output as `eval-output.txt` (replace the output path in the last line with `<output>`):

```powershell
gufo eval --base-url http://127.0.0.1:8080/v1 --questions 3 --greedy --output eval-result.json
```

And the log:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\record-gufo-fixtures.ps1 -Gufo C:\path\to\gufo.exe -TextLog <the text server's log file>
```

The server's Log page has "Open the logs folder" (the folder icon); the text server's log is the one named after it. **Read every recorded file** before
committing it: no personal paths, names, tokens or machine ids should be left.

## 3. Run the tests against it

1. Add the version to `Versions` in `tests/GufoManager.Tests/GufoContractTests.cs` (keep the older ones).
2. Run `dotnet test tests\GufoManager.Tests`.
3. A failure names what changed: an option gone from a kind's help, a kind missing, a catalog field the app
   reads, a log line it can't parse. Fix Gufo Manager (`ServerArgs`, `ModelCatalog`, `GufoLog`...) so both the
   old and the new version pass, unless the old one no longer needs supporting.
4. To make the UI smoke tests' stand-in Gufo answer like the new version, point `tests/FakeGufo/FakeGufo.csproj`
   at the new folder.

## 4. Try it in a test copy

Start a test copy (`GUFOMANAGER_TEST_ROOT` set to an empty folder) pointed at the new Gufo and check: the Updates
page reads its version and notes, "Check server options" (under "...") finds nothing unknown, each kind of server starts, the
log page colours and filters its lines, on the Benchmarks sub-page "Measure speed" works and a 20-question quality check runs, and the Models page lists the catalog.

Then test each experimental model again with the new Gufo, as in [experimental-models.md](experimental-models.md).
Update its `testedWith`, or remove the entry if it no longer loads. If Gufo's catalog now has the same model,
remove the experimental entry too.

## 5. Record it

- README: update "Tested with Gufo ..." under Requirements.
- CHANGELOG: a line such as "Checked against Gufo 0.41.0", with any fixes.
- If a Gufo change needs users to do something, say so in the release notes.
