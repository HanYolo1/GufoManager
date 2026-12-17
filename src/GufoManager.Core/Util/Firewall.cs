using System.Runtime.InteropServices;

namespace GufoManager.Core.Util;

/// <summary>
/// 0.57.0: reads Windows Firewall for the privacy check through its COM interface (HNetCfg.FwPolicy2), which needs no
/// administrator rights to read. Never changes anything.
/// </summary>
public static class Firewall
{
    private const int In = 1, Allow = 1;
    private static readonly (int Bit, string Name)[] Profiles = { (1, "Domain"), (2, "Private"), (4, "Public") };

    /// <param name="programs">Full paths of the programs that serve (gufo.exe, engines); a rule for one of them counts.</param>
    /// <param name="ports">The servers' ports; an inbound rule that opens one counts.</param>
    /// <returns>Null when the firewall can't be read.</returns>
    public static FirewallState? Read(IReadOnlyCollection<string> programs, IReadOnlyCollection<int> ports)
    {
        try
        {
            var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (type is null) return null;
            dynamic policy = Activator.CreateInstance(type)!;
            int current = (int)policy.CurrentProfileTypes;
            var off = Profiles.Where(p => (current & p.Bit) != 0 && !(bool)policy.FirewallEnabled[p.Bit]).Select(p => p.Name).ToList();
            var open = new List<string>();
            foreach (dynamic rule in policy.Rules)
            {
                try
                {
                    if (!(bool)rule.Enabled || (int)rule.Direction != In || (int)rule.Action != Allow) continue;
                    if (((int)rule.Profiles & current) == 0) continue;
                    string app = (string?)rule.ApplicationName ?? "";
                    string localPorts = (string?)rule.LocalPorts ?? "";
                    bool forProgram = app.Length > 0 && programs.Any(p => string.Equals(Path.GetFullPath(p), Expand(app), StringComparison.OrdinalIgnoreCase));
                    bool forPort = localPorts.Length > 0 && localPorts != "*" && PortsInclude(localPorts, ports);
                    if (forProgram || forPort) open.Add($"\"{(string)rule.Name}\"" + (forProgram ? $" for {Path.GetFileName(app)}" : $" for port {localPorts}"));
                }
                catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException or ArgumentException) { }
            }
            return new FirewallState(off, open.Distinct().ToList());
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException
                                     or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return null; }
    }

    private static string Expand(string path)
    {
        try { return Path.GetFullPath(Environment.ExpandEnvironmentVariables(path)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }

    /// <summary>Whether a rule's ports ("8080", "8000-8100", "80,443") include one of these.</summary>
    public static bool PortsInclude(string spec, IReadOnlyCollection<int> ports)
    {
        foreach (var part in spec.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var range = part.Split('-');
            if (range.Length == 1 && int.TryParse(range[0], out var one) && ports.Contains(one)) return true;
            if (range.Length == 2 && int.TryParse(range[0], out var lo) && int.TryParse(range[1], out var hi) && ports.Any(p => p >= lo && p <= hi)) return true;
        }
        return false;
    }
}
