// ============================================================================
//  RynthCore.Headless - Adapter/PluginSwitches.cs
//  The player's own switch for rynth-host's plugins: "/rynth off RynthSort" stops a plugin for that
//  account now and at every later login, "/rynth on RynthSort" lets it run again. The client still
//  decides what is offered (HELLO "plugins"); this only takes away. Kept per account (the HELLO's
//  account name) in a small JSON file beside rynth-host's other files (--suite-dir), or in memory
//  when there is no file. Names compare without case.
//
//  "/rynth on NAME" for a plugin the host offers but the client didn't ask for (RynthRadar, a server
//  plugin) adds it for that account (Added), started now and at every later login.
//
//  File: { "<account>": ["RynthSort", "+EhRadar", ...], ... }: a name turned off, "+" and a name
//  turned on. Hosts from before "+" take "+EhRadar" for a plugin that's off and that no client has,
//  so it changes nothing there. A file that can't be read is treated as empty and is rewritten at
//  the next change.
// ============================================================================

using System.Text.Json;

namespace RynthCore.Headless.Adapter;

public sealed class PluginSwitches
{
    private readonly string? _path;
    private readonly object _sync = new();
    private Dictionary<string, HashSet<string>>? _off;
    private readonly Dictionary<string, HashSet<string>> _added = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="path">The JSON file, or null to keep the switches in memory only.</param>
    public PluginSwitches(string? path) => _path = path;

    /// <summary>The plugins this account turned off.</summary>
    public IReadOnlyCollection<string> Off(string account)
    {
        lock (_sync)
            return All().TryGetValue(account, out HashSet<string>? set) ? set.ToArray() : Array.Empty<string>();
    }

    public bool IsOff(string account, string plugin)
    {
        lock (_sync)
            return All().TryGetValue(account, out HashSet<string>? set) && set.Contains(plugin);
    }

    /// <summary>Turns a plugin off (true) or on (false) for an account. True when that changed anything.</summary>
    public bool Set(string account, string plugin, bool off)
    {
        lock (_sync)
        {
            Dictionary<string, HashSet<string>> all = All();
            if (!all.TryGetValue(account, out HashSet<string>? set))
            {
                if (!off) return false;
                all[account] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
            bool changed = off ? set.Add(plugin) : set.Remove(plugin);
            if (set.Count == 0) all.Remove(account);
            if (changed) Save(all);
            return changed;
        }
    }

    /// <summary>The plugins this account turned on beyond what its client asks for.</summary>
    public IReadOnlyCollection<string> Added(string account)
    {
        lock (_sync)
        {
            All();
            return _added.TryGetValue(account, out HashSet<string>? set) ? set.ToArray() : Array.Empty<string>();
        }
    }

    /// <summary>Adds a plugin for an account (true) or takes it away (false). True when that changed anything.</summary>
    public bool SetAdded(string account, string plugin, bool added)
    {
        lock (_sync)
        {
            Dictionary<string, HashSet<string>> all = All();
            if (!_added.TryGetValue(account, out HashSet<string>? set))
            {
                if (!added) return false;
                _added[account] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
            bool changed = added ? set.Add(plugin) : set.Remove(plugin);
            if (set.Count == 0) _added.Remove(account);
            if (changed) Save(all);
            return changed;
        }
    }

    /// <summary>
    /// Plugins that got a new name: a switch saved under the old one applies to the new one (and is saved under it
    /// the next time the file is written). EhRadar is RynthRadar since 2026.12.19.2.
    /// </summary>
    private static readonly Dictionary<string, string> Renamed = new(StringComparer.OrdinalIgnoreCase) { ["EhRadar"] = "RynthRadar" };

    internal static string CurrentName(string name) => Renamed.TryGetValue(name, out string? now) ? now : name;

    private Dictionary<string, HashSet<string>> All()
    {
        if (_off != null) return _off;
        _off = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        if (_path == null || !File.Exists(_path)) return _off;
        try
        {
            var read = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(_path));
            if (read != null)
                foreach (var (account, names) in read)
                {
                    if (names is not { Length: > 0 }) continue;
                    var off = new HashSet<string>(names.Where(n => !string.IsNullOrWhiteSpace(n) && n[0] != '+').Select(CurrentName), StringComparer.OrdinalIgnoreCase);
                    var on = new HashSet<string>(names.Where(n => n is { Length: > 1 } && n[0] == '+').Select(n => CurrentName(n[1..])), StringComparer.OrdinalIgnoreCase);
                    if (off.Count > 0) _off[account] = off;
                    if (on.Count > 0) _added[account] = on;
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return _off;
    }

    private void Save(Dictionary<string, HashSet<string>> all)
    {
        if (_path == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            string tmp = _path + ".tmp";
            var file = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (string account in all.Keys.Concat(_added.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
                file[account] = (all.TryGetValue(account, out HashSet<string>? off) ? off.OrderBy(n => n) : Enumerable.Empty<string>())
                    .Concat(_added.TryGetValue(account, out HashSet<string>? on) ? on.OrderBy(n => n).Select(n => "+" + n) : Enumerable.Empty<string>())
                    .ToArray();
            File.WriteAllText(tmp, JsonSerializer.Serialize(file,
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
