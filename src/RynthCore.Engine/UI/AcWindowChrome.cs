// ============================================================================
//  RynthCore.Engine - UI/AcWindowChrome.cs
//  Settings > Game Client helpers for the Asheron's Call game HWND:
//    - Borderless windowed: strip caption / thick frame while leaving the client
//      windowed (not exclusive fullscreen). Chrome is only given back to a window
//      WE stripped: that is recorded as an HWND property (SetProp) holding the
//      window's style from before, which outlives an in-process engine hot reload
//      and dies with the process. No marker and the setting off = hands off.
//    - Remember placement (opt-in): persist the outer window rect per client
//      (ac_window.<server-character>.txt) and put its POSITION back once after login.
//      Since 2026-11-15 (report R-20261115-160655-1201) never its size, and a rect is
//      saved only in the world once it held for 30 s: see AcWindowChromePolicy.
//      Since 2026-11-21 the window's size is AC's resolution (its D3D back buffer, read in
//      Tick): a client area that is not that size is resized to it at the restore, a saved
//      size that differs is ignored (one log line), and a stretched window is never saved.
//      Since 2026-11-28 that fit is not opt-in: with nothing saved (a new character, or this
//      option off) a window whose client area is not AC's resolution is still resized to it,
//      once after login, at its own position pulled onto the screen (Policy.DecideFit).
//      Borderless windowed keeps the client area where it is (outer = client).
//      Since 2026-11-26 a borderless game at (or above) its monitor's size fills that monitor
//      exactly instead, taskbar included (BorderlessFill), and is kept there.
//      Since 2026-11-27 a display change (a monitor unplugged or plugged in) that stretched the
//      window puts it back to AC's resolution, pulled onto a work area (OnDisplayChanged).
//      While this is on, the launcher leaves the window's position to the engine.
//  Original: SilentKelpie (RynthCore PR 6). Decisions live in AcWindowChromePolicy.
//
//  Threading. Tick runs inside EndScene (the render callback) and only READS there
//  (styles, rect, the marker); anything that changes the window - the style, a
//  SetWindowPos that moves or resizes it - is posted to the game window's own WndProc
//  (Win32Backend.PostToGameThread, the way pop-out windows are created), so it never
//  runs inside the render call. Rect files are written by UiBackgroundWriter, never
//  on the render thread. With no WndProc subclass (ImGui backend off) the feature
//  stays inactive instead of touching the window from the render thread.
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using RynthCore.App;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.Plugins;
using static RynthCore.Engine.UI.AcWindowChromePolicy;

namespace RynthCore.Engine.UI;

internal static class AcWindowChrome
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;

    private const uint SwpNosize = 0x0001;
    private const uint SwpNomove = 0x0002;
    private const uint SwpNozorder = 0x0004;
    private const uint SwpNoactivate = 0x0010;
    private const uint SwpFramechanged = 0x0020;

    // HWND properties: they live on the window, so they survive an engine hot reload.
    private const string StyleProp = "RynthCore.AcWindowChrome.StyleBeforeBorderless";
    private const string PlacementDoneProp = "RynthCore.AcWindowChrome.PlacementRestored";

    private const long TickIntervalMs = 2000;
    private const long NoKeyFallbackMs = 90000;     // no character this long: use the shared file
    private const long PostStuckMs = 10000;         // a posted job that never ran may be posted again
    private const long StyleRetryMs = 10000;        // a style change that does not stick is not retried every tick

    private static readonly object Sync = new();
    private static readonly Action PostedWork = RunOnGameThread;
    private static long _nextTickMs, _firstTickMs, _workPostedAtMs, _nextStyleActionMs, _nextFillMs;
    private static int _workPosted;
    private static bool _loggedNoExecutor;

    // Placement (under Sync). The saved rect, read once per key; the restore's clocks; what a new
    // rect is compared with (the saved rect, else the first one seen in the world) and the rect
    // waiting out AcWindowPlacementRule.StableFor. A hot reload resets them, which is fine: the
    // PlacementDoneProp on the HWND keeps the restore from running twice.
    private static string? _savedKey;
    private static bool _savedLoaded;
    private static Rect? _saved;
    private static long _restoreWatchStartMs, _sizeSinceMs;
    private static int _sizeW, _sizeH;
    private static Rect? _reference;
    private static bool _referenceSet;
    private static AcWindowPlacementRule.Pending? _pending;
    // AC's back-buffer size as (width << 32) | height, 0 = unknown; written by Tick on the render thread.
    private static long _drawSize;
    // The last stretched rect the save refused, so it is logged once (under Sync).
    private static (Size Client, Size Draw)? _refusedLogged;
    // A display change (2026-11-27), under Sync: when the client area was last seen at AC's resolution, and
    // the window's rect then. A stretch that shows up with a display change is undone only when the window
    // fit until just before it (one tick, plus slack).
    private static long _lastFitMs;
    private static Rect? _lastFitRect;
    private const long FitBeforeSlackMs = TickIntervalMs + 1500;
    // What moved the game window in this game-thread job, for the pop-outs' follow line (under Sync).
    private static string? _moveWhy;
    // PlacementPending (2026-12-02): when it was first asked in the world (AC's render thread), and how long it may last.
    private static long _pendingAskedMs;
    private const long PendingCapMs = 180000;   // the restore watches 60 s; a character name may take 90 s

    // ── Frame loop (EndScene): reads + posts only ────────────────────────

    /// <summary>Call from the frame loop (EndScene, with AC's device); throttled. Never changes the window itself.</summary>
    public static void Tick(IntPtr hwnd, IntPtr device)
    {
        if (hwnd == IntPtr.Zero) return;
        long now = Environment.TickCount64;
        // A display change that is over: its look is posted to the game thread (UI/DisplayLayoutWatch).
        DisplayLayoutWatch.Poll(now);
        if (now < _nextTickMs) return;
        _nextTickMs = now + TickIntervalMs;
        if (_firstTickMs == 0) _firstTickMs = now;

        try
        {
            // AC's resolution, for the window's size (2026-11-21): the back buffer it draws into. Read
            // here because the device belongs to the render thread; the game thread uses the copy.
            // Borderless windowed uses it too (2026-11-26): a game at its monitor's size fills it.
            // Always read since 2026-11-28: every window is fitted to it once after login (DecideFit).
            Interlocked.Exchange(ref _drawSize,
                ImGuiBackend.DX9Backend.TryGetBackBufferSize(device, out int bw, out int bh) ? ((long)bw << 32) | (uint)bh : 0);

            if (!ImGuiBackend.Win32Backend.CanRunOnGameThread)
            {
                // No WndProc subclass to run window changes from: stay out of the window.
                if (!_loggedNoExecutor)
                {
                    _loggedNoExecutor = true;
                    RynthLog.UI("AcWindowChrome: no game-thread executor (ImGui backend off); display chrome inactive.");
                }
                return;
            }

            NoteFit(hwnd, now);

            int style = GetWindowLong(hwnd, GwlStyle);
            bool work = now >= Interlocked.Read(ref _nextStyleActionMs)
                && DecideBorderless(EngineSettings.BorderlessWindowed, ReadMarker(hwnd), style,
                    LooksExclusiveFullscreen(hwnd, style)).Action != ChromeAction.None;

            // A window we made borderless that should fill its monitor and does not (AC resized it, or
            // the restore moved it): put it back on the monitor, at most once per StyleRetryMs.
            if (!work && now >= Interlocked.Read(ref _nextFillMs) && FillNeeded(hwnd, style) != null)
                work = true;

            // Posted every tick until the restore is decided: it waits for AC's size to settle. With
            // Remember Game Window Position off it only fits the window to AC's resolution (no key needed).
            if (!PlacementDone(hwnd) && InWorld() && (!EngineSettings.RememberAcWindowPosition || KeyReady(now, out _)))
                work = true;

            if (work) PostWork(now);

            MaybeSavePlacement(hwnd, now, style);
        }
        catch (Exception ex)
        {
            try { RynthLog.UI($"AcWindowChrome: tick failed - {ex.Message}"); } catch { }
        }
    }

    /// <summary>A Settings > Game Client toggle changed: apply it on the game thread soon (not inline).</summary>
    public static void RequestApply()
    {
        try
        {
            if (ImGuiBackend.Win32Backend.CanRunOnGameThread)
                PostWork(Environment.TickCount64);
            // else: Tick applies it once a game-thread executor exists.
        }
        catch (Exception ex)
        {
            try { RynthLog.UI($"AcWindowChrome: apply request failed - {ex.Message}"); } catch { }
        }
    }

    private static void PostWork(long now)
    {
        // One job in flight; a job that never ran (window gone, reload) may be re-posted after a while.
        if (Interlocked.CompareExchange(ref _workPosted, 1, 0) != 0 && now - _workPostedAtMs < PostStuckMs)
            return;
        _workPostedAtMs = now;
        Volatile.Write(ref _workPosted, 1);
        if (!ImGuiBackend.Win32Backend.PostToGameThread(PostedWork))
            Volatile.Write(ref _workPosted, 0);
    }

    // ── Game thread (the game WndProc) ───────────────────────────────────

    private static void RunOnGameThread()
    {
        Volatile.Write(ref _workPosted, 0);
        try
        {
            IntPtr hwnd = ResolveGameHwnd();
            if (hwnd == IntPtr.Zero) return;
            bool before = ImGuiBackend.ImGuiPopOuts.TryGetGameClientOnScreen(out ScreenRect from);
            string why;
            lock (Sync)
            {
                _moveWhy = null;
                if (!PlacementDone(hwnd))
                    TryRestorePlacement(hwnd);
                ApplyBorderless(hwnd);
                why = _moveWhy ?? "the engine moved the game window";
            }
            // 2026-12-02: the game window moved just now (the placement after the login, a borderless switch). Pop-outs
            // over it move with it, as at their open: they keep their place on the game picture. Nothing here runs
            // between the two looks but this job, so the move is the engine's, never the player's drag.
            if (before && ImGuiBackend.ImGuiPopOuts.TryGetGameClientOnScreen(out ScreenRect to)
                && (to.Left != from.Left || to.Top != from.Top))
                ImGuiBackend.ImGuiPopOuts.FollowGameWindowMove(from, to, why);
        }
        catch (Exception ex)
        {
            try { RynthLog.UI($"AcWindowChrome: apply failed - {ex.Message}"); } catch { }
        }
    }

    private static void ApplyBorderless(IntPtr hwnd)
    {
        int style = GetWindowLong(hwnd, GwlStyle);
        ChromeDecision d = DecideBorderless(EngineSettings.BorderlessWindowed, ReadMarker(hwnd), style,
            LooksExclusiveFullscreen(hwnd, style));
        if (d.Action != ChromeAction.None)
            Interlocked.Exchange(ref _nextStyleActionMs, Environment.TickCount64 + StyleRetryMs);
        switch (d.Action)
        {
            case ChromeAction.Strip:
                SetProp(hwnd, StyleProp, new IntPtr(d.NewMarker));
                // A game at its monitor's size fills the monitor (2026-11-26); a smaller one keeps
                // its client area where it is (2026-11-21). Decided from the framed window.
                _moveWhy = "borderless windowed came on";
                if (StripFill(hwnd) is Rect fill)
                {
                    SetWindowLong(hwnd, GwlStyle, d.NewStyle);
                    FillMonitor(hwnd, fill);
                    RynthLog.UI(FormattableString.Invariant(
                        $"AcWindowChrome: borderless windowed on, full screen on the monitor at ({fill.Left},{fill.Top}) {fill.Width}x{fill.Height}."));
                }
                else
                {
                    SetStyleKeepingClient(hwnd, d.NewStyle, pullOnScreen: false);
                    RynthLog.UI("AcWindowChrome: borderless windowed on.");
                }
                break;
            case ChromeAction.Restore:
                _moveWhy = "the window borders came back";
                RemoveProp(hwnd, StyleProp);
                // The frame grows around the client area; a full screen one would put the caption
                // above the monitor, so the window is pulled onto the work area.
                SetStyleKeepingClient(hwnd, d.NewStyle, pullOnScreen: true);
                RynthLog.UI("AcWindowChrome: window borders restored.");
                break;
            case ChromeAction.ClearMarker:
                RemoveProp(hwnd, StyleProp);
                RynthLog.UI("AcWindowChrome: borderless marker cleared (" + d.Reason + ").");
                break;
            case ChromeAction.None:
                if (Environment.TickCount64 >= Interlocked.Read(ref _nextFillMs) && FillNeeded(hwnd, style) is Rect again)
                {
                    Interlocked.Exchange(ref _nextFillMs, Environment.TickCount64 + StyleRetryMs);
                    _moveWhy = "the borderless game window was put back on its monitor";
                    FillMonitor(hwnd, again);
                    RynthLog.UI(FormattableString.Invariant(
                        $"AcWindowChrome: borderless full screen put back on the monitor at ({again.Left},{again.Top}) {again.Width}x{again.Height}."));
                }
                break;
        }
    }

    /// <summary>The window's rect and client size, and the full rect of the monitor it is (mostly) on.</summary>
    private static bool TryReadWindow(IntPtr hwnd, out Rect outer, out Size client, out Rect monitor)
    {
        outer = default; client = default; monitor = default;
        if (!GetWindowRect(hwnd, out RECT wr) || !GetClientRect(hwnd, out RECT cr)) return false;
        IntPtr mon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
        if (mon == IntPtr.Zero) return false;
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(mon, ref mi)) return false;
        outer = new Rect(wr.Left, wr.Top, wr.Right, wr.Bottom);
        client = new Size(cr.Right - cr.Left, cr.Bottom - cr.Top);
        monitor = new Rect(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom);
        return true;
    }

    /// <summary>At a strip (the window still framed): the monitor it must fill, else null.</summary>
    private static Rect? StripFill(IntPtr hwnd)
    {
        if (IsIconic(hwnd) || IsZoomed(hwnd)) return null;
        return TryReadWindow(hwnd, out Rect outer, out Size client, out Rect monitor)
            ? BorderlessFill(outer, client, DrawSize(), monitor)
            : null;
    }

    /// <summary>
    /// A window we made borderless (our marker, no caption, setting on) that should fill its monitor
    /// and is not exactly on it: the monitor rect, else null. Reads only.
    /// </summary>
    private static Rect? FillNeeded(IntPtr hwnd, int style)
    {
        if (!EngineSettings.BorderlessWindowed || ReadMarker(hwnd) == 0 || (style & WsCaption) != 0) return null;
        if (IsIconic(hwnd) || IsZoomed(hwnd)) return null;
        return TryReadWindow(hwnd, out Rect outer, out Size client, out Rect monitor)
            ? BorderlessFillNeeded(outer, client, DrawSize(), monitor)
            : null;
    }

    /// <summary>Borderless full screen: the window covers its monitor exactly (no topmost: Windows moves the taskbar aside).</summary>
    private static void FillMonitor(IntPtr hwnd, Rect fill)
        => SetWindowPos(hwnd, IntPtr.Zero, fill.Left, fill.Top, fill.Width, fill.Height,
            SwpNozorder | SwpNoactivate | SwpFramechanged);

    // Style change only: same outer rect, non-client area rebuilt.
    private static void Refresh(IntPtr hwnd)
        => SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SwpNomove | SwpNosize | SwpNozorder | SwpNoactivate | SwpFramechanged);

    /// <summary>
    /// Sets a new style and keeps the client area (AC's picture) the same size in the same place
    /// (2026-11-21): borderless, the outer rect becomes the client rect (no frame, outer = client);
    /// with the chrome back, the frame grows around it again. Keeping the outer rect instead, as
    /// before, grew or shrank the client area by the frame, so AC stretched its picture by a few
    /// pixels and the overlay was off by as much. Minimised or maximised: the style only.
    /// <paramref name="pullOnScreen"/> (chrome back, 2026-11-26): the framed rect is pulled onto a
    /// work area, so a caption grown above a full screen window's top edge stays reachable.
    /// </summary>
    private static void SetStyleKeepingClient(IntPtr hwnd, int newStyle, bool pullOnScreen)
    {
        RECT client = default;
        bool keep = !IsIconic(hwnd) && !IsZoomed(hwnd) && GetClientRect(hwnd, out client);
        var origin = new POINT();
        keep = keep && ClientToScreen(hwnd, ref origin);
        SetWindowLong(hwnd, GwlStyle, newStyle);
        if (keep)
        {
            var outer = new RECT
            {
                Left = origin.X, Top = origin.Y,
                Right = origin.X + (client.Right - client.Left), Bottom = origin.Y + (client.Bottom - client.Top),
            };
            if (AdjustWindowRectEx(ref outer, newStyle, false, GetWindowLong(hwnd, GwlExStyle)))
            {
                int outerW = outer.Right - outer.Left, outerH = outer.Bottom - outer.Top;
                if (pullOnScreen)
                {
                    var areas = new List<AcWindowPlacementRule.WorkArea>();
                    foreach (Rect a in WorkAreas()) areas.Add(new AcWindowPlacementRule.WorkArea(a.Left, a.Top, a.Right, a.Bottom));
                    (outer.Left, outer.Top) = AcWindowPlacementRule.ClampToWorkArea(outer.Left, outer.Top, outerW, outerH, areas);
                }
                SetWindowPos(hwnd, IntPtr.Zero, outer.Left, outer.Top, outerW, outerH,
                    SwpNozorder | SwpNoactivate | SwpFramechanged);
                return;
            }
        }
        Refresh(hwnd);
    }

    private static void TryRestorePlacement(IntPtr hwnd)
    {
        long now = Environment.TickCount64;
        // Remember Game Window Position off: no saved rect is read, the window is only fitted (DecideFit).
        bool remember = EngineSettings.RememberAcWindowPosition;
        string? key = null;
        if (!InWorld() || (remember && !KeyReady(now, out key))) return;   // login screen / character select
        if (_restoreWatchStartMs == 0) _restoreWatchStartMs = now;
        if (!GetWindowRect(hwnd, out RECT wr)) return;
        var cur = new Rect(wr.Left, wr.Top, wr.Right, wr.Bottom);
        if (cur.Width != _sizeW || cur.Height != _sizeH)
        {
            _sizeW = cur.Width;
            _sizeH = cur.Height;
            _sizeSinceMs = now;
        }

        if (!GetClientRect(hwnd, out RECT cr)) return;
        var client = new Size(cr.Right - cr.Left, cr.Bottom - cr.Top);
        Size? draw = DrawSize();

        Rect? saved = remember ? LoadSaved(key) : null;
        RestorePlan d = DecideRestore(saved, IsIconic(hwnd) || IsZoomed(hwnd),
            LooksExclusiveFullscreen(hwnd, GetWindowLong(hwnd, GwlStyle)), cur, client, draw,
            TimeSpan.FromMilliseconds(now - _sizeSinceMs), TimeSpan.FromMilliseconds(now - _restoreWatchStartMs),
            WorkAreas());
        if (d.Action == AcWindowPlacementRule.RestoreAction.Wait) return;   // asked again next tick

        // One decision per window, even a skipped one; the HWND carries it across a hot reload.
        SetProp(hwnd, PlacementDoneProp, new IntPtr(1));
        SetReference(saved);
        if (d.SavedSizeIgnored != null)
            RynthLog.UI("AcWindowChrome: " + d.SavedSizeIgnored + ".");

        bool move = d.Action == AcWindowPlacementRule.RestoreAction.Move;
        if (move || d.Resize)
        {
            _moveWhy = move && saved is not null ? "the game window was put back at its saved spot" : "the game window was fitted to AC's resolution";
            // The size is never the saved one: SWP_NOSIZE, or AC's resolution plus the window's own
            // frame when the client area is not that resolution (the picture would be stretched;
            // a smaller window crops it and leaves the HUD out of reach, R-20261115-160655-1201).
            uint flags = SwpNozorder | SwpNoactivate | (move ? 0 : SwpNomove);
            if (d.Resize)
                SetWindowPos(hwnd, IntPtr.Zero, d.X, d.Y, d.Width, d.Height, flags);
            else
                SetWindowPos(hwnd, IntPtr.Zero, d.X, d.Y, 0, 0, flags | SwpNosize);
        }
        string size = d.Resize
            ? FormattableString.Invariant($"resized to {d.Width}x{d.Height} for AC's {draw} (it was {cur.Width}x{cur.Height}, client {client})")
            : FormattableString.Invariant($"size left to AC ({cur.Width}x{cur.Height})");
        if (move && saved is Rect from)
        {
            RynthLog.UI(d.Clamped
                ? FormattableString.Invariant($"AcWindowChrome: restored AC window position to ({d.X},{d.Y}), pulled onto the screen from ({from.Left},{from.Top}); {size}.")
                : FormattableString.Invariant($"AcWindowChrome: restored AC window position to ({d.X},{d.Y}); {size}."));
        }
        else if (saved is Rect sv)
        {
            RynthLog.UI(FormattableString.Invariant(
                $"AcWindowChrome: saved position ({sv.Left},{sv.Top}) not restored ({d.Why}); leaving AC where it is{(d.Resize ? "; " + size : "")}."));
        }
        else if (d.Resize)
        {
            // Nothing saved (DecideFit): the window was not at AC's resolution and has been fitted.
            RynthLog.UI(d.Clamped
                ? FormattableString.Invariant($"AcWindowChrome: nothing saved; AC window {size}, pulled onto the screen to ({d.X},{d.Y}).")
                : FormattableString.Invariant($"AcWindowChrome: nothing saved; AC window {size}."));
        }
    }

    // ── A display change (2026-11-27) ────────────────────────────────────

    /// <summary>The frame loop (reads only): remembers when the client area was last AC's resolution, and the rect then.</summary>
    private static void NoteFit(IntPtr hwnd, long now)
    {
        if (DrawSize() is not Size d || IsIconic(hwnd) || IsZoomed(hwnd)) return;
        if (!GetClientRect(hwnd, out RECT cr) || !GetWindowRect(hwnd, out RECT wr)) return;
        if (!ClientFits(new Size(cr.Right - cr.Left, cr.Bottom - cr.Top), d)) return;
        lock (Sync)
        {
            _lastFitMs = now;
            _lastFitRect = new Rect(wr.Left, wr.Top, wr.Right, wr.Bottom);
        }
    }

    /// <summary>
    /// A display change is over (UI/DisplayLayoutWatch; game thread): a game window the change stretched goes back
    /// to AC's resolution plus its frame, at its spot from before pulled onto a work area; one left off the screen
    /// comes onto it (AcWindowChromePolicy.DecideAfterDisplayChange). One log line either way.
    /// </summary>
    internal static void OnDisplayChanged(long burstStartMs)
    {
        IntPtr hwnd = ResolveGameHwnd();
        if (hwnd == IntPtr.Zero) return;
        lock (Sync)
        {
            int style = GetWindowLong(hwnd, GwlStyle);
            bool ours = EngineSettings.BorderlessWindowed && ReadMarker(hwnd) != 0 && (style & WsCaption) == 0;
            bool optedIn = EngineSettings.RememberAcWindowPosition || ours;
            if (!TryReadWindow(hwnd, out Rect outer, out Size client, out Rect monitor)) return;
            Size? draw = DrawSize();
            // A borderless game at its monitor's size fills it (BorderlessFill): the borderless rules keep it there.
            bool borderlessFull = ours && draw is Size full && full.Width >= monitor.Width && full.Height >= monitor.Height;
            // A borderless window of ours that Windows stretched over its monitor is not exclusive full screen.
            bool exclusive = !ours && LooksExclusiveFullscreen(hwnd, style);
            bool fitBefore = _lastFitMs != 0 && _lastFitMs >= burstStartMs - FitBeforeSlackMs;
            DisplayChangePlan d = DecideAfterDisplayChange(optedIn, IsIconic(hwnd) || IsZoomed(hwnd), exclusive, borderlessFull,
                DisplayLayoutWatch.GameSizedByHandSince(burstStartMs), fitBefore, _lastFitRect, outer, client, draw,
                WorkAreas(), Monitors());
            if (d.Act)
            {
                // The size is AC's resolution plus the window's frame (the restore's rule), never a saved one.
                if (d.Resize)
                    SetWindowPos(hwnd, IntPtr.Zero, d.X, d.Y, d.Width, d.Height, SwpNozorder | SwpNoactivate);
                else
                    SetWindowPos(hwnd, IntPtr.Zero, d.X, d.Y, 0, 0, SwpNozorder | SwpNoactivate | SwpNosize);
                _pending = null;
            }
            RynthLog.UI("AcWindowChrome: the display changed; " + (d.Act ? "the game window " : "the game window is left as it is: ") + d.Line + ".");
        }
    }

    /// <summary>AC's resolution (the back buffer's size) as of the last tick, or null while unknown.</summary>
    private static Size? DrawSize()
    {
        long v = Interlocked.Read(ref _drawSize);
        if (v == 0) return null;
        var s = new Size((int)(v >> 32), (int)(uint)v);
        return s.IsUsable ? s : null;
    }

    /// <summary>The saved rect for this client, read once per key (null: none, or unreadable).</summary>
    private static Rect? LoadSaved(string? key)
    {
        if (_savedLoaded && string.Equals(_savedKey, key, StringComparison.Ordinal)) return _saved;
        _savedLoaded = true;
        _savedKey = key;
        _saved = null;
        string path = PlacementPath(key);
        try
        {
            if (File.Exists(path) && TryParsePlacement(File.ReadAllLines(path), out Rect r))
                _saved = r;
        }
        catch (Exception ex)
        {
            try { RynthLog.UI($"AcWindowChrome: read placement failed - {ex.Message}"); } catch { }
        }
        return _saved;
    }

    private static void SetReference(Rect? r)
    {
        _reference = r;
        _referenceSet = true;
        _pending = null;
    }

    // ── Saving the rect (read on the render thread, written in the background) ──

    private static void MaybeSavePlacement(IntPtr hwnd, long now, int style)
    {
        if (!EngineSettings.RememberAcWindowPosition) return;
        // Not before the restore is decided: it would overwrite the saved rect with the launch position.
        if (!PlacementDone(hwnd)) return;
        TrySavePlacement(hwnd, style, now, force: false);
    }

    private static void TrySavePlacement(IntPtr hwnd, int style, long now, bool force)
    {
        if (!KeyReady(now, out string? key)) return;
        if (!GetWindowRect(hwnd, out RECT wr)) return;
        var cur = new Rect(wr.Left, wr.Top, wr.Right, wr.Bottom);
        bool saveable = !IsIconic(hwnd) && !IsZoomed(hwnd) && !LooksExclusiveFullscreen(hwnd, style);
        bool inWorld = InWorld();
        bool baselineOk = inWorld && saveable && AcWindowPlacementRule.IsCapturable(ToPlacement(cur));
        if (!GetClientRect(hwnd, out RECT cr)) return;
        var client = new Size(cr.Right - cr.Left, cr.Bottom - cr.Top);
        Size? draw = DrawSize();

        lock (Sync)
        {
            // 2026-11-21: a window whose client area is not AC's resolution (a stretched picture) is
            // never saved, so its size can't become "the" size; nothing is left pending either.
            if (inWorld && saveable && SaveRefusedForSize(client, draw) is string refused)
            {
                _pending = null;
                if (_refusedLogged != (client, draw!.Value))
                {
                    _refusedLogged = (client, draw.Value);
                    RynthLog.UI(FormattableString.Invariant(
                        $"AcWindowChrome: not saving the window at {cur.Width}x{cur.Height}: {refused}."));
                }
                return;
            }

            // After a hot reload the restore was decided by the old engine: start from the saved rect.
            if (!_referenceSet) SetReference(LoadSaved(key));
            if (_reference is null && !force)
            {
                // Nothing saved: the first rect in the world is AC's own placement, never saved
                // until the player moves the window away from it (as in the launcher).
                if (baselineOk) _reference = cur;
                return;
            }

            var d = DecideSave(inWorld, saveable, force, cur, _reference, ref _pending, DateTime.UtcNow);
            if (d.Action == AcWindowPlacementRule.SaveAction.LoginShrink)
            {
                if (d.FirstSeen && _reference is Rect rf)
                    RynthLog.UI(FormattableString.Invariant(
                        $"AcWindowChrome: not saving {cur.Width}x{cur.Height}, under half the in-game {rf.Width}x{rf.Height} (the login / character-select window)."));
                return;
            }
            if (d.Action != AcWindowPlacementRule.SaveAction.Save) return;

            // Off-screen (a monitor that is gone) or absurd: not worth saving.
            if (EvaluatePlacement(true, false, cur, Monitors()) != PlacementVerdict.Ok) return;
            _reference = cur;
        }

        string path = PlacementPath(key);
        UiBackgroundWriter.Enqueue("ac window placement", () => WritePlacement(path, cur));
    }

    private static void WritePlacement(string path, Rect r)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            AtomicFile.WriteAllText(path, FormatPlacement(r));
        }
        catch (Exception ex)
        {
            try { RynthLog.UI($"AcWindowChrome: save placement failed - {ex.Message}"); } catch { }
        }
    }

    /// <summary>Settings > Interface "Save Layout Now". Runs on the render thread (a button in a
    /// frame): everything that touches a file is queued to the background writer.</summary>
    public static void SaveLayoutNow()
    {
        try
        {
            IntPtr hwnd = ResolveGameHwnd();
            if (hwnd != IntPtr.Zero && EngineSettings.RememberAcWindowPosition)
                TrySavePlacement(hwnd, GetWindowLong(hwnd, GwlStyle), Environment.TickCount64, force: true);
        }
        catch (Exception ex)
        {
            try { RynthLog.UI($"AcWindowChrome: save window failed - {ex.Message}"); } catch { }
        }

        try { ImGuiBackend.Hud.MonsterHudSettings.Save(); } catch { /* best-effort */ }

        try
        {
            // To the imgui.ini of the panel layout in use (this character's, or the PC-wide default).
            if (ImGuiNET.ImGui.GetCurrentContext() != IntPtr.Zero)
                PanelLayout.QueueIniSave(ImGuiNET.ImGui.SaveIniSettingsToMemory(), explicitSave: true);
        }
        catch (Exception ex)
        {
            try { RynthLog.UI($"AcWindowChrome: imgui.ini save failed - {ex.Message}"); } catch { }
        }

        // Rewrites the layout's panel_state.txt from the in-memory state (even with Remember Open Windows off).
        UiBackgroundWriter.Enqueue("panel state (save now)", PanelStateStore.Flush);

        try
        {
            // The PC-wide default with Panel Layout Per Character on is only read (2026-11-05): say so.
            string? problem = PanelLayout.SavePlacesProblem();
            if (problem == null)
                AcMainThreadQueue.EnqueueWriteToChat("[RynthCore] Saved open windows and HUD positions.", 1);
            else
                AcMainThreadQueue.EnqueueWriteToChat("[RynthCore] Saved HUD positions. Open windows and their places weren't saved: " + problem + ".", 0x1A);
        }
        catch { /* chat may not be ready */ }
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    /// <summary>
    /// In the world after a login: not the login screen, not character select (where AC's window
    /// is its small 800x600 one), not AC closing. A mode not seen yet counts as the world, as
    /// elsewhere in the engine; the 30 s rule and the login-shrink guard cover that gap.
    /// </summary>
    private static bool InWorld()
        => LoginLifecycleHooks.HasObservedLoginComplete
            && UiFlowHooks.InWorldOrUnknown
            && !UiFlowHooks.ClientCleanupStarted;

    private static bool KeyReady(long now, out string? key)
        => TryResolveKey(SessionStateRegistry.LastServerName, SessionStateRegistry.LastCharacterName,
            _firstTickMs == 0 ? 0 : now - _firstTickMs, NoKeyFallbackMs, out key);

    private static string PlacementPath(string? key)
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "RynthCore", PlacementFileName(key));
    }

    private static int ReadMarker(IntPtr hwnd) => unchecked((int)GetProp(hwnd, StyleProp).ToInt64());

    /// <summary>
    /// True while the placement after the login may still move the game window (TryRestorePlacement has not decided
    /// for this window yet): pop-outs that opened meanwhile sit where the window's launch spot put them, until they
    /// follow it (ImGuiPopOuts.FollowGameWindowMove). False once decided (an HWND property: a hot reload keeps it),
    /// without a game window or a game-thread executor, and PendingCapMs after it was first asked in the world.
    /// 2026-12-02: ImGuiPanelHost moved the Shortcuts and Game Panels bars out from under the misplaced chat pop-outs
    /// at every login, and that spot replaced their saved one. AC's render thread.
    /// </summary>
    internal static bool PlacementPending
    {
        get
        {
            try
            {
                IntPtr hwnd = ResolveGameHwnd();
                if (hwnd == IntPtr.Zero || !ImGuiBackend.Win32Backend.CanRunOnGameThread || PlacementDone(hwnd)) return false;
                if (!InWorld()) return true;   // the placement runs once the character is in the world
                long now = Environment.TickCount64;
                if (_pendingAskedMs == 0) _pendingAskedMs = now;
                return now - _pendingAskedMs <= PendingCapMs;
            }
            catch
            {
                return false;
            }
        }
    }

    private static bool PlacementDone(IntPtr hwnd) => GetProp(hwnd, PlacementDoneProp) != IntPtr.Zero;

    /// <summary>Game HWND for Settings toggles (EntryPoint, else Win32Backend).</summary>
    internal static IntPtr ResolveGameHwndForSettings() => ResolveGameHwnd();

    private static IntPtr ResolveGameHwnd()
    {
        IntPtr hwnd = EntryPoint.GameHwnd;
        if (hwnd != IntPtr.Zero) return hwnd;
        try { return ImGuiBackend.Win32Backend.GameHwnd; } catch { return IntPtr.Zero; }
    }

    /// <summary>True when the outer rect fills a monitor and has no caption: exclusive fullscreen or
    /// an already borderless fullscreen; do not fight it.</summary>
    private static bool LooksExclusiveFullscreen(IntPtr hwnd, int style)
    {
        if ((style & WsCaption) != 0) return false;
        if (!GetWindowRect(hwnd, out RECT wr)) return false;
        IntPtr mon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
        if (mon == IntPtr.Zero) return false;
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(mon, ref mi)) return false;
        int mw = mi.rcMonitor.Right - mi.rcMonitor.Left;
        int mh = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
        int ww = wr.Right - wr.Left;
        int wh = wr.Bottom - wr.Top;
        return Math.Abs(ww - mw) <= 4 && Math.Abs(wh - mh) <= 4
            && Math.Abs(wr.Left - mi.rcMonitor.Left) <= 4
            && Math.Abs(wr.Top - mi.rcMonitor.Top) <= 4;
    }

    private static List<Rect> Monitors() => EnumMonitors(work: false);

    /// <summary>Each monitor's work area (the screen minus the taskbar): where a restored window is pulled onto.</summary>
    private static List<Rect> WorkAreas() => EnumMonitors(work: true);

    private static List<Rect> EnumMonitors(bool work)
    {
        var list = new List<Rect>(4);
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr mon, IntPtr dc, ref RECT rc, IntPtr data) =>
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(mon, ref mi))
            {
                RECT m = work ? mi.rcWork : mi.rcMonitor;
                list.Add(new Rect(m.Left, m.Top, m.Right, m.Bottom));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool AdjustWindowRectEx(ref RECT lpRect, int dwStyle, bool bMenu, int dwExStyle);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetProp(IntPtr hWnd, string lpString, IntPtr hData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetProp(IntPtr hWnd, string lpString);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr RemoveProp(IntPtr hWnd, string lpString);
}
