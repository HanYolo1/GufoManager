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
    public bool ShowIdleStop => IsExtra || IsOtherEngine && WatchedElsewhere;

    /// <summary>One entry of the Engine list: Gufo (id "") or a registered engine.</summary>
    public sealed record EngineChoice(string Id, string Name);

    /// <summary>Gufo first, then the engines registered under Settings > Other engines.</summary>
    public IReadOnlyList<EngineChoice> EngineChoices =>
        Engines.Registered.Select(e => new EngineChoice(e.Id, e.Name)).Prepend(new EngineChoice("", "Gufo")).ToList();
    private EngineDef? EngineDef => Engines.Find(Profile.Engine);

    /// <summary>Opens Settings > Other engines (set by the main window's model).</summary>
    public Action? OpenEngines { get; set; }
    [RelayCommand] private void AddEngineFromServer() => OpenEngines?.Invoke();

    /// <summary>
    /// What runs this server: "" for Gufo, else a registered engine's id. Changed only while it's stopped, since the
    /// running program is found by what runs it. A Gufo model moving to an engine takes its GGUF file along.
    /// </summary>
    public string EngineId
    {
        get => Profile.Engine ?? "";
        set
        {
            value ??= "";
            if (value == (Profile.Engine ?? "")) return;
            if (IsRunning)
            {
                Shell.Info($"Stop {Name} first: the engine can be changed while it's stopped.");
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(EngineId)));
                return;
            }
            var toEngine = value.Length > 0;
            if (toEngine && !Profile.IsOtherEngine && Model.Length > 0 && !Path.IsPathFullyQualified(Model)
                && InstalledManifest.Load(_host.Settings.ModelsDir)?.WeightsPath(_host.Settings.ModelsDir, Model) is { } w && File.Exists(w))
                Profile.Model = w;   // the same model, by its file, for the other engine
            var from = Profile.IsOtherEngine ? EngineName : "Gufo";
            Profile.Engine = toEngine ? value : null;
            _host.Save();
            _host.Activity.Record($"{Name} now runs on {(toEngine ? EngineName : "Gufo")} (was {from})");
            _loading = true; Model = Profile.Model; _loading = false;
            FillModelChoices();
            RefreshChanges();
            foreach (var n in new[] { nameof(IsOtherEngine), nameof(IsGufoServer), nameof(IsGufoText), nameof(ShowSpeedUpTile), nameof(ShowIdleStop), nameof(ModelIsHandPicked),
                                      nameof(HandPickedText), nameof(HasModelQuality), nameof(ModelQualityUrl), nameof(MtpAvailable), nameof(ModelName), nameof(CardTitle) })
                OnPropertyChanged(n);
            NotifyEngine();
            EngineSwitched?.Invoke();
        }
    }

    /// <summary>Raised after the engine changed, so the Overview cards follow.</summary>
    public event Action? EngineSwitched;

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
    public void EnginesChanged() => NotifyEngine();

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
                    choices.Add(GgufChoice(f));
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
        // llama.cpp and its kin load a file: a folder with one model gives that model (and its vision part, if wanted).
        if (EngineDef is { } e && Engines.TakesGgufFile(e))
        {
            var models = GgufFiles.ModelsIn(dir);
            if (models.Count != 1)
            {
                Shell.Info(models.Count == 0
                    ? $"There's no GGUF model in {dir}. {e.Name} loads a GGUF file: choose one with File..."
                    : $"{dir} has {models.Count} models. {e.Name} loads one GGUF file: choose it with File...");
                return;
            }
            UsePicked(GgufFiles.Resolve(dir), dir);
            return;
        }
        if (ModelChoices.All(c => c.Value != dir)) ModelChoices.Add(new ModelChoice(dir, Path.GetFileName(dir), "Folder  ·  " + dir));
        Model = dir;
    }
}
