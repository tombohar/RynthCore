// ============================================================================
//  AdapterTests - Rynth's adapter server and a client of it, over the loopback
//  address in one process. See the project file for what is read; the only thing
//  written is a temp folder (the port file and the test suite folder).
// ============================================================================

using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using RynthLink;
using RynthCore.Engine.Net;
using RynthCore.Headless.Adapter;
using RynthCore.Headless.Host;
using RynthCore.Headless.Net;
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
        try
        {
            Run("framing", Framing);
            Run("door", Door);
            Run("the host's Items and Monsters windows", HostWindows);
            if (File.Exists(CapturePath))
            {
                Run("a client's character", ClientsCharacter);
                Run("a client that can't move", NoCapabilities);
                Run("late attach", LateAttach);
                Run("a replay that never ends", ReplayThatNeverEnds);
                Run("action results", ActionResults);
                Run("panels", Panels);
                // Again in the same process: the engine look's fonts are static, so the second client's
                // context must get its own atlas (it used to hit ImGui's "Font Atlas not built" assert).
                Run("panels, a second client in the same process", Panels);
                Run("the headless client", HeadlessClient);
                if (Environment.GetEnvironmentVariable("RYNTH_ADAPTER_PLUGIN") is { Length: > 0 } real)
                    Run("a real plugin", () => RealPlugin(real));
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
            }

            Refused(server, log, "wrong token", Frame(Frames.Hello, Encoding.UTF8.GetBytes("{\"protocol\":1,\"token\":\"nope\"}")), "wrong token");
            Refused(server, log, "no hello first", Frame(Frames.Command, Encoding.UTF8.GetBytes("/ra ping")), "not hello");
            Refused(server, log, "not our protocol", Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n\r\n"), "length");
            Refused(server, log, "a large hello", Frame(Frames.Hello, new byte[100_000]), "length");
            Refused(server, log, "an unreadable hello", Frame(Frames.Hello, new byte[] { (byte)'{' }), "not readable");

            var client = new Recorder();
            using LinkClient link = Connect(client, "move");
            T.Check(Until(() => link.Ready, () => { server.Tick(); link.Poll(); }), "the right token gets in");
            T.Check(link.CommandPrefixes.SequenceEqual(new[] { "/ra" }), "and is told the command words");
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

    private static byte[] Frame(byte type, byte[] body)
    {
        var f = new byte[5 + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(f, (uint)(body.Length + 1));
        f[4] = type;
        body.CopyTo(f, 5);
        return f;
    }

    /// <summary>The engine's Items and Monsters faces, opened by the dashboard's titles, draw with no plugin loaded.</summary>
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
            io.DisplaySize = new System.Numerics.Vector2(1600, 900);
            io.DeltaTime = 1 / 30f;
            RynthCore.HostUi.HostDashboard.Start();
            RynthCore.HostUi.HostDashboard.BuildFonts(io, 1f);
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
            T.Check(Vertices() > monsters, "and it draws");
            string? threw = said.FirstOrDefault(l => l.Contains(" threw ", StringComparison.Ordinal));
            T.Check(threw == null, $"none of them threw ({threw})");
            foreach (string title in new[] { "Items", "Monsters", "Monster Detail" }) RynthCore.HostUi.HostDashboard.PanelOpen(title, 0);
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

            // Nothing changed, nothing sent.
            For(100);
            int quiet = client.UiFrames.Count;
            For(400);
            T.Eq(client.UiFrames.Count, quiet, "a panel that has not changed is not sent again");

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
