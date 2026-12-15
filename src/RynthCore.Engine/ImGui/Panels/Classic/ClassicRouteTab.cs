// ============================================================================
//  RynthCore.Engine - ImGui/Panels/Classic/ClassicRouteTab.cs
//  The Classic look's Route tab (2026-12-11 rebuild). The layout is the old
//  VTank-style one, as OpenAC MossTank lays it out: the waypoint list at the
//  left with the route's controls under it, a column of Add buttons at the
//  right. Only the layout was taken (MossTank's markup is GPL: nothing of it
//  was copied); every control is RynthAi's own nav (UiSources.Nav and the Nav
//  panel's NavCommands), in the Rynth colours:
//
//    left    the points (#, kind, where, distance), the one being walked to in
//            gold; a click selects, a double-click walks to it. Under it: the
//            route type, where Add puts a point (end, above or below the
//            selected one), next / previous / nearest point, Remove, Save.
//    right   the route file and the Nav panel; Add (a point here), Vendor,
//            Portal, NPC, Recall (+ which), Pause (+ seconds), Chat (+ the
//            text), Follow the selected player.
//    bottom  nav's status line (the last edit's note as its tooltip); Path,
//            Trail, Record.
//
//  MossTank's client-pathing choice and follow-around-corners are left out:
//  RynthAi has no such setting. Jumps, editing and the trail tools are on the
//  Nav panel. AC's render thread only.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.ImGuiBackend.Panels.Classic.ClassicKit;

namespace RynthCore.Engine.ImGuiBackend.Panels.Classic;

internal sealed class ClassicRouteTab : IClassicTab
{
    public string Name => "Route";

    private const float RowH = 17, ColW = 214, Gap = 8, BtnW = 84, BtnH = 17, Step = 20, BarH = 19, StatusH = 17;

    private int VisibleRows = 10;   // the rows that fit the window (ClassicKit.ListRows), set each frame
    private static readonly string[] AddWhere = { "At the end", "Above selected", "Below selected" };

    private int _selected = -1, _first, _addMode, _recall;
    private float _grab;
    private readonly byte[] _pause = new byte[8], _chat = new byte[128];
    private bool _pauseSet;

    public void Shown()
    {
        UiSources.Nav.Subscribe();
        UiSources.Nav.RequestRefresh();
        if (!_pauseSet) { _pauseSet = true; _pause[0] = (byte)'5'; }
    }

    public void Hidden() => UiSources.Nav.Unsubscribe();

    public float Draw(ClassicContext ctx, Vector2 o, float w)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        NavPayload? nav = UiSources.Nav.Current?.Value;
        List<NavPoint> points = nav?.Points ?? new List<NavPoint>();
        int typeIdx = NavCommands.RouteIndex(nav?.RouteType ?? 0);
        bool ready = nav != null;
        float colW = Px(ColW), leftW = w - colW - Px(Gap), rh = Px(RowH);
        float y = o.Y;

        // ── Left: the points ──
        string right = nav == null ? "waiting for RynthAi"
            : points.Count == 0 ? "no points"
            : $"{points.Count} points · at {nav.ActiveNavIndex + 1}";
        TextMid(dl, o.X + Px(3), y, Px(16), "Navigation Waypoints", Text);
        TextRight(dl, o.X + leftW, y, Px(16), right, Dim, 10);
        y += Px(16);

        float listW = leftW - Px(16);
        float cn = Px(24), ck = Px(58), cd = Px(50);
        float cw = Math.Max(Px(40), listW - cn - ck - cd - Px(8));
        {
            float hh = Px(14);
            TextMid(dl, o.X + Px(4), y, hh, "#", Dim, 10);
            TextMid(dl, o.X + Px(4) + cn, y, hh, "Kind", Dim, 10);
            TextMid(dl, o.X + Px(4) + cn + ck, y, hh, "Where", Dim, 10);
            TextRight(dl, o.X + listW - Px(4), y, hh, "Distance", Dim, 10);
            y += hh;
        }
        VisibleRows = ListRows(y, Px(6 + BarH + 4 + StatusH), rh);
        float listH = rh * VisibleRows;
        var listMin = new Vector2(o.X, y);
        dl.AddRectFilled(listMin, listMin + new Vector2(listW, listH), ListBg);
        _first = Wheel(listMin, listMin + new Vector2(leftW, listH), _first, points.Count, VisibleRows);
        bool havePos = TryPlayerCoords(out double myNs, out double myEw);
        for (int r = 0; r < VisibleRows; r++)
        {
            int i = _first + r;
            if (i >= points.Count) break;
            var p = new Vector2(o.X, y + r * rh);
            NavPoint pt = points[i];
            bool sel = i == _selected, cur = nav != null && i == nav.ActiveNavIndex;
            if (sel) RowSelected(dl, p, p + new Vector2(listW, rh));
            else if ((i & 1) == 1) dl.AddRectFilled(p, p + new Vector2(listW, rh), Bg(AltRow));
            ImGuiNET.ImGui.SetCursorScreenPos(p);
            ImGuiNET.ImGui.PushID(i);
            if (ImGuiNET.ImGui.InvisibleButton("##pt", new Vector2(listW, rh))) _selected = i;
            if (ImGuiNET.ImGui.IsItemHovered())
            {
                if (ImGuiNET.ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) NavCommands.Send(new NavCmd { Cmd = "setActive", Index = i });
                if (!sel) dl.AddRectFilled(p, p + new Vector2(listW, rh), Hover);
                SafeImGui.SetItemTooltip(NavCommands.PointText(pt, i + 1) + "\nDouble-click: walk to this point next.");
            }
            ImGuiNET.ImGui.PopID();
            uint col = cur ? Gold : Text;
            TextRight(dl, p.X + cn - Px(4), p.Y, rh, (i + 1).ToString(), cur ? Gold : Dim, 10);
            TextClip(dl, p.X + Px(4) + cn, p.Y, rh, p.X + cn + ck, pt.Type, col, 10);
            string where = pt.Desc.Length > 0 ? pt.Desc : pt.Text.Length > 0 ? pt.Text : $"{Fmt(pt.NS, 'N', 'S')}, {Fmt(pt.EW, 'E', 'W')}";
            TextClip(dl, p.X + Px(4) + cn + ck, p.Y, rh, p.X + cn + ck + cw, where, col, 10);
            if (havePos && HasPosition(pt))
            {
                double yd = Math.Sqrt((pt.NS - myNs) * (pt.NS - myNs) + (pt.EW - myEw) * (pt.EW - myEw)) * 240.0;
                TextRight(dl, p.X + listW - Px(4), p.Y, rh, cur && yd < 1 ? "here" : yd < 1000 ? $"{yd:0} yd" : $"{yd / 1000:0.0}k yd", col, 10);
            }
        }
        if (points.Count == 0)
            TextMid(dl, o.X + Px(6), y, rh, nav == null ? "Waiting for RynthAi…" : "No points. Load a route, or Add one here.", Dim, 10);
        _first = Scrollbar("##cr_sb", new Vector2(o.X + listW, y), listH, points.Count, VisibleRows, _first, ref _grab);
        if (_selected >= points.Count) _selected = points.Count - 1;
        y += listH + Px(6);

        // Under the list: type, where Add puts a point, next / previous / nearest, Remove, Save.
        {
            float g = Px(4), icon = Px(BarH), x = o.X;
            float remW = Px(54), saveW = Px(46);
            float ddRoom = leftW - 3 * icon - remW - saveW - 6 * g;
            float typeW = Math.Min(Px(90), MathF.Floor(ddRoom * 0.45f)), whereW = Math.Min(Px(120), ddRoom - typeW);
            var typePos = new Vector2(x, y);
            if (Dropdown("##cr_type", NavCommands.RouteTypes[typeIdx], typePos, typeW, false) && ready)
                ctx.Popup.Open(typePos + new Vector2(0, Px(19)), Math.Max(typeW, Px(90)), NavCommands.RouteTypes, typeIdx,
                    i => NavCommands.Send(new NavCmd { Cmd = "setRouteType", RouteType = NavCommands.RouteTypeFor(i) }));
            SafeImGui.SetItemTooltip(RouteTypeTip(typeIdx) + "\nClick to choose Once, Circular, Linear or Follow.");
            x += typeW + g;
            var wherePos = new Vector2(x, y);
            if (Dropdown("##cr_where", AddWhere[_addMode], wherePos, whereW, false))
                ctx.Popup.Open(wherePos + new Vector2(0, Px(19)), Math.Max(whereW, Px(110)), AddWhere, _addMode, i => _addMode = i);
            SafeImGui.SetItemTooltip("Where the Add buttons put the new point.");
            x += whereW + g;
            int active = nav?.ActiveNavIndex ?? 0;
            if (IconButton("##cr_next", PhosphorIcons.ArrowDown, new Vector2(x, y), icon, ready && active + 1 < points.Count))
                NavCommands.Send(new NavCmd { Cmd = "setActive", Index = active + 1 });
            SafeImGui.SetItemTooltip("Skip ahead: walk to the next point.");
            x += icon + g;
            if (IconButton("##cr_prev", PhosphorIcons.ArrowUp, new Vector2(x, y), icon, ready && active > 0))
                NavCommands.Send(new NavCmd { Cmd = "setActive", Index = active - 1 });
            SafeImGui.SetItemTooltip("Go back: walk to the point before.");
            x += icon + g;
            if (IconButton("##cr_near", PhosphorIcons.NavigationArrow, new Vector2(x, y), icon, ready && points.Count > 0))
                NavCommands.Send(new NavCmd { Cmd = "nearestActive" });
            SafeImGui.SetItemTooltip("Walk to the nearest point.");
            x += icon + g;
            bool canRemove = ready && _selected >= 0 && _selected < points.Count;
            if (Button("##cr_remove", "Remove", new Vector2(x, y), remW, ButtonColor.Red, canRemove, BarH))
                NavCommands.Send(new NavCmd { Cmd = "deletePoint", Index = _selected });
            if (ImGuiNET.ImGui.IsItemHovered())
                SafeImGui.SetItemTooltip(canRemove ? $"Remove point {_selected + 1}" : "Select a point to remove it");
            x += remW + g;
            bool canSave = ready && nav!.ActiveNavName.Length > 0;
            if (Button("##cr_save", "Save", new Vector2(x, y), saveW, ButtonColor.Blue, canSave, BarH))
                NavCommands.Send(new NavCmd { Cmd = "saveRoute" });
            SafeImGui.SetItemTooltip(canSave ? "Save the route to its file." : "A new route is saved under a name on the Nav panel (Save as).");
            y += Px(BarH + 4);
        }

        // Status, and the drawing switches at its right.
        if (nav != null)
        {
            float gw = Px(62), gx = o.X + leftW - 3 * gw;
            if (nav.NavStatusLine.Length > 0)
                TextClip(dl, o.X + Px(3), y, Px(StatusH), gx - Px(6), nav.NavStatusLine, nav.NavIsStuck ? Down : Dim, 10);
            if (nav.EditStatus.Length > 0 && ImGuiNET.ImGui.IsMouseHoveringRect(new Vector2(o.X, y), new Vector2(gx, y + Px(StatusH))))
                SafeImGui.SetTooltip(nav.EditStatus);
            if (Gem("##cr_path", "Path", new Vector2(gx, y), gw, nav.ShowRouteOverlay, StatusH))
                NavCommands.Send(new NavCmd { Cmd = "setRouteOverlay", On = !nav.ShowRouteOverlay });
            SafeImGui.SetItemTooltip(SettingsSchema.RouteOverlayTip);
            if (Gem("##cr_trail", "Trail", new Vector2(gx + gw, y), gw, nav.TrackBreadcrumbs, StatusH))
                NavCommands.Send(new NavCmd { Cmd = "setBreadcrumbs", On = !nav.TrackBreadcrumbs });
            SafeImGui.SetItemTooltip(SettingsSchema.BreadcrumbsTip);
            if (Gem("##cr_rec", "Record", new Vector2(gx + 2 * gw, y), gw, nav.IsRecording, StatusH))
                NavCommands.Send(new NavCmd { Cmd = "setRecording", On = !nav.IsRecording });
            SafeImGui.SetItemTooltip("Add a point as you walk.");
        }
        float bottom = y + Px(StatusH);

        // ── Right: the route file, the Add buttons ──
        float rx = o.X + leftW + Px(Gap), ry = o.Y;
        float bw = Px(BtnW), g2 = Px(6), sideX = rx + bw + g2, sideW = colW - bw - g2;
        {
            string[] files = Files(nav);
            string current = nav == null || nav.ActiveNavName.Length == 0 ? "None" : nav.ActiveNavName;
            float ddW = colW - Px(46) - Px(4);
            var ddPos = new Vector2(rx, ry);
            if (Dropdown("##cr_file", current, ddPos, ddW, false) && ready)
                ctx.Popup.Open(ddPos + new Vector2(0, Px(19)), ddW, files, Array.IndexOf(files, current),
                    i => NavCommands.Send(new NavCmd { Cmd = "loadNav", NavName = files[i] }));
            SafeImGui.SetItemTooltip("The route: click to load another");
            if (Plate("##cr_navpanel", "Nav", new Vector2(rx + colW - Px(46), ry + Px(1))))
                PanelRouter.Toggle("Nav");
            SafeImGui.SetItemTooltip("The Nav panel: Save as, jumps, editing points, the trail tools, patrol and hunt");
            ry += Px(Step + 2);
        }
        // VirindiTank navs RynthAi found outside its NavProfiles folder (2026-11-22): one line; the
        // Nav panel says where they are and has the button that copies them in.
        if (nav != null && nav.StrayNavCount > 0 && !string.IsNullOrEmpty(nav.StrayNavText))
        {
            float hh = Px(15);
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(rx, ry));
            if (ImGuiNET.ImGui.InvisibleButton("##cr_stray", new Vector2(colW, hh)))
                PanelRouter.Toggle("Nav");
            SafeImGui.SetItemTooltip(nav.StrayNavText + "\nClick for the Nav panel and its Copy button.");
            TextClip(dl, rx + Px(2), ry, hh, rx + colW, nav.StrayNavCount == 1 ? "1 VirindiTank nav to copy in" : $"{nav.StrayNavCount} VirindiTank navs to copy in", Amber, 10);
            ry += hh + Px(2);
        }

        if (Button("##cr_add", "Add", new Vector2(rx, ry), bw, ButtonColor.Blue, ready, BtnH)) Add(new NavCmd { Cmd = "addWaypoint" });
        SafeImGui.SetItemTooltip("Add a point where you stand (" + AddWhere[_addMode].ToLowerInvariant() + ").");
        if (Button("##cr_vendor", "Open Vendor", new Vector2(sideX, ry), Math.Min(bw, sideW), ButtonColor.Blue, ready, BtnH)) Add(new NavCmd { Cmd = "addVendor" });
        SafeImGui.SetItemTooltip("Add a step that opens the vendor selected in game.");
        ry += Px(Step);

        if (Button("##cr_portal", "Add Portal", new Vector2(rx, ry), bw, ButtonColor.Blue, ready, BtnH)) Add(new NavCmd { Cmd = "addPortal" });
        SafeImGui.SetItemTooltip("Add a step that uses the portal selected in game.");
        if (Button("##cr_npc", "Add NPC", new Vector2(sideX, ry), Math.Min(bw, sideW), ButtonColor.Blue, ready, BtnH)) Add(new NavCmd { Cmd = "addNpc" });
        SafeImGui.SetItemTooltip("Add a step that talks to the NPC selected in game.");
        ry += Px(Step);

        string[] recalls = NavCommands.RecallLabels;
        _recall = Math.Clamp(_recall, 0, recalls.Length - 1);
        if (Button("##cr_recall", "Add Recall", new Vector2(rx, ry), bw, ButtonColor.Blue, ready, BtnH))
            Add(new NavCmd { Cmd = "addRecall", SpellId = NavCommands.RecallIds[_recall] });
        SafeImGui.SetItemTooltip("Add a step that casts the recall chosen beside it.");
        {
            var rp = new Vector2(sideX, ry - Px(0.5f));
            if (Dropdown("##cr_recallpick", recalls[_recall], rp, sideW, false))
                ctx.Popup.Open(rp + new Vector2(0, Px(19)), Math.Max(sideW, Px(240)), recalls, _recall, i => _recall = i);
            SafeImGui.SetItemTooltip(recalls[_recall]);
        }
        ry += Px(Step);

        if (Button("##cr_pause", "Add Pause", new Vector2(rx, ry), bw, ButtonColor.Blue, ready, BtnH))
            Add(new NavCmd { Cmd = "addPause", Seconds = PauseSeconds() });
        SafeImGui.SetItemTooltip("Add a step that waits the seconds beside it.");
        {
            float boxW = Px(40);
            NumberBox("##cr_secs", _pause, new Vector2(sideX, ry), boxW, out _);
            SafeImGui.SetItemTooltip("Seconds the pause waits (0.5 to 600).");
            TextMid(dl, sideX + boxW + Px(5), ry, Px(17), "seconds", Text, 10);
        }
        ry += Px(Step);

        bool hasChat = _chat[0] != 0;
        if (Button("##cr_chat", "Add Chat", new Vector2(rx, ry), bw, ButtonColor.Blue, ready && hasChat, BtnH))
        {
            Add(new NavCmd { Cmd = "addChat", Text = ChatText() });
            Array.Clear(_chat);
        }
        SafeImGui.SetItemTooltip(hasChat ? "Add a step that says the text beside it in chat." : "Type the chat line beside it first.");
        TextField("##cr_chattext", _chat, new Vector2(sideX, ry), sideW, Px(17), "/command or text", out _);
        ry += Px(Step);

        {
            bool following = nav?.FollowOn == true;
            if (Button("##cr_follow", following ? "Stop Follow" : "Follow", new Vector2(rx, ry), bw, following ? ButtonColor.Red : ButtonColor.Blue, ready, BtnH))
                NavCommands.Send(following ? new NavCmd { Cmd = "followOff" } : new NavCmd { Cmd = "follow", Text = "target" });
            SafeImGui.SetItemTooltip(following ? "Stop following." : "Follow the player selected in game (the loaded route is left as it is).");
            string who = following
                ? (nav!.FollowName.Length > 0 ? nav.FollowName : "someone") + (nav.FollowDist >= 0 ? $" · {nav.FollowDist:0} yd" : "")
                : "the selected player";
            TextClip(dl, sideX + Px(2), ry, Px(BtnH), sideX + sideW, following ? "Following " + who : who, following ? Gold : Dim, 10);
            ry += Px(Step);
        }

        return Math.Max(bottom, ry) - o.Y;
    }

    /// <summary>A square button with a Phosphor glyph, s across; true when clicked.</summary>
    private static bool IconButton(string id, string glyph, Vector2 pos, float s, bool enabled)
    {
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(s, s)) && enabled;
        bool hot = enabled && ImGuiNET.ImGui.IsItemHovered();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        uint fill = hot ? FaceKit.Lighten(RynthTheme.Button) : RynthTheme.Button;
        if (!enabled) fill = FaceKit.Faded(fill);
        dl.AddRectFilled(pos, pos + new Vector2(s, s), fill, Px(3));
        dl.AddRect(pos, pos + new Vector2(s, s), hot ? Accent : RynthTheme.Border, Px(3));
        Icon(dl, glyph, pos, new Vector2(s, s), enabled ? (hot ? Accent : Text) : Faint);
        return clicked;
    }

    private double PauseSeconds()
    {
        if (!ClassicSettings.TryParse(_pause, out double v)) v = 5;
        return Math.Clamp(v, 0.5, 600);
    }

    private string ChatText()
    {
        int n = Array.IndexOf(_chat, (byte)0);
        return System.Text.Encoding.UTF8.GetString(_chat, 0, n < 0 ? _chat.Length : n).Trim();
    }

    private NavPayload? _filesFor;
    private string[] _files = Array.Empty<string>();

    /// <summary>The route files as an array, rebuilt only when a new payload arrives.</summary>
    private string[] Files(NavPayload? nav)
    {
        if (nav == null) return Array.Empty<string>();
        if (!ReferenceEquals(nav, _filesFor)) { _filesFor = nav; _files = nav.NavFiles.ToArray(); }
        return _files;
    }

    /// <summary>Sends an Add command placed where the drop-down says (the end, or above / below the selected point).</summary>
    private void Add(NavCmd cmd)
    {
        cmd.AddMode = _addMode;
        cmd.InsertAt = _addMode == 0 ? -1 : _selected;
        NavCommands.Send(cmd);
        UiSources.Nav.RequestRefresh();
    }

    private static string RouteTypeTip(int i) => i switch
    {
        1 => "Circular: walk the route round and round.",
        2 => "Linear: walk to the end, then back.",
        3 => "Follow: follow a player.",
        _ => "Once: walk the route one time.",
    };

    private static string Fmt(double v, char pos, char neg) => $"{Math.Abs(v):0.00}{(v >= 0 ? pos : neg)}";

    private static bool HasPosition(NavPoint pt) => pt.NS != 0 || pt.EW != 0;

    /// <summary>Your map coordinates, from the per-frame pose copy (RynthAi's NavCoordinateHelper formula).</summary>
    private static bool TryPlayerCoords(out double ns, out double ew)
    {
        ns = ew = 0;
        if (!PlayerPhysicsHooks.TryGetPlayerPoseSnapshot(out uint cell, out float x, out float y, out _, out _, out _, out _, out _)
            || (cell >> 16) == 0) return false;
        ew = (((cell >> 24) & 0xFF) * 8.0 + x / 24.0 - 1019.5) / 10.0;
        ns = (((cell >> 16) & 0xFF) * 8.0 + y / 24.0 - 1019.5) / 10.0;
        return double.IsFinite(ns) && double.IsFinite(ew);
    }
}
