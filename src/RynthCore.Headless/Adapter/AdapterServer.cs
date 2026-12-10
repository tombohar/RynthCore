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
    public List<string> Plugins { get; init; } = new();
    public string DiscoveryPath { get; init; } = Frames.DefaultDiscoveryPath;
    /// <summary>0 = any free port (clients read it from the discovery file).</summary>
    public int Port { get; init; }
    /// <summary>Read the dats from here instead of where the client says they are.</summary>
    public string? AcFolder { get; init; }
    /// <summary>The typed chat lines clients pass to us: the words the plugins answer to.</summary>
    public string[] CommandPrefixes { get; init; } = Array.Empty<string>();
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
    internal IReadOnlyList<AdapterConnection> Connections => _connections;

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
        File.WriteAllText(options.DiscoveryPath, JsonSerializer.Serialize(new Dictionary<string, object> { ["port"] = Port, ["token"] = _token }));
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
    private bool _hello, _wasInWorld, _loggedOut;
    private bool _replaying;
    private long _replayStarted;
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
        Link.Send(Frames.HelloAck, JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["protocol"] = Frames.Protocol,
            ["commandPrefixes"] = _server.Options.CommandPrefixes,
            ["features"] = new[] { Frames.FeatureReplay, Frames.FeatureActionResults },
        }));
        Log($"{_client}, account {_account}, can: {(_capabilities.Count > 0 ? string.Join(" ", _capabilities) : "nothing extra")}");
        Start(null);
    }

    private static string Text(JsonElement o, string name)
        => o.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>A fresh character: session, world, plugins.</summary>
    private void Start(RemoteSession? previous)
    {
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
            LogSink = line => _server.Options.PluginLog($"[client {_id}] {line}"),
        };
        Context.Events.Suppressed = _replaying;
        RemoteUi.View? view = _ui?.CurrentView;
        _ui?.Dispose();
        _ui = _capabilities.Contains("ui") ? new RemoteUi(Link) : null;
        if (_ui != null && view is { } carried) _ui.Restore(carried);
        _plugins = new PluginHost(Context) { ImGuiContext = _ui?.Context ?? IntPtr.Zero };
        _ui?.Attach(_plugins);
        foreach (string path in _server.Options.Plugins)
            Log($"plugin {Path.GetFileName(path)}: {(_plugins.Load(path) ? "loaded" : "FAILED")}");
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
            default:
                if (type == Frames.Pose && Session.State != SessionState.InWorld && _lostSince < 0) _lostSince = _server.NowMs;
                Session.Receive(type, body);
                break;
        }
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
        Log($"replay {how}: {Session?.State}, {Session?.World.Objects.Count ?? 0} objects");
    }

    private void Command(string line)
    {
        if (line.Length == 0) return;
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
