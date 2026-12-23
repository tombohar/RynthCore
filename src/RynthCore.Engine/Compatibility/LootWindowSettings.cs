// ============================================================================
//  RynthCore.Engine - Compatibility/LootWindowSettings.cs
//
//  The two options of the Rynth loot window, saved for the whole PC in
//  %LOCALAPPDATA%\RynthCore\retail_ui.txt beside "Hide retail vitals" and
//  "Hide retail toolbar" (other key=value lines in the file are kept):
//
//    RynthLootWindow=1        the Rynth loot window opens when a corpse or chest
//                             is opened (/rc ui lootwindow)
//    HideRetailLootWindow=1   while it shows, it covers AC's own loot window
//                             (/rc ui retailloot)
//
//  Both default OFF: with them off nothing changes. Any thread: a setter flips a
//  flag and writes the file; LootWindowModel applies it on AC's main thread.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace RynthCore.Engine.Compatibility;

internal static class LootWindowSettings
{
    private const string EnabledKey = "RynthLootWindow";
    private const string HideKey = "HideRetailLootWindow";

    private static readonly object Sync = new();
    // Read with Volatile.Read (any thread); written under Sync.
    private static bool _enabled, _hide;
    private static bool _loaded;

    private static string SettingPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RynthCore", "retail_ui.txt");

    /// <summary>The Rynth loot window opens when the client opens a corpse or chest. Default off.</summary>
    public static bool Enabled
    {
        get { EnsureLoaded(); return Volatile.Read(ref _enabled); }
        set { if (Set(ref _enabled, value)) RynthLog.Compat($"LootWindow: Rynth loot window -> {value}."); }
    }

    /// <summary>While the Rynth loot window shows, it is placed over AC's own loot window. Default off.</summary>
    public static bool HideRetail
    {
        get { EnsureLoaded(); return Volatile.Read(ref _hide); }
        set { if (Set(ref _hide, value)) RynthLog.Compat($"LootWindow: Hide AC's loot window -> {value}."); }
    }

    private static bool Set(ref bool field, bool value)
    {
        EnsureLoaded();
        lock (Sync)
        {
            if (field == value) return false;
            Volatile.Write(ref field, value);
            Save();
        }
        return true;
    }

    public static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (Sync)
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                string path = SettingPath;
                if (!File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line[..eq].Trim();
                    if (!int.TryParse(line.AsSpan(eq + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) continue;
                    if (key.Equals(EnabledKey, StringComparison.OrdinalIgnoreCase)) _enabled = v != 0;
                    else if (key.Equals(HideKey, StringComparison.OrdinalIgnoreCase)) _hide = v != 0;
                }
            }
            catch (Exception ex)
            {
                RynthLog.Compat($"LootWindow: could not read {SettingPath}: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    // Caller holds Sync. Keeps every other key=value line in the file.
    private static void Save()
    {
        try
        {
            string path = SettingPath;
            var lines = new List<string>();
            if (File.Exists(path))
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0)
                    {
                        string key = line[..eq].Trim();
                        if (key.Equals(EnabledKey, StringComparison.OrdinalIgnoreCase) || key.Equals(HideKey, StringComparison.OrdinalIgnoreCase))
                            continue;
                    }
                    if (line.Trim().Length > 0) lines.Add(line);
                }
            }
            lines.Add($"{EnabledKey}={(_enabled ? 1 : 0)}");
            lines.Add($"{HideKey}={(_hide ? 1 : 0)}");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllLines(path, lines);
        }
        catch (Exception ex)
        {
            RynthLog.Compat($"LootWindow: could not save {SettingPath}: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
