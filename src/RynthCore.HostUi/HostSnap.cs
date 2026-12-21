// ============================================================================
//  RynthCore.HostUi - HostSnap.cs
//  Windows that snap together and move as one in rynth-host, as the engine's
//  docked panels do (ImGui/PanelSnap.cs, with the same rules and the same math,
//  UI/PanelSnapMath.cs, linked in):
//
//  - Dragging a window near another window's edge, or the screen's, makes it jump
//    to that edge (within Reach px); a guide line shows where. Alt while dragging
//    places it freely.
//  - Dropped touching another window, it is linked to it: it sits on that side of
//    it from then on and moves with it, as do the windows linked to it. The bar is
//    never linked to a window: the free windows it is dropped against join it.
//  - Dragging a linked window lets go of its link (the windows linked to it come
//    with it). A link waits while either window is closed.
//
//  One per client (RemoteUi owns it): the engine's is one static table, and rynth-host
//  draws several clients' windows, each in its own ImGui context, with the same titles.
//  Current is the snapper of the client whose frame is drawing (set in BeginFrame,
//  cleared in EndFrame); the panel host, the plugin windows, the bar and the plugins'
//  PanelDragWithLastItem use it. Links last as long as the client's connection; nothing
//  is saved but where each window sits (RemoteWindows, window-places.txt).
//
//  rynth-host's plugin thread only.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.ImGuiBackend;
using RynthCore.Engine.UI;

namespace RynthCore.HostUi;

internal sealed class HostSnap
{
    /// <summary>The bar's key among the windows.</summary>
    public const string BarKey = "__bar";

    /// <summary>How near an edge (px at 100%) a dragged window has to come to jump to it.</summary>
    private const float Reach = 10f;

    private struct Seen
    {
        public Vector2 Pos, Size;
        public int Frame;
        public bool Target;
    }

    private readonly Dictionary<string, Seen> _rects = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SnapLink> _links = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<string>> _children = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SnapRect> _targets = new();
    private readonly HashSet<string> _group = new(StringComparer.OrdinalIgnoreCase);
    private int _frame;
    private float _uiScale = 1f;
    private string? _dragKey;
    private bool _dragMoved, _dragFree;
    private Vector2 _free;
    private SnapGuide? _guideX, _guideY;

    /// <summary>The snapper of the client whose frame is drawing; null outside a frame.</summary>
    public static HostSnap? Current { get; private set; }

    /// <summary>Snapping on (the engine's Settings > Interface > Windows switch).</summary>
    public static bool Enabled => PanelSnap.Enabled;

    /// <summary>How many windows are linked to another.</summary>
    public int LinkCount => _links.Count;

    /// <summary>After ImGui.NewFrame, before any window draws.</summary>
    public void BeginFrame(float uiScale)
    {
        Current = this;
        _frame++;
        _uiScale = uiScale > 0f ? uiScale : 1f;
        if (!Enabled && _links.Count > 0) { _links.Clear(); RebuildChildren(); }
        if (_dragKey != null && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) Drop();
    }

    /// <summary>After every window drew: the guide lines, and this client's frame is over.</summary>
    public void EndFrame()
    {
        try { DrawGuides(); }
        finally { if (Current == this) Current = null; }
    }

    /// <summary>A window as drawn this frame. <paramref name="target"/>: others snap to it.</summary>
    public void Report(string key, Vector2 pos, Vector2 size, bool target = true)
    {
        if (!Enabled) return;
        _rects[key] = new Seen { Pos = pos, Size = size, Frame = _frame, Target = target && size.X > 1 && size.Y > 1 };
    }

    /// <summary>The window <paramref name="key"/> is linked to, if any.</summary>
    public string? ParentOf(string key) => Enabled && _links.TryGetValue(key, out SnapLink link) ? link.Parent : null;

    /// <summary>
    /// Where a linked window draws this frame, against its parent as last drawn. False when it isn't linked, or
    /// its parent isn't on the screen: it stays where it is.
    /// </summary>
    public bool TryFollow(string key, Vector2 size, out Vector2 pos)
    {
        pos = default;
        if (!Enabled || _links.Count == 0 || !_links.TryGetValue(key, out SnapLink link)) return false;
        if (!Live(link.Parent, out Seen parent)) return false;
        pos = PanelSnapMath.Place(link.Side, link.Along, new SnapRect(parent.Pos, parent.Size), size);
        return true;
    }

    /// <summary>
    /// The player drags window <paramref name="key"/> by <paramref name="delta"/> from <paramref name="winPos"/>: where
    /// it draws this frame, its group kept on the screen and, unless Alt is held, jumped to the nearest edge within
    /// reach. The first frame it moves, it lets go of its own link. Snapping off: only kept on the screen.
    /// </summary>
    public Vector2 Drag(string key, Vector2 winPos, Vector2 size, Vector2 delta, Vector2 display)
    {
        if (!Enabled) return PanelSnapMath.OnScreen(winPos + delta, size, display, Vector2.Zero, Vector2.Zero);
        if (!string.Equals(_dragKey, key, StringComparison.OrdinalIgnoreCase))
        {
            if (_dragKey != null) Drop();
            _dragKey = key;
            _dragMoved = false;
            _free = winPos;
        }
        if (!_dragMoved && delta != Vector2.Zero)
        {
            _dragMoved = true;
            if (_links.Remove(key)) RebuildChildren();
        }
        GroupReach(key, size, out Vector2 lead, out Vector2 trail);
        _free = PanelSnapMath.OnScreen(_free + delta, size, display, lead, trail);
        _dragFree = ImGui.GetIO().KeyAlt;
        if (_dragFree)
        {
            _guideX = _guideY = null;
            return _free;
        }
        FillTargets(key);
        Vector2 snapped = PanelSnapMath.Snap(_free, size, _targets, display, Reach * _uiScale, out _guideX, out _guideY);
        return PanelSnapMath.OnScreen(snapped, size, display, lead, trail);
    }

    /// <summary>Lets go of every link (the windows stay where they are).</summary>
    public void UnsnapAll()
    {
        _dragKey = null;
        _guideX = _guideY = null;
        _links.Clear();
        RebuildChildren();
    }

    private void GroupReach(string key, Vector2 size, out Vector2 lead, out Vector2 trail)
    {
        lead = trail = Vector2.Zero;
        if (_children.Count == 0 || !_children.ContainsKey(key)) return;
        Vector2 min = Vector2.Zero, max = size;
        Walk(key, new SnapRect(Vector2.Zero, size), ref min, ref max, 0);
        lead = -min;
        trail = max - size;
    }

    private void Walk(string key, SnapRect at, ref Vector2 min, ref Vector2 max, int depth)
    {
        if (depth > 16 || !_children.TryGetValue(key, out List<string>? kids)) return;
        foreach (string kid in kids)
        {
            if (!Live(kid, out Seen seen) || !_links.TryGetValue(kid, out SnapLink link)) continue;
            Vector2 p = PanelSnapMath.Place(link.Side, link.Along, at, seen.Size);
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p + seen.Size);
            Walk(kid, new SnapRect(p, seen.Size), ref min, ref max, depth + 1);
        }
    }

    private void FillTargets(string key)
    {
        _targets.Clear();
        _group.Clear();
        AddGroup(key, 0);
        foreach (KeyValuePair<string, Seen> kv in _rects)
        {
            Seen s = kv.Value;
            if (!s.Target || s.Frame < _frame - 1 || _group.Contains(kv.Key)) continue;
            _targets.Add(new SnapRect(s.Pos, s.Size));
        }
    }

    private void AddGroup(string key, int depth)
    {
        if (!_group.Add(key) || depth > 16 || !_children.TryGetValue(key, out List<string>? kids)) return;
        foreach (string kid in kids) AddGroup(kid, depth + 1);
    }

    private void DrawGuides()
    {
        if (_dragKey == null || (_guideX == null && _guideY == null)) return;
        ImDrawListPtr dl = ImGui.GetForegroundDrawList();
        uint colour = RynthTheme.Accent;
        float t = 2f * _uiScale;
        if (_guideX is SnapGuide gx) dl.AddLine(new Vector2(gx.At, gx.From), new Vector2(gx.At, gx.To), colour, t);
        if (_guideY is SnapGuide gy) dl.AddLine(new Vector2(gy.From, gy.At), new Vector2(gy.To, gy.At), colour, t);
    }

    // The mouse went up: the dragged window is linked to the window it touches most (the bar takes the free windows it touches).
    private void Drop()
    {
        string key = _dragKey!;
        _dragKey = null;
        _guideX = _guideY = null;
        if (!_dragMoved || _dragFree || !Enabled || !Live(key, out Seen me)) return;
        var mine = new SnapRect(me.Pos, me.Size);

        if (string.Equals(key, BarKey, StringComparison.OrdinalIgnoreCase))
        {
            bool joined = false;
            foreach (KeyValuePair<string, Seen> kv in _rects)
            {
                Seen s = kv.Value;
                if (string.Equals(kv.Key, BarKey, StringComparison.OrdinalIgnoreCase) || !s.Target || s.Frame < _frame - 1
                    || _links.ContainsKey(kv.Key)) continue;
                if (!PanelSnapMath.Touching(new SnapRect(s.Pos, s.Size), mine, out SnapSide side, out float along, out _)) continue;
                _links[kv.Key] = new SnapLink(BarKey, side, along);
                joined = true;
            }
            if (joined) RebuildChildren();
            return;
        }

        string? best = null;
        SnapLink bestLink = default;
        float bestShared = 0f;
        _group.Clear();
        AddGroup(key, 0);
        foreach (KeyValuePair<string, Seen> kv in _rects)
        {
            Seen s = kv.Value;
            if (!s.Target || s.Frame < _frame - 1 || _group.Contains(kv.Key)) continue;
            if (!PanelSnapMath.Touching(mine, new SnapRect(s.Pos, s.Size), out SnapSide side, out float along, out float shared)) continue;
            // The most shared edge wins; on a tie, the bar.
            if (shared < bestShared || (shared == bestShared && !string.Equals(kv.Key, BarKey, StringComparison.OrdinalIgnoreCase))) continue;
            best = kv.Key;
            bestLink = new SnapLink(kv.Key, side, along);
            bestShared = shared;
        }
        if (best == null || PanelSnapMath.WouldLoop(key, best, ParentOf)) return;
        _links[key] = bestLink;
        RebuildChildren();
    }

    private bool Live(string key, out Seen seen) => _rects.TryGetValue(key, out seen) && seen.Frame >= _frame - 1;

    private void RebuildChildren()
    {
        _children.Clear();
        foreach (KeyValuePair<string, SnapLink> kv in _links)
        {
            if (!_children.TryGetValue(kv.Value.Parent, out List<string>? list))
                _children[kv.Value.Parent] = list = new List<string>();
            list.Add(kv.Key);
        }
    }
}
