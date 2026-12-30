// ============================================================================
//  RynthCore.Headless - Adapter/RemoteWindows.cs
//  The windows a plugin lists in its sections manifest (RynthPluginGetSectionsJson, "windows"),
//  hosted for a client that offers "ui". In the retail client RynthCore's panel host draws such
//  a window (RynthAi's dashboard is one) and hands its body to the plugin's RynthPluginRenderEmbed;
//  here this does the same inside RemoteUi's ImGui context, and the "Rynth" bar (HostUi.HostBar, the
//  game bar's look) opens and closes them. What the plugin draws goes to the client like everything else: as triangles.
//
//  What it keeps from the engine's host (ImGui/Panels/PluginWindowFace.cs, UI/Sections/PluginWindows.cs):
//  a "takeOver" window (the dashboard) is open to begin with; "chrome": "none" is a window with no
//  title bar or background; "fitHeight" follows the height the plugin asks for; "edgeToEdge" has no
//  padding; a window that failed is asked again every 5 s; a window that belongs to one game server
//  ("server") shows only for a client whose world name is one the manifests list for that server (the
//  engine also goes by the connect host, which this host doesn't know). Where each window sits is kept
//  (WindowPlaces). What it leaves out: pop-outs, saved sizes, text-size steps.
//  An engine face can stand in for a window of the same title (HostDashboard.StandsIn: the engine's
//  RynthAi face, which draws the Classic look, while the dashboard's look is Classic): the window isn't
//  drawn, its bar button opens and closes the face, and whichever was open hands its open state to the
//  other when the look changes, as the engine's TakeOver and ReleaseTakeOver do.
//  Runs on the render path of RemoteUi.Frame, with its ImGui context current.
// ============================================================================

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
        public float FitK;   // the text size factor the width was last fitted at (0 = not yet)
        public Vector2 LastPos, LastSize;   // as drawn last frame (for snapping)
        public bool TitleHeld;              // its title bar is being dragged (HostSnap)
        public int Order;
    }

    private readonly PluginHost _plugins;
    private List<Hosted> _windows = new();
    // The game servers the plugins' manifests declare (id -> world names), from the last read.
    private Dictionary<string, List<string>> _servers = new(StringComparer.OrdinalIgnoreCase);
    // _asFace: the windows an engine face stands in for now (HostDashboard.StandsIn).
    private readonly HashSet<string> _open = new(), _seen = new(), _asFace = new();
    private readonly Dictionary<string, Shown> _state = new();
    private readonly WindowPlaces _places = new();
    private long _nextManifestMs;
    private readonly BarPlace _barPlace;
    private bool _bringBar;
    private bool _barFolded;   // the bar's fold caret, for this run

    public RemoteWindows(PluginHost plugins)
    {
        _plugins = plugins;
        _barPlace = new BarPlace(_places);
    }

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

    /// <summary>A window this host can show: every window that isn't one game server's, and that server's on its world.</summary>
    private bool Listed(Hosted h) => h.Decl.Surface.Length > 0 && (h.Decl.Server.Length == 0 || ServerHere(h.Decl.Server));

    /// <summary>The client's world is one the manifests list for game server <paramref name="id"/>.</summary>
    private bool ServerHere(string id) =>
        _servers.TryGetValue(id, out List<string>? worlds) && AdapterPlugins.WorldMatches(_plugins.Context.Session.WorldName, worlds);

    /// <summary>"/rynth bar": the button bar goes back to where it first sat, for a player who can't reach it.</summary>
    public void BringBar() => _bringBar = true;

    /// <summary>One frame: the plugins' manifests now and then, the button bar, and every window that is open.</summary>
    public void Draw(Vector2 display, float scale, long nowMs)
    {
        _places.BeginFrame(display);
        if (nowMs >= _nextManifestMs)
        {
            _nextManifestMs = nowMs + ManifestEveryMs;
            ReadManifests();
        }
        HandOver();
        DrawBar(display, scale, nowMs);
        foreach (Hosted h in _windows.ToList())
            if (Listed(h) && _open.Contains(h.Key) && !_asFace.Contains(h.Key))
                DrawWindow(h, display, scale, nowMs);
        _places.SaveIfDue(nowMs);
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
        var servers = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (PluginHost.Plugin p in _plugins.LivePlugins())
        {
            string? json = _plugins.SectionsJson(p);
            if (json == null) continue;
            SectionManifest manifest = SectionManifestParser.Parse(p.Name, json, out _);
            foreach (SectionWindowDecl decl in manifest.Windows) found.Add(new Hosted(p, decl));
            foreach (SectionServerDecl s in manifest.Servers)
            {
                if (!servers.TryGetValue(s.Id, out List<string>? worlds)) servers[s.Id] = worlds = new List<string>();
                worlds.AddRange(s.WorldNames);
            }
        }
        _windows = found;
        _servers = servers;
        foreach (Hosted h in found)
        {
            // RynthAi's dashboard, which takes the place of an engine panel with a bar button, is open to begin
            // with; once the player closes it, it stays closed. Every other window waits to be opened: the rule
            // used to open any take-over window with a bar button, so RynthVision's Vision window popped open at
            // every login (rynth-host starts with each client; a player's report, 2026-12-23).
            if (_seen.Add(h.Key) && h.Decl.TakeOver && h.Decl.Bar && Listed(h)
                && h.Decl.Title.Equals(RynthCore.Engine.ImGuiBackend.Panels.RynthAiFace.Title, StringComparison.OrdinalIgnoreCase))
                _open.Add(h.Key);
        }
    }

    /// <summary>
    /// The "Rynth" bar in the game bar's look (HostUi.HostBar): the engine panels rynth-host has a face for
    /// (HostBar.EnginePanels: Lua while RynthLua runs for this client, Inventory, Skills, Item Tool), then
    /// one button per window the plugins put on the engine's bar, then the plugins' script windows
    /// (RynthSort, Oracle, ...), each lit while open.
    /// </summary>
    private void DrawBar(Vector2 display, float scale, long nowMs)
    {
        var buttons = new List<RynthCore.HostUi.HostBar.Button>();
        List<Hosted> bar = _windows.Where(h => Listed(h) && h.Decl.Bar).ToList();
        bool rynthAi = Runs("RynthAi"), rynthLua = Runs("RynthLua"), rynthTracker = Runs("RynthTracker"), rynthNav = Runs("RynthNav");
        bool TakenByPlugin(string title) => _windows.Any(h => Listed(h) && h.Decl.Title.Equals(title, StringComparison.OrdinalIgnoreCase));
        foreach (string title in RynthCore.HostUi.HostBar.EnginePanels(rynthAi, rynthLua,
                     RynthCore.Engine.ImGuiBackend.Panels.SkillsRouting.ShowSkillsBarIcon, TakenByPlugin, rynthTracker, rynthNav))
            buttons.Add(new("e:" + title, title, "", RynthCore.HostUi.HostDashboard.FaceOpen(title)));
        foreach (Hosted h in bar)
        {
            bool face = _asFace.Contains(h.Key);
            bool on = face ? RynthCore.HostUi.HostDashboard.FaceOpen(h.Decl.Title) : _open.Contains(h.Key);
            buttons.Add(new("w:" + h.Key, h.Decl.Title, h.Decl.Icon, on));
        }
        // The windows plugins build as display lists (RynthSort, RynthLua, Oracle, ...): the engine bar gives the
        // BarButton ones their own button and lists the others in its Scripts menu; here each has a button.
        foreach ((string key, string title, bool on) in RynthCore.HostUi.HostScripts.BarWindows())
            buttons.Add(new("s:" + key, title, "", on));

        bool mouseDown = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        if (_bringBar) _barPlace.Bring(RynthCore.HostUi.HostBar.Start * Math.Max(0.5f, scale));
        _bringBar = false;
        string? clicked = RynthCore.HostUi.HostBar.Draw(buttons, scale, ref _barFolded, _barPlace.Next(display, mouseDown, nowMs),
            (pos, size) => _barPlace.Drawn(pos, size, mouseDown, nowMs));
        if (clicked == null) return;
        string id = clicked[2..];
        switch (clicked[0])
        {
            case 'e':
                RynthCore.HostUi.HostDashboard.SetFaceOpen(id, !RynthCore.HostUi.HostDashboard.FaceOpen(id));
                break;
            case 'w':
                Hosted? w = bar.FirstOrDefault(h => h.Key == id);
                if (w == null) break;
                if (_asFace.Contains(w.Key))
                    RynthCore.HostUi.HostDashboard.SetFaceOpen(w.Decl.Title, !RynthCore.HostUi.HostDashboard.FaceOpen(w.Decl.Title));
                else if (!_open.Remove(w.Key)) _open.Add(w.Key);
                break;
            case 's':
                RynthCore.HostUi.HostScripts.Toggle(id);
                break;
        }
    }

    /// <summary>The plugin <paramref name="name"/> runs for this client (by its file, RynthCore.Plugin.NAME.dll).</summary>
    private bool Runs(string name) => _plugins.LivePlugins().Any(p =>
        Path.GetFileNameWithoutExtension(p.Path).Equals("RynthCore.Plugin." + name, StringComparison.OrdinalIgnoreCase));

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
        RynthCore.HostUi.HostSnap? snap = RynthCore.HostUi.HostSnap.Current;
        bool mouseDown = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        if (_places.Put(h.Key, size, mouseDown, nowMs, out Vector2 at))
            ImGui.SetNextWindowPos(at, ImGuiCond.Always);
        else if (snap != null && st.LastSize.X > 0   // snapped to another window: where that one is now
            && snap.TryFollow(d.Title, st.LastSize, out Vector2 follow)
            && Vector2.DistanceSquared(follow, st.LastPos) > 0.25f)
            ImGui.SetNextWindowPos(follow, ImGuiCond.Always);
        else
            ImGui.SetNextWindowPos(FirstPlace(d, size, display, st.Order), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(size, fit && !ImGui.IsMouseDown(ImGuiMouseButton.Left) ? ImGuiCond.Always : ImGuiCond.FirstUseEver);
        if (!d.FitHeight)
            ImGui.SetNextWindowSizeConstraints(new Vector2(d.MinWidth * k, d.MinHeight * k), new Vector2(float.MaxValue));

        // NoMove: a title bar drag is this host's (TitleDrag), so the window snaps; a frameless window drags itself
        // (PanelDragWithLastItem, which snaps too).
        ImGuiWindowFlags flags = ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove;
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
            _places.Note(h.Key, ImGui.GetWindowPos(), ImGui.GetWindowSize(), mouseDown, nowMs);
            if (visible && !d.Frameless) TitleTextSize(d.Title, scale);
            if (visible && !d.Frameless) TitleDrag(d.Title, st, display, snap);
            if (visible) Body(h, st, nowMs);
        }
        finally
        {
            st.LastPos = ImGui.GetWindowPos();
            st.LastSize = ImGui.GetWindowSize();
            snap?.Report(d.Title, st.LastPos, st.LastSize, target: !d.Frameless || d.TakeOver);
            ImGui.End();
        }
        if (!open) _open.Remove(h.Key);
    }

    /// <summary>
    /// The engine's text size button in the window's title bar, left of the close button: the same popup and per-window
    /// setting as RynthHost's panels (ImGuiPanelHost.TextSizeRows), which the plugin's fonts follow (HostDashboard.Panel).
    /// </summary>
    private static void TitleTextSize(string title, float scale)
    {
        Vector2 wp = ImGui.GetWindowPos();
        float w = ImGui.GetWindowWidth(), bar = ImGui.GetFrameHeight();
        float btn = bar - 2f;
        Vector2 at = new(wp.X + w - 2f * bar - 4f, wp.Y + 1f);
        Vector2 cursor = ImGui.GetCursorScreenPos();
        ImGui.PushClipRect(wp, wp + new Vector2(w, bar), false);
        ImGui.SetCursorScreenPos(at);
        int step = RynthCore.Engine.UI.PanelTextScale.Get(title);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Vector2.Zero);
        ImGui.PushStyleColor(ImGuiCol.Button, 0u);
        bool clicked = ImGui.Button("##rw_textsize", new Vector2(btn, btn));
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
        RynthCore.Engine.ImGuiBackend.PhosphorIcons.DrawCentered(ImGui.GetWindowDrawList(),
            RynthCore.Engine.ImGuiBackend.ImGuiFonts.Get(RynthCore.Engine.ImGuiBackend.UiFont.Ui14),
            RynthCore.Engine.ImGuiBackend.PhosphorIcons.TextAa, at, new Vector2(btn, btn),
            step != 0 ? RynthCore.Engine.ImGuiBackend.RynthTheme.DragLabel : ImGui.GetColorU32(ImGuiCol.Text));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Text size: " + RynthCore.Engine.UI.PanelTextScale.Describe(step).Replace("%", "%%"));
        ImGui.PopClipRect();
        ImGui.SetCursorScreenPos(cursor);
        if (clicked) ImGui.OpenPopup("##rw_textsize_pop");
        ImGui.SetNextWindowPos(at + new Vector2(btn, btn + 2f), ImGuiCond.Appearing, new Vector2(1, 0));
        if (ImGui.BeginPopup("##rw_textsize_pop"))
        {
            try { RynthCore.Engine.ImGuiBackend.ImGuiPanelHost.TextSizeRows(title, Math.Max(0.5f, scale)); }
            finally { ImGui.EndPopup(); }
        }
    }

    /// <summary>
    /// Dragging the window by its title bar (left of the text size and close buttons), through the client's snapper
    /// (HostSnap): it jumps to the edges near it and, dropped against a window, moves with it.
    /// </summary>
    private static void TitleDrag(string title, Shown st, Vector2 display, RynthCore.HostUi.HostSnap? snap)
    {
        Vector2 wp = ImGui.GetWindowPos(), ws = ImGui.GetWindowSize();
        float bar = ImGui.GetFrameHeight();
        bool overTitle = ImGui.IsMouseHoveringRect(wp, wp + new Vector2(Math.Max(1f, ws.X - 2f * bar - 6f), bar), false)
            && ImGui.IsWindowHovered(ImGuiHoveredFlags.None);
        if (overTitle && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) st.TitleHeld = true;
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) st.TitleHeld = false;
        if (!st.TitleHeld) return;
        Vector2 delta = ImGui.GetIO().MouseDelta;
        if (delta == Vector2.Zero) return;
        Vector2 next = snap != null ? snap.Drag(title, wp, ws, delta, display) : wp + delta;
        ImGui.SetWindowPos(next);
    }

    private void Body(Hosted h, Shown st, long nowMs)
    {
        Vector2 start = ImGui.GetCursorScreenPos();
        Vector2 avail = ImGui.GetContentRegionAvail();
        int result = PluginHost.EmbedFailed;
        if (st.FailedAtMs < 0 || nowMs - st.FailedAtMs >= RetryMs)
        {
            ImGui.PushID(h.Decl.Surface);
            float wantHeight, wantWidth, k;
            // The window is "the panel being drawn": its text size picks the fonts, and the Settings
            // drawers and window drags need one (RynthCore.HostUi).
            using (RynthCore.HostUi.HostDashboard.Panel(h.Decl.Title))
            {
                k = RynthCore.Engine.UI.PanelTextScale.Factor(RynthCore.Engine.ImGuiBackend.ImGuiFonts.CurrentStep);
                result = _plugins.RenderEmbed(h.Plugin, h.Decl.Surface, avail.X, avail.Y, out wantWidth, out wantHeight);
            }
            ImGui.PopID();
            if (result == PluginHost.EmbedFailed) st.FailedAtMs = nowMs;
            else if (result == PluginHost.EmbedDrawn)
            {
                st.FailedAtMs = -1;
                st.Width = ImGui.GetWindowWidth();
                if (h.Decl.FitHeight && wantHeight > 0f && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    // The width, as the engine fits it (ImGui/Panels/PluginWindowFace.Fit): a plugin that sizes its own
                    // width reports one other than it was given, and the window takes it; for the others a text size
                    // change scales the width with the fonts. Without this a bigger dashboard grew only taller and
                    // its right-hand buttons were cut off.
                    float frame = st.Width - avail.X;
                    if (wantWidth > 0f && MathF.Abs(wantWidth - avail.X) > 1f)
                        st.Width = MathF.Ceiling(wantWidth + frame);
                    else if (st.FitK > 0f && MathF.Abs(k - st.FitK) > 0.001f)
                    {
                        float width = MathF.Max(st.Width * (k / st.FitK), h.Decl.MinWidth * k);
                        float screen = ImGui.GetIO().DisplaySize.X;
                        st.Width = MathF.Ceiling(screen > 1f ? MathF.Min(width, screen) : width);
                    }
                    st.FitK = k;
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
