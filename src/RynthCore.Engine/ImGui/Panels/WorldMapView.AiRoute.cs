// ============================================================================
//  RynthCore.Engine - ImGui/Panels/WorldMapView.AiRoute.cs
//  "Edit route" on the World Map: RynthAi's loaded nav route, drawn and planned
//  there. A purple line through the route's points, each a numbered ring, the
//  point RynthAi heads for next in yellow. Points with no map position (a Chat or
//  Pause step at 0, 0) are left out.
//
//  While it is on (the toolbar button; World Map only) the map stops following you:
//    - click empty map (no drag): a point after the selected one, else at the end of the route;
//    - click a point (no drag): select it, a second click lets go. The Nav panel shows and sets the same
//      selection (RynthAi keeps it); a step picked there is brought to the middle of the map;
//    - drag a point: move it (one move on release; Esc or right-click cancels);
//    - right-click a point: delete it ("Undo delete" on the map puts it back);
//    - drag empty map: pans as always; the wheel zooms.
//  Every edit is one of RynthAi's own nav commands (addPointAt, movePointTo,
//  deletePoint, undoDelete), as the Dungeon Map's Edit route: the route stays
//  RynthAi's and the map shows it on the next poll. Outdoors a point is 2D: a new
//  one takes the height of the route's nearest point (0 with none).
//  From RynthCore PR 6.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed partial class WorldMapView
{
    private static readonly uint AiRouteCol = RynthTheme.Argb(0xFFB57CFF), AiRouteHalo = RynthTheme.Argb(0xC0100818),
        AiActiveCol = RynthTheme.Argb(0xFFFFE14D), AiDragCol = RynthTheme.Argb(0xFFFFFFFF);
    private const float AiHitPx = 9f;

    private bool _editAiRoute;
    private readonly List<(Vector2 Pos, int Index)> _aiPts = new(64);
    private int _aiDrag = -1;              // the point being dragged (-1: none)
    private bool _aiDragMoved;
    private Vector2 _aiDragAt;
    private bool _aiPress;                 // a left press on empty map while editing (a click adds, a drag pans)
    private bool _aiPressMoved;
    private int _aiPendingIdx = -1;        // a moved point kept where it was dropped until the route comes back
    private Vector2 _aiPendingAt;
    private NavPayload? _aiSentFrom;       // the route an edit was sent from: its point numbers are stale until the next one
    private long _aiSentUntil;
    private (Vector2 Min, Vector2 Max)? _aiUndoRect;
    private long _aiPickSeen = -1;         // the Nav panel's last pick (-1: none looked at since Edit route came on)
    private int _aiSelectedSeen = -1;

    /// <summary>Edit route mode (the toolbar button): the map holds still while it is on.</summary>
    public bool EditAiRoute
    {
        get => _editAiRoute;
        set
        {
            if (_editAiRoute == value) return;
            _editAiRoute = value;
            _aiDrag = -1; _aiDragMoved = false; _aiPress = false; _aiPendingIdx = -1; _aiSentFrom = null; _aiUndoRect = null; _aiPickSeen = -1;
            _aiPts.Clear();
            if (value) Follow = false;
        }
    }

    private static NavPayload? AiNav => UiSources.Nav.Current?.Value;

    private static bool OnMap(NavPoint p) => !(p.NS == 0 && p.EW == 0) && double.IsFinite(p.NS) && double.IsFinite(p.EW);

    /// <summary>True just after an edit, until RynthAi's changed route arrives (or 1.5 s, if it refused).</summary>
    private bool AiRouteStale => _aiSentFrom != null && ReferenceEquals(_aiSentFrom, AiNav) && Environment.TickCount64 < _aiSentUntil;

    private void SendAiEdit(NavPayload from, NavCmd cmd)
    {
        NavCommands.Send(cmd);
        _aiSentFrom = from;
        _aiSentUntil = Environment.TickCount64 + 1500;
    }

    /// <summary>RynthAi's route: the line through its points, the rings, the numbers and the next waypoint.</summary>
    private void DrawAiRoute(ImDrawListPtr dl)
    {
        _aiPts.Clear();
        NavPayload? nav = AiNav;
        if (!AiRouteStale) _aiPendingIdx = -1;
        if (nav == null || nav.Points.Count == 0) return;
        ShowNavPick(nav);

        var pos = new Vector2[nav.Points.Count];
        var have = new bool[nav.Points.Count];
        for (int i = 0; i < nav.Points.Count; i++)
        {
            NavPoint p = nav.Points[i];
            if (!OnMap(p)) continue;
            pos[i] = i == _aiDrag && _aiDragMoved ? _aiDragAt : i == _aiPendingIdx ? _aiPendingAt : ProjectDeg(p.NS, p.EW);
            have[i] = true;
            _aiPts.Add((pos[i], i));
        }

        float w = Math.Clamp(_scale * 0.25f, 2f, 5f);
        int prev = -1;
        for (int i = 0; i < pos.Length; i++)
        {
            if (!have[i]) continue;
            if (prev >= 0)
            {
                dl.AddLine(pos[prev], pos[i], AiRouteHalo, w + 2.5f);
                dl.AddLine(pos[prev], pos[i], AiRouteCol, w);
            }
            prev = i;
        }
        // Circular (RouteType 1): back to the first.
        if (nav.RouteType == 1 && prev >= 0)
        {
            int first = Array.IndexOf(have, true);
            if (first >= 0 && first != prev)
            {
                dl.AddLine(pos[prev], pos[first], AiRouteHalo, w + 2.5f);
                dl.AddLine(pos[prev], pos[first], AiRouteCol, w * 0.7f);
            }
        }

        const float r = 6f;
        for (int i = 0; i < pos.Length; i++)
        {
            if (!have[i]) continue;
            bool active = i == nav.ActiveNavIndex;
            uint fill = i == _aiDrag ? AiDragCol : active ? AiActiveCol : AiRouteCol;
            if (i == nav.EditSelectedIndex) dl.AddCircle(pos[i], r + 5f, AiDragCol, 20, 2f);
            dl.AddCircleFilled(pos[i], r + 2f, AiRouteHalo, 16);
            dl.AddCircleFilled(pos[i], active ? r + 1f : r, fill, 16);
            string label = i.ToString(CultureInfo.InvariantCulture);
            Vector2 at = pos[i] + new Vector2(r + 3f, -r - 9f);
            dl.AddText(at + new Vector2(1, 1), LabelHalo, label);
            dl.AddText(at, active ? AiActiveCol : LabelCol, label);
        }
    }

    /// <summary>
    /// A step picked in the Nav panel comes to the middle of the map. One selected on the map, or the step an add
    /// selects, doesn't: the map would move away under the next click.
    /// </summary>
    private void ShowNavPick(NavPayload nav)
    {
        int at = nav.EditSelectedIndex;
        bool picked = _aiPickSeen >= 0 && nav.EditPick != _aiPickSeen && at != _aiSelectedSeen;
        _aiPickSeen = nav.EditPick;
        _aiSelectedSeen = at;
        if (!picked || at < 0 || at >= nav.Points.Count || !OnMap(nav.Points[at])) return;
        Follow = false;
        _ccx = CellOf(nav.Points[at].EW);
        _ccy = CellOf(nav.Points[at].NS);
    }

    /// <summary>Over the map while editing: why it can't be edited, where new points go, and Undo after a delete.</summary>
    private void DrawAiRouteBar(ImDrawListPtr dl, Vector2 canvasMin, Vector2 canvasMax)
    {
        _aiUndoRect = null;
        NavPayload? nav = AiNav;
        var at = new Vector2((canvasMin.X + canvasMax.X) * 0.5f, canvasMax.Y - 46);
        if (nav == null) { DrawCentred(dl, at, "Waiting for the route from RynthAi..."); return; }
        if (nav.MapEdit < 1) { DrawCentred(dl, at, "Editing the route here needs a newer RynthAi."); return; }
        if (nav.EditSelectedIndex >= 0 && nav.EditAddMode != 0)
            DrawCentred(dl, at - new Vector2(0, 28), "New points go " + (nav.EditAddMode == 1 ? "before " : "after ")
                + nav.EditSelectedIndex.ToString(CultureInfo.InvariantCulture) + ". Click it to let go: they go at the end.");
        if (nav.UndoCount <= 0) return;

        string text = nav.UndoCount == 1 ? "Undo delete" : "Undo delete (" + nav.UndoCount.ToString(CultureInfo.InvariantCulture) + " points)";
        Vector2 half = ImGuiNET.ImGui.CalcTextSize(text) * 0.5f + new Vector2(8, 5);
        Vector2 min = at - half, max = at + half;
        dl.AddRectFilled(min, max, BarBg, 4);
        dl.AddRect(min, max, AiRouteCol, 4);
        dl.AddText(min + new Vector2(8, 5), LabelCol, text);
        _aiUndoRect = (min, max);
    }

    private bool OverAiUndo(Vector2 mouse) =>
        _aiUndoRect is { } r && mouse.X >= r.Min.X && mouse.X <= r.Max.X && mouse.Y >= r.Min.Y && mouse.Y <= r.Max.Y;

    /// <summary>The route point drawn under <paramref name="mouse"/> (nearest within reach), or null.</summary>
    private int? AiRoutePointAt(Vector2 mouse)
    {
        int best = -1;
        float bestD = AiHitPx * AiHitPx;
        foreach (var (p, i) in _aiPts)
        {
            float d = Vector2.DistanceSquared(p, mouse);
            if (d <= bestD) { bestD = d; best = i; }
        }
        return best >= 0 ? best : null;
    }

    /// <summary>
    /// Edit route's left button. True when it used this frame's left-button input (the caller's pan / menu
    /// code is then skipped); a drag on empty map is left to the caller's pan.
    /// </summary>
    private bool InputAiRoute(bool hovered, Vector2 mouse)
    {
        NavPayload? nav = AiNav;
        if (nav == null || nav.MapEdit < 1) return false;   // an older RynthAi: no map editing, the map as before

        // A point being dragged.
        if (_aiDrag >= 0)
        {
            if (ImGuiNET.ImGui.IsKeyPressed(ImGuiKey.Escape, false) || ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            {
                _aiDrag = -1; _aiDragMoved = false;
                return true;
            }
            if (ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                if (ImGuiNET.ImGui.IsMouseDragging(ImGuiMouseButton.Left, 3f)) _aiDragMoved = true;
                _aiDragAt = mouse;
                return true;
            }
            // Let go off the map (over the toolbar, outside the window): the point stays where it was.
            if (_aiDragMoved && hovered && _aiDrag < nav.Points.Count)
            {
                Unproject(mouse, out double cx, out double cy);
                _aiPendingIdx = _aiDrag; _aiPendingAt = mouse;
                SendAiEdit(nav, new NavCmd { Cmd = "movePointTo", Index = _aiDrag, NS = DegreesOf(cy), EW = DegreesOf(cx), Z = nav.Points[_aiDrag].Z });
            }
            else if (!_aiDragMoved && hovered && _aiDrag < nav.Points.Count)
                NavCommands.Send(new NavCmd { Cmd = "selectEditPoint", Index = _aiDrag == nav.EditSelectedIndex ? -1 : _aiDrag, AddMode = 2 });
            _aiDrag = -1; _aiDragMoved = false;
            return true;
        }

        if (hovered && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (OverAiUndo(mouse))
            {
                if (!AiRouteStale) SendAiEdit(nav, new NavCmd { Cmd = "undoDelete" });
                _pressing = false;
                return true;
            }
            if (AiRoutePointAt(mouse) is int hit)
            {
                if (!AiRouteStale) { _aiDrag = hit; _aiDragMoved = false; _aiDragAt = mouse; }
                _pressing = false;
                return true;
            }
            _aiPress = true; _aiPressMoved = false;
            return false;   // the caller starts its pan press too
        }

        if (_aiPress)
        {
            if (ImGuiNET.ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4f)) _aiPressMoved = true;
            if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            {
                _aiPress = false;
                if (!_aiPressMoved && hovered)
                {
                    AddAiPoint(nav, mouse);   // RynthAi knows where it goes, so a route still on its way doesn't matter
                    _pressing = false;   // no context menu for this click
                    return true;
                }
            }
            else if (!ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left)) _aiPress = false;
        }
        return false;
    }

    private void AddAiPoint(NavPayload nav, Vector2 mouse)
    {
        Unproject(mouse, out double cx, out double cy);
        double ns = DegreesOf(cy), ew = DegreesOf(cx);
        double z = 0, best = double.MaxValue;
        foreach (NavPoint p in nav.Points)
        {
            if (!OnMap(p)) continue;
            double d = (p.NS - ns) * (p.NS - ns) + (p.EW - ew) * (p.EW - ew);
            if (d < best) { best = d; z = p.Z; }
        }
        SendAiEdit(nav, new NavCmd { Cmd = "addPointAt", NS = ns, EW = ew, Z = z, UseEditSelection = true });   // no selection, or an older RynthAi: at the end
    }

    private void DeleteAiPoint(int index)
    {
        NavPayload? nav = AiNav;
        if (nav == null || nav.MapEdit < 1 || AiRouteStale || index < 0 || index >= nav.Points.Count) return;
        SendAiEdit(nav, new NavCmd { Cmd = "deletePoint", Index = index });
    }
}
