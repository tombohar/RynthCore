// ============================================================================
//  RynthCore.Engine - ImGui/ImGuiPopOuts.cs
//  Popped-out ImGui panels (docs/IMGUI_PARITY_PLAN.md §4.2, P5): a panel
//  popped out of the client is still its ImGui face, drawn by the engine into
//  its own window. No ImGui multi-viewport.
//
//  Per pop-out:
//    • a LayeredWindow owned by AC's window (non-activating, hidden from
//      Alt-Tab, moves and resizes without the OS modal loop), created on the
//      game thread by a posted message, never inline in EndScene;
//    • a secondary ImGui context sharing the main font atlas, fed from that
//      window's mouse messages, plus keys and the wheel routed from the game
//      window (the pop-out never takes focus, so AC keeps rendering);
//    • a PopOutSurface: render target → readback → UpdateLayeredWindow.
//  A pop-out renders at up to 30 Hz, and on every frame for a few frames after
//  input so clicks and typing feel immediate.
//
//  Tooltips and popups: the context's display is the monitor's work area, with
//  the panel drawn where it really is on it, so ImGui places a tooltip or menu
//  as it would in the client (flipping at the screen's edges). The picture is
//  the panel plus a transparent margin holding whatever reaches past it; with
//  nothing out there the margin is 0 and the picture is just the panel. The
//  window grows by the margin and moves so the panel stays put (LayeredWindow
//  .Present). Before this, the window was the panel and a tooltip below the
//  one-button-high popped-out bar was cut off at its edge. A tooltip in the
//  margin lets clicks through; a menu, or a window of the face's own drawn
//  past the panel (RynthAi's dashboard drawers, 2026-10-24), takes them where
//  it is drawn (transparent pixels still let them through).
//
//  Threads: everything here runs on AC's main thread, which both renders
//  (EndScene) and dispatches the game and pop-out WndProcs. No locks.
//  Shutdown releases every window, context and D3D surface; nothing survives
//  an engine reload.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using ImGuiNET;
using RynthCore.Engine.UI;

namespace RynthCore.Engine.ImGuiBackend;

internal static unsafe class ImGuiPopOuts
{
    private const uint WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_CHAR = 0x0102, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
    private const uint WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_RBUTTONDOWN = 0x0204,
        WM_RBUTTONUP = 0x0205, WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_MOUSEWHEEL = 0x020A, WM_MOUSEHWHEEL = 0x020E;
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;
    private const int HotFramesAfterInput = 4;
    private const int MaxContentSide = 4096;   // a size-to-content pop-out's largest size (px)
    private const int MarginStep = 32;         // margins grow in steps, so a tooltip that follows the mouse doesn't resize the window every frame
    private const float OverflowSlack = 2f;    // anti-aliased edges reach ~1 px past the panel: not a tooltip
    // A margin's largest size (px). Room for any tooltip or menu; it bounds the readback
    // if something follows the mouse far off the panel (the inventory's drag ghost).
    private const int MaxMargin = 640;
    private static readonly long FrameInterval = Stopwatch.Frequency / 30;       // hovered or just used
    // Otherwise the face's own idle rate (IImGuiPanel.PopOutIdleHz, default 10 Hz).

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref POINT p);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    private readonly record struct InputMessage(uint Msg, IntPtr WParam, IntPtr LParam);

    private sealed class PopOut
    {
        public required string Title;
        public required IntPtr Context;
        public int Left, Top, Width, Height;          // requested geometry (screen px)
        public int CaptionHeight, CaptionRightInset;  // native drag band (px)
        public LayeredWindow? Window;
        public bool Visible;
        public readonly PopOutSurface Surface = new();
        public readonly List<InputMessage> Input = new(32);
        public readonly bool[] Buttons = new bool[3];
        public long LastFrameTicks;
        public int ThemeApplied;                      // RynthTheme.Version this context's style was coloured at
        public int HotFrames = HotFramesAfterInput;
        public bool WantTextInput, DropTextFocus;
        public bool Hovered;
        // A pop-out that isn't a panel (the bar): its own draw, sized to its content.
        public Action<float, Vector2>? Draw;
        public Action<int, int>? OnMoved;
        public bool SizeToContent, ResizeGrip = true;
        // Left/Top are the saved spot (not where a docked panel sat): it follows the game window (UI/PopOutPlacement).
        public bool FromSaved;
        // Its home (the saved spot) versus where the window is: a pull onto the screen is never saved (2026-11-27).
        public readonly PopOutHome Home = new();
        public Vector2 ContentSize;
        public int ShownWidth, ShownHeight;           // the picture size last pushed
        public long IdleInterval = Stopwatch.Frequency / 10;
        public ulong LastHash;
        // The context's display (the work area around the panel) and the panel's place on it.
        public int OriginX, OriginY, DisplayW, DisplayH;
        // The picture's margins around the panel (px): room for tooltips and popups.
        public int MarginL, MarginT, MarginR, MarginB;
        // Cost, for /rc imgui diag: frames built / pictures pushed, and the time spent.
        public long Built, Pushed, BuildTicks, PushTicks;
        // Typing: the first key not yet drawn (ticks), and key-to-screen times for the log.
        public long PendingKeyAt;
        public bool ShowsChatTyping;                  // the face's IImGuiPanel.ShowsChatTyping, refreshed each frame
        public bool TopFollowsCtrl;                   // the face's IImGuiPanel.TopFollowsCtrl, refreshed each frame
        public bool CtrlSeen;                         // Ctrl at the last RenderAll (a change redraws a TopFollowsCtrl face)
        public int Keys;
        public long KeySumTicks, KeyMaxTicks, KeyLogAt;
    }

    private static readonly Dictionary<string, PopOut> Pops = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<PopOut> Order = new();
    private static PopOut? _current;       // the pop-out whose frame is being built
    private static PopOut? _keyboard;      // the pop-out typing into a text box
    private static int _loggedErrors;

    /// <summary>True while a pop-out's ImGui frame is being built (inside a face's Draw). AC thread.</summary>
    public static bool InPopOutFrame => _current != null;

    private static int _mainFrame;

    /// <summary>
    /// The main context's ImGui frame number, the same inside a pop-out's frame (whose own
    /// context counts its frames from 0): for frame-numbered state shared across contexts
    /// (a script window's local values and its replay budget, ScriptWindowReplay). AC thread.
    /// </summary>
    public static int FrameNumber =>
        _current != null || ImGuiNET.ImGui.GetCurrentContext() == IntPtr.Zero ? _mainFrame : ImGuiNET.ImGui.GetFrameCount();

    /// <summary>
    /// Records the main context's frame number for <see cref="FrameNumber"/>. Call right after
    /// the main context's NewFrame, with it current (EngineFrameController.BuildImGuiFrame):
    /// the main context is not current when the pop-outs render. AC thread.
    /// </summary>
    public static void NoteMainFrame() => _mainFrame = ImGuiNET.ImGui.GetFrameCount();

    /// <summary>
    /// Where a popped-out face puts its window (its top-left in the pop-out's ImGui
    /// coordinates): the panel's place on the work area. (0,0) outside a pop-out frame.
    /// AC thread, in the draw.
    /// </summary>
    public static Vector2 PanelOrigin => _current is { } pop ? new Vector2(pop.OriginX, pop.OriginY) : Vector2.Zero;

    public static bool IsPopped(string title) => Pops.ContainsKey(title);

    /// <summary>
    /// A pop-out's text box holds the keyboard: the game WndProc routes keys to it
    /// (RouteInput) and lets none of them reach AC. AC thread.
    /// </summary>
    public static bool HasTextFocus => _keyboard is { WantTextInput: true };

    /// <summary>The pop-out typing into a text box, or null (for the input log). AC thread.</summary>
    public static string? TextFocusTitle => _keyboard is { WantTextInput: true } k ? k.Title : null;

    /// <summary>
    /// True when the cursor is over <paramref name="title"/>'s pop-out window right now
    /// (UiDropTargets: an AC item released over a popped-out panel). AC thread.
    /// </summary>
    public static bool IsCursorOver(string title)
    {
        if (!Pops.TryGetValue(title, out PopOut? pop) || pop.Window == null || pop.Window.Hwnd == IntPtr.Zero)
            return false;
        return GetCursorPos(out POINT cursor) && WindowFromPoint(cursor) == pop.Window.Hwnd;
    }

    /// <summary>The screen position of the game window's client origin (to place a pop-out where the docked panel was).</summary>
    public static Vector2 ClientOriginOnScreen()
    {
        var p = new POINT();
        IntPtr game = Win32Backend.GameHwnd;
        if (game != IntPtr.Zero) ClientToScreen(game, ref p);
        return new Vector2(p.X, p.Y);
    }

    /// <summary>
    /// The game window's client area on the screen; false while it is minimized or there is none
    /// (a minimized window's client sits at -32000). Any thread.
    /// </summary>
    public static bool TryGetGameClientOnScreen(out ScreenRect client)
    {
        client = default;
        IntPtr game = Win32Backend.GameHwnd;
        if (game == IntPtr.Zero || IsIconic(game) || !GetClientRect(game, out RECT r)) return false;
        var p = new POINT();
        if (!ClientToScreen(game, ref p)) return false;
        client = ScreenRect.FromSize(p.X, p.Y, r.Right - r.Left, r.Bottom - r.Top);
        return !client.IsEmpty;
    }

    /// <summary>
    /// Pops a panel out at the given screen geometry. Call with the main context
    /// current (its font atlas is shared). <paramref name="fromSaved"/>: the geometry is the
    /// saved spot (panel_state.txt), which then follows the game window if it moved since
    /// (UI/PopOutPlacement). AC thread.
    /// </summary>
    public static void Open(string title, int left, int top, int width, int height, int captionHeight, int captionRightInset, float uiScale,
        Action<float, Vector2>? draw = null, Action<int, int>? onMoved = null, bool sizeToContent = false, bool resizable = true,
        bool fromSaved = false)
    {
        if (Pops.ContainsKey(title)) return;
        IntPtr main = ImGuiNET.ImGui.GetCurrentContext();
        if (main == IntPtr.Zero) return;

        IntPtr ctx = ImGuiNET.ImGui.CreateContext(ImGuiNET.ImGui.GetIO().Fonts);
        ImGuiNET.ImGui.SetCurrentContext(ctx);
        try
        {
            ImGuiIOPtr io = ImGuiNET.ImGui.GetIO();
            io.NativePtr->IniFilename = null;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;
            RynthTheme.Apply(ImGuiNET.ImGui.GetStyle(), uiScale);
        }
        finally
        {
            ImGuiNET.ImGui.SetCurrentContext(main);
        }

        var pop = new PopOut
        {
            Title = title, Context = ctx,
            Left = left, Top = top, Width = Math.Max(80, width), Height = Math.Max(40, height),
            CaptionHeight = captionHeight, CaptionRightInset = captionRightInset,
            Draw = draw, OnMoved = onMoved, SizeToContent = sizeToContent, ResizeGrip = resizable && !sizeToContent,
            FromSaved = fromSaved,
        };
        Pops[title] = pop;
        Order.Add(pop);
        // Creating an HWND from inside EndScene isn't safe: the game WndProc does it.
        if (!Win32Backend.PostToGameThread(() => CreateWindow(pop)))
            RynthLog.UI($"ImGuiPopOuts: {title}: no game window to create the pop-out from.");
    }

    /// <summary>
    /// The UI scale changed (the interface text size, UI/InterfaceTextSize): every pop-out's own context gets
    /// the base style at the new scale (each was made at the scale of its day), and its native drag band
    /// (the title bar's height and the buttons' width, in px) grows or shrinks with it. The window's own size
    /// is the player's. Call with the main context current. AC thread.
    /// </summary>
    public static void OnUiScaleChanged(float oldScale, float newScale)
    {
        if (oldScale <= 0f || newScale <= 0f || oldScale == newScale || Pops.Count == 0) return;
        IntPtr main = ImGuiNET.ImGui.GetCurrentContext();
        float ratio = newScale / oldScale;
        foreach (PopOut pop in Pops.Values)
        {
            pop.CaptionHeight = (int)MathF.Round(pop.CaptionHeight * ratio);
            pop.CaptionRightInset = (int)MathF.Round(pop.CaptionRightInset * ratio);
            if (pop.Window != null)
            {
                pop.Window.CaptionHeight = pop.CaptionHeight;
                pop.Window.CaptionRightInset = pop.CaptionRightInset;
            }
            pop.HotFrames = Math.Max(pop.HotFrames, HotFramesAfterInput);   // redraw at the new size
            if (pop.Context == IntPtr.Zero) continue;
            ImGuiNET.ImGui.SetCurrentContext(pop.Context);
            try { RynthTheme.Apply(ImGuiNET.ImGui.GetStyle(), newScale); }
            finally { ImGuiNET.ImGui.SetCurrentContext(main); }
            pop.ThemeApplied = 0;   // Apply reset the colours too: RefreshStyle re-reads the theme
        }
    }

    private static void CreateWindow(PopOut pop)
    {
        if (!Pops.TryGetValue(pop.Title, out PopOut? live) || live != pop || pop.Window != null) return;
        try
        {
            bool haveClient = TryGetGameClientOnScreen(out ScreenRect client);
            // A saved spot over the game window stays on it when the game window opened somewhere else
            // (the launcher, another client's layout, a window dragged since): 2026-11-24 report.
            bool followed = false;
            if (pop.FromSaved && haveClient
                && PanelStateStore.TryGetValue(PopOutPlacement.AnchorKey(pop.Title), out string anchorText)
                && PopOutPlacement.TryParseAnchor(anchorText, out ScreenRect savedClient)
                && PopOutPlacement.FollowGameWindow(ref pop.Left, ref pop.Top, pop.Width, pop.Height, savedClient, client))
            {
                followed = true;
                RynthLog.UI($"ImGuiPopOuts: {pop.Title}: the game window moved from ({savedClient.Left},{savedClient.Top}) to ({client.Left},{client.Top}) since its spot was saved; moved with it to ({pop.Left},{pop.Top}).");
            }
            // That spot is its home. One off the screen (a monitor since unplugged, a bad save) is drawn pulled
            // onto it; the home is kept and saved, and it goes back there when it fits (a display change).
            int homeLeft = pop.Left, homeTop = pop.Top;
            bool pulled = LayeredWindow.ClampToWorkArea(ref pop.Left, ref pop.Top, pop.Width, pop.Height);
            var window = new LayeredWindow(pop.Width, pop.Height, pop.Left, pop.Top, Win32Backend.GameHwnd)
            {
                CaptionHeight = pop.CaptionHeight,
                CaptionRightInset = pop.CaptionRightInset,
                ResizeGripEnabled = pop.ResizeGrip,
            };
            window.OnInput = (msg, wParam, lParam, _, _) => OnWindowInput(pop, msg, wParam, lParam);
            window.OnResized = (_, _) => pop.HotFrames = Math.Max(pop.HotFrames, 2);
            window.OnMoved = (x, y) => NotifyMoved(pop, window, x, y);
            window.OnResizeEnd = (w, h) => NotifyResized(pop, window, w, h);
            LayeredWindow.ClaimTitle(pop.Title, window.Hwnd);
            pop.Window = window;
            pop.HotFrames = HotFramesAfterInput;
            RynthLog.UI($"ImGuiPopOuts: {pop.Title} popped out at ({pop.Left},{pop.Top}) {pop.Width}x{pop.Height}.");
            // The spot it opened from is the one saved, with the game window it goes with: the home, never a pull.
            pop.Home.Set(homeLeft, homeTop);
            if (followed) NotifyMoved(pop, window, homeLeft, homeTop);
            else if (haveClient) SaveAnchor(pop.Title, client);
            if (pulled)
            {
                pop.Home.DrawnAt(pop.Left, pop.Top);
                RynthLog.UI($"ImGuiPopOuts: {pop.Title}: its spot {pop.Home.HomeXy} is off the screen; drawn at ({pop.Left},{pop.Top}). Its home is kept and saved; it goes back when it fits.");
            }
        }
        catch (Exception ex)
        {
            RynthLog.UI($"ImGuiPopOuts: {pop.Title}: window creation failed ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>
    /// The window moved (a drag ended, a gather, or it was pulled back onto the screen with no pull in place):
    /// that spot is its home now, and saved. A pull for a display change never comes here. AC thread.
    /// </summary>
    private static void NotifyMoved(PopOut pop, LayeredWindow window, int x, int y)
    {
        pop.Home.Set(x, y);
        if (pop.OnMoved != null) pop.OnMoved(x, y);
        else ImGuiPanelHost.OnPopOutGeometry(pop.Title, x, y, window.Width, window.Height);
        if (TryGetGameClientOnScreen(out ScreenRect client)) SaveAnchor(pop.Title, client);
    }

    /// <summary>
    /// The engine moved the game window (AcWindowChrome: the placement after the login, a borderless switch) from
    /// <paramref name="from"/> to <paramref name="to"/> (its client area on the screen). Every pop-out whose home was
    /// over it moves as far (UI/PopOutPlacement.FollowGameWindow, the open's rule), and that home is saved with the
    /// game window it goes with; one off the screen is drawn pulled onto it, its home kept. One being dragged is left
    /// to the drag. 2026-12-02: a client opens at the launch spot and the engine puts it back at its saved spot a few
    /// seconds after the login; the pop-outs followed the launch spot at their open and stayed there (the chat 317 px
    /// right of its place), and that spot was saved. AC thread (the game WndProc).
    /// </summary>
    public static void FollowGameWindowMove(ScreenRect from, ScreenRect to, string why)
    {
        if (Order.Count == 0) return;
        foreach (PopOut pop in Order.ToArray())
        {
            LayeredWindow? window = pop.Window;
            if (window == null || window.Hwnd == IntPtr.Zero || window.IsDragging) continue;
            // From its home, never from where it is drawn (a pull onto the screen is not its spot).
            int homeLeft = pop.Home.IsSet ? pop.Home.Left : window.ScreenLeft;
            int homeTop = pop.Home.IsSet ? pop.Home.Top : window.ScreenTop;
            if (!PopOutPlacement.FollowGameWindow(ref homeLeft, ref homeTop, window.Width, window.Height, from, to)) continue;
            int left = homeLeft, top = homeTop;
            LayeredWindow.ClampToWorkArea(ref left, ref top, window.Width, window.Height);
            int fromX = window.ScreenLeft, fromY = window.ScreenTop;
            if (left != fromX || top != fromY) window.Move(left, top);   // no OnMoved: saved below, from the home
            pop.LastHash = 0;             // redrawn where it is now (its tooltips' display moves with it)
            pop.HotFrames = Math.Max(pop.HotFrames, 2);
            NotifyMoved(pop, window, homeLeft, homeTop);   // the home, with the game window it goes with
            pop.Home.DrawnAt(left, top);
            RynthLog.UI($"ImGuiPopOuts: {pop.Title}: {why}, ({from.Left},{from.Top}) to ({to.Left},{to.Top}); moved with it from ({fromX},{fromY}) to ({left},{top})"
                + (pop.Home.Pulled ? $", its home {pop.Home.HomeXy} pulled onto the screen." : "."));
        }
    }

    /// <summary>A pop-out's resize ended: its spot and size are saved (ImGuiPanelHost), with the game window. AC thread.</summary>
    private static void NotifyResized(PopOut pop, LayeredWindow window, int width, int height)
    {
        pop.Home.Set(window.ScreenLeft, window.ScreenTop);   // resized where it is: the player's spot now
        ImGuiPanelHost.OnPopOutGeometry(pop.Title, window.ScreenLeft, window.ScreenTop, width, height);
        if (TryGetGameClientOnScreen(out ScreenRect client)) SaveAnchor(pop.Title, client);
    }

    /// <summary>Saves the game window's client rectangle that a pop-out's saved spot goes with (UI/PopOutPlacement).</summary>
    private static void SaveAnchor(string title, ScreenRect client)
    {
        string key = PopOutPlacement.AnchorKey(title), text = PopOutPlacement.FormatAnchor(client);
        UiBackgroundWriter.Enqueue($"pop-out anchor {title}", () => PanelStateStore.SetValue(key, text));
    }

    /// <summary>
    /// "Bring the windows back" (Settings > Interface, /rc layout here): every open pop-out (panels,
    /// the popped-out bar) moves onto the game window, in a cascade from its top-left, and the spots
    /// are saved. <paramref name="reply"/> gets the answer (text, ok). Any thread: the moves run on
    /// the game thread.
    /// </summary>
    public static void RequestGather(Action<string, bool> reply)
    {
        if (!Win32Backend.PostToGameThread(() => Gather(reply)))
            reply("No game window to bring the windows onto.", false);
    }

    private static void Gather(Action<string, bool> reply)
    {
        if (!TryGetGameClientOnScreen(out ScreenRect client))
        {
            reply("The game window is minimized: restore it, then bring the windows back.", false);
            return;
        }
        int moved = 0, n = 0;
        foreach (PopOut pop in Order.ToArray())
        {
            LayeredWindow? window = pop.Window;
            if (window == null || window.Hwnd == IntPtr.Zero) continue;
            var (x, y) = PopOutPlacement.GatherSpot(n++, window.Width, window.Height, client, EngineFrameController.FontScale);
            LayeredWindow.ClampToWorkArea(ref x, ref y, window.Width, window.Height);
            if (x != window.ScreenLeft || y != window.ScreenTop)
            {
                window.Move(x, y);
                moved++;
            }
            NotifyMoved(pop, window, window.ScreenLeft, window.ScreenTop);
        }
        RynthLog.UI($"ImGuiPopOuts: brought {n} pop-out(s) onto the game window at ({client.Left},{client.Top}) {client.Width}x{client.Height}; {moved} moved.");
        reply(PopOutPlacement.GatherReply(n, moved), true);
    }

    /// <summary>
    /// A display change is over (a monitor added or removed: UI/DisplayLayoutWatch). Each pop-out is placed from
    /// its home (UI/PopOutPlacement.AfterDisplayChange): one whose home is now partly or wholly off every monitor
    /// is drawn pulled onto a work area (the one it is mostly on, else the game window's), and one whose home fits
    /// again goes back there. Nothing is saved: the home stays the player's spot. AC thread (the game WndProc).
    /// </summary>
    public static void OnDisplayChanged()
    {
        if (Order.Count == 0) return;
        List<ScreenRect> areas = LayeredWindow.WorkAreas();
        if (areas.Count == 0)
        {
            RynthLog.UI("ImGuiPopOuts: the display changed, but no monitor was found; the pop-outs stay where they are.");
            return;
        }
        ScreenRect? game = TryGetGameClientOnScreen(out ScreenRect client) ? client : null;
        int pulled = 0, home = 0, n = 0;
        foreach (PopOut pop in Order.ToArray())
        {
            LayeredWindow? window = pop.Window;
            if (window == null || window.Hwnd == IntPtr.Zero || window.IsDragging) continue;   // a drag places it itself
            n++;
            int fromX = window.ScreenLeft, fromY = window.ScreenTop;
            PopOutPlacement.DisplayPlace p = pop.Home.OnDisplayChange(fromX, fromY, window.Width, window.Height, areas, game);
            if (p.Step == PopOutPlacement.DisplayStep.Stay) continue;
            window.Move(p.Left, p.Top);   // no OnMoved: not the player's move, nothing saved
            pop.LastHash = 0;             // redrawn where it is now (its tooltips' display moves with it)
            pop.HotFrames = Math.Max(pop.HotFrames, 2);
            if (p.Step == PopOutPlacement.DisplayStep.Pull)
            {
                pulled++;
                RynthLog.UI($"ImGuiPopOuts: {pop.Title}: its home {pop.Home.HomeXy} {window.Width}x{window.Height} is off the screen now; drawn at ({p.Left},{p.Top}) (it was at ({fromX},{fromY})). Not saved; it goes back when it fits.");
            }
            else
            {
                home++;
                RynthLog.UI($"ImGuiPopOuts: {pop.Title}: its home {pop.Home.HomeXy} fits the screen again; back there from ({fromX},{fromY}).");
            }
        }
        RynthLog.UI($"ImGuiPopOuts: display change: {n} pop-out(s) on {areas.Count} monitor(s); {pulled} pulled onto the screen, {home} back home.");
    }

    /// <summary>Closes a pop-out: its window, surfaces and context. AC thread.</summary>
    public static void Close(string title)
    {
        if (!Pops.Remove(title, out PopOut? pop)) return;
        Order.Remove(pop);
        if (_keyboard == pop) _keyboard = null;
        ImGuiTextFocus.ForgetPopOut(title);
        try { pop.Window?.Dispose(); } catch (Exception ex) { RynthLog.UI($"ImGuiPopOuts: {title} window dispose threw {ex.Message}"); }
        pop.Window = null;
        pop.Surface.Dispose();
        ImGuiFonts.WaitForWorkers();   // no context goes while a font worker runs (ImGuiFonts, re-bake note)
        ImGuiNET.ImGui.DestroyContext(pop.Context);   // restores the current context
        RynthLog.UI($"ImGuiPopOuts: {title} closed.");
    }

    /// <summary>
    /// The main context's font atlas was replaced (ImGuiFonts re-bake): every pop-out
    /// shares it, so each one's context is pointed at the new atlas too. AC thread,
    /// between frames.
    /// </summary>
    public static void ReplaceFontAtlas(IntPtr oldAtlas, IntPtr newAtlas)
    {
        if (Order.Count == 0) return;
        IntPtr previous = ImGuiNET.ImGui.GetCurrentContext();
        try
        {
            foreach (PopOut pop in Order)
            {
                ImGuiNET.ImGui.SetCurrentContext(pop.Context);
                ImGuiIOPtr io = ImGuiNET.ImGui.GetIO();
                if ((IntPtr)io.NativePtr->Fonts == oldAtlas)
                    io.NativePtr->Fonts = (ImFontAtlas*)newAtlas;
                pop.LastHash = 0;   // redraw with the new glyphs even if the lists hash the same
            }
        }
        finally
        {
            ImGuiNET.ImGui.SetCurrentContext(previous);
        }
    }

    /// <summary>Engine shutdown / reload: every pop-out goes. Any thread that may touch the device.</summary>
    /// <summary>
    /// The device is about to be Reset (D3D9.DeviceResetHook): release every
    /// pop-out's D3DPOOL_DEFAULT surfaces, or the Reset fails and AC stops with
    /// "Could not initialize Direct3D". They are recreated on the next frame;
    /// the windows keep their last picture meanwhile. AC thread. Returns the
    /// number of pop-outs released.
    /// </summary>
    public static int ReleaseDeviceResources()
    {
        int released = 0;
        foreach (PopOut pop in Order)
        {
            pop.Surface.Dispose();
            pop.LastHash = 0;   // draw the next frame even if nothing changed
            released++;
        }
        return released;
    }

    public static void Shutdown()
    {
        var titles = new List<string>(Pops.Keys);
        foreach (string title in titles) Close(title);
    }

    /// <summary>
    /// A size-to-content pop-out's draw reports how big its content came out;
    /// the window takes that size on the next frame. AC thread, in the draw.
    /// </summary>
    public static void ReportContentSize(Vector2 size)
    {
        PopOut? pop = _current;
        if (pop == null || !pop.SizeToContent || size == pop.ContentSize) return;
        pop.ContentSize = size;
        pop.HotFrames = Math.Max(pop.HotFrames, 2);
    }

    /// <summary>Starts moving the current pop-out's window (a chromeless face dragged by its own surface). AC thread, in a face's Draw.</summary>
    public static void BeginMoveCurrent() => _current?.Window?.BeginContentMove();

    // ── Input ──────────────────────────────────────────────────────────

    private static void OnWindowInput(PopOut pop, uint msg, IntPtr wParam, IntPtr lParam)
    {
        pop.Input.Add(new InputMessage(msg, wParam, lParam));
        pop.HotFrames = HotFramesAfterInput;
        if (msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN)
        {
            // A click in this pop-out ends text entry everywhere else.
            EngineFrameController.DropMainTextFocus();
            foreach (PopOut other in Order)
                if (other != pop && other.WantTextInput) { other.DropTextFocus = true; other.HotFrames = 2; }
        }
    }

    /// <summary>
    /// Called by the game WndProc for every message. True when a pop-out took it:
    /// keys while a pop-out's text box is being edited, and the wheel over a
    /// pop-out. A click on the game ends a pop-out's text edit. AC thread.
    /// </summary>
    public static bool RouteInput(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (Order.Count == 0) return false;
        switch (msg)
        {
            case WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN:
                foreach (PopOut pop in Order)
                    if (pop.WantTextInput) { pop.DropTextFocus = true; pop.HotFrames = 2; }
                return false;

            case WM_MOUSEWHEEL or WM_MOUSEHWHEEL:
            {
                var p = new POINT { X = (short)((long)lParam & 0xFFFF), Y = (short)(((long)lParam >> 16) & 0xFFFF) };
                IntPtr under = WindowFromPoint(p);
                foreach (PopOut pop in Order)
                {
                    if (pop.Window == null || pop.Window.Hwnd != under) continue;
                    OnWindowInput(pop, msg, wParam, lParam);
                    return true;
                }
                return false;
            }

            case WM_KEYDOWN or WM_KEYUP or WM_CHAR or WM_SYSKEYDOWN or WM_SYSKEYUP:
            {
                PopOut? sink = _keyboard;
                if (sink == null || !sink.WantTextInput) return false;
                sink.Input.Add(new InputMessage(msg, wParam, lParam));
                sink.HotFrames = HotFramesAfterInput;
                if (msg is WM_CHAR or WM_KEYDOWN && sink.PendingKeyAt == 0) sink.PendingKeyAt = Stopwatch.GetTimestamp();
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// A key typed into the chat line (Win32Backend's chat capture: the keys never reach a
    /// pop-out's own input). Every shown pop-out of a face that draws the line is redrawn on
    /// the next frame, not at its idle 5 Hz (11-26: typing in a popped-out chat lagged). AC thread.
    /// </summary>
    public static void NoteChatKey()
    {
        if (Order.Count == 0) return;
        long now = Stopwatch.GetTimestamp();
        foreach (PopOut pop in Order)
        {
            if (!pop.Visible || !pop.ShowsChatTyping) continue;
            pop.HotFrames = HotFramesAfterInput;
            if (pop.PendingKeyAt == 0) pop.PendingKeyAt = now;
        }
    }

    /// <param name="offsetX">Added to a message's client x to make it ImGui's (the window's origin in ImGui coordinates).</param>
    private static void FeedInput(PopOut pop, ImGuiIOPtr io, int offsetX, int offsetY)
    {
        foreach (InputMessage m in pop.Input)
        {
            // Mouse messages from the window carry the position (client coords). It has to
            // reach ImGui before the button: a press is applied where ImGui last saw the
            // mouse, and an idle pop-out may last have seen it outside the window, so a
            // quick grab of a drag surface pressed nothing (Tom, 2026-09-29: the popped-out
            // dashboard wouldn't move). Wheel lParams are screen coordinates: skipped.
            if (m.Msg is WM_MOUSEMOVE or WM_LBUTTONDOWN or WM_LBUTTONUP or WM_RBUTTONDOWN or WM_RBUTTONUP or WM_MBUTTONDOWN or WM_MBUTTONUP)
                io.AddMousePosEvent((short)((long)m.LParam & 0xFFFF) + offsetX, (short)(((long)m.LParam >> 16) & 0xFFFF) + offsetY);
            switch (m.Msg)
            {
                case WM_LBUTTONDOWN: SetButton(pop, io, 0, true); break;
                case WM_LBUTTONUP: SetButton(pop, io, 0, false); break;
                case WM_RBUTTONDOWN: SetButton(pop, io, 1, true); break;
                case WM_RBUTTONUP: SetButton(pop, io, 1, false); break;
                case WM_MBUTTONDOWN: SetButton(pop, io, 2, true); break;
                case WM_MBUTTONUP: SetButton(pop, io, 2, false); break;
                case WM_MOUSEWHEEL: io.AddMouseWheelEvent(0f, (short)((long)m.WParam >> 16) / 120f); break;
                case WM_MOUSEHWHEEL: io.AddMouseWheelEvent((short)((long)m.WParam >> 16) / 120f, 0f); break;
                case WM_KEYDOWN or WM_SYSKEYDOWN or WM_KEYUP or WM_SYSKEYUP:
                {
                    ImGuiKey key = Win32Backend.VkToImGuiKey((int)(long)m.WParam);
                    if (key != ImGuiKey.None) io.AddKeyEvent(key, m.Msg is WM_KEYDOWN or WM_SYSKEYDOWN);
                    break;
                }
                case WM_CHAR:
                {
                    uint ch = (uint)(long)m.WParam;
                    if (ch > 0 && ch < 0x10000) io.AddInputCharacter(ch);
                    break;
                }
            }
        }
        pop.Input.Clear();
    }

    private static void SetButton(PopOut pop, ImGuiIOPtr io, int button, bool down)
    {
        if (pop.Buttons[button] == down) return;
        pop.Buttons[button] = down;
        io.AddMouseButtonEvent(button, down);
    }

    // ── Frames ─────────────────────────────────────────────────────────

    /// <summary>
    /// Draws and presents every pop-out that is due. <paramref name="live"/> is
    /// false between characters: pop-outs hide, like the in-client panels.
    /// AC thread, inside EndScene, after the main frame.
    /// </summary>
    public static void RenderAll(IntPtr device, float uiScale, bool live)
    {
        if (Order.Count == 0) return;
        if (!live)
        {
            foreach (PopOut pop in Order)
                if (pop.Visible) { pop.Window?.Hide(); pop.Visible = false; }
            return;
        }

        // No ImGui call before a pop-out's own context is current: the main context is NOT current
        // here (EngineFrameController restores the previous one, normally none, after each frame), and
        // igGetFrameCount with no context is an access violation that ends the client (11-10). The main
        // frame number comes from NoteMainFrame instead.
        IntPtr previous = ImGuiNET.ImGui.GetCurrentContext();
        long now = Stopwatch.GetTimestamp();
        bool ctrl = (GetKeyState(VK_CONTROL) & 0x8000) != 0;
        try
        {
            for (int i = 0; i < Order.Count; i++)
            {
                PopOut pop = Order[i];
                if (pop.Window == null || pop.Window.Hwnd == IntPtr.Zero) continue;
                // A face whose top follows Ctrl (the chat's Minimal mode): a press or release redraws it now.
                if (pop.TopFollowsCtrl && pop.CtrlSeen != ctrl) pop.HotFrames = Math.Max(pop.HotFrames, 2);
                pop.CtrlSeen = ctrl;
                long interval = pop.HotFrames > 0 || pop.Hovered || pop.WantTextInput ? 0 : pop.IdleInterval;
                if (pop.HotFrames <= 0 && now - pop.LastFrameTicks < Math.Max(interval, FrameInterval)) continue;
                // UiCost: the window's own frame, render and present; its panel is timed by the host.
                long cPop = UiCost.Start(), costMark = UiCost.Mark;
                RenderOne(device, pop, uiScale, now);
                UiCost.StopPopOutWindow(pop.Title, cPop, costMark);
            }
        }
        finally
        {
            _current = null;
            ImGuiNET.ImGui.SetCurrentContext(previous);
        }
    }

    /// <summary>
    /// Key-to-screen time for a pop-out's text box (the key reaching the game window to its
    /// picture going to the layered window; the desktop's compositor adds up to a refresh
    /// on top). Logged per 25 keys, or after 10 s of typing. AC thread.
    /// </summary>
    private static void NoteKeyShown(PopOut pop, long keyAt)
    {
        if (keyAt == 0) return;
        long now = Stopwatch.GetTimestamp(), took = now - keyAt;
        if (pop.Keys == 0) pop.KeyLogAt = now + 10 * Stopwatch.Frequency;
        pop.Keys++;
        pop.KeySumTicks += took;
        if (took > pop.KeyMaxTicks) pop.KeyMaxTicks = took;
        if (pop.Keys < 25 && now < pop.KeyLogAt) return;
        double ms = 1000.0 / Stopwatch.Frequency;
        RynthLog.Info($"ImGuiPopOuts: typing in {pop.Title}: {pop.Keys} key(s), key to screen avg {pop.KeySumTicks * ms / pop.Keys:0} ms, max {pop.KeyMaxTicks * ms:0} ms.");
        pop.Keys = 0;
        pop.KeySumTicks = pop.KeyMaxTicks = 0;
    }

    private static void RenderOne(IntPtr device, PopOut pop, float uiScale, long now)
    {
        LayeredWindow window = pop.Window!;
        int w = Math.Max(1, window.Width), h = Math.Max(1, window.Height);
        if (pop.SizeToContent && pop.ContentSize.X >= 1 && pop.ContentSize.Y >= 1)
        {
            // The window follows the content (Present resizes it to the picture).
            w = Math.Min(MaxContentSide, (int)MathF.Ceiling(pop.ContentSize.X));
            h = Math.Min(MaxContentSide, (int)MathF.Ceiling(pop.ContentSize.Y));
        }
        PlaceOnDisplay(pop, window, w, h);
        // The screen spot of ImGui's (0,0).
        int anchorX = window.ScreenLeft - pop.OriginX, anchorY = window.ScreenTop - pop.OriginY;
        ImGuiNET.ImGui.SetCurrentContext(pop.Context);
        ImGuiIOPtr io = ImGuiNET.ImGui.GetIO();
        bool started = false;
        try
        {
            // The display is the work area, not the window: a size-to-content face must
            // lay out against a large display (ImGui clamps an auto-resizing window to the
            // display; when the display was the window, each shrank the other, 400x40 ->
            // 8x6 -> 4x4, and the popped-out bar was a 4 px speck), and tooltips and
            // popups get room around the panel.
            io.DisplaySize = new Vector2(pop.DisplayW, pop.DisplayH);
            float dt = pop.LastFrameTicks == 0 ? 1f / 30f : (float)(now - pop.LastFrameTicks) / Stopwatch.Frequency;
            io.DeltaTime = Math.Clamp(dt, 1f / 240f, 0.5f);
            pop.LastFrameTicks = now;

            FeedInput(pop, io, window.SurfaceLeft - anchorX, window.SurfaceTop - anchorY);
            // The cursor, from the screen: over this window (or dragging from it) it's in
            // ImGui's coordinates, otherwise nowhere, so hover highlights clear.
            GetCursorPos(out POINT cursor);
            bool held = pop.Buttons[0] || pop.Buttons[1] || pop.Buttons[2];
            pop.Hovered = WindowFromPoint(cursor) == window.Hwnd;
            if (held || pop.Hovered)
                io.AddMousePosEvent(cursor.X - anchorX, cursor.Y - anchorY);
            else
                io.AddMousePosEvent(-float.MaxValue, -float.MaxValue);
            bool gameFocused = GetForegroundWindow() == Win32Backend.GameHwnd;
            io.AddFocusEvent(gameFocused || held);
            io.AddKeyEvent(ImGuiKey.ModCtrl, (GetKeyState(VK_CONTROL) & 0x8000) != 0);
            io.AddKeyEvent(ImGuiKey.ModShift, (GetKeyState(VK_SHIFT) & 0x8000) != 0);
            io.AddKeyEvent(ImGuiKey.ModAlt, (GetKeyState(VK_MENU) & 0x8000) != 0);

            _current = pop;
            ImGuiTextFocus.BeginFrame();
            RynthTheme.RefreshStyle(ref pop.ThemeApplied);   // this context's base style follows a theme change
            ImGuiNET.ImGui.NewFrame();
            started = true;
            if (pop.DropTextFocus)
            {
                pop.DropTextFocus = false;
                ImGuiNET.ImGui.SetWindowFocus(null);
            }
            if (pop.Draw != null) pop.Draw(uiScale, new Vector2(w, h));
            else ImGuiPanelHost.DrawPopped(pop.Title, uiScale, new Vector2(w, h));
            ImGuiNET.ImGui.EndFrame();
            started = false;
            ImGuiNET.ImGui.Render();
            _current = null;
            long built = Stopwatch.GetTimestamp();
            pop.Built++;
            pop.BuildTicks += built - now;

            // The picture: the panel, plus a margin for anything drawn past it (a tooltip,
            // a menu). Only a menu there takes clicks; a tooltip lets them through.
            ImDrawDataPtr drawData = ImGuiNET.ImGui.GetDrawData();
            UpdateMargins(pop, drawData.NativePtr, w, h);
            window.MarginsClickThrough = !ImGuiNET.ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel)
                && !WindowPastPanel(drawData.NativePtr, pop.OriginX, pop.OriginY, pop.OriginX + w, pop.OriginY + h, pop.DisplayW, pop.DisplayH);
            int sx = pop.OriginX - pop.MarginL, sy = pop.OriginY - pop.MarginT;
            int sw = w + pop.MarginL + pop.MarginR, sh = h + pop.MarginT + pop.MarginB;
            if (drawData.NativePtr != null)
            {
                drawData.NativePtr->DisplayPos = new Vector2(sx, sy);   // render into the sw x sh picture
                drawData.NativePtr->DisplaySize = new Vector2(sw, sh);
            }

            // Nothing changed since the last picture: skip the render, readback and
            // window update (most panels are still most of the time).
            ulong hash = HashDrawData(drawData, sw, sh) ^ Mix(sx, sy, w, h);
            long keyAt = pop.PendingKeyAt;
            if (hash == pop.LastHash && pop.Visible && pop.Surface.SnapshotPath == null)
            {
                // ImGui can take a key a frame later (its input queue trickles): keep the key's time
                // for the picture it changes, unless nothing changed within a second (Shift alone).
                if (keyAt != 0 && now - keyAt > Stopwatch.Frequency) pop.PendingKeyAt = 0;
                pop.Surface.Flush(device, window);
            }
            else
            {
                pop.PendingKeyAt = 0;
                pop.LastHash = hash;
                // Typing (a text box had the keys last frame): this frame's own picture, not last frame's.
                if (pop.Surface.Render(device, drawData, sw, sh, new PopOutSurface.Placement(pop.MarginL, pop.MarginT, w, h), window,
                        sameFrame: pop.WantTextInput || (pop.ShowsChatTyping && Win32Backend.ChatCaptureActive), keyAt: keyAt))
                {
                    // Shown, or its picture changed size (the bar grows to its content):
                    // none of it may hang off the screen.
                    // A pop-out drawn pulled onto the screen (its home is off it) stays pulled: not saved.
                    if ((!pop.Visible || w != pop.ShownWidth || h != pop.ShownHeight) && window.EnsureOnScreen())
                    {
                        if (pop.Home.Pulled) pop.Home.DrawnAt(window.ScreenLeft, window.ScreenTop);
                        else NotifyMoved(pop, window, window.ScreenLeft, window.ScreenTop);
                    }
                    pop.ShownWidth = w;
                    pop.ShownHeight = h;
                    if (!pop.Visible)
                    {
                        window.Show();
                        pop.Visible = true;
                    }
                }
                pop.Pushed++;
                pop.PushTicks += Stopwatch.GetTimestamp() - built;
            }
            NoteKeyShown(pop, pop.Surface.TakePushedKeyAt());

            // io.WantTextInput lags a frame behind the box (ImGui publishes it from the
            // previous frame's widgets); a box that went active this frame counts too, so
            // the keys typed right after the click already come here, not to AC.
            pop.WantTextInput = ImGuiTextFocus.EndPopOutFrame(pop.Title, io.WantTextInput);
            pop.IdleInterval = Stopwatch.Frequency / ImGuiPanelHost.PopOutIdleHz(pop.Title);
            pop.ShowsChatTyping = pop.Draw == null && ImGuiPanelHost.ShowsChatTyping(pop.Title);
            pop.TopFollowsCtrl = pop.Draw == null && ImGuiPanelHost.TopFollowsCtrl(pop.Title);
            if (pop.WantTextInput) _keyboard = pop;
            else if (_keyboard == pop) _keyboard = null;
            if (pop.HotFrames > 0) pop.HotFrames--;
        }
        catch (Exception ex)
        {
            try { if (started) ImGuiNET.ImGui.EndFrame(); } catch { }
            _current = null;
            pop.HotFrames = 0;
            if (_loggedErrors++ < 10)
                RynthLog.UI($"ImGuiPopOuts: {pop.Title} frame threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ── Tooltips and popups: the display and the margins ───────────────

    /// <summary>
    /// Sets the context's display to the work area of the panel's monitor (and the
    /// panel, where it hangs off it), and the panel's place on it. ImGui then keeps
    /// tooltips and popups on the screen and flips them at its edges, as in the client.
    /// </summary>
    private static void PlaceOnDisplay(PopOut pop, LayeredWindow window, int w, int h)
    {
        if (window.IsDragging && pop.DisplayW > 0)
        {
            // Mid-drag the display travels with the panel: the panel keeps its ImGui
            // position, so a moved picture is the same picture (not redrawn every step).
            // It is placed afresh once the drag ends.
            pop.DisplayW = Math.Max(pop.DisplayW, pop.OriginX + w);
            pop.DisplayH = Math.Max(pop.DisplayH, pop.OriginY + h);
            return;
        }
        int left = window.ScreenLeft, top = window.ScreenTop;
        int l = left, t = top, r = left + w, b = top + h;
        if (LayeredWindow.TryGetWorkArea(left, top, w, h, out int wl, out int wt, out int wr, out int wb))
        {
            l = Math.Min(l, wl); t = Math.Min(t, wt);
            r = Math.Max(r, wr); b = Math.Max(b, wb);
        }
        pop.OriginX = left - l;
        pop.OriginY = top - t;
        pop.DisplayW = r - l;
        pop.DisplayH = b - t;
    }

    /// <summary>
    /// The picture's margins: room for everything drawn past the panel, in steps, held
    /// while something is out there (a tooltip following the mouse doesn't resize the
    /// window on every frame) and dropped to 0 when nothing is. Never past the display.
    /// </summary>
    private static void UpdateMargins(PopOut pop, ImDrawData* dd, int w, int h)
    {
        float px0 = pop.OriginX, py0 = pop.OriginY, px1 = px0 + w, py1 = py0 + h;
        if (!OverflowBounds(dd, px0, py0, px1, py1, pop.DisplayW, pop.DisplayH, out float x0, out float y0, out float x1, out float y1))
        {
            pop.MarginL = pop.MarginT = pop.MarginR = pop.MarginB = 0;
            return;
        }
        pop.MarginL = Math.Clamp(Math.Max(Step(px0 - x0), pop.MarginL), 0, pop.OriginX);
        pop.MarginT = Math.Clamp(Math.Max(Step(py0 - y0), pop.MarginT), 0, pop.OriginY);
        pop.MarginR = Math.Clamp(Math.Max(Step(x1 - px1), pop.MarginR), 0, Math.Max(0, pop.DisplayW - pop.OriginX - w));
        pop.MarginB = Math.Clamp(Math.Max(Step(y1 - py1), pop.MarginB), 0, Math.Max(0, pop.DisplayH - pop.OriginY - h));
    }

    private static int Step(float overflow)
        => overflow <= OverflowSlack ? 0 : Math.Min(MaxMargin, ((int)MathF.Ceiling(overflow) + MarginStep - 1) / MarginStep * MarginStep);

    /// <summary>
    /// The bounds of what is drawn outside the panel rect (tooltips, popups), as it will
    /// show: each draw command's triangles, cut to its clip rect and the display. False
    /// when nothing reaches more than <see cref="OverflowSlack"/> px past the panel.
    /// Only commands whose clip rect reaches past the panel are walked (a window's
    /// background, tooltips and popups); the panel's own content is clipped inside it.
    /// </summary>
    private static bool OverflowBounds(ImDrawData* dd, float px0, float py0, float px1, float py1, float displayW, float displayH,
        out float x0, out float y0, out float x1, out float y1)
    {
        x0 = px0; y0 = py0; x1 = px1; y1 = py1;
        if (dd == null) return false;
        ImDrawList** lists = (ImDrawList**)dd->CmdLists.Data;
        for (int n = 0; n < dd->CmdListsCount; n++)
            ListOverflow(lists[n], px0, py0, px1, py1, displayW, displayH, ref x0, ref y0, ref x1, ref y1);
        return px0 - x0 > OverflowSlack || py0 - y0 > OverflowSlack || x1 - px1 > OverflowSlack || y1 - py1 > OverflowSlack;
    }

    /// <summary>
    /// A window other than a tooltip draws past the panel: a face's own window (a dashboard's
    /// drawers). Popups count too, but IsPopupOpen already says so. ImGui names a tooltip
    /// window "##Tooltip_NN" and its draw list after its window.
    /// </summary>
    private static bool WindowPastPanel(ImDrawData* dd, float px0, float py0, float px1, float py1, float displayW, float displayH)
    {
        if (dd == null) return false;
        ImDrawList** lists = (ImDrawList**)dd->CmdLists.Data;
        for (int n = 0; n < dd->CmdListsCount; n++)
        {
            ImDrawList* list = lists[n];
            if (list == null || IsTooltipList(list)) continue;
            float x0 = px0, y0 = py0, x1 = px1, y1 = py1;
            ListOverflow(list, px0, py0, px1, py1, displayW, displayH, ref x0, ref y0, ref x1, ref y1);
            if (px0 - x0 > OverflowSlack || py0 - y0 > OverflowSlack || x1 - px1 > OverflowSlack || y1 - py1 > OverflowSlack)
                return true;
        }
        return false;
    }

    private static bool IsTooltipList(ImDrawList* list)
    {
        byte* name = list->_OwnerName;
        if (name == null) return false;
        ReadOnlySpan<byte> prefix = "##Tooltip"u8;
        for (int i = 0; i < prefix.Length; i++)
            if (name[i] != prefix[i]) return false;
        return true;
    }

    /// <summary>Widens the bounds by what one draw list shows outside the panel (see <see cref="OverflowBounds"/>).</summary>
    private static void ListOverflow(ImDrawList* list, float px0, float py0, float px1, float py1, float displayW, float displayH,
        ref float x0, ref float y0, ref float x1, ref float y1)
    {
        if (list == null) return;
        int vtxCount = list->VtxBuffer.Size, idxCount = list->IdxBuffer.Size;
        ImDrawVert* vtx = (ImDrawVert*)list->VtxBuffer.Data;
        ushort* idx = (ushort*)list->IdxBuffer.Data;
        ImDrawCmd* cmds = (ImDrawCmd*)list->CmdBuffer.Data;
        for (int c = 0; c < list->CmdBuffer.Size; c++)
        {
            ImDrawCmd* cmd = &cmds[c];
            if (cmd->UserCallback != IntPtr.Zero || cmd->ElemCount == 0) continue;
            float cx0 = Math.Max(cmd->ClipRect.X, 0f), cy0 = Math.Max(cmd->ClipRect.Y, 0f);
            float cx1 = Math.Min(cmd->ClipRect.Z, displayW), cy1 = Math.Min(cmd->ClipRect.W, displayH);
            if (cx1 <= cx0 || cy1 <= cy0) continue;
            if (cx0 >= px0 && cy0 >= py0 && cx1 <= px1 && cy1 <= py1) continue;   // can't draw outside the panel

            float vx0 = float.MaxValue, vy0 = float.MaxValue, vx1 = float.MinValue, vy1 = float.MinValue;
            long start = cmd->IdxOffset, end = Math.Min((long)idxCount, start + cmd->ElemCount);
            long vbase = cmd->VtxOffset;
            for (long i = start; i < end; i++)
            {
                long v = vbase + idx[i];
                if (v >= vtxCount) continue;
                Vector2 pos = vtx[v].pos;
                if (pos.X < vx0) vx0 = pos.X;
                if (pos.Y < vy0) vy0 = pos.Y;
                if (pos.X > vx1) vx1 = pos.X;
                if (pos.Y > vy1) vy1 = pos.Y;
            }
            vx0 = Math.Max(vx0, cx0); vy0 = Math.Max(vy0, cy0);
            vx1 = Math.Min(vx1, cx1); vy1 = Math.Min(vy1, cy1);
            if (vx1 <= vx0 || vy1 <= vy0) continue;
            x0 = Math.Min(x0, vx0); y0 = Math.Min(y0, vy0);
            x1 = Math.Max(x1, vx1); y1 = Math.Max(y1, vy1);
        }
    }

    /// <summary>Folds the picture's placement into the draw-data hash.</summary>
    private static ulong Mix(int a, int b, int c, int d)
        => ((ulong)(uint)a * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)b * 0xC2B2AE3D27D4EB4FUL)
         ^ ((ulong)(uint)c * 0x165667B19E3779F9UL) ^ ((ulong)(uint)d * 0x27D4EB2F165667C5UL);

    /// <summary>Diagnostics: the pop-out's next frame is also saved as a BMP in the log folder. AC thread.</summary>
    public static string? RequestSnapshot(string title)
    {
        if (!Pops.TryGetValue(title, out PopOut? pop)) return null;
        // A script window's key ("script:RynthLua/loot-inbox/Loot") isn't a file name as it is.
        var name = new System.Text.StringBuilder(title.Length);
        foreach (char c in title) name.Append(c == ' ' || Array.IndexOf(System.IO.Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
        string path = System.IO.Path.Combine(LogPaths.LogDirectory, $"popout_{name}.bmp");
        pop.Surface.SnapshotPath = path;
        pop.HotFrames = Math.Max(pop.HotFrames, 2);
        return path;
    }

    /// <summary>One line per pop-out for /rc imgui diag.</summary>
    public static List<string> Describe()
    {
        var lines = new List<string>();
        double ms = 1000.0 / Stopwatch.Frequency;
        foreach (PopOut pop in Order)
            lines.Add($"popout {pop.Title}: window={(pop.Window == null ? "pending" : $"0x{pop.Window.Hwnd.ToInt64():X} at ({pop.Window.ScreenLeft},{pop.Window.ScreenTop}) {pop.Window.Width}x{pop.Window.Height}")}"
                + (pop.Home.Pulled ? $" home={pop.Home.HomeXy} (pulled onto the screen)" : "") + $" visible={pop.Visible} text={pop.WantTextInput}"
                + $" margins=({pop.MarginL},{pop.MarginT},{pop.MarginR},{pop.MarginB}) display={pop.DisplayW}x{pop.DisplayH}"
                + $" built={pop.Built} ({(pop.Built > 0 ? pop.BuildTicks * ms / pop.Built : 0):0.00} ms) pushed={pop.Pushed} ({(pop.Pushed > 0 ? pop.PushTicks * ms / pop.Pushed : 0):0.00} ms)");
        return lines;
    }

    /// <summary>A 64-bit hash of everything that affects the picture: vertices, indices, commands and the size.</summary>
    private static ulong HashDrawData(ImDrawDataPtr drawData, int w, int h)
    {
        ImDrawData* dd = drawData.NativePtr;
        ulong hash = 0xcbf29ce484222325UL ^ (ulong)(uint)w ^ ((ulong)(uint)h << 32);
        if (dd == null) return hash;
        ImDrawList** lists = (ImDrawList**)dd->CmdLists.Data;
        for (int n = 0; n < dd->CmdListsCount; n++)
        {
            ImDrawList* list = lists[n];
            if (list == null) continue;
            hash = HashBytes(hash, (byte*)list->VtxBuffer.Data, list->VtxBuffer.Size * sizeof(ImDrawVert));
            hash = HashBytes(hash, (byte*)list->IdxBuffer.Data, list->IdxBuffer.Size * sizeof(ushort));
            hash = HashBytes(hash, (byte*)list->CmdBuffer.Data, list->CmdBuffer.Size * sizeof(ImDrawCmd));
        }
        return hash;
    }

    private static ulong HashBytes(ulong hash, byte* data, int length)
    {
        if (data == null || length <= 0) return hash;
        ulong* p = (ulong*)data;
        int words = length >> 3;
        for (int i = 0; i < words; i++)
            hash = (hash ^ p[i]) * 0x100000001B3UL + (hash >> 29);
        for (int i = words << 3; i < length; i++)
            hash = (hash ^ data[i]) * 0x100000001B3UL;
        return hash ^ (ulong)length;
    }
}
