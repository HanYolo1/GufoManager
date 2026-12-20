using System.Text;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Servers;

/// <summary>
/// Redesign: an installed model as the Server page lists it: a Gufo catalog model, or one of the user's own GGUF files
/// (Bring your own model, which also covers the Hugging Face cache).
/// </summary>
/// <param name="Key">The catalog id, or the own model's id.</param>
/// <param name="Model">What a server's <see cref="ServerProfile.Model"/> says for it: the catalog id, or the file's path.</param>
public sealed record RunnableModel(string Key, string Display, ServerKind Kind, string Model, long Bytes, string? OwnModelId = null, string? Engine = null)
{
    public bool IsOwn => OwnModelId is not null;
}

/// <summary>
/// Redesign: setups. A setup is a <see cref="ServerProfile"/>: one model with its options, its own nickname (the name
/// apps see) and a stable automatic port. Every installed model has one by default; more are copies with a name.
/// </summary>
public static class Setups
{
    public const int Layout = 2;

    /// <summary>Whether a setup runs this model.</summary>
    public static bool Runs(ServerProfile p, RunnableModel m) => m.OwnModelId is { } own
        ? p.OwnModel == own
        : p.OwnModel is null && !p.IsOtherEngine && p.Kind == m.Kind && string.Equals(p.Model, m.Model, StringComparison.OrdinalIgnoreCase);

    /// <summary>The model's setups, the default one first.</summary>
    public static List<ServerProfile> For(AppSettings s, RunnableModel m) =>
        s.Servers.Where(p => Runs(p, m)).OrderByDescending(p => p.IsDefaultSetup).ThenBy(p => s.Servers.IndexOf(p)).ToList();

    /// <summary>A nickname from a model's name: lower case letters, digits, dots and dashes ("Qwen4 35B-A3B" → "qwen4-35b-a3b").</summary>
    public static string Slug(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c) || c == '.') sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-', '.');
        return slug.Length == 0 ? "model" : slug;
    }

    /// <summary>Why a Gateway alias can't be used, or null: the same rules as setup names, and no setup or model may have it.</summary>
    public static string? AliasProblem(AppSettings s, string name, TaskProfile profile, IEnumerable<string>? modelNames = null)
    {
        var n = (name ?? "").Trim();
        if (!ValidNickname(n)) return $"Use letters, digits, spaces, dots, dashes and underscores, at most {MaxNickname} characters (for example code, fast, best).";
        if (Reserved.Contains(n)) return $"\"{n}\" means something else to apps. Pick another name.";
        if (profile.Aliases.ContainsKey(n)) return $"\"{n}\" is already an alias here.";
        if (s.Servers.FirstOrDefault(p => string.Equals(p.Nickname, n, StringComparison.OrdinalIgnoreCase)) is { } setup)
            return $"\"{n}\" is the setup \"{setup.DisplayName}\"'s name. Pick another, so it's always clear which one an app gets.";
        if (s.Servers.Any(p => string.Equals(p.Model, n, StringComparison.OrdinalIgnoreCase)) || modelNames?.Any(m => string.Equals(m, n, StringComparison.OrdinalIgnoreCase)) == true)
            return $"\"{n}\" is a model's own name. Pick another, so it's always clear which one an app gets.";
        return null;
    }

    /// <summary>The longest nickname.</summary>
    public const int MaxNickname = 40;

    /// <summary>Names no setup may take: they mean something else to apps.</summary>
    public static readonly IReadOnlySet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "default", "auto", "gufo", "model", "models" };

    /// <summary>The names of installed models other than <paramref name="own"/>: a nickname must not take one.</summary>
    public static IEnumerable<string> OtherModelNames(IEnumerable<RunnableModel>? installed, RunnableModel? own) =>
        (installed ?? Array.Empty<RunnableModel>()).Where(m => own is null || m.Key != own.Key || m.Model != own.Model).SelectMany(m => new[] { m.Key, m.Model });

    private static bool Taken(AppSettings s, string name, ServerProfile? except, IEnumerable<string>? otherModels) =>
        Reserved.Contains(name)
        || s.Servers.Any(p => p != except && string.Equals(p.Nickname, name, StringComparison.OrdinalIgnoreCase))
        || (otherModels?.Any(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase)) ?? false)
        || s.Profiles.Any(t => t.Aliases.ContainsKey(name));

    /// <summary>A nickname no other setup, other model, alias or reserved name has: the wanted one, else with -2, -3...</summary>
    public static string UniqueNickname(AppSettings s, string wanted, ServerProfile? except = null, IEnumerable<string>? otherModels = null)
    {
        var others = otherModels?.ToList();
        var baseName = Slug(wanted);
        var name = baseName;
        for (int n = 2; Taken(s, name, except, others); n++) name = $"{baseName}-{n}";
        return name;
    }

    /// <summary>The allowed characters for setup names and Gateway aliases alike: letters, digits, spaces, ".", "-" and "_".</summary>
    public static bool ValidNickname(string? name) =>
        name is { Length: > 0 and <= MaxNickname } n && n == n.Trim() && n.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ' ');

    /// <summary>
    /// Why a nickname can't be used, or null. It's the setup's name in Gufo Manager and the name apps send, so it must not
    /// be another setup's, another installed model's name or id, an alias of a profile, or a reserved name.
    /// </summary>
    public static string? NicknameProblem(AppSettings s, string nickname, ServerProfile setup, IEnumerable<string>? otherModels = null)
    {
        var n = (nickname ?? "").Trim();
        if (n.Length == 0) return "A setup needs a name: apps send it as the model name.";
        if (!ValidNickname(n)) return $"Use letters, digits, spaces, dots, dashes and underscores, at most {MaxNickname} characters.";
        if (Reserved.Contains(n)) return $"\"{n}\" means something else to apps. Pick another name.";
        if (s.Servers.FirstOrDefault(p => p != setup && string.Equals(p.Nickname, n, StringComparison.OrdinalIgnoreCase)) is { } other)
            return $"\"{other.DisplayName}\" already has that name.";
        // A second setup can't be reached by its model's own name (that name means the default setup).
        if (!setup.IsDefaultSetup && string.Equals(n, setup.Model, StringComparison.OrdinalIgnoreCase)
            && s.Servers.Any(p => p != setup && p.IsDefaultSetup && p.Kind == setup.Kind && p.OwnModel == setup.OwnModel && string.Equals(p.Model, setup.Model, StringComparison.OrdinalIgnoreCase)))
            return $"\"{n}\" is the model's own name, which means its default setup. Pick another name, or make this setup the default.";
        if (otherModels?.Any(m => string.Equals(m, n, StringComparison.OrdinalIgnoreCase)) == true)
            return $"\"{n}\" is another model's name: apps asking for that model would get this one. Pick another name.";
        if (s.Profiles.FirstOrDefault(t => t.Aliases.ContainsKey(n)) is { } withAlias)
            return $"\"{n}\" is an alias in profile \"{withAlias.Name}\". Pick another name.";
        return null;
    }

    /// <summary>The automatic port for a new setup: the kind's usual one if no setup has it, else the first free from 8090.</summary>
    public static int AutoPort(AppSettings s, ServerKind kind, IEnumerable<int>? alsoTaken = null, Func<int, bool>? inUse = null, ServerProfile? except = null) =>
        ServerPorts.Suggest(kind, s.Servers.Where(p => p != except).Select(p => p.Port).Concat(s.RetiredPorts).Concat(alsoTaken ?? Array.Empty<int>()), inUse);

    /// <summary>A deleted setup's port: kept out of new setups for a while.</summary>
    public static void Retire(AppSettings s, int port)
    {
        s.RetiredPorts.Remove(port);
        s.RetiredPorts.Add(port);
        if (s.RetiredPorts.Count > 20) s.RetiredPorts.RemoveRange(0, s.RetiredPorts.Count - 20);
    }

    /// <summary>
    /// After setups came in from elsewhere (a loaded settings file): no two share a name or a port, names follow the
    /// rules, and each model has one default.
    /// </summary>
    public static void Tidy(AppSettings s)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ports = new HashSet<int>();
        foreach (var p in s.Servers)
        {
            if (p.Nickname.Length > 0 && (!ValidNickname(p.Nickname) || Reserved.Contains(p.Nickname) || !names.Add(p.Nickname)))
            {
                p.Nickname = UniqueNickname(s, p.Nickname.Length > 0 ? p.Nickname : p.Model, p);
                p.NicknameChosen = false;
                names.Add(p.Nickname);
            }
            if (!ports.Add(p.Port))
            {
                p.Port = AutoPort(s, p.Kind, ports, null, p);
                p.AutoPort = true;
                ports.Add(p.Port);
            }
        }
        foreach (var g in s.Servers.Where(p => p.Model.Length > 0).GroupBy(p => (p.Model.ToLowerInvariant(), p.OwnModel, p.Kind)))
        {
            var defaults = g.Where(p => p.IsDefaultSetup).ToList();
            if (defaults.Count == 1) continue;
            var keep = defaults.FirstOrDefault() ?? g.First();
            foreach (var p in g) p.IsDefaultSetup = p == keep;
        }
    }

    private static string NewId(AppSettings s, string nickname)
    {
        var id = nickname;
        for (int n = 2; s.Servers.Any(p => p.Id == id); n++) id = $"{nickname}-{n}";
        return id;
    }

    /// <summary>A new setup for the model (not saved): its nickname, automatic port, Gufo's recommended options.</summary>
    public static ServerProfile Create(AppSettings s, RunnableModel m, string? label = null, IEnumerable<int>? alsoTaken = null, Func<int, bool>? inUse = null,
                                       IEnumerable<RunnableModel>? installed = null)
    {
        var nickname = UniqueNickname(s, label is null ? m.Key : $"{m.Key}-{label}", null, OtherModelNames(installed, m));
        var engine = m.Engine is { } e ? s.Engines.FirstOrDefault(x => x.Id == e)?.Id : null;
        return new ServerProfile
        {
            Id = NewId(s, nickname),
            Name = label is null ? m.Display : $"{m.Display} · {label}",
            Nickname = nickname,
            Kind = m.Kind,
            Model = m.Model,
            OwnModel = m.OwnModelId,
            Engine = engine,
            Port = AutoPort(s, m.Kind, alsoTaken, inUse),
            AutoPort = true,
            // Another engine would otherwise take the model's whole trained context (a million tokens for Qwen4).
            Context = engine is not null ? 131072 : 0,
        };
    }

    /// <summary>
    /// Gives every installed model a default setup if it has none, and makes sure each model with setups has exactly one
    /// default. Returns the setups added (the caller saves).
    /// </summary>
    public static List<ServerProfile> Ensure(AppSettings s, IEnumerable<RunnableModel> installed, IEnumerable<int>? alsoTaken = null, Func<int, bool>? inUse = null)
    {
        var added = new List<ServerProfile>();
        var all = installed.ToList();
        foreach (var m in all)
        {
            var mine = For(s, m);
            // The fresh start's place for the first chat model (empty, Gufo, text): it becomes that model's setup.
            if (mine.Count == 0 && m.Kind == ServerKind.Llm && !m.IsOwn &&
                s.Servers.FirstOrDefault(p => p.Model.Length == 0 && p.OwnModel is null && !p.IsOtherEngine && p.Kind == ServerKind.Llm && p.Nickname.Length == 0) is { } spot)
            {
                spot.Model = m.Model;
                spot.Name = m.Display;
                spot.Nickname = UniqueNickname(s, m.Key, spot, OtherModelNames(all, m));
                spot.IsDefaultSetup = true;
                added.Add(spot);
                continue;
            }
            if (mine.Count == 0)
            {
                var p = Create(s, m, null, alsoTaken, inUse, all);
                p.IsDefaultSetup = true;
                s.Servers.Add(p);
                added.Add(p);
            }
            else if (mine.Count(p => p.IsDefaultSetup) != 1)
            {
                foreach (var p in mine) p.IsDefaultSetup = false;
                mine[0].IsDefaultSetup = true;
            }
            foreach (var p in mine.Where(p => p.Nickname.Length == 0)) p.Nickname = UniqueNickname(s, m.Key, p, OtherModelNames(all, m));
            // The text server's place, filled with a model before the setups were made, keeps its generic name otherwise.
            foreach (var p in mine.Where(p => p.Name.Length == 0 || p.Name == Settings.SettingsStore.DefaultTextServer().Name)) p.Name = m.Display;
        }
        return added;
    }

    /// <summary>"Add another setup": a copy of a setup with a label ("Long context"), its own nickname and port; not the default.</summary>
    public static ServerProfile AddCopy(AppSettings s, ServerProfile from, RunnableModel m, string label, IEnumerable<int>? alsoTaken = null, Func<int, bool>? inUse = null,
                                        IEnumerable<RunnableModel>? installed = null)
    {
        var copy = from.Clone();
        var fresh = Create(s, m, label, alsoTaken, inUse, installed);
        copy.Id = fresh.Id;
        copy.Name = fresh.Name;
        copy.Nickname = fresh.Nickname;
        copy.Port = fresh.Port;
        copy.AutoPort = true;
        copy.IsDefaultSetup = false;
        copy.NicknameChosen = false;
        copy.LastUsed = null; copy.LoadSeconds = 0;
        copy.StartAutomatically = false;
        copy.LastServedModel = ""; copy.LastServedFor = "";
        s.Servers.Add(copy);
        return copy;
    }

    /// <summary>Makes this setup its model's default (the one an app gets by the plain model name).</summary>
    public static void MakeDefault(AppSettings s, ServerProfile setup)
    {
        foreach (var p in s.Servers.Where(p => p.Model == setup.Model && p.OwnModel == setup.OwnModel && p.Kind == setup.Kind)) p.IsDefaultSetup = p == setup;
    }

    /// <summary>Redesign: when any setup of a model last ran (null: not seen running since this was tracked).</summary>
    public static DateTime? LastUsed(AppSettings s, string model) =>
        s.Servers.Where(p => string.Equals(p.Model, model, StringComparison.OrdinalIgnoreCase)).Max(p => p.LastUsed);

    /// <summary>Unused models after this long get a note on the Models page (deleting stays the user's choice).</summary>
    public static readonly TimeSpan UnusedAfter = TimeSpan.FromDays(28);

    /// <summary>"Last used 5 weeks ago", "Last used 3 months ago"; "" when used recently or not known.</summary>
    public static string UnusedText(DateTime? last, DateTime now)
    {
        if (last is not { } t || now - t < UnusedAfter) return "";
        int days = (int)(now - t).TotalDays;
        return days < 60 ? $"Last used {days / 7} weeks ago" : days < 365 ? $"Last used {days / 30} months ago" : "Last used over a year ago";
    }

    /// <summary>
    /// The one rule for what a name means, for the Gateway, MCP and starting on demand: a model's name (its key or id)
    /// means that model's default setup; otherwise a setup's nickname. Null when nothing has that name.
    /// </summary>
    /// <param name="anyOfModel">With no default setup for the model, any setup of it (the Gateway passes false and
    /// then picks by profile and state itself).</param>
    public static T? Pick<T>(string? name, IReadOnlyList<T> setups, Func<T, string> nickname, Func<T, IEnumerable<string>> modelNames, Func<T, bool> isDefault,
                             bool anyOfModel = true)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim();
        bool same(string? a) => string.Equals(a, name, StringComparison.OrdinalIgnoreCase);
        var ofModel = setups.Where(x => modelNames(x).Any(same)).ToList();
        if (ofModel.FirstOrDefault(isDefault) is { } def) return def;
        return setups.FirstOrDefault(x => same(nickname(x))) ?? (anyOfModel ? ofModel.FirstOrDefault() : null);
    }

    public static ServerProfile? Resolve(AppSettings s, string name, IEnumerable<RunnableModel> installed)
    {
        var models = installed.ToList();
        IEnumerable<string> names(ServerProfile p) => models.Where(m => Runs(p, m)).SelectMany(m => new[] { m.Key, m.Model }).Append(p.OwnModel is null ? p.Model : "");
        return Pick(name, s.Servers, p => p.Nickname, names, p => p.IsDefaultSetup);
    }

    /// <summary>"20261220-090500-02" for "settings.before-redesign-20261220-090500-2.json" (the first of a second sorts as "-01").</summary>
    private static string Order(string file)
    {
        var stem = Path.GetFileNameWithoutExtension(file)["settings.before-redesign-".Length..];
        var parts = stem.Split('-');
        int n = parts.Length > 2 && int.TryParse(parts[2], out var k) ? k : 1;
        return $"{parts[0]}-{(parts.Length > 1 ? parts[1] : "")}-{n:D3}";
    }

    /// <summary>How many later fresh-start copies are kept besides the first (the oldest go first).</summary>
    public const int KeepBackups = 5;

    /// <summary>
    /// Redesign, first start: no migration (one user). Copies the settings file to settings.before-redesign-(time).json,
    /// then forgets the old servers, profiles and rules; everything else (folders, Gateway, MCP...) stays. Setups are made
    /// from the installed models afterwards (<see cref="Ensure"/>). Returns the backup's path ("" with no copy) when it
    /// did this, else null. The caller saves at once, so it runs only once.
    /// </summary>
    /// <param name="corrupt">The settings file didn't parse (the store kept it aside): it isn't copied again here.</param>
    public static string? FreshStart(AppSettings s, string? settingsFile, bool corrupt = false, DateTime? now = null)
    {
        if (s.Layout >= Layout) return null;
        string? backup = null;
        if (!corrupt && settingsFile is not null && File.Exists(settingsFile))
        {
            // A copy every time the settings are started fresh (a restored old backup, a save by an older version...),
            // each with its own time, so no earlier copy is overwritten; the last few are kept.
            var dir = Path.GetDirectoryName(settingsFile)!;
            var stamp = (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            backup = Path.Combine(dir, $"settings.before-redesign-{stamp}.json");
            for (int n = 2; File.Exists(backup); n++) backup = Path.Combine(dir, $"settings.before-redesign-{stamp}-{n}.json");
            File.Copy(settingsFile, backup);
            // The first copy (the real one from before the redesign) is kept for good; of the later ones, the last few.
            var copies = Directory.GetFiles(dir, "settings.before-redesign-*.json").OrderBy(Order, StringComparer.Ordinal).ToList();
            foreach (var old in copies.Skip(1).Reverse().Skip(KeepBackups))
                try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        s.Servers.Clear();
        s.Servers.Add(SettingsStore.DefaultTextServer());   // a place for the first chat model until setups are made
        s.Profiles.Clear();
        s.ProfileRules.Clear();
        s.LastProfileId = null;
        s.MainSetupId = null;
        s.StartupProfileId = null;
        s.Layout = Layout;
        return backup ?? "";
    }
}
