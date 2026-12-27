using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Mcp;
using GufoManager.Core.Settings;

namespace GufoManager.App.ViewModels;

/// <summary>
/// Connect > Connections, what isn't a connection: programs on this PC without one, devices with the shared key, and the
/// switch that turns the agent tools off for everyone. With each connection's own permission, this is the one place that
/// says what agents may do (<see cref="AgentAccess"/>).
/// </summary>
public sealed partial class GatewayViewModel
{
    /// <summary>The agent tools' switch, port, token or permissions changed: the endpoint starts again.</summary>
    public event Action? ToolsChanged;

    /// <summary>Why the tools can't be reached though they're on (their port is taken); empty when all is well.</summary>
    [ObservableProperty] private string _toolsProblem = "";
    /// <summary>What Copy token or New token did, in the window.</summary>
    [ObservableProperty] private string _tokenText = "";

    /// <summary>Agent tools for anyone: programs, connections and devices.</summary>
    public bool ToolsOn
    {
        get => _host.Settings.McpEnabled;
        set
        {
            if (_host.Settings.McpEnabled == value) return;
            _host.Settings.McpEnabled = value;
            _host.Save();
            ToolsNowDiffer();
        }
    }
    public bool ToolsOff => !ToolsOn;

    private void ToolsNowDiffer()
    {
        OnPropertyChanged(nameof(ToolsOn)); OnPropertyChanged(nameof(ToolsOff));
        AccessChanged();
        ToolsChanged?.Invoke();
    }

    private static string Words(ToolAccess a) => a switch
    {
        ToolAccess.Edit => "see, start and stop models, edit groups and model settings",
        ToolAccess.Start => "see, start and stop models",
        ToolAccess.Read => "only see what runs",
        _ => "no agent tools",
    };

    public string ProgramsText
    {
        get
        {
            var s = _host.Settings;
            var may = AgentAccess.Programs(s);
            return "Agent tools  \u00b7  " + (!s.McpEnabled ? "off" : Words(may) + (may < ToolAccess.Start ? "" : s.McpTokenRequired ? "  \u00b7  with the token" : "  \u00b7  no token needed"));
        }
    }

    /// <summary>Devices that need no key of their own: those with the shared key, or any on the networks when no key is asked for.</summary>
    public bool HasExisting => HasExistingKey || (NetworkOn && !RequireKey);
    public string ExistingName => RequireKey ? "Existing devices" : "Devices without a key";
    public string ExistingText
    {
        get
        {
            var a = AccessNow;
            return (RequireKey ? "One shared key from before connections" : "No key asked for: any device on your networks") + "  \u00b7  all models  \u00b7  " +
                (a.Tools == ToolAccess.None ? "use models" : "use models; agent tools: " + Words(a.Tools)) + (a.RestInEffect ? "  \u00b7  REST API" : "");
        }
    }

    [RelayCommand]
    private void EditPrograms()
    {
        var s = _host.Settings;
        TokenText = "";
        var w = new AccessWindow(this, s) { Owner = Application.Current?.MainWindow };
        if (w.ShowDialog() != true) return;
        var before = (AgentAccess.Programs(s), s.McpTokenRequired, s.McpPort);
        if (before == (w.Access, w.TokenRequired, w.Port)) return;
        AgentAccess.SetPrograms(s, w.Access);
        s.McpTokenRequired = w.TokenRequired;
        s.McpPort = w.Port;
        s.EnsureMcpToken();
        _host.Save();
        if (before.Item1 != w.Access || before.McpTokenRequired != w.TokenRequired)
            _host.Activity.Record($"Programs without a connection: {Words(w.Access)}" +
                (w.Access < ToolAccess.Start ? "" : w.TokenRequired ? ", with the token" : ", no token needed"));
        ToolsNowDiffer();
    }

    [RelayCommand]
    private void EditExisting()
    {
        var s = _host.Settings;
        var w = new AccessWindow(s, ExistingName) { Owner = Application.Current?.MainWindow };
        if (w.ShowDialog() != true || (AgentAccess.Devices(s), s.GatewayRest) == (w.Access, w.Rest)) return;
        AgentAccess.SetDevices(s, w.Access, w.Rest);
        _host.Save();
        AccessChanged();
        _host.Activity.Record($"{ExistingName}: agent tools: {Words(w.Access)}" + (s.GatewayRest ? ", also as a REST API" : "") +
            (NetworkOn ? "" : " (other devices aren't allowed right now)"));
    }

    /// <summary>Review fix: replaces the MCP token, so apps with the old one can no longer control servers.</summary>
    [RelayCommand]
    private void NewMcpToken()
    {
        if (!Shell.Confirm("Make a new token?\n\nPrograms with the old one can no longer start or stop models " +
                           "(they can still see what runs). Set them up again on Connect > On this PC to give them the new one.", "New token")) return;
        _host.Settings.McpToken = AppSettings.NewMcpToken();
        _host.Save();
        _host.Activity.Record("Made a new MCP token; the old one no longer works");
        TokenText = "New token made. The old one no longer works.";
    }

    /// <summary>0.44.0: copies the MCP token, for an app set up by hand ("Authorization: Bearer ...").</summary>
    [RelayCommand]
    private void CopyMcpToken()
    {
        if (_host.Settings.McpTokenInUse is not { } t) { TokenText = "There's no token yet. Save first."; return; }
        Shell.CopySecret(t);
        TokenText = "Copied. Send it as the header \"Authorization: Bearer <token>\".";
    }
}
