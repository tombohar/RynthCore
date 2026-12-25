// ============================================================================
//  TestPlugin - the plugin the server under test loads: this assembly, loaded a
//  second time in the plugin's own context. Each "/ra ..." command calls the host
//  API and writes what it answered to chat, which reaches the client as a PRINT.
// ============================================================================

using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ImGuiNET;
using RynthCore.PluginSdk;

namespace AdapterTests;

public static unsafe class TestPlugin
{
    private static RynthCoreHost _host;
    private static bool _ready;
    private static int _pressed;
    // What the plugin has been told, for /ra stats: the replay tests read it back through chat.
    private static int _creates, _logins, _busyUp, _busyDown;
    private static bool _sawHistoryChat;
    // Lines in the world it draws every tick (/ra shapes N), as RynthAi draws its route.
    private static int _lines;
    // A picture made from its own pixels (/ra picture on, API v104), drawn at (320,110)-(360,150) until /ra picture off.
    private static IntPtr _picture;

    /// <summary>A chat line the tests put in a client's history (and later send live); the plugin remembers having seen it.</summary>
    public const string HistoryLine = "line from the log";

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnCreateObject", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void OnCreateObject(uint id) => _creates++;

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnLoginComplete", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void OnLoginComplete() => _logins++;

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnBusyCountIncremented", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void OnBusyUp() => _busyUp++;

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnBusyCountDecremented", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void OnBusyDown() => _busyDown++;

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnChatWindowText", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void OnChatWindowText(IntPtr text, int chatType, int* eat)
    {
        if ((Marshal.PtrToStringUni(text) ?? "").Contains(HistoryLine, StringComparison.Ordinal)) _sawHistoryChat = true;
    }

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginInit", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int Init(RynthCoreApiNative* api)
    {
        _host = new RynthCoreHost(*api);
        _ready = true;
        return 0;
    }

    /// <summary>Each tick: the lines /ra shapes asked for, from (i, 1, 0) to (i, 1, 10) in the player's landblock.</summary>
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginTick", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void Tick()
    {
        if (!_ready || !_host.HasNav3D) return;
        for (int i = 0; i < _lines; i++) _host.Nav3DAddLine(i, 1f, 0f, i, 1f, 10f, 0.1f, 0xFF00FF00);
    }

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginShutdown", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void Shutdown() => _ready = false;

    /// <summary>
    /// A panel as a real plugin draws one: a fixed window with a line of text and a button. The button is at
    /// (120,140)-(240,170) on screen; pressing it says so in chat.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "RynthPluginRenderOverlay", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void RenderOverlay()
    {
        if (!_ready || _host.ImGuiContext == IntPtr.Zero) return;
        ImGui.SetCurrentContext(_host.ImGuiContext);
        ImGui.SetNextWindowPos(new Vector2(100, 100));
        ImGui.SetNextWindowSize(new Vector2(300, 120));
        ImGui.Begin("Rynth test", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings);
        ImGui.Text($"hello panel {_pressed}");
        ImGui.SetCursorPos(new Vector2(20, 40));
        if (ImGui.Button("Press me", new Vector2(120, 30)))
        {
            _pressed++;
            _host.WriteToChat($"pressed {_pressed}", 0);
        }
        if (_picture != IntPtr.Zero)
        {
            ImGui.SetCursorScreenPos(new Vector2(320, 110));
            ImGui.Image(_picture, new Vector2(40, 40));
        }
        ImGui.End();
    }

    private static string Picture(bool on)
    {
        if (!on)
        {
            _host.ReleaseTexture(_picture);
            _picture = IntPtr.Zero;
            return "picture off";
        }
        var rgba = new byte[8 * 8 * 4];
        for (int i = 0; i < rgba.Length; i += 4) (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (250, 40, 10, 255);
        _picture = _host.CreateTexture(rgba, 8, 8);
        return $"picture {_host.HasCreateTexture} {_picture != IntPtr.Zero}";
    }

    [UnmanagedCallersOnly(EntryPoint = "RynthPluginOnChatBarEnter", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static void OnChatBarEnter(IntPtr text, int* eat)
    {
        string[] words = (Marshal.PtrToStringUni(text) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (_ready && words is ["/radar", "arrow", ..]) { _host.WriteToChat("arrow " + string.Join(' ', words.Skip(2)), 0); *eat = 1; return; }
        if (!_ready || words.Length < 2 || words[0] != "/ra") return;
        *eat = 1;
        uint Hex(int i) => i < words.Length ? uint.Parse(words[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;
        float Number(int i) => i < words.Length ? float.Parse(words[i], CultureInfo.InvariantCulture) : 0;
        // A list, as /ra help prints one: line after line with no pause.
        if (words[1] == "list")
        {
            _host.WriteToChat("list one", 0);
            _host.WriteToChat("list two", 0);
        }
        string reply = words[1] switch
        {
            "list" => "list three",
            "ping" => $"pong {_host.GetPlayerId():X8}",
            "use" => $"use {_host.UseObject(Hex(2))}",
            "cast" => $"cast {_host.CastSpell(Hex(2), (int)Number(3))}",
            "walk" => $"walk {_host.SetAutoRun(true)}",
            "stop" => $"stop {_host.StopCompletely()}",
            "face" => $"face {_host.TurnToHeading(Number(2))}",
            "jump" => $"jump {_host.TapJump()}",
            "leap" => $"leap {_host.LaunchJumpWithMotion(false, true, false, false, true)}",
            "select" => $"select {_host.SelectItem(Hex(2))}",
            "selected" => $"selected {_host.GetSelectedItemId():X8}",
            "stats" => $"stats creates={_creates} logins={_logins} up={_busyUp} down={_busyDown} history={_sawHistoryChat}",
            "picture" => Picture(words.Length > 2 && words[2] == "on"),
            "datdir" => $"datdir {(_host.HasClientDataFolder ? _host.GetClientDataFolder() : "none")}",
            "shapes" => $"shapes {_lines = (int)Number(2)}",
            "w2s" => _host.WorldToScreen(Number(2), Number(3), Number(4), out float sx, out float sy)
                ? string.Create(CultureInfo.InvariantCulture, $"w2s {sx:F0} {sy:F0}") : "w2s none",
            "lasterror" => _host.TryGetLastWeenieError(out int seq, out uint error, out _, out _) ? $"lasterror {seq} {error:X}" : "lasterror none",
            _ => $"unknown {words[1]}",
        };
        _host.WriteToChat(reply, 0);
    }
}
