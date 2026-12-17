using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace GufoManager.Core.Servers;

/// <summary>One question of a quality check: what Gufo's grader said about the server's answer.</summary>
public sealed record EvalCase(
    int Index, string Source, string CaseId, string Kind, string Question, string? Expected, string? Extracted,
    string Verdict, string? Finish, int? CompletionTokens, double? Seconds)
{
    [JsonIgnore] public bool Passed => Verdict == "passed";
}

/// <summary>
/// A saved quality check: Gufo's result for each question plus what Gufo Manager knew about the server when it ran
/// (Gufo version, model, quantization, settings). The raw `gufo eval --output` JSON is kept next to it.
/// <see cref="QualityStore.All"/> returns summaries without the questions (<see cref="Asked"/> says how many);
/// <see cref="QualityStore.Load"/> reads one run with them. 0.28.0 added the speed figures and GPU memory.
/// </summary>
public sealed record QualityRun(
    string Id, DateTime Time, string? GufoVersion, string Model, string? Quantization, string Settings,
    int Questions, bool Greedy, int Passed, int Failed, int NotGraded, int ExecutionErrors, int LengthFinishes,
    double? Seconds, bool Imported, IReadOnlyList<EvalCase> Cases, QualitySpeed? Speed = null, int? GpuUsedMiB = null, int? Asked = null)
{
    [JsonIgnore] public int Total => Asked ?? Cases.Count;
    /// <summary>What lists and screen readers show for a run.</summary>
    public override string ToString() => Label;
    [JsonIgnore] public string Score => Total == 0 ? "no questions" : $"{Passed} of {Total} passed ({(double)Passed / Total:P0})";

    /// <summary>"7 Dec 15:08 · qwen4-35b-a3b-q4 (UD-Q4_K_XL) · 62 of 75 passed (83%)": one line for lists and pickers.</summary>
    [JsonIgnore] public string Label => $"{Time:d MMM HH:mm} · {ModelWithQuant} · {Score}";
    [JsonIgnore] public string ModelWithQuant => Quantization is { Length: > 0 } q && !Model.Contains(q, StringComparison.OrdinalIgnoreCase) ? $"{Model} ({q})" : Model;

    /// <summary>"Gufo 0.40.0 · 32k context · 1 session · MTP · greedy · 41 min".</summary>
    [JsonIgnore] public string Detail
    {
        get
        {
            var parts = new List<string> { GufoVersion is null ? "Gufo version not recorded" : "Gufo " + GufoVersion, Settings, Greedy ? "greedy (temperature 0)" : "server's temperature" };
            if (Seconds is { } s) parts.Add(Util.Format.Duration(TimeSpan.FromSeconds(s)));
            if (ExecutionErrors > 0) parts.Add($"{ExecutionErrors} request error{(ExecutionErrors == 1 ? "" : "s")}");
            if (LengthFinishes > 0) parts.Add($"{LengthFinishes} answer{(LengthFinishes == 1 ? "" : "s")} cut off at the token limit");
            if (Imported) parts.Add("imported from a file");
            return string.Join(" · ", parts.Where(p => p.Length > 0));
        }
    }
}

/// <summary>What `gufo eval` has done so far, read from its "[3/20] Source/id: passed (stop)" lines.</summary>
public readonly record struct EvalProgress(int Done, int Total, int Passed, int Failed, string? Last);

/// <summary>A question in a comparison of two runs; a verdict is null when that run didn't ask it.</summary>
public sealed record EvalDiffRow(int Index, string Source, string CaseId, string Question, string? A, string? B)
{
    /// <summary>The question's number as people count, from 1.</summary>
    public int Number => Index + 1;
    public bool Differs => A != B;
    public string AText => A ?? "not asked";
    public string BText => B ?? "not asked";
}

/// <summary>Two runs side by side, question by question.</summary>
public sealed record EvalDiff(IReadOnlyList<EvalDiffRow> Rows, int BothPassed, int BothFailed, int OnlyA, int OnlyB, int NotInBoth)
{
    public string Summary(string a, string b) =>
        $"Both passed {BothPassed}, both failed {BothFailed}; only {a} passed {OnlyA}, only {b} passed {OnlyB}" +
        (NotInBoth > 0 ? $"; {NotInBoth} asked in only one run" : "") + ".";
}

/// <summary>
/// The quality check: Gufo's own `gufo eval`, which asks a running server Gufo's pinned DS4 capability questions
/// (from antirez/ds4) one at a time and grades the answers. Gufo Manager runs it, reads its --output JSON, and keeps
/// each run (with the raw JSON) so runs can be compared. These are measurements on this PC, kept apart from Gufo's
/// quality reports.
/// </summary>
public static partial class QualityCheck
{
    public const string ResultSchema = "gufo.eval-result.v1";
    public const string Label = "Gufo's DS4 capability questions";
    public static readonly int[] QuestionCounts = { 20, 75 };

    /// <summary>
    /// Where Gufo's eval (0.40.0 to 0.42.0) looks for its questions on Windows: a path fixed when Gufo was built, not the Gufo
    /// folder. The file itself ships in the Gufo folder (share\gufo\eval).
    /// </summary>
    /// <summary>Where gufo eval looks for its questions: Program Files (x86) on the system drive, not always C: (0.34.1).</summary>
    public static string ExpectedDataPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "gufo", "share", "gufo", "eval", "antirez-ds4.json");
    public static string ShippedDataPath(string gufoDir) => Path.Combine(gufoDir, "share", "gufo", "eval", "antirez-ds4.json");

    /// <summary>The gufo arguments for a run.</summary>
    public static List<string> Arguments(string baseUrl, int questions, bool greedy, string output)
    {
        var a = new List<string> { "eval", "--base-url", baseUrl, "--questions", questions.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        if (greedy) a.Add("--greedy");
        a.Add("--output");
        a.Add(output);
        return a;
    }

    /// <summary>Reads progress from gufo eval's output, which may arrive in pieces.</summary>
    public sealed class ProgressReader
    {
        private readonly System.Text.StringBuilder _pending = new();
        private EvalProgress _now;

        public EvalProgress Now => _now;

        /// <summary>Takes more output; returns true when a progress line was read.</summary>
        public bool Add(string text)
        {
            _pending.Append(text);
            bool changed = false;
            while (true)
            {
                var s = _pending.ToString();
                var nl = s.IndexOf('\n');
                if (nl < 0) break;
                var line = s[..nl].TrimEnd('\r');
                _pending.Remove(0, nl + 1);
                var m = ProgressRegex().Match(line);
                if (!m.Success) continue;
                var verdict = m.Groups[4].Value;
                _now = new EvalProgress(int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture),
                    _now.Passed + (verdict == "passed" ? 1 : 0), _now.Failed + (verdict == "passed" ? 0 : 1), $"{m.Groups[3].Value}: {verdict}");
                changed = true;
            }
            return changed;
        }
    }

    [GeneratedRegex(@"^\[(\d+)/(\d+)\]\s+(\S.*?):\s+(\w+)")]
    private static partial Regex ProgressRegex();

    /// <summary>A plain explanation of a failed run, from gufo's output.</summary>
    public static string ExplainFailure(string output, string gufoDir)
    {
        if (output.Contains("cannot open evaluation data", StringComparison.OrdinalIgnoreCase))
            return $"gufo eval couldn't open its questions file. On Windows, Gufo looks for it at {ExpectedDataPath}, " +
                   $"but installs it in the Gufo folder ({ShippedDataPath(gufoDir)}). Copying the file to the first place lets the check run; " +
                   "that folder needs administrator rights.";
        if (output.Contains("unexpected argument", StringComparison.OrdinalIgnoreCase) || output.Contains("unrecognized subcommand", StringComparison.OrdinalIgnoreCase))
            return "This Gufo doesn't have `gufo eval` with these options. It's in Gufo 0.40.0 and later. Gufo said: " + LastLines(output);
        return "gufo eval stopped: " + LastLines(output);
    }

    public static bool IsMissingData(string output) => output.Contains("cannot open evaluation data", StringComparison.OrdinalIgnoreCase);

    private static string LastLines(string output)
    {
        var lines = output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(3).ToList();
        return lines.Count == 0 ? "no output" : string.Join(" ", lines);
    }

    /// <summary>
    /// Reads a `gufo eval --output` file. Throws <see cref="InvalidDataException"/> when it isn't one (another
    /// schema, or no cases), so a changed format is noticed instead of misread.
    /// </summary>
    public static (string? ModelId, bool Greedy, IReadOnlyList<EvalCase> Cases, int Passed, int Failed, int NotGraded, int Errors, int LengthFinishes) ParseResult(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException e) { throw new InvalidDataException("not a JSON file: " + e.Message); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Str(root, "schema") is not { } schema)
                throw new InvalidDataException("no schema; not a gufo eval result");
            if (schema != ResultSchema)
                throw new InvalidDataException($"schema {schema}; this Gufo Manager reads {ResultSchema}");
            if (!root.TryGetProperty("cases", out var cases) || cases.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("no cases");

            string? model = null; bool greedy = false;
            if (root.TryGetProperty("run", out var run) && run.ValueKind == JsonValueKind.Object)
            {
                if (run.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.Object) model = Str(m, "id");
                greedy = Str(run, "temperature_policy") == "greedy";
            }

            var list = new List<EvalCase>();
            foreach (var c in cases.EnumerateArray())
            {
                string verdict = "not graded";
                string? extracted = null;
                if (c.TryGetProperty("grade", out var g) && g.ValueKind == JsonValueKind.Object)
                {
                    verdict = Str(g, "verdict") ?? verdict;
                    extracted = Str(g, "extracted_answer");
                }
                string? finish = null; double? seconds = null;
                if (c.TryGetProperty("execution", out var ex) && ex.ValueKind == JsonValueKind.Object)
                {
                    finish = Str(ex, "status");
                    if (ex.TryGetProperty("transport_ms", out var ms) && ms.ValueKind == JsonValueKind.Number) seconds = Math.Round(ms.GetDouble() / 1000, 1);
                    if (Str(ex, "error_code") is { } err && verdict == "not graded") verdict = "error: " + err;
                }
                int? tokens = c.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object && u.TryGetProperty("completion_tokens", out var ct) && ct.ValueKind == JsonValueKind.Number ? ct.GetInt32() : null;
                list.Add(new EvalCase(
                    Int(c, "index") ?? list.Count, Str(c, "source") ?? "", Str(c, "case_id") ?? $"#{list.Count}", Str(c, "kind") ?? "",
                    QuestionOf(c), Str(c, "expected_answer"), extracted, verdict, finish, tokens, seconds));
            }
            if (list.Count == 0) throw new InvalidDataException("the result has no questions");

            int Sum(string key, int fallback) =>
                root.TryGetProperty("summary", out var s) && s.ValueKind == JsonValueKind.Object && Int(s, key) is { } v ? v : fallback;
            return (model, greedy, list,
                Sum("passed", list.Count(x => x.Passed)), Sum("failed", list.Count(x => x.Verdict == "failed")),
                Sum("not_graded", list.Count(x => x.Verdict == "not graded")), Sum("execution_errors", list.Count(x => x.Verdict.StartsWith("error", StringComparison.Ordinal))),
                Sum("length_finishes", list.Count(x => x.Finish == "length")));
        }
    }

    /// <summary>The question's first line, shortened, from the user message Gufo sent.</summary>
    private static string QuestionOf(JsonElement c)
    {
        if (!c.TryGetProperty("messages", out var ms) || ms.ValueKind != JsonValueKind.Array) return "";
        foreach (var m in ms.EnumerateArray())
        {
            if (Str(m, "role") != "user" || Str(m, "content") is not { } text) continue;
            // The question only, without the choices and the answer format Gufo appends, on one line.
            var question = text.Split("\n\nChoices:", 2)[0].Split("\n\nSolve the", 2)[0];
            var flat = string.Join(' ', question.Split((char[])['\n', '\r', '\t', ' '], StringSplitOptions.RemoveEmptyEntries));
            return flat.Length > 140 ? flat[..137].TrimEnd() + "..." : flat;
        }
        return "";
    }

    private static string? Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? Int(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    /// <summary>
    /// The quantization from a GGUF file name or a model id: "UD-Q4_K_XL", "Q8_0", "BF16"; for a catalog id such as
    /// "qwen4-35b-a3b-q4", its last part ("Q4"). Null when nothing looks like one.
    /// </summary>
    public static string? Quantization(string? fileOrId)
    {
        if (string.IsNullOrWhiteSpace(fileOrId)) return null;
        var name = Path.GetFileName(fileOrId.Replace('/', '\\'));
        var m = QuantRegex().Match(name);
        if (m.Success) return m.Value.ToUpperInvariant();
        var tail = CatalogQuantRegex().Match(name);
        return tail.Success ? tail.Groups[1].Value.ToUpperInvariant() : null;
    }

    [GeneratedRegex(@"(?i)(?<![A-Za-z0-9])(UD-)?(IQ\d_[A-Z0-9]+(?:_[A-Z]+)?|Q\d_K(?:_[A-Z]+)?|Q\d_\d|BF16|F16|F32|MXFP4)(?![A-Za-z0-9])")]
    private static partial Regex QuantRegex();

    [GeneratedRegex(@"(?i)-(q\d(?:_\d)?|bf16|f16|fp8|int4|int8)$")]
    private static partial Regex CatalogQuantRegex();

    /// <summary>The model file the server loaded last, from its log (Gufo's "event=load_started ... artifact=" line).</summary>
    public static string? LoadedArtifact(IEnumerable<string> logLines)
    {
        string? last = null;
        foreach (var l in logLines)
        {
            if (l.StartsWith("==== ", StringComparison.Ordinal)) last = null;
            var m = ArtifactRegex().Match(l);
            if (m.Success) last = m.Groups[1].Value;
        }
        return last;
    }

    [GeneratedRegex(@"event=load_started\b.*?\bartifact=(\S+)")]
    private static partial Regex ArtifactRegex();

    /// <summary>
    /// How long a run of <paramref name="questions"/> questions may take: from the same model's earlier runs
    /// (seconds per question) when there are any, else a rough guess.
    /// </summary>
    public static (TimeSpan Time, bool FromHistory) Estimate(IEnumerable<QualityRun> history, string model, int questions)
    {
        var mine = history.Where(r => r.Model == model && r.Seconds is > 0 && r.Total > 0).ToList();
        if (mine.Count > 0)
        {
            var perQuestion = mine.Sum(r => r.Seconds!.Value) / mine.Sum(r => r.Total);
            return (TimeSpan.FromSeconds(perQuestion * questions), true);
        }
        return (TimeSpan.FromSeconds(GuessSecondsPerQuestion * questions), false);
    }

    /// <summary>
    /// Seconds per question when a model has no runs yet: Qwen4 35B-A3B Q4 with MTP took 51 s per question (all 75
    /// in 64 minutes, greedy, Gufo 0.40.0, 7 Dec 2026). The first 20 are about as hard as the rest.
    /// </summary>
    public const double GuessSecondsPerQuestion = 51;

    /// <summary>Compares two runs question by question, in the order of the questions.</summary>
    public static EvalDiff Compare(QualityRun a, QualityRun b)
    {
        var bs = b.Cases.GroupBy(c => c.CaseId).ToDictionary(g => g.Key, g => g.First());
        var aIds = new HashSet<string>(a.Cases.Select(c => c.CaseId));
        var rows = new List<EvalDiffRow>();
        foreach (var c in a.Cases)
        {
            bs.TryGetValue(c.CaseId, out var other);
            rows.Add(new EvalDiffRow(c.Index, c.Source, c.CaseId, c.Question, c.Verdict, other?.Verdict));
        }
        foreach (var c in b.Cases.Where(c => !aIds.Contains(c.CaseId)))
            rows.Add(new EvalDiffRow(c.Index, c.Source, c.CaseId, c.Question, null, c.Verdict));
        rows.Sort((x, y) => x.Index.CompareTo(y.Index));
        static bool P(string? v) => v == "passed";
        var both = rows.Where(r => r.A is not null && r.B is not null).ToList();
        return new EvalDiff(rows,
            both.Count(r => P(r.A) && P(r.B)), both.Count(r => !P(r.A) && !P(r.B)),
            both.Count(r => P(r.A) && !P(r.B)), both.Count(r => !P(r.A) && P(r.B)),
            rows.Count - both.Count);
    }
}

/// <summary>
/// Saved quality checks, one folder in the app's data folder: "&lt;id&gt;.run.json" (Gufo Manager's summary) and
/// "&lt;id&gt;.gufo.json" (gufo eval's own output, unchanged).
/// </summary>
public sealed class QualityStore
{
    public string Folder { get; }
    public QualityStore(string folder) => Folder = folder;

    /// <summary>True while a run is going: only one at a time, for any server.</summary>
    public bool Running { get; set; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string RawPath(string id) => Path.Combine(Folder, id + ".gufo.json");
    private string RunPath(string id) => Path.Combine(Folder, id + ".run.json");

    /// <summary>"20261207-150849-qwen4-35b-a3b-q4": sortable, and safe as a file name.</summary>
    public static string NewId(DateTime time, string model)
    {
        var safe = new string(model.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '-').ToArray()).Trim('-');
        if (safe.Length > 60) safe = safe[..60];
        return $"{time:yyyyMMdd-HHmmss}-{(safe.Length == 0 ? "model" : safe)}";
    }

    /// <summary>A place for gufo to write the next result before it's read and saved.</summary>
    public string TempOutput()
    {
        Directory.CreateDirectory(Folder);
        return Path.Combine(Folder, $"running-{Guid.NewGuid():N}.json");
    }

    /// <summary>Reads gufo's output file and saves it with what Gufo Manager knows about the run.</summary>
    public QualityRun Save(string gufoOutput, DateTime time, string? gufoVersion, string model, string? quantization,
        string settings, int questions, bool greedy, double? seconds, bool imported, bool moveFile, int? gpuUsedMiB = null)
    {
        var raw = File.ReadAllText(gufoOutput);
        var r = QualityCheck.ParseResult(raw);
        Directory.CreateDirectory(Folder);
        var id = NewId(time, model);
        for (int n = 2; File.Exists(RunPath(id)); n++) id = NewId(time, model) + "-" + n;
        var run = new QualityRun(id, time, gufoVersion, model, quantization, settings, questions, greedy || r.Greedy,
            r.Passed, r.Failed, r.NotGraded, r.Errors, r.LengthFinishes, seconds, imported, r.Cases,
            QualitySpeed.FromResult(raw), gpuUsedMiB, r.Cases.Count);
        if (moveFile) File.Move(gufoOutput, RawPath(id)); else File.Copy(gufoOutput, RawPath(id));
        Util.AtomicFile.WriteAllText(RunPath(id), JsonSerializer.Serialize(run, Json));
        return run;
    }

    /// <summary>One run with its questions, or null when it can't be read.</summary>
    public QualityRun? Load(string id)
    {
        try { return JsonSerializer.Deserialize<QualityRun>(File.ReadAllText(RunPath(id))); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    /// <summary>The server's answer to one question, from gufo eval's own output file; null when it isn't there.</summary>
    public EvalAnswer? Answer(string id, string caseId)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(RawPath(id)));
            if (!doc.RootElement.TryGetProperty("cases", out var cases) || cases.ValueKind != JsonValueKind.Array) return null;
            foreach (var c in cases.EnumerateArray())
            {
                if (S(c, "case_id") != caseId) continue;
                string verdict = "not graded"; string? extracted = null;
                if (c.TryGetProperty("grade", out var g) && g.ValueKind == JsonValueKind.Object) { verdict = S(g, "verdict") ?? verdict; extracted = S(g, "extracted_answer"); }
                string answer = "", reasoning = "";
                if (c.TryGetProperty("response", out var resp) && resp.ValueKind == JsonValueKind.Object)
                {
                    answer = S(resp, "content") ?? "";
                    reasoning = S(resp, "reasoning_content") ?? "";
                }
                string? finish = c.TryGetProperty("execution", out var ex) && ex.ValueKind == JsonValueKind.Object ? S(ex, "status") : null;
                int? tokens = c.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object && u.TryGetProperty("completion_tokens", out var ct) && ct.ValueKind == JsonValueKind.Number ? ct.GetInt32() : null;
                string question = "";
                if (c.TryGetProperty("messages", out var ms) && ms.ValueKind == JsonValueKind.Array)
                    foreach (var m in ms.EnumerateArray()) if (S(m, "role") == "user") question = S(m, "content") ?? "";
                return new EvalAnswer(question, S(c, "expected_answer"), extracted, verdict, finish, tokens, answer, reasoning);
            }
            return null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }

        static string? S(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    /// <summary>
    /// Imports a result file made outside Gufo Manager (`gufo eval --output` run by hand). The Gufo version and
    /// server settings weren't recorded, so they're shown as such.
    /// </summary>
    public QualityRun Import(string file)
    {
        var r = QualityCheck.ParseResult(File.ReadAllText(file));
        var model = r.ModelId ?? Path.GetFileNameWithoutExtension(file);
        double? seconds = r.Cases.All(c => c.Seconds is not null) ? Math.Round(r.Cases.Sum(c => c.Seconds!.Value)) : null;
        return Save(file, File.GetLastWriteTime(file), null, model, QualityCheck.Quantization(model), "server settings not recorded",
            r.Cases.Count, r.Greedy, seconds, imported: true, moveFile: false);
    }

    /// <summary>
    /// Saved runs, newest first, as summaries: the questions are left out (<see cref="Load"/> reads them), so only
    /// the summaries stay in memory. A run saved before 0.28.0 gets its speed figures from gufo eval's output once,
    /// and its file is updated. Files that don't read are skipped.
    /// </summary>
    public List<QualityRun> All()
    {
        var list = new List<QualityRun>();
        if (!Directory.Exists(Folder)) return list;
        foreach (var f in Directory.GetFiles(Folder, "*.run.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<QualityRun>(File.ReadAllText(f)) is not { } r) continue;
                if (r.Asked is null)   // saved before 0.28.0
                {
                    var raw = RawPath(r.Id);
                    r = r with { Asked = r.Cases.Count, Speed = r.Speed ?? (File.Exists(raw) ? QualitySpeed.FromResult(File.ReadAllText(raw)) : null) };
                    Util.AtomicFile.WriteAllText(f, JsonSerializer.Serialize(r, Json));
                }
                list.Add(r with { Cases = Array.Empty<EvalCase>() });
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException) { }
        }
        return list.OrderByDescending(r => r.Time).ThenByDescending(r => r.Id, StringComparer.Ordinal).ToList();
    }

    public void Delete(string id)
    {
        File.Delete(RunPath(id));
        File.Delete(RawPath(id));
    }

    /// <summary>Removes leftovers of runs that were cancelled or crashed.</summary>
    public void CleanTemp()
    {
        if (!Directory.Exists(Folder)) return;
        foreach (var f in Directory.GetFiles(Folder, "running-*.json"))
        {
            try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
