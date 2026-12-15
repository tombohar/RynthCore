using System.Globalization;
using RynthCore.Engine.UI.Data;

namespace MobLocationDataTests;

// Offline tests for the World Map's Mobs layer and the Atlas's Mob places. See the csproj.
internal static class Program
{
    private static int _fails, _asserts;
    private static void Check(bool cond, string msg)
    {
        _asserts++;
        if (!cond) { _fails++; Console.WriteLine($"  [FAIL] {msg}"); }
    }
    private static void Eq<T>(T actual, T expected, string msg) =>
        Check(EqualityComparer<T>.Default.Equals(actual, expected), $"{msg}: expected '{expected}', got '{actual}'");

    // Stands in for RynthNavStatus.Coord.
    private static string Coord(double ns, double ew) =>
        string.Format(CultureInfo.InvariantCulture, "{0:0.0}{1}, {2:0.0}{3}", Math.Abs(ns), ns < 0 ? "S" : "N", Math.Abs(ew), ew < 0 ? "W" : "E");

    private static int Main()
    {
        Sample();
        Malformed();
        Hull();
        Colours();
        Console.WriteLine();
        Console.WriteLine(_fails == 0 ? $"PASS ({_asserts} checks)" : $"FAIL ({_fails} of {_asserts} checks failed)");
        return _fails == 0 ? 0 : 1;
    }

    // As RynthAi's MobLocationStore writes it (compact; here spread out to read).
    private const string Json = """
    {"schema":1,"mobs":[
      {"name":"Drudge Skulker","wcid":7,"type":3,"level":12,"last":1765454400,"samples":[
        {"ns":10.0,"ew":20.0,"z":10,"cell":2846097434,"t":1765454400},
        {"ns":10.4,"ew":20.3,"z":10,"cell":2846097434,"t":1765454400},
        {"ns":10.2,"ew":20.9,"z":10,"cell":2846097434,"t":1765454400},
        {"ns":-30.0,"ew":-40.0,"z":10,"cell":2846097434,"t":1765454400},
        {"ns":1.0,"ew":1.0,"z":-6,"cell":25362693,"dng":true,"t":1765454400}]},
      {"name":"Mosswart Mumu","wcid":12,"type":4,"samples":[{"ns":5.0,"ew":5.0,"t":1}]},
      {"name":"Tunnel Worm","wcid":33,"samples":[{"ns":50.0,"ew":-60.0,"t":1}]},
      {"name":"Cow","wcid":40,"type":12,"samples":[{"ns":1.0,"ew":1.0,"t":1}]},
      {"name":"Lamp","wcid":41,"type":64,"samples":[{"ns":1.0,"ew":1.0,"t":1}]},
      {"name":"Crypt Ghoul","wcid":50,"type":14,"samples":[{"ns":0.0,"ew":0.0,"cell":25362693,"dng":true,"t":1}]}
    ]}
    """;

    private static void Sample()
    {
        MobMapSnapshot s = MobLocationData.Parse(Json, "x.json", Coord);
        Eq(s.Monsters, 3, "three monsters outdoors (the cow and lamp are left out, the ghoul is only in a dungeon)");
        Eq(s.Areas.Length, 4, "the skulker's two areas, the mumu's, the worm's");
        Check(s.Areas.All(a => a.Name is not ("Cow" or "Lamp" or "Crypt Ghoul")), "no critter, prop or dungeon-only monster");
        MobArea[] sk = s.Areas.Where(a => a.Name == "Drudge Skulker").ToArray();
        Eq(sk[0].Count, 3, "the bigger skulker area first: three samples (the dungeon one isn't a map point)");
        Eq(sk[1].Count, 1, "...then the lone one far south-west");
        Check(Math.Abs(sk[0].MinNs - 10.0) < 1e-9 && Math.Abs(sk[0].MaxEw - 20.9) < 1e-9, "its box");
        Check(Math.Abs(sk[0].CNs - 10.2) < 1e-9 && Math.Abs(sk[0].CEw - (20.0 + 20.3 + 20.9) / 3) < 1e-9, "its middle");
        Eq(sk[0].Hull.Length, 3, "a hull round its three points");
        Eq(sk[1].Hull.Length, 0, "one point: no hull (drawn as a ring)");
        Eq(sk[0].Level, 12, "the real level from the file");
        Check(s.HasLevels, "the file has a level");
        Eq(s.Areas.Single(a => a.Name == "Tunnel Worm").CreatureType, 0, "a type not known stays 0");
        Check(s.Types.SequenceEqual(new[] { 3, 4, 0 }), $"types by name, not known last ({string.Join(",", s.Types)})");

        Eq(s.Places.Length, s.Areas.Length, "one Atlas place per area");
        NavPlace p = s.Places.First(x => x.Name == "Drudge Skulker");
        Eq(p.Type, MobLocationData.AtlasType, "type Mob");
        Check(p.OnMap && Math.Abs(p.Ns - 10.2) < 1e-9, "on the map at the area's middle (Go goes there)");
        Eq(p.CoordText, "10.2N, 20.4E", "its coordinates as the engine shows them");
        Check(p.Desc.Contains("Drudge") && p.Desc.Contains("level 12") && p.Desc.Contains("3 times"), $"says what and how often ({p.Desc})");
        NavPlace worm = s.Places.Single(x => x.Name == "Tunnel Worm");
        Check(!worm.Desc.Contains("level") && worm.LevelText.Length == 0, "no level claimed when none is known");
        Check(s.Status.Contains("3 monsters") && s.Status.Contains("4 hunt areas"), s.Status);
    }

    private static void Malformed()
    {
        MobMapSnapshot e = MobLocationData.Parse("""{"schema":1,"mobs":[]}""", "e.json", Coord);
        Eq(e.Areas.Length, 0, "empty file: nothing");
        Check(e.Status.Contains("No monsters"), "says so");
        MobMapSnapshot m = MobLocationData.Parse("""
        {"mobs":[
          {"wcid":1,"samples":[{"ns":1,"ew":1}]},
          {"name":"  ","wcid":2,"samples":[{"ns":1,"ew":1}]},
          {"name":"NoSamples","wcid":3},
          {"name":"BadSamples","wcid":4,"samples":[{"ns":"x","ew":1},{"ew":2},7,{"ns":500,"ew":1}]},
          {"name":"Fine","wcid":5,"type":"oops","level":-4,"samples":[{"ns":1,"ew":1},null]},
          "a string",
          {"name":"BigWcid","wcid":4294967295,"samples":[{"ns":2,"ew":2}]}
        ]}
        """, "m.json", Coord);
        Check(m.Areas.Select(a => a.Name).OrderBy(n => n).SequenceEqual(new[] { "BigWcid", "Fine" }), $"only the usable rows ({string.Join(",", m.Areas.Select(a => a.Name))})");
        Eq(m.Areas.Single(a => a.Name == "Fine").Level, 0, "a bad level is not known");
        Eq(m.Areas.Single(a => a.Name == "BigWcid").Wcid, uint.MaxValue, "a wcid past int");
        Eq(MobLocationData.Parse("""[1,2]""", "a.json", Coord).Areas.Length, 0, "not an object: nothing");
        bool threw = false;
        try { MobLocationData.Parse("""{"mobs":[{"name":"Dr""", "t.json", Coord); } catch (System.Text.Json.JsonException) { threw = true; }
        Check(threw, "a file that doesn't parse throws (the source keeps what it showed)");

        // A hand-edited file with more samples than RynthAi keeps: capped.
        var sb = new System.Text.StringBuilder("""{"mobs":[{"name":"Many","wcid":9,"samples":[""");
        for (int i = 0; i < 500; i++) sb.Append(i == 0 ? "" : ",").Append(CultureInfo.InvariantCulture, $"{{\"ns\":{i * 0.01},\"ew\":0}}");
        sb.Append("]}]}");
        MobMapSnapshot many = MobLocationData.Parse(sb.ToString(), "many.json", Coord);
        Eq(many.Areas.Sum(a => a.Count), MobLocationData.MaxSamples, "at most MaxSamples a monster");
    }

    private static void Hull()
    {
        var square = new List<(double, double)> { (0, 0), (0, 1), (1, 1), (1, 0), (0.5, 0.5), (0.2, 0.7), (1, 1) };
        var h = MobLocationData.ConvexHull(square);
        Eq(h.Length, 4, "a square's hull is its corners (the inside points and the repeat go)");
        double area = 0;
        for (int i = 0; i < h.Length; i++) { var a = h[i]; var b = h[(i + 1) % h.Length]; area += a.Ew * b.Ns - b.Ew * a.Ns; }
        Check(area > 0, "counter-clockwise (east x, north y)");
        Eq(MobLocationData.ConvexHull(new List<(double, double)> { (0, 0), (1, 1), (2, 2), (3, 3) }).Length, 0, "points in a line: no hull");
        Eq(MobLocationData.ConvexHull(new List<(double, double)> { (0, 0), (0, 0), (1, 1) }).Length, 0, "two distinct points: no hull");

        var chain = MobLocationData.Cluster(new List<(double, double)> { (0, 0), (0.9, 0), (1.8, 0), (5, 5) });
        Eq(chain.Count, 2, "single linkage: a chain within 1 degree is one area");
        Eq(chain[0].Count, 3, "...of three");
        Eq(MobLocationData.Cluster(new List<(double, double)> { (0, 0), (1.01, 0) }).Count, 2, "just over 1 degree: two");
    }

    private static void Colours()
    {
        Eq(MobLocationData.TypeColour(3, 0xFF), MobLocationData.TypeColour(3, 0xFF), "a type's colour is steady");
        Check(MobLocationData.TypeColour(3, 0xFF) != MobLocationData.TypeColour(4, 0xFF), "drudges and mosswarts differ");
        Eq(MobLocationData.TypeColour(0, 0x80) >> 24, 0x80u, "the alpha is the one asked for");
        Eq(MobLocationData.LevelColour(0, 0xFF) & 0xFFFFFF, 0x8C8C8Cu, "no level: grey");
        uint low = MobLocationData.LevelColour(1, 0xFF), high = MobLocationData.LevelColour(250, 0xFF);
        Check(((low >> 8) & 0xFF) > ((low >> 16) & 0xFF), "low levels are green");
        Check(((high >> 16) & 0xFF) > ((high >> 8) & 0xFF), "high levels are red");
        Eq(MobLocationData.TypeName(0), "Not known", "type 0");
        Eq(MobLocationData.TypeName(3), "Drudge", "type 3");
        Eq(MobLocationData.TypeName(31), "Human", "type 31");
        Eq(MobLocationData.TypeName(999), "type 999", "past the table");
        Check(!MobLocationData.IsHuntMobType(12) && !MobLocationData.IsHuntMobType(64) && MobLocationData.IsHuntMobType(0), "the same hunt types as RynthAi");
    }
}
