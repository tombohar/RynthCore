using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RynthCore.App;
using RynthCore.Engine.Plugins;
using static RynthCore.Engine.UI.AcWindowChromePolicy;

namespace RynthCore.Engine
{
    /// <summary>Stub of the engine's log: the lines go to stdout, where the parent test reads them.</summary>
    internal static class RynthLog
    {
        internal static void Plugin(string msg) => Console.WriteLine("[PLG] " + msg);
        internal static void Info(string msg) => Console.WriteLine("[INF] " + msg);
        internal static void Warn(string msg) => Console.WriteLine("[WRN] " + msg);
    }
}

namespace EngineSettingsTests
{
    // Offline tests for saving engine.json. See the csproj.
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

        private static string _root = "";

        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--child")
                return Child(args.Skip(1).ToArray());

            _root = Path.Combine(Path.GetTempPath(), "rynth-engine-settings-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            try
            {
                Run(nameof(MergeKeepsForeignKeys), MergeKeepsForeignKeys);
                Run(nameof(MergeEmptyOrMissingFile), MergeEmptyOrMissingFile);
                Run(nameof(MergeRefusesUnreadableFile), MergeRefusesUnreadableFile);
                Run(nameof(WriteAtomicCreatesAndReplaces), WriteAtomicCreatesAndReplaces);
                Run(nameof(OwnedKeysMatchEngineSettings), OwnedKeysMatchEngineSettings);
                Run(nameof(SaveKeepsLauncherKeys), SaveKeepsLauncherKeys);
                Run(nameof(SaveRoundTripsOwnedKeys), SaveRoundTripsOwnedKeys);
                Run(nameof(MergeChangedKeysOnly), MergeChangedKeysOnly);
                Run(nameof(StaleClientDoesNotOverwriteOtherClientsKeys), StaleClientDoesNotOverwriteOtherClientsKeys);
                Run(nameof(EverySetterWritesOnlyItsOwnKey), EverySetterWritesOnlyItsOwnKey);
                Run(nameof(NoSaveWithoutAKey), NoSaveWithoutAKey);
                Run(nameof(AutoIdModeRoundTrips), AutoIdModeRoundTrips);
                Run(nameof(SaveWithoutFileWritesOwnedKeys), SaveWithoutFileWritesOwnedKeys);
                Run(nameof(SaveLeavesMalformedFileAlone), SaveLeavesMalformedFileAlone);
                Run(nameof(MaxHotReloadsReadAndKept), MaxHotReloadsReadAndKept);
                Run(nameof(CloseOnServerDisconnectDefaultOnAndSaved), CloseOnServerDisconnectDefaultOnAndSaved);
                Run(nameof(TransitionGateDefaultOnAndSaved), TransitionGateDefaultOnAndSaved);
                Run(nameof(WebPanelDefaultOnAndSaved), WebPanelDefaultOnAndSaved);
                Run(nameof(HoldReloadInWorldOptInAndSaved), HoldReloadInWorldOptInAndSaved);
                Run(nameof(IltServerNamesEdit), IltServerNamesEdit);
                Run(nameof(DisplaySettingsDefaultsAndSaved), DisplaySettingsDefaultsAndSaved);
                Run(nameof(PanelLayoutPerCharacterDefaultOnAndSaved), PanelLayoutPerCharacterDefaultOnAndSaved);
                Run(nameof(PopOutReturnsToLastSpotDefaultOnAndSaved), PopOutReturnsToLastSpotDefaultOnAndSaved);
                Run(nameof(BorderlessDecisions), BorderlessDecisions);
                Run(nameof(PlacementDecisions), PlacementDecisions);
                Run(nameof(PlacementRestoreIsPositionOnly), PlacementRestoreIsPositionOnly);
                Run(nameof(PlacementSaveNeedsAStableInWorldRect), PlacementSaveNeedsAStableInWorldRect);
                Run(nameof(AcWindowChromeNeverResizes), AcWindowChromeNeverResizes);
                Run(nameof(PlacementSizeIsAcsResolution), PlacementSizeIsAcsResolution);
                Run(nameof(PlacementFitWithNothingSaved), PlacementFitWithNothingSaved);
                Run(nameof(BorderlessFullScreenFillsMonitor), BorderlessFullScreenFillsMonitor);
                Run(nameof(SavedSizeIgnoredLine), SavedSizeIgnoredLine);
                Run(nameof(DisplayChangePutsWindowBack), DisplayChangePutsWindowBack);
                Run(nameof(DisplayChangeBurstIsDebounced), DisplayChangeBurstIsDebounced);
                Run(nameof(PlacementFilesArePerClient), PlacementFilesArePerClient);
                Run(nameof(PlacementFileRoundTrips), PlacementFileRoundTrips);
            }
            finally
            {
                try { Directory.Delete(_root, true); } catch { }
            }
            Console.WriteLine();
            Console.WriteLine(_fails == 0 && _asserts > 0 ? $"PASS ({_asserts} assertions)" : $"FAIL ({_fails} of {_asserts} assertions failed)");
            return _fails == 0 && _asserts > 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            int before = _fails;
            try { test(); }
            catch (Exception ex) { _fails++; _asserts++; Console.WriteLine($"  [FAIL] {name} threw {ex.GetType().Name}: {ex.Message}"); }
            Console.WriteLine($"{(_fails == before ? "ok  " : "FAIL")} {name}");
        }

        // ── The real EngineSettings, in a child process ─────────────────────────

        /// <summary>Runs in the child: one EngineSettings call against RYNTHCORE_ENGINE_SETTINGS.</summary>
        private static int Child(string[] args)
        {
            try
            {
                switch (args[0])
                {
                    case "hook-off": EngineSettings.SetUiHookEnabled(args[1], false); break;
                    case "add-plugin": EngineSettings.AddPluginPath(args[1]); break;
                    case "imgui-off": EngineSettings.EnableImGuiBackend = false; break;
                    case "insertrel-on": EngineSettings.InsertReleasesUi = true; break;
                    case "remove-plugin": EngineSettings.RemovePluginPath(int.Parse(args[1])); break;
                    case "stale":
                        // A stale client: it has read the file (EnsureLoaded), another client then edits
                        // the file (args[1] = a JSON object merged over it), and only then does this client
                        // change one setting (args[2..] = a child command) and save.
                        {
                            _ = EngineSettings.TransitionGate;
                            string file = Environment.GetEnvironmentVariable("RYNTHCORE_ENGINE_SETTINGS")!;
                            var theirs = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
                            foreach (var kv in System.Text.Json.Nodes.JsonNode.Parse(args[1])!.AsObject().ToList())
                            {
                                theirs.Remove(kv.Key);
                                theirs[kv.Key] = kv.Value?.DeepClone();
                            }
                            File.WriteAllText(file, theirs.ToJsonString());
                            return Child(args.Skip(2).ToArray());
                        }
                    case "dcclose-off": EngineSettings.CloseOnServerDisconnect = false; break;
                    case "dcclose-on": EngineSettings.CloseOnServerDisconnect = true; break;
                    case "tgate-off": EngineSettings.TransitionGate = false; break;
                    case "tgate-on": EngineSettings.TransitionGate = true; break;
                    case "webpanel-off": EngineSettings.WebPanel = false; break;
                    case "webpanel-on": EngineSettings.WebPanel = true; break;
                    case "borderless-on": EngineSettings.BorderlessWindowed = true; break;
                    case "borderless-off": EngineSettings.BorderlessWindowed = false; break;
                    case "layout-on": EngineSettings.RememberWindowLayout = true; break;
                    case "layout-off": EngineSettings.RememberWindowLayout = false; break;
                    case "charlayout-on": EngineSettings.PanelLayoutPerCharacter = true; break;
                    case "charlayout-off": EngineSettings.PanelLayoutPerCharacter = false; break;
                    case "popspot-on": EngineSettings.PopOutReturnsToLastSpot = true; break;
                    case "popspot-off": EngineSettings.PopOutReturnsToLastSpot = false; break;
                    case "acpos-on": EngineSettings.RememberAcWindowPosition = true; break;
                    case "acpos-off": EngineSettings.RememberAcWindowPosition = false; break;
                    case "hold-on": EngineSettings.HoldReloadInWorld = true; break;
                    case "hold-off": EngineSettings.HoldReloadInWorld = false; break;
                    case "hold-minutes": EngineSettings.HoldReloadInWorldMaxMinutes = int.Parse(args[1]); break;
                    case "uicost-on": EngineSettings.UiCostLog = true; break;
                    case "uicost-off": EngineSettings.UiCostLog = false; break;
                    case "uicost-ms": EngineSettings.UiCostThresholdMs = int.Parse(args[1]); break;
                    case "textsize": EngineSettings.InterfaceTextSize = int.Parse(args[1]); break;
                    case "autoid":
                        if (!RynthCore.Engine.Compatibility.AutoIdPolicy.TryParseMode(args[1], out var aim)) throw new ArgumentException(args[1]);
                        EngineSettings.AutoIdMode = aim;
                        break;
                    case "ilt-add": Console.WriteLine("Changed=" + EngineSettings.EditIltServerName(args[1], add: true)); break;
                    case "ilt-remove": Console.WriteLine("Changed=" + EngineSettings.EditIltServerName(args[1], add: false)); break;
                    case "dump":
                        Console.WriteLine("AutoIdMode=" + EngineSettings.AutoIdMode);
                        Console.WriteLine("PluginPaths=" + string.Join("|", EngineSettings.PluginPaths));
                        Console.WriteLine("StartTooltip=" + EngineSettings.IsUiHookEnabled("StartTooltip"));
                        Console.WriteLine("DecalBridge=" + EngineSettings.DecalBridgeMode);
                        Console.WriteLine("ImGuiBackend=" + EngineSettings.EnableImGuiBackend);
                        Console.WriteLine("ServerMessageStream=" + EngineSettings.ServerMessageStream);
                        Console.WriteLine("MaxHotReloads=" + EngineSettings.MaxHotReloads);
                        Console.WriteLine("CloseOnServerDisconnect=" + EngineSettings.CloseOnServerDisconnect);
                        Console.WriteLine("TransitionGate=" + EngineSettings.TransitionGate);
                        Console.WriteLine("WebPanel=" + EngineSettings.WebPanel);
                        Console.WriteLine("BorderlessWindowed=" + EngineSettings.BorderlessWindowed);
                        Console.WriteLine("RememberWindowLayout=" + EngineSettings.RememberWindowLayout);
                        Console.WriteLine("PanelLayoutPerCharacter=" + EngineSettings.PanelLayoutPerCharacter);
                        Console.WriteLine("PopOutReturnsToLastSpot=" + EngineSettings.PopOutReturnsToLastSpot);
                        Console.WriteLine("RememberAcWindowPosition=" + EngineSettings.RememberAcWindowPosition);
                        Console.WriteLine("HoldReloadInWorld=" + EngineSettings.HoldReloadInWorld);
                        Console.WriteLine("HoldReloadInWorldMaxMinutes=" + EngineSettings.HoldReloadInWorldMaxMinutes);
                        Console.WriteLine("IltServerNames=" + (EngineSettings.IltServerNames is { } n ? string.Join("|", n) : "(none)"));
                        break;
                    default: throw new ArgumentException(args[0]);
                }
                Console.WriteLine("CHILD-OK");
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"CHILD-THREW {ex.GetType().Name}: {ex.Message}");
                return 2;
            }
        }

        private static (int Exit, string Out) RunChild(string settingsPath, params string[] args)
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("--child");
            foreach (string a in args) psi.ArgumentList.Add(a);
            psi.Environment["RYNTHCORE_ENGINE_SETTINGS"] = settingsPath;
            using Process p = Process.Start(psi)!;
            string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode, output);
        }

        private static string NewDir(string name)
        {
            string dir = Path.Combine(_root, name);
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static JsonElement ReadJson(string path)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.Clone();
        }

        private static string Raw(JsonElement el) => el.GetRawText().Replace(" ", "").Replace("\r", "").Replace("\n", "");

        private static void NoTempFilesLeft(string dir) =>
            Eq(string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName).Where(n => n != "engine.json")), "", "only engine.json in the folder (no temp file left)");

        // A launcher-written engine.json: the engine's keys plus the launcher's (and an unknown tool's).
        private const string LauncherFile = """
            {
              "PluginPaths": [ "C:\\Games\\RynthSuite\\Plugins\\RynthCore.Plugin.RynthAi.dll" ],
              "EnableImGuiShell": false,
              "EnableImGuiBackend": true,
              "EnableDcompOverlay": true,
              "DecalBridge": "On",
              "DecalInGameImGui": true,
              "LoggingLevel": "Debug",
              "LauncherWindow": { "X": 10, "Y": -4, "Docked": [ "Plugins", { "Tab": 2 } ], "Note": null },
              "SomeNumber": 1.50,
              "Unicode": "Dereth \u00e9 \u2014"
            }
            """;

        private static void SaveKeepsLauncherKeys()
        {
            string dir = NewDir("keeps");
            string path = Path.Combine(dir, "engine.json");
            File.WriteAllText(path, LauncherFile);
            JsonElement before = ReadJson(path);

            var (exit, output) = RunChild(path, "hook-off", "StartTooltip");
            Eq(exit, 0, "child exit code (" + output.Trim() + ")");

            JsonElement after = ReadJson(path);
            foreach (string key in new[] { "EnableDcompOverlay", "LoggingLevel", "LauncherWindow", "SomeNumber", "Unicode" })
            {
                Check(after.TryGetProperty(key, out JsonElement v), $"launcher key {key} kept");
                if (after.TryGetProperty(key, out v))
                    Check(JsonElement.DeepEquals(v, before.GetProperty(key)), $"launcher key {key} value unchanged: {Raw(v)}");
            }
            Eq(after.GetProperty("SomeNumber").GetRawText(), "1.50", "a number keeps its exact text");
            Eq(after.GetProperty("Unicode").GetString(), "Dereth \u00e9 \u2014", "non-ASCII text intact");

            // The engine's own keys: only the one changed (DisabledUiHooks) is written; every other
            // key keeps exactly what the file had (another client's change to those must not be
            // overwritten with this client's stale copy).
            Eq(string.Join(",", after.GetProperty("DisabledUiHooks").EnumerateArray().Select(e => e.GetString())), "StartTooltip", "DisabledUiHooks written");
            Eq(Raw(after.GetProperty("PluginPaths")), Raw(before.GetProperty("PluginPaths")), "PluginPaths kept");
            Eq(after.GetProperty("EnableImGuiShell").GetBoolean(), false, "EnableImGuiShell kept");
            Eq(after.GetProperty("DecalBridge").GetString(), "On", "DecalBridge On kept");
            foreach (JsonProperty p in before.EnumerateObject())
                Check(after.TryGetProperty(p.Name, out JsonElement kept) && JsonElement.DeepEquals(kept, p.Value), $"unchanged key {p.Name} keeps the file's value");
            foreach (string key in new[] { "EnablePlugins", "EnableDatShareHook", "EnableAvaloniaOverlay", "EnableD3D9Hook", "EnableEngine", "EngineHookCount", "EnableHangMinidump", "PreventIdleLogoff" })
                Check(after.TryGetProperty(key, out _) == before.TryGetProperty(key, out _), $"owned key {key} not added or dropped by an unrelated save");

            // No key twice.
            var names = after.EnumerateObject().Select(p => p.Name).ToList();
            Eq(names.Count, names.Distinct(StringComparer.Ordinal).Count(), "no duplicate keys");
            NoTempFilesLeft(dir);

            // A second save (another owned key) still keeps them.
            (exit, output) = RunChild(path, "imgui-off");
            Eq(exit, 0, "second child exit code (" + output.Trim() + ")");
            after = ReadJson(path);
            Eq(after.GetProperty("EnableImGuiBackend").GetBoolean(), false, "EnableImGuiBackend saved");
            Check(after.TryGetProperty("EnableDcompOverlay", out _) && after.TryGetProperty("LauncherWindow", out _), "launcher keys survive a second save");
            Eq(after.GetProperty("DisabledUiHooks").GetArrayLength(), 1, "first save's DisabledUiHooks kept");
        }

        private static void SaveRoundTripsOwnedKeys()
        {
            string dir = NewDir("roundtrip");
            string path = Path.Combine(dir, "engine.json");
            File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", "\"ServerMessageStream\": false, \"LoggingLevel\""));
            string plugin = Path.Combine(dir, "RynthCore.Plugin.RynthNav.dll");
            Eq(RunChild(path, "add-plugin", plugin).Exit, 0, "add-plugin");
            Eq(RunChild(path, "hook-off", "StartTooltip").Exit, 0, "hook-off");

            var (exit, output) = RunChild(path, "dump");
            Eq(exit, 0, "dump");
            Check(output.Contains("PluginPaths=C:\\Games\\RynthSuite\\Plugins\\RynthCore.Plugin.RynthAi.dll|" + plugin), "plugin paths read back in order: " + output);
            Check(output.Contains("StartTooltip=False"), "the hook is off after a reload");
            Check(output.Contains("DecalBridge=On"), "DecalBridge read back");
            Check(output.Contains("ServerMessageStream=False"), "ServerMessageStream false read back");
            Check(ReadJson(path).TryGetProperty("EnableDcompOverlay", out _), "launcher key still there");
        }

        // EngineSettingsFile.Merge with changedKeys: only the changed keys come from the engine, a changed
        // key at its default (left out of ownedJson) is removed, everything else keeps the file's value.
        private static void MergeChangedKeysOnly()
        {
            var keys = new HashSet<string>(StringComparer.Ordinal) { "A", "B", "C", "D" };
            string existing = """{ "A": 1, "B": 2, "C": 3, "D": 4, "Launcher": { "x": 1 }, "Mystery": [1, 2] }""";

            byte[]? merged = EngineSettingsFile.Merge(existing, Owned("""{ "A": 10, "B": 20, "C": 30 }"""), keys, out string? err, new[] { "B" });
            Check(merged != null && err == null, "merged");
            JsonElement r = JsonDocument.Parse(merged!).RootElement;
            Eq(r.GetProperty("B").GetInt32(), 20, "the changed key B is taken from the engine");
            Eq(r.GetProperty("A").GetInt32(), 1, "A (owned, unchanged) keeps the file's value");
            Eq(r.GetProperty("C").GetInt32(), 3, "C (owned, unchanged) keeps the file's value");
            Eq(r.GetProperty("D").GetInt32(), 4, "D (owned, not written by the engine, unchanged) is kept, not dropped");
            Eq(Raw(r.GetProperty("Launcher")), """{"x":1}""", "an unowned key is kept");
            Eq(Raw(r.GetProperty("Mystery")), "[1,2]", "an unknown key is kept");
            Eq(r.EnumerateObject().Count(), 6, "no key lost or duplicated");

            // A changed key the engine left out (back at its default) is removed.
            merged = EngineSettingsFile.Merge(existing, Owned("""{ "A": 10 }"""), keys, out _, new[] { "D" });
            r = JsonDocument.Parse(merged!).RootElement;
            Check(!r.TryGetProperty("D", out _), "a changed key at its default is removed");
            Eq(r.GetProperty("A").GetInt32(), 1, "...and A still keeps the file's value");

            // A changed key the file doesn't have yet is added.
            merged = EngineSettingsFile.Merge("""{ "A": 1 }""", Owned("""{ "A": 10, "B": 20 }"""), keys, out _, new[] { "B" });
            r = JsonDocument.Parse(merged!).RootElement;
            Eq(r.GetProperty("B").GetInt32(), 20, "a changed key not in the file is added");
            Eq(r.GetProperty("A").GetInt32(), 1, "A untouched");

            // No file (or an empty one): nothing to keep, everything the engine writes goes in.
            foreach (string? none in new[] { null, "", "  " })
            {
                merged = EngineSettingsFile.Merge(none, Owned("""{ "A": 10, "B": 20 }"""), keys, out _, new[] { "B" });
                Eq(Raw(JsonDocument.Parse(merged!).RootElement), """{"A":10,"B":20}""", $"'{none}': the whole settings are written when there is no file");
            }

            // No changedKeys (null): the old behaviour, every owned key rewritten from the engine.
            merged = EngineSettingsFile.Merge(existing, Owned("""{ "A": 10, "B": 20 }"""), keys, out _);
            r = JsonDocument.Parse(merged!).RootElement;
            Eq(r.GetProperty("A").GetInt32(), 10, "without changedKeys A is rewritten");
            Check(!r.TryGetProperty("C", out _), "without changedKeys an owned key the engine left out is dropped");

            // An unreadable file is still refused with changedKeys.
            byte[]? refused = EngineSettingsFile.Merge("{ \"A\": ", Owned("""{ "A": 1 }"""), keys, out string? bad, new[] { "A" });
            Check(refused == null && !string.IsNullOrEmpty(bad), "an unreadable file is refused");
        }

        // The 2026-10-16 bug: a client that never touched a setting wrote its stale copy over another
        // client's change. "stale" = the child has loaded the file, another client edits it, then the child
        // saves a different setting.
        private static void StaleClientDoesNotOverwriteOtherClientsKeys()
        {
            string dir = NewDir("stale");
            string path = Path.Combine(dir, "engine.json");
            File.WriteAllText(path, LauncherFile);

            // The other client turned several settings away from the default (this client holds the defaults).
            const string other = """
                { "TransitionGate": false, "BorderlessWindowed": true, "RememberWindowLayout": false,
                  "RememberAcWindowPosition": true, "HoldReloadInWorld": true, "HoldReloadInWorldMaxMinutes": 45,
                  "CloseOnServerDisconnect": false, "EnableImGuiBackend": false, "InsertReleasesUi": true,
                  "AutoIdMode": "All", "EnableImGuiShell": true, "IltServerNames": [ "Other" ],
                  "FromNewerBuild": { "k": [ 1, 2 ] } }
                """;
            var (exit, output) = RunChild(path, "stale", other, "hook-off", "StartTooltip");
            Eq(exit, 0, "stale child exit code (" + output.Trim() + ")");
            JsonElement after = ReadJson(path);
            using JsonDocument theirsDoc = JsonDocument.Parse(other);
            foreach (JsonProperty p in theirsDoc.RootElement.EnumerateObject())
                Check(after.TryGetProperty(p.Name, out JsonElement v) && JsonElement.DeepEquals(v, p.Value), $"the other client's {p.Name} survives this client's save");

            // The key this client changed is written.
            Eq(string.Join(",", after.GetProperty("DisabledUiHooks").EnumerateArray().Select(e => e.GetString())), "StartTooltip", "this client's own change is written");
            // The launcher's / unknown keys are still there.
            Check(after.TryGetProperty("LauncherWindow", out _) && after.TryGetProperty("EnableDcompOverlay", out _), "launcher keys kept");

            // A stale client changing a key back to its default removes just that key.
            (exit, output) = RunChild(path, "stale", """{ "HoldReloadInWorld": false }""", "tgate-on");
            Eq(exit, 0, "second stale child exit code (" + output.Trim() + ")");
            after = ReadJson(path);
            Check(!after.TryGetProperty("TransitionGate", out _), "TransitionGate changed back to its default is dropped");
            Eq(after.GetProperty("HoldReloadInWorld").GetBoolean(), false, "...and the other client's later HoldReloadInWorld=false is not reset");
            Eq(after.GetProperty("BorderlessWindowed").GetBoolean(), true, "...nor BorderlessWindowed");

            // Both clients change the same key: the later save is the one on disk (nothing to merge).
            (exit, output) = RunChild(path, "stale", """{ "HoldReloadInWorldMaxMinutes": 60 }""", "hold-minutes", "90");
            Eq(exit, 0, "same-key child exit code (" + output.Trim() + ")");
            Eq(ReadJson(path).GetProperty("HoldReloadInWorldMaxMinutes").GetInt32(), 90, "the same key changed in both: the later save wins");

            Eq(DumpValue(RunChild(path, "dump").Out, "BorderlessWindowed"), "True", "a later start reads the other client's value");
            var keys = ReadJson(path).EnumerateObject().Select(p => p.Name).ToList();
            Eq(keys.Count, keys.Distinct(StringComparer.Ordinal).Count(), "no duplicate keys");
            NoTempFilesLeft(dir);
        }

        // Each public setter's Save("Key") must name the key it changed: a wrong or missing name would
        // silently not persist. For every setter: a file with a non-default value for the other keys,
        // the setter run, and only that one key may differ afterwards.
        private static void EverySetterWritesOnlyItsOwnKey()
        {
            string dir = NewDir("setters");
            string path = Path.Combine(dir, "engine.json");
            string plugin = Path.Combine(dir, "RynthCore.Plugin.RynthNav.dll");
            // Sentinels away from every default, so a key written from memory shows up as a difference.
            string seed = LauncherFile.Replace("\"LoggingLevel\"", """
                "EnablePlugins": false, "EnableDatShareHook": false, "EnableAvaloniaOverlay": false, "EnableD3D9Hook": false,
                "EnableEngine": false, "EngineHookCount": 7, "EnableHangMinidump": false, "PreventIdleLogoff": false,
                "DecalStandDown": false, "ServerMessageStream": false, "FlightRecorder": false,
                "EnableLargeAddressAlignmentFix": false, "MaxHotReloads": 7, "ReportEndpoint": "http://x.invalid/",
                "EnablePluginOverlayWindows": false, "LoadAllServerPlugins": true, "IltHosts": [ "h.invalid" ],
                "DisabledUiHooks": [ "Seed" ], "HoldReloadInWorldMaxMinutes": 33, "LoggingLevel"
                """);

            // (child args, the engine.json key that setter owns, expected raw JSON afterwards or null = just "changed")
            var cases = new (string[] Args, string Key, string? Raw)[]
            {
                (new[] { "imgui-off" },                  "EnableImGuiBackend",          "false"),
                (new[] { "dcclose-off" },                "CloseOnServerDisconnect",     "false"),
                (new[] { "hook-off", "StartTooltip" },   "DisabledUiHooks",             "[\"Seed\",\"StartTooltip\"]"),
                (new[] { "insertrel-on" },               "InsertReleasesUi",            "true"),
                (new[] { "borderless-on" },              "BorderlessWindowed",          "true"),
                (new[] { "layout-off" },                 "RememberWindowLayout",        "false"),
                (new[] { "charlayout-off" },             "PanelLayoutPerCharacter",     "false"),
                (new[] { "popspot-off" },                "PopOutReturnsToLastSpot",     "false"),
                (new[] { "acpos-on" },                   "RememberAcWindowPosition",    "true"),
                (new[] { "hold-on" },                    "HoldReloadInWorld",           "true"),
                (new[] { "hold-minutes", "90" },         "HoldReloadInWorldMaxMinutes", "90"),
                (new[] { "uicost-off" },                 "UiCostLog",                   "false"),
                (new[] { "uicost-ms", "120" },           "UiCostThresholdMs",           "120"),
                (new[] { "textsize", "150" },            "InterfaceTextSize",           "150"),
                (new[] { "textsize", "80" },             "InterfaceTextSize",           "75"),    // between steps: the nearest one
                (new[] { "ilt-add", "Frosthaven" },      "IltServerNames",              null),
                (new[] { "autoid", "all" },              "AutoIdMode",                  "\"All\""),
                (new[] { "tgate-off" },                  "TransitionGate",              "false"),
                (new[] { "webpanel-off" },               "WebPanel",                    "false"),
                (new[] { "add-plugin", plugin },         "PluginPaths",                 null),
                (new[] { "remove-plugin", "0" },         "PluginPaths",                 null),
            };
            foreach (var (args, key, raw) in cases)
            {
                File.WriteAllText(path, seed);
                JsonElement before = ReadJson(path);
                var (exit, output) = RunChild(path, args);
                Eq(exit, 0, $"{args[0]}: exit code ({output.Trim()})");
                JsonElement after = ReadJson(path);
                Check(after.TryGetProperty(key, out JsonElement v), $"{args[0]}: {key} written");
                if (raw != null && after.TryGetProperty(key, out v))
                    Eq(Raw(v), raw, $"{args[0]}: {key} value");
                if (after.TryGetProperty(key, out v) && before.TryGetProperty(key, out JsonElement was))
                    Check(!JsonElement.DeepEquals(v, was), $"{args[0]}: {key} actually changed");
                foreach (JsonProperty p in before.EnumerateObject())
                    if (p.Name != key)
                        Check(after.TryGetProperty(p.Name, out JsonElement kept) && JsonElement.DeepEquals(kept, p.Value), $"{args[0]}: other key {p.Name} keeps the file's value");
                foreach (JsonProperty p in after.EnumerateObject())
                    if (p.Name != key)
                        Check(before.TryGetProperty(p.Name, out _), $"{args[0]}: no other key ({p.Name}) added");
            }
        }

        // Source guard: the only argument-less Save() call is the one inside Save(string key). A new
        // setter written as plain Save() would write nothing under the changed-keys rule.
        private static void NoSaveWithoutAKey()
        {
            string source = File.ReadAllText(FindUp(Path.Combine("src", "RynthCore.Engine", "Plugins", "EngineSettings.cs")));
            int bare = Regex.Matches(source, @"^\s*Save\(\);", RegexOptions.Multiline).Count;
            Eq(bare, 1, "EngineSettings.cs: Save() with no key is called only from Save(string key)");
            int keyed = 0;
            foreach (Match m in Regex.Matches(source, @"^\s*Save\(""(\w+)""\);", RegexOptions.Multiline))
            {
                keyed++;
                Check(EngineSettings.OwnedKeys.Contains(m.Groups[1].Value), $"Save(\"{m.Groups[1].Value}\") names an owned key");
            }
            Check(keyed >= 14, $"found the keyed Save calls ({keyed})");
        }

        private static void AutoIdModeRoundTrips()
        {
            string dir = NewDir("autoid");
            string path = Path.Combine(dir, "engine.json");
            File.WriteAllText(path, LauncherFile);
            var (exit, output) = RunChild(path, "dump");
            Eq(exit, 0, "dump");
            Check(output.Contains("AutoIdMode=Limited"), "default is Limited: " + output);

            Eq(RunChild(path, "autoid", "off").Exit, 0, "set off");
            Eq(ReadJson(path).GetProperty("AutoIdMode").GetString(), "Off", "saved as \"Off\"");
            (exit, output) = RunChild(path, "dump");
            Check(output.Contains("AutoIdMode=Off"), "Off read back: " + output);

            Eq(RunChild(path, "autoid", "all").Exit, 0, "set all");
            (exit, output) = RunChild(path, "dump");
            Check(output.Contains("AutoIdMode=All"), "All read back: " + output);

            Eq(RunChild(path, "autoid", "limited").Exit, 0, "back to limited");
            Check(!ReadJson(path).TryGetProperty("AutoIdMode", out _), "the default leaves the key out");
            Check(ReadJson(path).TryGetProperty("EnableDcompOverlay", out _), "launcher key still there");

            File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", "\"AutoIdMode\": \"bogus\", \"LoggingLevel\""));
            (exit, output) = RunChild(path, "dump");
            Check(output.Contains("AutoIdMode=Limited"), "an unknown value reads as the default: " + output);
        }

        private static void SaveWithoutFileWritesOwnedKeys()
        {
            string dir = NewDir("nofile");
            string path = Path.Combine(dir, "engine.json");
            var (exit, output) = RunChild(path, "hook-off", "CheckTooltip");
            Eq(exit, 0, "child exit code (" + output.Trim() + ")");
            Check(File.Exists(path), "engine.json created");
            JsonElement after = ReadJson(path);
            Eq(after.GetProperty("DisabledUiHooks")[0].GetString(), "CheckTooltip", "the change saved");
            Check(after.EnumerateObject().All(p => EngineSettings.OwnedKeys.Contains(p.Name)), "only engine keys in a new file");
            NoTempFilesLeft(dir);
        }

        private static void SaveLeavesMalformedFileAlone()
        {
            foreach ((string name, string content) in new[]
            {
                ("truncated", "{ \"PluginPaths\": [ \"C:\\\\Games\\\\a.dll\" ], \"EnableDcompOverlay\": tr"),
                ("not-json", "this is not json"),
                ("array-root", "[ 1, 2, 3 ]"),
            })
            {
                string dir = NewDir("bad-" + name);
                string path = Path.Combine(dir, "engine.json");
                File.WriteAllText(path, content);
                byte[] before = File.ReadAllBytes(path);

                var (exit, output) = RunChild(path, "hook-off", "StartTooltip");
                Eq(exit, 0, $"{name}: no crash ({output.Trim()})");
                Check(output.Contains("[WRN] EngineSettings: not saving"), $"{name}: says why it didn't save");
                Check(File.ReadAllBytes(path).SequenceEqual(before), $"{name}: the file is left exactly as it was");
                NoTempFilesLeft(dir);
            }

            // An empty file (an old non-atomic save cut short) holds nothing to lose: it is rewritten.
            string emptyDir = NewDir("bad-empty");
            string emptyPath = Path.Combine(emptyDir, "engine.json");
            File.WriteAllText(emptyPath, "");
            Eq(RunChild(emptyPath, "hook-off", "StartTooltip").Exit, 0, "empty: no crash");
            Eq(ReadJson(emptyPath).GetProperty("DisabledUiHooks")[0].GetString(), "StartTooltip", "empty: rewritten with the change");
        }

        // engine.json "MaxHotReloads" (the loader's hot-reload cap): default 20, a hand-set value
        // (including -1 = no cap) is read and survives the engine's own saves, the default is
        // never written, and a value that isn't a whole number is ignored.
        private static void MaxHotReloadsReadAndKept()
        {
            string dir = NewDir("maxreloads");
            string path = Path.Combine(dir, "engine.json");

            File.WriteAllText(path, LauncherFile);
            var (exit, output) = RunChild(path, "dump");
            Eq(exit, 0, "dump (missing)");
            Eq(DumpValue(output, "MaxHotReloads"), "20", "missing: the default");
            Eq(RunChild(path, "hook-off", "StartTooltip").Exit, 0, "save with the default");
            Check(!ReadJson(path).TryGetProperty("MaxHotReloads", out _), "the default isn't written to the file");

            foreach ((string json, string expected) in new[] { ("5", "5"), ("-1", "-1"), ("0", "0") })
            {
                File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", $"\"MaxHotReloads\": {json}, \"LoggingLevel\""));
                (exit, output) = RunChild(path, "dump");
                Eq(exit, 0, $"{json}: dump");
                Eq(DumpValue(output, "MaxHotReloads"), expected, $"{json}: read back");
                Eq(RunChild(path, "hook-off", "CheckTooltip").Exit, 0, $"{json}: save");
                Eq(ReadJson(path).GetProperty("MaxHotReloads").GetRawText(), json, $"{json}: kept by the engine's save");
                Eq(DumpValue(RunChild(path, "dump").Out, "MaxHotReloads"), expected, $"{json}: still the same after the save");
            }

            foreach (string bad in new[] { "\"lots\"", "2.5", "true", "null" })
            {
                File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", $"\"MaxHotReloads\": {bad}, \"LoggingLevel\""));
                (exit, output) = RunChild(path, "dump");
                Eq(exit, 0, $"{bad}: dump");
                Eq(DumpValue(output, "MaxHotReloads"), "20", $"{bad}: ignored, the default");
            }
        }

        // engine.json "CloseOnServerDisconnect" (close the client on AC's Disconnected screen):
        // default on and not written while on; the Settings checkbox turning it off writes false,
        // which a later start reads back; turning it on again drops it from the file; a value
        // that isn't true/false is ignored.
        private static void CloseOnServerDisconnectDefaultOnAndSaved()
        {
            string dir = NewDir("dcclose");
            string path = Path.Combine(dir, "engine.json");

            File.WriteAllText(path, LauncherFile);
            Eq(DumpValue(RunChild(path, "dump").Out, "CloseOnServerDisconnect"), "True", "missing: on");
            Eq(RunChild(path, "hook-off", "StartTooltip").Exit, 0, "save with the default");
            Check(!ReadJson(path).TryGetProperty("CloseOnServerDisconnect", out _), "the default isn't written to the file");

            var (exit, output) = RunChild(path, "dcclose-off");
            Eq(exit, 0, "turn off (" + output.Trim() + ")");
            Eq(ReadJson(path).GetProperty("CloseOnServerDisconnect").GetRawText(), "false", "off is saved");
            Check(ReadJson(path).TryGetProperty("LauncherWindow", out _), "launcher keys kept");
            Eq(DumpValue(RunChild(path, "dump").Out, "CloseOnServerDisconnect"), "False", "off read back at the next start");
            Eq(RunChild(path, "hook-off", "CheckTooltip").Exit, 0, "another save");
            Eq(ReadJson(path).GetProperty("CloseOnServerDisconnect").GetRawText(), "false", "off survives other saves");

            Eq(RunChild(path, "dcclose-on").Exit, 0, "turn on");
            Check(!ReadJson(path).TryGetProperty("CloseOnServerDisconnect", out _), "on again: dropped from the file");
            Eq(DumpValue(RunChild(path, "dump").Out, "CloseOnServerDisconnect"), "True", "on read back");

            foreach (string bad in new[] { "\"no\"", "0", "null" })
            {
                File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", $"\"CloseOnServerDisconnect\": {bad}, \"LoggingLevel\""));
                Eq(DumpValue(RunChild(path, "dump").Out, "CloseOnServerDisconnect"), "True", $"{bad}: ignored, on");
            }
        }

        // engine.json TransitionGate (2026-10-18): default on, only a hand-set false is written, other saves keep
        // it, a value that is not a boolean is ignored.
        private static void TransitionGateDefaultOnAndSaved()
        {
            string dir = NewDir("tgate");
            string path = Path.Combine(dir, "engine.json");

            File.WriteAllText(path, LauncherFile);
            Eq(DumpValue(RunChild(path, "dump").Out, "TransitionGate"), "True", "missing: on");
            Eq(RunChild(path, "hook-off", "StartTooltip").Exit, 0, "save with the default");
            Check(!ReadJson(path).TryGetProperty("TransitionGate", out _), "the default isn't written to the file");

            var (exit, output) = RunChild(path, "tgate-off");
            Eq(exit, 0, "turn off (" + output.Trim() + ")");
            Eq(ReadJson(path).GetProperty("TransitionGate").GetRawText(), "false", "off is saved");
            Check(ReadJson(path).TryGetProperty("LauncherWindow", out _), "launcher keys kept");
            Eq(DumpValue(RunChild(path, "dump").Out, "TransitionGate"), "False", "off read back at the next start");
            Eq(RunChild(path, "hook-off", "CheckTooltip").Exit, 0, "another save");
            Eq(ReadJson(path).GetProperty("TransitionGate").GetRawText(), "false", "off survives other saves");

            Eq(RunChild(path, "tgate-on").Exit, 0, "turn on");
            Check(!ReadJson(path).TryGetProperty("TransitionGate", out _), "on again: dropped from the file");

            foreach (string bad in new[] { "\"no\"", "0", "null" })
            {
                File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", $"\"TransitionGate\": {bad}, \"LoggingLevel\""));
                Eq(DumpValue(RunChild(path, "dump").Out, "TransitionGate"), "True", $"{bad}: ignored, on");
            }
        }

        // engine.json WebPanel (2026-11-07, the v94 web panel kill switch): default on, only a hand-set false is
        // written, other saves keep it, a value that is not a boolean is ignored.
        private static void WebPanelDefaultOnAndSaved()
        {
            string dir = NewDir("webpanel");
            string path = Path.Combine(dir, "engine.json");

            File.WriteAllText(path, LauncherFile);
            Eq(DumpValue(RunChild(path, "dump").Out, "WebPanel"), "True", "missing: on");
            Eq(RunChild(path, "hook-off", "StartTooltip").Exit, 0, "save with the default");
            Check(!ReadJson(path).TryGetProperty("WebPanel", out _), "the default isn't written to the file");

            var (exit, output) = RunChild(path, "webpanel-off");
            Eq(exit, 0, "turn off (" + output.Trim() + ")");
            Eq(ReadJson(path).GetProperty("WebPanel").GetRawText(), "false", "off is saved");
            Check(ReadJson(path).TryGetProperty("LauncherWindow", out _), "launcher keys kept");
            Eq(DumpValue(RunChild(path, "dump").Out, "WebPanel"), "False", "off read back at the next start");
            Eq(RunChild(path, "hook-off", "CheckTooltip").Exit, 0, "another save");
            Eq(ReadJson(path).GetProperty("WebPanel").GetRawText(), "false", "off survives other saves");

            Eq(RunChild(path, "webpanel-on").Exit, 0, "turn on");
            Check(!ReadJson(path).TryGetProperty("WebPanel", out _), "on again: dropped from the file");

            foreach (string bad in new[] { "\"no\"", "0", "null" })
            {
                File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", $"\"WebPanel\": {bad}, \"LoggingLevel\""));
                Eq(DumpValue(RunChild(path, "dump").Out, "WebPanel"), "True", $"{bad}: ignored, on");
            }
        }

        // Settings > Display (2026-10-18): BorderlessWindowed off and RememberAcWindowPosition off by default,
        // RememberWindowLayout on (panels have always been remembered). Only the non-default is written;
        // other saves keep it; a value that is not a boolean is ignored.
        private static void DisplaySettingsDefaultsAndSaved()
        {
            string dir = NewDir("display");
            string path = Path.Combine(dir, "engine.json");
            File.WriteAllText(path, LauncherFile);

            string dump = RunChild(path, "dump").Out;
            Eq(DumpValue(dump, "BorderlessWindowed"), "False", "borderless defaults off");
            Eq(DumpValue(dump, "RememberWindowLayout"), "True", "panel remembering defaults on (unchanged behaviour)");
            Eq(DumpValue(dump, "RememberAcWindowPosition"), "False", "game window position is opt-in");

            Eq(RunChild(path, "hook-off", "StartTooltip").Exit, 0, "save with the defaults");
            foreach (string key in new[] { "BorderlessWindowed", "RememberWindowLayout", "RememberAcWindowPosition" })
                Check(!ReadJson(path).TryGetProperty(key, out _), key + ": the default isn't written to the file");

            (string cmd, string key, string raw, string value)[] cases =
            {
                ("borderless-on", "BorderlessWindowed", "true", "True"),
                ("layout-off", "RememberWindowLayout", "false", "False"),
                ("acpos-on", "RememberAcWindowPosition", "true", "True"),
            };
            foreach (var (cmd, key, raw, value) in cases)
            {
                var (exit, output) = RunChild(path, cmd);
                Eq(exit, 0, cmd + " (" + output.Trim() + ")");
                Eq(ReadJson(path).GetProperty(key).GetRawText(), raw, key + " is saved");
                Check(ReadJson(path).TryGetProperty("LauncherWindow", out _), key + ": launcher keys kept");
                Eq(DumpValue(RunChild(path, "dump").Out, key), value, key + " read back at the next start");
            }
            Eq(RunChild(path, "hook-off", "CheckTooltip").Exit, 0, "another save");
            foreach (var (_, key, raw, _) in cases)
                Eq(ReadJson(path).GetProperty(key).GetRawText(), raw, key + " survives other saves");

            Eq(RunChild(path, "borderless-off").Exit, 0, "borderless back off");
            Eq(RunChild(path, "layout-on").Exit, 0, "layout back on");
            Eq(RunChild(path, "acpos-off").Exit, 0, "position back off");
            foreach (var (_, key, _, _) in cases)
                Check(!ReadJson(path).TryGetProperty(key, out _), key + ": back at the default, dropped from the file");

            foreach (string key in new[] { "BorderlessWindowed", "RememberWindowLayout", "RememberAcWindowPosition" })
                foreach (string bad in new[] { "\"no\"", "0", "null" })
                {
                    File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", $"\"{key}\": {bad}, \"LoggingLevel\""));
                    string d = RunChild(path, "dump").Out;
                    Eq(DumpValue(d, "BorderlessWindowed"), "False", $"{key}={bad}: borderless stays off");
                    Eq(DumpValue(d, "RememberWindowLayout"), "True", $"{key}={bad}: layout stays on");
                    Eq(DumpValue(d, "RememberAcWindowPosition"), "False", $"{key}={bad}: position stays off");
                }
        }

        // Settings > Display "Panel Layout Per Character" (UI/PanelLayout, 2026-10-30): on by default and
        // not written while on; off is saved and read back (every client then shares the default layout,
        // as before); a value that is not a boolean reads as on.
        private static void PanelLayoutPerCharacterDefaultOnAndSaved()
        {
            string dir = NewDir("charlayout");
            string path = Path.Combine(dir, "engine.json");
            File.WriteAllText(path, LauncherFile);
            Eq(DumpValue(RunChild(path, "dump").Out, "PanelLayoutPerCharacter"), "True", "on by default");
            Eq(RunChild(path, "hook-off", "StartTooltip").Exit, 0, "a save with the default");
            Check(!ReadJson(path).TryGetProperty("PanelLayoutPerCharacter", out _), "the default isn't written to the file");

            Eq(RunChild(path, "charlayout-off").Exit, 0, "switched off");
            Eq(ReadJson(path).GetProperty("PanelLayoutPerCharacter").GetRawText(), "false", "off is saved");
            Check(ReadJson(path).TryGetProperty("LauncherWindow", out _), "launcher keys kept");
            Eq(DumpValue(RunChild(path, "dump").Out, "PanelLayoutPerCharacter"), "False", "off read back at the next start");
            Eq(RunChild(path, "hook-off", "CheckTooltip").Exit, 0, "another save");
            Eq(ReadJson(path).GetProperty("PanelLayoutPerCharacter").GetRawText(), "false", "off survives other saves");
            Eq(RunChild(path, "charlayout-on").Exit, 0, "back on");
            Check(!ReadJson(path).TryGetProperty("PanelLayoutPerCharacter", out _), "back at the default: dropped from the file");

            foreach (string bad in new[] { "\"no\"", "0", "null" })
            {
                File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", $"\"PanelLayoutPerCharacter\": {bad}, \"LoggingLevel\""));
                Eq(DumpValue(RunChild(path, "dump").Out, "PanelLayoutPerCharacter"), "True", $"PanelLayoutPerCharacter={bad}: stays on");
            }
        }

        // Settings > Interface > Window Layout "Pop-outs Return to Their Last Spot" (UI/PopOutPlacement):
        // on by default and not written while on; off is saved and read back; a non-boolean reads as on.
        private static void PopOutReturnsToLastSpotDefaultOnAndSaved()
        {
            string dir = NewDir("popspot");
            string path = Path.Combine(dir, "engine.json");
            File.WriteAllText(path, LauncherFile);
            Eq(DumpValue(RunChild(path, "dump").Out, "PopOutReturnsToLastSpot"), "True", "on by default");
            Eq(RunChild(path, "hook-off", "StartTooltip").Exit, 0, "a save with the default");
            Check(!ReadJson(path).TryGetProperty("PopOutReturnsToLastSpot", out _), "the default isn't written to the file");

            Eq(RunChild(path, "popspot-off").Exit, 0, "switched off");
            Eq(ReadJson(path).GetProperty("PopOutReturnsToLastSpot").GetRawText(), "false", "off is saved");
            Check(ReadJson(path).TryGetProperty("LauncherWindow", out _), "launcher keys kept");
            Eq(DumpValue(RunChild(path, "dump").Out, "PopOutReturnsToLastSpot"), "False", "off read back at the next start");
            Eq(RunChild(path, "hook-off", "CheckTooltip").Exit, 0, "another save");
            Eq(ReadJson(path).GetProperty("PopOutReturnsToLastSpot").GetRawText(), "false", "off survives other saves");
            Eq(RunChild(path, "popspot-on").Exit, 0, "back on");
            Check(!ReadJson(path).TryGetProperty("PopOutReturnsToLastSpot", out _), "back at the default: dropped from the file");

            foreach (string bad in new[] { "\"no\"", "0", "null" })
            {
                File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", $"\"PopOutReturnsToLastSpot\": {bad}, \"LoggingLevel\""));
                Eq(DumpValue(RunChild(path, "dump").Out, "PopOutReturnsToLastSpot"), "True", $"PopOutReturnsToLastSpot={bad}: stays on");
            }
        }

        // ── AcWindowChromePolicy: borderless windowed ───────────────────────

        private const int Windowed = 0x14CF0000 | WsCaption | WsThickFrame | WsSysMenu | WsMinimizeBox | WsMaximizeBox;
        private const int Popup = unchecked((int)0x90000000);   // WS_POPUP | WS_VISIBLE: no chrome at all

        private static void BorderlessDecisions()
        {
            // Setting off, a chrome-less window, no marker: it is not ours - no change at all.
            foreach (bool fullscreenLooking in new[] { false, true })
            {
                var d = DecideBorderless(want: false, marker: 0, style: Popup, looksExclusiveFullscreen: fullscreenLooking);
                Eq(d.Action, ChromeAction.None, $"off + chrome-less + no marker (fullscreen-looking={fullscreenLooking}): no change");
            }
            // Setting off, a window with chrome, no marker: nothing either.
            Eq(DecideBorderless(false, 0, Windowed, false).Action, ChromeAction.None, "off + chrome + no marker: no change");

            // Setting off, our marker, chrome still gone: restore, even when the window fills the monitor.
            foreach (bool fullscreenLooking in new[] { false, true })
            {
                int stripped = Windowed & ~BorderChromeMask;
                var d = DecideBorderless(false, marker: Windowed, style: stripped, looksExclusiveFullscreen: fullscreenLooking);
                Eq(d.Action, ChromeAction.Restore, $"off + our marker + stripped (fullscreen-looking={fullscreenLooking}): restore");
                Eq(d.NewStyle & BorderChromeMask, Windowed & BorderChromeMask, "all the chrome bits come back");
                Eq(d.NewStyle & ~BorderChromeMask, stripped & ~BorderChromeMask, "the other style bits stay as they are now");
            }
            // Our marker, but someone already gave the chrome back (or the marker is junk): only drop it.
            Eq(DecideBorderless(false, Windowed, Windowed, false).Action, ChromeAction.ClearMarker, "off + marker + chrome back: marker dropped");
            Eq(DecideBorderless(false, Popup, Popup, false).Action, ChromeAction.ClearMarker, "off + marker without a caption: dropped, not restored");

            // Setting on: strip once and set the marker.
            var strip = DecideBorderless(true, 0, Windowed, false);
            Eq(strip.Action, ChromeAction.Strip, "on + chrome + no marker: strip");
            Eq(strip.NewStyle & BorderChromeMask, 0, "the chrome bits are gone");
            Eq(strip.NewMarker, Windowed, "the marker holds the style from before");
            Check(strip.NewMarker != 0, "the marker is never 0 (0 means 'not ours')");
            // ...and the next tick, with the marker and no chrome: nothing more to do.
            Eq(DecideBorderless(true, strip.NewMarker, strip.NewStyle, false).Action, ChromeAction.None, "on + marker + stripped: nothing more");
            // Chrome that is not ours and not there (external tool, fullscreen): leave it, no marker.
            Eq(DecideBorderless(true, 0, Popup, false).Action, ChromeAction.None, "on + already chrome-less, no marker: leave it");
            Eq(DecideBorderless(true, 0, Popup, true).Action, ChromeAction.None, "on + exclusive fullscreen, no marker: leave it");
            // The game put the chrome back after we stripped: strip again.
            Eq(DecideBorderless(true, Windowed, Windowed, false).Action, ChromeAction.Strip, "on + marker + chrome came back: strip again");
            // Flagged as fullscreen-looking without our marker: left alone.
            Eq(DecideBorderless(true, 0, Windowed, true).Action, ChromeAction.None, "on + no marker + flagged fullscreen: left alone");
        }

        // ── AcWindowChromePolicy: window position ───────────────────────────

        private static void PlacementDecisions()
        {
            var main = new Rect(0, 0, 1920, 1080);
            var second = new Rect(1920, 0, 3840, 1080);
            var one = new[] { main };
            var two = new[] { main, second };

            Eq(EvaluatePlacement(true, false, new Rect(100, 100, 1100, 800), one), PlacementVerdict.Ok, "on-screen rect is fine");
            Eq(EvaluatePlacement(false, false, new Rect(100, 100, 1100, 800), one), PlacementVerdict.OptedOut, "opted out: never");
            Eq(EvaluatePlacement(true, true, new Rect(100, 100, 1100, 800), one), PlacementVerdict.ExclusiveFullscreen, "exclusive fullscreen: skipped");

            // Off-screen: a monitor that is gone, or a title bar above the top edge.
            Eq(EvaluatePlacement(true, false, new Rect(2000, 100, 3000, 800), one), PlacementVerdict.OffScreen, "saved on the second monitor, which is gone: ignored");
            Eq(EvaluatePlacement(true, false, new Rect(2000, 100, 3000, 800), two), PlacementVerdict.Ok, "...but fine while that monitor exists");
            Eq(EvaluatePlacement(true, false, new Rect(-5000, -5000, -4000, -4300), two), PlacementVerdict.OffScreen, "far off every monitor: ignored");
            Eq(EvaluatePlacement(true, false, new Rect(100, -900, 1100, 200), one), PlacementVerdict.OffScreen, "title bar above the screen: ignored");
            Eq(EvaluatePlacement(true, false, new Rect(-32000, -32000, -31840, -31972), two), PlacementVerdict.TooSmall, "a minimised window's rect is refused");

            // Sanity limits.
            Eq(EvaluatePlacement(true, false, new Rect(0, 0, MinWidth - 1, 600), one), PlacementVerdict.TooSmall, "narrower than the minimum");
            Eq(EvaluatePlacement(true, false, new Rect(0, 0, 800, MinHeight - 1), one), PlacementVerdict.TooSmall, "shorter than the minimum");
            Eq(EvaluatePlacement(true, false, new Rect(0, 0, MinWidth, MinHeight), one), PlacementVerdict.Ok, "exactly the minimum is fine");
            Eq(EvaluatePlacement(true, false, new Rect(0, 0, MaxExtent + 1, 600), one), PlacementVerdict.TooLarge, "absurdly wide");
        }

        // ── AcWindowChromePolicy: restore and save (2026-11-15, R-20261115-160655-1201) ──
        // The report: "restored AC window to (296,51) 806x635" in a 2560x1600 game; the saved rect was
        // AC's logout / character-select window, and the restore put its size back.

        private static readonly Rect[] Screen2560 = { new Rect(0, 0, 2560, 1560) };   // work area: 2560x1600 minus a 40 px taskbar
        private static readonly Rect LogoutRect = new(296, 51, 296 + 806, 51 + 635);   // the report's saved rect (800x600 client)
        private static readonly Rect InGame = new(10, 10, 10 + 1936, 10 + 1119);       // a 1920x1080 game window

        private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

        private static void PlacementRestoreIsPositionOnly()
        {
            // The report's profile: a position saved for the small window never lands on the full-size one,
            // and no decision carries a size at all (the window is moved with SWP_NOSIZE).
            for (int t = 0; t <= 120; t += 2)
            {
                var d = DecideRestore(LogoutRect, false, false, InGame, S(t), S(t), Screen2560);
                Check(d.Action != AcWindowPlacementRule.RestoreAction.Move, $"report profile at {t} s: never moved");
                if (t <= 60) Eq(d.Action, AcWindowPlacementRule.RestoreAction.Wait, $"report profile at {t} s: waits for AC to reach the saved size");
                else Eq(d.Action, AcWindowPlacementRule.RestoreAction.Skip, $"report profile at {t} s: gives up, window left where AC put it");
            }
            var skip = DecideRestore(LogoutRect, false, false, InGame, S(61), S(61), Screen2560);
            Check(skip.Why.Contains("806x635"), "the skip says which size the position was saved for: " + skip.Why);

            // A position saved for this size: moved there once AC's size held for the settle time.
            var home = new Rect(100, 80, 100 + 1936, 80 + 1119);
            Eq(DecideRestore(home, false, false, InGame, S(2), S(2), Screen2560).Action, AcWindowPlacementRule.RestoreAction.Wait, "size held 2 s: still settling");
            var move = DecideRestore(home, false, false, InGame, S(4), S(4), Screen2560);
            Eq(move.Action, AcWindowPlacementRule.RestoreAction.Move, "size held 4 s at the saved size: moved");
            Eq((move.X, move.Y, move.Clamped), (100, 80, false), "to the saved spot");
            // Borders toggled since the save (a few px either way): still the same window.
            var framed = new Rect(10, 10, 10 + 1920, 10 + 1080);
            Eq(DecideRestore(home, false, false, framed, S(4), S(4), Screen2560).Action, AcWindowPlacementRule.RestoreAction.Move, "borderless on/off since the save: still moved");

            // A saved spot half off the screen is pulled onto it at the window's real size.
            var off = new Rect(2000, 900, 2000 + 1936, 900 + 1119);
            var pulled = DecideRestore(off, false, false, InGame, S(4), S(4), Screen2560);
            Eq(pulled.Action, AcWindowPlacementRule.RestoreAction.Move, "half off the screen: moved");
            Eq((pulled.X, pulled.Y, pulled.Clamped), (2560 - 1936 + AcWindowPlacementRule.EdgeSlack, 1560 - 1119 + AcWindowPlacementRule.EdgeSlack, true), "pulled onto the work area");
            // A monitor that is gone: onto the one that is left.
            var gone = new Rect(-2000, 100, -2000 + 1936, 100 + 1119);
            var back = DecideRestore(gone, false, false, InGame, S(4), S(4), Screen2560);
            Eq((back.Action, back.X), (AcWindowPlacementRule.RestoreAction.Move, -AcWindowPlacementRule.EdgeSlack), "saved on a monitor that is gone: onto this one");

            // Never touched: nothing saved, minimised / maximised, exclusive fullscreen.
            Eq(DecideRestore(null, false, false, InGame, S(10), S(10), Screen2560).Action, AcWindowPlacementRule.RestoreAction.Skip, "nothing saved: nothing done");
            Eq(DecideRestore(home, true, false, InGame, S(10), S(10), Screen2560).Action, AcWindowPlacementRule.RestoreAction.Skip, "minimised or maximised: left alone");
            Eq(DecideRestore(home, false, true, InGame, S(10), S(10), Screen2560).Action, AcWindowPlacementRule.RestoreAction.Skip, "exclusive fullscreen: left alone");
            // AC's startup parking spot: wait for the real window, then give up.
            var parked = new Rect(-32000, -32000, -32000 + 160, -32000 + 28);
            Eq(DecideRestore(home, false, false, parked, S(10), S(10), Screen2560).Action, AcWindowPlacementRule.RestoreAction.Wait, "parked off-screen: waits");
            Eq(DecideRestore(home, false, false, parked, S(70), S(70), Screen2560).Action, AcWindowPlacementRule.RestoreAction.Skip, "never shown in 60 s: gives up");
        }

        /// <summary>Feeds one rect for <paramref name="seconds"/> at 2 s ticks; true if any tick saved.</summary>
        private static bool Hold(bool inWorld, Rect rect, Rect? reference, ref AcWindowPlacementRule.Pending? pending,
            ref DateTime now, int seconds, out AcWindowPlacementRule.SaveAction last)
        {
            bool saved = false;
            last = AcWindowPlacementRule.SaveAction.None;
            for (int t = 0; t < seconds; t += 2, now = now.AddSeconds(2))
            {
                last = DecideSave(inWorld, true, false, rect, reference, ref pending, now).Action;
                if (last == AcWindowPlacementRule.SaveAction.Save) { saved = true; break; }
            }
            return saved;
        }

        private static void PlacementSaveNeedsAStableInWorldRect()
        {
            var t0 = new DateTime(2026, 11, 15, 10, 3, 18, DateTimeKind.Utc);
            AcWindowPlacementRule.Pending? pending = null;

            // Self-heal: the report's profile holds the logout rect; the real window is saved 30 s later.
            DateTime now = t0;
            Eq(DecideSave(true, true, false, InGame, LogoutRect, ref pending, now).Action, AcWindowPlacementRule.SaveAction.Waiting, "report profile, first look: waiting");
            Eq(DecideSave(true, true, false, InGame, LogoutRect, ref pending, now.AddSeconds(29)).Action, AcWindowPlacementRule.SaveAction.Waiting, "29 s: still waiting");
            Eq(DecideSave(true, true, false, InGame, LogoutRect, ref pending, now.AddSeconds(30)).Action, AcWindowPlacementRule.SaveAction.Save, "30 s: the real window replaces the logout rect");
            Check(pending == null, "nothing pending after a save");

            // The report's cause: a logout to character select used to save AC's 800x600 window. Out of the
            // world it never is, for any time, and nothing is left pending.
            now = t0;
            Check(!Hold(false, LogoutRect, InGame, ref pending, ref now, 300, out _), "character select for 5 min: never saved");
            Check(pending == null, "character select: nothing pending");
            // ...and while the mode is not known yet (counted as the world), the login-shrink guard holds.
            Check(!Hold(true, LogoutRect, InGame, ref pending, ref now, 300, out var shrink), "the logout window in an unknown mode: never saved");
            Eq(shrink, AcWindowPlacementRule.SaveAction.LoginShrink, "...refused as the login shrink");

            // Time at character select never counts toward the 30 s: a rect pending at logout starts over.
            pending = null;
            now = t0;
            var moved = new Rect(400, 200, 400 + 1936, 400 + 1119);
            Check(!Hold(true, moved, InGame, ref pending, ref now, 20, out _), "moved, 20 s in the world: not yet");
            Check(!Hold(false, moved, InGame, ref pending, ref now, 60, out _), "then a minute at character select: not saved");
            Check(!Hold(true, moved, InGame, ref pending, ref now, 28, out _), "back in the world at the same rect: the 30 s start again");
            Eq(DecideSave(true, true, false, moved, InGame, ref pending, now.AddSeconds(2)).Action, AcWindowPlacementRule.SaveAction.Save, "...and it is saved after 30 s in the world");

            // A shrink just before the client closes (the launcher's report: 1008x786, 6 s before the exit,
            // just over half the area so the guard lets it through) never lasts the 30 s.
            pending = null;
            now = t0;
            var closing = new Rect(296, 76, 296 + 1008, 76 + 786);
            var game1608 = new Rect(0, 0, 1608, 936);
            Check(!Hold(true, closing, game1608, ref pending, ref now, 6, out var closingLast), "a rect that lasts 6 s: never saved");
            Eq(closingLast, AcWindowPlacementRule.SaveAction.Waiting, "...it was only waiting (not the login shrink)");

            // Minimised, maximised or fullscreen: nothing saved, nothing pending.
            pending = null;
            Eq(DecideSave(true, false, false, moved, InGame, ref pending, t0).Action, AcWindowPlacementRule.SaveAction.None, "not saveable: nothing");
            Check(pending == null, "not saveable: nothing pending");
            // Back where it was: nothing to save.
            Eq(DecideSave(true, true, false, InGame, InGame, ref pending, t0).Action, AcWindowPlacementRule.SaveAction.None, "the saved rect itself: nothing");

            // Save Layout Now: no 30 s wait, but never at character select and never the login shrink.
            pending = null;
            Eq(DecideSave(true, true, true, moved, InGame, ref pending, t0).Action, AcWindowPlacementRule.SaveAction.Save, "Save Layout Now in the world: saved at once");
            Eq(DecideSave(true, true, true, moved, null, ref pending, t0).Action, AcWindowPlacementRule.SaveAction.Save, "Save Layout Now with nothing saved yet: saved");
            Eq(DecideSave(false, true, true, LogoutRect, InGame, ref pending, t0).Action, AcWindowPlacementRule.SaveAction.None, "Save Layout Now at character select: nothing");
            Eq(DecideSave(true, true, true, LogoutRect, InGame, ref pending, t0).Action, AcWindowPlacementRule.SaveAction.LoginShrink, "Save Layout Now on the login-size window: refused");
        }

        // Source guard: no SetWindowPos on the AC window takes its size from a saved rect
        // (R-20261115-160655-1201, and 2026-11-21: a saved 1940x1100 stretched a 1600x900 picture).
        // A call either keeps AC's size (SwpNosize), sizes the window for AC's resolution (the restore
        // plan's d.Width x d.Height, from the back buffer), or keeps the client area across a borderless
        // style change (outerW x outerH, from the client rect).
        private static void AcWindowChromeNeverResizes()
        {
            string source = File.ReadAllText(FindUp(Path.Combine("src", "RynthCore.Engine", "UI", "AcWindowChrome.cs")));
            var calls = Regex.Matches(source, @"^\s*(?:=>\s*)?SetWindowPos\(hwnd,[^;]*;", RegexOptions.Multiline | RegexOptions.Singleline);
            Check(calls.Count >= 4, $"found the SetWindowPos calls ({calls.Count})");
            int sized = 0;
            foreach (Match m in calls)
            {
                string call = Regex.Replace(m.Value.Trim(), @"\s+", " ");
                bool keepsSize = call.Contains("SwpNosize");
                bool forResolution = call.Contains("d.Width, d.Height");
                bool keepsClient = call.Contains("outerW, outerH");
                bool fillsMonitor = call.Contains("fill.Width, fill.Height");   // borderless full screen (2026-11-26)
                if (!keepsSize) sized++;
                Check(keepsSize || forResolution || keepsClient || fillsMonitor, "SetWindowPos keeps AC's size or sizes it for AC's resolution: " + call);
                Check(!Regex.IsMatch(call, @"\b(saved|sv|from|_saved|_reference|rf)\b"), "SetWindowPos never uses a saved rect: " + call);
            }
            Eq(sized, 4, "four calls size the window (the restore for AC's resolution, the display change's, the borderless style change, borderless full screen)");
            // The full screen rect is the monitor's, from BorderlessFill: never a saved rect.
            Check(Regex.IsMatch(source, @"BorderlessFill(Needed)?\(outer, client, DrawSize\(\), monitor\)"), "the full screen rect comes from the monitor");
            // The restore plan's size is AC's resolution plus the frame, never the saved size.
            string policy = File.ReadAllText(FindUp(Path.Combine("src", "RynthCore.Engine", "UI", "AcWindowChromePolicy.cs")));
            Check(policy.Contains("OuterForDrawSize(d, current, client)"), "the resize target comes from the back buffer's size");
        }

        // ── 2026-11-21: the window's size is AC's resolution ────────────────
        // AC drew at 1600x900 (outer 1606x929 at 96 DPI); the saved rect was 1940x1100 (client 1934x1071).

        private static readonly Size Draw1600 = new(1600, 900);
        private static readonly Rect At1600 = new(200, 100, 200 + 1606, 100 + 929);        // AC's own window for 1600x900
        private static readonly Size Client1600 = new(1600, 900);
        private static readonly Rect Saved1940 = new(150, 60, 150 + 1940, 60 + 1100);      // the saved, stretched rect
        private static readonly Rect Stretched1940 = new(150, 60, 150 + 1940, 60 + 1100);
        private static readonly Size Client1934 = new(1934, 1071);

        private static void PlacementSizeIsAcsResolution()
        {
            // The live case: AC came up at its own size; the saved size is ignored, the position applies.
            var d = DecideRestore(Saved1940, false, false, At1600, Client1600, Draw1600, S(4), S(4), Screen2560);
            Eq(d.Action, AcWindowPlacementRule.RestoreAction.Move, "saved 1940x1100, window at AC's 1600x900: moved");
            Eq((d.X, d.Y, d.Resize), (150, 60, false), "to the saved spot, AC's size kept");
            Eq(d.SavedSizeIgnored, "saved size 1940x1100 ignored: AC draws at 1600x900", "one plain line for the ignored size");

            // A window that is stretched at the restore (an old build put the saved size back first): once it
            // held for MismatchHold it is sized back to the resolution plus its frame (6x29 here).
            Eq(DecideRestore(Saved1940, false, false, Stretched1940, Client1934, Draw1600, S(4), S(4), Screen2560).Action,
                AcWindowPlacementRule.RestoreAction.Wait, "stretched, held 4 s: AC may still be resizing it");
            var fix = DecideRestore(Saved1940, false, false, Stretched1940, Client1934, Draw1600, S(10), S(10), Screen2560);
            Eq((fix.Action, fix.Resize, fix.Width, fix.Height), (AcWindowPlacementRule.RestoreAction.Move, true, 1606, 929),
                "stretched for 10 s: moved and sized for AC's 1600x900");
            Eq(fix.SavedSizeIgnored, "saved size 1940x1100 ignored: AC draws at 1600x900", "...and the saved size is said to be ignored");
            var late = DecideRestore(Saved1940, false, false, Stretched1940, Client1934, Draw1600, S(2), S(61), Screen2560);
            Eq((late.Action, late.Resize), (AcWindowPlacementRule.RestoreAction.Move, true), "past the watch: no more waiting");

            // Never a saved size: no plan ever carries one.
            foreach (var (cur, client) in new[] { (At1600, Client1600), (Stretched1940, Client1934) })
                for (int t = 0; t <= 90; t += 2)
                {
                    var p = DecideRestore(Saved1940, false, false, cur, client, Draw1600, S(t), S(t), Screen2560);
                    Check(!(p.Resize && (p.Width, p.Height) == (1940, 1100)), $"{cur.Width}x{cur.Height} at {t} s: the saved size is never applied");
                    if (p.Resize) Eq((p.Width - 6, p.Height - 29), (1600, 900), $"{cur.Width}x{cur.Height} at {t} s: a resize is AC's resolution plus the frame");
                }

            // Borderless (no frame: outer = client): the target is the resolution itself.
            var borderless = new Rect(0, 0, 1934, 1071);
            var b = DecideRestore(new Rect(0, 0, 1600, 900), false, false, borderless, new Size(1934, 1071), Draw1600, S(12), S(12), Screen2560);
            Eq((b.Action, b.Resize, b.Width, b.Height), (AcWindowPlacementRule.RestoreAction.Move, true, 1600, 900), "borderless and stretched: sized to 1600x900 exactly");
            Eq(b.SavedSizeIgnored, null, "borderless, saved at the resolution: nothing ignored");
            Eq(OuterForDrawSize(Draw1600, new Rect(0, 0, 1600, 900), new Size(1600, 900)), new Size(1600, 900), "no frame: outer = client");
            Eq(OuterForDrawSize(Draw1600, Stretched1940, Client1934), new Size(1606, 929), "the frame is kept: 1600x900 + 6x29");

            // A resolution the player picked in AC: the window follows it, not the saved size.
            var at1920 = new Rect(100, 50, 100 + 1926, 50 + 1109);
            var r1920 = DecideRestore(At1600, false, false, at1920, new Size(1920, 1080), new Size(1920, 1080), S(4), S(4), Screen2560);
            Eq((r1920.Action, r1920.Resize, r1920.X, r1920.Y), (AcWindowPlacementRule.RestoreAction.Move, false, 200, 100), "AC at 1920x1080: moved, its size kept");
            Eq(r1920.SavedSizeIgnored, "saved size 1606x929 ignored: AC draws at 1920x1080", "...the 1600x900 save is the ignored size");
            var at2560 = new Rect(0, 0, 2566, 1469);
            var r2560 = DecideRestore(At1600, false, false, at2560, new Size(2560, 1440), new Size(2560, 1440), S(4), S(4), Screen2560);
            Eq(r2560.Action, AcWindowPlacementRule.RestoreAction.Wait, "AC at 2560x1440, position saved for a much smaller window: waits as before");
            var r2560late = DecideRestore(At1600, false, false, at2560, new Size(2560, 1440), new Size(2560, 1440), S(61), S(61), Screen2560);
            Eq((r2560late.Action, r2560late.Resize), (AcWindowPlacementRule.RestoreAction.Skip, false), "...then leaves it where AC put it, at AC's size");

            // The guards still hold with the resolution known.
            Eq(DecideRestore(Saved1940, true, false, Stretched1940, Client1934, Draw1600, S(30), S(30), Screen2560),
                RestorePlan.From(DecideRestore(Saved1940, true, false, Stretched1940, S(30), S(30), Screen2560)), "minimised / maximised: the old decision, no resize");
            Eq(DecideRestore(Saved1940, false, true, Stretched1940, Client1934, Draw1600, S(30), S(30), Screen2560).Resize, false, "exclusive fullscreen: no resize");
            // Nothing saved (2026-11-28): no position to put back, but the window is still fitted (DecideFit).
            Eq(DecideRestore(null, false, false, Stretched1940, Client1934, Draw1600, S(30), S(30), Screen2560),
                DecideFit(false, false, Stretched1940, Client1934, Draw1600, S(30), S(30), Screen2560), "nothing saved: the fit decides");
            var parked = new Rect(-32000, -32000, -32000 + 160, -32000 + 28);
            Eq(DecideRestore(Saved1940, false, false, parked, new Size(0, 0), Draw1600, S(10), S(10), Screen2560).Action, AcWindowPlacementRule.RestoreAction.Wait, "parked: waits");
            var offscreen = new Rect(2400, 1500, 2400 + 1940, 1500 + 1100);
            var pulled = DecideRestore(offscreen, false, false, At1600, Client1600, Draw1600, S(4), S(4), Screen2560);
            Eq((pulled.Action, pulled.Clamped, pulled.X, pulled.Y), (AcWindowPlacementRule.RestoreAction.Move, true, 2560 - 1606 + AcWindowPlacementRule.EdgeSlack, 1560 - 929 + AcWindowPlacementRule.EdgeSlack),
                "off-screen spot: pulled onto the work area at AC's size, not the saved one");

            // Resolution not known yet: exactly the position-only restore.
            Eq(DecideRestore(Saved1940, false, false, Stretched1940, Client1934, null, S(4), S(4), Screen2560),
                RestorePlan.From(DecideRestore(Saved1940, false, false, Stretched1940, S(4), S(4), Screen2560)), "no back buffer yet: position only");
            Eq(DecideRestore(Saved1940, false, false, Stretched1940, Client1934, new Size(0, 0), S(4), S(4), Screen2560).Resize, false, "an unusable back-buffer size: no resize");

            // The save: a stretched window is never saved; AC's own size is.
            Eq(SaveRefusedForSize(Client1934, Draw1600), "its client area 1934x1071 is not AC's resolution 1600x900", "stretched: refused");
            Eq(SaveRefusedForSize(Client1600, Draw1600), null, "at the resolution: no objection");
            Eq(SaveRefusedForSize(Client1934, null), null, "resolution unknown: no objection (position-only rules)");
            Eq(SaveRefusedForSize(new Size(1600, 899), Draw1600), "its client area 1600x899 is not AC's resolution 1600x900", "one pixel off is still stretched");
        }

        // ── 2026-11-28: a window with nothing saved is fitted too ────────────
        // The live case: a new character on a 150% display, with a launcher from before the 2026-11-21 rule
        // that put a saved size back in its own (physical) pixels: AC drew at 1920x1080 but the window's
        // client area was 1278x710 in AC's pixels, at (564,5), its right edge past the screen.

        private static readonly Size Draw1920 = new(1920, 1080);
        private static readonly Rect Shrunk1284 = new(564, 5, 564 + 1284, 5 + 739);
        private static readonly Size Client1278 = new(1278, 710);

        private static void PlacementFitWithNothingSaved()
        {
            // Not at the resolution: waits out the same clocks as the restore, then is sized to it.
            Eq(DecideFit(false, false, Shrunk1284, Client1278, Draw1920, S(2), S(2), Screen2560).Action,
                AcWindowPlacementRule.RestoreAction.Wait, "size held 2 s: still settling");
            Eq(DecideFit(false, false, Shrunk1284, Client1278, Draw1920, S(4), S(4), Screen2560).Action,
                AcWindowPlacementRule.RestoreAction.Wait, "not at the resolution for 4 s: AC may still be resizing it");
            var fit = DecideFit(false, false, Shrunk1284, Client1278, Draw1920, S(10), S(10), Screen2560);
            Eq((fit.Action, fit.Resize, fit.Width, fit.Height), (AcWindowPlacementRule.RestoreAction.Move, true, 1926, 1109),
                "held 10 s: sized for AC's 1920x1080 plus its 6x29 frame");
            Eq((fit.X, fit.Y, fit.Clamped), (564, 5, false), "at its own position (it fits there)");
            Eq(fit.SavedSizeIgnored, null, "nothing saved: no saved size to ignore");
            var late = DecideFit(false, false, Shrunk1284, Client1278, Draw1920, S(2), S(61), Screen2560);
            Eq((late.Action, late.Resize), (AcWindowPlacementRule.RestoreAction.Move, true), "past the watch: no more waiting");

            // Growing the window past the screen's edge pulls it back on, at the new size.
            var nearEdge = new Rect(1500, 600, 1500 + 1284, 600 + 739);
            var pulled = DecideFit(false, false, nearEdge, Client1278, Draw1920, S(10), S(10), Screen2560);
            Eq((pulled.Action, pulled.Resize, pulled.Clamped), (AcWindowPlacementRule.RestoreAction.Move, true, true), "near the edge: fitted and pulled on");
            Eq((pulled.X, pulled.Y), (2560 - 1926 + AcWindowPlacementRule.EdgeSlack, 1560 - 1109 + AcWindowPlacementRule.EdgeSlack),
                "the fitted window ends on the work area");

            // A stretched window (bigger than the resolution) is sized down the same way.
            var down = DecideFit(false, false, Stretched1940, Client1934, Draw1600, S(10), S(10), Screen2560);
            Eq((down.Action, down.Resize, down.Width, down.Height, down.X, down.Y), (AcWindowPlacementRule.RestoreAction.Move, true, 1606, 929, 150, 60),
                "stretched 1940x1100: sized to 1600x900 plus the frame, in place");

            // Left alone: already at the resolution, minimised / maximised, exclusive fullscreen.
            var atRes = DecideFit(false, false, At1600, Client1600, Draw1600, S(4), S(4), Screen2560);
            Eq((atRes.Action, atRes.Resize), (AcWindowPlacementRule.RestoreAction.Skip, false), "at AC's resolution: nothing to do");
            Eq((DecideFit(true, false, Shrunk1284, Client1278, Draw1920, S(30), S(30), Screen2560).Action,
                DecideFit(true, false, Shrunk1284, Client1278, Draw1920, S(30), S(30), Screen2560).Resize),
                (AcWindowPlacementRule.RestoreAction.Skip, false), "minimised or maximised: left alone");
            Eq(DecideFit(false, true, Shrunk1284, Client1278, Draw1920, S(30), S(30), Screen2560).Resize, false, "exclusive fullscreen: never resized");

            // AC's window not shown yet, or its resolution not known: waits while watching, then gives up.
            var parked = new Rect(-32000, -32000, -32000 + 160, -32000 + 28);
            Eq(DecideFit(false, false, parked, new Size(0, 0), Draw1920, S(10), S(10), Screen2560).Action,
                AcWindowPlacementRule.RestoreAction.Wait, "parked off-screen: waits");
            Eq(DecideFit(false, false, parked, new Size(0, 0), Draw1920, S(70), S(70), Screen2560).Action,
                AcWindowPlacementRule.RestoreAction.Skip, "never shown in the watch: gives up");
            Eq(DecideFit(false, false, Shrunk1284, Client1278, null, S(10), S(10), Screen2560).Action,
                AcWindowPlacementRule.RestoreAction.Wait, "resolution not known yet: waits (it is read every tick)");
            var neverKnown = DecideFit(false, false, Shrunk1284, Client1278, null, S(70), S(70), Screen2560);
            Eq((neverKnown.Action, neverKnown.Resize), (AcWindowPlacementRule.RestoreAction.Skip, false), "never known: left alone");
            Eq(DecideFit(false, false, Shrunk1284, Client1278, new Size(0, 0), S(70), S(70), Screen2560).Resize, false, "an unusable back-buffer size: no resize");

            // No monitor information: still sized, not moved.
            var noMon = DecideFit(false, false, Shrunk1284, Client1278, Draw1920, S(10), S(10), Array.Empty<Rect>());
            Eq((noMon.Action, noMon.Resize, noMon.Width, noMon.Height), (AcWindowPlacementRule.RestoreAction.Skip, true, 1926, 1109), "no monitors: sized in place");

            // The engine runs the fit for every client, not only with Remember Game Window Position on,
            // and reads a saved rect only with it on.
            string source = File.ReadAllText(FindUp(Path.Combine("src", "RynthCore.Engine", "UI", "AcWindowChrome.cs")));
            Check(source.Contains("if (!PlacementDone(hwnd))\n") || source.Contains("if (!PlacementDone(hwnd))\r\n"),
                "the game-thread job runs the restore whatever the option");
            Check(source.Contains("Rect? saved = remember ? LoadSaved(key) : null;"), "a saved rect is read only with the option on");
            Check(!Regex.IsMatch(source, @"if \(EngineSettings\.RememberAcWindowPosition \|\| EngineSettings\.BorderlessWindowed\)\s*\n\s*Interlocked\.Exchange\(ref _drawSize"),
                "AC's resolution is read for every client");
        }

        // ── 2026-11-26: borderless full screen fills its monitor ────────────
        // Discord 11-26: since 2026.11.23.1 a 1920x1080 game made borderless kept its picture at (3,26),
        // under where the caption had been: a gap at the top and the taskbar showing.

        private static readonly Rect Monitor1080 = new(0, 0, 1920, 1080);
        private static readonly Rect Monitor2Right = new(1920, 0, 1920 + 2560, 1440);   // a second monitor
        private static readonly Size Draw1080 = new(1920, 1080);

        private static void BorderlessFullScreenFillsMonitor()
        {
            // The report: AC at the monitor's resolution, its framed window at (0,0) (client at (3,26)).
            var framed = new Rect(0, 0, 1926, 1109);
            Eq(BorderlessFill(framed, Draw1080, Draw1080, Monitor1080), Monitor1080, "1920x1080 game on a 1920x1080 monitor: fills the monitor, taskbar included");
            // The 11.23 result itself (borderless at the client's old spot) is put back on the monitor.
            var gap = new Rect(3, 26, 3 + 1920, 26 + 1080);
            Eq(BorderlessFillNeeded(gap, Draw1080, Draw1080, Monitor1080), Monitor1080, "borderless with the caption-high gap: moved back onto the monitor");
            Eq(BorderlessFillNeeded(Monitor1080, Draw1080, Draw1080, Monitor1080), (Rect?)null, "already exactly on the monitor: nothing to do");
            // Centred by AC, framed window hanging off every edge: still the monitor it is on.
            Eq(BorderlessFill(new Rect(-3, -14, 1923, 1095), new Size(1920, 1080), Draw1080, Monitor1080), Monitor1080, "centred framed window: fills");
            // Windows clamped the framed window, so the client is smaller than the game: the game's size decides.
            Eq(BorderlessFill(new Rect(0, 0, 1926, 1092), new Size(1920, 1063), Draw1080, Monitor1080), Monitor1080, "clamped framed window: fills");
            // Back buffer not read yet: the client area decides, and so does a window covering the monitor.
            Eq(BorderlessFill(framed, Draw1080, null, Monitor1080), Monitor1080, "resolution unknown, client at the monitor's size: fills");
            Eq(BorderlessFill(new Rect(-8, -31, 1928, 1088), new Size(1920, 1050), null, Monitor1080), Monitor1080, "resolution unknown, framed window covers the monitor: fills");
            // An older borderless window a few pixels bigger than the monitor (the strip kept the outer rect): snapped exactly.
            Eq(BorderlessFillNeeded(new Rect(0, 0, 1926, 1109), new Size(1926, 1109), Draw1080, Monitor1080), Monitor1080, "a borderless window past the monitor's edges: snapped onto it");
            // A game bigger than the monitor: fills (the best a borderless window can do).
            Eq(BorderlessFill(new Rect(0, 0, 1926, 1109), new Size(1920, 1080), new Size(2560, 1440), Monitor1080), Monitor1080, "game above the monitor's size: fills");

            // The monitor the window is on, not the primary one.
            var onSecond = new Rect(1920, 0, 1920 + 2566, 1469);
            Eq(BorderlessFill(onSecond, new Size(2560, 1440), new Size(2560, 1440), Monitor2Right), Monitor2Right, "second monitor: fills that monitor");

            // Normal borderless windowed (2026-11-21) is unchanged: a smaller game keeps its client area.
            Eq(BorderlessFill(At1600, Client1600, Draw1600, Monitor1080), (Rect?)null, "1600x900 on 1920x1080: no fill, the client area stays");
            Eq(BorderlessFillNeeded(new Rect(203, 129, 1803, 1029), Client1600, Draw1600, Monitor1080), (Rect?)null, "1600x900 borderless: never moved or resized");
            Eq(BorderlessFill(new Rect(0, 0, 1926, 1109), Draw1080, Draw1080, new Rect(0, 0, 1920, 1200)), (Rect?)null, "1920x1080 on a 1920x1200 monitor: not full screen, no stretch");
            Eq(BorderlessFill(new Rect(0, 0, 1926, 1109), new Size(1920, 1080), new Size(1920, 1080), new Rect(0, 0, 2560, 1440)), (Rect?)null, "1920x1080 on 2560x1440: no fill");
            Eq(BorderlessFill(new Rect(0, 0, 1926, 1109), Draw1080, Draw1080, new Rect(0, 0, 0, 0)), (Rect?)null, "no monitor information: no fill");
            // One dimension at the monitor's size is not full screen.
            Eq(BorderlessFill(new Rect(0, 0, 1926, 909), new Size(1920, 880), new Size(1920, 880), Monitor1080), (Rect?)null, "full width, short: no fill");

            // Once filled, the window is what LooksExclusiveFullscreen calls full screen, so the strip is not
            // repeated and the restore / save stand down (the existing guards).
            Eq(DecideBorderless(true, 0x00CF0000, 0x00CF0000 & ~BorderChromeMask, true).Action, ChromeAction.None, "filled and ours: no further strip");
            Eq(DecideRestore(Saved1940, false, true, Monitor1080, Draw1080, Draw1080, S(30), S(30), Screen2560).Resize, false, "filled: the restore never resizes it");
        }

        // The launcher's shared line for the ignored size (AcWindowPlacementRule.SavedSizeIgnored).
        private static void SavedSizeIgnoredLine()
        {
            Eq(AcWindowPlacementRule.SavedSizeIgnored(1940, 1100, 1606, 929, 1600, 900), "saved size 1940x1100 ignored: AC draws at 1600x900", "the line");
            Eq(AcWindowPlacementRule.SavedSizeIgnored(1606, 929, 1606, 929, 1600, 900), null, "same size: nothing to say");
            Eq(AcWindowPlacementRule.SavedSizeIgnored(1608, 931, 1606, 929, 1600, 900), null, "within the 2 px frame wobble: nothing to say");
        }

        // ── 2026-11-27: a monitor unplugged while the game ran ──────────────
        // Two monitors: DISPLAY2 (primary) 2560x1440 at (0,0), and one to its right. The right one went;
        // Windows grew the game window from 1926x1109 (client 1920x1080) to 2566x1446 (client 2560x1417)
        // and AC kept drawing at 1920x1080.

        private static readonly Rect[] OneMonitorWork = { new Rect(0, 0, 2560, 1400) };     // 40 px taskbar
        private static readonly Rect[] OneMonitor = { new Rect(0, 0, 2560, 1440) };
        private static readonly Rect[] TwoMonitorsWork = { new Rect(0, 0, 2560, 1400), new Rect(2560, 0, 2560 + 1920, 1040) };
        private static readonly Rect[] TwoMonitors = { new Rect(0, 0, 2560, 1440), new Rect(2560, 0, 2560 + 1920, 1080) };
        // Draw1920 (1920x1080) is declared with the fit tests above.
        private static readonly Rect Before1926 = new(100, 50, 100 + 1926, 50 + 1109);      // framed 1920x1080, before the change
        private static readonly Rect Grown2566 = new(-3, -3, -3 + 2566, -3 + 1446);           // what Windows made of it
        private static readonly Size Client2560 = new(2560, 1417);

        private static DisplayChangePlan AfterChange(Rect current, Size client, Size? draw, Rect? before = null,
            bool optedIn = true, bool minMax = false, bool exclusive = false, bool borderlessFull = false,
            bool byHand = false, bool fitBefore = true, Rect[]? work = null, Rect[]? monitors = null)
            => DecideAfterDisplayChange(optedIn, minMax, exclusive, borderlessFull, byHand, fitBefore, before, current, client, draw,
                work ?? OneMonitorWork, monitors ?? OneMonitor);

        private static void DisplayChangePutsWindowBack()
        {
            // The live case: back to the framed size for 1920x1080, where it was before the change.
            var d = AfterChange(Grown2566, Client2560, Draw1920, Before1926);
            Eq((d.Act, d.Resize, d.Width, d.Height), (true, true, 1926, 1109), "stretched by the unplug: sized back to 1920x1080 plus the 6x29 frame");
            Eq((d.X, d.Y, d.Clamped), (100, 50, false), "...at its spot from before the change");
            Eq(d.Line, "was 2566x1446 (client 2560x1417) over AC's 1920x1080: put back to 1926x1109 at (100,50)", "one plain line");
            Eq((d.Width - 6, d.Height - 29), (Draw1920.Width, Draw1920.Height), "the client area is AC's resolution again");

            // Its spot from before is unknown, or was another size: from where it is now, on the work area.
            var fromNow = AfterChange(Grown2566, Client2560, Draw1920, before: null);
            Eq((fromNow.Act, fromNow.Resize, fromNow.X, fromNow.Y), (true, true, -3, -3), "no spot from before: from where Windows put it (within the edge slack)");
            var otherSize = AfterChange(Grown2566, Client2560, Draw1920, new Rect(400, 300, 400 + 1606, 300 + 929));
            Eq((otherSize.X, otherSize.Y), (-3, -3), "a spot from before at another size isn't used");

            // It was on the monitor that went: pulled onto the one left, "pulled onto the screen".
            var gone = AfterChange(Grown2566, Client2560, Draw1920, new Rect(2700, 100, 2700 + 1926, 100 + 1109));
            Eq((gone.Act, gone.Resize, gone.Clamped), (true, true, true), "spot from before on the gone monitor: pulled on");
            Eq((gone.X, gone.Y), (2560 - 1926 + AcWindowPlacementRule.EdgeSlack, 100), "...wholly on the work area left");
            Check(gone.Line.Contains("pulled onto the screen from (2700,100)"), "...and the line says so: " + gone.Line);
            var low = AfterChange(Grown2566, Client2560, Draw1920, new Rect(100, 600, 100 + 1926, 600 + 1109));
            Eq((low.X, low.Y), (100, 1400 - 1109 + AcWindowPlacementRule.EdgeSlack), "a spot from before hanging below the work area: pulled up");

            // Borderless (no frame: outer = client): the resolution itself.
            var bl = AfterChange(new Rect(0, 0, 2560, 1440), new Size(2560, 1440), Draw1920, new Rect(0, 0, 1920, 1080));
            Eq((bl.Act, bl.Width, bl.Height, bl.X, bl.Y), (true, 1920, 1080, 0, 0), "borderless and stretched: 1920x1080 exactly, back at (0,0)");

            // Left alone.
            Eq(AfterChange(Grown2566, Client2560, Draw1920, Before1926, optedIn: false).Act, false, "Remember Game Window Position off (and not our borderless window): hands off");
            Eq(AfterChange(Grown2566, Client2560, Draw1920, Before1926, optedIn: false).Line, "Remember Game Window Position is off", "...said plainly");
            Eq(AfterChange(Grown2566, Client2560, Draw1920, Before1926, minMax: true).Act, false, "minimised or maximised: left alone");
            Eq(AfterChange(Grown2566, Client2560, Draw1920, Before1926, exclusive: true).Act, false, "exclusive full screen: left alone");
            Eq(AfterChange(Grown2566, Client2560, Draw1920, Before1926, borderlessFull: true).Act, false, "borderless full screen: the borderless rules keep it on its monitor");
            Eq(AfterChange(Grown2566, Client2560, null, Before1926).Act, false, "AC's resolution not known: nothing to size it to");
            Eq(AfterChange(Grown2566, Client2560, new Size(0, 0), Before1926).Act, false, "an unusable back-buffer size: nothing either");
            Eq(AfterChange(Grown2566, Client2560, Draw1920, Before1926, work: Array.Empty<Rect>()).Act, false, "no monitor information: left alone");
            var hand = AfterChange(Grown2566, Client2560, Draw1920, Before1926, byHand: true);
            Eq(hand.Act, false, "the player was resizing it by hand during the change: their size");
            Check(hand.Line.Contains("resized by hand"), "...and the line says why: " + hand.Line);
            var already = AfterChange(Grown2566, Client2560, Draw1920, Before1926, fitBefore: false);
            Eq(already.Act, false, "it was not at AC's resolution before the change either: not the change's doing, left alone");
            Check(already.Line.Contains("before the display changed either"), "...said so: " + already.Line);

            // At AC's resolution: left alone on the screen; moved onto it (its size kept) when the change left it off.
            var ok = AfterChange(Before1926, Draw1920, Draw1920, Before1926);
            Eq(ok.Act, false, "at AC's resolution and on the screen: nothing to do (the replug, too)");
            var offRight = new Rect(2700, 100, 2700 + 1926, 100 + 1109);
            var moved = AfterChange(offRight, Draw1920, Draw1920, offRight);
            Eq((moved.Act, moved.Resize, moved.X, moved.Y, moved.Width, moved.Height), (true, false, 2560 - 1926 + AcWindowPlacementRule.EdgeSlack, 100, 1926, 1109),
                "at AC's resolution but on the gone monitor: moved onto the one left, its size kept");
            Eq(AfterChange(offRight, Draw1920, Draw1920, offRight, work: TwoMonitorsWork, monitors: TwoMonitors).Act, false,
                "with that monitor back: it is on the screen, nothing to do");
            Eq(AfterChange(offRight, Draw1920, Draw1920, offRight, fitBefore: false, byHand: true).Act, true,
                "an off-screen window at AC's size is brought on whatever the stretch rules say");

            // Plugged back in: Windows may stretch it again; it was at AC's resolution just before, so the same fix.
            var replug = AfterChange(new Rect(-3, -3, -3 + 4486, -3 + 1446), new Size(4480, 1417), Draw1920, Before1926,
                work: TwoMonitorsWork, monitors: TwoMonitors);
            Eq((replug.Act, replug.Width, replug.Height, replug.X, replug.Y), (true, 1926, 1109, 100, 50), "a stretch at the replug: put back the same way");

            // Never a saved size: the plan's size is the resolution plus the frame, or the window's own size.
            foreach (var (cur, client) in new[] { (Grown2566, Client2560), (Before1926, Draw1920), (new Rect(0, 0, 3000, 2000), new Size(2994, 1971)) })
                for (int i = 0; i < 1; i++)
                {
                    var p = AfterChange(cur, client, Draw1920, Before1926);
                    if (p.Act && p.Resize) Eq((p.Width - (cur.Width - client.Width), p.Height - (cur.Height - client.Height)), (1920, 1080), $"{cur.Width}x{cur.Height}: a resize is AC's resolution plus the frame");
                    if (p.Act && !p.Resize) Eq((p.Width, p.Height), (cur.Width, cur.Height), $"{cur.Width}x{cur.Height}: a move keeps the size");
                }
        }

        private static void DisplayChangeBurstIsDebounced()
        {
            var b = new RynthCore.Engine.UI.DisplayChangeDebounce();
            Check(!b.Pending && !b.Settling(0) && !b.TakeDue(10_000, out _, out _), "nothing noted: nothing due, not settling");

            // One unplug: three messages within 400 ms.
            b.Note(1000); b.Note(1100); b.Note(1400);
            Check(b.Pending && b.Settling(1500), "a burst pending: settling (OS moves are the display change's)");
            Check(!b.TakeDue(2000, out _, out _), "600 ms after the last message: still waiting");
            Check(!b.TakeDue(2899, out _, out _), "1499 ms: still waiting");
            Check(b.TakeDue(2900, out long start, out int count), "1500 ms quiet: due");
            Eq((start, count), (1000L, 3), "...once, with the burst's first message and how many");
            Check(!b.TakeDue(2901, out _, out _) && !b.Pending, "...and only once");
            Check(b.Settling(2900 + RynthCore.Engine.UI.DisplayChangeDebounce.GraceMs - 1), "settling for the grace after the look");
            Check(!b.Settling(2900 + RynthCore.Engine.UI.DisplayChangeDebounce.GraceMs), "...then not");
            b.Looked(4000);
            Check(b.Settling(6999) && !b.Settling(7000), "the look running later starts the grace again");

            // A burst that keeps going (a flapping cable): looked at by MaxWaitMs anyway.
            var f = new RynthCore.Engine.UI.DisplayChangeDebounce();
            long due = -1;
            for (long t = 0; t <= 20_000 && due < 0; t += 1000)
            {
                f.Note(t);
                if (f.TakeDue(t, out long s, out _)) { due = t; Eq(s, 0L, "the burst's first message"); }
            }
            Eq(due, RynthCore.Engine.UI.DisplayChangeDebounce.MaxWaitMs, "a message every second: looked at 8 s after the first");
            f.Note(due + 500);
            Check(f.Pending, "...and the next message starts a new burst");
            Check(f.TakeDue(due + 500 + RynthCore.Engine.UI.DisplayChangeDebounce.QuietMs, out long s2, out int c2) && s2 == due + 500 && c2 == 1,
                "the new burst is looked at on its own");
        }

        private static void PlacementFilesArePerClient()
        {
            Eq(ClientKey("DreamWeave", "Drakkon"), "DreamWeave/Drakkon", "key = server/character");
            Eq(ClientKey("", "Drakkon"), "Drakkon", "no server: character alone");
            Eq(ClientKey("DreamWeave", ""), (string?)null, "no character: no key");
            Eq(ClientKey(null, null), (string?)null, "nothing known: no key");

            string a = PlacementFileName("DreamWeave/Drakkon");
            string b = PlacementFileName("DreamWeave/Drakkon1");
            string c = PlacementFileName("Aelrynth/Lucy McJuicy");
            Check(a != b && a != c && b != c, "different clients get different files");
            Eq(PlacementFileName("dreamweave/drakkon"), a, "stable (and case-insensitive) for one client");
            Eq(PlacementFileName(null), SharedFileName, "no key: the shared file");
            Eq(PlacementFileName("  "), SharedFileName, "blank key: the shared file");
            Check(a != SharedFileName && a.StartsWith("ac_window.") && a.EndsWith(".txt"), "per-client name shape: " + a);
            foreach (string name in new[] { a, b, c, PlacementFileName("we/ird:na*me?<>|\"x"), PlacementFileName(new string('x', 500)) })
            {
                Check(name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0, "valid file name: " + name);
                Check(name.Length < 90, "short file name: " + name.Length);
            }
            // Names that sanitise to the same letters still differ (the hash).
            Check(PlacementFileName("S/a b") != PlacementFileName("S/a_b"), "'a b' and 'a_b' stay apart");

            // The key is only usable after login; the shared file only after a long wait without one.
            Check(!TryResolveKey("S", "", 1000, 90000, out _), "no character yet, just started: not ready");
            Check(TryResolveKey("S", "", 91000, 90000, out string? fallback) && fallback == null, "no character after the wait: shared file");
            Check(TryResolveKey("S", "Char", 0, 90000, out string? k) && k == "S/Char", "character known: its key at once");
        }

        private static void PlacementFileRoundTrips()
        {
            var r = new Rect(-1280, 40, -280, 840);
            Check(TryParsePlacement(FormatPlacement(r).Split('\n'), out Rect back), "own output parses");
            Eq(back, r, "round trip (negative coordinates, secondary monitor)");
            Check(!TryParsePlacement(new[] { "left=1", "top=2", "width=0", "height=5" }, out _), "zero width: refused");
            Check(!TryParsePlacement(new[] { "width=500", "height=500" }, out _), "no position: refused");
            Check(!TryParsePlacement(new[] { "garbage", "left=x", "" }, out _), "garbage: refused");
            Check(TryParsePlacement(new[] { "# c", "LEFT = 5", "Top=6", "width=300", "height=200", "extra=1" }, out Rect loose) && loose == new Rect(5, 6, 305, 206),
                "case, spaces, comments and unknown keys are tolerated");
        }

        // engine.json HoldReloadInWorld (2026-10-18, opt-in from SilentKelpie's PR 6): default off, only a true
        // is written, other saves keep it, a non-boolean is ignored. HoldReloadInWorldMaxMinutes: default 10,
        // clamped to 1-240, only a non-default value is written, a non-number is ignored.
        private static void HoldReloadInWorldOptInAndSaved()
        {
            string dir = NewDir("holdreload");
            string path = Path.Combine(dir, "engine.json");

            File.WriteAllText(path, LauncherFile);
            string dump = RunChild(path, "dump").Out;
            Eq(DumpValue(dump, "HoldReloadInWorld"), "False", "missing: off");
            Eq(DumpValue(dump, "HoldReloadInWorldMaxMinutes"), "10", "missing: 10 minutes");
            Eq(RunChild(path, "hook-off", "StartTooltip").Exit, 0, "save with the defaults");
            Check(!ReadJson(path).TryGetProperty("HoldReloadInWorld", out _), "off isn't written to the file");
            Check(!ReadJson(path).TryGetProperty("HoldReloadInWorldMaxMinutes", out _), "10 isn't written to the file");

            var (exit, output) = RunChild(path, "hold-on");
            Eq(exit, 0, "turn on (" + output.Trim() + ")");
            Eq(ReadJson(path).GetProperty("HoldReloadInWorld").GetRawText(), "true", "on is saved");
            Check(ReadJson(path).TryGetProperty("LauncherWindow", out _), "launcher keys kept");
            Eq(DumpValue(RunChild(path, "dump").Out, "HoldReloadInWorld"), "True", "on read back at the next start");
            Eq(RunChild(path, "hook-off", "CheckTooltip").Exit, 0, "another save");
            Eq(ReadJson(path).GetProperty("HoldReloadInWorld").GetRawText(), "true", "on survives other saves");

            Eq(RunChild(path, "hold-minutes", "30").Exit, 0, "set 30 minutes");
            Eq(ReadJson(path).GetProperty("HoldReloadInWorldMaxMinutes").GetRawText(), "30", "30 is saved");
            Eq(DumpValue(RunChild(path, "dump").Out, "HoldReloadInWorldMaxMinutes"), "30", "30 read back");
            Eq(RunChild(path, "hold-minutes", "10").Exit, 0, "back to 10");
            Check(!ReadJson(path).TryGetProperty("HoldReloadInWorldMaxMinutes", out _), "10 again: dropped from the file");

            Eq(RunChild(path, "hold-off").Exit, 0, "turn off");
            Check(!ReadJson(path).TryGetProperty("HoldReloadInWorld", out _), "off again: dropped from the file");

            foreach (string bad in new[] { "\"yes\"", "1", "null" })
            {
                File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", $"\"HoldReloadInWorld\": {bad}, \"LoggingLevel\""));
                Eq(DumpValue(RunChild(path, "dump").Out, "HoldReloadInWorld"), "False", $"{bad}: ignored, off");
            }

            // Hand-set minutes: in range is kept, out of range is clamped to 1-240, junk is the default.
            foreach (var (json, expected) in new[] { ("1", "1"), ("240", "240"), ("0", "1"), ("-5", "1"), ("241", "240"), ("100000", "240"), ("45", "45"), ("\"x\"", "10"), ("12.5", "10"), ("null", "10") })
            {
                File.WriteAllText(path, LauncherFile.Replace("\"LoggingLevel\"", $"\"HoldReloadInWorldMaxMinutes\": {json}, \"LoggingLevel\""));
                Eq(DumpValue(RunChild(path, "dump").Out, "HoldReloadInWorldMaxMinutes"), expected, $"{json}: read as {expected}");
            }
        }

        // /rc server names ilt add|remove (2026.10.5.46): the first edit starts from the defaults,
        // the edit is saved with the launcher's keys kept, and repeats, unknown, empty and overlong
        // patterns change nothing.
        private static void IltServerNamesEdit()
        {
            string dir = NewDir("iltnames");
            string path = Path.Combine(dir, "engine.json");
            File.WriteAllText(path, LauncherFile);
            JsonElement before = ReadJson(path);

            Eq(DumpValue(RunChild(path, "dump").Out, "IltServerNames"), "(none)", "no list in the file");
            Eq(DumpValue(RunChild(path, "ilt-add", "Frosthaven").Out, "Changed"), "True", "add");
            string defaults = string.Join("|", RynthCore.Engine.Compatibility.IltDetect.DefaultServerNames);
            Eq(DumpValue(RunChild(path, "dump").Out, "IltServerNames"), defaults + "|Frosthaven", "the defaults kept, the new one added");
            Eq(Raw(ReadJson(path).GetProperty("LauncherWindow")), Raw(before.GetProperty("LauncherWindow")), "the launcher's keys kept");
            NoTempFilesLeft(dir);

            Eq(DumpValue(RunChild(path, "ilt-add", "FROSTHAVEN").Out, "Changed"), "False", "adding again (any case) changes nothing");
            Eq(DumpValue(RunChild(path, "ilt-remove", "nope").Out, "Changed"), "False", "removing an unknown pattern changes nothing");
            Eq(DumpValue(RunChild(path, "ilt-add", " ").Out, "Changed"), "False", "an empty pattern is refused");
            Eq(DumpValue(RunChild(path, "ilt-add", new string('x', EngineSettings.MaxIltServerNameLength + 1)).Out, "Changed"), "False",
                "an overlong pattern is refused");
            Eq(DumpValue(RunChild(path, "ilt-remove", "frosthaven").Out, "Changed"), "True", "remove (any case)");
            Eq(DumpValue(RunChild(path, "dump").Out, "IltServerNames"), defaults, "back to the defaults");
        }

        /// <summary>The value of a "Name=value" line of the child's dump output ("" if none).</summary>
        private static string DumpValue(string output, string name)
        {
            foreach (string line in output.Split('\n'))
            {
                string l = line.TrimEnd('\r');
                if (l.StartsWith(name + "=", StringComparison.Ordinal)) return l.Substring(name.Length + 1);
            }
            return "";
        }

        // ── EngineSettingsFile, direct ──────────────────────────────────────────

        private static byte[] Owned(string json) => Encoding.UTF8.GetBytes(json);
        private static readonly HashSet<string> Keys = new(StringComparer.Ordinal) { "A", "B", "Optional" };

        private static void MergeKeepsForeignKeys()
        {
            string existing = """{ "A": 1, "Foreign": { "x": [1, {"y": null}] }, "Optional": true, "B": "old", "Other": "kept", "Foreign": 99 }""";
            byte[]? merged = EngineSettingsFile.Merge(existing, Owned("""{ "A": 2, "B": "new" }"""), Keys, out string? err);
            Check(merged != null && err == null, "merged");
            JsonElement r = JsonDocument.Parse(merged!).RootElement;
            Eq(string.Join(",", r.EnumerateObject().Select(p => p.Name)), "A,B,Foreign,Other", "ours first in our order, then the others in file order, each once");
            Eq(r.GetProperty("A").GetInt32(), 2, "owned A updated");
            Eq(r.GetProperty("B").GetString(), "new", "owned B updated");
            Eq(Raw(r.GetProperty("Foreign")), """{"x":[1,{"y":null}]}""", "nested foreign object kept whole (first of a duplicate key)");
            Check(!r.TryGetProperty("Optional", out _), "an owned key not written this time is left out");

            // A key we write but forgot to list as owned is still written once (ours wins).
            byte[]? m2 = EngineSettingsFile.Merge("""{ "New": "file" }""", Owned("""{ "New": "ours" }"""), Keys, out _);
            JsonElement r2 = JsonDocument.Parse(m2!).RootElement;
            Eq(r2.EnumerateObject().Count(), 1, "unlisted key written once");
            Eq(r2.GetProperty("New").GetString(), "ours", "ours wins");

            // Keys are case-sensitive, like the engine's reads: "a" is not "A".
            byte[]? m3 = EngineSettingsFile.Merge("""{ "a": 5 }""", Owned("""{ "A": 1 }"""), Keys, out _);
            Eq(JsonDocument.Parse(m3!).RootElement.GetProperty("a").GetInt32(), 5, "a differently-cased key is someone else's");
        }

        private static void MergeEmptyOrMissingFile()
        {
            foreach (string? existing in new[] { null, "", "  \r\n " })
            {
                byte[]? merged = EngineSettingsFile.Merge(existing, Owned("""{ "A": 1 }"""), Keys, out string? err);
                Check(merged != null && err == null, $"'{existing}': merged");
                Eq(Raw(JsonDocument.Parse(merged!).RootElement), """{"A":1}""", $"'{existing}': only ours");
            }
        }

        private static void MergeRefusesUnreadableFile()
        {
            foreach (string bad in new[] { "{ \"A\": ", "nope", "[1]", "\"text\"", "null", "{ \"A\": 1 } trailing" })
            {
                byte[]? merged = EngineSettingsFile.Merge(bad, Owned("""{ "A": 1 }"""), Keys, out string? err);
                Check(merged == null && !string.IsNullOrEmpty(err), $"'{bad}': refused with a reason");
            }
        }

        private static void WriteAtomicCreatesAndReplaces()
        {
            string dir = NewDir("atomic");
            string path = Path.Combine(dir, "engine.json");
            EngineSettingsFile.WriteAtomic(path, Encoding.UTF8.GetBytes("{\"v\":1}"));
            Eq(File.ReadAllText(path), "{\"v\":1}", "created");
            EngineSettingsFile.WriteAtomic(path, Encoding.UTF8.GetBytes("{\"v\":2}"));
            Eq(File.ReadAllText(path), "{\"v\":2}", "replaced");
            NoTempFilesLeft(dir);

            // A file another process holds open without delete sharing: the swap fails after its
            // retries, the old content stays whole, and the temp file is cleaned up.
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                bool threw = false;
                try { EngineSettingsFile.WriteAtomic(path, Encoding.UTF8.GetBytes("{\"v\":3}")); }
                catch (IOException) { threw = true; }
                catch (UnauthorizedAccessException) { threw = true; }
                Check(threw, "a locked file makes the save fail (the caller logs it)");
            }
            Eq(File.ReadAllText(path), "{\"v\":2}", "locked: old content intact");
            NoTempFilesLeft(dir);
        }

        // Every key EngineSettings.cs reads or writes must be in OwnedKeys (and the other way round):
        // a new setting left off the list would be kept from the old file instead of saved.
        private static void OwnedKeysMatchEngineSettings()
        {
            string source = File.ReadAllText(FindUp(Path.Combine("src", "RynthCore.Engine", "Plugins", "EngineSettings.cs")));
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(source, @"TryGetProperty\(""(\w+)"""))
                used.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(source, @"\bw\.Write\w*\(""(\w+)"""))
                used.Add(m.Groups[1].Value);
            Check(used.Count >= 16, $"found the keys in EngineSettings.cs ({used.Count})");
            foreach (string key in used)
                Check(EngineSettings.OwnedKeys.Contains(key), $"EngineSettings.OwnedKeys lists \"{key}\"");
            foreach (string key in EngineSettings.OwnedKeys)
                Check(used.Contains(key), $"OwnedKeys \"{key}\" is read or written by EngineSettings.cs");
        }

        private static string FindUp(string relative)
        {
            for (DirectoryInfo? d = new(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string p = Path.Combine(d.FullName, relative);
                if (File.Exists(p)) return p;
            }
            throw new FileNotFoundException(relative);
        }
    }
}
