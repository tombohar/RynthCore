// ============================================================================
//  RynthCore.Headless - Adapter/PluginSwitches.cs
//  The player's own switch for rynth-host's plugins: "/rynth off RynthSort" stops a plugin for that
//  account now and at every later login, "/rynth on RynthSort" lets it run again. The client still
//  decides what is offered (HELLO "plugins"); this only takes away. Kept per account (the HELLO's
//  account name) in a small JSON file beside rynth-host's other files (--suite-dir), or in memory
//  when there is no file. Names compare without case.
//
//  File: { "<account>": ["RynthSort", ...], ... }. A file that can't be read is treated as empty
//  and is rewritten at the next change.
// ============================================================================

using System.Text.Json;

namespace RynthCore.Headless.Adapter;

public sealed class PluginSwitches
{
    private readonly string? _path;
    private readonly object _sync = new();
    private Dictionary<string, HashSet<string>>? _off;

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
                    if (names is { Length: > 0 })
                        _off[account] = new HashSet<string>(names.Where(n => !string.IsNullOrWhiteSpace(n)), StringComparer.OrdinalIgnoreCase);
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
            File.WriteAllText(tmp, JsonSerializer.Serialize(all.ToDictionary(e => e.Key, e => e.Value.OrderBy(n => n).ToArray()),
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
