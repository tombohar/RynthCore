// ============================================================================
//  RynthCore.Headless - Adapter/RemoteWindows.cs
//  The windows a plugin lists in its sections manifest (RynthPluginGetSectionsJson, "windows"),
//  hosted for a client that offers "ui". In the retail client RynthCore's panel host draws such
//  a window (RynthAi's dashboard is one) and hands its body to the plugin's RynthPluginRenderEmbed;
//  here this does the same inside RemoteUi's ImGui context, and a small bar of buttons opens and
//  closes them. What the plugin draws goes to the client like everything else: as triangles.
//
//  What it keeps from the engine's host (ImGui/Panels/PluginWindowFace.cs, UI/Sections/PluginWindows.cs):
//  a "takeOver" window (the dashboard) is open to begin with; "chrome": "none" is a window with no
//  title bar or background; "fitHeight" follows the height the plugin asks for; "edgeToEdge" has no
//  padding; a window that failed is asked again every 5 s. What it leaves out: pop-outs, saved sizes
//  (places are kept since 2026-12-17: "where each window sits" below), text-size steps, windows that
//  belong to one game server (this host doesn't detect them).
//  An engine face can stand in for a window of the same title (HostDashboard.StandsIn: the engine's
//  RynthAi face, which draws the Classic look, while the dashboard's look is Classic): the window isn't
//  drawn, its bar button opens and closes the face, and whichever was open hands its open state to the
//  other when the look changes, as the engine's TakeOver and ReleaseTakeOver do.
//  Runs on the render path of RemoteUi.Frame, with its ImGui context current.
// ============================================================================

using System.Globalization;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI.Sections;
using RynthCore.Headless.Host;

namespace RynthCore.Headless.Adapter;

internal sealed class RemoteWindows
{
    private const long ManifestEveryMs = 2000, RetryMs = 5000;
    private const float Margin = 12f;

    private sealed record Hosted(PluginHost.Plugin Plugin, SectionWindowDecl Decl)
    {
        public string Key => Plugin.Name + "/" + Decl.Id;
    }

    private sealed class Shown
    {
        public long FailedAtMs = -1;
        public float WantHeight, Extra, Width;
        public int Order;
        public Vector2 LastSize;
    }

    private readonly PluginHost _plugins;
    private List<Hosted> _windows = new();
    // _asFace: the windows an engine face stands in for now (HostDashboard.StandsIn).
    private readonly HashSet<string> _open = new(), _seen = new(), _asFace = new();
    private readonly Dictionary<string, Shown> _state = new();
    private long _nextManifestMs;

    public RemoteWindows(PluginHost plugins) => _plugins = plugins;

    /// <summary>The titles of the windows plugins offer, open or not (for the checks and the log).</summary>
    public IReadOnlyList<(string Title, bool Open)> Offered =>
        _windows.Where(Listed).Select(h => (h.Decl.Title, _open.Contains(h.Key))).ToList();

    /// <summary>Opens or closes a window by its title. False when no plugin offers one.</summary>
    public bool Set(string title, bool open)
    {
        if (RynthCore.HostUi.HostDashboard.StandsIn(title)) return false;   // the engine face's (HostDashboard.PanelOpen)
        Hosted? h = _windows.FirstOrDefault(w => w.Decl.Title.Equals(title, StringComparison.OrdinalIgnoreCase) && Listed(w));
        if (h == null) return false;
        if (open) _open.Add(h.Key); else _open.Remove(h.Key);
        return true;
    }

    /// <summary>What a plugin's SetPanelOpen asks: mode 1 open, 0 close, 2 toggle, -1 just ask. 1 open / 0 closed afterwards, -1 no such window.</summary>
    public int PanelOpen(string title, int mode)
    {
        if (RynthCore.HostUi.HostDashboard.StandsIn(title)) return -1;   // the engine face's (HostDashboard.PanelOpen)
        Hosted? h = _windows.FirstOrDefault(w => w.Decl.Title.Equals(title, StringComparison.OrdinalIgnoreCase) && Listed(w));
        if (h == null) return -1;
        bool open = _open.Contains(h.Key);
        if (mode == 1) open = true;
        else if (mode == 0) open = false;
        else if (mode == 2) open = !open;
        if (open) _open.Add(h.Key); else _open.Remove(h.Key);
        return open ? 1 : 0;
    }

    /// <summary>A window this host can show: one game server's windows aren't (nothing here detects the server).</summary>
    private static bool Listed(Hosted h) => h.Decl.Server.Length == 0 && h.Decl.Surface.Length > 0;

    /// <summary>One frame: the plugins' manifests now and then, the button bar, and every window that is open.</summary>
    public void Draw(Vector2 display, float scale, long nowMs)
    {
        _screenChanged = Math.Abs(display.X - _screen.X) >= 1f || Math.Abs(display.Y - _screen.Y) >= 1f;
        _screen = display;
        if (nowMs >= _nextManifestMs)
        {
            _nextManifestMs = nowMs + ManifestEveryMs;
            ReadManifests();
        }
        HandOver();
        DrawBar(scale);
        foreach (Hosted h in _windows.ToList())
            if (Listed(h) && _open.Contains(h.Key) && !_asFace.Contains(h.Key))
                DrawWindow(h, display, scale, nowMs);
        SavePlacesIfDue(nowMs);
    }

    /// <summary>
    /// A window an engine face now stands in for (or no longer does) hands its open state over: the one
    /// that shows is open if either was, and the other is closed, so a later change carries it back.
    /// </summary>
    private void HandOver()
    {
        foreach (Hosted h in _windows)
        {
            if (!Listed(h)) continue;
            string title = h.Decl.Title;
            bool face = RynthCore.HostUi.HostDashboard.StandsIn(title);
            if (face == _asFace.Contains(h.Key)) continue;
            if (face)
            {
                if (_open.Remove(h.Key)) RynthCore.HostUi.HostDashboard.SetFaceOpen(title, true);
                _asFace.Add(h.Key);
            }
            else
            {
                if (RynthCore.HostUi.HostDashboard.FaceOpen(title))
                {
                    _open.Add(h.Key);
                    RynthCore.HostUi.HostDashboard.SetFaceOpen(title, false);
                }
                _asFace.Remove(h.Key);
            }
        }
    }

    private void ReadManifests()
    {
        var found = new List<Hosted>();
        foreach (PluginHost.Plugin p in _plugins.LivePlugins())
        {
            string? json = _plugins.SectionsJson(p);
            if (json == null) continue;
            SectionManifest manifest = SectionManifestParser.Parse(p.Name, json, out _);
            foreach (SectionWindowDecl decl in manifest.Windows) found.Add(new Hosted(p, decl));
        }
        _windows = found;
        foreach (Hosted h in found)
        {
            // A window that takes the place of an engine panel with a bar button (RynthAi's dashboard)
            // is open to begin with; once the player closes it, it stays closed. One taking a panel
            // opened from elsewhere (the Meta and Loot Editor windows) waits to be opened.
            if (_seen.Add(h.Key) && h.Decl.TakeOver && h.Decl.Bar && Listed(h)) _open.Add(h.Key);
        }
    }

    /// <summary>A bar of buttons, one per window the plugins put on the engine's bar, lit while open.</summary>
    private void DrawBar(float scale)
    {
        List<Hosted> bar = _windows.Where(h => Listed(h) && h.Decl.Bar).ToList();
        // The windows plugins build as display lists (RynthSort, RynthLua, Oracle, ...), as the engine bar's Scripts menu has them.
        var scripts = RynthCore.HostUi.HostScripts.BarWindows();
        if (bar.Count == 0 && scripts.Count == 0) return;
        ImGui.SetNextWindowPos(new Vector2(Margin, Margin), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(0.75f);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoSavedSettings;
        if (ImGui.Begin("Rynth##rwbar", flags))
        {
            ImGui.TextDisabled("Rynth");
            foreach (Hosted h in bar)
            {
                ImGui.SameLine();
                bool face = _asFace.Contains(h.Key);
                bool on = face ? RynthCore.HostUi.HostDashboard.FaceOpen(h.Decl.Title) : _open.Contains(h.Key);
                if (on) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
                if (ImGui.Button(h.Decl.Title + "##rwb_" + h.Key))
                {
                    if (face) RynthCore.HostUi.HostDashboard.SetFaceOpen(h.Decl.Title, !on);
                    else if (on) _open.Remove(h.Key); else _open.Add(h.Key);
                }
                if (on) ImGui.PopStyleColor();
            }
            foreach ((string key, string title, bool on) in scripts)
            {
                ImGui.SameLine();
                if (on) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
                if (ImGui.Button(title + "##rws_" + key)) RynthCore.HostUi.HostScripts.Toggle(key);
                if (on) ImGui.PopStyleColor();
            }
        }
        ImGui.End();
    }

    private void DrawWindow(Hosted h, Vector2 display, float scale, long nowMs)
    {
        SectionWindowDecl d = h.Decl;
        if (!_state.TryGetValue(h.Key, out Shown? st))
        {
            st = new Shown { Order = _state.Count };
            _state[h.Key] = st;
        }

        float k = Math.Max(0.5f, scale);
        float width = st.Width > 0f ? st.Width : d.Width * k;
        float height = d.Height * k;
        bool fit = d.FitHeight && st.WantHeight > 0f;
        if (fit) height = st.WantHeight + st.Extra;

        // Where it first appears: where it was last time (window-places.txt), else its corner when it names one, else
        // cascaded from the top left. Put back where it was whenever the screen changes size, if it fits there.
        Vector2 size = new(width, height);
        bool again = !_placed.Contains(h.Key) || _screenChanged;
        Vector2 known = st.LastSize.X > 0f ? st.LastSize : size;
        if (again && _places.TryGetValue(h.Key, out string? place) && PlaceAt(place, known, display, out Vector2 at))
        {
            ImGui.SetNextWindowPos(at, ImGuiCond.Always);
            _squeezed.Remove(h.Key);
        }
        else
        {
            if (again && _places.ContainsKey(h.Key)) _squeezed.Add(h.Key);   // too small a screen: back when it grows
            ImGui.SetNextWindowPos(FirstPlace(d, size, display, st.Order), ImGuiCond.FirstUseEver);
        }
        _placed.Add(h.Key);
        ImGui.SetNextWindowSize(size, fit && !ImGui.IsMouseDown(ImGuiMouseButton.Left) ? ImGuiCond.Always : ImGuiCond.FirstUseEver);
        if (!d.FitHeight)
            ImGui.SetNextWindowSizeConstraints(new Vector2(d.MinWidth * k, d.MinHeight * k), new Vector2(float.MaxValue));

        ImGuiWindowFlags flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoSavedSettings;
        if (d.Frameless) flags |= ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground;
        if (d.FitHeight) flags |= ImGuiWindowFlags.NoResize;

        bool padded = !d.EdgeToEdge && !d.Frameless;
        if (!padded) ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        if (d.Frameless) ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        string id = d.Title + "##rw_" + h.Key;
        bool open = true;
        bool visible = d.Frameless ? ImGui.Begin(id, flags) : ImGui.Begin(id, ref open, flags);
        if (d.Frameless) ImGui.PopStyleVar();
        if (!padded) ImGui.PopStyleVar();
        try
        {
            NotePlace(h, st, display, nowMs);
            if (visible) Body(h, st, nowMs);
        }
        finally
        {
            ImGui.End();
        }
        if (!open) _open.Remove(h.Key);
    }

    private void Body(Hosted h, Shown st, long nowMs)
    {
        Vector2 start = ImGui.GetCursorScreenPos();
        Vector2 avail = ImGui.GetContentRegionAvail();
        int result = PluginHost.EmbedFailed;
        if (st.FailedAtMs < 0 || nowMs - st.FailedAtMs >= RetryMs)
        {
            ImGui.PushID(h.Decl.Surface);
            float wantHeight;
            // The window is "the panel being drawn": its text size picks the fonts, and the Settings
            // drawers and window drags need one (RynthCore.HostUi).
            using (RynthCore.HostUi.HostDashboard.Panel(h.Decl.Title))
                result = _plugins.RenderEmbed(h.Plugin, h.Decl.Surface, avail.X, avail.Y, out _, out wantHeight);
            ImGui.PopID();
            if (result == PluginHost.EmbedFailed) st.FailedAtMs = nowMs;
            else if (result == PluginHost.EmbedDrawn)
            {
                st.FailedAtMs = -1;
                st.Width = ImGui.GetWindowWidth();
                if (h.Decl.FitHeight && wantHeight > 0f && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    st.WantHeight = wantHeight;
                    st.Extra = Math.Max(0f, ImGui.GetWindowHeight() - avail.Y);
                }
                return;
            }
        }
        ImGui.SetCursorScreenPos(start + new Vector2(6, 6));
        ImGui.TextDisabled(result == PluginHost.EmbedFailed
            ? $"{h.Plugin.Name} couldn't draw {h.Decl.Title}. It tries again in a few seconds."
            : $"Waiting for {h.Plugin.Name}...");
    }

    // ── where each window sits (2026-12-17) ───────────────────────────────────
    // The client's screen can shrink for a while (Mattekar's Status Only shows the game in a small window): ImGui then
    // pushes every window inside it, and nothing moved them back when the screen grew again. Each window's place is
    // kept as the nearest screen corner and the gap to it, put back when the screen changes size (if it fits there)
    // and when the window first opens, and saved, so it also keeps between starts.
    private static readonly string PlacesFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RynthCore", "rynth-host", "window-places.txt");
    private readonly Dictionary<string, string> _places = LoadPlaces();
    private readonly HashSet<string> _placed = new(), _squeezed = new();
    private Vector2 _screen;
    private bool _screenChanged;
    private long _placesDirtyAtMs = -1;

    /// <summary>Inside Begin: remembers where the window is now, unless the screen just changed or is too small for its place.</summary>
    private void NotePlace(Hosted h, Shown st, Vector2 display, long nowMs)
    {
        Vector2 pos = ImGui.GetWindowPos(), size = ImGui.GetWindowSize();
        st.LastSize = size;
        if (_screenChanged || _squeezed.Contains(h.Key) || display.X < 50f || display.Y < 50f) return;
        string now = PlaceOf(pos, size, display);
        if (_places.TryGetValue(h.Key, out string? old) && old == now) return;
        _places[h.Key] = now;
        if (_placesDirtyAtMs < 0) _placesDirtyAtMs = nowMs;
    }

    private static string PlaceOf(Vector2 pos, Vector2 size, Vector2 display)
    {
        bool right = pos.X + size.X / 2f > display.X / 2f, bottom = pos.Y + size.Y / 2f > display.Y / 2f;
        float dx = right ? display.X - (pos.X + size.X) : pos.X, dy = bottom ? display.Y - (pos.Y + size.Y) : pos.Y;
        return string.Format(CultureInfo.InvariantCulture, "{0}{1},{2:0},{3:0}", bottom ? "b" : "t", right ? "r" : "l", dx, dy);
    }

    private static bool PlaceAt(string place, Vector2 size, Vector2 display, out Vector2 at)
    {
        at = default;
        string[] p = place.Split(',');
        if (p.Length != 3 || p[0].Length != 2
            || !float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float dx)
            || !float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float dy)) return false;
        at = new Vector2(p[0][1] == 'r' ? display.X - size.X - dx : dx, p[0][0] == 'b' ? display.Y - size.Y - dy : dy);
        return at.X >= -2f && at.Y >= -2f && at.X + size.X <= display.X + 2f && at.Y + size.Y <= display.Y + 2f;
    }

    private static Dictionary<string, string> LoadPlaces()
    {
        var places = new Dictionary<string, string>();
        try
        {
            if (File.Exists(PlacesFile))
                foreach (string line in File.ReadAllLines(PlacesFile))
                {
                    int eq = line.LastIndexOf('=');
                    if (eq > 0) places[line[..eq]] = line[(eq + 1)..].Trim();
                }
        }
        catch { }   // no places: windows open where they always did
        return places;
    }

    private void SavePlacesIfDue(long nowMs)
    {
        if (_placesDirtyAtMs < 0 || nowMs - _placesDirtyAtMs < 2000) return;
        _placesDirtyAtMs = -1;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PlacesFile)!);
            string tmp = PlacesFile + ".tmp";
            File.WriteAllLines(tmp, _places.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value));
            File.Move(tmp, PlacesFile, true);
        }
        catch { }   // next change tries again
    }

    private static Vector2 FirstPlace(SectionWindowDecl d, Vector2 size, Vector2 display, int order)
    {
        float right = Math.Max(Margin, display.X - size.X - Margin), bottom = Math.Max(Margin, display.Y - size.Y - Margin);
        float centre = Math.Max(Margin, (display.X - size.X) / 2f);
        return d.Corner switch
        {
            "topLeft" => new Vector2(Margin, Margin + 40f),
            "topRight" => new Vector2(right, Margin + 40f),
            "bottomLeft" => new Vector2(Margin, bottom),
            "bottomRight" => new Vector2(right, bottom),
            "top" => new Vector2(centre, Margin + 40f),
            "bottom" => new Vector2(centre, bottom),
            _ => new Vector2(Margin + 30f * order, 60f + 30f * order),
        };
    }
}
