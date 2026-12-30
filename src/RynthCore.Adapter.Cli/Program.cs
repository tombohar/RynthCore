// ============================================================================
//  rynth-host (RynthHost) - Rynth as a separate program. A client with a RynthLink client in it
//  connects over the loopback address and its character gets these plugins.
//
//    rynth-host --plugin RynthCore.Plugin.RynthAi.dll [--plugin more.dll]
//                  [--optional-plugin RynthCore.Plugin.RynthSort.dll]...
//                  [--suite-dir DIR] [--port N] [--discovery FILE] [--ac-folder DIR]
//                  [--command-prefix /word]... [--plugin-log] [--ensure] [--idle-exit MINUTES]
//                  [--web-port N] [--web-origin URL]... [--no-web]
//
//  A web page (DreamWeave Web) cannot open a TCP socket, so rynth-host also listens for WebSockets on
//  127.0.0.1:9191 and passes the same frames to itself, filling in the token (Adapter/WebBridge.cs):
//  --web-port       the WebSocket port; default 9191 (the port the page dials)
//  --web-origin     a page that may connect, e.g. http://localhost:3000 while developing; the DreamWeave
//                   sites (play and web-stage) are always allowed
//  --no-web         no WebSocket port at all
//
//  --plugin         a plugin every client gets. With no --plugin or --optional-plugin, the
//                   plugins installed beside the host (plugins\<Name>\, docs/HOST.md)
//  --optional-plugin a plugin a client gets only when it asks for it by name in its hello
//                   ("plugins": ["RynthSort"]; the name is the file's without
//                   "RynthCore.Plugin." and ".dll"), or its player turns it on (/rynth on NAME).
//                   One whose manifest names a game server (RynthServers' plugins) also starts
//                   by itself for a client on a world its manifest lists
//  --suite-dir      where the plugins keep their files (RYNTHSUITE_DIR);
//                   default %LOCALAPPDATA%\RynthCore\link
//  --discovery      where to write the port and token clients connect with;
//                   default %LOCALAPPDATA%\RynthCore\link.json
//  --command-prefix typed chat lines that go to the plugins; default /ra /vt /mt /ub
//  --plugin-log     show everything the plugins log (it is always in rynth-host.log)
//  --ensure         start only if no host is running in this Windows session; otherwise
//                   exit at once (what a client runs at each start)
//  --idle-exit      stop this many minutes after the last client left, or twice that with
//                   no client at all; 0 = never. Default 5 with --ensure, otherwise 0
//  --stop           stop the host running in this Windows session and exit (what Setup runs
//                   before it replaces or removes the host's files). Exit code 0 = stopped,
//                   1 = none was running, 3 = still running after 10 s
// ============================================================================

using System.Reflection;
using RynthLink;
using RynthCore.Headless.Adapter;

namespace RynthCore.Adapter.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        var plugins = new List<string>();
        var optional = new List<string>();
        var prefixes = new List<string>();
        string suiteDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RynthCore", "link");
        string discovery = Frames.DefaultDiscoveryPath;
        string? acFolder = null;
        int port = 0;
        bool showPluginLog = false;
        bool ensure = false;
        int idleMinutes = -1;
        bool noWeb = false;
        int webPort = WebBridge.DefaultPort;
        var webOrigins = new List<string>(WebBridge.DefaultOrigins);

        if (args.Length == 1 && args[0] == "--stop")
        {
            HostInstance.StopResult result = HostInstance.Stop();
            Console.WriteLine(result switch
            {
                HostInstance.StopResult.Stopped => "the RynthHost running in this Windows session stopped.",
                HostInstance.StopResult.NotRunning => "no RynthHost is running in this Windows session.",
                _ when !OperatingSystem.IsWindows() => "--stop works on Windows only: stop the running RynthHost with Ctrl+C.",
                _ => "the RynthHost running in this Windows session didn't stop within 10 s.",
            });
            return result switch { HostInstance.StopResult.Stopped => 0, HostInstance.StopResult.NotRunning => 1, _ => 3 };
        }

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--plugin-log") { showPluginLog = true; continue; }
            if (a == "--ensure") { ensure = true; continue; }
            if (a == "--no-web") { noWeb = true; continue; }
            if (i + 1 >= args.Length) return Usage($"{a}: a value is missing");
            string v = args[++i];
            switch (a)
            {
                case "--plugin": plugins.Add(Path.GetFullPath(v)); break;
                case "--optional-plugin": optional.Add(Path.GetFullPath(v)); break;
                case "--suite-dir": suiteDir = Path.GetFullPath(v); break;
                case "--discovery": discovery = Path.GetFullPath(v); break;
                case "--ac-folder": acFolder = v; break;
                case "--command-prefix": prefixes.Add(v); break;
                case "--web-origin": webOrigins.Add(v); break;
                case "--web-port" when int.TryParse(v, out webPort) && webPort is >= 0 and <= 65535: break;
                case "--port" when int.TryParse(v, out port) && port is >= 0 and <= 65535: break;
                case "--idle-exit" when int.TryParse(v, out idleMinutes) && idleMinutes is >= 0 and <= 7 * 24 * 60: break;
                default: return Usage($"unknown option or bad value: {a} {v}");
            }
        }
        // One host per Windows session: held until the host stops. A second start without --ensure goes on (and takes
        // link.json, so new clients come to it), as it always has.
        using Mutex? mark = HostInstance.TryClaim();
        if (mark == null && ensure)
        {
            HostInstance.Wake();   // so it doesn't stop for idleness before this client connects
            Console.WriteLine("a RynthHost is already running in this Windows session: nothing to do.");
            return 0;
        }

        string? besideFrom = null;
        if (plugins.Count == 0 && optional.Count == 0 && HostPlugins.Beside(AppContext.BaseDirectory) is { } beside)
        {
            plugins.AddRange(beside.Plugins);
            optional.AddRange(beside.Optional);
            besideFrom = beside.Folder;
        }
        if (plugins.Count == 0) return Usage("name at least one --plugin (no plugins folder with RynthNav or RynthAi beside rynth-host)");
        foreach (string p in plugins.Concat(optional))
            if (!File.Exists(p)) return Usage($"no such plugin: {p}");

        Directory.CreateDirectory(suiteDir);
        Environment.SetEnvironmentVariable("RYNTHSUITE_DIR", suiteDir);
        using var file = new StreamWriter(Path.Combine(suiteDir, "rynth-host.log"), append: true) { AutoFlush = true };

        void Write(string line, bool console)
        {
            file.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}");
            if (console) Console.WriteLine($"{DateTime.Now:HH:mm:ss} {line}");
        }

        using var stop = new ManualResetEventSlim();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };

        string version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(Program).Assembly.GetName().Version?.ToString() ?? "0";
        int plus = version.IndexOf('+');
        if (plus > 0) version = version[..plus];   // no source revision

        // The optional plugins that are one game server's: their manifests say which worlds.
        var serverPlugins = new Dictionary<string, AdapterPlugins.ServerInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (string p in optional)
        {
            try
            {
                if (RynthCore.PluginSdk.Manifest.PluginManifestReader.Read(p)?.Server is { } s)
                    serverPlugins.TryAdd(AdapterPlugins.Name(p), new AdapterPlugins.ServerInfo(s.Id, s.WorldNames.ToArray()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }

        using var server = new AdapterServer(new AdapterServerOptions
        {
            Version = version,
            Plugins = plugins,
            OptionalPlugins = AdapterPlugins.ByName(optional),
            ServerPlugins = serverPlugins,
            Switches = new PluginSwitches(Path.Combine(suiteDir, "plugins-off.json")),   // what each player turned off (/rynth off)
            DiscoveryPath = discovery,
            Port = port,
            AcFolder = acFolder,
            CommandPrefixes = prefixes.Count > 0 ? prefixes.ToArray() : new[] { "/ra", "/vt", "/mt", "/ub" },
            Log = line => Write(line, console: true),
            PluginLog = line => Write(line, showPluginLog || line.Contains("[host]", StringComparison.Ordinal)),
        });
        Write($"RynthHost {version}, process {Environment.ProcessId}", console: true);
        if (mark == null) Write("another RynthHost is running in this Windows session: new clients come here (link.json is this host's now)", console: true);
        if (besideFrom != null) Write($"plugins from {besideFrom}: {string.Join(" ", plugins.Select(AdapterPlugins.Name))}", console: true);
        if (optional.Count > 0)
            Write($"optional plugins (a client asks for them by name): {string.Join(" ", optional.Select(AdapterPlugins.Name).Where(n => !serverPlugins.ContainsKey(n)))}", console: true);
        if (serverPlugins.Count > 0)
            Write($"server plugins (each starts for a client on its own server): {string.Join(" ", serverPlugins.Keys)}", console: true);
        Write($"waiting for a client on 127.0.0.1:{server.Port} (port and token in {discovery}). Ctrl+C stops.", console: true);

        if (idleMinutes < 0) idleMinutes = ensure ? 5 : 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var idle = IdleExit.Minutes(idleMinutes, 0);
        using EventWaitHandle? wake = mark != null ? HostInstance.WakeSignal() : null;
        using EventWaitHandle? stopSignal = mark != null ? HostInstance.StopSignal() : null;
        stopSignal?.Reset();   // one left set by a --stop that came after the last host had gone
        if (idleMinutes > 0)
            Write($"stops by itself {idleMinutes} min after the last client leaves ({idleMinutes * 2} min if none comes); --idle-exit 0 keeps it running", console: true);

        WebBridge? web = null;
        if (!noWeb)
        {
            try
            {
                web = new WebBridge(webPort, webOrigins, () => (server.Port, server.Token), log: line => Write(line, console: true));
                Write($"web pages can connect on ws://127.0.0.1:{web.Port} from: {string.Join(", ", webOrigins)}", console: true);
            }
            catch (System.Net.Sockets.SocketException ex)
            {
                Write($"no web bridge: port {webPort} is not available ({ex.Message}). Is another rynth-host running?", console: true);
            }
        }

        while (!stop.IsSet)
        {
            server.Wait(15);
            server.Tick();
            if (stopSignal != null && stopSignal.WaitOne(0))
            {
                Write("asked to stop (--stop: Setup is updating or removing RynthHost)", console: true);
                break;
            }
            if (wake != null && wake.WaitOne(0)) idle.Poke(clock.ElapsedMilliseconds);
            if (idle.Due(clock.ElapsedMilliseconds, server.ClientCount))
            {
                Write("no client for a while: stopping (--idle-exit)", console: true);
                break;
            }
        }
        Write("stopping", console: true);
        web?.Dispose();
        return 0;
    }

    private static int Usage(string problem)
    {
        Console.Error.WriteLine(problem);
        Console.Error.WriteLine("usage: rynth-host --plugin FILE.dll [--plugin ...] [--optional-plugin FILE.dll]... [--suite-dir DIR] [--port N] [--discovery FILE] [--ac-folder DIR] [--command-prefix /word]... [--plugin-log] [--ensure] [--idle-exit MINUTES] [--web-port N] [--web-origin URL]... [--no-web] | rynth-host --stop");
        return 2;
    }
}
