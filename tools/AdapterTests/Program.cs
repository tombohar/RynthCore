// ============================================================================
//  AdapterTests - Rynth's adapter server and a client of it, over the loopback
//  address in one process. See the project file for what is read; the only thing
//  written is a temp folder (the port file and the test suite folder).
// ============================================================================

using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using RynthLink;
using RynthCore.Engine.Net;
using RynthCore.Engine.ImGuiBackend;
using RynthCore.HostUi;
using RynthCore.Headless.Adapter;
using RynthCore.Headless.Host;
using RynthCore.Headless.Net;
using RynthCore.Headless.Messages;
using RynthCore.Headless.Session;
using RynthCore.Headless.World;

namespace AdapterTests;

internal static class Program
{
    private const uint Me = 0x50000001u;
    /// <summary>An object id nothing carries: using something carried is a wield, not a Use.</summary>
    private const uint Thing = 0x7A000001u;
    private static readonly string Dir = Path.Combine(Path.GetTempPath(), $"rynth-host-tests-{Environment.ProcessId}");
    private static string CapturePath => Path.Combine(AppContext.BaseDirectory, "Captures", "ace-p1-session.txt");
    private static string PortFile => Path.Combine(Dir, "link.json");

    private static int Main()
    {
        Directory.CreateDirectory(Dir);
        Environment.SetEnvironmentVariable("RYNTHSUITE_DIR", Dir);
        Environment.SetEnvironmentVariable("RYNTHCORE_DIR", Dir);
        WindowPlaces.PlacesFile = Path.Combine(Dir, "window-places.txt");   // not this PC's own
        RynthCore.Engine.UI.Data.SenseStore.FolderOverride = Dir;          // nor its Sense list
        RynthCore.Engine.UI.Data.SenseStore.SeedFile = Path.Combine(Dir, "game-sense.txt");
        File.WriteAllText(RynthCore.Engine.UI.Data.SenseStore.SeedFile, "view=full\nterm=0|Seeded name\n");
        try
        {
            Run("framing", Framing);
            Run("door", Door);
            Run("the host's lifetime (--ensure, idle exit, plugins beside it)", HostLifetime);
            Run("web pages (the WebSocket bridge)", WebPages);
            Run("optional plugins", OptionalPlugins);
            Run("the Rynth bar's engine panels", BarEnginePanels);
            Run("lifestone recall as typed", LifestoneRoute);
            Run("an identified item's tooltip", ItemTooltips.Run);
            Run("the player's plugin switch", PluginSwitch);
            Run("server plugins by world name, and the switch file", ServerPluginsAndSwitchFile);
            Run("windows snap together (HostSnap)", WindowsSnap);
            Run("windows keep their place (WindowPlaces)", WindowsKeepTheirPlace);
            Run("the Rynth bar keeps its place (BarPlace)", BarKeepsItsPlace);
            Run("the Rynth bar, dragged with the mouse", BarDragged);
            Run("the host's Items, Monsters, Skills, Inventory, Item Count, Item Tool and Spell Bar windows", HostWindows);
            Run("the panels' fonts", PanelFonts);
            if (File.Exists(CapturePath))
            {
                Run("a client's character", ClientsCharacter);
                Run("a client that can't move", NoCapabilities);
                Run("late attach", LateAttach);
                Run("a replay that never ends", ReplayThatNeverEnds);
                Run("action results", ActionResults);
                Run("a client that remembers another stance", StaleStance);
                Run("rynth-host's cimgui: a failed ImGui check is logged, not a message box", FailedImGuiCheck);
                Run("a client's fonts don't outlive it (a new context at the same address)", FontsDontOutliveTheirContext);
                Run("panels", Panels);
                // Again in the same process: the engine look's fonts are static, so the second client's
                // context must get its own atlas (it used to hit ImGui's "Font Atlas not built" assert).
                Run("panels, a second client in the same process", Panels);
                Run("the Skills window, from the character", SkillsWindow);
                Run("the Inventory, Item Count and Spell Bar windows, from the character", InventoryWindow);
                Run("the Sense window, from the world around the character", SenseWindow);
                Run("the headless client", HeadlessClient);
                Run("shapes in the world (draw3d)", ShapesInTheWorld);
                Run("the client's data folder (v103)", ClientDataFolder);
                if (Environment.GetEnvironmentVariable("RYNTH_ADAPTER_PLUGIN") is { Length: > 0 } real)
                    Run("a real plugin", () => RealPlugin(real));
                if (Environment.GetEnvironmentVariable("RYNTH_ADAPTER_SUITE") is { Length: > 0 } suite)
                    Run("the suite's other plugins, asked for by a client", () => SuitePlugins(suite));
            }
            else
            {
                Console.WriteLine($"SKIPPED the session checks: no captured session at {CapturePath} (the public source leaves the captures out).");
            }
        }
        finally
        {
            try { Directory.Delete(Dir, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        Console.WriteLine();
        Console.WriteLine($"{T.Checks - T.Failed}/{T.Checks} checks passed.");
        Console.WriteLine(T.Failed == 0 ? "ALL ADAPTER TESTS PASSED." : $"{T.Failed} FAILED.");
        return T.Failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        T.Case(name);
        try { test(); }
        catch (Exception ex) { T.Check(false, $"threw {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}"); }
    }

    // ── the protocol on its own ─────────────────────────────────────────────

    private static void Framing()
    {
        using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        listener.Listen(1);
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Connect(listener.LocalEndPoint!);
        using var a = new LinkChannel(socket);
        using var b = new LinkChannel(listener.Accept());

        var big = new byte[3 * 1024 * 1024];
        new Random(1).NextBytes(big);
        a.Send(Frames.ServerMessage, new byte[] { 1, 2, 3 });
        a.Send(Frames.ServerMessage, big);
        a.Send(Frames.Stop, Array.Empty<byte>());
        var got = new List<(byte Type, byte[] Body)>();
        T.Check(Until(() => got.Count == 3, () =>
        {
            a.Flush();
            while (b.TryReceive(out byte type, out byte[] body)) got.Add((type, body));
        }), "three frames arrive");
        if (got.Count == 3)
        {
            T.Check(got[0].Body.SequenceEqual(new byte[] { 1, 2, 3 }), "small frame intact");
            T.Check(got[1].Body.SequenceEqual(big), "3 MB frame intact");
            T.Check(got[2].Type == Frames.Stop && got[2].Body.Length == 0, "empty frame after it");
        }

        b.InboundLimit = 100;
        a.Send(Frames.Command, new byte[200]);
        T.Check(Until(() => b.Closed, () => b.TryReceive(out _, out _)), "a frame over the limit closes the link");
        T.Check(b.CloseReason.Contains("length"), $"and says why ({b.CloseReason})");
    }

    private static void Door()
    {
        var log = new List<string>();
        var server = NewServer(log);
        try
        {
            using (JsonDocument found = JsonDocument.Parse(File.ReadAllText(PortFile)))
            {
                T.Eq(found.RootElement.GetProperty("port").GetInt32(), server.Port, "port file: port");
                T.Check(found.RootElement.GetProperty("token").GetString()!.Length >= 32, "port file: a long token");
                T.Eq(found.RootElement.GetProperty("pid").GetInt32(), Environment.ProcessId, "port file: the host's process id");
                T.Check(!found.RootElement.TryGetProperty("version", out _), "port file: no version when the host gives none");
            }

            Refused(server, log, "wrong token", Frame(Frames.Hello, Encoding.UTF8.GetBytes("{\"protocol\":1,\"token\":\"nope\"}")), "wrong token");
            Refused(server, log, "no hello first", Frame(Frames.Command, Encoding.UTF8.GetBytes("/ra ping")), "not hello");
            Refused(server, log, "not our protocol", Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n\r\n"), "length");
            Refused(server, log, "a large hello", Frame(Frames.Hello, new byte[100_000]), "length");
            Refused(server, log, "an unreadable hello", Frame(Frames.Hello, new byte[] { (byte)'{' }), "not readable");

            var client = new Recorder();
            using LinkClient link = Connect(client, "move");
            T.Check(Until(() => link.Ready, () => { server.Tick(); link.Poll(); }), "the right token gets in");
            T.Check(link.CommandPrefixes.SequenceEqual(new[] { "/ra", "/rynth" }), "and is told the command words (with /rynth, the plugin switch)");
            T.Check(link.Features.Contains("replay") && link.Features.Contains("action_results"), "and what Rynth can do beyond the basics");
            T.Check(!link.TryCommand("/rawr"), "another word is not Rynth's");
            T.Check(!link.TryCommand("hello /ra"), "nor is chat that mentions it");
            T.Check(link.TryCommand("/RA ping"), "case doesn't matter");
            T.Check(Until(() => client.Printed.Count > 0, () => { server.Tick(); link.Poll(); }), "a command before login is answered");
            T.Check(client.Printed.Any(p => p.Contains("not in the world")), "with the reason");
        }
        finally
        {
            server.Dispose();
        }
        T.Check(!File.Exists(PortFile), "the port file goes when the server stops");
    }

    /// <summary>
    /// What lets a client start rynth-host without managing it (2026-12-15, docs/MATTEKAR_PLAN.md): one host per
    /// Windows session (--ensure), the wake an --ensure gives a running host, the idle exit, the version in the port
    /// file, and the plugins installed beside the host. Needs no login.
    /// </summary>
    private static void HostLifetime()
    {
        // One host per session: the second claim fails until the first lets go (a test name, not the host's).
        string name = $@"Local\RynthCore.RynthHost.Test.{Guid.NewGuid():N}";
        Mutex? first = HostInstance.TryClaim(name);
        T.Check(first != null, "the first host claims the session");
        using (Mutex? second = HostInstance.TryClaim(name))
            T.Check(second == null, "a second one doesn't (--ensure exits)");
        first?.Dispose();
        using (Mutex? again = HostInstance.TryClaim(name))
            T.Check(again != null, "once the first is gone, the next one can");

        if (!OperatingSystem.IsWindows())
        {
            // .NET has no named events there: rynth-host threw at its start on Linux (2026-12-28).
            using EventWaitHandle wake = HostInstance.WakeSignal(name), stop = HostInstance.StopSignal(name);
            T.Check(!wake.WaitOne(0) && !stop.WaitOne(0) && !HostInstance.Wake(name), "off Windows a host starts with signals nobody sets");
        }
        else
        {
            // --ensure wakes a running host.
            string wakeName = $@"Local\RynthCore.RynthHost.Wake.Test.{Guid.NewGuid():N}";
            T.Check(!HostInstance.Wake(wakeName), "no host listening: nothing to wake");
            using (EventWaitHandle signal = HostInstance.WakeSignal(wakeName))
            {
                T.Check(HostInstance.Wake(wakeName), "a running host is woken");
                T.Check(signal.WaitOne(0), "and sees it on its next pass");
                T.Check(!signal.WaitOne(0), "once");
            }

            // --stop (Setup, before it replaces or removes the host's files).
            string stopMark = $@"Local\RynthCore.RynthHost.Test.{Guid.NewGuid():N}";
            string stopName = $@"Local\RynthCore.RynthHost.Stop.Test.{Guid.NewGuid():N}";
            T.Eq(HostInstance.Stop(1_000, stopMark, stopName), HostInstance.StopResult.NotRunning, "--stop with no host: none was running");
            Mutex? held = HostInstance.TryClaim(stopMark);
            using (EventWaitHandle asked = HostInstance.StopSignal(stopName))
            {
                var hostThread = new Thread(() => { if (asked.WaitOne(5_000)) held?.Dispose(); });
                hostThread.Start();
                T.Eq(HostInstance.Stop(5_000, stopMark, stopName), HostInstance.StopResult.Stopped, "--stop: the host hears it and lets go of the session");
                hostThread.Join();
            }
            T.Check(!HostInstance.Running(stopMark), "and no host is running after");
            using (Mutex? deaf = HostInstance.TryClaim(stopMark))
                T.Eq(HostInstance.Stop(300, stopMark, stopName), HostInstance.StopResult.StillRunning, "a host that doesn't listen (an older build): still running");
        }

        // The idle exit: 5 minutes after the last client, 10 with none at all.
        var idle = IdleExit.Minutes(5, 0);
        T.Check(!idle.Due(599_999, 0), "no client yet: still running just under 10 min");
        T.Check(idle.Due(600_000, 0), "and stops at 10 min");
        idle = IdleExit.Minutes(5, 0);
        T.Check(!idle.Due(1_000, 1), "a client: running");
        T.Check(!idle.Due(9_000_000, 2), "for as long as clients stay");
        T.Check(!idle.Due(9_000_000 + 299_999, 0), "the last left: still running just under 5 min");
        T.Check(idle.Due(9_000_000 + 300_000, 0), "and stops at 5 min");
        idle = IdleExit.Minutes(5, 0);
        T.Check(!idle.Due(590_000, 0), "nearly 10 min with no client");
        idle.Poke(590_000);
        T.Check(!idle.Due(590_000 + 299_999, 0), "a wake starts the wait over");
        T.Check(idle.Due(590_000 + 300_000, 0), "for the 5 min after a client");
        idle = IdleExit.Minutes(0, 0);
        T.Check(!idle.Due(long.MaxValue / 2, 0), "--idle-exit 0: never stops by itself");

        // The version goes in the port file with the process id.
        var log = new List<string>();
        using (var server = new AdapterServer(new AdapterServerOptions
        {
            Plugins = new List<string> { typeof(Program).Assembly.Location },
            DiscoveryPath = PortFile,
            Version = "2026.12.15.1",
            Log = log.Add,
            PluginLog = log.Add,
        }))
        {
            using JsonDocument found = JsonDocument.Parse(File.ReadAllText(PortFile));
            T.Eq(found.RootElement.GetProperty("version").GetString(), "2026.12.15.1", "port file: the host's version");
            T.Eq(server.ClientCount, 0, "no client connected yet");
        }

        // The plugins installed beside the host.
        string root = Path.Combine(Dir, "beside");
        string host = Path.Combine(root, "rynth-host");
        Directory.CreateDirectory(host);
        T.Check(HostPlugins.Beside(host) == null, "no plugins folder: none");
        string plugins = Path.Combine(root, "plugins");
        void Plugin(string n)
        {
            Directory.CreateDirectory(Path.Combine(plugins, n));
            File.WriteAllText(Path.Combine(plugins, n, $"RynthCore.Plugin.{n}.dll"), "");
        }
        Plugin("RynthSort");
        T.Check(HostPlugins.Beside(host) == null, "a folder without RynthNav or RynthAi: none");
        Plugin("RynthAi");
        Plugin("RynthNav");
        Plugin("RynthVision");
        Directory.CreateDirectory(Path.Combine(plugins, "Leftover"));   // a folder with no plugin in it
        HostPlugins.Found? got = HostPlugins.Beside(host);
        T.Eq(got?.Folder, plugins, "the plugins folder beside the host's folder (the test package's layout)");
        T.Eq(string.Join(" ", got?.Plugins.Select(AdapterPlugins.Name) ?? []), "RynthNav RynthAi", "RynthNav and RynthAi for every client, in that order");
        T.Eq(string.Join(" ", got?.Optional.Select(AdapterPlugins.Name) ?? []), "RynthSort RynthVision", "the rest for clients that ask; a folder with no plugin is skipped");
        T.Eq(HostPlugins.Beside(root)?.Folder, plugins, "and the plugins folder inside the host's folder (the installer's layout)");
    }

    /// <summary>
    /// A web page reaches the host through WebBridge: the right page gets in with an empty token, any other page,
    /// and a connection with no Origin, is refused before a frame is read, the token never reaches the page, and
    /// a HELLO cut in two arrives whole.
    /// </summary>
    private static void WebPages()
    {
        const string page = "https://page.example";
        var log = new List<string>();
        var bridgeLog = new List<string>();
        var server = NewServer(log);
        using var stopTicks = new CancellationTokenSource();
        var ticker = new Thread(() => { while (!stopTicks.IsCancellationRequested) { lock (server) server.Tick(); Thread.Sleep(2); } }) { IsBackground = true };
        ticker.Start();
        using var bridge = new WebBridge(0, new[] { page }, () => (server.Port, server.Token), log: bridgeLog.Add);
        byte[] hello = Frame(Frames.Hello, Encoding.UTF8.GetBytes(
            $"{{\"protocol\":{Frames.Protocol},\"token\":\"\",\"client\":\"web test\",\"account\":\"webaccount\",\"capabilities\":[\"move\"]}}"));
        try
        {
            T.Check(Open(bridge.Port, "https://evil.example") == null, "a page that is not on the list is refused");
            T.Check(bridgeLog.Any(l => l.Contains("evil.example")), "and the log says which page");
            T.Check(Open(bridge.Port, null) == null, "a connection with no Origin is refused");
            T.Check(Open(bridge.Port, page + "/") != null, "the listed page gets in (a trailing slash does not matter)");

            using (ClientWebSocket ws = Open(bridge.Port, page)!)
            {
                Send(ws, hello);
                (byte type, byte[] body)? ack = ReadFrame(ws);
                T.Check(ack is { type: Frames.HelloAck }, "an empty token is filled in: the host answers with its HELLO_ACK");
                string ackText = ack == null ? "" : Encoding.UTF8.GetString(ack.Value.body);
                T.Check(ackText.Contains("commandPrefixes") && !ackText.Contains(server.Token), "and the token is not in what the page gets back");
                Send(ws, Frame(Frames.Command, Encoding.UTF8.GetBytes("/ra ping")));
                (byte type, byte[] body)? printed = ReadFrame(ws);
                T.Check(printed is { type: Frames.Print } && Encoding.UTF8.GetString(printed.Value.body).Contains("not in the world"),
                    "a command typed on the page is answered by the plugins");
                T.Check(bridgeLog.Any(l => l.Contains("linked") && l.Contains("webaccount")), "the log names the account");
            }

            using (ClientWebSocket ws = Open(bridge.Port, page)!)
            {
                Send(ws, hello.AsSpan(0, 7).ToArray());
                Thread.Sleep(50);
                Send(ws, hello.AsSpan(7).ToArray());
                T.Check(ReadFrame(ws) is { type: Frames.HelloAck }, "a HELLO cut in two arrives whole");
            }

            using (ClientWebSocket ws = Open(bridge.Port, page)!)
            {
                Send(ws, Frame(Frames.Command, Encoding.UTF8.GetBytes("/ra ping")));
                T.Check(ReadFrame(ws) == null, "a first frame that is not HELLO closes the socket");
            }

            using (ClientWebSocket ws = Open(bridge.Port, page)!)
            {
                ws.SendAsync(Encoding.UTF8.GetBytes("hello"), WebSocketMessageType.Text, true, CancellationToken.None).GetAwaiter().GetResult();
                T.Check(ReadFrame(ws) == null, "a text message closes the socket");
            }

            using (ClientWebSocket ws = Open(bridge.Port, page)!)
            {
                Send(ws, Frame(Frames.Hello, new byte[100_000]));
                T.Check(ReadFrame(ws) == null, "a HELLO over 64 KiB closes the socket");
            }
        }
        finally
        {
            stopTicks.Cancel();
            ticker.Join();
            server.Dispose();
        }

        static ClientWebSocket? Open(int port, string? origin)
        {
            var ws = new ClientWebSocket();
            if (origin != null) ws.Options.SetRequestHeader("Origin", origin);
            try { ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), CancellationToken.None).GetAwaiter().GetResult(); return ws; }
            catch (WebSocketException) { ws.Dispose(); return null; }
        }

        static void Send(ClientWebSocket ws, byte[] bytes)
            => ws.SendAsync(bytes, WebSocketMessageType.Binary, true, CancellationToken.None).GetAwaiter().GetResult();

        // One whole frame from the stream of binary messages; null when the socket closes first or nothing comes in 5 s.
        static (byte type, byte[] body)? ReadFrame(ClientWebSocket ws)
        {
            using var timeout = new CancellationTokenSource(5000);
            var have = new List<byte>();
            var buf = new byte[64 * 1024];
            try
            {
                while (true)
                {
                    if (have.Count >= 4)
                    {
                        uint len = BinaryPrimitives.ReadUInt32LittleEndian(have.GetRange(0, 4).ToArray());
                        if (have.Count >= 4 + len) return (have[4], have.GetRange(5, (int)len - 1).ToArray());
                    }
                    WebSocketReceiveResult r = ws.ReceiveAsync(buf, timeout.Token).GetAwaiter().GetResult();
                    if (r.MessageType == WebSocketMessageType.Close) return null;
                    have.AddRange(buf.AsSpan(0, r.Count).ToArray());
                }
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { return null; }
        }
    }

    /// <summary>
    /// RynthLink 0.5: a client gets the plugins Rynth always runs, plus the optional ones it names in its hello
    /// whose needs it offers; HELLO_ACK says which run and which it could have asked for. Needs no login.
    /// </summary>
    // The engine panels the host's "Rynth" bar gives a button (HostUi.HostBar.EnginePanels), by the game bar's rules:
    // Lua only while RynthLua runs, Settings only without RynthAi, Skills only while Oracle can't show its tabs, none a
    // plugin window has taken over, and nothing rynth-host has no face for.
    private static void BarEnginePanels()
    {
        static string Of(bool ai, bool lua, bool skills, params string[] taken) =>
            string.Join(",", RynthCore.HostUi.HostBar.EnginePanels(ai, lua, skills, t => taken.Contains(t, StringComparer.OrdinalIgnoreCase)));
        T.Check(Of(true, true, false) == "Lua,Inventory,Sense,Item Tool", $"RynthAi and RynthLua, Oracle has Skills: {Of(true, true, false)}");
        T.Check(Of(true, false, false) == "Inventory,Sense,Item Tool", "no RynthLua: no Lua button");
        T.Check(Of(true, true, true) == "Lua,Inventory,Skills,Sense,Item Tool", "no Oracle tabs: Skills gets its button back");
        T.Check(Of(false, false, false) == "Settings,Inventory,Sense", "no RynthAi: Settings gets its button, no Item Tool");
        T.Check(Of(true, true, false, "lua") == "Inventory,Sense,Item Tool", "a plugin window titled Lua takes the place of the engine's");
        foreach (string none in new[] { "Chat", "Radar", "Status", "Log", "Mini Remote", "Tracker", "Vision" })
            T.Check(!Of(false, true, true).Split(',').Contains(none), none + " has no button (no face here, or its plugin isn't running)");
        string withTracker = string.Join(",", RynthCore.HostUi.HostBar.EnginePanels(true, true, false, _ => false, rynthTracker: true));
        T.Eq(withTracker, "Lua,Tracker,Inventory,Sense,Item Tool", "RynthTracker running: the Tracker gets its button (the engine's face, linked)");
        T.Check(RynthCore.HostUi.HostDashboard.EngineCommand("/rc tracker") != null, "and /rc tracker is the host's");
        string withNav = string.Join(",", RynthCore.HostUi.HostBar.EnginePanels(true, true, false, _ => false, rynthNav: true));
        T.Eq(withNav, "Lua,Inventory,Sense,Item Tool,RynthNav", "RynthNav running: its panel gets a button");
    }

    // /ls and /lifestone are the retail client's own commands, with '/' or '@'; ACE has none of them.
    private static void LifestoneRoute()
    {
        static RynthCore.Headless.Host.Actions.ChatRouteKind Kind(string s) => RynthCore.Headless.Host.Actions.ChatLineRouter.Route(s).Kind;
        foreach (string s in new[] { "/ls", "/lifestone", "/LS", "@ls", "@lifestone", " /ls " })
            T.Eq(Kind(s), RynthCore.Headless.Host.Actions.ChatRouteKind.Lifestone, $"'{s}' recalls to the lifestone");
        foreach (string s in new[] { "ls", "@lsx", "/lsx", "@telepoi Holtburg" })
            T.Eq(Kind(s), RynthCore.Headless.Host.Actions.ChatRouteKind.Say, $"'{s}' is said");
    }

    private static void OptionalPlugins()
    {
        T.Eq(AdapterPlugins.Name(@"C:\x\RynthCore.Plugin.RynthSort.dll"), "RynthSort", "a plugin's name drops RynthCore.Plugin.");
        T.Eq(AdapterPlugins.Name("Other.dll"), "Other", "another file keeps its name");

        string me = typeof(Program).Assembly.Location;
        var log = new List<string>();
        var server = new AdapterServer(new AdapterServerOptions
        {
            Plugins = new List<string> { me },
            OptionalPlugins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Extra"] = me, ["Needy"] = me },
            PluginNeeds = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) { ["Needy"] = new[] { "draw3d" } },
            DiscoveryPath = PortFile,
            CommandPrefixes = new[] { "/ra" },
            Log = log.Add,
            PluginLog = _ => { },
        });
        int Loaded() => log.Count(l => l.Contains(": loaded", StringComparison.Ordinal));
        try
        {
            using (LinkClient plain = Connect(new Recorder()))
            {
                T.Check(Until(() => plain.Ready && Loaded() == 1, () => { server.Tick(); plain.Poll(); }), "a client that asks for nothing is ready");
                T.Eq(string.Join(",", plain.Plugins), "AdapterTests", "it gets only the plugin every client gets");
                T.Eq(string.Join(",", plain.OptionalPlugins.OrderBy(n => n)), "Extra,Needy", "and hears which it could ask for");
            }
            int before = Loaded();
            using (LinkClient asking = LinkClient.Connect(new Recorder(), "AdapterTests", "testaccount", "", Array.Empty<string>(), PortFile,
                       new[] { "extra", "Needy", "Nope" }))
            {
                T.Check(Until(() => asking.Ready && Loaded() == before + 2, () => { server.Tick(); asking.Poll(); }), "a client that asks is ready");
                T.Eq(string.Join(",", asking.Plugins), "AdapterTests,Extra", "it gets what it asked for, any case");
                T.Check(log.Any(l => l.Contains("Needy: needs draw3d", StringComparison.Ordinal)), "not one whose needs it doesn't offer, and the log says why");
                T.Check(log.Any(l => l.Contains("Nope: not offered here", StringComparison.Ordinal)), "nor one this Rynth doesn't have");
            }
            before = Loaded();
            using (LinkClient able = LinkClient.Connect(new Recorder(), "AdapterTests", "testaccount", "", new[] { "draw3d" }, PortFile, new[] { "Needy" }))
            {
                T.Check(Until(() => able.Ready && Loaded() == before + 2, () => { server.Tick(); able.Poll(); }), "a client that offers the need is ready");
                T.Eq(string.Join(",", able.Plugins), "AdapterTests,Needy", "it gets the plugin that needs it");
            }
        }
        finally
        {
            server.Dispose();
        }
    }

    /// <summary>"/rynth off NAME" stops a plugin for the account, now and at the next connection; "/rynth on NAME" starts it.</summary>
    private static void PluginSwitch()
    {
        // A plugin's name is its file's: a copy of this test plugin beside it, named Extra.
        string me = typeof(Program).Assembly.Location;
        string extra = Path.Combine(Path.GetDirectoryName(me)!, "Extra.dll");
        File.Copy(me, extra, overwrite: true);
        string file = Path.Combine(Path.GetTempPath(), $"rynth-switch-{Environment.ProcessId}.json");
        File.Delete(file);
        var log = new List<string>();
        var server = new AdapterServer(new AdapterServerOptions
        {
            Plugins = new List<string> { me },
            OptionalPlugins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Extra"] = extra },
            Switches = new PluginSwitches(file),
            DiscoveryPath = PortFile,
            CommandPrefixes = new[] { "/ra" },
            Log = log.Add,
            PluginLog = log.Add,
        });
        int Count(string text) => log.Count(l => l.Contains(text, StringComparison.Ordinal));
        try
        {
            var first = new Recorder();
            using (LinkClient c = LinkClient.Connect(first, "AdapterTests", "testaccount", "", Array.Empty<string>(), PortFile, new[] { "Extra" }))
            {
                T.Check(Until(() => c.Ready && Count(": loaded") == 2, () => { server.Tick(); c.Poll(); }), "a client asking for Extra is ready");
                T.Check(c.CommandPrefixes.Contains("/rynth"), "the client is told /rynth is Rynth's");
                T.Check(c.TryCommand("/rynth"), "/rynth is passed");
                T.Check(Until(() => first.Printed.Any(l => l.Contains("Extra (on)")), () => { server.Tick(); c.Poll(); }), "/rynth lists the plugins, on or off");
                T.Check(c.TryCommand("/rynth off extra"), "/rynth off extra is passed");
                T.Check(Until(() => Count("stopped Extra") == 1, () => { server.Tick(); c.Poll(); }), "Extra stops at once");
                T.Check(Until(() => first.Printed.Any(l => l.Contains("Extra is off")), () => { server.Tick(); c.Poll(); }), "and the player is told");
                T.Check(c.TryCommand("/rynth off Nope"), "/rynth off Nope is passed");
                T.Check(Until(() => first.Printed.Any(l => l.Contains("Nope isn't one")), () => { server.Tick(); c.Poll(); }), "a name it doesn't run is refused");
            }
            T.Check(new PluginSwitches(file).IsOff("testaccount", "EXTRA"), "the switch is saved for the account");
            T.Check(!new PluginSwitches(file).IsOff("someoneelse", "Extra"), "and only for that account");

            int loaded = Count(": loaded");
            var second = new Recorder();
            using (LinkClient c = LinkClient.Connect(second, "AdapterTests", "testaccount", "", Array.Empty<string>(), PortFile, new[] { "Extra" }))
            {
                T.Check(Until(() => c.Ready && Count(": loaded") == loaded + 1, () => { server.Tick(); c.Poll(); }), "the next connection is ready");
                T.Eq(string.Join(",", c.Plugins), "AdapterTests", "Extra stays off though the client asks for it");
                T.Check(Count("Extra: turned off by the player") == 1, "the log says why");
                T.Check(c.TryCommand("/rynth on Extra"), "/rynth on Extra is passed");
                T.Check(Until(() => Count(": loaded") == loaded + 2, () => { server.Tick(); c.Poll(); }), "Extra starts again");
            }
            T.Check(!new PluginSwitches(file).IsOff("testaccount", "Extra"), "and the switch is cleared");

            // A plugin the host offers but the client doesn't ask for: /rynth on starts it, for this account from then on.
            loaded = Count(": loaded");
            var third = new Recorder();
            using (LinkClient c = LinkClient.Connect(third, "AdapterTests", "other", "", Array.Empty<string>(), PortFile, Array.Empty<string>()))
            {
                T.Check(Until(() => c.Ready && Count(": loaded") == loaded + 1, () => { server.Tick(); c.Poll(); }), "a client asking for nothing gets only AdapterTests");
                T.Check(c.TryCommand("/rynth"), "/rynth is passed");
                T.Check(Until(() => third.Printed.Any(l => l.Contains("Also offered here: Extra")), () => { server.Tick(); c.Poll(); }), "/rynth names what else is offered");
                T.Check(c.TryCommand("/rynth on Extra"), "/rynth on Extra is passed");
                T.Check(Until(() => Count(": loaded") == loaded + 2, () => { server.Tick(); c.Poll(); }), "Extra starts though the client didn't ask");
            }
            T.Check(new PluginSwitches(file).Added("other").SequenceEqual(new[] { "Extra" }), "it is saved as turned on for that account");
            loaded = Count(": loaded");
            using (LinkClient c = LinkClient.Connect(new Recorder(), "AdapterTests", "other", "", Array.Empty<string>(), PortFile, Array.Empty<string>()))
            {
                T.Check(Until(() => c.Ready && Count(": loaded") == loaded + 2, () => { server.Tick(); c.Poll(); }), "the next connection starts it at once");
                T.Eq(string.Join(",", c.Plugins), "AdapterTests,Extra", "and the client is told it runs");
            }
            using (LinkClient c = LinkClient.Connect(new Recorder(), "AdapterTests", "other", "", Array.Empty<string>(), PortFile, Array.Empty<string>()))
            {
                T.Check(Until(() => c.Ready, () => { server.Tick(); c.Poll(); }), "another connection is ready");
                T.Check(c.TryCommand("/rynth off Extra"), "/rynth off Extra is passed");
                T.Check(Until(() => Count("stopped Extra") == 2, () => { server.Tick(); c.Poll(); }), "Extra stops");
            }
            T.Check(new PluginSwitches(file).Added("other").Count == 0, "and is no longer turned on for that account");
        }
        finally
        {
            server.Dispose();
            File.Delete(file);
            try { File.Delete(extra); } catch (IOException) { } catch (UnauthorizedAccessException) { }   // still loaded: the next run overwrites it
        }
    }

    /// <summary>
    /// A window dragged near another's edge jumps to it; dropped there it is linked and follows the other; dragged away
    /// it lets go. Alt drags freely. The bar takes the windows dropped against it. In a real ImGui frame (the mouse state).
    /// </summary>
    private static void WindowsSnap()
    {
        IntPtr previous = ImGuiNET.ImGui.GetCurrentContext();
        IntPtr context = ImGuiNET.ImGui.CreateContext();
        ImGuiNET.ImGui.SetCurrentContext(context);
        try
        {
            ImGuiNET.ImGuiIOPtr io = ImGuiNET.ImGui.GetIO();
            unsafe { io.NativePtr->IniFilename = null; }
            io.DisplaySize = new Vector2(1000, 800);
            io.ConfigInputTrickleEventQueue = false;   // the button and Alt in the same frame
            io.Fonts.AddFontDefault();
            io.Fonts.GetTexDataAsRGBA32(out IntPtr _, out int _, out int _);
            var snap = new RynthCore.HostUi.HostSnap();
            Vector2 a = new(100, 100), aSize = new(200, 100), b = new(400, 100), bSize = new(100, 100);
            void Frame(bool down, bool alt, Action body)
            {
                io.AddMouseButtonEvent(0, down);
                io.AddKeyEvent(ImGuiNET.ImGuiKey.ModAlt, alt);
                io.DeltaTime = 1 / 60f;
                ImGuiNET.ImGui.NewFrame();
                snap.BeginFrame(1f);
                try { body(); }
                finally { snap.EndFrame(); ImGuiNET.ImGui.EndFrame(); }
            }
            void Report() { snap.Report("A", a, aSize); snap.Report("B", b, bSize); }

            Frame(false, false, Report);
            Frame(true, false, () => { snap.Report("A", a, aSize); b = snap.Drag("B", b, bSize, new Vector2(-95, 3), io.DisplaySize); snap.Report("B", b, bSize); });
            T.Eq(b, new Vector2(300, 100), "dragged within reach of A's right edge, B jumps to it (and lines up with its top)");
            T.Check(RynthCore.HostUi.HostSnap.Current == null, "outside a frame there is no current snapper");
            Frame(false, false, Report);
            T.Eq(snap.ParentOf("B") ?? "", "A", "dropped there, B is linked to A");
            a = new Vector2(150, 300);
            Vector2 follow = default;
            Frame(false, false, () => { snap.Report("A", a, aSize); snap.TryFollow("B", bSize, out follow); });
            T.Eq(follow, new Vector2(350, 300), "A moved: B follows it");
            b = follow;

            Frame(true, false, () => { Report(); b = snap.Drag("B", b, bSize, new Vector2(200, 200), io.DisplaySize); snap.Report("B", b, bSize); });
            Frame(false, false, Report);
            T.Check(snap.ParentOf("B") == null, "dragged away, B lets go of A");

            b = new Vector2(600, 100);
            Frame(false, false, Report);
            Frame(true, true, () => { Report(); b = snap.Drag("B", b, bSize, new Vector2(-245, 200), io.DisplaySize); snap.Report("B", b, bSize); });
            T.Eq(b, new Vector2(355, 300), "with Alt held it goes exactly where it is dragged");
            Frame(false, false, Report);
            T.Check(snap.ParentOf("B") == null, "and isn't linked when dropped");

            // The bar dropped against a free window takes it along.
            Vector2 bar = new(10, 10), barSize = new(140, 24);
            Frame(false, false, () => { Report(); snap.Report(RynthCore.HostUi.HostSnap.BarKey, bar, barSize); });
            Frame(true, false, () =>
            {
                Report();
                bar = snap.Drag(RynthCore.HostUi.HostSnap.BarKey, bar, barSize, new Vector2(144, 262), io.DisplaySize);
                snap.Report(RynthCore.HostUi.HostSnap.BarKey, bar, barSize);
            });
            T.Eq(bar, new Vector2(150, 276), "the bar jumps onto A's top edge, lined up with its left");
            Frame(false, false, () => { Report(); snap.Report(RynthCore.HostUi.HostSnap.BarKey, bar, barSize); });
            T.Eq(snap.ParentOf("A") ?? "", RynthCore.HostUi.HostSnap.BarKey, "A, touched by the bar, now moves with it");
            T.Check(snap.ParentOf(RynthCore.HostUi.HostSnap.BarKey) == null, "the bar is never linked to a window");
        }
        finally
        {
            ImGuiNET.ImGui.SetCurrentContext(previous);
            ImGuiNET.ImGui.DestroyContext(context);
        }
    }

    /// <summary>Each window's corner and gap: over a smaller screen and back, while it takes its size, and between starts.</summary>
    private static void WindowsKeepTheirPlace()
    {
        Vector2 big = new(1920, 1080), small = new(640, 480), size = new(300, 200);
        T.Eq(WindowPlaces.Of(new(1560, 30), size, big), "tr,60,30", "top right: the gap to that corner");
        T.Check(WindowPlaces.At("tr,60,30", size, new(1280, 720), out Vector2 there) && there == new Vector2(920, 30), "the same gap on another screen");
        T.Check(!WindowPlaces.At("tl,900,30", size, small, out _), "a spot off the screen doesn't fit");
        T.Check(!WindowPlaces.At("nonsense", size, big, out _) && !WindowPlaces.At("tl,a,b", size, big, out _), "a line that isn't a place is none");

        File.Delete(WindowPlaces.PlacesFile);
        var places = new WindowPlaces();
        long now = 10_000;
        // One frame of window "w": where it is told to go, else where it was (kept inside the screen, as ImGui does).
        Vector2 Frame(WindowPlaces p, string key, Vector2 screen, Vector2 pos, Vector2 s, bool down = false)
        {
            now += 50;
            p.BeginFrame(screen);
            if (p.Put(key, s, down, now, out Vector2 at)) pos = at;
            pos = Vector2.Clamp(pos, Vector2.Zero, Vector2.Max(Vector2.Zero, screen - s));
            p.Note(key, pos, s, down, now);
            p.SaveIfDue(now);
            return pos;
        }
        Vector2 Frames(WindowPlaces p, string key, Vector2 screen, Vector2 pos, Vector2 s, int n)
        {
            for (int i = 0; i < n; i++) pos = Frame(p, key, screen, pos, s);
            return pos;
        }

        Vector2 w = Frames(places, "w", big, new(100, 100), size, 100);
        T.Eq(w, new Vector2(100, 100), "a window with no place stays where it opened");
        w = Frame(places, "w", big, new(900, 700), size, down: true);   // dragged there
        w = Frames(places, "w", big, w, size, 100);
        w = Frames(places, "w", small, w, size, 40);
        T.Check(w.X <= 340 && w.Y <= 280, "a small screen squeezes it in");
        w = Frames(places, "w", big, w, size, 5);
        T.Eq(w, new Vector2(900, 700), "and it is back where it was when the screen grows");

        // Moved by the player on a screen too small for its place: that is its place now.
        w = Frames(places, "w", small, w, size, 40);
        w = Frame(places, "w", small, new(20, 30), size, down: true);
        w = Frames(places, "w", small, w, size, 100);
        T.Eq(File.ReadAllLines(WindowPlaces.PlacesFile).Single(l => l.StartsWith("w=")), "w=tl,20,30", "dragged while squeezed: saved");

        // Opens small and grows to its content: the gap to the right and the bottom is kept, start after start.
        Vector2 opens = new(200, 50), full = new(400, 300), last = default;
        File.WriteAllText(WindowPlaces.PlacesFile, "grows=br,40,60\n");
        for (int start = 0; start < 3; start++)
        {
            var again = new WindowPlaces();
            last = Frame(again, "grows", big, new(0, 0), opens);
            last = Frames(again, "grows", big, last, full, 120);
        }
        T.Eq(last, big - full - new Vector2(40, 60), "it sits at the same gap after three starts");
        T.Eq(File.ReadAllText(WindowPlaces.PlacesFile).Trim(), "grows=br,40,60", "and its place hasn't drifted");

        // Two clients: each saves what it moved and keeps the other's.
        var one = new WindowPlaces();
        var two = new WindowPlaces();
        Frames(one, "a", big, new(10, 10), size, 120);
        Frames(two, "b", big, new(20, 20), size, 120);
        T.Eq(string.Join(" ", File.ReadAllLines(WindowPlaces.PlacesFile)), "a=tl,10,10 b=tl,20,20 grows=br,40,60", "two clients share the file");
        File.Delete(WindowPlaces.PlacesFile);
    }

    /// <summary>DreamWeave Web's own icons cover the bar's first spot (Awful, 2026-12-28): it stays where the player drags it.</summary>
    private static void BarKeepsItsPlace()
    {
        Vector2 big = new(1920, 1080), small = new(640, 480), two = new(100, 30), all = new(400, 30), folded = new(40, 30);
        long now = 10_000;
        Vector2 pos = default;
        (WindowPlaces Places, BarPlace Bar) Start() { var p = new WindowPlaces(); pos = new(12, 12); return (p, new BarPlace(p)); }
        void Frames((WindowPlaces Places, BarPlace Bar) c, Vector2 screen, Vector2 size, int n = 80, Vector2? drag = null)
        {
            for (int i = 0; i < n; i++)
            {
                now += 50;
                c.Places.BeginFrame(screen);
                if (c.Bar.Next(screen, drag != null, now) is { } at) pos = at;
                if (drag is { } d) pos = d;
                c.Bar.Drawn(pos, size, drag != null, now);
                c.Places.SaveIfDue(now);
            }
        }

        File.Delete(WindowPlaces.PlacesFile);
        var first = Start();
        Frames(first, big, two);
        T.Eq(pos, new Vector2(12, 12), "until it is dragged it sits where it first drew");
        T.Check(!File.Exists(WindowPlaces.PlacesFile), "which isn't saved: nobody chose it");
        Frames(first, big, all);
        Frames(first, big, all, 1, new(1500, 200));
        Frames(first, big, all);
        T.Eq(pos, new Vector2(1500, 200), "it stays where it is dragged");
        Frames(first, big, folded);
        Frames(first, big, all);
        T.Eq(pos, new Vector2(1500, 200), "folding doesn't move it");

        for (int i = 0; i < 3; i++)
        {
            var next = Start();
            Frames(next, big, two);   // few plugins at first
            Frames(next, big, all);
            T.Eq(pos, new Vector2(1500, 200), "at the next start it is there again, and stays as plugins load");
        }

        var shrunk = Start();
        Frames(shrunk, big, all);
        Frames(shrunk, small, all);
        T.Check(pos.X >= 0 && pos.X + all.X <= small.X, $"on a small screen all of it shows ({pos})");
        Frames(shrunk, big, all);
        T.Eq(pos, new Vector2(1500, 200), "and it is back when the screen grows");

        // A plugin more than last time: pushed back on the screen, and not a little further left at every start.
        var wider = Start();
        Frames(wider, big, new(500, 30));
        T.Eq(pos, new Vector2(1420, 200), "a wider bar is pushed back on the screen");
        var after = Start();
        Frames(after, big, all);
        T.Eq(pos, new Vector2(1500, 200), "which doesn't change its place");
        after.Bar.Bring(new(12, 320));
        Frames(after, big, all);
        T.Eq(pos, new Vector2(12, 320), "/rynth bar brings it back");
        var brought = Start();
        Frames(brought, big, all);
        T.Eq(pos, new Vector2(12, 320), "for good");
        File.Delete(WindowPlaces.PlacesFile);
    }

    /// <summary>The same with a client's mouse: dragged by its grip, and still there for the next client of the next host.</summary>
    private static void BarDragged()
    {
        File.Delete(WindowPlaces.PlacesFile);
        for (int start = 0; start < 2; start++)
        {
            (List<byte[]> messages, ClientSession source) = Replay();
            var client = new Recorder();
            var server = NewServer(new List<string>());
            using LinkClient link = Connect(client, "ui");
            void Tick() { server.Tick(); link.Poll(); }
            void For(int ms) { var c = Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Tick(); Thread.Sleep(1); } }
            bool Over(float x, float y) { link.UiMouseMove(x, y); For(250); return client.LastFrame is { WantMouse: true }; }
            try
            {
                T.Check(Until(() => link.Ready, Tick), "connected");
                LogIn(server, link, messages, source, Tick);
                link.UiView(1200, 800, 1f, true);
                T.Check(Until(() => client.LastFrame != null, Tick), "the panels show");
                For(300);
                if (start == 0)
                {
                    T.Check(Over(24, 333) && !Over(724, 633) && !Over(24, 25), "the bar starts at the left edge, clear of the corner");
                    link.UiMouseMove(24, 333);
                    For(100);
                    link.UiMouseButton(0, true);
                    For(100);
                    for (int i = 1; i <= 10; i++) { link.UiMouseMove(24 + 70 * i, 333 + 30 * i); For(40); }
                    link.UiMouseButton(0, false);
                    T.Check(Over(724, 633) && !Over(24, 333), "and goes where its grip is dragged");
                    For(2_500);   // saved two seconds after it moved
                    T.Check(File.ReadAllLines(WindowPlaces.PlacesFile).Any(l => l.StartsWith("bar=")), "its place is saved");
                }
                else
                {
                    T.Check(Over(724, 633) && !Over(24, 333), "at the next start it is where it was left");
                    T.Check(link.TryCommand("/rynth bar"), "/rynth bar is passed");
                    T.Check(Until(() => client.Printed.Any(l => l.Contains("bar is back")), Tick), "and answered");
                    T.Check(Over(24, 333) && !Over(724, 633), "and the bar is back where it started");
                }
            }
            finally { server.Dispose(); }
        }
        File.Delete(WindowPlaces.PlacesFile);
    }

    /// <summary>A server plugin starts on its own world ('*' patterns, no case); the switch file keeps "+" names apart.</summary>
    private static void ServerPluginsAndSwitchFile()
    {
        var servers = new Dictionary<string, AdapterPlugins.ServerInfo>(StringComparer.OrdinalIgnoreCase)
        {
            ["RynthB"] = new("b", new[] { "Bravo", "Bravo Test" }),
            ["RynthA"] = new("a", new[] { "*Alpha*" }),
            ["RynthC"] = new("c", Array.Empty<string>()),
        };
        T.Eq(string.Join(",", AdapterPlugins.ForWorld("bravo", servers)), "RynthB", "an exact world name, without case");
        T.Eq(string.Join(",", AdapterPlugins.ForWorld("New Alpha Shard", servers)), "RynthA", "a '*' pattern");
        T.Eq(AdapterPlugins.ForWorld("Bravo2", servers).Count, 0, "no partial matches without '*'");
        T.Eq(AdapterPlugins.ForWorld("", servers).Count, 0, "no world: none");
        T.Check(AdapterPlugins.WorldMatches(" Bravo ", new[] { "bravo" }), "spaces around the name don't count");

        string file = Path.Combine(Path.GetTempPath(), $"rynth-switch-file-{Environment.ProcessId}.json");
        try
        {
            File.WriteAllText(file, """{ "acct": ["RynthSort", "+EhRadar"], "old": ["Extra"] }""");
            var s = new PluginSwitches(file);
            T.Check(s.IsOff("acct", "RynthSort") && !s.IsOff("acct", "EhRadar") && !s.IsOff("acct", "+EhRadar"), "a '+' name isn't a plugin turned off");
            T.Check(s.Added("acct").SequenceEqual(new[] { "RynthRadar" }) && s.Added("old").Count == 0,
                "it is one turned on, under its new name (EhRadar is RynthRadar since 2026.12.19.2)");
            T.Check(s.SetAdded("old", "RynthLua", true) && !s.SetAdded("old", "RynthLua", true), "turning one on changes once");
            var again = new PluginSwitches(file);
            T.Check(again.IsOff("old", "Extra") && again.Added("old").SequenceEqual(new[] { "RynthLua" }), "both kinds are saved");
            T.Check(again.Added("acct").SequenceEqual(new[] { "RynthRadar" }) && again.IsOff("acct", "RynthSort"), "the other account's untouched");
            T.Check(System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(file))!["old"].Contains("+RynthLua"), "written as \"+Name\"");
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static byte[] Frame(byte type, byte[] body)
    {
        var f = new byte[5 + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(f, (uint)(body.Length + 1));
        f[4] = type;
        body.CopyTo(f, 5);
        return f;
    }

    /// <summary>The engine's Items, Monsters and Skills faces, opened by the dashboard's titles, draw with no plugin loaded.</summary>
    private static void HostWindows()
    {
        if (!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "segoeui.ttf")))
        {
            T.Info("skipped: the engine's fonts need Windows' own (Segoe UI)");
            return;
        }
        var said = new List<string>();
        Action<string> before = RynthCore.HostUi.HostBridge.Log;
        IntPtr context = ImGuiNET.ImGui.CreateContext();
        IntPtr previous = ImGuiNET.ImGui.GetCurrentContext();
        ImGuiNET.ImGui.SetCurrentContext(context);
        try
        {
            RynthCore.HostUi.HostBridge.Log = said.Add;
            ImGuiNET.ImGuiIOPtr io = ImGuiNET.ImGui.GetIO();
            unsafe { io.NativePtr->IniFilename = null; }   // no imgui.ini left in the working folder
            io.DisplaySize = new System.Numerics.Vector2(1600, 900);
            io.DeltaTime = 1 / 30f;
            RynthCore.HostUi.HostDashboard.Start();
            RynthCore.HostUi.HostDashboard.BuildFonts(io, 1f, RemoteUi.MaxFontBytes);
            int Vertices()
            {
                int n = 0;
                for (int i = 0; i < 5; i++)
                {
                    RynthCore.HostUi.HostDashboard.Step();
                    ImGuiNET.ImGui.NewFrame();
                    RynthCore.HostUi.HostDashboard.BeginFrame();
                    RynthCore.HostUi.HostDashboard.EndFrame();
                    ImGuiNET.ImGui.Render();
                    n = ImGuiNET.ImGui.GetDrawData().TotalVtxCount;
                }
                return n;
            }
            int none = Vertices();
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Items", 1), 1, "the dashboard's Items button opens Items");
            int items = Vertices();
            T.Check(items > none, $"and it draws ({none} vertices before, {items} after)");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Monsters", 1), 1, "its Monsters button opens Monsters");
            int monsters = Vertices();
            T.Check(monsters > items, $"and it draws ({monsters} vertices)");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Monster Detail", 1), 1, "Monster Detail opens");
            int detail = Vertices();
            T.Check(detail > monsters, "and it draws");
            // Skills: the engine's face, waiting for a character (none here).
            T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc skills"), "", "/rc skills is answered");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Skills", -1), 1, "and opens Skills");
            T.Check(Vertices() > detail, "and it draws");
            T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc skills hide"), "", "/rc skills hide is answered");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Skills", -1), 0, "and closes it");
            T.Check(RynthCore.HostUi.HostDashboard.EngineCommand("/rc skills sideways")?.StartsWith("Usage", StringComparison.Ordinal) == true,
                "/rc skills with a word it doesn't take says how");
            // RynthOracle's hand-off for its Skills / Attributes / Progress tabs.
            T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc oracle-skills attrs"), "", "/rc oracle-skills attrs is answered");
            T.Eq(RynthCore.Engine.ImGuiBackend.Panels.OracleSkillsEmbed.ActiveTab, 1, "Oracle's window embeds Attributes");
            T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc oracle-skills off"), "", "/rc oracle-skills off");
            T.Eq(RynthCore.Engine.ImGuiBackend.Panels.OracleSkillsEmbed.ActiveTab, -1, "embeds nothing");
            T.Check(RynthCore.HostUi.HostDashboard.EngineCommand("/rc oracle-skills sideways")?.StartsWith("Usage", StringComparison.Ordinal) == true,
                "a tab it doesn't know says how");
            RynthCore.Engine.ImGuiBackend.Panels.OracleSkillsEmbed.Shutdown();
            // Inventory: the engine's face, with no character (an empty view).
            int beforeInventory = Vertices();
            T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc inv"), "", "/rc inv is answered");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Inventory", -1), 1, "and opens Inventory");
            T.Check(Vertices() > beforeInventory, "and it draws");
            T.Check(RynthCore.HostUi.HostDashboard.EngineCommand("/rc inv ac")?.Contains("AC's own inventory", StringComparison.Ordinal) == true,
                "/rc inv ac says AC's own bags are the game client's");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Inventory", -1), 0, "and closed the window, as the engine does");
            // Item Count and Item Tool: the engine's faces, waiting for a character and for RynthAi.
            int beforeTools = Vertices();
            T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc itemcount"), "", "/rc itemcount is answered");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Item Count", -1), 1, "and opens Item Count");
            int itemCount = Vertices();
            T.Check(itemCount > beforeTools, "and it draws");
            T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc itemtool"), "", "/rc itemtool is answered");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Item Tool", -1), 1, "and opens Item Tool");
            T.Check(Vertices() > itemCount, "and it draws");
            T.Check(RynthCore.Engine.UI.Data.UiSources.ItemTool.Current == null, "Item Tool has nothing from RynthAi (not loaded)");
            int beforeBar = Vertices();
            T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc spellbar"), "", "/rc spellbar is answered");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Spell Bar", -1), 1, "and opens the Spell Bar");
            T.Check(Vertices() > beforeBar, "and it draws");
            T.Check(RynthCore.HostUi.HostDashboard.EngineCommand("/rc spellbar status")?.Contains("Log in first", StringComparison.Ordinal) == true,
                "/rc spellbar status: no character, no favourites");
            int beforeLua = Vertices();
            T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc lua"), "", "/rc lua is answered");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Lua", -1), 1, "and opens Lua");
            T.Check(Vertices() > beforeLua, "and it draws (\"RynthLua not connected\")");
            T.Check(RynthCore.Engine.UI.Data.UiSources.Lua.Current == null, "Lua has nothing from RynthLua (not loaded)");
            // Sense: the engine's face, with nobody in the world.
            int beforeSense = Vertices();
            T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc sense"), "", "/rc sense is answered");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Sense", -1), 1, "and opens Sense");
            T.Check(Vertices() > beforeSense, "and it draws");
            T.Check(RynthCore.HostUi.HostDashboard.EngineCommand("/rc sense sideways")?.StartsWith("Usage", StringComparison.Ordinal) == true
                || !RynthCore.Engine.UI.Data.SenseStore.Loaded, "/rc sense with a word it doesn't take says how");
            // RynthNav: the engine's face, waiting for the plugin; its Map button is RynthRadar's switch here.
            int beforeNav = Vertices();
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("RynthNav", 1), 1, "RynthNav opens");
            T.Check(Vertices() > beforeNav, "and it draws");
            Action<string> commandBefore = RynthCore.HostUi.HostBridge.RunCommand;
            var ran = new List<string>();
            try
            {
                RynthCore.HostUi.HostBridge.RunCommand = ran.Add;
                RynthCore.HostUi.HostDashboard.PanelOpen("World Map", 1);
                Vertices();
                T.Eq(string.Join(",", ran), "/radar", "the World Map runs /radar, once");
                T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("World Map", -1), 0, "and is closed again, ready for the next click");
            }
            finally { RynthCore.HostUi.HostBridge.RunCommand = commandBefore; }
            string? threw = said.FirstOrDefault(l => l.Contains(" threw ", StringComparison.Ordinal));
            T.Check(threw == null, $"none of them threw ({threw})");
            foreach (string title in new[] { "Sense", "Items", "Monsters", "Monster Detail", "Skills", "Inventory", "Item Count", "Item Tool", "Spell Bar", "Lua", "RynthNav" })
                RynthCore.HostUi.HostDashboard.PanelOpen(title, 0);
        }
        finally
        {
            RynthCore.HostUi.HostBridge.Log = before;
            ImGuiNET.ImGui.SetCurrentContext(previous);
            ImGuiNET.ImGui.DestroyContext(context);
        }
    }

    private static void Refused(AdapterServer server, List<string> log, string what, byte[] bytes, string reason)
    {
        int mark = log.Count;
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Connect(IPAddress.Loopback, server.Port);
        socket.Send(bytes);
        bool gone = Until(() => log.Skip(mark).Any(l => l.Contains("gone:")), server.Tick);
        T.Check(gone, $"{what}: dropped");
        T.Check(log.Skip(mark).Any(l => l.Contains(reason)), $"{what}: for '{reason}' (log: {string.Join(" | ", log.Skip(mark))})");
        T.Eq(server.Connections.Count, 0, $"{what}: nothing left connected");
    }

    // ── a client playing a character ────────────────────────────────────────

    /// <summary>
    /// A client that offers draw3d gets the plugins' Nav3D shapes (DRAW3D, in the player's landblock, only when
    /// they change, an empty set when they stop) and its CAMERA is what WorldToScreen projects with.
    /// </summary>
    private static void ShapesInTheWorld()
    {
        (List<byte[]> messages, ClientSession source) = Replay();
        var log = new List<string>();
        var client = new Recorder();
        var server = NewServer(log);
        using LinkClient link = Connect(client, "move", "draw3d");
        void Tick() { server.Tick(); link.Poll(); }
        try
        {
            T.Check(Until(() => link.Ready, Tick), "connected");
            LogIn(server, link, messages, source, Tick);
            link.Pose(0xA9B40019, 10f, 20f, 30f, 1f, 0f, 0f, 0f, true);
            T.Check(Until(() => server.Connections[0].Context!.PlayerLandblock == 0xA9B40000u, Tick), "the player is in landblock A9B4");

            Say(link, client, "/ra w2s 0 0 0", "w2s none", Tick);   // no camera yet
            // A camera that is a plain scale: clip = (x/100, z/100, ., 1), so (50, ., 50) is the middle of an 800x600 view.
            var m = new float[16];
            m[0] = 0.01f; m[9] = 0.01f; m[15] = 1f; m[6] = 0.5f;
            link.Camera(0xA9B40019, m, 800, 600);
            Say(link, client, "/ra w2s 50 0 50", "w2s 600 150", Tick);
            // The camera in the landblock to the east: the player's point is 192 m further west in the camera's frame.
            link.Camera(0xAAB40000, m, 800, 600);
            Say(link, client, "/ra w2s 242 0 50", "w2s 600 150", Tick);

            int before = client.Shapes.Count;
            Say(link, client, "/ra shapes 3", "shapes 3", Tick);
            T.Check(Until(() => client.Shapes.Count > before && client.Shapes[^1].Shapes.Count == 3, Tick), "the plugin's three lines reach the client");
            Draw3DData d = client.Shapes[^1];
            T.Eq(d.Landblock, 0xA9B40000u, "in the player's landblock");
            T.Check(d.Shapes.All(s => s.Kind == Frames.ShapeLine && s.Argb == 0xFF00FF00 && s.Values.Length == 7), "as lines, with their colour");
            T.Check(d.Shapes[2].Values.SequenceEqual(new[] { 2f, 1f, 0f, 2f, 1f, 10f, 0.1f }), "with their points and thickness");
            int sets = client.Shapes.Count;
            for (int i = 0; i < 20; i++) { Tick(); Thread.Sleep(5); }
            T.Eq(client.Shapes.Count, sets, "the same set isn't sent again");
            Say(link, client, "/ra shapes 0", "shapes 0", Tick);
            T.Check(Until(() => client.Shapes[^1].Shapes.Count == 0, Tick), "when the plugin stops drawing, an empty set clears them");
        }
        finally
        {
            server.Dispose();
        }
    }

    /// <summary>
    /// A plugin asks where the client's .dat files are (GetClientDataFolder, v103) and gets the folder the client
    /// named in HELLO's datDir, as HostIcons uses it; one without a portal dat isn't taken.
    /// </summary>
    private static void ClientDataFolder()
    {
        string dir = Path.Combine(Path.GetTempPath(), "rynth-datdir-" + Guid.NewGuid().ToString("N")[..8], "Asheron's Call");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "client_portal.dat"), Array.Empty<byte>());
        (List<byte[]> messages, ClientSession source) = Replay();
        var client = new Recorder();
        var server = NewServer(new List<string>());
        using LinkClient link = LinkClient.Connect(client, "AdapterTests", "testaccount", dir, new[] { "move" }, PortFile);
        void Tick() { server.Tick(); link.Poll(); }
        try
        {
            T.Check(Until(() => link.Ready, Tick), "connected");
            LogIn(server, link, messages, source, Tick);
            Say(link, client, "/ra datdir", $"datdir {dir}", Tick);
        }
        finally
        {
            server.Dispose();
            try { Directory.Delete(Path.GetDirectoryName(dir)!, true); } catch { }
        }
    }

    private static void ClientsCharacter()
    {
        (List<byte[]> messages, ClientSession source) = Replay();
        var log = new List<string>();
        var client = new Recorder();
        var server = NewServer(log);
        using LinkClient link = Connect(client, "move", "jump", "select");
        void Tick() { server.Tick(); link.Poll(); }
        try
        {
            T.Check(Until(() => link.Ready, Tick), "connected");
            RemoteSession session = LogIn(server, link, messages, source, Tick);
            var context = server.Connections[0].Context!;

            T.Eq(session.State, SessionState.InWorld, "in the world");
            T.Eq(session.WorldName, "RynthAce", "world name");
            T.Eq(session.World.Player.Id, Me, "player id");
            T.Check(session.World.Objects.Keys.OrderBy(k => k).SequenceEqual(source.World.Objects.Keys.OrderBy(k => k)),
                $"the same objects as a client that was there ({session.World.Objects.Count} / {source.World.Objects.Count})");
            T.Check(session.World.Objects.Values.All(o => source.World.Get(o.Id)?.Name == o.Name), "with the same names");
            T.Eq(server.Connections[0].Plugins!.Plugins.Count(p => !p.Failed), 1, "the plugin is running");

            link.ServerTime(5000);
            link.Pose(0xA9B40019, 10f, 20f, 30f, 1f, 0f, 0f, 0f, true);
            T.Check(Until(() => session.World.PlayerObject?.Position?.X == 10f, Tick), "the client's position is the player's");
            T.Eq(session.World.PlayerObject!.Position!.Value.Cell, 0xA9B40019u, "cell");
            T.Check(Math.Abs(session.ServerTimeNow - 5000) < 5, $"server time ({session.ServerTimeNow:F1})");

            Say(link, client, "/ra ping", $"pong {Me:X8}", Tick);

            // Coordinates clicked in the client's chat point the radar's arrow; nothing goes to the server.
            int sentBefore = client.Actions.Count;
            link.CoordinateClick(43.0, -66.9);
            T.Check(Until(() => client.Printed.Contains("arrow 43.0N 66.9W"), Tick), "a coordinate click reaches the plugins as /radar arrow");
            link.CoordinateClick(double.NaN, 5);
            link.CoordinateClick(5, 1000);
            for (int i = 0; i < 20; i++) Tick();
            T.Eq(client.Printed.Count(x => x.StartsWith("arrow ")), 1, "one that isn't on the map is left out");
            T.Eq(client.Actions.Count, sentBefore, "and the server hears nothing");

            // The player reads these on screen, so none of a list may be dropped.
            Say(link, client, "/ra list", "list three", Tick);
            T.Check(client.Printed.Where(x => x.StartsWith("list ")).SequenceEqual(new[] { "list one", "list two", "list three" }),
                $"every line of a list reaches the client ({string.Join(" | ", client.Printed.Where(x => x.StartsWith("list ")))})");

            const uint thing = Thing;
            Say(link, client, $"/ra use {thing:X}", "use True", Tick);
            T.Check(client.Actions.Any(x => x.Type == 0x0036 && x.Payload.Length == 4 && BinaryPrimitives.ReadUInt32LittleEndian(x.Payload) == thing),
                "using an object asks the client to send Use");

            int busy = context.BusyCount;
            link.OwnAction(0x0036, new byte[4]);
            T.Check(Until(() => context.BusyCount == busy + 1, Tick), "the player's own Use counts as busy");

            Say(link, client, "/ra walk", "walk True", Tick);
            Say(link, client, "/ra face 90", "face True", Tick);
            Say(link, client, "/ra jump", "jump True", Tick);
            // Facing east, W + C: a jump ahead and to the right, whichever way that is on the map.
            Say(link, client, "/ra leap", "leap True", Tick);
            Say(link, client, "/ra stop", "stop True", Tick);
            T.Check(client.Moves.SequenceEqual(new[] { "autorun True", "face 90", "jump", "jump 1 1", "stop" }), $"movement reaches the client ({string.Join(", ", client.Moves)})");

            Say(link, client, $"/ra select {thing:X}", "select True", Tick);
            T.Check(client.Selected.SequenceEqual(new[] { thing }), "Rynth's selection shows in the client");
            link.Selection(Me);
            T.Check(Until(() => context.SelectedId == Me, Tick), "the client's selection reaches Rynth");
            Say(link, client, "/ra selected", $"selected {Me:X8}", Tick);
            T.Eq(client.Selected.Count, 1, "and is not sent back");

            int actions = client.Actions.Count;
            Say(link, client, "/ra", "[Rynth] not a Rynth command: /ra", Tick);
            T.Eq(client.Actions.Count, actions, "a line nobody takes is not sent to the server");

            // Logout and back in on the same connection.
            var logOff = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(logOff, 0xF653);
            link.ServerMessage(logOff);
            T.Check(Until(() => server.Connections[0].Session != session, Tick), "a logout starts a fresh session");
            T.Eq(server.Connections[0].Session!.WorldName, "RynthAce", "which knows the world");
            T.Check(server.Connections[0].Session!.State != SessionState.InWorld, "and is not in it");
            session = LogIn(server, link, messages, source, Tick);
            T.Eq(session.State, SessionState.InWorld, "back in");
            client.Printed.Clear();
            Say(link, client, "/ra ping", $"pong {Me:X8}", Tick);

            // Rynth goes away while the character is running.
            Say(link, client, "/ra walk", "walk True", Tick);
            client.Moves.Clear();
            server.Dispose();
            T.Check(Until(() => !link.Connected, link.Poll), "the client notices");
            link.Poll();
            T.Check(client.Moves.SequenceEqual(new[] { "stop" }), $"and lets go of the keys once ({string.Join(", ", client.Moves)})");
        }
        finally
        {
            server.Dispose();
        }
    }

    private static void NoCapabilities()
    {
        (List<byte[]> messages, ClientSession source) = Replay();
        var client = new Recorder();
        var server = NewServer(new List<string>());
        using LinkClient link = Connect(client);
        void Tick() { server.Tick(); link.Poll(); }
        try
        {
            T.Check(Until(() => link.Ready, Tick), "connected");
            RemoteSession session = LogIn(server, link, messages, source, Tick);
            const uint thing = Thing;
            Say(link, client, "/ra walk", "walk False", Tick);
            Say(link, client, "/ra face 90", "face False", Tick);
            Say(link, client, "/ra jump", "jump False", Tick);
            Say(link, client, "/ra stop", "stop False", Tick);
            Say(link, client, $"/ra select {thing:X}", "select True", Tick);
            Say(link, client, $"/ra use {thing:X}", "use True", Tick);
            T.Eq(client.Moves.Count, 0, "never asked to move");
            T.Eq(client.Selected.Count, 0, "never asked to select");
            T.Check(client.Actions.Count > 0, "game actions still work");
        }
        finally
        {
            server.Dispose();
        }
    }

    // ── protocol 0.4: late attach ───────────────────────────────────────────

    /// <summary>Sends a command and returns the first reply line that starts with <paramref name="prefix"/>.</summary>
    private static string Ask(LinkClient link, Recorder client, string command, string prefix, Action tick)
    {
        int mark = client.Printed.Count;
        link.TryCommand(command);
        T.Check(Until(() => client.Printed.Skip(mark).Any(p => p.StartsWith(prefix, StringComparison.Ordinal)), tick), $"{command}: no answer");
        return client.Printed.Skip(mark).FirstOrDefault(p => p.StartsWith(prefix, StringComparison.Ordinal)) ?? "";
    }

    /// <summary>The number after "name=" in a line like "stats creates=12 logins=1".</summary>
    private static int Field(string line, string name)
    {
        foreach (string part in line.Split(' '))
            if (part.StartsWith(name + "=", StringComparison.Ordinal) && int.TryParse(part.AsSpan(name.Length + 1), out int v)) return v;
        return -1;
    }

    /// <summary>A server chat line (TransientString) the plugin can recognise.</summary>
    private static byte[] HistoryChat()
        => new WireWriter().U32(0xF7B0).U32(Me).U32(0).U32(0x02EB).String16L(TestPlugin.HistoryLine).ToArray();

    private static void SendHistory(LinkClient link, List<byte[]> messages, Action tick)
    {
        foreach (byte[] m in messages)
        {
            link.ServerMessage(m);
            tick();
        }
        link.ServerMessage(HistoryChat());              // a chat line from back then
        link.OwnAction(0x0036, new byte[4]);            // and a use the player did back then
    }

    private static void LateAttach()
    {
        (List<byte[]> messages, ClientSession source) = Replay();
        var log = new List<string>();
        var client = new Recorder();
        var server = NewServer(log);
        using LinkClient link = Connect(client, "replay", "move");
        void Tick() { server.Tick(); link.Poll(); }
        try
        {
            T.Check(Until(() => link.Ready, Tick), "connected");
            T.Check(link.CanReplay, "this Rynth takes replays");

            T.Check(link.ReplayBegin(), "a replay begins");
            T.Check(!link.ReplayBegin(), "and does not begin twice");
            SendHistory(link, messages, Tick);
            T.Check(Until(() => server.Connections[0].Session is { State: SessionState.InWorld } s && s.World.Objects.Count == source.World.Objects.Count, Tick),
                "the history builds the world");
            for (int i = 0; i < 20; i++) Tick();
            RemoteSession session = server.Connections[0].Session!;
            HostContext context = server.Connections[0].Context!;
            T.Eq(context.Events.Drain().Count, 0, "and queues nothing for the plugins");
            T.Eq(context.BusyCount, 0, "a use from the history is not a use in progress");

            link.ReplayEnd();
            string stats = Ask(link, client, "/ra stats", "stats ", Tick);
            T.Eq(Field(stats, "logins"), 1, $"the plugin hears the login once, at the end ({stats})");
            T.Eq(Field(stats, "creates"), session.World.Objects.Count, "and every object once, as at a login");
            T.Check(stats.Contains("history=False"), "and no chat line from the history");
            T.Eq(Field(stats, "up"), 0, "and no busy count");

            link.ServerMessage(HistoryChat());
            stats = Ask(link, client, "/ra stats", "stats ", Tick);
            T.Check(stats.Contains("history=True"), $"the same line live is heard, so the check means something ({stats})");

            T.Check(session.World.Objects.Keys.OrderBy(k => k).SequenceEqual(source.World.Objects.Keys.OrderBy(k => k)),
                "the world is that of a client that was there");
            T.Eq(session.World.Player.Id, Me, "the player is known");
            Say(link, client, "/ra ping", $"pong {Me:X8}", Tick);

            // A replay on a character already in the world starts it over.
            T.Check(link.ReplayBegin(), "another replay on the same connection");
            T.Check(Until(() => server.Connections[0].Session != session, Tick), "starts the character over");
            SendHistory(link, messages, Tick);
            link.ReplayEnd();
            stats = Ask(link, client, "/ra stats", "stats ", Tick);
            RemoteSession again = server.Connections[0].Session!;
            T.Eq(again.State, SessionState.InWorld, "in the world again");
            T.Eq(Field(stats, "logins"), 1, $"the plugins, started over too, hear one login ({stats})");
            T.Eq(Field(stats, "creates"), again.World.Objects.Count, "with every object once");

            // A client that did not offer replay is not offered one.
            var plain = new Recorder();
            using LinkClient plainLink = Connect(plain, "move");
            T.Check(Until(() => plainLink.Ready, () => { server.Tick(); plainLink.Poll(); }), "a client without replay connects");
            T.Check(!plainLink.CanReplay && !plainLink.ReplayBegin(), "and can't begin one");
        }
        finally
        {
            server.Dispose();
        }
    }

    private static void ReplayThatNeverEnds()
    {
        (List<byte[]> messages, ClientSession source) = Replay();
        var log = new List<string>();
        var client = new Recorder();
        var server = NewServer(log, replayTimeoutMs: 400);
        using LinkClient link = Connect(client, "replay");
        void Tick() { server.Tick(); link.Poll(); }
        try
        {
            T.Check(Until(() => link.Ready, Tick), "connected");
            T.Check(link.ReplayBegin(), "a replay begins");
            SendHistory(link, messages, Tick);
            T.Check(Until(() => log.Any(l => l.Contains("replay took too long")), Tick), "and is ended for a client that never ends it");
            string stats = Ask(link, client, "/ra stats", "stats ", Tick);
            T.Eq(Field(stats, "logins"), 1, $"the plugins hear the login ({stats})");
            T.Check(stats.Contains("history=False"), "not the history");
            link.ServerMessage(HistoryChat());
            stats = Ask(link, client, "/ra stats", "stats ", Tick);
            T.Check(stats.Contains("history=True"), "and live traffic reaches them again");
        }
        finally
        {
            server.Dispose();
        }
    }

    // ── protocol 0.4: action results ────────────────────────────────────────

    private static void ActionResults()
    {
        (List<byte[]> messages, ClientSession source) = Replay();
        var client = new Recorder();
        var server = NewServer(new List<string>());
        using LinkClient link = Connect(client, "action_results");
        void Tick() { server.Tick(); link.Poll(); }
        try
        {
            T.Check(Until(() => link.Ready, Tick), "connected");
            RemoteSession session = LogIn(server, link, messages, source, Tick);
            HostContext context = server.Connections[0].Context!;
            int busy = context.BusyCount;
            int errors = context.LastWeenieError.Seq;
            const uint thing = Thing;

            Say(link, client, $"/ra use {thing:X}", "use True", Tick);
            T.Check(client.Actions.Any(x => x.Type == 0x0036), "a tracked action reaches the client as before");
            for (int i = 0; i < 20; i++) Tick();
            T.Eq(context.BusyCount, busy + 1, "accepted: the use stays busy until the server answers");
            T.Eq(context.LastWeenieError.Seq, errors, "and is no error");

            client.Answer = (ActionStatus.Busy, 0);
            Say(link, client, $"/ra use {thing:X}", "use True", Tick);
            T.Check(Until(() => context.LastWeenieError.Seq == errors + 1, Tick), "busy: the client's no is recorded");
            T.Eq(context.BusyCount, busy + 1, "the use that was not started is not left busy");
            T.Eq(context.LastWeenieError.Error, HostContext.ErrYoureTooBusy, "and is the error AC gives for it");
            string last = Ask(link, client, "/ra lasterror", "lasterror ", Tick);
            T.Eq(last, $"lasterror {errors + 1} 1D", "which the plugin reads like a server's");
            string stats = Ask(link, client, "/ra stats", "stats ", Tick);
            T.Check(Field(stats, "up") == 2 && Field(stats, "down") == 1, $"and sees the busy count go up and come back ({stats})");

            client.Answer = (ActionStatus.Refused, 0xB3);
            Say(link, client, $"/ra use {thing:X}", "use True", Tick);
            T.Check(Until(() => context.LastWeenieError.Seq == errors + 2, Tick), "refused: recorded");
            T.Eq(context.LastWeenieError.Error, 0xB3u, "with the client's own code");
            T.Eq(context.BusyCount, busy + 1, "and not left busy");

            client.Answer = (ActionStatus.FailedToSend, 0);
            Say(link, client, $"/ra use {thing:X}", "use True", Tick);
            T.Check(Until(() => context.LastWeenieError.Seq == errors + 3, Tick), "failed to send: recorded");
            T.Eq(context.LastWeenieError.Error, 0u, "with no code when there was none");
            T.Eq(context.BusyCount, busy + 1, "and not left busy");

            client.Answer = (ActionStatus.Refused, 0);
            Say(link, client, "/ra cast 0 1", "cast True", Tick);
            T.Check(Until(() => context.LastWeenieError.Seq == errors + 4, Tick), "a refused cast is recorded");
            T.Eq(context.CastBusyState, 0, "and does not hold the cast gate");

            // Not every action is a use: a refused one that was never busy changes no count.
            int before = context.BusyCount;
            session.Identify(thing);
            T.Check(Until(() => context.LastWeenieError.Seq == errors + 5, Tick), "a refused identify is recorded");
            T.Eq(context.BusyCount, before, "and moves no busy count");

            // An answer for something we didn't ask, or answered twice, is nothing.
            var unknown = new byte[9];
            BinaryPrimitives.WriteUInt32LittleEndian(unknown, 0xDEADBEEF);
            unknown[4] = (byte)ActionStatus.Refused;
            session.Receive(Frames.ActionResult, unknown);
            T.Eq(context.LastWeenieError.Seq, errors + 5, "an answer to nothing we sent is ignored");
        }
        finally
        {
            server.Dispose();
        }
    }

    /// <summary>
    /// DreamWeave Web keeps its own stance over a relog (2026-12-27): after a logout in melee it said melee while the
    /// server and Rynth had peace, so it took each "change to melee" as done and sent nothing, and Rynth never fought.
    /// </summary>
    private static void StaleStance()
    {
        (List<byte[]> messages, _) = Replay();
        long now = 1_000;
        var sent = new List<uint>();   // the stances asked for
        RemoteSession New(int status = 0)
        {
            sent.Clear();
            RemoteSession s = null!;
            s = new RemoteSession((type, body) =>
            {
                if (type != Frames.SendActionTracked || BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(4)) != 0x0053) return;
                sent.Add(BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(8)));
                var answer = new byte[9];
                body.AsSpan(0, 4).CopyTo(answer);
                answer[4] = (byte)status;
                s.Receive(Frames.ActionResult, answer);
            }, new[] { "action_results" }, () => now);
            foreach (byte[] m in messages) s.Receive(Frames.ServerMessage, m);
            Mode(s, 1);
            return s;
        }
        // PrivateUpdatePropertyInt: opcode, sequence, CombatMode (40), value.
        static void Mode(RemoteSession s, int mode)
        {
            var m = new byte[13];
            BinaryPrimitives.WriteUInt32LittleEndian(m, 0x02CD);
            BinaryPrimitives.WriteUInt32LittleEndian(m.AsSpan(5), 40);
            BinaryPrimitives.WriteInt32LittleEndian(m.AsSpan(9), mode);
            s.Receive(Frames.ServerMessage, m);
        }
        void Pass(RemoteSession s, int ms) { for (int i = 0; i < ms; i += 50) { now += 50; s.Tick(); } }
        string Sent() => string.Join(" ", sent);

        RemoteSession stale = New();
        stale.SetCombatMode(2);
        Pass(stale, 2_000);
        stale.SetCombatMode(2);   // the plugin asks again: the wait goes on from the first time
        Pass(stale, 900);
        T.Eq(Sent(), "2 2", "no word from the server for 2.9 s: only waited");
        Pass(stale, 200);
        T.Eq(Sent(), "2 2 1", "after 3 s the client is told the stance the server last gave");
        stale.SetCombatMode(2);
        Mode(stale, 2);
        Pass(stale, 20_000);
        T.Eq(Sent(), "2 2 1 2", "the next change is answered: nothing more");

        RemoteSession silent = New();
        for (int i = 0; i < 10; i++) { silent.SetCombatMode(2); Pass(silent, 2_000); }
        T.Check(sent.Count(m => m == 1) is 1 or 2, $"a server that never answers: at most once in 10 s ({Sent()})");

        RemoteSession normal = New();
        normal.SetCombatMode(2);
        Pass(normal, 500);
        Mode(normal, 2);
        Pass(normal, 10_000);
        T.Eq(Sent(), "2", "an answered change is left alone");

        RemoteSession denied = New();
        denied.SetCombatMode(8);
        Mode(denied, 1);   // no wand: the server says peace
        Pass(denied, 10_000);
        T.Eq(Sent(), "8", "so is one the server turned down");

        RemoteSession refused = New(status: 2);
        refused.SetCombatMode(2);
        Pass(refused, 10_000);
        T.Eq(Sent(), "2", "and one the client refused");

        RemoteSession same = New();
        same.SetCombatMode(1);
        Pass(same, 10_000);
        T.Eq(Sent(), "1", "asking for the stance it has needs no answer");
    }

    // ── the headless client through the socket ──────────────────────────────

    private static void HeadlessClient()
    {
        var log = new List<string>();
        var server = NewServer(log);
        var wire = new Wire();
        var session = wire.Session;
        var lines = new List<string>();
        using var relay = new HeadlessRelay(session, "testaccount", "", PortFile, lines.Add);
        void Tick()
        {
            wire.Now += 20;
            session.Tick();
            relay.Tick();
            server.Tick();
        }
        try
        {
            wire.Replay(() => { relay.Tick(); server.Tick(); });
            T.Check(Until(() => server.Connections.Count == 1 && server.Connections[0].Session?.World.Objects.Count == session.World.Objects.Count
                && server.Connections[0].Session!.State == SessionState.InWorld, Tick), "Rynth followed the login");
            RemoteSession remote = server.Connections[0].Session!;
            T.Check(remote.World.Objects.Keys.OrderBy(k => k).SequenceEqual(session.World.Objects.Keys.OrderBy(k => k)), "same objects");
            T.Check(remote.World.Player.Spells.Count == session.World.Player.Spells.Count, "same spellbook");
            T.Check(Until(() => Math.Abs(remote.ServerTimeNow - session.ServerTimeNow) < 10, Tick), "server time follows");

            void Command(string line, string reply)
            {
                T.Check(Until(() => relay.Rynth.TryCommand(line), Tick), $"{line}: taken");
                T.Check(Until(() => lines.Contains($"[rynth] {reply}"), Tick), $"{line}: {reply} (got {lines.LastOrDefault()})");
            }
            Command("/ra ping", $"pong {Me:X8}");

            const uint thing = Thing;
            int mark = wire.Link.Sent.Count;
            Command($"/ra use {thing:X}", "use True");
            T.Check(Until(() => wire.Actions(mark).Any(x => x.Type == 0x0036), Tick), "the Use goes out on the client's connection");
            // Repeats are retransmissions (the replayed server asks for them again).
            List<uint> numbers = wire.Actions(0).Select(a => a.Sequence).Distinct().OrderBy(n => n).ToList();
            T.Check(numbers.SequenceEqual(Enumerable.Range((int)numbers[0], numbers.Count).Select(n => (uint)n)),
                $"numbered by the client, with no gaps ({string.Join(" ", numbers)})");

            var before = session.World.PlayerObject!.Position!.Value;
            mark = wire.Link.Sent.Count;
            Command("/ra walk", "walk True");
            for (int i = 0; i < 100; i++) Tick();
            var after = session.World.PlayerObject!.Position!.Value;
            float Distance(float ax, float ay, float bx, float by) => MathF.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
            T.Check(Distance(before.X, before.Y, after.X, after.Y) > 1f || before.Cell != after.Cell, $"the character walks ({before.X:F1},{before.Y:F1} -> {after.X:F1},{after.Y:F1})");
            T.Check(wire.Actions(mark).Any(x => x.Type == 0xF61C), "and tells the server");

            Command("/ra stop", "stop True");
            for (int i = 0; i < 10; i++) Tick();
            var stopped = session.World.PlayerObject!.Position!.Value;
            for (int i = 0; i < 20; i++) Tick();
            var later = session.World.PlayerObject!.Position!.Value;
            T.Check(Distance(stopped.X, stopped.Y, later.X, later.Y) < 0.01f, "stops when told");
            T.Check(Until(() => remote.World.PlayerObject?.Position is { } p && Distance(p.X, p.Y, later.X, later.Y) < 0.01f, Tick),
                "and Rynth knows where it stopped");

            Command("/ra face 180", "face True");
            T.Check(Until(() =>
            {
                var p = session.World.PlayerObject!.Position!.Value;
                var want = ClientSession.WithHeading(p, MathF.PI);
                return Math.Abs(p.Qw * want.Qw + p.Qz * want.Qz) > 0.999f;
            }, Tick), "turns to face");
        }
        finally
        {
            server.Dispose();
        }
    }

    // ── panels ──────────────────────────────────────────────────────────────

    /// <summary>The font atlas: one per connection, and never more than one frame holds.</summary>
    private static unsafe void PanelFonts()
    {
        IntPtr NewContext()
        {
            IntPtr c = ImGuiNET.ImGui.CreateContext();
            ImGuiNET.ImGui.SetCurrentContext(c);
            HostDashboard.Start();
            return c;
        }

        // Each connection has its own ImGui context, and the allocator may put its atlas where the last one's
        // was. That must not pass for "already built": ImGui stops the whole process on an empty atlas.
        IntPtr context = NewContext();
        ImGuiNET.ImGuiIOPtr io = ImGuiNET.ImGui.GetIO();
        T.Check(HostDashboard.FontsDue(io, 1f), "a new connection needs its fonts built");
        HostDashboard.BuildFonts(io, 1f, RemoteUi.MaxFontBytes);
        T.Check(!HostDashboard.FontsDue(io, 1f), "once");
        HostDashboard.Start();   // the next connection, its atlas at the same address
        T.Check(HostDashboard.FontsDue(io, 1f), "the next connection's are built too, wherever its atlas is");
        float normal = ImGuiFonts.Get(UiFont.Ui11).FontSize;

        foreach (float scale in new[] { 1f, 1.25f, 1.35f, 1.5f, 2f, 2.42f, 4f })
        {
            HostDashboard.BuildFonts(io, scale, RemoteUi.MaxFontBytes);
            long bytes = (long)io.Fonts.TexWidth * io.Fonts.TexHeight * 4;
            T.Check(bytes > 0 && bytes <= RemoteUi.MaxFontBytes, $"at scale {scale} the fonts fit in one frame ({io.Fonts.TexWidth}x{io.Fonts.TexHeight})");
            ImGuiNET.ImFontPtr font = ImGuiFonts.Get(UiFont.Ui11);
            T.Check(Math.Abs(font.FontSize - normal * scale) <= 1f, $"and text keeps its size ({font.FontSize})");
            T.Check(font.FindGlyphNoFallback('A').NativePtr != null && !HostDashboard.FontsDue(io, scale), "with its letters in it, and nothing more to build");
        }
        ImGuiNET.ImGui.DestroyContext(context);
        ImGuiNET.ImGui.SetCurrentContext(IntPtr.Zero);
    }

    private static void Panels()
    {
        (List<byte[]> messages, ClientSession source) = Replay();
        var log = new List<string>();
        var client = new Recorder();
        var server = NewServer(log);
        using LinkClient link = Connect(client, "ui");
        void Tick() { server.Tick(); link.Poll(); }
        void For(int milliseconds)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds)
            {
                Tick();
                Thread.Sleep(1);
            }
        }
        try
        {
            T.Check(Until(() => link.Ready, Tick), "connected");
            LogIn(server, link, messages, source, Tick);
            For(300);
            T.Eq(client.UiFrames.Count, 0, "no picture until the client asks for one");
            T.Eq(client.Textures.Count, 0, "and no texture");

            link.UiView(800, 600, 1f, true);
            T.Check(Until(() => client.LastFrame != null, Tick), "asking for the panels gets a picture");
            T.Check(client.Textures.TryGetValue(RemoteUi.FontTexture, out var font) && font.Width > 0 && font.Rgba.Length == font.Width * font.Height * 4
                && font.Rgba.Any(b => b != 0), "with the font texture first");
            UiFrameData first = client.LastFrame!;
            T.Check(first.Lists.Count > 0 && first.Lists.Sum(l => l.Commands.Length) > 0, "the plugin's window is in it");
            T.Check(first.Lists.All(l => l.Commands.All(c => c.ClipX0 >= 0 && c.ClipY0 >= 0 && c.ClipX1 <= 800.5f && c.ClipY1 <= 600.5f && c.ElemCount % 3 == 0)),
                "every command stays inside the view");
            T.Check(first.Lists.All(l => l.Commands.All(c => c.Texture == RemoteUi.FontTexture)), "and uses a texture the client was given");
            T.Check(!first.WantMouse && !first.WantKeyboard, "the pointer is not over a panel, nothing wants the keys");

            var picture = new UiRaster(800, 600);
            picture.Draw(first, client.Textures);
            if (Environment.GetEnvironmentVariable("RYNTH_ADAPTER_UI_PNG") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                picture.Save(Path.Combine(dir, "panels-test.png"));
            }
            var (windowR, windowG, windowB) = picture.At(250, 110);
            T.Check(!(windowR == 0x30 && windowG == 0x30 && windowB == 0x30), "the window is painted at 100,100");
            T.Eq(picture.At(500, 400), ((byte)0x30, (byte)0x30, (byte)0x30), "and nothing is painted elsewhere");
            T.Check(picture.At(180, 155) != picture.At(250, 110), "the button is painted differently from the window");

            // Over the panel it wants the pointer; away from it, it doesn't.
            int before = client.UiFrames.Count;
            link.UiMouseMove(180, 155);
            T.Check(Until(() => client.UiFrames.Count > before && client.LastFrame!.WantMouse, Tick), "the pointer over a panel is wanted");
            link.UiMouseMove(600, 500);
            T.Check(Until(() => client.LastFrame is { WantMouse: false }, Tick), "and not when it leaves");

            // A click goes through to the plugin's button.
            link.UiMouseMove(180, 155);
            For(100);
            link.UiMouseButton(0, true);
            For(100);
            link.UiMouseButton(0, false);
            T.Check(Until(() => client.Printed.Contains("pressed 1"), Tick), $"a click on the button reaches the plugin ({string.Join(" | ", client.Printed.TakeLast(3))})");
            link.UiMouseMove(600, 500);
            For(150);
            var after = new UiRaster(800, 600);
            after.Draw(client.LastFrame!, client.Textures);
            T.Check(!after.Pixels.AsSpan().SequenceEqual(picture.Pixels), "and the panel shows it");

            // 2026-12-15: a window of the client's own on top of the button. The client says the pointer is away
            // (UiMouseAway, no button): the panel stops wanting it, and a click there doesn't reach the button.
            link.UiMouseMove(180, 155);
            T.Check(Until(() => client.LastFrame is { WantMouse: true }, Tick), "over the panel again: wanted");
            link.UiMouseAway();
            T.Check(Until(() => client.LastFrame is { WantMouse: false }, Tick), "the client's own window on top: not wanted");
            link.UiMouseButton(0, true);
            For(100);
            link.UiMouseButton(0, false);
            For(300);
            T.Check(!client.Printed.Contains("pressed 2"), "a button press with the pointer away reaches nothing");
            link.UiMouseMove(600, 500);
            For(150);

            // A picture from the plugin's own pixels (API v104): sent once, before the frame that draws it, and the
            // client is told to drop it when the plugin lets it go.
            T.Check(link.TryCommand("/ra picture on"), "asking the plugin for a picture");
            T.Check(Until(() => client.Printed.Contains("picture True True"), Tick), $"the host makes it ({string.Join(" | ", client.Printed.TakeLast(2))})");
            T.Check(Until(() => client.Textures.Any(t => t.Key != RemoteUi.FontTexture && t.Value.Width == 8 && t.Value.Height == 8), Tick), "its pixels reach the client");
            ulong pictureId = client.Textures.FirstOrDefault(t => t.Key != RemoteUi.FontTexture && t.Value.Width == 8).Key;
            T.Check(Until(() => client.LastFrame!.Lists.Any(l => l.Commands.Any(c => c.Texture == pictureId)), Tick), "and a frame draws them");
            var withPicture = new UiRaster(800, 600);
            withPicture.Draw(client.LastFrame!, client.Textures);
            T.Eq(withPicture.At(340, 130), ((byte)250, (byte)40, (byte)10), "in the plugin's own colours");
            T.Check(link.TryCommand("/ra picture off"), "and to let it go");
            T.Check(Until(() => !client.Textures.ContainsKey(pictureId), Tick), "the client is told to drop it");
            For(100);
            T.Check(client.LastFrame!.Lists.All(l => l.Commands.All(c => client.Textures.ContainsKey(c.Texture))), "and no frame uses it any more");

            // Nothing changed, nothing sent.
            For(100);
            int quiet = client.UiFrames.Count;
            For(400);
            T.Eq(client.UiFrames.Count, quiet, "a panel that has not changed is not sent again");

            // A sharp display: the fonts are bigger than a frame at that scale, and the link must live.
            client.Textures.Clear();
            link.UiView(1600, 1200, 2.42f, true);
            T.Check(Until(() => client.Textures.ContainsKey(RemoteUi.FontTexture), Tick) && link.Ready, "a view at scale 2.42 gets its fonts, and the link stays up");
            link.UiView(800, 600, 1f, true);
            For(300);

            // Hiding stops it; showing again brings the picture back.
            link.UiView(800, 600, 1f, false);
            For(200);
            int hidden = client.UiFrames.Count;
            link.UiMouseMove(180, 155);
            For(300);
            T.Eq(client.UiFrames.Count, hidden, "hidden panels send nothing");
            link.UiView(800, 600, 1f, true);
            T.Check(Until(() => client.UiFrames.Count > hidden, Tick), "and showing them again sends the picture");
        }
        finally
        {
            server.Dispose();
        }

        // A client that did not offer "ui" gets no panels, whatever it asks.
        var plain = new Recorder();
        var other = NewServer(new List<string>());
        using LinkClient plainLink = Connect(plain, "move");
        try
        {
            T.Check(Until(() => plainLink.Ready, () => { other.Tick(); plainLink.Poll(); }), "a client without panels connects");
            plainLink.UiView(800, 600, 1f, true);
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 300)
            {
                other.Tick();
                plainLink.Poll();
                Thread.Sleep(1);
            }
            T.Check(plain.UiFrames.Count == 0 && plain.Textures.Count == 0, "and is sent nothing");
        }
        finally
        {
            other.Dispose();
        }
    }

    /// <summary>
    /// The engine's Skills face in a client's panels, with the captured character: its numbers are the
    /// world model's (the same reads the plugin API's GetTrainingInfo makes), the dat's skill and XP
    /// tables when this machine has the client's dats, and a raise from it goes out as the client's game action.
    /// </summary>
    private static void SkillsWindow()
    {
        if (!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "segoeui.ttf")))
        {
            T.Info("skipped: the engine's fonts need Windows' own (Segoe UI)");
            return;
        }
        (List<byte[]> messages, ClientSession source) = Replay();
        var log = new List<string>();
        var client = new Recorder();
        var server = NewServer(log);
        using LinkClient link = Connect(client, "ui");
        void Tick() { server.Tick(); link.Poll(); }
        void For(int milliseconds)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds)
            {
                Tick();
                Thread.Sleep(1);
            }
        }
        void Save(string name)
        {
            if (Environment.GetEnvironmentVariable("RYNTH_ADAPTER_UI_PNG") is not { Length: > 0 } dir || client.LastFrame == null) return;
            var picture = new UiRaster(1280, 1000);
            picture.Draw(client.LastFrame, client.Textures);
            Directory.CreateDirectory(dir);
            picture.Save(Path.Combine(dir, name));
        }
        try
        {
            T.Check(Until(() => link.Ready, Tick), "connected");
            RemoteSession session = LogIn(server, link, messages, source, Tick);
            HostContext context = server.Connections[0].Context!;
            link.UiView(1280, 1000, 1f, true);
            T.Check(Until(() => client.LastFrame != null, Tick), "the panels are drawn");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Skills", 1), 1, "Skills opens");
            For(1500);
            RynthCore.Engine.Compatibility.PlayerProgress? snap = RynthCore.Engine.Compatibility.PlayerProgressHooks.Current;
            T.Check(snap != null && snap.PlayerId == Me, "the panel has the character's numbers");
            if (snap != null)
            {
                WorldObject me = session.World.PlayerObject!;
                T.Eq(snap.Level, me.Ints.TryGetValue(25, out int level) ? level : 0, "its level");
                T.Eq(snap.TotalXp, me.Int64s.TryGetValue(1, out long total) ? total : 0, "its total XP");
                T.Eq(Enumerable.Range(1, 54).Count(i => snap.SkillInTable[i]), session.World.Player.SkillTable.Count, "its skills");
                RynthCore.Headless.Messages.SkillInfo md = session.World.Player.SkillTable[6];
                T.Eq(snap.SkillRanks[6], (uint)md.Ranks, "Melee Defense's ranks");
                T.Eq(snap.SkillBuffed[6], context.Sheet().SkillBuffed(md), "and its buffed level, as the character sheet has it");
                T.Eq(snap.AttrBase[1], session.World.Player.BaseAttribute(1), "Strength's base");
                T.Eq(snap.VitalBuffed[1], context.PlayerMaxVital(1), "the health maximum");
                T.Info($"the panel's character: level {snap.Level}, {snap.SkillCredits} credits, {snap.UnassignedXp:N0} unassigned XP, {snap.BuffCount} stat buffs");
            }
            if (RynthCore.Headless.Dat.DatFile.FindAcFolder() is { } ac)
            {
                var tables = RynthCore.Engine.ImGuiBackend.Panels.SkillDat.Tables;
                T.Check(tables != null && tables.Skills.Count > 30 && tables.AttributeXp.Length > 100,
                    $"the skill and XP tables from {ac} ({RynthCore.Engine.ImGuiBackend.Panels.SkillDat.Status})");
            }
            else T.Info("no AC install here: the panel waits for the skill names");
            int frames = client.UiFrames.Count;
            For(600);
            Save("skills-window.png");
            RynthCore.Engine.ImGuiBackend.Panels.SkillsFace.RequestTab(1);
            For(800);
            T.Check(client.UiFrames.Count > frames, "the Attributes & Vitals tab is drawn");
            Save("skills-attributes.png");

            // A raise from the panel goes out through rynth-host's training send, as the client's game action.
            int mark = client.Actions.Count;
            T.Check(RynthCore.Engine.Compatibility.PlayerTraining.Available, "raising is available");
            T.Check(RynthCore.Engine.Compatibility.PlayerTraining.Raise(RynthCore.Engine.Compatibility.PlayerTraining.TrainKind.Attribute, 5, 1234, defer: true),
                "the panel's raise (Focus, 1234 XP) is sent");
            T.Check(Until(() => client.Actions.Count > mark, Tick), "the client is asked to send it");
            var raise = client.Actions.Skip(mark).FirstOrDefault();
            T.Check(raise.Type == 0x0045 && raise.Payload?.Length == 8 && BinaryPrimitives.ReadUInt32LittleEndian(raise.Payload) == 5
                && BinaryPrimitives.ReadUInt32LittleEndian(raise.Payload.AsSpan(4)) == 1234, "as RaiseAttribute 0x0045 (Focus, 1234)");
            T.Check(!RynthCore.Engine.Compatibility.PlayerTraining.Raise(RynthCore.Engine.Compatibility.PlayerTraining.TrainKind.Vital, 2, 10),
                "a vital that isn't a maximum isn't sent");
            RynthCore.HostUi.HostDashboard.PanelOpen("Skills", 0);
            string? threw = log.FirstOrDefault(l => l.Contains(" threw ", StringComparison.Ordinal));
            T.Check(threw == null, $"nothing threw ({threw})");
        }
        finally
        {
            server.Dispose();
        }
    }

    /// <summary>
    /// The engine's Inventory face in a client's panels, with the captured character: InventoryModel's view
    /// is the world's items (main pack, side packs in the server's order, worn), and an item action from it
    /// goes out as the client's game action, one at a time.
    /// </summary>
    /// <summary>
    /// The engine's fonts are static and built into the drawing client's atlas. ImGui allocates a new context's
    /// atlas where the last destroyed one was, so a client that connected after another had gone took the freed
    /// atlas's fonts as built, never built its own, and the stock cimgui's "Font Atlas not built" assert stopped the
    /// process (a crash, or a hang on the assert's message box): AdapterTests failed now and then (2026-12-15).
    /// </summary>
    /// <summary>
    /// rynth-host ships RynthCore's x64 cimgui (scripts\Build-Cimgui.ps1 -Arch x64), not ImGui.NET's: that one opens a
    /// C runtime message box on a failed IM_ASSERT, which hangs a host nobody watches. A failed check here must return
    /// and be counted in the ring buffer the host logs from. (With the stock DLL this test would hang on the box.)
    /// </summary>
    private static unsafe void FailedImGuiCheck()
    {
        IntPtr context = ImGuiNET.ImGui.CreateContext();
        ImGuiNET.ImGui.SetCurrentContext(context);
        try
        {
            RynthCore.HostUi.HostCimgui.Check();
            T.Check(RynthCore.HostUi.HostCimgui.Ours, $"cimgui.dll is RynthCore's build ({RynthCore.HostUi.HostCimgui.Found})");
            if (!RynthCore.HostUi.HostCimgui.Ours) return;
            IntPtr module = System.Runtime.InteropServices.NativeLibrary.Load("cimgui.dll", typeof(Program).Assembly, null);
            var count = (delegate* unmanaged[Cdecl]<int>)System.Runtime.InteropServices.NativeLibrary.GetExport(module, "RynthImGui_GetAssertCount");
            int before = count();
            ImGuiNET.ImGui.PopStyleVar();   // nothing pushed: ImGui's "PopStyleVar() too many times" check fails, then recovers
            T.Check(count() == before + 1, $"the failed check was recorded and the call returned ({before} -> {count()})");
        }
        finally
        {
            ImGuiNET.ImGui.SetCurrentContext(IntPtr.Zero);
            ImGuiNET.ImGui.DestroyContext(context);
        }
    }

    private static unsafe void FontsDontOutliveTheirContext()
    {
        if (!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "segoeui.ttf")))
        {
            T.Info("skipped: the engine's fonts need Windows' own (Segoe UI)");
            return;
        }
        RynthCore.HostUi.HostDashboard.Start();
        IntPtr first = ImGuiNET.ImGui.CreateContext();
        ImGuiNET.ImGui.SetCurrentContext(first);
        ImGuiNET.ImGuiIOPtr io = ImGuiNET.ImGui.GetIO();
        IntPtr firstAtlas = (IntPtr)io.Fonts.NativePtr;
        RynthCore.HostUi.HostDashboard.BuildFonts(io, 1f);
        T.Check(!RynthCore.HostUi.HostDashboard.FontsDue(io, 1f), "built: not due again in the same context");
        RynthCore.HostUi.HostDashboard.AtlasGone(firstAtlas);
        // An atlas at the gone one's address, as ImGui very often allocates the next context's (this one stands in
        // for it): without AtlasGone the host took the fonts as built and ImGui asserted "Font Atlas not built".
        T.Check(RynthCore.HostUi.HostDashboard.FontsDue(io, 1f), "an atlas at a gone client's address is built again");
        ImGuiNET.ImGui.SetCurrentContext(IntPtr.Zero);
        ImGuiNET.ImGui.DestroyContext(first);

        IntPtr second = ImGuiNET.ImGui.CreateContext();
        ImGuiNET.ImGui.SetCurrentContext(second);
        io = ImGuiNET.ImGui.GetIO();
        if ((IntPtr)io.Fonts.NativePtr == firstAtlas) T.Info("the new context's atlas is at the old one's address (the case this guards)");
        T.Check(RynthCore.HostUi.HostDashboard.FontsDue(io, 1f), "the next client builds its own fonts");
        RynthCore.HostUi.HostDashboard.AtlasGone((IntPtr)io.Fonts.NativePtr);
        ImGuiNET.ImGui.SetCurrentContext(IntPtr.Zero);
        ImGuiNET.ImGui.DestroyContext(second);
    }

    private static void InventoryWindow()
    {
        if (!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "segoeui.ttf")))
        {
            T.Info("skipped: the engine's fonts need Windows' own (Segoe UI)");
            return;
        }
        (List<byte[]> messages, ClientSession source) = Replay();
        var log = new List<string>();
        var client = new Recorder();
        var server = NewServer(log);
        using LinkClient link = Connect(client, "ui");
        void Tick() { server.Tick(); link.Poll(); }
        void For(int milliseconds)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds)
            {
                Tick();
                Thread.Sleep(1);
            }
        }
        void Save(string name)
        {
            if (Environment.GetEnvironmentVariable("RYNTH_ADAPTER_UI_PNG") is not { Length: > 0 } dir || client.LastFrame == null) return;
            var picture = new UiRaster(1280, 1000);
            picture.Draw(client.LastFrame, client.Textures);
            Directory.CreateDirectory(dir);
            picture.Save(Path.Combine(dir, name));
        }
        try
        {
            T.Check(Until(() => link.Ready, Tick), "connected");
            RemoteSession session = LogIn(server, link, messages, source, Tick);
            link.UiView(1280, 1000, 1f, true);
            T.Check(Until(() => client.LastFrame != null, Tick), "the panels are drawn");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Inventory", 1), 1, "Inventory opens");
            For(1500);
            RynthCore.Engine.Compatibility.InventoryView view = RynthCore.Engine.Compatibility.InventoryModel.Current;
            T.Eq(view.PlayerId, Me, "the panel has the character's items");
            WorldState world = session.World;
            List<WorldObject> carried = world.Inventory().ToList();
            var sidePacks = carried.Where(o => o.ContainerId == Me && o.WielderId == 0 && (o.Desc.ItemsCapacity ?? 0) > 0).ToList();
            var worn = carried.Where(o => o.WielderId == Me).ToList();
            int inPacks = carried.Count(o => o.WielderId == 0 && (o.Desc.ItemsCapacity ?? 0) == 0
                && (o.ContainerId == Me || sidePacks.Any(p => p.Id == o.ContainerId)));
            T.Eq(view.Packs.Length, 1 + sidePacks.Count, $"the main pack and the {sidePacks.Count} side packs");
            T.Eq(view.Worn.Length, worn.Count, $"what the character wears ({worn.Count})");
            T.Eq(view.ItemCount, inPacks, $"the items in the packs ({inPacks})");
            T.Check(view.Packs.Skip(1).All(p => sidePacks.Any(s => s.Id == p.Id && p.Items.Length == world.Contents(s.Id).Count())),
                "each side pack's items");
            if (InventoryOrder.TryGetOrder(Me, true, out uint[] column) && column.Length > 0)
                T.Check(view.Packs.Skip(1).Select(p => p.Id).SequenceEqual(column.Where(id => sidePacks.Any(s => s.Id == id))),
                    "the side packs in the server's order (its login list)");
            else T.Check(false, "the login's pack order was read (InventoryOrder)");
            WorldObject me = world.PlayerObject!;
            if (me.Ints.TryGetValue(5, out int burden)) T.Eq(view.Burden, burden, "burden");
            if (me.Ints.TryGetValue(20, out int coins)) T.Eq(view.Pyreals, (long)coins, "pyreals");
            T.Check(view.BurdenCapacity > 0, $"carrying capacity from Strength ({view.BurdenCapacity:N0}, {view.BurdenText})");
            T.Info($"the panel: {view.ItemCount} items in {view.Packs.Length} packs, {view.Worn.Length} worn, {view.PyrealText} pyreals, burden {view.BurdenText}");
            Save("inventory-window.png");

            // Item Count: its lists are kept per character (item_huds.txt, read only here) and its counts are
            // the Inventory view's, every stack with the name summed.
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Item Count", 1), 1, "Item Count opens");
            For(600);
            T.Check(RynthCore.Engine.UI.Data.ItemHudStore.HasCharacter, "it knows the character its list is for");
            T.Check(RynthCore.Engine.UI.Data.ItemHudStore.CharacterKey.EndsWith("/" + world.PlayerObject!.Name, StringComparison.Ordinal)
                && RynthCore.Engine.UI.Data.ItemHudStore.CharacterKey.StartsWith(session.WorldName, StringComparison.Ordinal),
                "keyed <world>/<character>");
            var hud = new RynthCore.Engine.UI.Data.HudItemCache().Get(view);
            var stacked = carried.Where(o => o.StackSize > 1).GroupBy(o => o.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (stacked != null)
                T.Eq(RynthCore.Engine.UI.Data.ItemHudMath.Count(hud, stacked.Key), stacked.Sum(o => (long)o.StackSize),
                    $"the count for a stacked item is its stacks summed ({stacked.Count()} stack(s))");
            Save("item-count.png");
            RynthCore.HostUi.HostDashboard.PanelOpen("Item Count", 0);

            // Item actions from the panel. A move into a full pack of the character's own is refused before
            // anything is sent (as the engine's helper refuses it); a move into a pack with room goes out as
            // the client's game action.
            RynthCore.Engine.Compatibility.InventoryPack? full = view.Packs.Skip(1).FirstOrDefault(p => p.Used >= p.Capacity);
            RynthCore.Engine.Compatibility.InventoryPack? pack = view.Packs.FirstOrDefault(p => p.Used < p.Capacity);
            RynthCore.Engine.Compatibility.InventoryItem? item = view.Packs.Where(p => p != pack && p != full).SelectMany(p => p.Items)
                .FirstOrDefault(i => !i.RequiresPackSlot && !i.IsPack);
            if (full != null && item != null && item.Container != full.Id)
            {
                int before = client.Actions.Count;
                T.Check(RynthCore.Engine.Compatibility.InventoryModel.Request(new RynthCore.Engine.Compatibility.InventoryRequest
                {
                    Kind = RynthCore.Engine.Compatibility.InventoryActionKind.Move, ItemId = item.Id, TargetId = full.Id,
                    ItemName = item.Name, TargetName = full.Name,
                }, out _), "the panel asks to move an item into a full pack");
                T.Check(Until(() => RynthCore.Engine.Compatibility.InventoryModel.LastResult?.Text.Contains("is full", StringComparison.Ordinal) == true, Tick),
                    $"which ends at once: {RynthCore.Engine.Compatibility.InventoryModel.LastResult?.Text}");
                T.Eq(client.Actions.Count, before, "and sends nothing");
            }
            T.Check(item != null && pack != null, $"a pack with room ({pack?.Name} {pack?.FillText}) and an item from another");
            if (item != null && pack != null)
            {
                int mark = client.Actions.Count;
                T.Check(RynthCore.Engine.Compatibility.InventoryModel.Request(new RynthCore.Engine.Compatibility.InventoryRequest
                {
                    Kind = RynthCore.Engine.Compatibility.InventoryActionKind.Move, ItemId = item.Id, TargetId = pack.Id,
                    ItemName = item.Name, TargetName = pack.Name,
                }, out string why), $"the panel asks to move the item there ({why})");
                T.Check(Until(() => client.Actions.Count > mark, Tick), $"the client is asked to send it ({RynthCore.Engine.Compatibility.InventoryModel.LastResult?.Text})");
                var move = client.Actions.Skip(mark).FirstOrDefault();
                T.Check(move.Type == 0x0019 && move.Payload?.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian(move.Payload) == item.Id
                    && BinaryPrimitives.ReadUInt32LittleEndian(move.Payload.AsSpan(4)) == pack.Id, "as PutItemInContainer 0x0019 (the item, the pack)");
                For(300);
                T.Check(RynthCore.Engine.Compatibility.InventoryModel.Pending is { WaitingForGame: false },
                    $"the status row waits for the server ({RynthCore.Engine.Compatibility.InventoryModel.Pending?.Label})");
                T.Check(!RynthCore.Engine.Compatibility.InventoryModel.Request(new RynthCore.Engine.Compatibility.InventoryRequest
                {
                    Kind = RynthCore.Engine.Compatibility.InventoryActionKind.Drop, ItemId = item.Id, ItemName = item.Name,
                }, out string refused), $"a second action meanwhile is refused, never queued ({refused})");
                Save("inventory-moving.png");
            }
            RynthCore.HostUi.HostDashboard.PanelOpen("Inventory", 0);

            // The Spell Bar: the server's favourites (its PlayerDescription), and a click casts as AC's bar does.
            HostContext context = server.Connections[0].Context!;
            List<uint>[] sent = world.Player.Description!.SpellBars;
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Spell Bar", 1), 1, "the Spell Bar opens");
            For(600);
            uint[][]? tabs = RynthCore.Engine.Compatibility.AcSpellFavorites.Tabs;
            T.Check(tabs != null && tabs.Length == 8 && Enumerable.Range(0, 8).All(i => tabs[i].SequenceEqual(sent[i])),
                $"its eight tabs are the login's favourites ({string.Join("/", sent.Select(t => t.Count))})");
            T.Check(RynthCore.HostUi.HostDashboard.EngineCommand("/rc spellbar status")?.Contains("open", StringComparison.Ordinal) == true,
                "/rc spellbar status describes them");
            Save("spell-bar.png");
            uint[] favourites = sent.SelectMany(t => t).Distinct().ToArray();
            if (context.Spells != null && favourites.Length > 0)
            {
                uint self = favourites.FirstOrDefault(s => context.Spells.Get(s) is { SelfTargeted: true });
                uint other = favourites.FirstOrDefault(s => context.Spells.Get(s) is { SelfTargeted: false });
                T.Info($"the spell bar: {favourites.Length} favourites; casts checked with spell {self} (on yourself) and {other} (on others)");
                if (self != 0)
                {
                    int mark = client.Actions.Count;
                    T.Check(RynthCore.Engine.Compatibility.AcMainThreadQueue.EnqueueCast(0, self), $"a click on a spell cast on yourself ({self})");
                    T.Check(Until(() => client.Actions.Count > mark, Tick), "is sent");
                    var cast = client.Actions.Skip(mark).FirstOrDefault();
                    T.Check(cast.Type == 0x0048 && cast.Payload?.Length == 4 && BinaryPrimitives.ReadUInt32LittleEndian(cast.Payload) == self,
                        "as CastUntargeted 0x0048");
                }
                if (other != 0)
                {
                    context.ActSetSelected(0);
                    int mark = client.Actions.Count, printed = client.Printed.Count;
                    T.Check(RynthCore.Engine.Compatibility.AcMainThreadQueue.EnqueueCast(0, other), $"a click on a spell cast on others ({other}), nothing selected");
                    T.Check(Until(() => client.Printed.Skip(printed).Any(l => l.Contains("select a suitable target", StringComparison.Ordinal)), Tick),
                        "says to select a target, as AC does");
                    T.Eq(client.Actions.Count, mark, "and sends nothing");
                    WorldObject? creature = world.Objects.Values.FirstOrDefault(o => o.IsCreature && o.Id != Me);
                    if (creature != null)
                    {
                        context.ActSetSelected(creature.Id);
                        mark = client.Actions.Count;
                        T.Check(RynthCore.Engine.Compatibility.AcMainThreadQueue.EnqueueCast(0, other), "with a creature selected");
                        T.Check(Until(() => client.Actions.Skip(mark).Any(a => a.Type == 0x004A), Tick), "it is sent");
                        var cast = client.Actions.Skip(mark).First(a => a.Type == 0x004A);
                        T.Check(BinaryPrimitives.ReadUInt32LittleEndian(cast.Payload) == creature.Id
                            && BinaryPrimitives.ReadUInt32LittleEndian(cast.Payload.AsSpan(4)) == other, "as CastTargeted 0x004A on the selected creature");
                    }
                }
            }
            else T.Info("no portal dat spell table here: the spell bar's casts aren't checked");
            RynthCore.HostUi.HostDashboard.PanelOpen("Spell Bar", 0);
            string? threw = log.FirstOrDefault(l => l.Contains(" threw ", StringComparison.Ordinal));
            T.Check(threw == null, $"nothing threw ({threw})");
        }
        finally
        {
            server.Dispose();
        }
    }

    /// <summary>
    /// The engine's Sense face in a client's panels: the rows are the world's objects that carry a watched name and
    /// stand somewhere (never what is carried or worn), with the distance and direction from the character; a click
    /// selects; a match that appears later is told in the player's chat; compact has no frame and lets the mouse through.
    /// </summary>
    private static void SenseWindow()
    {
        if (!File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "segoeui.ttf")))
        {
            T.Info("skipped: the engine's fonts need Windows' own (Segoe UI)");
            return;
        }
        (List<byte[]> messages, ClientSession source) = Replay();
        var log = new List<string>();
        var client = new Recorder();
        var server = NewServer(log);
        using LinkClient link = Connect(client, "ui");
        void Tick() { server.Tick(); link.Poll(); }
        void For(int milliseconds)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds)
            {
                Tick();
                Thread.Sleep(1);
            }
        }
        void Save(string name)
        {
            if (Environment.GetEnvironmentVariable("RYNTH_ADAPTER_UI_PNG") is not { Length: > 0 } dir || client.LastFrame == null) return;
            var picture = new UiRaster(1280, 1000);
            picture.Draw(client.LastFrame, client.Textures);
            Directory.CreateDirectory(dir);
            picture.Save(Path.Combine(dir, name));
        }
        static RynthCore.Engine.UI.Data.SenseView View() =>
            RynthCore.Engine.UI.Data.UiSources.Sense.Current?.Value ?? RynthCore.Engine.UI.Data.SenseView.Empty;
        try
        {
            T.Check(Until(() => link.Ready, Tick), "connected");
            RemoteSession session = LogIn(server, link, messages, source, Tick);
            HostContext context = server.Connections[0].Context!;
            WorldState world = session.World;
            link.UiView(1280, 1000, 1f, true);
            T.Check(Until(() => client.LastFrame != null, Tick), "the panels are drawn");
            T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Sense", 1), 1, "Sense opens");
            T.Check(Until(() => RynthCore.Engine.UI.Data.SenseStore.Loaded, Tick), "its list is read");
            T.Check(RynthCore.Engine.UI.Data.SenseStore.Terms.Any(t => t.Text == "Seeded name" && !t.Enabled),
                "with no list of RynthHost's own yet, it starts from the game's");

            // Everything with a letter in its name: what stands around, not what is carried or worn.
            var around = world.Objects.Values.Where(o => o.Id != Me && o.Desc.Id != 0 && o.Name.Length > 0
                && o.ContainerId == 0 && o.WielderId == 0 && o.Position is { Cell: > 0xFFFF }).ToList();
            var carried = world.Inventory().Where(o => o.Name.Length > 0).ToList();
            T.Check(around.Count > 0 && carried.Count > 0, $"the capture has objects around ({around.Count}) and carried ones ({carried.Count})");
            T.Check(RynthCore.Engine.UI.Data.SenseStore.Add("*", out string added), $"a term for everything ({added})");
            T.Check(Until(() => View().Rows.Length > 0, Tick), $"matches show ({View().Status})");
            For(600);
            RynthCore.Engine.UI.Data.SenseRow[] rows = View().Rows;
            T.Check(rows.Select(r => r.Id).ToHashSet().SetEquals(around.Select(o => o.Id)), $"exactly what stands around ({rows.Length} rows, {around.Count} objects)");
            T.Check(!rows.Any(r => r.Id == Me || carried.Any(o => o.Id == r.Id)), "not the character, and nothing it carries");
            WorldPosition here = world.PlayerObject!.Position!.Value;
            var wrong = rows.Where(r => r.Measured && world.Get(r.Id)!.Position is { } p
                && MathF.Abs(r.Distance - Geometry.Distance(here, p)) > 0.6f).ToList();
            T.Check(rows.Any(r => r.Measured) && wrong.Count == 0, $"with their distance ({string.Join(", ", rows.Take(3).Select(r => r.Name + " " + r.DistanceText + " " + r.CompassText))})");
            T.Check(rows.Zip(rows.Skip(1)).All(p => p.First.Distance <= p.Second.Distance), "nearest first");
            RynthCore.Engine.UI.Data.SenseRow? east = rows.FirstOrDefault(r => r.Measured && r.Distance > 3 && world.Get(r.Id)!.Position!.Value.Landblock == here.Landblock);
            if (east != null)
            {
                WorldPosition p = world.Get(east.Id)!.Position!.Value;
                float bearing = (MathF.Atan2(p.X - here.X, p.Y - here.Y) * 180f / MathF.PI + 360f) % 360f;
                T.Check(MathF.Abs(bearing - east.Bearing) < 0.5f, $"and their direction (0 = north, clockwise): {east.Name} {east.Bearing:0}");
            }
            T.Check(RynthCore.Engine.Compatibility.PlayerPhysicsHooks.TryGetPlayerCompassSnapshot(out float facing)
                && MathF.Abs(facing - RynthCore.Headless.Host.Objects.ObjectProps.Heading(here.Qw, here.Qz)) < 0.01f, $"the arrows turn with the character's compass heading ({facing:0})");
            foreach (RynthCore.Engine.UI.Data.SenseRow r in rows)
            {
                WorldObject o = world.Get(r.Id)!;
                bool monster = RynthCore.Headless.Host.Objects.ObjectProps.IsAttackable(o, world.PlayerObject);
                if (o.IsCreature && (o.Desc.DescriptionFlags & 0x2008) == 0)
                    T.Check(r.Kind == (monster ? RynthCore.Engine.UI.Data.SenseKind.Monster : RynthCore.Engine.UI.Data.SenseKind.Npc), $"{r.Name} is {r.Kind}");
            }
            Save("sense-window.png");

            // A click selects the object in the game; the crosshair adds its exact name.
            uint pick = rows[0].Id;
            T.Check(RynthCore.Engine.Compatibility.AcMainThreadQueue.EnqueueOverlaySelect(pick), "a click on a row");
            T.Eq(context.SelectedId, pick, "selects the object");
            T.Check(RynthCore.HostUi.HostDashboard.EngineCommand("/rc sense addselected")?.Contains(rows[0].Name, StringComparison.Ordinal) == true,
                "/rc sense addselected adds its name");
            T.Check(RynthCore.Engine.UI.Data.SenseStore.Terms.Any(t => t.Text == rows[0].Name && t.Exact), "as an exact term");

            // A match that appears while watching is told in chat: the server creates an object the scan hasn't seen.
            byte[]? create = messages.LastOrDefault(m => m.Length > 8 && BinaryPrimitives.ReadUInt32LittleEndian(m) == 0xF745
                && BinaryPrimitives.ReadUInt32LittleEndian(m.AsSpan(4)) == pick);
            T.Check(create != null, "the capture has its CreateObject");
            RynthCore.Engine.UI.Data.SenseStore.SetAlerts(chat: true, beep: false);
            if (create != null)
            {
                string name = rows[0].Name;
                world.ForgetObject(pick);
                T.Check(Until(() => View().Rows.All(r => r.Id != pick), Tick), "gone from the world, gone from the list");
                RynthCore.HostUi.HostDashboard.PanelOpen("Sense", 0);
                For(700);
                int printed = client.Printed.Count;
                link.ServerMessage(create);
                T.Check(Until(() => client.Printed.Skip(printed).Any(l => l.Contains("Sense: " + name, StringComparison.Ordinal)), Tick),
                    $"back again, with the panel closed: a line in the player's chat ({string.Join(" | ", client.Printed.Skip(printed))})");
                RynthCore.HostUi.HostDashboard.PanelOpen("Sense", 1);
            }
            RynthCore.Engine.UI.Data.SenseStore.SetAlerts(chat: false, beep: false);

            // An import from a file that isn't there answers in chat, from the file thread.
            int said = client.Printed.Count;
            string missing = Path.Combine(Dir, "No  Such Folder", "patterns.txt");
            T.Check(RynthCore.HostUi.HostDashboard.EngineCommand("/rc sense import " + missing)?.StartsWith("Sense: reading", StringComparison.Ordinal) == true, "/rc sense import FILE");
            T.Check(Until(() => client.Printed.Skip(said).Any(l => l.StartsWith("[RynthHost] Sense:", StringComparison.Ordinal) && l.Contains(missing, StringComparison.Ordinal)), Tick),
                $"says the file isn't there, its path as typed ({string.Join(" | ", client.Printed.Skip(said))})");

            // Compact: no frame, only the rows; the mouse goes to the game beside them.
            var full = new UiRaster(1280, 1000);
            For(300);
            full.Draw(client.LastFrame!, client.Textures);
            T.Check(RynthCore.HostUi.HostDashboard.EngineCommand("/rc sense compact on")?.Contains("ompact", StringComparison.Ordinal) == true, "/rc sense compact on");
            T.Eq(RynthCore.Engine.UI.Data.SenseStore.Layout, RynthCore.Engine.UI.Data.SenseLayoutMode.Compact, "the look changes");
            For(500);
            var small = new UiRaster(1280, 1000);
            small.Draw(client.LastFrame!, client.Textures);
            Save("sense-compact.png");
            T.Check(Painted(small) < Painted(full) * 0.6, $"compact paints much less: no frame or background ({Painted(small)} of {Painted(full)} pixels)");
            link.UiMouseMove(1200, 950);
            T.Check(Until(() => client.LastFrame is { WantMouse: false }, Tick), "and beside it the mouse is the game's");
            context.ActSetSelected(0);
            link.UiMouseMove(120, 297);
            T.Check(Until(() => client.LastFrame is { WantMouse: true }, Tick), "over a row it is the list's");
            For(150);
            link.UiMouseButton(0, true);
            For(100);
            link.UiMouseButton(0, false);
            T.Check(Until(() => context.SelectedId != 0, Tick) && View().Rows.Any(r => r.Id == context.SelectedId),
                $"and a click there selects that object ({world.Get(context.SelectedId)?.Name})");
            link.UiMouseMove(1200, 950);
            T.Check(Until(() => client.LastFrame is { WantMouse: false }, Tick), "and gives the mouse back when it leaves");
            T.Check(RynthCore.HostUi.HostDashboard.EngineCommand("/rc sense compact off") != null
                && RynthCore.Engine.UI.Data.SenseStore.Layout == RynthCore.Engine.UI.Data.SenseLayoutMode.Full, "/rc sense compact off");

            // The list is RynthHost's own file; the game's is left alone.
            string own = Path.Combine(Dir, "sense.txt");
            T.Check(Until(() => File.Exists(own) && File.ReadAllText(own) is { } text && text.Contains("term=1|*", StringComparison.Ordinal) && text.Contains("view=full", StringComparison.Ordinal), Tick),
                "the list is saved in RynthHost's folder");
            T.Check(!File.ReadAllText(RynthCore.Engine.UI.Data.SenseStore.SeedFile!).Contains('*'), "and the game's list isn't written");

            // What the other panels read of the same world: the Ranges drawer tells a monster from an item.
            WorldObject item = carried[0];
            T.Check(RynthCore.Engine.Compatibility.ClientObjectHooks.TryGetSnapshotPwdInfo(item.Id, out _, out uint inPack, out uint worn)
                && (inPack != 0 || worn != 0), "a carried item's container or wielder is known");
            RynthCore.HostUi.HostDashboard.PanelOpen("Sense", 0);
            RynthCore.Engine.UI.Data.SenseStore.Clear();
            string? threw = log.FirstOrDefault(l => l.Contains(" threw ", StringComparison.Ordinal));
            T.Check(threw == null, $"nothing threw ({threw})");
        }
        finally
        {
            server.Dispose();
        }

        static int Painted(UiRaster picture)
        {
            int n = 0;
            for (int y = 0; y < 1000; y += 2)
                for (int x = 0; x < 1280; x += 2)
                    if (picture.At(x, y) != ((byte)0x30, (byte)0x30, (byte)0x30)) n++;
            return n;
        }
    }

    // ── a real plugin ───────────────────────────────────────────────────────

    private static void RealPlugin(string path)
    {
        var log = new List<string>();
        var server = NewServer(log, path);
        var wire = new Wire();
        var session = wire.Session;
        var lines = new List<string>();
        using var relay = new HeadlessRelay(session, "testaccount", "", PortFile, lines.Add, new[] { "move", "jump", "ui" });
        UiFrameData? lastFrame = null;
        int frames = 0;
        var textures = new Dictionary<ulong, (int Width, int Height, byte[] Rgba)>();
        var frameLog = new List<string>();
        relay.UiFrameReceived += f => { lastFrame = f; frames++; frameLog.Add($"#{f.Sequence}: {f.Lists.Count} list(s), {f.Lists.Sum(l => l.Commands.Length)} command(s), mouse={f.WantMouse}"); };
        relay.UiTextureReceived += (id, w, h, rgba) => textures[id] = (w, h, rgba);
        void Tick()
        {
            wire.Now += 15;
            session.Tick();
            relay.Tick();
            server.Tick();
        }
        void For(int seconds)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                Tick();
                Thread.Sleep(15);
            }
        }
        try
        {
            wire.Replay(() => { relay.Tick(); server.Tick(); });
            For(8);
            var plugin = server.Connections[0].Plugins!.Plugins.FirstOrDefault();
            T.Check(plugin is { Failed: false, Initialized: true }, $"{Path.GetFileName(path)} loaded ({plugin?.FailReason})");
            int mark = wire.Link.Sent.Count;
            foreach (string command in (Environment.GetEnvironmentVariable("RYNTH_ADAPTER_COMMANDS") ?? "/ra help|/ra start").Split('|'))
            {
                T.Check(relay.Rynth.TryCommand(command), $"{command} is passed to Rynth (prefixes: {string.Join(",", relay.Rynth.CommandPrefixes)})");
                For(6);
            }
            For(10);
            T.Check(plugin is { Failed: false }, $"still running ({plugin?.FailReason})");
            T.Check(lines.Count > 0, "it printed to the client");

            // Its own windows, as a client would receive them: the Mini Remote, shown the way a player would.
            T.Check(relay.Rynth.TryCommand("/ra remote show"), "/ra remote show is passed to Rynth");
            For(2);
            relay.Rynth.UiView(1280, 1000, 1f, true);
            For(5);
            T.Check(plugin is { Failed: false }, $"still running after drawing its windows ({plugin?.FailReason})");
            T.Check(frames > 0 && lastFrame != null, $"{Path.GetFileName(path)} drew its windows ({frames} frame(s))");
            foreach (string f in frameLog.Take(3)) T.Info("frame " + f);
            if (lastFrame != null)
            {
                var picture = new UiRaster(1280, 1000);
                picture.Draw(lastFrame, textures);
                T.Check(lastFrame.Lists.Sum(l => l.Commands.Length) > 0 && picture.Drawn() > 10_000, "the Mini Remote is on it");

                // The dashboard: a window RynthAi lists in its manifest (it needs the host's frameless-window slots),
                // open to begin with because it takes the engine dashboard's place.
                RemoteWindows? windows = server.Connections[0].PanelWindows;
                var offered = windows?.Offered ?? new List<(string Title, bool Open)>();
                T.Info("windows offered: " + (offered.Count == 0 ? "none" : string.Join(", ", offered.Select(w => $"{w.Title}{(w.Open ? " (open)" : "")}"))));
                T.Check(offered.Any(w => w.Title == "RynthAi"), "RynthAi lists its dashboard as a window");
                T.Check(offered.Any(w => w.Title == "RynthAi" && w.Open), "and it is open to begin with");
                bool dashboardPainted = false;
                for (int y = 70; y < 290 && !dashboardPainted; y++)
                    for (int x = 20; x < 290 && !dashboardPainted; x++)
                        dashboardPainted = picture.At(x, y) != ((byte)0x30, (byte)0x30, (byte)0x30);
                T.Check(dashboardPainted, "the dashboard is painted on the left of the Mini Remote");
                T.Eq(windows?.PanelOpen("RynthAi", -1) ?? -2, 1, "SetPanelOpen asks: it is open");
                T.Eq(windows?.PanelOpen("RynthAi", 0) ?? -2, 0, "SetPanelOpen closes it");
                T.Eq(windows?.PanelOpen("No such window", 2) ?? -2, -1, "and says so for a window nobody offers");
                windows?.PanelOpen("RynthAi", 1);

                // RynthAi's Meta and Loot Editor windows (moved from the engine, 2026-12-10): offered under the
                // engine panels' titles, closed to begin with (they take panels opened from elsewhere), and
                // they draw once opened, through SetPanelOpen and through /rc.
                T.Check(offered.Any(w => w.Title == "Meta" && !w.Open), "RynthAi lists its Meta window, closed to begin with");
                T.Check(offered.Any(w => w.Title == "Loot Editor" && !w.Open), "and its Loot Editor window, closed too");
                T.Eq(windows?.PanelOpen("Meta", 1) ?? -2, 1, "SetPanelOpen opens the Meta window");
                T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc looteditor"), "", "the host answers /rc looteditor");
                int editorFrames = frames;
                For(12);
                T.Eq(windows?.PanelOpen("Loot Editor", -1) ?? -2, 1, "/rc looteditor opened RynthAi's Loot Editor window");
                T.Check(frames > editorFrames, "frames went out with both editors open");
                T.Check(plugin is { Failed: false }, $"still running with the editors open ({plugin?.FailReason})");
                windows?.PanelOpen("Meta", 0);
                windows?.PanelOpen("Loot Editor", 0);

                // RynthAi's Nav window (Route, Follow, Patrol, Hunt; moved from the engine too), through /rc nav.
                T.Check(offered.Any(w => w.Title == "Nav" && !w.Open), "RynthAi lists its Nav window, closed to begin with");
                T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc nav"), "", "the host answers /rc nav");
                int navFrames = frames;
                For(12);
                T.Eq(windows?.PanelOpen("Nav", -1) ?? -2, 1, "/rc nav opened RynthAi's Nav window");
                T.Check(frames > navFrames, "frames went out with the Nav window open");
                T.Check(plugin is { Failed: false }, $"still running with the Nav window open ({plugin?.FailReason})");
                windows?.PanelOpen("Nav", 0);

                // The engine's own Settings face (RynthAi's Advanced Settings), without the game client's tabs.
                T.Eq(RynthCore.HostUi.HostDashboard.PanelOpen("Settings", 1), 1, "Settings opens");
                For(6);
                T.Check(plugin is { Failed: false }, $"still running with Settings open ({plugin?.FailReason})");
                T.Check(Array.TrueForAll(RynthCore.Engine.UI.Data.SettingsSchema.Tabs, t => t.Name is not ("Game Client" or "Hotkeys")),
                    "Settings has no Game Client or Hotkeys tab");
                T.Check(Array.Exists(RynthCore.Engine.UI.Data.SettingsSchema.Tabs, t => t.Name == "Combat"), "and has RynthAi's Combat tab");
                RynthCore.HostUi.HostDashboard.PanelOpen("Settings", 0);

                // The engine's Item Tool face: RynthAi's chest looter and Quick give, read through its export.
                T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc itemtool"), "", "the host answers /rc itemtool");
                For(3);
                T.Check(RynthCore.Engine.UI.Data.UiSources.ItemTool.Current?.Value is { } tool && tool.Chest != null && tool.Give != null,
                    "Item Tool shows RynthAi's chest looter and Quick give (RynthPluginGetItemToolJson)");
                RynthCore.HostUi.HostDashboard.PanelOpen("Item Tool", 0);
                T.Info($"its panels: {lastFrame.Lists.Sum(l => l.Commands.Length)} draw commands, {lastFrame.Lists.Sum(l => l.VertexCount)} vertices, {picture.Drawn()} pixels painted");
                if (Environment.GetEnvironmentVariable("RYNTH_ADAPTER_UI_PNG") is { Length: > 0 } dir)
                {
                    Directory.CreateDirectory(dir);
                    picture.Save(Path.Combine(dir, "real-plugin.png"));
                }
            }
            foreach (string line in lines.Take(40)) T.Info(line);
            var sent = wire.Actions(mark);
            T.Info("actions it had the client send: " + (sent.Count == 0 ? "none"
                : string.Join(", ", sent.GroupBy(a => a.Type).Select(g => $"0x{g.Key:X4} x{g.Count()}"))));
            if (Environment.GetEnvironmentVariable("RYNTH_ADAPTER_LOG") == "1")
                foreach (string line in log) T.Info(line);
        }
        finally
        {
            server.Dispose();
        }
    }

    /// <summary>
    /// Every RynthSuite plugin but RynthAi and RynthNav, built x64 into <paramref name="dir"/>\&lt;Name&gt;\, offered as
    /// optional plugins and asked for by one client: each starts and keeps running through the session, its
    /// commands, and its script windows being drawn. The client offers draw3d, so RynthVision runs too.
    /// </summary>
    private static void SuitePlugins(string dir)
    {
        var optional = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string sub in Directory.GetDirectories(dir))
        {
            string name = Path.GetFileName(sub);
            string dll = Path.Combine(sub, $"RynthCore.Plugin.{name}.dll");
            if (name is not ("RynthAi" or "RynthNav") && File.Exists(dll)) optional[name] = dll;
        }
        T.Check(optional.Count > 0, $"plugins found in {dir}: {string.Join(", ", optional.Keys)}");
        var log = new List<string>();
        var server = new AdapterServer(new AdapterServerOptions
        {
            Plugins = new List<string>(),
            OptionalPlugins = optional,
            DiscoveryPath = PortFile,
            CommandPrefixes = new[] { "/ra" },
            Log = log.Add,
            PluginLog = log.Add,
        });
        var wire = new Wire();
        var session = wire.Session;
        var lines = new List<string>();
        using var relay = new HeadlessRelay(session, "testaccount", "", PortFile, lines.Add, new[] { "move", "jump", "ui", "draw3d" }, optional.Keys);
        int frames = 0;
        UiFrameData? lastFrame = null;
        var textures = new Dictionary<ulong, (int Width, int Height, byte[] Rgba)>();
        relay.UiFrameReceived += f => { frames++; lastFrame = f; };
        relay.UiTextureReceived += (id, w, h, rgba) => textures[id] = (w, h, rgba);
        void For(int seconds)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                wire.Now += 15;
                session.Tick();
                relay.Tick();
                server.Tick();
                Thread.Sleep(15);
            }
        }
        try
        {
            wire.Replay(() => { relay.Tick(); server.Tick(); });
            For(8);
            List<PluginHost.Plugin> running = server.Connections[0].Plugins?.Plugins.ToList() ?? new();
            string Report() => string.Join(", ", running.Select(p => $"{p.Name}{(p.Failed ? " FAILED " + p.FailReason : p.Initialized ? "" : " (not started)")}"));
            T.Info("running: " + Report());
            foreach (string name in optional.Keys)
            {
                PluginHost.Plugin? p = running.FirstOrDefault(r => r.Name == name);
                T.Check(p is { Failed: false, Initialized: true }, $"{name} started ({p?.FailReason ?? "not loaded"})");
            }
            // RynthVision reads the terrain from the client's dats: the host's folder (API v103), not rynth-host's own.
            if (RynthCore.Headless.Dat.DatFile.FindAcFolder() != null && optional.ContainsKey("RynthVision"))
            {
                for (int i = 0; i < 10 && !log.Any(l => l.Contains("[RynthVision] Terrain data")); i++) For(1);
                T.Check(log.Any(l => l.Contains("[RynthVision] Terrain data ready")),
                    "RynthVision finds the client's dats through the host (" +
                    (log.LastOrDefault(l => l.Contains("[RynthVision] Terrain data")) ?? "no terrain line") + ")");
            }
            else T.Info("no AC install here: RynthVision's terrain isn't checked");
            T.Check(relay.Rynth.Plugins.Count == running.Count, $"the client is told what runs ({string.Join(",", relay.Rynth.Plugins)})");
            T.Check(relay.Rynth.CommandPrefixes.Contains("/rsort") && relay.Rynth.CommandPrefixes.Contains("/lua"),
                $"and the words its plugins answer to ({string.Join(" ", relay.Rynth.CommandPrefixes)})");

            foreach (string command in new[] { "/rsort", "/lua", "/ro", "/rn", "/rdef", "/ginv", "/rv" })
            {
                if (relay.Rynth.TryCommand(command)) For(2);
                else T.Info($"{command}: not passed (its plugin isn't running)");
            }
            relay.Rynth.UiView(1280, 1000, 1f, true);
            For(6);
            var bar = RynthCore.HostUi.HostScripts.BarWindows();
            T.Info("script windows on the bar: " + (bar.Count == 0 ? "none" : string.Join(", ", bar.Select(b => $"{b.Title}{(b.Open ? " (open)" : "")}"))));
            T.Check(bar.Count > 0, "the plugins' script windows are on the host's bar");
            foreach (var (key, _, open) in bar)
                if (!open) RynthCore.HostUi.HostScripts.Toggle(key);
            int before = frames;
            For(8);
            T.Check(frames > before, $"frames went out with every script window open ({frames - before} of {frames})");
            // RynthOracle's Skills / Attributes tabs: its window embeds the engine's Skills body ("/rc oracle-skills").
            if (relay.Rynth.Plugins.Contains("RynthOracle"))
            {
                T.Check(relay.Rynth.TryCommand("/ro skills"), "/ro skills is passed to Rynth");
                For(3);
                T.Eq(RynthCore.Engine.ImGuiBackend.Panels.OracleSkillsEmbed.ActiveTab, 0, "Oracle's window embeds the Skills body");
                T.Check(RynthCore.Engine.ImGuiBackend.Panels.OracleSkillsEmbed.IsShown, "and draws it");
                T.Check(RynthCore.Engine.ImGuiBackend.Panels.SkillsRouting.OracleTabsAvailable, "so Skills opens in Oracle's window (/rc skills, the bar)");
                if (lastFrame != null && Environment.GetEnvironmentVariable("RYNTH_ADAPTER_UI_PNG") is { Length: > 0 } skillsDir)
                {
                    var picture = new UiRaster(1280, 1000);
                    picture.Draw(lastFrame, textures);
                    Directory.CreateDirectory(skillsDir);
                    picture.Save(Path.Combine(skillsDir, "oracle-skills.png"));
                }
                T.Check(relay.Rynth.TryCommand("/ro attrs"), "/ro attrs is passed to Rynth");
                For(2);
                T.Eq(RynthCore.Engine.ImGuiBackend.Panels.OracleSkillsEmbed.ActiveTab, 1, "and Attributes after /ro attrs");
            }
            // The engine's Lua face over RynthLua's exports (read only here: no script is run or saved).
            if (relay.Rynth.Plugins.Contains("RynthLua"))
            {
                T.Eq(RynthCore.HostUi.HostDashboard.EngineCommand("/rc lua"), "", "the host answers /rc lua");
                int luaFrames = frames;
                For(3);
                RynthCore.Engine.UI.Data.LuaPayload? lua = RynthCore.Engine.UI.Data.UiSources.Lua.Current?.Value;
                T.Check(lua != null, "the Lua window has RynthLua's state (RynthPluginGetLuaJson)");
                T.Check(lua?.ScriptInfos != null, $"in RynthLua's v2 shape: the Scripts tab ({lua?.ScriptInfos?.Count} script(s), {lua?.RunningCount} running)");
                T.Check(frames > luaFrames, "frames went out with it open");
                if (lastFrame != null && Environment.GetEnvironmentVariable("RYNTH_ADAPTER_UI_PNG") is { Length: > 0 } luaDir)
                {
                    var picture = new UiRaster(1280, 1000);
                    picture.Draw(lastFrame, textures);
                    Directory.CreateDirectory(luaDir);
                    picture.Save(Path.Combine(luaDir, "lua.png"));
                }
                RynthCore.HostUi.HostDashboard.PanelOpen("Lua", 0);
            }
            // Icons: from the portal dat of the AC install on this machine, when there is one.
            if (RynthCore.Headless.Dat.DatFile.FindAcFolder() is { } acFolder)
            {
                int icons = textures.Keys.Count(id => id >= RynthCore.HostUi.HostIcons.FirstId);
                T.Check(RynthCore.HostUi.HostIcons.Count > 0 && icons > 0,
                    $"the windows' icons were made from {acFolder} and sent ({RynthCore.HostUi.HostIcons.Count} made, {icons} sent)");
                T.Check(textures.Where(t => t.Key >= RynthCore.HostUi.HostIcons.FirstId).All(t => t.Value.Rgba.Length == t.Value.Width * t.Value.Height * 4),
                    "each icon arrived whole");
            }
            else T.Info("no AC install here: the icons stay placeholders");
            if (lastFrame != null && Environment.GetEnvironmentVariable("RYNTH_ADAPTER_UI_PNG") is { Length: > 0 } pngDir)
            {
                var picture = new UiRaster(1280, 1000);
                picture.Draw(lastFrame, textures);
                Directory.CreateDirectory(pngDir);
                picture.Save(Path.Combine(pngDir, "suite-plugins.png"));
            }
            foreach (string line in RynthCore.Engine.UI.ScriptWindows.ScriptWindowRegistry.Describe()) T.Info(line);
            running = server.Connections[0].Plugins?.Plugins.ToList() ?? new();
            T.Check(running.All(p => !p.Failed), "none failed: " + Report());
            foreach (string line in lines.Take(30)) T.Info(line);
            if (Environment.GetEnvironmentVariable("RYNTH_ADAPTER_LOG") == "1")
                foreach (string line in log) T.Info(line);
        }
        finally
        {
            server.Dispose();
        }
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    private static AdapterServer NewServer(List<string> log, string? plugin = null, long replayTimeoutMs = 30_000) => new(new AdapterServerOptions
    {
        Plugins = new List<string> { plugin ?? typeof(Program).Assembly.Location },
        DiscoveryPath = PortFile,
        ReplayTimeoutMs = replayTimeoutMs,
        CommandPrefixes = new[] { "/ra" },
        Log = log.Add,
        PluginLog = log.Add,
    });

    private static LinkClient Connect(Recorder client, params string[] capabilities)
        => LinkClient.Connect(client, "AdapterTests", "testaccount", "", capabilities, PortFile);

    /// <summary>Ticks until the condition holds; false after 10 seconds.</summary>
    private static bool Until(Func<bool> done, Action tick)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            tick();
            if (done()) return true;
            if (clock.ElapsedMilliseconds > 10_000) return false;
            Thread.Sleep(1);
        }
    }

    private static void Say(LinkClient link, Recorder client, string command, string reply, Action tick)
    {
        int mark = client.Printed.Count;
        link.TryCommand(command);
        T.Check(Until(() => client.Printed.Skip(mark).Contains(reply), tick),
            $"{command}: expected '{reply}', got '{string.Join(" | ", client.Printed.Skip(mark))}'");
    }

    private static RemoteSession LogIn(AdapterServer server, LinkClient link, List<byte[]> messages, ClientSession source, Action tick)
    {
        foreach (byte[] m in messages)
        {
            link.ServerMessage(m);
            tick();
        }
        T.Check(Until(() => server.Connections[0].Session is { State: SessionState.InWorld } s
            && s.World.Objects.Count == source.World.Objects.Count, tick), "the login arrived");
        for (int i = 0; i < 20; i++) tick();
        return server.Connections[0].Session!;
    }

    /// <summary>The server's messages in the captured session, and the client that saw them.</summary>
    private static (List<byte[]>, ClientSession) Replay()
    {
        var messages = new List<byte[]>();
        var wire = new Wire();
        wire.Session.RawMessage += (_, m) => messages.Add(m.ToArray());
        wire.Replay(() => { });
        return (messages, wire.Session);
    }
}

/// <summary>A headless client whose network is the captured session.</summary>
internal sealed class Wire
{
    public readonly FakeLink Link = new();
    public readonly ClientSession Session;
    public long Now = 1000;

    public Wire()
    {
        Session = new ClientSession(Link, new SessionOptions { Account = "testaccount", PickFirstCharacter = true }, () => Now);
    }

    /// <summary>The server's datagrams up to the logout the captured session ends with.</summary>
    private static readonly Lazy<List<byte[]>> InWorld = new(() =>
    {
        List<byte[]> all = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Captures", "ace-p1-session.txt"))
            .Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => line.Split(' '))
            .Where(f => f[1] == "S")
            .Select(f => Convert.FromHexString(f[2]))
            .ToList();
        var probe = new Wire();
        bool loggedOut = false;
        probe.Session.RawMessage += (opcode, _) => loggedOut |= opcode == 0xF653;
        probe.Session.Start("x");
        for (int i = 0; i < all.Count; i++)
        {
            probe.Feed(all[i]);
            if (loggedOut) return all.Take(i).ToList();
        }
        return all;
    });

    private void Feed(byte[] datagram)
    {
        Link.Inbox.Enqueue(datagram);
        Now += 5;
        Session.Tick();
    }

    public void Replay(Action afterEach)
    {
        Session.Start("x");
        foreach (byte[] datagram in InWorld.Value)
        {
            Feed(datagram);
            afterEach();
        }
    }

    /// <summary>The game actions sent since a mark (single-fragment messages).</summary>
    public List<(uint Sequence, uint Type)> Actions(int mark)
    {
        var list = new List<(uint, uint)>();
        foreach (byte[] d in Link.Sent.Skip(mark))
        {
            if (!InboundPacket.TryParse(d, out InboundPacket p) || !p.Has(PacketFlags.BlobFragments)) continue;
            int at = p.OptionalEnd;
            int size = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at + 10));
            ReadOnlySpan<byte> m = d.AsSpan(at + 16, size - 16);
            if (m.Length >= 12 && BinaryPrimitives.ReadUInt32LittleEndian(m) == 0xF7B1)
                list.Add((BinaryPrimitives.ReadUInt32LittleEndian(m[4..]), BinaryPrimitives.ReadUInt32LittleEndian(m[8..])));
        }
        return list;
    }
}

internal sealed class FakeLink : IDatagramLink
{
    public readonly List<byte[]> Sent = new();
    public readonly Queue<byte[]> Inbox = new();
    public void Send(ReadOnlySpan<byte> d, bool connectPort) => Sent.Add(d.ToArray());
    public bool TryReceive(out byte[] d) => Inbox.TryDequeue(out d!);
}

/// <summary>A client that only writes down what Rynth asks of it.</summary>
internal sealed class Recorder : IRynthClient
{
    public readonly List<(uint Type, byte[] Payload)> Actions = new();
    public readonly List<string> Printed = new();
    public readonly List<string> Moves = new();
    public readonly List<uint> Selected = new();

    void IRynthClient.SendAction(uint actionType, ReadOnlySpan<byte> payload) => Actions.Add((actionType, payload.ToArray()));

    /// <summary>What to tell Rynth about the next tracked actions (only asked with "action_results").</summary>
    public (ActionStatus Status, uint Code) Answer = (ActionStatus.Accepted, 0);

    ActionStatus IRynthClient.SendActionTracked(uint actionType, ReadOnlySpan<byte> payload, out uint code)
    {
        if (Answer.Status == ActionStatus.Accepted) Actions.Add((actionType, payload.ToArray()));
        code = Answer.Code;
        return Answer.Status;
    }
    void IRynthClient.Print(uint chatType, string text) => Printed.Add(text);
    void IRynthClient.Key(uint motion, bool down, bool run) => Moves.Add($"key {motion:X} {down}");
    void IRynthClient.AutoRun(bool on) => Moves.Add($"autorun {on}");
    void IRynthClient.Stop() => Moves.Add("stop");
    void IRynthClient.Face(float headingDegrees) => Moves.Add(string.Create(CultureInfo.InvariantCulture, $"face {headingDegrees:0}"));
    // The velocity's direction in the character's own frame: x right, y forward.
    void IRynthClient.Jump(float extent, float vx, float vy, float vz) =>
        Moves.Add(vx == 0 && vy == 0 ? "jump" : $"jump {MathF.Sign(vx)} {MathF.Sign(vy)}");
    void IRynthClient.Select(uint objectId) => Selected.Add(objectId);

    public readonly Dictionary<ulong, (int Width, int Height, byte[] Rgba)> Textures = new();
    public readonly List<UiFrameData> UiFrames = new();
    public UiFrameData? LastFrame => UiFrames.Count > 0 ? UiFrames[^1] : null;
    void IRynthClient.UiTexture(ulong id, int width, int height, ReadOnlySpan<byte> rgba) => Textures[id] = (width, height, rgba.ToArray());
    void IRynthClient.UiTextureDestroy(ulong id) => Textures.Remove(id);
    void IRynthClient.UiFrame(UiFrameData frame) => UiFrames.Add(frame);
    public readonly List<Draw3DData> Shapes = new();
    void IRynthClient.Draw3D(Draw3DData shapes) => Shapes.Add(shapes);
}

internal static class T
{
    public static int Checks, Failed;
    private static string _case = "";

    public static void Case(string name)
    {
        _case = name;
        Console.WriteLine($"-- {name}");
    }

    public static void Check(bool ok, string what)
    {
        Checks++;
        if (ok) return;
        Failed++;
        Console.WriteLine($"   FAIL [{_case}] {what}");
    }

    public static void Eq<TV>(TV actual, TV expected, string what)
    {
        Checks++;
        if (EqualityComparer<TV>.Default.Equals(actual, expected)) return;
        Failed++;
        Console.WriteLine($"   FAIL [{_case}] {what}: got {actual}, expected {expected}");
    }

    public static void Info(string s) => Console.WriteLine($"   info: {s}");
}
