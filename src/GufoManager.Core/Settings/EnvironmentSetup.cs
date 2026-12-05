using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GufoManager.Core.Settings;

public sealed record EnvChange(string Name, string? Current, string Wanted, string Description);

/// <summary>The user environment variables Gufo needs, so gufo also works from a terminal.</summary>
public static class EnvironmentSetup
{
    public static List<EnvChange> Plan(AppSettings s)
    {
        var list = new List<EnvChange>();
        var models = Get("GUFO_MODELS_DIR");
        if (!SamePath(models, s.ModelsDir))
            list.Add(new EnvChange("GUFO_MODELS_DIR", models, s.ModelsDir, "where gufo keeps its models"));
        var hf = Get("HF_HOME");
        if (!SamePath(hf, s.HfHome))
            list.Add(new EnvChange("HF_HOME", hf, s.HfHome, "the shared Hugging Face cache"));
        var (path, _) = ReadRawUserPath();
        var parts = (path ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (!parts.Any(p => SamePath(Environment.ExpandEnvironmentVariables(p), s.GufoDir)))
            list.Add(new EnvChange("PATH", null, s.GufoDir, $"adds {s.GufoDir} so `gufo` works in any terminal"));
        return list;
    }

    public static void Apply(IEnumerable<EnvChange> changes)
    {
        foreach (var c in changes)
        {
            if (c.Name == "PATH") AppendToUserPath(c.Wanted);
            else Environment.SetEnvironmentVariable(c.Name, c.Wanted, EnvironmentVariableTarget.User);
        }
        BroadcastEnvironmentChange();
    }

    /// <summary>The user PATH exactly as stored, keeping %VARIABLES% unexpanded.</summary>
    private static (string? Value, RegistryValueKind Kind) ReadRawUserPath()
    {
        using var k = Registry.CurrentUser.OpenSubKey("Environment");
        if (k?.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string v) return (null, RegistryValueKind.ExpandString);
        return (v, k.GetValueKind("Path"));
    }

    private static void AppendToUserPath(string dir)
    {
        var (raw, kind) = ReadRawUserPath();
        var parts = (raw ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Any(p => SamePath(Environment.ExpandEnvironmentVariables(p), dir))) return;
        parts.Add(dir);
        using var k = Registry.CurrentUser.CreateSubKey("Environment");
        k.SetValue("Path", string.Join(';', parts), kind == RegistryValueKind.String ? RegistryValueKind.String : RegistryValueKind.ExpandString);
    }

    /// <summary>Tells Explorer and new terminals that the environment changed.</summary>
    private static void BroadcastEnvironmentChange() =>
        SendMessageTimeout(new IntPtr(0xffff), 0x001A, IntPtr.Zero, "Environment", 0x0002, 3000, out _);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    /// <summary>Creates the folders the settings point at.</summary>
    public static void EnsureFolders(AppSettings s)
    {
        foreach (var d in new[] { s.ModelsDir, s.GgufDir, s.HfHome, s.LogDir })
            if (!string.IsNullOrWhiteSpace(d)) Directory.CreateDirectory(d);
    }

    private static string? Get(string name) => Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User);

    public static bool SamePath(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        return string.Equals(a.Trim().TrimEnd('\\', '/'), b.Trim().TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }
}
