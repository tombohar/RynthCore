// ============================================================================
//  RynthCore.HostUi - Shims/PanelHost.cs
//  The engine's panel host (ImGui/ImGuiPanelHost.cs), reduced to what rynth-host
//  draws: registered faces in windows of their own, framed the way the engine
//  frames them (DrawPanel: the spec's background, border and rounding, a chromeless
//  face's drag surface and its corner grip, the body child with the engine's
//  padding, the panel's text size step). There is no Avalonia, no pop-out, no
//  saved layout here, and no AC UI to sit under.
//
//  Panels the dashboard opens that rynth-host doesn't have yet (Settings, Damage,
//  Items, the maps ...) are registered as placeholders, so the launchers light up
//  and toggle as in the game, and the window says the panel isn't here yet.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI;

namespace RynthCore.Engine.ImGuiBackend
{
    internal enum PanelCorner { None, TopLeft, TopRight, BottomLeft, BottomRight, Top, Bottom }

    internal enum PanelChrome
    {
        /// <summary>DRAG + title + pop-out + close header, resize grip.</summary>
        Standard,
        /// <summary>No header or grip: the panel draws its own drag surface (RynthAi, Radar).</summary>
        None,
    }

    /// <summary>The engine's PanelSpec (same fields and defaults), so the faces' Register calls compile unchanged.</summary>
    internal sealed record PanelSpec(
        Vector2 DefaultSize,
        Vector2 MinSize,
        PanelChrome Chrome = PanelChrome.Standard,
        uint? Background = null,
        uint? BorderColor = null,
        float Rounding = RynthTheme.PanelRounding,
        PanelFace CodeDefault = PanelFace.ImGui,
        bool EdgeToEdge = false,
        bool GoldGrip = false,
        bool NoPopOut = false,
        bool GripInBody = false,
        ImGuiWindowFlags BodyFlags = ImGuiWindowFlags.None,
        Vector2? DefaultPos = null,
        bool OpenCentered = false,
        bool NoResize = false,
        bool GripOnHover = false,
        PanelCorner OpenCorner = PanelCorner.None,
        bool DrawScale = false,
        bool UnderUi = false,
        Vector2? FormerDefaultSize = null);

    /// <summary>The engine's IImGuiPanel (same members and defaults).</summary>
    internal interface IImGuiPanel
    {
        void OnShown() { }
        void OnHidden() { }
        void Draw();
        Vector2? MinSize => null;
        bool ClickThrough => false;
        bool ClickThroughWantsWheel => false;
        bool Bare => false;
        bool HideTop() => false;
        bool TopFollowsCtrl => false;
        int PopOutIdleHz => 10;
        bool ShowsChatTyping => false;
        bool HiddenWhileDocked => false;
    }

    internal static class ImGuiPanelHost
    {
        private const int MaxFailures = 5;
        private const float Cascade = 24f;

        private sealed class Entry
        {
            public required string Title;
            public required PanelSpec Spec;
            public required Func<IImGuiPanel> Factory;
            public required string WindowId;
            public string? DisplayTitle;   // the header text when it isn't the title (SetDisplayTitle)
            public bool Dynamic;           // a script window (RegisterDynamic), removed with Unregister
            public IImGuiPanel? Instance;
            public bool Open, Placed, NeedsPlacement, BodyScrolls, FrontNext;
            public Vector2 Pos, Size;
            public Vector2? RequestedSize, RequestedPos;
            public float LastGripRoom;
            public int Failures;
            public string? Error;
        }

        private static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Entry> Order = new();
        private static Vector2 _pendingDragDelta;
        private static string? _resizeTitle;
        private static Vector2 _resizeStartSize, _resizeStartMouse;
        private static int _opened;

        /// <summary>Client pixels per logical unit: the client's UI scale (HostDashboard sets it each frame).</summary>
        internal static float Scale = 1f;

        internal static float PlacementScale() => Scale > 0f ? Scale : 1f;

        /// <summary>Room a GripInBody face keeps free for the grip: no such faces here.</summary>
        public static float BodyGripReserve => 0f;

        public static string PopOutGlyph => PhosphorIcons.ArrowSquareOut;
        public static string PopOutTooltip => "Pop out (not in RynthHost: the panels live in the game window)";

        /// <summary>The panel whose face is drawing right now (also a plugin window rynth-host draws: HostDashboard.Panel).</summary>
        internal static string? DrawingTitle { get; set; }

        public static bool IsPopped(string title) => false;
        public static void PopOut(string title) { }
        public static void Redock(string title) { }

        internal static bool DrawingEmbedded => false;

        public static void Register(string title, PanelSpec spec, Func<IImGuiPanel> factory)
        {
            if (Entries.ContainsKey(title)) return;
            var e = new Entry { Title = title, Spec = spec, Factory = factory, WindowId = "##panel_" + title };
            Entries[title] = e;
            Order.Add(e);
        }

        /// <summary>The header text of a panel whose title (its key) isn't what the player knows it by.</summary>
        public static void SetDisplayTitle(string key, string displayTitle)
        {
            if (Entries.TryGetValue(key, out Entry? e)) e.DisplayTitle = displayTitle;
        }

        /// <summary>
        /// A face registered at run time: a plugin's script window (UI/ScriptWindows). <paramref name="key"/> is the
        /// panel key, <paramref name="displayTitle"/> what the header shows. Never replaces a fixed panel.
        /// </summary>
        public static void RegisterDynamic(string key, string displayTitle, PanelSpec spec, Func<IImGuiPanel> factory)
        {
            if (Entries.TryGetValue(key, out Entry? e))
            {
                if (!e.Dynamic) return;
                e.DisplayTitle = displayTitle;
                e.Spec = spec;
                e.Factory = factory;
                return;
            }
            e = new Entry { Title = key, Spec = spec, Factory = factory, WindowId = key + "##rc_panel", DisplayTitle = displayTitle, Dynamic = true };
            Entries[key] = e;
            Order.Add(e);
        }

        /// <summary>Removes a face added with <see cref="RegisterDynamic"/> (it closes first).</summary>
        public static void Unregister(string key)
        {
            if (!Entries.TryGetValue(key, out Entry? e) || !e.Dynamic) return;
            Close(key);
            Entries.Remove(key);
            Order.Remove(e);
        }

        /// <summary>Opening and closing take effect at once here, so nothing is ever between the two.</summary>
        public static bool IsTransitioning(string title) => false;

        public static bool HasFace(string title) => Entries.ContainsKey(title);

        public static bool IsOpen(string title) => Entries.TryGetValue(title, out Entry? e) && e.Open;

        /// <summary>Raises an open panel above the others next frame (the engine's BringToFront).</summary>
        public static void BringToFront(string title)
        {
            if (Entries.TryGetValue(title, out Entry? e) && e.Open) e.FrontNext = true;
        }

        /// <summary>The panel is being resized by its grip this frame.</summary>
        public static bool IsResizing(string title) => _resizeTitle != null && string.Equals(_resizeTitle, title, StringComparison.OrdinalIgnoreCase);

        public static void Open(string title)
        {
            if (!Entries.TryGetValue(title, out Entry? e) || e.Open) return;
            e.Open = true;
            // Back where it was, at its size: the ImGui context may be another client's since it closed.
            if (e.Placed) e.NeedsPlacement = true;
            e.Failures = 0;
            e.Error = null;
            try
            {
                e.Instance ??= e.Factory();
                e.Instance.OnShown();
            }
            catch (Exception ex)
            {
                e.Error = $"{title} could not open: {ex.Message}";
                RynthLog.UI($"ImGuiPanelHost: {title} open threw {ex.GetType().Name}: {ex.Message}");
            }
        }

        public static void Close(string title)
        {
            if (!Entries.TryGetValue(title, out Entry? e) || !e.Open) return;
            e.Open = false;
            try { e.Instance?.OnHidden(); }
            catch (Exception ex) { RynthLog.UI($"ImGuiPanelHost: {title}.OnHidden threw {ex.GetType().Name}: {ex.Message}"); }
            e.Instance = null;
        }

        public static void Toggle(string title)
        {
            if (IsOpen(title)) Close(title); else Open(title);
        }

        /// <summary>No pop-outs here: the panels are drawn in the client's window.</summary>
        public static void TogglePopOut(string title) { }

        public static void DragWindowWithLastItem()
        {
            if (!ImGui.IsItemActive() || !ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f)) return;
            _pendingDragDelta += ImGui.GetIO().MouseDelta;
        }

        public static void RequestSize(string title, Vector2 logicalSize)
        {
            if (Entries.TryGetValue(title, out Entry? e)) e.RequestedSize = logicalSize;
        }

        public static void RequestPos(string title, Vector2 logicalPos)
        {
            if (Entries.TryGetValue(title, out Entry? e)) e.RequestedPos = logicalPos;
        }

        private const string TextSizePopupId = "##textsize_pop";

        /// <summary>The engine's text size popup rows (ImGuiPanelHost.TextSizeRows), unchanged.</summary>
        public static void TextSizeRows(string title, float s, string heading = "Text size")
        {
            int step = PanelTextScale.Get(title);
            int max = PanelTextScale.SizeNames.Length - 1;
            int all = PanelTextScale.GetAll();
            float btn = 20f * s;

            ImGui.TextUnformatted(heading);
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Vector2.Zero);
            ImGui.BeginDisabled(step <= 0);
            if (HeaderIconButton("##ts_smaller", PhosphorIcons.Minus, btn))
                PanelTextScale.SetForWindow(title, step - 1);
            ImGui.EndDisabled();
            ImGui.SetItemTooltip("Smaller");
            ImGui.SameLine(0, 4 * s);
            ImGui.BeginDisabled(step >= max);
            if (HeaderIconButton("##ts_bigger", PhosphorIcons.Plus, btn))
                PanelTextScale.SetForWindow(title, step + 1);
            ImGui.EndDisabled();
            ImGui.SetItemTooltip("Bigger");
            ImGui.PopStyleVar();
            ImGui.SameLine(0, 8 * s);
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(PanelTextScale.Describe(step));

            int pick = step;
            ImGui.SetNextItemWidth(btn * 2 + 4 * s + 8 * s + 110 * s);
            if (ImGui.SliderInt("##ts_step", ref pick, 0, max, "%d", ImGuiSliderFlags.AlwaysClamp) && pick != step)
                PanelTextScale.SetForWindow(title, pick);

            ImGui.BeginDisabled(step == all);
            if (ImGui.Button(PhosphorIcons.ArrowCounterClockwise + " Reset"))
                PanelTextScale.ResetWindow(title);
            ImGui.EndDisabled();
            SafeImGui.SetItemTooltip(all == 0 ? "Back to normal size" : "Back to the All Panels size (Settings > Interface)");
            ImGui.SameLine();
            if (ImGui.Button("Use for all windows"))
                PanelTextScale.UseForAll(step);
            ImGui.SetItemTooltip("Every in-game window at this size (Settings > Interface > All Panels)");
        }

        private static bool HeaderIconButton(string id, string icon, float size, uint? color = null)
        {
            Vector2 at = ImGui.GetCursorScreenPos();
            bool clicked = ImGui.Button(id, new Vector2(size, size));
            PhosphorIcons.DrawCentered(ImGui.GetWindowDrawList(), ImGuiFonts.Get(UiFont.Ui14), icon, at,
                new Vector2(size, size), color ?? ImGui.GetColorU32(ImGuiCol.Text));
            return clicked;
        }

        // ── a frame ────────────────────────────────────────────────────────

        /// <summary>Draws every open panel. Between NewFrame and Render.</summary>
        internal static void DrawAll()
        {
            float s = PlacementScale();
            Panels.OracleSkillsEmbed.Sweep(Environment.TickCount64);   // Oracle's Skills embed that stopped drawing
            foreach (Entry e in Order.ToArray())
                if (e.Open) DrawPanel(e, s);
        }

        private static void Place(Entry e, float s, Vector2 display)
        {
            e.Placed = true;
            e.Size = e.Spec.DefaultSize * s;
            Vector2 pos;
            if (e.Spec.DefaultPos is Vector2 at) pos = at * s;
            else if (e.Spec.OpenCentered) pos = (display - e.Size) * 0.5f;
            else
            {
                // A cascade from the top left, below where a client keeps its own bars.
                float k = Cascade * (_opened++ % 8);
                pos = new Vector2(60f + k, 120f + k) * s;
            }
            e.Pos = Fit(pos, e.Size, display);
            e.NeedsPlacement = true;
        }

        private static Vector2 Fit(Vector2 pos, Vector2 size, Vector2 display)
        {
            if (display.X < 1 || display.Y < 1) return pos;
            float x = Math.Clamp(pos.X, 0, Math.Max(0, display.X - Math.Min(size.X, display.X)));
            float y = Math.Clamp(pos.Y, 0, Math.Max(0, display.Y - Math.Min(size.Y, display.Y)));
            return new Vector2(x, y);
        }

        private static void DrawPanel(Entry entry, float uiScale)
        {
            PanelSpec spec = entry.Spec;
            Vector2 display = ImGui.GetIO().DisplaySize;
            if (!entry.Placed) Place(entry, uiScale, display);
            // A bare face (IImGuiPanel.Bare, Sense's compact looks): no frame of any kind, only what it paints. It is
            // moved and sized while framed, as in the engine.
            bool bare = false;
            try { bare = entry.Error == null && (entry.Instance?.Bare ?? false); } catch { }
            bool standard = spec.Chrome == PanelChrome.Standard && !bare;

            Vector2 minSize = (entry.Instance?.MinSize ?? spec.MinSize) * uiScale;
            if (entry.RequestedSize is Vector2 reqSize)
            {
                entry.Size = Vector2.Max(reqSize * uiScale, minSize);
                entry.RequestedSize = null;
                entry.NeedsPlacement = true;
            }
            if (entry.RequestedPos is Vector2 reqPos)
            {
                entry.Pos = reqPos * uiScale;
                entry.RequestedPos = null;
                entry.NeedsPlacement = true;
            }
            // Snapped to another window: where that one is now (RynthCore.HostUi.HostSnap).
            if (RynthCore.HostUi.HostSnap.Current is { } snap && snap.TryFollow(entry.Title, entry.Size, out Vector2 follow)
                && Vector2.DistanceSquared(follow, entry.Pos) > 0.25f)
            {
                entry.Pos = follow;
                entry.NeedsPlacement = true;
            }
            Vector2 fitted = Fit(entry.Pos, entry.Size, display);
            if (fitted != entry.Pos) { entry.Pos = fitted; entry.NeedsPlacement = true; }
            if (entry.NeedsPlacement)
            {
                ImGui.SetNextWindowPos(entry.Pos, ImGuiCond.Always);
                ImGui.SetNextWindowSize(entry.Size, ImGuiCond.Always);
                entry.NeedsPlacement = false;
            }
            ImGui.SetNextWindowSizeConstraints(minSize, new Vector2(float.MaxValue, float.MaxValue));

            uint background = bare ? 0u : spec.Background ?? RynthTheme.PanelGlass;
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, spec.Rounding);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, spec.Chrome == PanelChrome.None || bare ? 0f : 1f);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, background);
            ImGui.PushStyleColor(ImGuiCol.Border, spec.BorderColor ?? RynthTheme.PanelBorder);

            ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse
                | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse
                | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoMove;
            bool clickThrough = false;
            try { clickThrough = entry.Instance?.ClickThrough ?? false; } catch { }
            if (clickThrough) flags |= ImGuiWindowFlags.NoInputs;

            bool childOpen = false;
            if (entry.FrontNext) { ImGui.SetNextWindowFocus(); entry.FrontNext = false; }
            ImGui.Begin(entry.WindowId, flags);
            try
            {
                ImGui.PopStyleVar(3);
                float header = standard ? RynthTheme.HeaderHeight * uiScale : 0f;
                if (standard && DrawHeader(entry, uiScale)) return;

                ImGui.SetCursorPos(new Vector2(0, header));
                ImGuiFonts.CurrentStep = ImGuiFonts.BakedStepNear(PanelTextScale.Get(entry.Title));

                bool manualGrip = !clickThrough && !spec.NoResize && !bare;
                Vector2 outerPos = ImGui.GetWindowPos(), outerSize = ImGui.GetWindowSize();
                float gSize = GripSize(entry, uiScale);
                Vector2 gMin = GripMin(entry, uiScale, outerPos + outerSize);
                bool resizing = false, gHot = false;
                if (manualGrip)
                {
                    Vector2 mouse = ImGui.GetMousePos();
                    bool over = ImGui.IsMouseHoveringRect(gMin, gMin + new Vector2(gSize, gSize), false)
                        && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
                    if (over && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && _resizeTitle == null)
                    {
                        _resizeTitle = entry.Title;
                        _resizeStartSize = outerSize;
                        _resizeStartMouse = mouse;
                    }
                    resizing = _resizeTitle == entry.Title;
                    if (resizing && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
                    {
                        _resizeTitle = null;
                        resizing = false;
                    }
                    if (resizing)
                    {
                        Vector2 maxSize = display.X > 1 ? display - outerPos : new Vector2(float.MaxValue, float.MaxValue);
                        Vector2 next = Vector2.Clamp(_resizeStartSize + (mouse - _resizeStartMouse), minSize, Vector2.Max(minSize, maxSize));
                        if (next != outerSize) ImGui.SetWindowSize(next);
                    }
                    gHot = over || resizing;
                    if (gHot) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNWSE);
                }

                float gripRoom = resizing ? entry.LastGripRoom
                    : (entry.BodyScrolls && manualGrip ? (gSize + (spec.GoldGrip ? 4f : 1f) * uiScale) : 0f);
                entry.LastGripRoom = gripRoom;
                Vector2 bodySize = ImGui.GetWindowSize() - new Vector2(0, header + gripRoom);
                if (bodySize.Y < 1) bodySize.Y = 1;
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, spec.EdgeToEdge ? Vector2.Zero : new Vector2(6, 4) * uiScale);
                ImGuiWindowFlags bodyFlags = ImGuiWindowFlags.NoBackground;
                if (spec.EdgeToEdge) bodyFlags |= ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
                bodyFlags |= spec.BodyFlags;
                if (clickThrough) bodyFlags |= ImGuiWindowFlags.NoInputs;
                childOpen = ImGui.BeginChild("##body", bodySize, ImGuiChildFlags.AlwaysUseWindowPadding, bodyFlags);
                ImGui.PopStyleVar();

                if (childOpen)
                {
                    if (entry.Error != null)
                    {
                        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.4f, 0.3f, 1f));
                        ImGui.PushTextWrapPos(0f);
                        ImGui.TextUnformatted(entry.Error);
                        ImGui.PopTextWrapPos();
                        ImGui.PopStyleColor();
                    }
                    else if (entry.Instance != null)
                    {
                        DrawBody(entry);
                    }
                    if (manualGrip && gripRoom == 0f && (!spec.GripOnHover || gHot || NearGrip(gMin, gSize)))
                        GripPaint(entry, uiScale, gMin, gHot, ImGui.GetWindowDrawList());
                    entry.BodyScrolls = ImGui.GetScrollMaxY() > 0f;
                }
                ImGui.EndChild();
                childOpen = false;

                if (manualGrip && gripRoom > 0f)
                    GripPaint(entry, uiScale, gMin, gHot, ImGui.GetWindowDrawList());
                if (resizing) _pendingDragDelta = Vector2.Zero;

                StepSizeWithWheel(entry);

                if (_pendingDragDelta != Vector2.Zero)
                {
                    Vector2 next = RynthCore.HostUi.HostSnap.Current is { } dragSnap
                        ? dragSnap.Drag(entry.Title, ImGui.GetWindowPos(), ImGui.GetWindowSize(), _pendingDragDelta, display)
                        : Fit(ImGui.GetWindowPos() + _pendingDragDelta, ImGui.GetWindowSize(), display);
                    ImGui.SetWindowPos(next);
                    _pendingDragDelta = Vector2.Zero;
                }
            }
            finally
            {
                ImGuiFonts.CurrentStep = 0;
                if (childOpen) ImGui.EndChild();
                entry.Pos = ImGui.GetWindowPos();
                entry.Size = ImGui.GetWindowSize();
                RynthCore.HostUi.HostSnap.Current?.Report(entry.Title, entry.Pos, entry.Size, target: !clickThrough && !bare);
                ImGui.End();
                ImGui.PopStyleColor(2);
            }
        }

        /// <summary>A framed panel's header: its title as a drag surface, and close. True when it closed.</summary>
        private static bool DrawHeader(Entry entry, float s)
        {
            float h = RynthTheme.HeaderHeight * s;
            Vector2 origin = ImGui.GetCursorScreenPos();
            float w = ImGui.GetWindowWidth();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(origin, origin + new Vector2(w, h), RynthTheme.PanelHeader, entry.Spec.Rounding, ImDrawFlags.RoundCornersTop);
            ImGui.PushFont(ImGuiFonts.Get(UiFont.UiBold11));
            string shown = entry.DisplayTitle ?? entry.Title;
            Vector2 text = ImGui.CalcTextSize(shown);
            dl.AddText(origin + new Vector2(8 * s, (h - text.Y) * 0.5f), RynthTheme.Text, shown);
            ImGui.PopFont();

            float btn = 20f * s;
            ImGui.SetCursorScreenPos(origin);
            ImGui.InvisibleButton("##drag", new Vector2(Math.Max(1, w - 2 * btn - 8 * s), h));
            DragWindowWithLastItem();
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Vector2.Zero);
            // Text size (the engine's header button, ImGuiPanelHost.DrawHeader): the same popup and per-window setting.
            Vector2 tsAt = origin + new Vector2(w - 2 * btn - 6 * s, (h - btn) * 0.5f);
            ImGui.SetCursorScreenPos(tsAt);
            int step = PanelTextScale.Get(entry.Title);
            if (HeaderIconButton("##textsize", PhosphorIcons.TextAa, btn, step != 0 ? RynthTheme.DragLabel : (uint?)null))
                ImGui.OpenPopup(TextSizePopupId);
            if (ImGui.BeginItemTooltip())
            {
                ImGui.TextUnformatted("Text size: " + PanelTextScale.Describe(step));
                ImGui.TextDisabled("Click to change. Ctrl+wheel over the window steps it.");
                ImGui.EndTooltip();
            }
            ImGui.SetCursorScreenPos(origin + new Vector2(w - btn - 4 * s, (h - btn) * 0.5f));
            bool close = HeaderIconButton("##close", PhosphorIcons.X, btn);
            ImGui.PopStyleVar();
            ImGui.SetNextWindowPos(tsAt + new Vector2(btn, btn + 2 * s), ImGuiCond.Appearing, new Vector2(1, 0));
            if (ImGui.BeginPopup(TextSizePopupId))
            {
                try { TextSizeRows(entry.Title, s); }
                finally { ImGui.EndPopup(); }
            }
            if (close)
            {
                Close(entry.Title);
                return true;
            }
            return false;
        }

        private static void DrawBody(Entry entry)
        {
            DrawingTitle = entry.Title;
            try
            {
                entry.Instance!.Draw();
            }
            catch (Exception ex)
            {
                entry.Failures++;
                RynthLog.UI($"ImGuiPanelHost: {entry.Title}.Draw threw {ex.GetType().Name}: {ex.Message} ({entry.Failures}/{MaxFailures})");
                if (entry.Failures >= MaxFailures)
                    entry.Error = $"{entry.Title} stopped drawing after repeated errors: {ex.Message}";
            }
            finally
            {
                DrawingTitle = null;
            }
        }

        private static void StepSizeWithWheel(Entry entry)
        {
            ImGuiIOPtr io = ImGui.GetIO();
            if (!io.KeyCtrl || io.MouseWheel == 0f) return;
            if (!ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)) return;
            int dir = io.MouseWheel > 0f ? 1 : -1;
            io.MouseWheel = 0f;
            int step = Math.Clamp(PanelTextScale.Get(entry.Title) + dir, 0, PanelTextScale.SizeNames.Length - 1);
            PanelTextScale.SetForWindow(entry.Title, step);
        }

        private static float GripSize(Entry entry, float s) => (entry.Spec.GoldGrip ? 14f : 16f) * s;

        private static bool NearGrip(Vector2 gMin, float gSize) =>
            ImGui.IsMouseHoveringRect(gMin - new Vector2(gSize, gSize), gMin + new Vector2(2 * gSize, 2 * gSize), false);

        private static Vector2 GripMin(Entry entry, float s, Vector2 corner)
        {
            float size = GripSize(entry, s);
            float inset = (entry.Spec.GoldGrip ? 4f : 1f) * s;
            return corner - new Vector2(size + inset, size + inset);
        }

        private static void GripPaint(Entry entry, float s, Vector2 min, bool hot, ImDrawListPtr dl)
        {
            bool gold = entry.Spec.GoldGrip;
            float size = GripSize(entry, s);
            Vector2 max = min + new Vector2(size, size);
            uint accent = gold ? RynthTheme.RadarGold : RynthTheme.GripGlyph;
            uint fill = gold ? (hot ? RynthTheme.RadarGripHover : RynthTheme.RadarGripIdle) : (hot ? RynthTheme.GripHover : RynthTheme.GripIdle);
            dl.AddRectFilled(min, max, fill, gold ? 0f : 4f * s, ImDrawFlags.RoundCornersBottomRight);
            dl.AddLine(min, new Vector2(max.X, min.Y), accent);
            PhosphorIcons.DrawCentered(dl, ImGuiFonts.Get(UiFont.Ui11), PhosphorIcons.Resize, min, new Vector2(size, size), accent);
        }
    }

    /// <summary>No pop-outs in rynth-host: every frame is the client's.</summary>
    internal static class ImGuiPopOuts
    {
        public static bool InPopOutFrame => false;
        public static void Close(string title) { }
        public static void ReplaceFontAtlas(IntPtr oldAtlas, IntPtr newAtlas) { }
        public static void RequestGather(Action<string, bool> reply) => reply("No pop-outs in RynthHost: every window is in the game window.", true);
        /// <summary>The frame number script windows stamp their events with: the one ImGui context's.</summary>
        public static int FrameNumber => ImGui.GetCurrentContext() != IntPtr.Zero ? ImGui.GetFrameCount() : 0;
    }

    internal static class Win32Backend
    {
        public static void ReclaimUi() { }
    }

    internal static class EngineFrameController
    {
        internal static void StartEarlyFontBake() { }

        /// <summary>The UI scale the fonts are baked at: the client's (ImGuiPanelHost.Scale).</summary>
        internal static float FontScale => ImGuiPanelHost.PlacementScale();
    }
}

namespace RynthCore.Engine.UI
{
    internal enum PanelFace
    {
        Avalonia,
        ImGui,
        Both,
    }

    /// <summary>The engine's PanelRouter: every panel is an ImGui panel here.</summary>
    internal static class PanelRouter
    {
        private const string RetiredMonstersTitle = "Monsters", MonstersPanelTitle = "Damage";

        public static bool CanPopOut => false;

        public static void Toggle(string title) => ImGuiBackend.ImGuiPanelHost.Toggle(Canonical(title));

        public static string Canonical(string title) =>
            title.Equals(RetiredMonstersTitle, StringComparison.OrdinalIgnoreCase) ? MonstersPanelTitle : title;

        public static void ToggleMonsters() => Toggle(MonstersPanelTitle);

        public static PanelFace ResolveDockedFace(string title) => PanelFace.ImGui;
    }

    /// <summary>Server menu commands go to the plugins as chat commands.</summary>
    internal static class ServerMenus
    {
        public static bool PushToRynthAi { get; set; }

        /// <summary>Game servers' menu items: no server is detected here.</summary>
        public static bool DrawImGuiMenu(bool separatorFirst = false) => false;
        public static void Run(string command, bool showReply = false) => RynthCore.HostUi.HostBridge.RunCommand(command);
    }
}

