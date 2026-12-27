using GufoManager.Core.Servers;

namespace GufoManager.Core.Settings;

/// <summary>
/// 0.59.2: short names for models. Redesign: one name per setup. The name the user gives a model is its default setup's
/// nickname: shown in Gufo Manager and sent by apps as the model name. The old separate list (settings.ModelNicknames)
/// is moved onto the setups once (<see cref="Migrate"/>).
/// </summary>
public static class ModelNicknames
{
    /// <summary>The key for a model: its install id, Hugging Face repository or GGUF path, case and spacing aside.</summary>
    public static string Key(string model) => model.Trim().Replace('/', '\\').ToLowerInvariant();

    /// <summary>The setup a model's name belongs to: its default setup (else its first).</summary>
    public static ServerProfile? SetupFor(AppSettings s, string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;
        var key = Key(model);
        var mine = s.Servers.Where(p => p.Model.Length > 0 && Key(p.Model) == key).ToList();
        return mine.FirstOrDefault(p => p.IsDefaultSetup) ?? mine.FirstOrDefault();
    }

    /// <summary>The name the user gave the model (its default setup's chosen nickname), or null.</summary>
    public static string? For(AppSettings s, string? model) => SetupFor(s, model) is { NicknameChosen: true, Nickname.Length: > 0 } p ? p.Nickname : null;

    /// <summary>
    /// Moves the old model nicknames onto the models' default setups, where the name is free and allowed; one whose
    /// model has no setup yet waits. Returns what moved ("model: name") and what couldn't ("name", taken or not allowed).
    /// </summary>
    public static List<string> Migrate(AppSettings s, IReadOnlyList<RunnableModel> installed) => Migrate(s, installed, out _);

    public static List<string> Migrate(AppSettings s, IReadOnlyList<RunnableModel> installed, out List<string> dropped)
    {
        var moved = new List<string>();
        dropped = new List<string>();
        foreach (var (key, name) in s.ModelNicknames.ToList())
        {
            if (SetupFor(s, key) is not { } p) continue;
            var m = installed.FirstOrDefault(x => Setups.Runs(p, x));
            var wanted = new string(name.Trim().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ' ' ? c : '-').ToArray()).Trim();
            if (wanted.Length > Setups.MaxNickname) wanted = wanted[..Setups.MaxNickname].TrimEnd();
            if (!p.NicknameChosen && Setups.NicknameProblem(s, wanted, p, Setups.OtherModelNames(installed, m)) is null)
            {
                p.Nickname = wanted;
                p.NicknameChosen = true;
                moved.Add($"{p.Name}: {wanted}");
            }
            else dropped.Add($"{name} (for {p.Name})");
            s.ModelNicknames.Remove(key);
        }
        return moved;
    }
}
