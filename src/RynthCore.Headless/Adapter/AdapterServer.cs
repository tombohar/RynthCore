// ============================================================================
//  RynthCore.Headless - Adapter/AdapterServer.cs
//  Rynth as a separate program that other clients connect to. Listens on the
//  loopback address only, writes its port and a random token to the discovery
//  file, and gives every client that knows the token its own character: a
//  RemoteSession, a HostContext, its own copy of the plugins and a HostBridge,
//  exactly what a headless character gets. Several clients are ticked in turn on
//  one thread, as the headless runner ticks several characters.
// ============================================================================

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RynthLink;
using RynthCore.Headless.Dat;
using RynthCore.Headless.Host;
using RynthCore.Headless.Movement;
using RynthCore.Headless.Session;

namespace RynthCore.Headless.Adapter;

public sealed class AdapterServerOptions
{
    /// <summary>The plugins every client gets.</summary>
    public List<string> Plugins { get; init; } = new();
    /// <summary>
    /// Plugins started only for a client that names them in its hello ("plugins"), by name
    /// (<see cref="AdapterPlugins.Name"/>; <see cref="AdapterPlugins.ByName"/> makes this from files).
    /// </summary>
    public Dictionary<string, string> OptionalPlugins { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// The optional plugins that are one game server's (their manifest's "server"), by name: each also starts by
    /// itself for a client whose world name its manifest lists (<see cref="AdapterPlugins.ForWorld"/>).
    /// </summary>
    public Dictionary<string, AdapterPlugins.ServerInfo> ServerPlugins { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>What a plugin needs the client to offer before it is started for it.</summary>
    public IReadOnlyDictionary<string, string[]> PluginNeeds { get; init; } = AdapterPlugins.Needs;
    public string DiscoveryPath { get; init; } = Frames.DefaultDiscoveryPath;
    /// <summary>0 = any free port (clients read it from the discovery file).</summary>
    public int Port { get; init; }
    /// <summary>The host's version, written to the discovery file with its process id (null = left out).</summary>
    public string? Version { get; init; }
    /// <summary>Read the dats from here instead of where the client says they are.</summary>
    public string? AcFolder { get; init; }
    /// <summary>The typed chat lines clients pass to us: the words the plugins answer to.</summary>
    public string[] CommandPrefixes { get; init; } = Array.Empty<string>();
    /// <summary>The plugins each player turned off ("/rynth off NAME"); in memory unless given a file.</summary>
    public PluginSwitches Switches { get; init; } = new(null);
    /// <summary>
    /// A client that began a replay and never ended it must not leave its plugins deaf for good: after this
    /// long the replay is ended for it.
    /// </summary>
    public long ReplayTimeoutMs { get; init; } = 30_000;
    public Action<string> Log { get; init; } = _ => { };
    /// <summary>What the plugins and the plugin host log.</summary>
    public Action<string> PluginLog { get; init; } = _ => { };
}

public sealed class AdapterServer : IDisposable
{
    private readonly AdapterServerOptions _opt;
    private readonly Socket _listener;
    private readonly string _token;
    private readonly List<AdapterConnection> _connections = new();
    private readonly Dictionary<string, (GeometryWalk? Geometry, SpellTable? Spells)> _dats = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int _nextId;

    public int Port { get; }
    /// <summary>The token clients connect with (the WebBridge fills it in for a page; it is not given to anything else).</summary>
    public string Token => _token;
    internal IReadOnlyList<AdapterConnection> Connections => _connections;
    /// <summary>The clients connected now (what the host's idle exit counts).</summary>
    public int ClientCount => _connections.Count;

    public AdapterServer(AdapterServerOptions options)
    {
        _opt = options;
        _listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        _listener.Bind(new IPEndPoint(IPAddress.Loopback, options.Port));
        _listener.Listen(8);
        _listener.Blocking = false;
        Port = ((IPEndPoint)_listener.LocalEndPoint!).Port;
        _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

        string dir = Path.GetDirectoryName(Path.GetFullPath(options.DiscoveryPath))!;
        Directory.CreateDirectory(dir);
        // pid and version (2026-12-15) let a client tell a live host from a file left behind; readers take port and token.
        var discovery = new Dictionary<string, object> { ["port"] = Port, ["token"] = _token, ["pid"] = Environment.ProcessId };
        if (options.Version != null) discovery["version"] = options.Version;
        File.WriteAllText(options.DiscoveryPath, JsonSerializer.Serialize(discovery));
    }

    /// <summary>One pass: new clients, their frames, their plugins.</summary>
    public void Tick()
    {
        while (_listener.Poll(0, SelectMode.SelectRead))
        {
            var link = new LinkChannel(_listener.Accept()) { InboundLimit = 64 * 1024 };
            _connections.Add(new AdapterConnection(this, link, ++_nextId));
        }

        foreach (AdapterConnection c in _connections.ToList())
        {
            try
            {
                c.Tick();
            }
            catch (Exception ex)
            {
                c.Log($"failed: {ex.GetType().Name}: {ex.Message}");
                c.Link.Close("internal error");
            }
            if (c.Link.Closed)
            {
                c.Log($"gone: {c.Link.CloseReason}");
                c.Dispose();
                _connections.Remove(c);
            }
        }
    }

    /// <summary>Sleeps until a socket has something or the time is up (shorter while a client's panels are being drawn).</summary>
    public void Wait(int milliseconds)
    {
        if (_connections.Any(c => c.WantsFrames)) milliseconds = Math.Min(milliseconds, 10);
        var read = new List<Socket> { _listener };
        foreach (AdapterConnection c in _connections)
            if (!c.Link.Closed) read.Add(c.Link.Socket);
        Socket.Select(read, null, null, milliseconds * 1000);
    }

    internal long NowMs => _clock.ElapsedMilliseconds;
    internal AdapterServerOptions Options => _opt;

    internal bool TokenMatches(string token)
        => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(_token));

    internal (GeometryWalk? Geometry, SpellTable? Spells) Dats(string clientFolder)
    {
        string? folder = DatFile.FindAcFolder(_opt.AcFolder ?? (clientFolder.Length > 0 ? clientFolder : null));
        if (folder == null) return (null, null);
        if (_dats.TryGetValue(folder, out var cached)) return cached;
        GeometryWalk? geometry = null;
        SpellTable? spells = null;
        try
        {
            geometry = GeometryWalk.Open(folder);
            spells = SpellTable.Load(folder, out string why);
            if (spells == null) _opt.Log($"no spell table from {folder}: {why}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A client that holds its dats exclusively leaves us without them.
            _opt.Log($"can't read the dats in {folder}: {ex.Message}");
        }
        return _dats[folder] = (geometry, spells);
    }

    public void Dispose()
    {
        foreach (AdapterConnection c in _connections) c.Dispose();
        _connections.Clear();
        _listener.Dispose();
        foreach (var (geometry, _) in _dats.Values) geometry?.Dispose();
        _dats.Clear();
        // Only our own record: a newer Rynth may have written its own over it.
        try
        {
            if (File.Exists(_opt.DiscoveryPath) && File.ReadAllText(_opt.DiscoveryPath).Contains(_token, StringComparison.Ordinal))
                File.Delete(_opt.DiscoveryPath);
        }
        catch (IOException ex) { _opt.Log($"discovery file left behind: {ex.Message}"); }
    }
}

/// <summary>One connected client and the character it is playing.</summary>
internal sealed class AdapterConnection : IDisposable
{
    private const long HelloTimeoutMs = 5000, LateLoginMs = 10_000;

    private readonly AdapterServer _server;
    private readonly int _id;
    private readonly long _since;
    private string _client = "?", _account = "adapter", _datDir = "";
    private HashSet<string> _capabilities = new();
    private List<string> _askedPlugins = new();
    private List<AdapterPlugins.Pick> _pluginPicks = new();
    private bool _hello, _wasInWorld, _loggedOut;
    private bool _serversChecked;   // this login's world name was looked at for server plugins
    private bool _replaying;
    private long _replayStarted;
    private int _replayFrames;   // messages in the replay so far, for its log line
    private long _lostSince = -1;
    private bool _lostReported;
    private PluginHost? _plugins;
    private HostBridge? _bridge;
    private RemoteUi? _ui;

    public LinkChannel Link { get; }
    public RemoteSession? Session { get; private set; }
    public HostContext? Context { get; private set; }
    public PluginHost? Plugins => _plugins;

    public AdapterConnection(AdapterServer server, LinkChannel link, int id)
    {
        _server = server;
        Link = link;
        _id = id;
        _since = server.NowMs;
    }

    public void Log(string line) => _server.Options.Log($"[client {_id}] {line}");

    public void Tick()
    {
        while (Link.TryReceive(out byte type, out byte[] body))
        {
            if (!_hello) Hello(type, body);
            else Handle(type, body);
            if (_loggedOut) Restart();
        }
        if (!_hello)
        {
            if (_server.NowMs - _since > HelloTimeoutMs) Link.Close("no hello");
            return;
        }
        if (_replaying && _server.NowMs - _replayStarted > _server.Options.ReplayTimeoutMs) ReplayEnd("took too long");
        // Not while a replay builds the world: the plugins hear the login once, when it ends.
        if (!_replaying) _bridge?.Tick();
        if (!_replaying) Session?.Tick();
        if (!_replaying) StartServerPlugins();
        if (Context?.Draw3DCommit() is { } shapes) Link.Send(Frames.Draw3D, shapes);
        _ui?.Frame(_server.NowMs);
        WarnIfLoginMissed();
        Link.Flush();
    }

    /// <summary>True while a client's panels are being drawn: the server then ticks at the frame rate.</summary>
    public bool WantsFrames => _ui is { CurrentView.Visible: true };

    /// <summary>The windows plugins list for this client's panels (RynthAi's dashboard and so on); null for a client without "ui".</summary>
    internal RemoteWindows? PanelWindows => _ui?.Windows;

    private void Hello(byte type, byte[] body)
    {
        if (type != Frames.Hello)
        {
            Link.Close("the first frame was not hello");
            return;
        }
        string token = "";
        int protocol = 0;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement r = doc.RootElement;
            token = Text(r, "token");
            if (r.TryGetProperty("protocol", out JsonElement p)) p.TryGetInt32(out protocol);
            _client = Text(r, "client");
            if (Text(r, "account") is { Length: > 0 } account) _account = account;
            _datDir = Text(r, "datDir");
            if (r.TryGetProperty("capabilities", out JsonElement caps) && caps.ValueKind == JsonValueKind.Array)
                _capabilities = caps.EnumerateArray().Select(c => c.GetString() ?? "").ToHashSet(StringComparer.Ordinal);
            // RynthLink 0.5: the optional plugins this client wants (absent = none).
            if (r.TryGetProperty("plugins", out JsonElement asked) && asked.ValueKind == JsonValueKind.Array)
                _askedPlugins = asked.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.String).Select(p => p.GetString() ?? "").ToList();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            Link.Close("hello was not readable");
            return;
        }
        if (!_server.TokenMatches(token))
        {
            Link.Close("wrong token");
            return;
        }
        if (protocol != Frames.Protocol)
        {
            Link.Close($"protocol {protocol}, this Rynth speaks {Frames.Protocol}");
            return;
        }
        _hello = true;
        Link.InboundLimit = Frames.MaxLength;
        AdapterServerOptions o = _server.Options;
        // What the client asks for, and what this account's player turned on (/rynth on NAME).
        IReadOnlyCollection<string> added = o.Switches.Added(_account);
        _pluginPicks = AdapterPlugins.Choose(o.Plugins, o.OptionalPlugins, o.PluginNeeds, _askedPlugins.Concat(added), _capabilities, out List<string> notes);
        foreach (AdapterPlugins.Pick off in _pluginPicks.Where(p => o.Switches.IsOff(_account, p.Name)))
            notes.Add($"{off.Name}: turned off by the player (/rynth on {off.Name})");
        Link.Send(Frames.HelloAck, JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["protocol"] = Frames.Protocol,
            ["commandPrefixes"] = AdapterPlugins.CommandPrefixes(o.CommandPrefixes.Append(SwitchCommand), _pluginPicks),
            ["features"] = new[] { Frames.FeatureReplay, Frames.FeatureActionResults },
            ["plugins"] = Running().Select(p => p.Name).ToArray(),
            ["optionalPlugins"] = o.OptionalPlugins.Keys.ToArray(),
        }));
        Log($"{_client}, account {_account}, can: {(_capabilities.Count > 0 ? string.Join(" ", _capabilities) : "nothing extra")}");
        if (_askedPlugins.Count > 0) Log($"asked for plugins: {string.Join(" ", _askedPlugins)}");
        if (added.Count > 0) Log($"turned on by the player: {string.Join(" ", added)}");
        foreach (string note in notes) Log($"plugin not started: {note}");
        Start(null);
    }

    private static string Text(JsonElement o, string name)
        => o.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>
    /// Once a login is in the world with a world name: the server plugins for that world start (the engine loads
    /// a server plugin late when its world is announced, the same way). One started at an earlier login of this
    /// connection is in the picks already and started with the others.
    /// </summary>
    private void StartServerPlugins()
    {
        if (_serversChecked || _plugins == null || Session is not { State: SessionState.InWorld } s || s.WorldName.Length == 0) return;
        _serversChecked = true;
        AdapterServerOptions o = _server.Options;
        foreach (string name in AdapterPlugins.ForWorld(s.WorldName, o.ServerPlugins))
        {
            if (_pluginPicks.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
            if (!o.OptionalPlugins.TryGetValue(name, out string? path)) continue;
            _pluginPicks.Add(new AdapterPlugins.Pick(name, path));
            if (o.Switches.IsOff(_account, name))
            {
                Log($"plugin not started: {name} (for {s.WorldName}): turned off by the player (/rynth on {name})");
                continue;
            }
            Log($"plugin {name} ({Path.GetFileName(path)}), for world {s.WorldName}: {(_plugins.Load(path) ? "loaded" : "FAILED")}");
        }
    }

    /// <summary>A fresh character: session, world, plugins.</summary>
    private void Start(RemoteSession? previous)
    {
        _serversChecked = false;
        Session = new RemoteSession((type, body) => Link.Send(type, body), _capabilities, () => _server.NowMs)
        {
            Replaying = _replaying,   // a character switch in the middle of a replay is still history
        };
        if (previous != null) Session.CarryOver(previous);
        Session.StateChanged += s =>
        {
            Log($"state: {s}");
            if (s == SessionState.InWorld) _wasInWorld = true;
            else if (s == SessionState.CharacterSelect && _wasInWorld) _loggedOut = true;
        };

        var (geometry, spells) = _server.Dats(_datDir);
        geometry?.TrackDoors(Session.World);
        Context = new HostContext(Session, _account, geometry, spells)
        {
            Draws3D = _capabilities.Contains("draw3d"),
            DatFolder = DatFile.FindAcFolder(_server.Options.AcFolder ?? (_datDir.Length > 0 ? _datDir : null)),
            LogSink = line => _server.Options.PluginLog($"[client {_id}] {line}"),
        };
        Context.Events.Suppressed = _replaying;
        RemoteUi.View? view = _ui?.CurrentView;
        _ui?.Dispose();
        _ui = _capabilities.Contains("ui") ? new RemoteUi(Link) : null;
        if (_ui != null && view is { } carried) _ui.Restore(carried);
        _plugins = new PluginHost(Context) { ImGuiContext = _ui?.Context ?? IntPtr.Zero };
        _ui?.Attach(_plugins);
        foreach (AdapterPlugins.Pick pick in Running())
            Log($"plugin {pick.Name} ({Path.GetFileName(pick.Path)}): {(_plugins.Load(pick.Path) ? "loaded" : "FAILED")}");
        _bridge = new HostBridge(Context, _plugins);
    }

    /// <summary>The character logged out: the plugins hear it, then the next login starts clean.</summary>
    private void Restart()
    {
        _loggedOut = _wasInWorld = false;
        _lostSince = -1;
        _lostReported = false;
        RemoteSession? previous = Session;
        TearDown();
        Start(previous);
    }

    private void Handle(byte type, byte[] body)
    {
        if (Session == null || Context == null) return;
        switch (type)
        {
            case Frames.Command:
                Command(Encoding.UTF8.GetString(body).Trim());
                break;
            case Frames.Selection when body.Length >= 4:
                Session.ClientSelected(() => Context.ActSetSelected(BitConverter.ToUInt32(body)));
                break;
            case Frames.ReplayBegin:
                ReplayBegin();
                break;
            case Frames.ReplayEnd:
                ReplayEnd("ended");
                break;
            case Frames.UiView:
                _ui?.SetView(body);
                break;
            case Frames.UiInput:
                _ui?.Input(body);
                break;
            case Frames.CoordinateClick when body.Length >= 16:
                ClickCoordinates(BitConverter.ToDouble(body, 0), BitConverter.ToDouble(body, 8));
                break;
            case Frames.Camera:
                if (!Context.SetCamera(body)) Log("a CAMERA that can't be used (malformed, or a size out of range)");
                break;
            default:
                if (type == Frames.Pose && Session.State != SessionState.InWorld && _lostSince < 0) _lostSince = _server.NowMs;
                if (_replaying) _replayFrames++;
                if (type is not (Frames.ServerMessage or Frames.Pose or Frames.ServerTime or Frames.OwnAction or Frames.ActionResult))
                    LogUnknownFrame(type, body);
                Session.Receive(type, body);
                break;
        }
    }

    /// <summary>
    /// Coordinates clicked in the client's chat (capability coordinate_click): the plugins get them as
    /// "/radar arrow 43.0N 66.9W", which points the radar's gold arrow there (2026-12-18).
    /// A plugin that doesn't know the line ignores it; nothing goes to the server.
    /// </summary>
    private void ClickCoordinates(double north, double east)
    {
        if (double.IsNaN(north) || double.IsNaN(east) || Math.Abs(north) > 102 || Math.Abs(east) > 102) return;
        string text = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{Math.Abs(north):0.0#}{(north < 0 ? 'S' : 'N')} {Math.Abs(east):0.0#}{(east < 0 ? 'W' : 'E')}");
        Log($"coordinates clicked: {text}");
        if (!_replaying) _bridge?.Tick();
        if (Session?.State == SessionState.InWorld) _plugins?.ChatBarEnter("/radar arrow " + text);
    }

    private readonly Dictionary<byte, int> _unknownFrames = new();

    /// <summary>
    /// A frame type this host doesn't handle, logged (the first 20 of each type): its length and first 16 bytes, no text,
    /// as the log is what a player sends with a report. The client may send something the spec doesn't list yet
    /// (2026-12-18: Mattekar's coordinate_click, a click on coordinates in its chat, vanished without a trace).
    /// </summary>
    private void LogUnknownFrame(byte type, byte[] body)
    {
        _unknownFrames.TryGetValue(type, out int seen);
        if (seen >= 20) return;
        _unknownFrames[type] = seen + 1;
        int n = Math.Min(body.Length, 16);
        Log($"unknown frame 0x{type:X2} ({body.Length} bytes): {BitConverter.ToString(body, 0, n).Replace("-", " ")}{(body.Length > n ? " ..." : "")}");
    }

    /// <summary>
    /// The history the client kept follows (capability "replay"): the world is rebuilt from it and the
    /// plugins hear nothing until it ends. A replay on a connection that is already in the world starts
    /// that character over, so nothing the history no longer has is left behind.
    /// </summary>
    private void ReplayBegin()
    {
        if (!_capabilities.Contains(Frames.FeatureReplay))
        {
            Log("replay without the replay capability: ignored");
            return;
        }
        if (_replaying) return;
        if (Session!.State == SessionState.InWorld || _wasInWorld) Restart();
        _replaying = true;
        _replayStarted = _server.NowMs;
        _replayFrames = 0;
        Session!.Replaying = true;
        Context!.Events.Suppressed = true;
        Log("replay begins");
    }

    private void ReplayEnd(string how)
    {
        if (!_replaying) return;
        _replaying = false;
        if (Session != null) Session.Replaying = false;
        if (Context != null) Context.Events.Suppressed = false;
        // The world objects (doors, chests, lifestones: ids below 0x80000000) say whether the client's history
        // still held them: a door missing after a host restart mid-dungeon (12-10) had to come from there.
        int objects = 0, world = 0;
        if (Session != null)
            foreach (uint id in Session.World.Objects.Keys) { objects++; if (id < 0x80000000u) world++; }
        Log($"replay {how}: {Session?.State}, {_replayFrames} messages, {objects} objects ({world} world objects)");
    }

    // ── the player's plugin switch ──────────────────────────────────────────

    /// <summary>The chat word for the switch: "/rynth" lists, "/rynth off NAME" and "/rynth on NAME" switch.</summary>
    public const string SwitchCommand = "/rynth";

    /// <summary>The plugins this client gets that its player hasn't turned off.</summary>
    private IEnumerable<AdapterPlugins.Pick> Running() => _pluginPicks.Where(p => !_server.Options.Switches.IsOff(_account, p.Name));

    /// <summary>
    /// "/rynth [plugins] | off NAME | on NAME | bar": true when the line was the switch's (answered in chat). "on" also
    /// starts a plugin this host offers that the client didn't ask for, for this account from then on.
    /// </summary>
    private bool SwitchPlugins(string line)
    {
        string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !words[0].Equals(SwitchCommand, StringComparison.OrdinalIgnoreCase)) return false;
        AdapterServerOptions o = _server.Options;
        PluginSwitches switches = o.Switches;
        string verb = words.Length > 1 ? words[1].ToLowerInvariant() : "plugins";
        if (verb is "off" or "on" && words.Length > 2)
        {
            bool off = verb == "off";
            int at = _pluginPicks.FindIndex(p => p.Name.Equals(words[2], StringComparison.OrdinalIgnoreCase));
            if (at < 0 && !off && o.OptionalPlugins.Keys.FirstOrDefault(n => n.Equals(words[2], StringComparison.OrdinalIgnoreCase)) is { } offered)
            {
                string[] missing = o.PluginNeeds.TryGetValue(offered, out string[]? need)
                    ? need.Where(c => !_capabilities.Contains(c)).ToArray() : Array.Empty<string>();
                if (missing.Length > 0)
                {
                    Session?.ShowChat($"[Rynth] {offered} needs {string.Join(", ", missing)}, which this client doesn't offer.", 0);
                    return true;
                }
                switches.SetAdded(_account, offered, true);
                _pluginPicks.Add(new AdapterPlugins.Pick(offered, o.OptionalPlugins[offered]));
                at = _pluginPicks.Count - 1;
                if (AdapterPlugins.Prefixes.ContainsKey(offered))
                    Session?.ShowChat($"[Rynth] {offered}'s chat commands work from the next login (the client learns them when it connects).", 0);
            }
            if (at < 0)
            {
                Session?.ShowChat($"[Rynth] {words[2]} isn't one of this client's plugins ({string.Join(", ", _pluginPicks.Select(p => p.Name))})" +
                    (off ? "" : $"; this host offers {OfferedText()}"), 0);
                return true;
            }
            AdapterPlugins.Pick found = _pluginPicks[at];
            switches.Set(_account, found.Name, off);
            if (off) switches.SetAdded(_account, found.Name, false);
            bool running = _plugins?.Plugins.Any(p => p.Name.Equals(found.Name, StringComparison.OrdinalIgnoreCase)) == true;
            if (off && running) _plugins!.Stop(found.Name);
            if (!off && !running && _plugins != null)
                Log($"plugin {found.Name} ({Path.GetFileName(found.Path)}): {(_plugins.Load(found.Path) ? "loaded" : "FAILED")}");
            Log($"the player turned {found.Name} {verb}");
            Session?.ShowChat(off
                ? $"[Rynth] {found.Name} is off for this account, now and at every login (/rynth on {found.Name} brings it back)."
                : $"[Rynth] {found.Name} is on.", 0);
            return true;
        }
        if (verb == "bar")
        {
            _ui?.Windows?.BringBar();
            Session?.ShowChat(_ui?.Windows != null
                ? "[Rynth] the button bar is back at the left edge. Drag its left end to move it."
                : "[Rynth] this client doesn't show Rynth's windows.", 0);
            return true;
        }
        string list = _pluginPicks.Count == 0 ? "none"
            : string.Join(", ", _pluginPicks.Select(p => $"{p.Name} ({(switches.IsOff(_account, p.Name) ? "off" : "on")})"));
        Session?.ShowChat($"[Rynth] plugins: {list}. Also offered here: {OfferedText()}. " +
            "/rynth off NAME stops one for this account, /rynth on NAME starts one. /rynth bar brings the button bar back to the left edge.", 0);
        return true;
    }

    /// <summary>The plugins this host offers that this client doesn't run, for chat ("none" when there are none).</summary>
    private string OfferedText()
    {
        string[] rest = _server.Options.OptionalPlugins.Keys
            .Where(n => !_pluginPicks.Any(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        return rest.Length == 0 ? "none" : string.Join(", ", rest);
    }

    private void Command(string line)
    {
        if (line.Length == 0) return;
        if (SwitchPlugins(line.Trim())) return;
        if (!_replaying) _bridge?.Tick();   // so the plugins have had the login before the command
        if (Session!.State != SessionState.InWorld) Session.ShowChat("[Rynth] not in the world yet", 0);
        else if (_plugins?.ChatBarEnter(line) != true) Session.ShowChat($"[Rynth] not a Rynth command: {line}", 0);
    }

    /// <summary>Positions but no login: we were connected too late to see the character arrive.</summary>
    private void WarnIfLoginMissed()
    {
        if (_lostReported || _lostSince < 0 || Session == null || Session.State == SessionState.InWorld) return;
        if (_server.NowMs - _lostSince < LateLoginMs) return;
        _lostReported = true;
        Log("positions arrive but the login was never seen");
        Session.ShowChat("[Rynth] connected after the login: log the character out and in again", 0);
    }

    private void TearDown()
    {
        if (Session == null) return;
        if (Session.State == SessionState.InWorld) Session.Disconnected();
        _bridge?.Tick();   // delivers the logout
        _plugins?.Dispose();
        _plugins = null;
        _bridge = null;
        Context = null;
        Session = null;
    }

    public void Dispose()
    {
        TearDown();
        _ui?.Dispose();
        _ui = null;
        Link.Dispose();
    }
}
