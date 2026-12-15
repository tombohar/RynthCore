// ============================================================================
//  RynthCore.Engine - UI/Data/MobLocationData.cs
//  The monster locations RynthAi's tracker learns (2026-12-11): its file for this server,
//  CreatureData\<server>\mob_locations.json (RynthAi CreatureData\MobLocationStore.cs, whose
//  property names this reader follows), turned into what the World Map's Mobs layer draws and
//  the Atlas's "Mob" places.
//
//  Per monster (name + wcid) the file holds first-seen samples; the outdoor ones are clustered
//  here (single linkage, ClusterGap map degrees, the same rule as RynthAi's) into hunt areas:
//  each a box, its middle, its points and their convex hull. Dungeon samples are left out (their
//  numbers aren't map coordinates). Level is the monster's real level when RynthAi saw one
//  appraised, else 0 (unknown): nothing is made up from health.
//
//  Pure (System.Text.Json and NavPlace only): tools\MobLocationDataTests compiles it on its own.
//  MobLocationSource (MobLocationSource.cs) does the reading, off AC's thread.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace RynthCore.Engine.UI.Data;

/// <summary>One hunt area of one monster, outdoors.</summary>
internal sealed class MobArea
{
    public string Name = "";
    public uint Wcid;
    public int CreatureType, Level;
    /// <summary>Samples in this area.</summary>
    public int Count;
    public double CNs, CEw, MinNs, MaxNs, MinEw, MaxEw;
    public (double Ns, double Ew)[] Points = Array.Empty<(double, double)>();
    /// <summary>Convex hull of the points, counter-clockwise (east right, north up); empty when they're fewer than 3 or in a line.</summary>
    public (double Ns, double Ew)[] Hull = Array.Empty<(double, double)>();
    /// <summary>Half the box's longer side, map degrees.</summary>
    public double Radius => Math.Max(MaxNs - MinNs, MaxEw - MinEw) * 0.5;
}

/// <summary>Everything the World Map and Atlas show of one server's file. Immutable once published.</summary>
internal sealed class MobMapSnapshot
{
    public static readonly MobMapSnapshot Empty = new();

    public string Path = "";
    /// <summary>Monsters with at least one outdoor area.</summary>
    public int Monsters;
    public MobArea[] Areas = Array.Empty<MobArea>();
    /// <summary>The creature types the areas have (0 = not known included), by name.</summary>
    public int[] Types = Array.Empty<int>();
    /// <summary>Some area has a real level.</summary>
    public bool HasLevels;
    /// <summary>One Atlas place (type <see cref="MobLocationData.AtlasType"/>) per area.</summary>
    public NavPlace[] Places = Array.Empty<NavPlace>();
    public string Status = "";
}

internal static class MobLocationData
{
    public const string AtlasType = "Mob";
    /// <summary>Map degrees of gap that still joins samples into one area (RynthAi's MobLocationStore.ClusterGap).</summary>
    public const double ClusterGap = 1.0;
    /// <summary>The most samples one monster has (RynthAi's cap), so a hand-edited file can't make the hull work quadratic.</summary>
    public const int MaxSamples = 64;

    private static readonly string[] TypeNames =
    {
        "Invalid", "Olthoi", "Banderling", "Drudge", "Mosswart", "Lugian", "Tumerok", "Mite", "Tusker",
        "Phyntos Wasp", "Rat", "Auroch", "Cow", "Golem", "Undead", "Gromnie", "Reedshark", "Armoredillo",
        "Fae", "Virindi", "Wisp", "Knathtead", "Shadow", "Mattekar", "Mumiyah", "Rabbit", "Sclavus",
        "Shallows Shark", "Monouga", "Zefir", "Skeleton", "Human", "Shreth", "Chittick", "Moarsman",
        "Olthoi Larvae", "Slithis", "Deru", "Fire Elemental", "Snowman", "Unknown", "Bunny",
        "Lightning Elemental", "Rockslide", "Grievver", "Niffis", "Ursuin", "Crystal", "Hollow Minion",
        "Scarecrow", "Idol", "Empyrean", "Hopeslayer", "Doll", "Marionette", "Carenzi", "Siraluun",
        "Aun Tumerok", "Hea Tumerok", "Simulacrum", "Acid Elemental", "Frost Elemental", "Elemental",
        "Statue", "Wall", "Altered Human", "Device", "Harbinger", "Dark Sarcophagus", "Chicken",
        "Gotrok Lugian", "Margul", "Bleached Rabbit", "Nasty Rabbit", "Grimacing Rabbit", "Burun",
        "Target", "Ghost", "Fiun", "Eater", "Penguin", "Ruschk", "Thrungus", "Viamontian Knight",
        "Remoran", "Swarm", "Moar", "Enchanted Arms", "Sleech", "Mukkir", "Merwart", "Food",
        "Paradox Olthoi", "Harvest", "Energy", "Apparition", "Aerbax", "Touched", "Blighted Moarsman",
        "Gear Knight", "Gurog", "Anekshay",
    };

    /// <summary>ACE CreatureType's name; "Not known" for 0.</summary>
    public static string TypeName(int type) =>
        type <= 0 ? "Not known" : type < TypeNames.Length ? TypeNames[type] : "type " + type;

    /// <summary>RynthAi's CreatureTypeNames.IsHuntMobType: critters and props are not shown.</summary>
    public static bool IsHuntMobType(int type) => type switch
    {
        12 or 25 or 39 or 41 or 69 or 72 or 73 or 74 or 80 => false,
        40 or 43 or 64 or 66 or 68 or 76 or 87 or 91 or 93 => false,
        _ => true,
    };

    /// <summary>
    /// The snapshot for <paramref name="json"/> (the file's text). A document that doesn't parse throws
    /// (the caller keeps what it had); a malformed row is left out. <paramref name="coord"/> formats map
    /// coordinates for the Atlas (RynthNavStatus.Coord).
    /// </summary>
    public static MobMapSnapshot Parse(string json, string path, Func<double, double, string> coord)
    {
        var areas = new List<MobArea>();
        var types = new HashSet<int>();
        int monsters = 0;
        bool levels = false;
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("mobs", out JsonElement mobs) && mobs.ValueKind == JsonValueKind.Array)
            {
                var pts = new List<(double Ns, double Ew)>(MaxSamples);
                foreach (JsonElement m in mobs.EnumerateArray())
                {
                    if (m.ValueKind != JsonValueKind.Object) continue;
                    string name = Str(m, "name").Trim();
                    uint wcid = m.TryGetProperty("wcid", out JsonElement w) && w.ValueKind == JsonValueKind.Number && w.TryGetUInt32(out uint wu) ? wu : 0;
                    int type = Int(m, "type"), level = Math.Max(0, Int(m, "level"));
                    if (name.Length == 0 || !IsHuntMobType(type)) continue;
                    pts.Clear();
                    if (m.TryGetProperty("samples", out JsonElement samples) && samples.ValueKind == JsonValueKind.Array)
                        foreach (JsonElement s in samples.EnumerateArray())
                        {
                            if (s.ValueKind != JsonValueKind.Object) continue;
                            if (s.TryGetProperty("dng", out JsonElement d) && d.ValueKind == JsonValueKind.True) continue;
                            if (!Num(s, "ns", out double ns) || !Num(s, "ew", out double ew)) continue;
                            if (Math.Abs(ns) > 102 || Math.Abs(ew) > 102) continue;   // off the map
                            pts.Add((ns, ew));
                            if (pts.Count >= MaxSamples) break;
                        }
                    if (pts.Count == 0) continue;
                    monsters++;
                    types.Add(type > 0 ? type : 0);
                    if (level > 0) levels = true;
                    foreach (List<(double Ns, double Ew)> c in Cluster(pts))
                        areas.Add(MakeArea(name, wcid, type, level, c));
                }
            }
        }
        areas.Sort(static (a, b) =>
        {
            int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : b.Count.CompareTo(a.Count);
        });
        var typeList = new List<int>(types);
        typeList.Sort((a, b) => a == 0 ? 1 : b == 0 ? -1 : string.Compare(TypeName(a), TypeName(b), StringComparison.OrdinalIgnoreCase));
        var places = new NavPlace[areas.Count];
        for (int i = 0; i < areas.Count; i++) places[i] = Place(areas[i], coord);
        return new MobMapSnapshot
        {
            Path = path, Monsters = monsters, Areas = areas.ToArray(), Types = typeList.ToArray(), HasLevels = levels, Places = places,
            Status = monsters == 0 ? "No monsters seen outdoors on this server yet."
                : $"{monsters} monster{(monsters == 1 ? "" : "s")}, {areas.Count} hunt area{(areas.Count == 1 ? "" : "s")}",
        };
    }

    private static MobArea MakeArea(string name, uint wcid, int type, int level, List<(double Ns, double Ew)> pts)
    {
        var a = new MobArea
        {
            Name = name, Wcid = wcid, CreatureType = type, Level = level, Count = pts.Count, Points = pts.ToArray(),
            MinNs = double.MaxValue, MaxNs = double.MinValue, MinEw = double.MaxValue, MaxEw = double.MinValue,
        };
        foreach (var (ns, ew) in pts)
        {
            a.CNs += ns; a.CEw += ew;
            a.MinNs = Math.Min(a.MinNs, ns); a.MaxNs = Math.Max(a.MaxNs, ns);
            a.MinEw = Math.Min(a.MinEw, ew); a.MaxEw = Math.Max(a.MaxEw, ew);
        }
        a.CNs /= pts.Count; a.CEw /= pts.Count;
        a.Hull = ConvexHull(a.Points);
        return a;
    }

    private static NavPlace Place(MobArea a, Func<double, double, string> coord)
    {
        string what = (a.CreatureType > 0 ? TypeName(a.CreatureType) : "Monster")
            + (a.Level > 0 ? ", level " + a.Level : "");
        return new NavPlace
        {
            Name = a.Name, Type = AtlasType, OnMap = true, Ns = a.CNs, Ew = a.CEw, Place = "outdoor",
            MinLevel = a.Level, MaxLevel = a.Level, LevelText = a.Level > 0 ? "level " + a.Level : "",
            Desc = $"{what}: first seen here {a.Count} time{(a.Count == 1 ? "" : "s")} (RynthAi's monster location tracker).",
            CoordText = coord(a.CNs, a.CEw),
        };
    }

    /// <summary>Single-linkage clusters of <paramref name="pts"/>: points within <see cref="ClusterGap"/>, directly or through others.</summary>
    public static List<List<(double Ns, double Ew)>> Cluster(IReadOnlyList<(double Ns, double Ew)> pts)
    {
        int n = pts.Count;
        int[] parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        double gap2 = ClusterGap * ClusterGap;
        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
            {
                double dn = pts[i].Ns - pts[j].Ns, de = pts[i].Ew - pts[j].Ew;
                if (dn * dn + de * de <= gap2) { int a = Find(i), b = Find(j); if (a != b) parent[b] = a; }
            }
        var byRoot = new Dictionary<int, List<(double, double)>>();
        var order = new List<List<(double, double)>>();
        for (int i = 0; i < n; i++)
        {
            int r = Find(i);
            if (!byRoot.TryGetValue(r, out var list)) { byRoot[r] = list = new List<(double, double)>(); order.Add(list); }
            list.Add(pts[i]);
        }
        return order;
    }

    /// <summary>
    /// Convex hull (Andrew's monotone chain), counter-clockwise with east as x and north as y; empty for
    /// fewer than 3 distinct points or points in a line (the map draws those as a ring instead).
    /// </summary>
    public static (double Ns, double Ew)[] ConvexHull(IReadOnlyList<(double Ns, double Ew)> input)
    {
        var p = new List<(double Ns, double Ew)>(input);
        p.Sort(static (u, v) => u.Ew != v.Ew ? u.Ew.CompareTo(v.Ew) : u.Ns.CompareTo(v.Ns));
        for (int i = p.Count - 1; i > 0; i--)
            if (Math.Abs(p[i].Ns - p[i - 1].Ns) < 1e-9 && Math.Abs(p[i].Ew - p[i - 1].Ew) < 1e-9) p.RemoveAt(i);
        if (p.Count < 3) return Array.Empty<(double, double)>();
        static double Cross((double Ns, double Ew) o, (double Ns, double Ew) a, (double Ns, double Ew) b) =>
            (a.Ew - o.Ew) * (b.Ns - o.Ns) - (a.Ns - o.Ns) * (b.Ew - o.Ew);
        var h = new (double Ns, double Ew)[p.Count * 2];
        int k = 0;
        for (int i = 0; i < p.Count; i++)
        {
            while (k >= 2 && Cross(h[k - 2], h[k - 1], p[i]) <= 0) k--;
            h[k++] = p[i];
        }
        for (int i = p.Count - 2, lower = k + 1; i >= 0; i--)
        {
            while (k >= lower && Cross(h[k - 2], h[k - 1], p[i]) <= 0) k--;
            h[k++] = p[i];
        }
        k--;   // the last point is the first
        if (k < 3) return Array.Empty<(double, double)>();
        var hull = new (double Ns, double Ew)[k];
        Array.Copy(h, hull, k);
        return hull;
    }

    // ── Colours (0xAARRGGBB; the map converts with RynthTheme.Argb) ──────

    /// <summary>A steady hue per creature type (golden-angle steps); grey-blue for not known.</summary>
    public static uint TypeColour(int type, byte alpha)
    {
        if (type <= 0) return (uint)alpha << 24 | 0x788CA0u;
        float h = (type * 0.618034f) % 1f;
        HsvToRgb(h, 0.70f, 0.95f, out byte r, out byte g, out byte b);
        return (uint)alpha << 24 | (uint)r << 16 | (uint)g << 8 | b;
    }

    /// <summary>Green (low) through yellow and orange to red (level 200+); grey when the level isn't known.</summary>
    public static uint LevelColour(int level, byte alpha)
    {
        if (level <= 0) return (uint)alpha << 24 | 0x8C8C8Cu;
        float t = Math.Clamp(level / 200f, 0f, 1f);
        HsvToRgb((1f - t) * 0.33f, 0.80f, 0.95f, out byte r, out byte g, out byte b);   // hue 120 deg -> 0 deg
        return (uint)alpha << 24 | (uint)r << 16 | (uint)g << 8 | b;
    }

    private static void HsvToRgb(float h, float s, float v, out byte r, out byte g, out byte b)
    {
        float c = v * s, x = c * (1 - Math.Abs(h * 6 % 2 - 1)), m = v - c;
        (float rf, float gf, float bf) = ((int)(h * 6) % 6) switch
        {
            0 => (c, x, 0f), 1 => (x, c, 0f), 2 => (0f, c, x), 3 => (0f, x, c), 4 => (x, 0f, c), _ => (c, 0f, x),
        };
        r = (byte)Math.Clamp((int)((rf + m) * 255), 0, 255);
        g = (byte)Math.Clamp((int)((gf + m) * 255), 0, 255);
        b = (byte)Math.Clamp((int)((bf + m) * 255), 0, 255);
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long l)
            ? (int)Math.Clamp(l, int.MinValue, int.MaxValue) : 0;

    private static bool Num(JsonElement e, string name, out double d)
    {
        d = 0;
        return e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out d) && double.IsFinite(d);
    }
}
