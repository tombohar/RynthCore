using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace TrackMobLocationsSettingTests
{
    // Reaches RynthCore.Engine's internal settings mirror by reflection. See the csproj.
    internal static class Program
    {
        private static int _fails, _asserts;
        private static void Check(bool cond, string msg)
        {
            _asserts++;
            if (!cond) { _fails++; Console.WriteLine($"  [FAIL] {msg}"); }
        }

        private const string Ns = "RynthCore.Engine.UI.Data.";
        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        private static int Main()
        {
            Assembly engine = Assembly.Load("RynthCore.Engine");
            Type settingsType = engine.GetType(Ns + "RynthAiSettings", throwOnError: true)!;
            Type ctxType = engine.GetType(Ns + "RynthAiSettingsJsonContext", throwOnError: true)!;
            Type schemaType = engine.GetType(Ns + "SettingsSchema", throwOnError: true)!;
            PropertyInfo? prop = settingsType.GetProperty("TrackMobLocations", All);
            Check(prop != null && prop.PropertyType == typeof(bool?), "the mirror has a nullable bool TrackMobLocations (RynthAi's payload name)");
            if (prop == null) return Finish();

            object ctx = ctxType.GetProperty("Default", All)!.GetValue(null)!;
            var info = (JsonTypeInfo)ctxType.GetProperty("RynthAiSettings", All)!.GetValue(ctx)!;
            object Parse(string json) => JsonSerializer.Deserialize(json, info)!;

            object fresh = Activator.CreateInstance(settingsType, nonPublic: true)!;
            Check(prop.GetValue(fresh) == null, "a fresh mirror holds no value");
            Check(prop.GetValue(Parse("{\"OutdoorHuntRange\":60}")) == null, "a RynthAi without it: absent (null)");
            Check((bool?)prop.GetValue(Parse("{\"TrackMobLocations\":false}")) == false, "RynthAi sends off");
            Check((bool?)prop.GetValue(Parse("{\"TrackMobLocations\":true}")) == true, "RynthAi sends on");
            Check(JsonSerializer.Serialize(fresh, info).Contains("\"TrackMobLocations\":null"), "an unset mirror saves null");

            object? nav = null;
            foreach (object t in (IEnumerable)schemaType.GetField("Tabs", All)!.GetValue(null)!)
                if ((string)t.GetType().GetProperty("Name")!.GetValue(t)! == "Navigation") nav = t;
            Check(nav != null, "a Navigation tab");
            if (nav == null) return Finish();

            var labels = new List<string>();
            object? row = null;
            int matches = 0;
            foreach (object r in (IEnumerable)nav.GetType().GetProperty("Rows")!.GetValue(nav)!)
            {
                string label = (string?)r.GetType().GetProperty("Label")!.GetValue(r) ?? "";
                labels.Add(label);
                if (label == "Track Monster Locations") { row = r; matches++; }
            }
            Check(matches == 1, "exactly one Track Monster Locations row, under Navigation");
            int section = labels.IndexOf("Monster Locations"), at = labels.IndexOf("Track Monster Locations");
            Check(section >= 0 && at == section + 1, "under its own Monster Locations heading");
            Check(at > labels.IndexOf("Go for") && at < labels.IndexOf("Stop & Turn Angle"), "after Outdoor Hunt, before Steering");
            if (row == null) return Finish();

            Type rt = row.GetType();
            Check(rt.GetProperty("Kind")!.GetValue(row)!.ToString() == "Bool", "a switch");
            string tip = (string?)rt.GetProperty("Tooltip")!.GetValue(row) ?? "";
            Check(tip.Contains("Show > Mobs") && tip.Contains("/ra mobwhere") && tip.Contains("Default off"), "tooltip: where it shows, the command, default off");
            var get = (Delegate)rt.GetProperty("Get")!.GetValue(row)!;
            var set = (Delegate)rt.GetProperty("Set")!.GetValue(row)!;
            MethodInfo visible = rt.GetMethod("IsVisible")!;
            Check(!(bool)visible.Invoke(row, new[] { fresh })!, "hidden while RynthAi hasn't sent the value");
            object off = Parse("{\"OutdoorHuntRange\":60,\"TrackMobLocations\":false}");
            Check((bool)visible.Invoke(row, new[] { off })!, "shown once RynthAi sends it");
            Check(Convert.ToDouble(get.DynamicInvoke(off)) == 0, "off reads off");
            set.DynamicInvoke(off, 1.0);
            Check((bool?)prop.GetValue(off) == true, "turning it on sets true");
            string after = JsonSerializer.Serialize(off, info);
            Check(after.Contains("\"TrackMobLocations\":true") && after.Contains("\"OutdoorHuntRange\":60"), "the rest rides along unchanged");
            return Finish();
        }

        private static int Finish()
        {
            Console.WriteLine(_fails == 0 ? $"All {_asserts} checks passed." : $"{_fails} of {_asserts} checks FAILED.");
            return _fails == 0 ? 0 : 1;
        }
    }
}
