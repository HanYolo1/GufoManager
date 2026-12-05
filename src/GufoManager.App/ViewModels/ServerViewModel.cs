using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>One server profile: its settings as edited, its live state and its log.</summary>
public sealed partial class ServerViewModel : ObservableObject
{
    private readonly AppHost _host;
    private string _lastLog = "";
    private ServerState? _lastState;
    private bool _stopRequested;

    public ServerProfile Profile { get; }

    public ServerViewModel(AppHost host, ServerProfile profile)
    {
        _host = host;
        Profile = profile;
        LoadFromProfile();
    }

    // ---- settings as shown in the form (applied on Start / Apply & restart)
    [ObservableProperty] private string _model = "";
    [ObservableProperty] private string _contextText = "";
    [ObservableProperty] private int _sessions;
    [ObservableProperty] private int _port;
    [ObservableProperty] private bool _mtp;
    [ObservableProperty] private string _extraArgs = "";
    [ObservableProperty] private bool _startAutomatically;

    public ObservableCollection<string> ModelChoices { get; } = new();
    public IReadOnlyList<string> ContextChoices { get; } = new[] { "8192", "32768", "65536", "131072", "262144" };

    // ---- live state
    [ObservableProperty] private ServerState _state = ServerState.Stopped;
    [ObservableProperty] private string _statusText = "Checking...";
    [ObservableProperty] private string _statusDetail = "";
    [ObservableProperty] private string _servedModel = "";
    [ObservableProperty] private string _logText = "";
    [ObservableProperty] private bool _busy;

    public string Name => Profile.Name;
    public string KindName => Profile.Kind.DisplayName();
    public bool IsText => Profile.Kind == ServerKind.Llm;
    public string BaseUrl => $"http://127.0.0.1:{Profile.Port}/v1";
    public string LogFile => _host.Settings.LogFileFor(Profile);
    public bool IsRunning => State != ServerState.Stopped;
    public bool MtpAvailable => ServerArgs.SupportsMtp(Model);

    partial void OnModelChanged(string value) => OnPropertyChanged(nameof(MtpAvailable));

    partial void OnStateChanged(ServerState value)
    {
        OnPropertyChanged(nameof(IsRunning));
        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
    }

    private void LoadFromProfile()
    {
        Model = Profile.Model;
        ContextText = Profile.Context.ToString();
        Sessions = Profile.Sessions;
        Port = Profile.Port;
        Mtp = Profile.Mtp;
        ExtraArgs = Profile.ExtraArgs;
        StartAutomatically = Profile.StartAutomatically;
    }

    /// <summary>Copies the form into the profile and saves; false (with a message) if something is invalid.</summary>
    private bool ApplyToProfile()
    {
        if (!int.TryParse(ContextText.Trim(), out var ctx) || ctx < 0)
        { Shell.Info("Context must be a number of tokens, for example 131072 (or 0 for the model's own)."); return false; }
        if (string.IsNullOrWhiteSpace(Model)) { Shell.Info("Choose a model first."); return false; }
        if (Port is < 1024 or > 65535) { Shell.Info("Choose a port between 1024 and 65535."); return false; }
        Profile.Model = Model.Trim();
        Profile.Context = ctx;
        Profile.Sessions = Sessions;
        Profile.Port = Port;
        Profile.Mtp = Mtp;
        Profile.ExtraArgs = ExtraArgs.Trim();
        Profile.StartAutomatically = StartAutomatically;
        _host.Save();
        OnPropertyChanged(nameof(BaseUrl));
        return true;
    }

    partial void OnStartAutomaticallyChanged(bool value)
    {
        if (Profile.StartAutomatically == value) return;
        Profile.StartAutomatically = value;
        _host.Save();
    }

    public void FillModelChoices()
    {
        var s = _host.Settings;
        var current = Model;
        ModelChoices.Clear();
        var man = InstalledManifest.Load(s.ModelsDir);
        if (man is not null) foreach (var m in man.ServableBy(Profile.Kind)) ModelChoices.Add(m.Id);
        if (Profile.Kind == ServerKind.Llm && Directory.Exists(s.GgufDir))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(s.GgufDir, "*.gguf", SearchOption.AllDirectories)
                             .Where(f => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"-0000[2-9]-of-|^mmproj|^mtp-", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                    ModelChoices.Add(f);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        Model = current;
    }

    private bool CanStart() => !Busy && State == ServerState.Stopped;
    private bool CanStop() => !Busy && State != ServerState.Stopped;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (!ApplyToProfile()) return;
        Busy = true;
        try
        {
            _stopRequested = false;
            var err = await Task.Run(() => _host.Servers.Start(Profile));
            if (err is not null) Shell.Info(err);
            else { State = ServerState.Starting; StatusText = "Starting: loading the model..."; }
        }
        finally { Busy = false; RefreshCommands(); }
    }

    [RelayCommand(CanExecute = nameof(CanStop))]
    private async Task StopAsync()
    {
        Busy = true;
        try
        {
            _stopRequested = true;
            StatusText = "Stopping...";
            await _host.Servers.StopAsync(Profile);
            State = ServerState.Stopped;
        }
        finally { Busy = false; RefreshCommands(); }
    }

    [RelayCommand]
    private async Task ApplyAndRestartAsync()
    {
        if (!ApplyToProfile()) return;
        Busy = true;
        try
        {
            _stopRequested = true;
            StatusText = "Restarting...";
            var err = await _host.Servers.RestartAsync(Profile);
            _stopRequested = false;
            if (err is not null) Shell.Info(err);
            else State = ServerState.Starting;
        }
        finally { Busy = false; RefreshCommands(); }
    }

    /// <summary>Starts or stops, for the tray menu.</summary>
    public async Task ToggleAsync()
    {
        if (State == ServerState.Stopped) await StartAsync(); else await StopAsync();
    }

    [RelayCommand]
    private void Browse()
    {
        var f = Shell.PickFile("Choose a GGUF (for split files, the one ending 00001-of-...)", "GGUF model (*.gguf)|*.gguf", _host.Settings.GgufDir);
        if (f is not null) Model = f;
    }

    [RelayCommand] private void RefreshModels() => FillModelChoices();
    [RelayCommand] private void OpenLog() => Shell.OpenFile(LogFile);
    [RelayCommand] private void OpenLogFolder() => Shell.OpenFolder(Path.GetDirectoryName(LogFile)!);
    [RelayCommand] private void CopyBaseUrl() => Shell.Copy(BaseUrl);
    [RelayCommand] private void CopyModelName() => Shell.Copy(ServedModel);

    private void RefreshCommands()
    {
        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Applies a status poll (UI thread). Notifies when the server comes up or stops by itself.</summary>
    public void ApplyStatus(ServerStatus st)
    {
        var prev = _lastState;
        _lastState = st.State;
        if (!Busy) State = st.State;
        switch (st.State)
        {
            case ServerState.Running:
                ServedModel = st.ServedModels.FirstOrDefault() ?? "";
                StatusText = IsText ? $"Running: {string.Join(", ", st.ServedModels)}" : $"Running on port {Profile.Port}";
                StatusDetail = $"Apps connect to {BaseUrl}" + (st.ContextLength is { } c ? $"   ·   context {c:N0} tokens" : "");
                if (prev == ServerState.Starting) _host.RaiseNotify("Gufo server ready", $"{Name}: {ServedModel} is answering on port {Profile.Port}.");
                break;
            case ServerState.Starting:
                StatusText = "Starting: loading the model...";
                StatusDetail = "This usually takes 10 to 20 seconds. The log below shows progress.";
                break;
            default:
                if (Busy) break;
                ServedModel = "";
                StatusText = "Stopped";
                StatusDetail = "Press Start. If it stops by itself, the reason is at the end of the log.";
                if (prev is ServerState.Running or ServerState.Starting && !_stopRequested)
                    _host.RaiseNotify("Gufo server stopped", $"{Name} stopped by itself. The end of its log says why.");
                break;
        }
        RefreshCommands();
    }

    public void RefreshLog()
    {
        var t = FileTail.Read(LogFile, 96 * 1024);
        if (t == _lastLog) return;
        _lastLog = t;
        var b = new ConsoleBuffer(4000);
        b.Append(t);
        LogText = b.Text;
    }
}
