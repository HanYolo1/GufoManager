using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.36.0: a server run by another engine (llama.cpp, Lemonade, a custom command). It has the same card, Start/Stop,
/// log, health check, crash restart, Test chat and Connect apps as a Gufo server; Gufo's own options (speed-up,
/// sessions, hang timeout, prompt cache, quality reports) don't apply and are hidden.
/// </summary>
public sealed partial class ServerViewModel
{
    public bool IsOtherEngine => Profile.IsOtherEngine;
    public bool IsGufoServer => !Profile.IsOtherEngine;
    /// <summary>"Gufo server" in notifications, "Server" for another engine's.</summary>
    private string ServerNoun => Profile.IsOtherEngine ? "Server" : "Gufo server";
    /// <summary>A Gufo text server: the options only Gufo's text servers have.</summary>
    public bool IsGufoText => IsText && !Profile.IsOtherEngine;
    /// <summary>"Stop when unused" is offered for every server but Gufo's main text one.</summary>
    public bool ShowIdleStop => IsExtra || IsOtherEngine;

    public IReadOnlyList<EngineDef> EngineChoices => Engines.Registered;
    private EngineDef? EngineDef => Engines.Find(Profile.Engine);

    /// <summary>The engine this server runs on (an id from Settings > Other engines).</summary>
    public string? EngineId
    {
        get => Profile.Engine;
        set
        {
            if (value is null || value == Profile.Engine) return;
            Profile.Engine = value;
            _host.Save();
            NotifyEngine();
        }
    }

    /// <summary>"llama.cpp (llama-server)" for the card, or why it can't run.</summary>
    public string EngineName => EngineDef?.Name ?? "engine not registered";

    /// <summary>The card's note: "Runs on llama.cpp · not a Gufo model".</summary>
    public string EngineNote => IsOtherEngine ? $"Runs on {EngineName}  ·  not a Gufo model" : "";

    /// <summary>What the model field takes for this engine ("A GGUF file", "A Lemonade model name...").</summary>
    public string EngineModelHint =>
        EngineDef is { } e ? Engines.Preset(e.Preset)?.ModelHint ?? (Engines.NeedsModel(e) ? "What the program expects for {model}" : "This engine's command line has no {model}; it picks its model itself.")
                           : "";

    /// <summary>The command it runs, or what stops it from running.</summary>
    public string EngineCommandText
    {
        get
        {
            if (EngineDef is not { } e) return "This server's engine isn't registered any more: add it again under Settings > Other engines, or pick another one.";
            if (Engines.Problem(e) is { } problem) return $"{e.Name}: {problem} (Settings > Other engines)";
            return $"Runs: {Path.GetFileName(e.Exe)} {ServerArgs.Join(Engines.Arguments(e, Profile))}";
        }
    }

    private void NotifyEngine()
    {
        foreach (var n in new[] { nameof(EngineId), nameof(EngineName), nameof(EngineNote), nameof(EngineModelHint), nameof(EngineCommandText),
                                  nameof(BaseUrl), nameof(ConnectLine), nameof(EngineChoices) })
            OnPropertyChanged(n);
        UpdatePendingRestart();
    }

    /// <summary>Called when the engines change in Settings.</summary>
    public void EnginesChanged() { if (IsOtherEngine) NotifyEngine(); }

    /// <summary>For another engine: GGUF files, from the GGUF folder and the models Gufo installed (their weights files).</summary>
    private List<ModelChoice> EngineModelChoices()
    {
        var s = _host.Settings;
        var choices = new List<ModelChoice>();
        if (Directory.Exists(s.GgufDir))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(s.GgufDir, "*.gguf", SearchOption.AllDirectories)
                             .Where(f => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"-0000[2-9]-of-|^mmproj|^mtp-", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                    choices.Add(new ModelChoice(f, Path.GetFileNameWithoutExtension(f), "GGUF file  ·  " + Path.GetDirectoryName(f)));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        if (InstalledManifest.Load(s.ModelsDir) is { } man)
            foreach (var m in man.ServableBy(ServerKind.Llm))
                if (man.WeightsPath(s.ModelsDir, m.Id) is { } w && w.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) && File.Exists(w))
                    choices.Add(new ModelChoice(w, Display.ModelName(m.Id, _host.Servers.Catalog?.Find(m.Id)?.Description) + " (Gufo's files)", "GGUF file  ·  " + Path.GetDirectoryName(w)));
        return choices;
    }

    [RelayCommand]
    private void BrowseEngineFolder()
    {
        var dir = Shell.PickFolder("Choose a model folder", _host.Settings.GgufDir);
        if (dir is null) return;
        if (ModelChoices.All(c => c.Value != dir)) ModelChoices.Add(new ModelChoice(dir, Path.GetFileName(dir), "Folder  ·  " + dir));
        Model = dir;
    }
}
