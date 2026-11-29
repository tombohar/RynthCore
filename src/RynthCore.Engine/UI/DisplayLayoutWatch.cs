// ============================================================================
//  RynthCore.Engine - UI/DisplayLayoutWatch.cs
//  A monitor added or removed while the game runs (2026-11-27: a second monitor
//  unplugged; the game window was stretched and four pop-outs were left off the
//  screen). The game WndProc notes the messages such a change sends:
//  WM_DISPLAYCHANGE, WM_SETTINGCHANGE for the work area (SPI_SETWORKAREA) and
//  WM_DPICHANGED; Windows sends them in bursts (DisplayChangeDebounce). Once a
//  burst is over, one job on the game thread puts the game window back to AC's
//  resolution (AcWindowChrome.OnDisplayChanged) and then draws the pop-outs on
//  the screen, keeping their homes (ImGuiPopOuts.OnDisplayChanged). Docked
//  panels and the docked bar need nothing here: they follow ImGui's display
//  size from their homes (UI/PanelPlacement).
//  It also notes the player resizing the game window by hand (the OS modal
//  size loop), so a stretch the player made is never undone as the display's.
//
//  Threads: OnGameMessage runs in the game WndProc, Poll in the frame loop (both
//  AC's main thread); Settling is read by LayeredWindow's WndProc. One lock.
// ============================================================================

using System;

namespace RynthCore.Engine.UI;

internal static class DisplayLayoutWatch
{
    private const uint WmDisplayChange = 0x007E;
    private const uint WmSettingChange = 0x001A;
    private const uint WmDpiChanged = 0x02E0;
    private const uint WmEnterSizeMove = 0x0231;
    private const uint WmExitSizeMove = 0x0232;
    private const long SpiSetWorkArea = 0x002F;

    private static readonly object Sync = new();
    private static readonly DisplayChangeDebounce Debounce = new();
    private static volatile bool _pending;
    private static bool _gameSizing;
    private static long _gameSizedAtMs;
    private static string _first = "";

    /// <summary>The game WndProc, every message: notes the display-change ones and the game window's own size loop. Cheap.</summary>
    public static void OnGameMessage(uint msg, IntPtr wParam)
    {
        switch (msg)
        {
            case WmDisplayChange: Note("WM_DISPLAYCHANGE"); break;
            case WmDpiChanged: Note("WM_DPICHANGED"); break;
            case WmSettingChange when (long)wParam == SpiSetWorkArea: Note("a work-area change"); break;
            case WmEnterSizeMove:
                lock (Sync) _gameSizing = true;
                break;
            case WmExitSizeMove:
                lock (Sync)
                {
                    _gameSizing = false;
                    _gameSizedAtMs = Environment.TickCount64;
                }
                break;
        }
    }

    private static void Note(string what)
    {
        lock (Sync)
        {
            if (!Debounce.Pending) _first = what;
            Debounce.Note(Environment.TickCount64);
            _pending = true;
        }
    }

    /// <summary>
    /// The frame loop: when a burst is over, posts the look at the game window and the pop-outs to the
    /// game thread (never inside the render call). Cheap while nothing is pending.
    /// </summary>
    public static void Poll(long nowMs)
    {
        if (!_pending) return;
        long start;
        int count;
        string first;
        lock (Sync)
        {
            if (!Debounce.TakeDue(nowMs, out start, out count)) return;
            _pending = Debounce.Pending;
            first = _first;
        }
        if (!ImGuiBackend.Win32Backend.PostToGameThread(() => Run(start, count, first)))
            RynthLog.UI("DisplayLayoutWatch: the display changed, but there is no game window to look at.");
    }

    /// <summary>
    /// Inside a display change (a burst pending, or just looked at): a window move the OS makes now is the
    /// display change's, not the player's (LayeredWindow does not report it as a move to save). Any thread.
    /// </summary>
    public static bool Settling
    {
        get
        {
            lock (Sync) return Debounce.Settling(Environment.TickCount64);
        }
    }

    /// <summary>The player was resizing (or moving) the game window by hand at or after <paramref name="sinceMs"/>.</summary>
    public static bool GameSizedByHandSince(long sinceMs)
    {
        lock (Sync) return _gameSizing || (_gameSizedAtMs != 0 && _gameSizedAtMs >= sinceMs);
    }

    private static void Run(long burstStartMs, int count, string first)
    {
        long now = Environment.TickCount64;
        RynthLog.UI($"DisplayLayoutWatch: the display layout changed ({count} message(s) from {first} over {now - burstStartMs} ms): checking the game window and the pop-outs.");
        try { AcWindowChrome.OnDisplayChanged(burstStartMs); }
        catch (Exception ex) { RynthLog.UI($"DisplayLayoutWatch: the game window check threw {ex.GetType().Name}: {ex.Message}"); }
        try { ImGuiBackend.ImGuiPopOuts.OnDisplayChanged(); }
        catch (Exception ex) { RynthLog.UI($"DisplayLayoutWatch: the pop-out check threw {ex.GetType().Name}: {ex.Message}"); }
        lock (Sync) Debounce.Looked(Environment.TickCount64);
    }
}
