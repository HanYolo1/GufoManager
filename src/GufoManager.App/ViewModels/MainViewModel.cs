using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;

namespace GufoManager.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _timer;
    private bool _polling;

    public ServerViewModel TextServer { get; private set; }
    public ModelsViewModel Models { get; }
    public UpdatesViewModel Updates { get; }
    public SettingsViewModel Settings { get; }

    [ObservableProperty] private string _headerTitle = "Checking...";
    [ObservableProperty] private string _headerDetail = "";
    [ObservableProperty] private Brush _headerDot = Brushes.Gray;
    [ObservableProperty] private int _selectedTab;

    public static string AppVersion => $"Gufo Manager {typeof(MainViewModel).Assembly.GetName().Version?.ToString(3)}";

    /// <summary>Raised after every status poll (for the tray icon).</summary>
    public event Action? StatusUpdated;

    public MainViewModel(AppHost host)
    {
        _host = host;
        TextServer = new ServerViewModel(host, host.Settings.Servers[0]);
        Models = new ModelsViewModel(host);
        Updates = new UpdatesViewModel(host);
        Settings = new SettingsViewModel(host);

        Models.ModelsChanged += () => TextServer.FillModelChoices();
        Updates.GufoChanged += async () => { await Models.RefreshAsync(); TextServer.FillModelChoices(); };
        Settings.Saved += async () => { await Updates.LoadInstalledAsync(); await Models.RefreshAsync(); TextServer.FillModelChoices(); };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += async (_, _) => await PollAsync();
    }

    public async Task StartAsync()
    {
        TextServer.FillModelChoices();
        await PollAsync();
        _timer.Start();
        await Updates.LoadInstalledAsync();
        await Models.RefreshAsync();
    }

    partial void OnSelectedTabChanged(int value)
    {
        // Tabs: 0 Server, 1 Models, 2 Updates, 3 Connect apps, 4 Settings.
        if (value == 1 && !Models.Jobs.IsBusy) _ = Models.RefreshAsync();
        if (value == 4) Settings.RefreshEnvironment();
    }

    /// <summary>Every two seconds: server state, download progress, the log.</summary>
    private async Task PollAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var procs = await Task.Run(GufoProcesses.List);
            var st = await _host.Servers.GetStatusAsync(TextServer.Profile, procs);
            TextServer.ApplyStatus(st);
            UpdateHeader(st);
            if (SelectedTab == 0) TextServer.RefreshLog();
            await Models.PollDownloadsAsync(procs);
            StatusUpdated?.Invoke();
        }
        catch (Exception) { /* a failed poll is retried on the next tick */ }
        finally { _polling = false; }
    }

    private void UpdateHeader(ServerStatus st)
    {
        HeaderTitle = TextServer.StatusText;
        HeaderDetail = TextServer.StatusDetail;
        HeaderDot = st.State switch
        {
            ServerState.Running => new SolidColorBrush(Color.FromRgb(60, 220, 130)),
            ServerState.Starting => new SolidColorBrush(Color.FromRgb(255, 191, 92)),
            _ => Brushes.Gray,
        };
    }

    public void StopPolling() => _timer.Stop();
}
