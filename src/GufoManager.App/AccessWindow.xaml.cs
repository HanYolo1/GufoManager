using System.Globalization;
using System.Windows;
using GufoManager.App.Services;
using GufoManager.App.ViewModels;
using GufoManager.Core.Mcp;
using GufoManager.Core.Settings;

namespace GufoManager.App;

/// <summary>What programs without a connection, or devices with the shared key, may do with the agent tools. Nothing changes until Save.</summary>
public partial class AccessWindow : Window
{
    private readonly ToolAccess _was;
    private readonly bool _programs, _tokenWas;

    /// <summary>Programs on this PC without a connection.</summary>
    public AccessWindow(GatewayViewModel vm, AppSettings s) : this(AgentAccess.Programs(s), programs: true)
    {
        DataContext = vm;
        Intro.Text = "Any program on this PC that uses the agent tools without a key of its own. It can use all models. To give one agent less or more than the others, add a connection for it.";
        // Asked for by default once they may start models; the tick can be taken away.
        _tokenWas = s.McpTokenRequired;
        TokenBox.IsChecked = s.McpTokenRequired || _was < ToolAccess.Start;
        TokenButtons.Visibility = s.McpTokenInUse is null ? Visibility.Collapsed : Visibility.Visible;
        PortBox.Text = s.McpPort.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Devices without a key of their own.</summary>
    public AccessWindow(AppSettings s, string name) : this(AgentAccess.Devices(s), programs: false)
    {
        Title = Heading.Text = name;
        Intro.Text = (s.GatewayRequireKey ? "Devices with the one shared key from before connections." : "Any device on the networks you allow, since no key is asked for.") +
            " They can use all models. A connection for each device lets you choose for each one, and remove one without the others.";
        RestBox.IsChecked = s.GatewayRest;
        if (!s.GatewayRequireKey) NoKey.Visibility = Visibility.Visible;
    }

    private AccessWindow(ToolAccess now, bool programs)
    {
        InitializeComponent();
        MaxHeight = Math.Max(500, SystemParameters.WorkArea.Height - 32);
        _was = now; _programs = programs;
        LevelNone.Visibility = RestBox.Visibility = programs ? Visibility.Collapsed : Visibility.Visible;
        ProgramsPanel.Visibility = programs ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in new[] { LevelNone, LevelRead, LevelStart, LevelEdit })
            b.Checked += (_, _) =>
            {
                TokenPanel.Visibility = Access >= ToolAccess.Start ? Visibility.Visible : Visibility.Collapsed;
                RestBox.IsEnabled = Access > ToolAccess.None;
            };
        var chosen = now switch { ToolAccess.Edit => LevelEdit, ToolAccess.Start => LevelStart, ToolAccess.Read => LevelRead, _ => LevelNone };
        chosen.IsChecked = true;
        Loaded += (_, _) => chosen.Focus();
    }

    public ToolAccess Access => LevelEdit.IsChecked == true ? ToolAccess.Edit : LevelStart.IsChecked == true ? ToolAccess.Start
        : LevelRead.IsChecked == true || _programs ? ToolAccess.Read : ToolAccess.None;
    public bool Rest => RestBox.IsChecked == true && Access > ToolAccess.None;
    public bool TokenRequired => Access < ToolAccess.Start ? _tokenWas : TokenBox.IsChecked == true;
    public int Port => int.TryParse(PortBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : 0;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_programs && !McpSettings.ValidPort(Port))
        {
            Problem.Text = "The port must be between 1024 and 65535."; Problem.Visibility = Visibility.Visible;
            return;
        }
        // More than they may do now asks once more.
        if (Access > _was && Access >= ToolAccess.Start && !Shell.ConfirmRisky(
                (_programs ? "Programs without a connection" : Title) + " will be able to start and stop your models and switch groups" +
                (Access == ToolAccess.Edit ? ", and to make, change and delete groups and model settings" : "") + ". " +
                (_programs && TokenRequired ? "Programs you set up before need setting up again on Connect > On this PC, so they get the token. " : "") +
                "Each action is written to Activity. Allow it?", Title)) return;
        DialogResult = true;
    }
}
