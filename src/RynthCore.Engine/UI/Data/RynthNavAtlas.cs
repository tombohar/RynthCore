// ============================================================================
//  RynthCore.Engine - UI/Data/RynthNavAtlas.cs
//  RynthNav's location database (NavData\locations.json) as loaded: a background
//  load (UiBackgroundWriter) of the places, then the recall spells' landing spots
//  as places of type Recall (RynthNavAtlasRecalls.cs), the dungeons' names by
//  landblock, and the player's map position from the pose snapshot. In a file of
//  its own (it was RynthNavAtlasData.cs) so RynthHost can link it for Sense's
//  dungeon names; the Go and Atlas tabs' rows stay there.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using RynthCore.Engine.Compatibility;

namespace RynthCore.Engine.UI.Data;

internal static class RynthNavAtlas
{
    public static readonly string[] Types =
        { "All", "Town", "Dungeon", "Portal", "Lifestone", "Bindstone", "Vendor", "NPC", "Landmark", RynthNavAtlasRecalls.Type, MobLocationData.AtlasType };

    private static readonly object Sync = new();
    private static string _requested = "";
    private static volatile NavPlace[] _places = Array.Empty<NavPlace>();
    private static volatile HashSet<uint> _mapLandblocks = new();
    private static volatile Dictionary<uint, string> _dungeonNames = new();
    private static volatile string _status = "";
    private static long _version;

    public static NavPlace[] Places => _places;
    public static string Status => _status;
    public static long Version => System.Threading.Interlocked.Read(ref _version);

    /// <summary>Loads <paramref name="path"/> in the background unless it is already loaded or on its way. Any thread.</summary>
    public static void EnsureLoaded(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        lock (Sync)
        {
            if (path == _requested) return;
            _requested = path;
        }
        _status = "loading the Atlas…";
        UiBackgroundWriter.Enqueue("RynthNav atlas (load)", () => Load(path));
    }

    private static void Load(string path)
    {
        try
        {
            if (!File.Exists(path)) { _status = "No Atlas: " + path + " is missing."; return; }
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var list = new List<NavPlace>();
            var lbs = new HashSet<uint>();
            var dungeons = new Dictionary<uint, string>();
            if (doc.RootElement.TryGetProperty("locations", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement e in arr.EnumerateArray())
                {
                    var p = new NavPlace
                    {
                        Id = Int(e, "id"), Name = Str(e, "name"), Type = Str(e, "type"), Desc = Str(e, "desc"),
                        Place = Str(e, "place"), Lb = Str(e, "lb"), Cell = Str(e, "cell"),
                        MinLevel = Int(e, "minLevel"), MaxLevel = Int(e, "maxLevel"),
                        Quest = e.TryGetProperty("quest", out var q) && q.ValueKind == JsonValueKind.True,
                        Closed = e.TryGetProperty("closed", out var c) && c.ValueKind == JsonValueKind.True,
                    };
                    p.OnMap = TryNum(e, "ns", out p.Ns) & TryNum(e, "ew", out p.Ew);
                    if (e.TryGetProperty("dest", out var d) && d.ValueKind == JsonValueKind.Object)
                    {
                        p.HasDest = true;
                        p.DestOnMap = TryNum(d, "ns", out p.DestNs) & TryNum(d, "ew", out p.DestEw);
                        p.DestName = Str(d, "name");
                        p.DestText = p.DestOnMap ? RynthNavStatus.Coord(p.DestNs, p.DestEw)
                            : p.DestName.Length > 0 ? p.DestName + " (a dungeon)" : "a dungeon";
                    }
                    p.CoordText = p.OnMap ? RynthNavStatus.Coord(p.Ns, p.Ew) : "in a dungeon";
                    p.LevelText = p.MinLevel > 0 && p.MaxLevel > 0 ? $"levels {p.MinLevel}–{p.MaxLevel}"
                        : p.MinLevel > 0 ? $"level {p.MinLevel}+" : p.MaxLevel > 0 ? $"up to level {p.MaxLevel}" : "";
                    if (p.OnMap && p.Cell.Length == 8 && uint.TryParse(p.Cell.AsSpan(0, 4), NumberStyles.HexNumber, null, out uint lb))
                        lbs.Add(lb);
                    if (p.Type == "Dungeon" && p.Name.Length > 0
                        && uint.TryParse(p.Lb, NumberStyles.HexNumber, null, out uint dlb))
                        dungeons.TryAdd(dlb, p.Name);
                    list.Add(p);
                }
            }
            // The recall spells' landing spots, as places of type Recall (RynthNavAtlasRecalls).
            foreach (NavPlace p in RynthNavAtlasRecalls.Read(doc.RootElement, RynthNavStatus.Coord))
            {
                if (p.OnMap && p.Cell.Length == 8 && uint.TryParse(p.Cell.AsSpan(0, 4), NumberStyles.HexNumber, null, out uint lb))
                    lbs.Add(lb);
                list.Add(p);
            }
            _places = list.ToArray();
            _mapLandblocks = lbs;
            _dungeonNames = dungeons;
            string generated = doc.RootElement.TryGetProperty("generated", out var g) ? g.GetString() ?? "" : "";
            _status = $"{list.Count} places" + (generated.Length >= 10 ? ", from " + generated.Substring(0, 10) : "");
            System.Threading.Interlocked.Increment(ref _version);
        }
        catch (Exception ex)
        {
            _status = "The Atlas didn't load: " + ex.Message;
            lock (Sync) _requested = "";   // try again on the next request
        }
    }

    /// <summary>
    /// The Atlas's name for the dungeon on landblock <paramref name="lb"/> (a cell's top 16 bits),
    /// or "" when it has none or isn't loaded yet. Any thread.
    /// </summary>
    public static string DungeonName(uint lb) =>
        _dungeonNames.TryGetValue(lb & 0xFFFF, out string? name) ? name : "";

    /// <summary>
    /// Loads the Atlas for readers that don't own the Go tab (the radar, Sense): RynthNav's
    /// path when it has reported one, else the default NavData folder. Any thread.
    /// </summary>
    public static void EnsureLoadedForNames()
    {
        string path = UiSources.RynthNav.Current?.Value?.AtlasPath ?? "";
        if (path.Length == 0)
            path = Path.Combine(RynthCore.Install.RynthInstallPaths.CoreDir, "NavData", "locations.json");
        EnsureLoaded(path);
    }

    /// <summary>
    /// True when the Atlas has a surface (on-map) place in landblock <paramref name="lb"/> (a cell's
    /// top 16 bits): its indoor cells are buildings in the overworld, not a dungeon. Any thread.
    /// </summary>
    public static bool IsMapLandblock(uint lb) => _mapLandblocks.Contains(lb & 0xFFFF);

    /// <summary>"Matron Hive East" for a named dungeon, else "LB 6146".</summary>
    public static string DungeonLabel(uint lb)
    {
        string name = DungeonName(lb);
        return name.Length > 0 ? name : "LB " + (lb & 0xFFFF).ToString("X4", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Your map position from the pose snapshot (no AC call). <paramref name="onMap"/> is
    /// false in a dungeon, where the numbers aren't real map coordinates.
    /// </summary>
    public static bool TryPlayerPos(out double ns, out double ew, out bool onMap, out uint cell)
    {
        ns = ew = 0; onMap = false;
        if (!PlayerPhysicsHooks.TryGetPlayerPoseSnapshot(out cell, out float x, out float y, out _, out _, out _, out _, out _)
            || (cell >> 16) == 0)
            return false;
        int lbX = (int)((cell >> 24) & 0xFF), lbY = (int)((cell >> 16) & 0xFF);
        ew = (lbX * 8.0 + x / 24.0 - 1019.5) / 10.0;
        ns = (lbY * 8.0 + y / 24.0 - 1019.5) / 10.0;
        onMap = (cell & 0xFFFF) < 0x100 || _mapLandblocks.Contains(cell >> 16);
        return true;
    }

    public static double Distance(double ns1, double ew1, double ns2, double ew2)
    {
        double dn = (ns2 - ns1) * 240.0, de = (ew2 - ew1) * 240.0;
        return Math.Sqrt(dn * dn + de * de);
    }

    /// <summary>Compass bearing: 0 = north, clockwise.</summary>
    public static double Bearing(double fromNs, double fromEw, double toNs, double toEw)
    {
        double b = Math.Atan2(toEw - fromEw, toNs - fromNs) * 180.0 / Math.PI;
        return b < 0 ? b + 360.0 : b;
    }

    private static readonly string[] Compass16 =
        { "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW" };

    public static string CompassPoint(double bearing) => Compass16[(int)Math.Round(((bearing % 360.0) + 360.0) % 360.0 / 22.5) & 15];

    /// <summary>How well a name matches a search (RynthNav's Atlas.MatchScore): 0 = not at all.</summary>
    public static int MatchScore(string name, string q)
    {
        if (q.Length == 0) return 1;
        if (name.Equals(q, StringComparison.OrdinalIgnoreCase)) return 100;
        int at = name.IndexOf(q, StringComparison.OrdinalIgnoreCase);
        if (at == 0) return 80;
        if (at > 0) return char.IsLetterOrDigit(name[at - 1]) ? 40 : 60;
        string[] words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return 0;
        foreach (string w in words)
            if (name.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) return 0;
        return 30;
    }

    public static int TypeRank(string type) => type switch
    {
        "Town" => 0, "Dungeon" => 1, "Landmark" => 2, RynthNavAtlasRecalls.Type => 2, "Lifestone" => 3, "Bindstone" => 4,
        "Portal" => 5, "Vendor" => 6, "NPC" => 7, MobLocationData.AtlasType => 9, _ => 8,
    };

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : 0;

    private static bool TryNum(JsonElement e, string name, out double d)
    {
        d = 0;
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out d);
    }
}
