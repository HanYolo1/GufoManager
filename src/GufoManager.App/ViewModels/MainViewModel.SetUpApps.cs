using System.Diagnostics;
using GufoManager.App.Services;
using GufoManager.Core.Gateway;
using GufoManager.Core.Mcp;
using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.App.ViewModels;

/// <summary>An app the key window can set up for a new connection.</summary>
public sealed record SetUpChoice(string Id, string Name) { public override string ToString() => Name; }

/// <summary>
/// Setting an app or agent up with its own connection, while its key is on screen (it's never kept). The same as the
/// buttons under On this PC: the exact change first, a copy of the file, and Undo. Claude Code is set up with its own command.
/// </summary>
public sealed partial class MainViewModel
{
    public static IReadOnlyList<SetUpChoice> SetUpChoices(ConnectionKind kind) => kind switch
    {
        ConnectionKind.Agent => new SetUpChoice[]
        {
            new("claude", "Claude Code"), new("hermes", "Hermes"), new("vscode", "VS Code (Copilot)"), new("continue", "Continue"),
            new("lmstudio", "LM Studio"), new("program", "Another agent (copy its settings)"),
        },
        ConnectionKind.App => new SetUpChoice[] { new("continue-model", "Continue") },
        _ => Array.Empty<SetUpChoice>(),
    };

    /// <summary>Sets the app up and says what happened, or "" when nothing did.</summary>
    private async Task<string> SetUpAppAsync(Connection connection, string key, string app)
    {
        var baseUrl = Gateway.Address;
        var c = new McpConnection(true, baseUrl[..^"/v1".Length] + "/mcp", AppHost.ExePath, key);
        var before = TextServer.CopiedText;
        TextServer.CopiedText = "";
        try
        {
            if (app != "continue-model" && !_host.Settings.McpEnabled)
                Shell.Info("Agent tools are turned off on the Connect page (Connections), so this agent gets an error until you turn them on.", connection.Name);
            switch (app)
            {
                case "claude": return await SetUpClaudeAsync(c);
                case "hermes": WriteMcpHermes(c); break;
                case "vscode": WriteMcpVsCode(c); break;
                case "continue": WriteMcpContinue(c); break;
                case "lmstudio": WriteMcpLmStudio(c); break;
                case "continue-model": SetUpContinueModel(connection, c, baseUrl, key); break;
                case "program":
                    Shell.CopySecret(McpClientConfig.AsProgram(AppHost.ExePath, key));
                    return "Copied settings that start Gufo Manager as a program, with this key.";
            }
            return TextServer.CopiedText;
        }
        finally { TextServer.CopiedText = before; }
    }

    private void SetUpContinueModel(Connection connection, McpConnection c, string baseUrl, string key)
    {
        var scope = ScopeOf(connection);
        var chat = _host.Settings.Servers.Where(p => p.Kind == ServerKind.Llm && p.Model.Length > 0 && scope.Models.Contains(p.Id)).ToList();
        if ((chat.FirstOrDefault(p => p == Main.Profile) ?? chat.FirstOrDefault()) is not { } model)
        {
            Shell.Info("This connection's groups have no text model for Continue to use.", "Continue");
            return;
        }
        var path = McpAppFiles.ContinueConfigPath;
        try
        {
            if (!File.Exists(path)) { Shell.Info($"Continue's config.yaml wasn't found ({path}). Continue makes it the first time it starts.", "Continue"); return; }
            var existing = File.ReadAllText(path);
            var name = model.Nickname.Length > 0 ? model.Nickname : model.Model;
            ApplyModelFile(path, existing, McpAppFiles.PlanContinueModel(existing, baseUrl, name, key), name, c);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Shell.Error($"Couldn't change {path}: {ErrorHints.Explain(e)}"); }
    }

    private void ApplyModelFile(string path, string existing, McpClientConfig.McpFilePlan plan, string model, McpConnection c) =>
        ApplyMcpFile(c, "Continue", path, existing, plan, "", $"a model named \"{McpAppFiles.ContinueModelName}\" ({model}) in its models list", "Continue picks it up when it reloads its settings.", model: true);

    private async Task<string> SetUpClaudeAsync(McpConnection c)
    {
        var command = McpClientConfig.ClaudeCode(c);
        // A test copy never changes the real Claude Code.
        var exe = Core.Settings.SettingsStore.TestRoot is null
            ? McpClientConfig.FindClaude(Environment.GetEnvironmentVariable("PATH"), McpClientConfig.Home, File.Exists) : null;
        if (exe is null)
        {
            if (!Shell.Confirm("Claude Code's program wasn't found on this PC. Copy the command instead, to run in a terminal yourself? It holds this connection's key.", "Claude Code")) return "";
            Shell.CopySecret(command);
            return "Copied the command for Claude Code.";
        }
        if (!Shell.ConfirmConnect("Add to Claude Code", "Claude Code gets Gufo Manager's tools through its own command. Gufo Manager doesn't edit its settings file. Claude Code keeps the whole key there, as plain text.", exe,
                "The command Gufo Manager runs:", McpClientConfig.HideTokens(command), null, null,
                "If Claude Code already has a \"gufo-manager\" entry, Gufo Manager asks before replacing it. Claude Code sees the tools in new sessions.", "Run")) return "";
        var (code, text) = await RunClaudeAsync(exe, McpClientConfig.ClaudeAdd(c));
        bool replaced = false;
        if (code != 0 && text.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            if (!Shell.ConfirmRisky("Claude Code already has a \"gufo-manager\" entry. Replace it with this connection? The old entry can't be put back from here.", "Claude Code")) return "";
            (code, text) = await RunClaudeAsync(exe, McpClientConfig.ClaudeRemove);
            if (code == 0) { replaced = true; (code, text) = await RunClaudeAsync(exe, McpClientConfig.ClaudeAdd(c)); }
        }
        if (code != 0)
        {
            _host.Activity.Record("Claude Code didn't take Gufo Manager's tools" + (replaced ? "; its old entry was removed" : ""), problem: true);
            Shell.Error("Claude Code's command didn't work" + (replaced ? ", and its old entry is already removed" : "") + ":\n\n" + SafeText.Line(McpClientConfig.HideTokens(text), 400));
            return "";
        }
        _host.Activity.Record("Added Gufo Manager's tools to Claude Code" + (replaced ? ", replacing its old entry" : ""));
        if (!replaced) UndoBar.Instance.Offer("Added Gufo Manager's tools to Claude Code.", async () =>
        {
            var (undone, why) = await RunClaudeAsync(exe, McpClientConfig.ClaudeRemove);
            if (undone != 0) Shell.Error("Claude Code didn't remove the entry:\n\n" + SafeText.Line(McpClientConfig.HideTokens(why), 400));
            return undone == 0;
        });
        return "Added to Claude Code.";
    }

    private static async Task<(int Code, string Text)> RunClaudeAsync(string exe, IReadOnlyList<string> args)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, WorkingDirectory = McpClientConfig.Home };
        foreach (var a in args) info.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(info) ?? throw new InvalidOperationException("it didn't start");
            p.StandardInput.Close();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var output = p.StandardOutput.ReadToEndAsync(limit.Token);
            var error = p.StandardError.ReadToEndAsync(limit.Token);
            try { await p.WaitForExitAsync(limit.Token); return (p.ExitCode, (await output + " " + await error).Trim()); }
            catch (OperationCanceledException) { p.Kill(entireProcessTree: true); return (-1, "It took longer than 30 seconds."); }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return (-1, e.Message); }
    }
}
