// ============================================================================
//  RynthCore.Headless - Adapter/AdapterPlugins.cs
//  Which plugins a connected client gets (RynthLink 0.5, HELLO's "plugins").
//
//  rynth-host runs two kinds: the ones it always runs (--plugin: RynthAi, RynthNav)
//  and optional ones (--optional-plugin), started only for a client that names them in
//  its hello. A client that names none gets what every client got before, so nobody's
//  client changes behind their back, and whoever makes the client (for their server)
//  decides what it offers.
//
//  A plugin that needs something from the client (a capability) is started only when
//  the client listed it; Needs says which. Nothing here names a game server.
//
//  Server plugins (a manifest with a "server": one game server's plugin, RynthServers) are
//  optional plugins too, and also start by themselves for a client whose world name is one
//  their manifest lists (ForWorld), as the engine loads one late when its world is announced.
//  Pure (System only).
// ============================================================================

namespace RynthCore.Headless.Adapter;

public static class AdapterPlugins
{
    /// <summary>
    /// What each plugin needs the client to offer before it is started for it. "draw3d" is a capability no
    /// client offers yet (RynthVision draws rings and lines in the world); until one does, RynthVision isn't started.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> Needs = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["RynthVision"] = new[] { "draw3d" },
    };

    /// <summary>
    /// The chat words a plugin answers to beyond the ones every client hears (--command-prefix: /ra /vt /mt /ub).
    /// A client that runs the plugin is told these too (HELLO_ACK's commandPrefixes), so its lines reach Rynth.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> Prefixes = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["RynthDefective"] = new[] { "/rdef" },
        ["RynthInventory"] = new[] { "/ginv" },
        ["RynthLua"] = new[] { "/lua" },
        ["RynthNet"] = new[] { "/rn" },
        ["RynthOracle"] = new[] { "/ro", "/myquests" },
        ["RynthSort"] = new[] { "/rsort" },
        ["RynthVision"] = new[] { "/rv" },
    };

    /// <summary>The words a client is told: <paramref name="common"/>, then those of the plugins it runs.</summary>
    public static string[] CommandPrefixes(IEnumerable<string> common, IEnumerable<Pick> running)
    {
        var words = new List<string>(common);
        foreach (Pick p in running)
            if (Prefixes.TryGetValue(p.Name, out string[]? own))
                foreach (string w in own)
                    if (!words.Contains(w, StringComparer.OrdinalIgnoreCase)) words.Add(w);
        return words.ToArray();
    }

    /// <summary>A plugin's name, the one clients ask for: its file name without "RynthCore.Plugin." and ".dll".</summary>
    public static string Name(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        const string prefix = "RynthCore.Plugin.";
        return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Length > prefix.Length ? name[prefix.Length..] : name;
    }

    /// <summary>One plugin to start: its name and file.</summary>
    public readonly record struct Pick(string Name, string Path);

    /// <summary>
    /// The plugins to start for a client: every always-run plugin, then each optional one the client asked for
    /// (in <paramref name="optional"/>'s order) whose needs it offers. <paramref name="notes"/> says why each
    /// asked-for plugin wasn't started.
    /// </summary>
    public static List<Pick> Choose(IEnumerable<string> always, IReadOnlyDictionary<string, string> optional,
        IReadOnlyDictionary<string, string[]> needs, IEnumerable<string> asked, IReadOnlyCollection<string> capabilities,
        out List<string> notes)
    {
        notes = new List<string>();
        var picks = new List<Pick>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in always)
            if (taken.Add(Name(path))) picks.Add(new Pick(Name(path), path));

        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in asked)
        {
            if (string.IsNullOrWhiteSpace(name) || !wanted.Add(name.Trim())) continue;
            if (!taken.Contains(name.Trim()) && !optional.ContainsKey(name.Trim()))
                notes.Add($"{name.Trim()}: not offered here");
        }

        foreach (var (name, path) in optional)
        {
            if (!wanted.Contains(name) || taken.Contains(name)) continue;
            string[] missing = needs.TryGetValue(name, out string[]? need)
                ? need.Where(c => !capabilities.Contains(c)).ToArray()
                : Array.Empty<string>();
            if (missing.Length > 0)
            {
                notes.Add($"{name}: needs {string.Join(", ", missing)}, which this client doesn't offer");
                continue;
            }
            taken.Add(name);
            picks.Add(new Pick(name, path));
        }
        return picks;
    }

    /// <summary>A server plugin's manifest server: its id and the world names it is for ('*' patterns allowed).</summary>
    public sealed record ServerInfo(string Id, string[] WorldNames);

    /// <summary>The server plugins (by name, in name order) whose world names match <paramref name="world"/>.</summary>
    public static List<string> ForWorld(string? world, IReadOnlyDictionary<string, ServerInfo> servers) =>
        servers.Where(s => WorldMatches(world, s.Value.WorldNames)).Select(s => s.Key)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// <paramref name="world"/> is one of <paramref name="patterns"/>: the same name without case, or a '*' pattern
    /// ("*Leaftide*"). The engine's match (Compatibility/IltDetect.WorldNameMatches), kept here so this stays pure.
    /// </summary>
    public static bool WorldMatches(string? world, IEnumerable<string>? patterns)
    {
        if (string.IsNullOrWhiteSpace(world) || patterns == null) return false;
        string w = world.Trim();
        foreach (string raw in patterns)
            if (!string.IsNullOrWhiteSpace(raw) && Matches(w, raw.Trim())) return true;
        return false;
    }

    private static bool Matches(string text, string pattern)
    {
        if (!pattern.Contains('*')) return text.Equals(pattern, StringComparison.OrdinalIgnoreCase);
        string[] parts = pattern.Split('*');
        int pos = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            if (part.Length == 0) continue;
            if (i == 0)
            {
                if (!text.StartsWith(part, StringComparison.OrdinalIgnoreCase)) return false;
                pos = part.Length;
                continue;
            }
            if (i == parts.Length - 1)
                return text.Length - pos >= part.Length && text.EndsWith(part, StringComparison.OrdinalIgnoreCase);
            int at = text.IndexOf(part, pos, StringComparison.OrdinalIgnoreCase);
            if (at < 0) return false;
            pos = at + part.Length;
        }
        return true;
    }

    /// <summary>The optional plugins of <paramref name="paths"/> by name (the first of a name wins).</summary>
    public static Dictionary<string, string> ByName(IEnumerable<string> paths)
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths) byName.TryAdd(Name(path), path);
        return byName;
    }
}
