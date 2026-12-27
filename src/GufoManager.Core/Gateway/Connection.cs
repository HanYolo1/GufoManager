using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GufoManager.Core.Settings;

namespace GufoManager.Core.Gateway;

/// <summary>What a connection is, for its icon and words.</summary>
public enum ConnectionKind { Device, App, Agent }

/// <summary>What a connection may do. Each step includes the ones before it.</summary>
public enum ConnectionLevel
{
    /// <summary>Use its groups' models while they run.</summary>
    Use = 1,
    /// <summary>Also start its groups' models (by each group's rules).</summary>
    Start = 2,
    /// <summary>Also make, change and delete groups (with the models it may use itself).</summary>
    Edit = 3,
}

/// <summary>Something the user trusts: a phone, an app or an agent, with its own key and its own groups.</summary>
public sealed class Connection
{
    /// <summary>A key nobody used in this time stops working, so one that was shown but never used isn't left open.</summary>
    public static readonly TimeSpan FirstUseWithin = TimeSpan.FromHours(1);

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public ConnectionKind Kind { get; set; }
    public ConnectionLevel Level { get; set; } = ConnectionLevel.Use;
    /// <summary>A device that may start tasks with the agents and folders approved on this PC (while that's on).</summary>
    public bool Tasks { get; set; }
    /// <summary>It may use every model; otherwise only those of <see cref="Groups"/>.</summary>
    public bool AllModels { get; set; }
    /// <summary>Ids of the groups it may use.</summary>
    public List<string> Groups { get; set; } = new();
    /// <summary>Only from this address or network ("192.168.1.31", "100.64.0.0/10"); null for any network the Gateway allows.</summary>
    public string? OnlyFrom { get; set; }
    /// <summary>SHA-256 of its key (hex). The key itself is shown once and never kept.</summary>
    public string KeyHash { get; set; } = "";
    /// <summary>When this key was made (UTC).</summary>
    public DateTime KeyMade { get; set; }
    /// <summary>The user approved its first use (or made it for a program on this PC).</summary>
    public bool Approved { get; set; }
    /// <summary>Its key is refused until the user resumes it.</summary>
    public bool Paused { get; set; }
    public DateTime? LastSeen { get; set; }

    /// <summary>An app or agent on this PC: its key is refused from anywhere else.</summary>
    [JsonIgnore] public bool OnThisPc => Kind != ConnectionKind.Device;

    /// <summary>Whether its key counts from this address (null: this PC). A saved network that can't be read allows none.</summary>
    public bool UsableFrom(System.Net.IPAddress? address) =>
        address is null || (!OnThisPc && (string.IsNullOrWhiteSpace(OnlyFrom) || (IpRange.TryParse(OnlyFrom, out var r, out _) && r!.Contains(address))));

    [JsonIgnore] public bool MayStart => Level >= ConnectionLevel.Start;
    [JsonIgnore] public bool MayEdit => Level >= ConnectionLevel.Edit;
    public bool Expired(DateTime utcNow) => !Approved && utcNow - KeyMade > FirstUseWithin;

    /// <summary>Gives it a new key, which must be used and approved again; returns the key, the only time it's known.</summary>
    public string NewKey(DateTime utcNow, bool approved = false)
    {
        var key = "gm-" + AppSettings.NewMcpToken();
        KeyHash = Keys.Hash(key); KeyMade = utcNow; Approved = approved;
        return key;
    }

    public Connection Copy() => new()
    {
        Id = Id, Name = Name, Kind = Kind, Level = Level, AllModels = AllModels, Groups = Groups.ToList(), KeyHash = KeyHash,
        KeyMade = KeyMade, Approved = Approved, Paused = Paused, LastSeen = LastSeen, OnlyFrom = OnlyFrom, Tasks = Tasks,
    };
}

/// <summary>Keys are random (256 bits), so one round of SHA-256 is enough: there is nothing to guess.</summary>
public static class Keys
{
    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    /// <summary>Whether a sent key has this hash, compared in constant time. An empty or damaged hash matches nothing.</summary>
    public static bool Matches(string? sent, string? hash) =>
        !string.IsNullOrEmpty(sent) && hash is { Length: 64 } &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(sent)), Encoding.ASCII.GetBytes(hash.ToUpperInvariant()));

    /// <summary>The key a request brings: "X-Api-Key: key", else "Authorization: Bearer key"; null for none.</summary>
    public static string? Sent(string? authorization, string? apiKey)
    {
        var sent = apiKey?.Trim();
        if (string.IsNullOrEmpty(sent) && authorization is { } a && a.TrimStart().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            sent = a.TrimStart()[7..].Trim();
        return string.IsNullOrEmpty(sent) ? null : sent;
    }
}

/// <summary>Who sent a request to the Gateway: the app's TCP port, another device's address (null: this PC), its connection.</summary>
public sealed record GatewayCaller(int Port, string? From, Connection? Connection)
{
    /// <summary>"My phone (192.168.1.31)", "192.168.1.31", "My agent", or null for a program on this PC without a connection.</summary>
    public string? Label => Connection is { } c ? From is null ? c.Name : $"{c.Name} ({From})" : From;
}

/// <summary>connections.json: the connections and the older shared key's hash. No key is ever in it.</summary>
public sealed class ConnectionFile
{
    public const int CurrentFormat = 1;
    public int Format { get; set; } = CurrentFormat;
    /// <summary>Hash of the one key used before connections ("Existing devices"); null once it's removed.</summary>
    public string? ExistingKeyHash { get; set; }
    public List<Connection> Connections { get; set; } = new();
    /// <summary>What tasks may use, and whether devices may start them.</summary>
    public Servers.TaskSettings Tasks { get; set; } = new();
}

/// <summary>
/// Keeps connections in their own file beside settings.json, so they aren't part of saved settings, backups or exports. A
/// file that can't be read, or a newer version's, lets nobody in and is kept aside before anything is written.
/// </summary>
public sealed class ConnectionStore(string path)
{
    public const string FileName = "connections.json";
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };
    private bool _keepAside;

    public string Path { get; } = path;
    public ConnectionFile Data { get; private set; } = new();
    /// <summary>Why the file couldn't be used, for the page; null when it's fine.</summary>
    public string? Problem { get; private set; }

    public void Load()
    {
        Data = new(); Problem = null; _keepAside = false;
        if (!File.Exists(Path)) return;
        try
        {
            var f = JsonSerializer.Deserialize<ConnectionFile>(File.ReadAllText(Path), Json) ?? throw new JsonException("empty");
            if (f.Format > ConnectionFile.CurrentFormat) throw new JsonException("made by a newer Gufo Manager");
            f.Connections = (f.Connections ?? new()).Where(c => c is { Id.Length: > 0, KeyHash.Length: 64 }).DistinctBy(c => c.Id).ToList();
            f.Tasks ??= new(); f.Tasks.Agents ??= new(); f.Tasks.Folders ??= new(); f.Tasks.ChangeFolders ??= new();
            foreach (var c in f.Connections) { c.Groups ??= new(); c.Name = CleanName(c.Name) is { Length: > 0 } n ? n : "Connection"; }
            Data = f;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _keepAside = true;
            Problem = $"The list of connections couldn't be read ({e.Message}), so no connection is let in.";
        }
    }

    /// <summary>Writes the file in one step (a crash leaves the old one).</summary>
    public void Save()
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        if (_keepAside && File.Exists(Path))
            File.Move(Path, System.IO.Path.ChangeExtension(Path, $"unreadable-{DateTime.Now:yyyyMMdd-HHmmss}.json"), overwrite: true);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(Data, Json));
        File.Move(temp, Path, overwrite: true);
        _keepAside = false; Problem = null;
    }

    /// <summary>
    /// The one shared key from before becomes "Existing devices": its hash moves here, then the key leaves the settings,
    /// so an older version finds none and lets no other device in. Only the first time (while this file doesn't exist):
    /// restoring old settings later must not bring back a key that was removed. Returns whether the settings changed.
    /// </summary>
    public bool TakeOver(AppSettings s)
    {
        if (string.IsNullOrEmpty(s.GatewayKey) || Problem is not null) return false;
        if (!File.Exists(Path)) Data.ExistingKeyHash = Keys.Hash(s.GatewayKey);
        Save();   // first: if this fails, the settings still have the key
        s.GatewayKey = null;
        return true;
    }

    /// <summary>The connection whose key this is, whatever its state; null for none.</summary>
    public static Connection? Find(IEnumerable<Connection> connections, string? sentKey)
    {
        if (string.IsNullOrEmpty(sentKey)) return null;
        Connection? found = null;
        foreach (var c in connections) if (Keys.Matches(sentKey, c.KeyHash)) found ??= c;
        return found;
    }

    public static string CleanName(string? name)
    {
        var n = new string((name ?? "").Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
        return n.Length > 40 ? n[..40].Trim() : n;
    }

    public static string? NameProblem(string? name, IEnumerable<Connection> all, Connection? except = null)
    {
        var n = CleanName(name);
        return n.Length == 0 ? "Give it a name, such as My phone."
            : all.Any(c => c != except && string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase)) ? $"There's already a connection called \"{n}\"." : null;
    }
}
