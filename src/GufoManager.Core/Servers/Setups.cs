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

    /// <summary>A nickname no other setup has: the wanted one, else with -2, -3...</summary>
    public static string UniqueNickname(AppSettings s, string wanted, ServerProfile? except = null)
    {
        var baseName = Slug(wanted);
        var name = baseName;
        for (int n = 2; s.Servers.Any(p => p != except && string.Equals(p.Nickname, name, StringComparison.OrdinalIgnoreCase)); n++) name = $"{baseName}-{n}";
        return name;
    }

    /// <summary>Why a nickname can't be used, or null: empty, not a plain name, or another setup's.</summary>
    public static string? NicknameProblem(AppSettings s, string nickname, ServerProfile setup)
    {
        if (string.IsNullOrWhiteSpace(nickname)) return "A setup needs a nickname: it's the name apps use.";
        if (!string.Equals(Slug(nickname), nickname.Trim(), StringComparison.OrdinalIgnoreCase)) return "Use letters, digits, dots and dashes only (apps send it as the model name).";
        if (s.Servers.FirstOrDefault(p => p != setup && string.Equals(p.Nickname, nickname.Trim(), StringComparison.OrdinalIgnoreCase)) is { } other)
            return $"\"{other.Name}\" already uses that nickname.";
        return null;
    }

    /// <summary>The automatic port for a new setup: the kind's usual one if no setup has it, else the first free from 8090.</summary>
    public static int AutoPort(AppSettings s, ServerKind kind, IEnumerable<int>? alsoTaken = null, Func<int, bool>? inUse = null, ServerProfile? except = null) =>
        ServerPorts.Suggest(kind, s.Servers.Where(p => p != except).Select(p => p.Port).Concat(alsoTaken ?? Array.Empty<int>()), inUse);

    private static string NewId(AppSettings s, string nickname)
    {
        var id = nickname;
        for (int n = 2; s.Servers.Any(p => p.Id == id); n++) id = $"{nickname}-{n}";
        return id;
    }

    /// <summary>A new setup for the model (not saved): its nickname, automatic port, Gufo's recommended options.</summary>
    public static ServerProfile Create(AppSettings s, RunnableModel m, string? label = null, IEnumerable<int>? alsoTaken = null, Func<int, bool>? inUse = null)
    {
        var nickname = UniqueNickname(s, label is null ? m.Key : $"{m.Key}-{label}");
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
        foreach (var m in installed)
        {
            var mine = For(s, m);
            // The fresh start's place for the first chat model (empty, Gufo, text): it becomes that model's setup.
            if (mine.Count == 0 && m.Kind == ServerKind.Llm && !m.IsOwn &&
                s.Servers.FirstOrDefault(p => p.Model.Length == 0 && p.OwnModel is null && !p.IsOtherEngine && p.Kind == ServerKind.Llm && p.Nickname.Length == 0) is { } spot)
            {
                spot.Model = m.Model;
                spot.Name = m.Display;
                spot.Nickname = UniqueNickname(s, m.Key, spot);
                spot.IsDefaultSetup = true;
                added.Add(spot);
                continue;
            }
            if (mine.Count == 0)
            {
                var p = Create(s, m, null, alsoTaken, inUse);
                p.IsDefaultSetup = true;
                s.Servers.Add(p);
                added.Add(p);
            }
            else if (mine.Count(p => p.IsDefaultSetup) != 1)
            {
                foreach (var p in mine) p.IsDefaultSetup = false;
                mine[0].IsDefaultSetup = true;
            }
            foreach (var p in mine.Where(p => p.Nickname.Length == 0)) p.Nickname = UniqueNickname(s, m.Key, p);
            // The text server's place, filled with a model before the setups were made, keeps its generic name otherwise.
            foreach (var p in mine.Where(p => p.Name.Length == 0 || p.Name == Settings.SettingsStore.DefaultTextServer().Name)) p.Name = m.Display;
        }
        return added;
    }

    /// <summary>"Add another setup": a copy of a setup with a label ("Long context"), its own nickname and port; not the default.</summary>
    public static ServerProfile AddCopy(AppSettings s, ServerProfile from, RunnableModel m, string label, IEnumerable<int>? alsoTaken = null, Func<int, bool>? inUse = null)
    {
        var copy = from.Clone();
        var fresh = Create(s, m, label, alsoTaken, inUse);
        copy.Id = fresh.Id;
        copy.Name = fresh.Name;
        copy.Nickname = fresh.Nickname;
        copy.Port = fresh.Port;
        copy.AutoPort = true;
        copy.IsDefaultSetup = false;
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

    /// <summary>
    /// The setup an app's model name means: a model's key or catalog id means its default setup (even when another of its
    /// setups has that nickname, as the first one does); otherwise a setup's nickname.
    /// </summary>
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

    public static ServerProfile? Resolve(AppSettings s, string name, IEnumerable<RunnableModel> installed)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var m = installed.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Model, name, StringComparison.OrdinalIgnoreCase));
        if (m is not null && For(s, m).FirstOrDefault() is { } byModel) return byModel;
        return s.Servers.FirstOrDefault(p => string.Equals(p.Nickname, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Redesign, first start: no migration (one user). Copies the settings file to settings.before-redesign.json (once),
    /// then forgets the old servers, profiles and rules; everything else (folders, Gateway, MCP...) stays. Setups are made
    /// from the installed models afterwards (<see cref="Ensure"/>). Returns the backup's path when it did this, else null.
    /// </summary>
    public static string? FreshStart(AppSettings s, string? settingsFile)
    {
        if (s.Layout >= Layout) return null;
        string? backup = null;
        if (settingsFile is not null && File.Exists(settingsFile))
        {
            backup = Path.Combine(Path.GetDirectoryName(settingsFile)!, "settings.before-redesign.json");
            if (!File.Exists(backup)) File.Copy(settingsFile, backup);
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
