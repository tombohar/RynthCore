// ============================================================================
//  rynth-host (RynthHost) - Rynth as a separate program. A client with a RynthLink client in it
//  connects over the loopback address and its character gets these plugins.
//
//    rynth-host --plugin RynthCore.Plugin.RynthAi.dll [--plugin more.dll]
//                  [--optional-plugin RynthCore.Plugin.RynthSort.dll]...
//                  [--suite-dir DIR] [--port N] [--discovery FILE] [--ac-folder DIR]
//                  [--command-prefix /word]... [--plugin-log]
//                  [--web-port N] [--web-origin URL]... [--no-web]
//
//  With no --plugin, the plugins under <this folder>\plugins\<Name>\RynthCore.Plugin.<Name>.dll are used
//  (the installer puts them there), so a double-click is enough.
//
//  A web page (DreamWeave Web) cannot open a TCP socket, so rynth-host also listens for WebSockets on
//  127.0.0.1:9191 and passes the same frames to itself, filling in the token (Adapter/WebBridge.cs):
//  --web-port       the WebSocket port; default 9191 (the port the page dials)
//  --web-origin     a page that may connect, e.g. http://localhost:3000 while developing; the DreamWeave
//                   sites (play and web-stage) are always allowed
//  --no-web         no WebSocket port at all
//
//  --plugin         a plugin every client gets
//  --optional-plugin a plugin a client gets only when it asks for it by name in its hello
//                   ("plugins": ["RynthSort"]; the name is the file's without
//                   "RynthCore.Plugin." and ".dll")
//  --suite-dir      where the plugins keep their files (RYNTHSUITE_DIR);
//                   default %LOCALAPPDATA%\RynthCore\link
//  --discovery      where to write the port and token clients connect with;
//                   default %LOCALAPPDATA%\RynthCore\link.json
//  --command-prefix typed chat lines that go to the plugins; default /ra /vt /mt /ub
//  --plugin-log     show everything the plugins log (it is always in rynth-host.log)
// ============================================================================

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
        bool showPluginLog = false, noWeb = false;
        int webPort = WebBridge.DefaultPort;
        var webOrigins = new List<string>(WebBridge.DefaultOrigins);

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--plugin-log") { showPluginLog = true; continue; }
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
                default: return Usage($"unknown option or bad value: {a} {v}");
            }
        }
        if (plugins.Count == 0 && optional.Count == 0) plugins.AddRange(InstalledPlugins());
        if (plugins.Count == 0) return Usage("name at least one --plugin (none found under " + Path.Combine(AppContext.BaseDirectory, "plugins") + ")");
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

        using var server = new AdapterServer(new AdapterServerOptions
        {
            Plugins = plugins,
            OptionalPlugins = AdapterPlugins.ByName(optional),
            Switches = new PluginSwitches(Path.Combine(suiteDir, "plugins-off.json")),   // what each player turned off (/rynth off)
            DiscoveryPath = discovery,
            Port = port,
            AcFolder = acFolder,
            CommandPrefixes = prefixes.Count > 0 ? prefixes.ToArray() : new[] { "/ra", "/vt", "/mt", "/ub" },
            Log = line => Write(line, console: true),
            PluginLog = line => Write(line, showPluginLog || line.Contains("[host]", StringComparison.Ordinal)),
        });
        if (optional.Count > 0)
            Write($"optional plugins (a client asks for them by name): {string.Join(" ", optional.Select(AdapterPlugins.Name))}", console: true);
        Write($"waiting for a client on 127.0.0.1:{server.Port} (port and token in {discovery}). Ctrl+C stops.", console: true);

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
        }
        Write("stopping", console: true);
        web?.Dispose();
        return 0;
    }

    /// <summary>The 64-bit plugin builds the installer puts beside the program: plugins\&lt;Name&gt;\RynthCore.Plugin.&lt;Name&gt;.dll.</summary>
    private static IEnumerable<string> InstalledPlugins()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "plugins");
        if (!Directory.Exists(dir)) return Array.Empty<string>();
        return Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .Select(d => Path.Combine(d, $"RynthCore.Plugin.{Path.GetFileName(d)}.dll"))
            .Where(File.Exists);
    }

    private static int Usage(string problem)
    {
        Console.Error.WriteLine(problem);
        Console.Error.WriteLine("usage: rynth-host --plugin FILE.dll [--plugin ...] [--optional-plugin FILE.dll]... [--suite-dir DIR] [--port N] [--discovery FILE] [--ac-folder DIR] [--command-prefix /word]... [--plugin-log] [--web-port N] [--web-origin URL]... [--no-web]");
        return 2;
    }
}
