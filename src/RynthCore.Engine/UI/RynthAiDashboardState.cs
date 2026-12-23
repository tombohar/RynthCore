// ============================================================================
//  RynthCore.Engine - UI/RynthAiDashboardState.cs
//  The RynthAi dashboard's minimized state, shared by its Avalonia and ImGui
//  faces, and the ImGui face's target bar and player vitals toggles,
//  persisted to %AppData%\RynthCore\rynthai_avalonia.cache (line 1
//  minimized|expanded, line 2 unused, line 3 target|notarget, line 4
//  vitals|novitals; line 5 filesopen|nofiles, the Loaded files drawer; line 9
//  ranges|noranges, the Ranges drawer; line 10 patrol|nopatrol, the Patrol
//  drawer; line 11 remote|noremote, the Mini Remote drawer; line 12 the
//  drawers moved to the side they don't start on, "moved:key,key"; line 13
//  quick|noquick, the My settings drawer: the drawers on the dashboard's
//  edges, ImGui/Panels/DashboardDrawers.cs; line 14 classic|modern, the
//  dashboard's look, line 15 the Classic look's open tab (its key, e.g.
//  "options"; a number before 2026-12-05, the old eight tabs' index) and line
//  16 advanced|basic, the Classic look's Advanced Options (its Loot and
//  Advanced tabs), ImGui/Panels/Classic); line 17 the Classic window's size
//  when dragged bigger than its default, "WxH" in layout px ("-" = default;
//  a bare number there is the 12-06 morning's zoom, ignored), line 18 the
//  Modern dashboard's own size, "WxH" in logical px, put back when the Classic
//  look ends (the two looks share one window), line 19 the Classic look's text
//  size in percent. Line 2
//  was the Monsters button's Simple/Advanced mode, retired 2026-10-01 with the
//  basic Monsters panel: it is still written ("advanced") so the lines after
//  it keep their places, and ignored on read. Lines 7 and 8 (the dashboard's
//  size with the files block folded / open) are unused since the files moved
//  to a drawer (2026-10-05); kept as read so the lines after them keep their
//  places.
//
//  Deliberately NOT on RynthAiPanel: the engine loads this before
//  AvaloniaOverlay.Start(), and touching RynthAiPanel there runs its static
//  constructor, whose brushes create Dispatcher.UIThread on the wrong thread
//  and kill the whole overlay (PlatformNotSupportedException in MainLoop; see
//  the invariant in EntryPoint next to ChatModel.EnsureSettingsLoaded).
//  Keep Avalonia types out of this class.
// ============================================================================

using System;
using System.IO;

namespace RynthCore.Engine.UI;

internal static class RynthAiDashboardState
{
    private static volatile bool _minimized;
    private static volatile bool _showTargetBar = true;
    private static volatile bool _showVitals = true;
    private static volatile bool _filesOpen;            // the Loaded files drawer (Profile/Nav/Loot/Meta pickers); a popped-out
                                                        // dashboard shows the same block inline instead
    private static volatile bool _barCollapsed;         // the RynthCore bar shows only its grip + expand
    private static volatile bool _rangesOpen;           // the Ranges drawer beside the dashboard is open
    private static volatile bool _patrolOpen;           // the Patrol drawer beside the dashboard is open
    private static volatile bool _remoteOpen;           // the Mini Remote drawer beside the dashboard is open
    private static volatile bool _quickOpen;            // the My settings drawer beside the dashboard is open
    private static volatile bool _classic;              // the Classic (tabbed) look instead of the dashboard
    private static volatile int _classicTab;            // the Classic look's open tab (an index into ClassicTabKeys)
    private static volatile bool _classicAdvanced;      // the Classic look's Advanced Options: its Loot and Advanced tabs show
    private static volatile int _classicW, _classicH;   // the Classic window's size dragged bigger (layout px), 0 = its default
    private static volatile int _classicText = DefaultClassicText;   // the Classic look's text size, percent
    private static volatile int _classicOpacity;        // the Classic look's background opacity, percent; 0 = RynthAi's Background Opacity
    private static volatile int _modernW, _modernH;     // the Modern dashboard's own size (logical px), 0 = not known yet
    public const int DefaultClassicText = 100, MinClassicText = 70, MaxClassicText = 250;
    public const int MinClassicOpacity = 10, MaxClassicOpacity = 100;
    // Drawer keys on the side they don't start on (a tab's right-click moves it). Copy-on-write.
    private static volatile string[] _moved = Array.Empty<string>();
    // Lines 7 and 8, unused since 2026-10-05: written back as read.
    private static string _line7 = "-", _line8 = "-";
    private static bool _loaded;
    private static readonly object LoadSync = new();

    private static string CachePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RynthCore", "rynthai_avalonia.cache");

    /// <summary>Minimized (loaded from disk on first use). Any thread.</summary>
    public static bool Minimized
    {
        get { EnsureLoaded(); return _minimized; }
    }

    /// <summary>Any thread; the file is written in the background.</summary>
    public static void SetMinimized(bool minimized)
    {
        EnsureLoaded();
        _minimized = minimized;
        UiBackgroundWriter.Enqueue("rynthai minimized", Save);
    }

    /// <summary>The ImGui dashboard shows the target's name and health bar (at its bottom). Any thread.</summary>
    public static bool ShowTargetBar
    {
        get { EnsureLoaded(); return _showTargetBar; }
    }

    public static void SetShowTargetBar(bool show)
    {
        EnsureLoaded();
        _showTargetBar = show;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The ImGui dashboard shows the player's health, stamina and mana bars (at its bottom). Any thread.</summary>
    public static bool ShowVitals
    {
        get { EnsureLoaded(); return _showVitals; }
    }

    public static void SetShowVitals(bool show)
    {
        EnsureLoaded();
        _showVitals = show;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>
    /// The loaded-files block (Profile/Nav/Loot/Meta pickers, meta state) is open: the Loaded files drawer
    /// beside the dashboard, or the block inline on a popped-out dashboard. Any thread.
    /// </summary>
    public static bool FilesOpen
    {
        get { EnsureLoaded(); return _filesOpen; }
    }

    public static void SetFilesOpen(bool open)
    {
        EnsureLoaded();
        _filesOpen = open;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The ImGui bar is collapsed to its grip and an expand button. Any thread.</summary>
    public static bool BarCollapsed
    {
        get { EnsureLoaded(); return _barCollapsed; }
    }

    public static void SetBarCollapsed(bool collapsed)
    {
        EnsureLoaded();
        _barCollapsed = collapsed;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The Ranges drawer (ImGui/Panels/RangesSlideOut.cs) is open beside the dashboard. Any thread.</summary>
    public static bool RangesOpen
    {
        get { EnsureLoaded(); return _rangesOpen; }
    }

    public static void SetRangesOpen(bool open)
    {
        EnsureLoaded();
        _rangesOpen = open;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The Patrol drawer (routes and recorded hazards) is open beside the dashboard. Any thread.</summary>
    public static bool PatrolOpen
    {
        get { EnsureLoaded(); return _patrolOpen; }
    }

    public static void SetPatrolOpen(bool open)
    {
        EnsureLoaded();
        _patrolOpen = open;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The Mini Remote drawer (RynthAi's Mini Remote drawn by the plugin) is open beside the dashboard. Any thread.</summary>
    public static bool RemoteOpen
    {
        get { EnsureLoaded(); return _remoteOpen; }
    }

    public static void SetRemoteOpen(bool open)
    {
        EnsureLoaded();
        _remoteOpen = open;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The My settings drawer (pinned settings) is open beside the dashboard. Any thread.</summary>
    public static bool QuickOpen
    {
        get { EnsureLoaded(); return _quickOpen; }
    }

    public static void SetQuickOpen(bool open)
    {
        EnsureLoaded();
        _quickOpen = open;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>
    /// The Classic look's tabs, in order (2026-12-05: the classic tabbed layout). All of them show (until
    /// 2026-12-12 the last <see cref="ClassicAdvancedTabs"/> needed Advanced Options on). "/rc dashboard tab" takes these.
    /// </summary>
    public static readonly string[] ClassicTabKeys =
        { "options", "profiles", "vitals", "monsters", "items", "consumables", "buffs", "route", "meta", "loot", "advanced" };

    public const int ClassicAdvancedTabs = 2;

    // The eight tabs before 2026-12-05, for a saved index: Main, Monsters, Gear, Buffs, Route, Loot, Meta, Tuning.
    private static readonly string[] OldClassicTabs = { "options", "monsters", "items", "buffs", "route", "loot", "meta", "advanced" };

    /// <summary>The dashboard draws its Classic look: the tabbed window of ImGui/Panels/Classic. Any thread.</summary>
    public static bool Classic
    {
        get { EnsureLoaded(); return _classic; }
    }

    public static void SetClassic(bool classic)
    {
        EnsureLoaded();
        if (_classic == classic) return;
        _classic = classic;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The Classic look's open tab, an index into <see cref="ClassicTabKeys"/> (0 = Options). Any thread.</summary>
    public static int ClassicTab
    {
        get { EnsureLoaded(); return _classicTab; }
    }

    public static void SetClassicTab(int tab)
    {
        EnsureLoaded();
        if (_classicTab == tab) return;
        _classicTab = tab;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The Classic look's old Advanced Options switch (it showed the Loot and Advanced tabs; since
    /// 2026-12-12 they always show and the switch opens Settings). Kept so the saved state still reads. Any thread.</summary>
    public static bool ClassicAdvanced
    {
        get { EnsureLoaded(); return _classicAdvanced; }
    }

    public static void SetClassicAdvanced(bool on)
    {
        EnsureLoaded();
        if (_classicAdvanced == on) return;
        _classicAdvanced = on;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The Classic look's text size (1.1 = 110%): its text and, with it, its layout. Any thread.</summary>
    public static float ClassicTextScale
    {
        get { EnsureLoaded(); return _classicText / 100f; }
    }

    public static void SetClassicTextScale(float scale)
    {
        EnsureLoaded();
        int pct = Math.Clamp((int)MathF.Round(scale * 100f), MinClassicText, MaxClassicText);
        if (_classicText == pct) return;
        _classicText = pct;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>
    /// The Classic look's background opacity in percent (2026-12-12: only the backgrounds; text and buttons
    /// stay solid); 0 = never set, so RynthAi's Background Opacity setting. Any thread.
    /// </summary>
    public static int ClassicOpacity
    {
        get { EnsureLoaded(); return _classicOpacity; }
    }

    public static void SetClassicOpacity(int pct)
    {
        EnsureLoaded();
        pct = pct <= 0 ? 0 : Math.Clamp(pct, MinClassicOpacity, MaxClassicOpacity);
        if (_classicOpacity == pct) return;
        _classicOpacity = pct;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The Classic window's size in layout px once dragged bigger than its default; (0, 0) = the default. Any thread.</summary>
    public static System.Numerics.Vector2 ClassicSize
    {
        get { EnsureLoaded(); return new System.Numerics.Vector2(_classicW, _classicH); }
    }

    public static void SetClassicSize(System.Numerics.Vector2 size)
    {
        EnsureLoaded();
        int w = Math.Max(0, (int)MathF.Round(size.X)), h = Math.Max(0, (int)MathF.Round(size.Y));
        if (w == _classicW && h == _classicH) return;
        _classicW = w;
        _classicH = h;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The Modern dashboard's own size (logical px), or (0, 0) when not known yet. Any thread.</summary>
    public static System.Numerics.Vector2 ModernSize
    {
        get { EnsureLoaded(); return new System.Numerics.Vector2(_modernW, _modernH); }
    }

    public static void SetModernSize(System.Numerics.Vector2 size)
    {
        EnsureLoaded();
        int w = (int)MathF.Round(size.X), h = (int)MathF.Round(size.Y);
        if (w < 40 || h < 20 || (w == _modernW && h == _modernH)) return;
        _modernW = w;
        _modernH = h;
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>The drawer <paramref name="key"/> sits on the side it doesn't start on. Any thread.</summary>
    public static bool DrawerMoved(string key)
    {
        EnsureLoaded();
        return Array.IndexOf(_moved, key) >= 0;
    }

    public static void SetDrawerMoved(string key, bool moved)
    {
        EnsureLoaded();
        string[] cur = _moved;
        if ((Array.IndexOf(cur, key) >= 0) == moved) return;
        var list = new System.Collections.Generic.List<string>(cur);
        if (moved) list.Add(key);
        else list.Remove(key);
        _moved = list.ToArray();
        UiBackgroundWriter.Enqueue("rynthai dashboard state", Save);
    }

    /// <summary>Reads the file if it hasn't been read yet. Engine init calls this so AC's thread never does.</summary>
    public static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (LoadSync)
        {
            if (_loaded) return;
            try
            {
                string path = CachePath;
                if (File.Exists(path))
                {
                    string[] lines = File.ReadAllLines(path);
                    _minimized = lines.Length > 0 && lines[0].Trim().Equals("minimized", StringComparison.OrdinalIgnoreCase);
                    _showTargetBar = lines.Length < 3 || !lines[2].Trim().Equals("notarget", StringComparison.OrdinalIgnoreCase);
                    _showVitals = lines.Length < 4 || !lines[3].Trim().Equals("novitals", StringComparison.OrdinalIgnoreCase);
                    // "filesopen" only once the player opened them; the old "files" default reads as folded.
                    _filesOpen = lines.Length >= 5 && lines[4].Trim().Equals("filesopen", StringComparison.OrdinalIgnoreCase);
                    _barCollapsed = lines.Length >= 6 && lines[5].Trim().Equals("barcollapsed", StringComparison.OrdinalIgnoreCase);
                    if (lines.Length >= 7 && lines[6].Trim().Length > 0) _line7 = lines[6].Trim();
                    if (lines.Length >= 8 && lines[7].Trim().Length > 0) _line8 = lines[7].Trim();
                    _rangesOpen = lines.Length >= 9 && lines[8].Trim().Equals("ranges", StringComparison.OrdinalIgnoreCase);
                    _patrolOpen = lines.Length >= 10 && lines[9].Trim().Equals("patrol", StringComparison.OrdinalIgnoreCase);
                    _remoteOpen = lines.Length >= 11 && lines[10].Trim().Equals("remote", StringComparison.OrdinalIgnoreCase);
                    if (lines.Length >= 12 && lines[11].Trim().StartsWith("moved:", StringComparison.OrdinalIgnoreCase))
                        _moved = lines[11].Trim().Substring(6).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    _quickOpen = lines.Length >= 13 && lines[12].Trim().Equals("quick", StringComparison.OrdinalIgnoreCase);
                    _classic = lines.Length >= 14 && lines[13].Trim().Equals("classic", StringComparison.OrdinalIgnoreCase);
                    if (lines.Length >= 15)
                    {
                        string t = lines[14].Trim();
                        if (int.TryParse(t, out int old)) t = OldClassicTabs[Math.Clamp(old, 0, OldClassicTabs.Length - 1)];
                        _classicTab = Math.Max(0, Array.FindIndex(ClassicTabKeys, k => k.Equals(t, StringComparison.OrdinalIgnoreCase)));
                    }
                    _classicAdvanced = lines.Length >= 16 && lines[15].Trim().Equals("advanced", StringComparison.OrdinalIgnoreCase);
                    if (lines.Length >= 17)
                    {
                        string[] cw = lines[16].Trim().Split('x');
                        if (cw.Length == 2 && int.TryParse(cw[0], out int w) && int.TryParse(cw[1], out int h) && w > 0 && h > 0)
                        {
                            _classicW = w;
                            _classicH = h;
                        }
                    }
                    if (lines.Length >= 18)
                    {
                        string[] wh = lines[17].Trim().Split('x');
                        if (wh.Length == 2 && int.TryParse(wh[0], out int mw) && int.TryParse(wh[1], out int mh) && mw >= 40 && mh >= 20)
                        {
                            _modernW = mw;
                            _modernH = mh;
                        }
                    }
                    if (lines.Length >= 19 && int.TryParse(lines[18].Trim(), out int text))
                        _classicText = Math.Clamp(text, MinClassicText, MaxClassicText);
                    if (lines.Length >= 20 && int.TryParse(lines[19].Trim(), out int opacity) && opacity > 0)
                        _classicOpacity = Math.Clamp(opacity, MinClassicOpacity, MaxClassicOpacity);
                }
            }
            catch { /* corrupt cache: start expanded */ }
            _loaded = true;
        }
    }

    private static void Save()
    {
        try
        {
            string path = CachePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllText(path, (_minimized ? "minimized" : "expanded") + "\nadvanced\n"
                + (_showTargetBar ? "target" : "notarget") + "\n" + (_showVitals ? "vitals" : "novitals") + "\n"
                + (_filesOpen ? "filesopen" : "nofiles") + "\n" + (_barCollapsed ? "barcollapsed" : "bar") + "\n"
                + _line7 + "\n" + _line8 + "\n"
                + (_rangesOpen ? "ranges" : "noranges") + "\n" + (_patrolOpen ? "patrol" : "nopatrol") + "\n"
                + (_remoteOpen ? "remote" : "noremote") + "\n"
                + "moved:" + string.Join(",", _moved) + "\n" + (_quickOpen ? "quick" : "noquick") + "\n"
                + (_classic ? "classic" : "modern") + "\n"
                + ClassicTabKeys[Math.Clamp(_classicTab, 0, ClassicTabKeys.Length - 1)] + "\n"
                + (_classicAdvanced ? "advanced" : "basic") + "\n"
                + (_classicW > 0 ? _classicW + "x" + _classicH : "-") + "\n"
                + (_modernW > 0 ? _modernW + "x" + _modernH : "-") + "\n"
                + _classicText + "\n"
                + _classicOpacity + "\n");
        }
        catch { /* best-effort */ }
    }
}
