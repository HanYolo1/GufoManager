using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gateway;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>One connection on the Connect page.</summary>
public sealed record ConnectionRow(string Id, string Name, string Glyph, string Detail, string State, bool Waiting, bool Paused)
{
    public string PauseText => Paused ? "Resume" : "Pause";
    public string AllowName => $"Allow {Name}";
    public string RefuseName => $"Don't allow {Name}";
    public string EditName => $"Edit {Name}";
    public string MoreName => $"More for {Name}";
}

/// <summary>Connect > Connections: everything that may use the models with a key of its own.</summary>
public sealed partial class GatewayViewModel
{
    public ObservableCollection<ConnectionRow> Connections { get; } = new();
    public bool HasConnections => Connections.Count > 0;
    public bool NoConnections => !HasConnections && !HasExistingKey;
    public int Waiting => _asking.Count;
    /// <summary>Connections that used their key for the first time, and from where.</summary>
    private readonly Dictionary<string, string> _asking = new();
    private DateTime _seenSaved;

    /// <summary>Why the list couldn't be read, or what must be on before connections work; empty when all is well.</summary>
    public string ConnectionsNote => _host.Connections.Problem ?? (!HasConnections ? ""
        : !IsOn ? "The Gateway is off, so no connection works now."
        : !NetworkOn && Saved.Any(c => !c.OnThisPc) ? "Other devices aren't let in now, so connections from phones and other PCs don't work." : "");
    public bool CanLetIn => HasConnections && _host.Connections.Problem is null && ConnectionsNote.Length > 0;

    public bool HasExistingKey => _host.Connections.Data.ExistingKeyHash is not null;
    public string ExistingText
    {
        get
        {
            var a = AccessNow;
            var may = a.ManageInEffect ? "start, stop, switch and edit" : a.McpControlInEffect ? "start, stop and switch" : a.Mcp ? "use models, read the tools" : "use models";
            return $"One shared key from before connections  ·  all models  ·  {may}";
        }
    }

    private List<Connection> Saved => _host.Connections.Data.Connections;

    private void RefreshConnections()
    {
        var now = DateTime.UtcNow;
        var rows = Saved.Select(c => new ConnectionRow(c.Id, c.Name,
            c.Kind switch { ConnectionKind.Device => "\uE8EA", ConnectionKind.Agent => "\uE99A", _ => "\uE737" },
            Describe(c) + (c is { Approved: true, Paused: false } ? "  ·  " + (c.LastSeen is { } t ? "used " + Ago(t.ToLocalTime()) : "not used yet") : ""),
            // A second line only for what needs a look.
            _asking.TryGetValue(c.Id, out var from) ? $"Wants to connect from {from}. Allow it only if that's its address" : c.Paused ? "Paused" : c.Expired(now) ? "Its key wasn't used in time: make a new one"
                : !c.Approved ? "Waiting for its first use" : "",
            _asking.ContainsKey(c.Id), c.Paused)).ToList();
        if (!rows.SequenceEqual(Connections)) { Connections.Clear(); foreach (var r in rows) Connections.Add(r); }
        foreach (var n in new[] { nameof(HasConnections), nameof(NoConnections), nameof(ConnectionsNote), nameof(CanLetIn), nameof(HasExistingKey), nameof(ExistingText), nameof(Waiting), nameof(NavBadge), nameof(NavBadgeTip) })
            OnPropertyChanged(n);
    }

    private static string Ago(DateTime t) => t.Date == DateTime.Today ? "at " + t.ToString("t", CultureInfo.CurrentCulture) : t.ToString("d MMM", CultureInfo.CurrentCulture);

    private string Describe(Connection c)
    {
        var groups = _host.Settings.Groups.Where(g => c.Groups.Contains(g.Id)).Select(g => g.Name).ToList();
        return (c.AllModels ? "All models" : groups.Count == 0 ? "No groups, so no models" : string.Join(", ", groups)) +
            (c.MayEdit ? "  ·  use, start and edit groups" : c.MayStart ? "  ·  use and start" : "  ·  use what runs") + (c.Tasks ? _host.Connections.Data.Tasks.FromDevices ? "  ·  run tasks" : "  ·  run tasks (off)" : "") + (c.OnlyFrom is { Length: > 0 } f ? $"  ·  only from {f}" : "");
    }

    /// <summary>Saves the list and gives it to the running Gateway, which ends what a removed or narrowed connection still receives.</summary>
    private bool SaveConnections()
    {
        // The Gateway first: even if the disk refuses the file, a removed connection is out now.
        if (_gateway is not null) { _gateway.SharedKeyHash = _host.Connections.Data.ExistingKeyHash; _gateway.Connections = Saved; }
        bool ok = true;
        try { _host.Connections.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ok = false;
            Shell.Error("Couldn't save the list of connections, so this change lasts only until Gufo Manager closes: " + ErrorHints.Explain(e));
        }
        RefreshConnections();
        return ok;
    }

    private Connection? Find(ConnectionRow? row) => row is null ? null : Saved.FirstOrDefault(c => c.Id == row.Id);

    [RelayCommand]
    private void AddConnection()
    {
        if (_host.Connections.Problem is { } p && !Shell.ConfirmRisky(p + "\n\nStart a new list? The old file is kept beside it.", "Connections")) return;
        var w = new ConnectionWindow(null, Saved, _host.Settings.Groups) { Owner = Application.Current?.MainWindow };
        if (w.ShowDialog() != true) return;
        var c = new Connection { Id = Guid.NewGuid().ToString("N") };
        w.ApplyTo(c);
        // Something on this PC is in the user's hands already; another device is approved when it first connects.
        var key = c.NewKey(DateTime.UtcNow, approved: c.OnThisPc);
        Saved.Add(c);
        if (!SaveConnections()) { Saved.Remove(c); SaveQuietly(); return; }
        _host.Activity.Record($"Connection added: {c.Name} ({Describe(c)})");
        if (!IsOn) TurnOnCommand.Execute(null);
        if (!c.OnThisPc && !NetworkOn) NetworkOn = true;   // asks first
        RefreshConnections();
        ShowKeyOnce(c, key);
    }

    /// <summary>A group a connection made is one it may use.</summary>
    public void AddGroupTo(Connection c, string groupId)
    {
        if (Saved.FirstOrDefault(x => x.Id == c.Id) is not { AllModels: false } saved || saved.Groups.Contains(groupId)) return;
        saved.Groups.Add(groupId);
        SaveConnections();
    }

    private void SaveQuietly()
    {
        if (_gateway is not null) { _gateway.SharedKeyHash = _host.Connections.Data.ExistingKeyHash; _gateway.Connections = Saved; }
        RefreshConnections();
    }

    /// <summary>Sets an app up with a connection's address and key; returns what was done ("" for nothing).</summary>
    public Func<Connection, string, string, Task<string>>? SetUpApp { get; set; }

    private void ShowKeyOnce(Connection c, string key)
    {
        var urls = c.OnThisPc ? new List<string> { Address } : DeviceUrls.Where(u => u.Url.EndsWith("/v1", StringComparison.Ordinal) && !u.Url.EndsWith("/gufo/v1", StringComparison.Ordinal)).Select(u => u.Url).ToList();
        new ConnectionKeyWindow(c.Name, urls, key, c.OnThisPc, MainViewModel.SetUpChoices(c.Kind), app => SetUpApp?.Invoke(c, key, app) ?? Task.FromResult("")) { Owner = Application.Current?.MainWindow }.ShowDialog();
    }

    [RelayCommand]
    private void EditConnection(ConnectionRow? row)
    {
        if (Find(row) is not { } c) return;
        var w = new ConnectionWindow(c, Saved, _host.Settings.Groups) { Owner = Application.Current?.MainWindow };
        if (w.ShowDialog() != true || !Saved.Contains(c)) return;
        var before = (c.Name, Describe(c));
        w.ApplyTo(c);
        SaveConnections();
        if (before != (c.Name, Describe(c))) _host.Activity.Record($"Connection changed: {c.Name} ({Describe(c)}; it was {before.Item1}, {before.Item2})");
    }

    [RelayCommand]
    private void PauseConnection(ConnectionRow? row)
    {
        if (Find(row) is not { } c) return;
        c.Paused = !c.Paused;
        _asking.Remove(c.Id);
        SaveConnections();
        _host.Activity.Record(c.Paused ? $"Connection paused: {c.Name}" : $"Connection resumed: {c.Name}");
    }

    [RelayCommand]
    private void RenewConnection(ConnectionRow? row)
    {
        if (Find(row) is not { } c) return;
        if (!Shell.ConfirmRisky($"The key {c.Name} uses now stops working at once. Make a new one?", "New key")) return;
        var key = c.NewKey(DateTime.UtcNow, approved: c.OnThisPc);
        _asking.Remove(c.Id);
        if (!SaveConnections()) return;
        _host.Activity.Record($"Connection {c.Name}: a new key; the old one no longer works");
        ShowKeyOnce(c, key);
    }

    [RelayCommand]
    private void RemoveConnection(ConnectionRow? row)
    {
        if (Find(row) is not { } c) return;
        if (!Shell.ConfirmRisky($"{c.Name} loses access at once, and anything it's receiving ends. Your other connections aren't affected. Remove it?", "Remove a connection")) return;
        Saved.Remove(c);
        _asking.Remove(c.Id);
        SaveConnections();
        _host.Activity.Record($"Connection removed: {c.Name}");
    }

    [RelayCommand]
    private void AllowConnection(ConnectionRow? row)
    {
        if (Find(row) is not { } c || !_asking.Remove(c.Id, out var from)) return;
        if (c.Expired(DateTime.UtcNow))
        {
            RefreshConnections();
            Shell.Info($"{c.Name}'s key is more than an hour old, so it no longer works. Make a new key for it.", "Connections");
            return;
        }
        c.Approved = true;
        SaveConnections();
        _host.Activity.Record($"Connection allowed: {c.Name}, first used from {from}");
    }

    [RelayCommand]
    private void RefuseConnection(ConnectionRow? row)
    {
        if (Find(row) is not { } c || !_asking.Remove(c.Id, out var from)) return;
        c.Paused = true;
        SaveConnections();
        _host.Activity.Record($"Connection not allowed: {c.Name}, tried from {from}. It's paused; make a new key if someone else may have it");
    }

    /// <summary>A key's first use: the list asks, and one notification says so.</summary>
    private void AskApproval(string id, string from)
    {
        if (Saved.FirstOrDefault(c => c.Id == id) is not { Approved: false, Paused: false } c || !_asking.TryAdd(id, from)) return;
        RefreshConnections();
        _host.Activity.Record($"{c.Name} wants to connect from {from}");
        _host.RaiseNotify("Gufo Manager", $"{c.Name} wants to connect from {from}. If that's its address, allow it on the Connect page.", page: Pages.Connect);
    }

    /// <summary>Last use, saved at most every 5 minutes.</summary>
    private void Seen(string id, DateTime at)
    {
        if (Saved.FirstOrDefault(c => c.Id == id) is not { } c) return;
        c.LastSeen = at.ToUniversalTime();
        if (DateTime.UtcNow - _seenSaved < TimeSpan.FromMinutes(5)) return;
        _seenSaved = DateTime.UtcNow;
        try { _host.Connections.Save(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>"Existing devices": a new shared key, shown once.</summary>
    [RelayCommand]
    private void NewKey()
    {
        if (!Shell.ConfirmRisky("Devices using the shared key stop getting answers until you give them the new one. A connection for each device is safer: you can then remove one without the others. Make a new shared key?", "Existing devices"))
            return;
        var key = "gm-" + Core.Settings.AppSettings.NewMcpToken();
        _host.Connections.Data.ExistingKeyHash = Keys.Hash(key);
        SaveConnections();
        AccessChanged();
        _host.Activity.Record("Existing devices: a new shared key; the old one no longer works");
        ShowKeyOnce(new Connection { Name = "Existing devices", Kind = ConnectionKind.Device }, key);
    }

    [RelayCommand]
    private void RemoveExistingKey()
    {
        if (!Shell.ConfirmRisky("Every device that uses the shared key loses access at once. Add a connection for each one you still use. Remove the shared key?", "Existing devices")) return;
        _host.Connections.Data.ExistingKeyHash = null;
        SaveConnections();
        AccessChanged();
        _host.Activity.Record("Existing devices: the shared key was removed");
    }
}
