// ============================================================================
//  rynth-host (RynthHost) - Rynth as a separate program. A client with a RynthLink client in it
//  connects over the loopback address and its character gets these plugins.
//
//    rynth-host --plugin RynthCore.Plugin.RynthAi.dll [--plugin more.dll]
//                  [--optional-plugin RynthCore.Plugin.RynthSort.dll]...
//                  [--suite-dir DIR] [--port N] [--discovery FILE] [--ac-folder DIR]
//                  [--command-prefix /word]... [--plugin-log]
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
        bool showPluginLog = false;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--plugin-log") { showPluginLog = true; continue; }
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
                case "--port" when int.TryParse(v, out port) && port is >= 0 and <= 65535: break;
                default: return Usage($"unknown option or bad value: {a} {v}");
            }
        }
        if (plugins.Count == 0) return Usage("name at least one --plugin");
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

        while (!stop.IsSet)
        {
            server.Wait(15);
            server.Tick();
        }
        Write("stopping", console: true);
        return 0;
    }

    private static int Usage(string problem)
    {
        Console.Error.WriteLine(problem);
        Console.Error.WriteLine("usage: rynth-host --plugin FILE.dll [--plugin ...] [--optional-plugin FILE.dll]... [--suite-dir DIR] [--port N] [--discovery FILE] [--ac-folder DIR] [--command-prefix /word]... [--plugin-log]");
        return 2;
    }
}
