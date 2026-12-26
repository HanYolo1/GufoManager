using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GufoManager.App.Services;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;
using GufoManager.Core.Settings;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;
/// <summary>The servers.json list for agent harnesses, and the per-harness setup on Connect apps.</summary>
public sealed partial class MainViewModel
{
    // ---- servers.json: the read-only server list for agent harnesses
    private string? _directoryJson;
    /// <summary>servers.json in %APPDATA%\GufoManager (it stayed there when settings.json moved to local AppData).</summary>
    public string ServerDirectoryPath => _host.Store.ServersJsonPath;

    [RelayCommand] private void CopyServerDirectoryPath() { Shell.Copy(ServerDirectoryPath); TextServer.CopiedText = "Copied the path of servers.json."; }
    [RelayCommand] private void OpenServerDirectory() => Shell.OpenFile(ServerDirectoryPath);

    /// <summary>Every server Gufo Manager knows about, as servers.json lists them (the text server first).</summary>
    private List<DirectoryServer> DirectoryServers()
    {
        var t = TextServer;
        var servers = new List<DirectoryServer>
        {
            new(t.State == ServerState.External ? null : t.Profile.Id, t.Profile.Name, t.Profile.Kind.Subcommand(), t.Profile.Kind.DisplayName(),
                t.Profile.Port, t.BaseUrl, t.State == ServerState.External ? (t.ServedModel.Length > 0 ? t.ServedModel : t.Profile.Model)
                    : t.ModelForApps.Length > 0 ? t.ModelForApps : t.Profile.Model,   // 0.59.2: stopped, the name it answered to last
                t.State is ServerState.Running or ServerState.Starting or ServerState.External, t.State == ServerState.External,
                t.State == ServerState.External ? "" : t.Profile.Nickname, t.State != ServerState.External && t.Profile.IsDefaultSetup),
        };
        foreach (var r in OtherServers.Rows.ToList())
            servers.Add(new DirectoryServer(r.Profile?.Id, r.Profile?.Name ?? $"{r.KindTitle} (started elsewhere)", r.Kind.Subcommand(), r.KindTitle,
                r.Port, r.BaseUrl, r.Model.Length > 0 ? r.Model : r.Profile?.Model ?? "", r.IsRunning, !r.IsManaged,
                r.Profile?.Nickname ?? "", r.Profile?.IsDefaultSetup == true));
        return servers;
    }

    /// <summary>0.45.0: what the Gateway may use now (on the UI thread): the servers, and the active group.</summary>
    private Core.Gateway.GatewaySnapshot GatewayNow()
    {
        var t = TextServer;
        var servers = new List<Core.Gateway.GatewayServer>
        {
            new(t.State == ServerState.External ? null : t.Profile.Id, t.Profile.Name, t.Profile.Kind.Subcommand(), t.BaseUrl,
                t.State == ServerState.External ? t.ServedModel : t.ModelForApps,   // 0.59.2: a stopped server is found by its served name too
                t.Profile.Model, t.State is ServerState.Running or ServerState.External,
                t.State is not (ServerState.Running or ServerState.External) && Models.Missing(t.Profile.Model),
                t.State == ServerState.External ? "" : t.Profile.Nickname, t.State != ServerState.External && t.Profile.IsDefaultSetup),
        };
        foreach (var r in OtherServers.Rows.ToList())
            servers.Add(new Core.Gateway.GatewayServer(r.Profile?.Id, r.Profile?.Name ?? $"{r.KindTitle} (started elsewhere)", r.Kind.Subcommand(),
                // 0.61.0: a managed server's served name comes from the server itself (Gufo's own naming), not its settings.
                r.BaseUrl, r.Profile is null ? r.Model : r.IsRunning ? r.ServedModel : "", r.Profile?.Model ?? "", r.IsRunning, !r.IsRunning && r.Profile is { } rp && Models.Missing(rp.Model),
                r.Profile?.Nickname ?? "", r.Profile?.IsDefaultSetup == true));
        var groups = _host.Settings.Groups;
        var now = groups.Count == 0 ? new List<ServerNow>() : ServersNow(details: false);
        return new Core.Gateway.GatewaySnapshot(servers, GroupsInUse(now), groups.ToList()) { StartAny = _host.Settings.GatewayStartAny };
    }

    // ---- Per-harness setup (Connect apps): role-to-model settings from the running servers or a group
    public const string RunningNow = "Servers running now";
    /// <summary>"Servers running now", then each group's name.</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> SetupSources { get; } = new() { RunningNow };
    [ObservableProperty] private string _setupSource = RunningNow;

    private void RefreshSetupSources()
    {
        var names = new[] { RunningNow }.Concat(_host.Settings.Groups.Select(p => p.Name)).ToList();
        if (names.SequenceEqual(SetupSources)) return;
        var keep = SetupSource;
        SetupSources.Clear();
        foreach (var n in names) SetupSources.Add(n);
        SetupSource = names.Contains(keep) ? keep : RunningNow;
    }

    private (HarnessRoles Roles, string Source) SetupRoles()
    {
        var all = DirectoryServers();
        var group = _host.Settings.Groups.FirstOrDefault(p => p.Name == SetupSource);
        var chosen = group is null ? all.Where(s => s.Running) : all.Where(s => s.Id is not null && group.Models.Contains(s.Id));
        return (HarnessRoles.Pick(chosen, TextServer.Profile.Id), group is null ? "servers running now" : $"group \"{group.Name}\"");
    }

    private void CopySetup(string app, Func<HarnessRoles, string, string> build, Func<HarnessRoles, bool> fits, string roleNames)
    {
        var (roles, source) = SetupRoles();
        if (roles.IsEmpty) { TextServer.CopiedText = $"No Gufo servers in {source}: start one, or pick a group."; return; }
        if (!fits(roles)) { TextServer.CopiedText = $"None of the servers in {source} has a {app} role ({roleNames}). Nothing copied."; return; }
        Shell.Copy(build(roles, source));
        var parts = new[] { roles.Main is null ? null : "main model", roles.Second is null ? null : "second text model",
            roles.Embed is null ? null : "embeddings", roles.Rerank is null ? null : "reranker", roles.Asr is null ? null : "speech to text" }.OfType<string>();
        TextServer.CopiedText = $"Copied {app} settings from {source}: {string.Join(", ", parts)}.";
    }

    [RelayCommand] private void CopyHermesRoles() => CopySetup("Hermes", HarnessSetup.Hermes, r => r.Main is not null || r.Asr is not null, "text or speech to text");
    [RelayCommand] private void CopyContinueRoles() => CopySetup("Continue", HarnessSetup.Continue, r => r.Main is not null || r.Embed is not null || r.Rerank is not null, "text, embeddings or reranker");

    /// <summary>servers.json's contents as of now (also MCP's list_models).</summary>
    /// <param name="scope">For a connection limited to some groups: only those, and their models.</param>
    private string BuildServerDirectory(bool managerRunning, ConnectionScope? scope = null)
    {
        var servers = DirectoryServers();
        var groups = _host.Settings.Groups;
        if (scope is not null) { servers = servers.Where(s => s.Id is { } id && scope.Models.Contains(id)).ToList(); groups = scope.Groups; }
        var now = groups.Count == 0 ? new List<ServerNow>() : ServersNow(details: false);
        var active = groups.FirstOrDefault(p => ModelGroups.State(p, now) == GroupState.Running);
        return ServerDirectory.Build(servers, groups.Select(p => new DirectoryProfile(p.Id, p.Name, p.Models.ToList())),
            active?.Id, managerRunning, AppVersion, DateTimeOffset.Now);
    }

    /// <summary>Writes servers.json when something in it changed (every 2 s while running, and once on exit with managerRunning false).</summary>
    public void WriteServerDirectory(bool managerRunning = true)
    {
        try
        {
            var json = BuildServerDirectory(managerRunning);
            if (ServerDirectory.SameExceptTime(json, _directoryJson)) return;
            ServerDirectory.Write(ServerDirectoryPath, json);
            _directoryJson = json;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* tried again in 2 s */ }
    }

    [ObservableProperty] private string _diagnosticsText = "";
}
