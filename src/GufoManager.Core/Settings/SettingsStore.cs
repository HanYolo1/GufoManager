using System.Text.Json;
using System.Text.Json.Serialization;
using GufoManager.Core.Servers;

namespace GufoManager.Core.Settings;

/// <summary>Loads and saves <see cref="AppSettings"/> as JSON.</summary>
public sealed class SettingsStore
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string FilePath { get; }

    /// <summary>The PowerShell launcher's settings, imported on first run.</summary>
    public string? LegacyLauncherConfig { get; init; }

    public SettingsStore(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GufoManager", "settings.json");
        LegacyLauncherConfig = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GufoLauncher", "config.json");
    }

    public AppSettings Load()
    {
        AppSettings? s = null;
        if (File.Exists(FilePath))
        {
            try { s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json); }
            catch (JsonException) { s = null; }
        }
        if (s is null)
        {
            s = CreateDefaults();
            if (LegacyLauncherConfig is not null) ImportLegacyLauncher(s, LegacyLauncherConfig);
        }
        if (s.Servers.Count == 0) s.Servers.Add(DefaultTextServer());
        return s;
    }

    public void Save(AppSettings s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>Defaults, preferring the user's environment variables where set.</summary>
    public static AppSettings CreateDefaults()
    {
        var s = new AppSettings();
        var models = UserEnv("GUFO_MODELS_DIR");
        if (!string.IsNullOrWhiteSpace(models)) s.ModelsDir = models;
        var hf = UserEnv("HF_HOME");
        if (!string.IsNullOrWhiteSpace(hf)) s.HfHome = hf;
        return s;
    }

    public static ServerProfile DefaultTextServer() => new()
    {
        Id = "text",
        Name = "Text model",
        Kind = ServerKind.Llm,
        Model = "qwen4-35b-a3b-q4",
        Port = 8080,
        Context = 131072,
        Sessions = 2,
        Mtp = true,
    };

    /// <summary>Copies the server settings of the PowerShell launcher (%APPDATA%\GufoLauncher\config.json).</summary>
    public static void ImportLegacyLauncher(AppSettings s, string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var r = doc.RootElement;
            string? Str(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            int? Int(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
            bool? Bool(string name) => r.TryGetProperty(name, out var v) && (v.ValueKind is JsonValueKind.True or JsonValueKind.False) ? v.GetBoolean() : null;

            if (Str("GufoExe") is { Length: > 0 } exe) s.GufoDir = Path.GetDirectoryName(exe) ?? s.GufoDir;
            if (Str("ModelsDir") is { Length: > 0 } md) s.ModelsDir = md;
            if (Str("GgufDir") is { Length: > 0 } gd) s.GgufDir = gd;

            var p = DefaultTextServer();
            if (Str("Model") is { Length: > 0 } m) p.Model = m;
            if (Int("Port") is { } port) p.Port = port;
            if (Int("Context") is { } ctx) p.Context = ctx;
            if (Int("Sessions") is { } ses) p.Sessions = ses;
            if (Bool("Mtp") is { } mtp) p.Mtp = mtp;
            if (Str("ExtraArgs") is { } ea) p.ExtraArgs = ea;
            s.Servers.Clear();
            s.Servers.Add(p);
        }
        catch (JsonException) { }
    }

    private static string? UserEnv(string name) =>
        Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User)
        ?? Environment.GetEnvironmentVariable(name);
}
