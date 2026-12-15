// ============================================================================
//  RynthCore.Engine - ImGui/PanelSnap.cs
//  Docked windows that snap together and move as one (Tom 2026-12-05: "A cool UI
//  feature would be if we can SNAP panels together... The bar and RynthAi, etc..
//  so they move together"). Step 1: the toolbar and the docked (in-game) panels;
//  popped-out windows are left alone.
//
//  - Dragging a docked window near another window's edge, or the screen's, makes
//    it jump to that edge (within Reach px); a guide line shows where. Hold Alt
//    while dragging to place it freely.
//  - Dropped touching another window, it is linked to it (UI/PanelSnapMath): it
//    sits on that side of it from then on and moves with it, as do the windows
//    linked to it. The toolbar is never linked to a window: the free windows it
//    is dropped against are linked to it instead.
//  - Dragging a linked window lets go of its link (the windows linked to it come
//    with it). A link waits while either window is closed or popped out.
//  - A group is pulled onto the screen as one: the window at its root is placed
//    with the group's reach (HomePlace.Fit), and the others follow it.
//
//  The links are saved in the layout in use (panel_state.txt, value.snap.<key>),
//  read again when the layout switches. Settings > Interface > Windows turns
//  snapping off (value.snapping=off) and clears the links.
//
//  Frame order (EngineFrameController): BeginFrame, the bar, ImGuiPanelHost.DrawAll
//  (which draws a window's parent before it), DrawGuides. Every window reports
//  its rectangle once drawn; a window follows its parent's rectangle from this
//  frame, or the last one if the parent hasn't drawn yet.
//
//  AC's render thread only.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI;

namespace RynthCore.Engine.ImGuiBackend;

internal static class PanelSnap
{
    /// <summary>The toolbar's key among the windows (never a panel's key: panel keys can't start with "__").</summary>
    public const string BarKey = "__bar";
    private const string LinkPrefix = "snap.";
    private const string OffValue = "snapping";

    /// <summary>How near an edge (px at 100%) a dragged window has to come to jump to it.</summary>
    private const float Reach = 10f;

    private struct Seen
    {
        public Vector2 Pos, Size;
        public int Frame;
        public bool Target;   // other windows snap to it (not a click-through or bare window)
    }

    private static readonly Dictionary<string, Seen> Rects = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, SnapLink> Links = new(StringComparer.OrdinalIgnoreCase);   // child -> its link (px)
    private static readonly Dictionary<string, List<string>> Children = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<SnapRect> Targets = new();
    private static readonly HashSet<string> Group = new(StringComparer.OrdinalIgnoreCase);
    private static int _frame;
    private static int _loadedGeneration = -1;
    private static float _scale = 1f, _uiScale = 1f;
    private static bool _enabled = true;

    private static string? _dragKey;
    private static bool _dragMoved;     // the window has moved this drag (a click on its title bar alone keeps its link)
    private static Vector2 _free;
    private static bool _dragFree;      // Alt held: no jumping, no link on drop
    private static SnapGuide? _guideX, _guideY;

    /// <summary>Snapping is on and some window is linked to another (the panel host orders its drawing).</summary>
    public static bool HasLinks => _enabled && Links.Count > 0;

    /// <summary>Snapping is on (Settings > Interface > Windows). Read for the layout in use.</summary>
    public static bool Enabled => _enabled;

    /// <summary>Before the bar and the panels draw, once a frame (client frame).</summary>
    public static void BeginFrame(float uiScale)
    {
        _frame++;
        _uiScale = uiScale > 0f ? uiScale : 1f;
        float scale = ImGuiPanelHost.PlacementScale();
        if (PanelStateStore.Generation != _loadedGeneration || scale != _scale) Load(scale);
        if (_dragKey != null && !ImGui.IsMouseDown(ImGuiMouseButton.Left)) Drop();
    }

    /// <summary>A docked window (or the bar) as drawn this frame. <paramref name="target"/>: others snap to it.</summary>
    public static void Report(string key, Vector2 pos, Vector2 size, bool target)
    {
        if (!_enabled) return;
        Rects[key] = new Seen { Pos = pos, Size = size, Frame = _frame, Target = target && size.X > 1 && size.Y > 1 };
    }

    /// <summary>The window <paramref name="key"/> is linked to, if any (snapping on).</summary>
    public static string? ParentOf(string key) => _enabled && Links.TryGetValue(key, out SnapLink link) ? link.Parent : null;

    /// <summary>
    /// Where a window linked to another draws this frame (client px), against its parent as drawn. False when it isn't
    /// linked, or its parent isn't on the screen (closed, popped out): it draws at its own spot.
    /// </summary>
    public static bool TryFollow(string key, Vector2 size, out Vector2 pos)
    {
        pos = default;
        if (!_enabled || Links.Count == 0 || !Links.TryGetValue(key, out SnapLink link)) return false;
        if (!Live(link.Parent, out Seen parent)) return false;
        pos = PanelSnapMath.Place(link.Side, link.Along, new SnapRect(parent.Pos, parent.Size), size);
        return true;
    }

    /// <summary>
    /// How far the windows linked to <paramref name="key"/> (and to them) reach past it: left of / above it
    /// (<paramref name="lead"/>) and right of / below it (<paramref name="trail"/>), px, from their last sizes. Zero for a
    /// window nothing on the screen is linked to.
    /// </summary>
    public static void GroupReach(string key, Vector2 size, out Vector2 lead, out Vector2 trail)
    {
        lead = trail = Vector2.Zero;
        if (!_enabled || Children.Count == 0 || !Children.ContainsKey(key)) return;
        Vector2 min = Vector2.Zero, max = size;
        Walk(key, new SnapRect(Vector2.Zero, size), ref min, ref max, 0);
        lead = -min;
        trail = max - size;
    }

    private static void Walk(string key, SnapRect at, ref Vector2 min, ref Vector2 max, int depth)
    {
        if (depth > 16 || !Children.TryGetValue(key, out List<string>? kids)) return;
        foreach (string kid in kids)
        {
            if (!Live(kid, out Seen seen) || !Links.TryGetValue(kid, out SnapLink link)) continue;
            Vector2 p = PanelSnapMath.Place(link.Side, link.Along, at, seen.Size);
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p + seen.Size);
            Walk(kid, new SnapRect(p, seen.Size), ref min, ref max, depth + 1);
        }
    }

    /// <summary>
    /// The player drags docked window <paramref name="key"/> (the bar: <see cref="BarKey"/>) by <paramref name="delta"/>
    /// from <paramref name="winPos"/>: where it draws this frame (client px), its group kept on the screen and, unless
    /// Alt is held, jumped to the nearest edge within reach. The first frame it moves, it lets go of its own link.
    /// Snapping off: only kept on the screen.
    /// </summary>
    public static Vector2 Drag(string key, Vector2 winPos, Vector2 size, Vector2 delta, Vector2 display)
    {
        if (!_enabled) return PanelSnapMath.OnScreen(winPos + delta, size, display, Vector2.Zero, Vector2.Zero);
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
            if (Links.Remove(key, out SnapLink was))
            {
                RebuildChildren();
                Save(key, null);
                RynthLog.UI($"PanelSnap: {Name(key)} let go of {Name(was.Parent)}.");
            }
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
        Vector2 snapped = PanelSnapMath.Snap(_free, size, Targets, display, Reach * _uiScale, out _guideX, out _guideY);
        return PanelSnapMath.OnScreen(snapped, size, display, lead, trail);
    }

    // The windows on the screen a dragged window can snap to: not itself or the windows that move with it.
    private static void FillTargets(string key)
    {
        Targets.Clear();
        Group.Clear();
        AddGroup(key, 0);
        foreach (KeyValuePair<string, Seen> kv in Rects)
        {
            Seen s = kv.Value;
            if (!s.Target || s.Frame < _frame - 1 || Group.Contains(kv.Key)) continue;
            Targets.Add(new SnapRect(s.Pos, s.Size));
        }
    }

    private static void AddGroup(string key, int depth)
    {
        if (!Group.Add(key) || depth > 16 || !Children.TryGetValue(key, out List<string>? kids)) return;
        foreach (string kid in kids) AddGroup(kid, depth + 1);
    }

    /// <summary>The guide lines while a window is held against another's edge (foreground, over everything).</summary>
    public static void DrawGuides()
    {
        if (_dragKey == null || (_guideX == null && _guideY == null)) return;
        ImDrawListPtr dl = ImGui.GetForegroundDrawList();
        uint colour = RynthTheme.Accent;
        float t = 2f * _uiScale;
        if (_guideX is SnapGuide gx) dl.AddLine(new Vector2(gx.At, gx.From), new Vector2(gx.At, gx.To), colour, t);
        if (_guideY is SnapGuide gy) dl.AddLine(new Vector2(gy.From, gy.At), new Vector2(gy.To, gy.At), colour, t);
    }

    // The mouse went up: the dragged window is linked to the window it touches most (the bar takes the free windows it touches).
    private static void Drop()
    {
        string key = _dragKey!;
        _dragKey = null;
        _guideX = _guideY = null;
        if (!_dragMoved || _dragFree || !_enabled || !Live(key, out Seen me) || !PanelSnapMath.SavableKey(key)) return;
        var mine = new SnapRect(me.Pos, me.Size);

        if (string.Equals(key, BarKey, StringComparison.OrdinalIgnoreCase))
        {
            // The bar is never linked to a window: the free windows it was dropped against join it.
            List<string>? joined = null;
            foreach (KeyValuePair<string, Seen> kv in Rects)
            {
                Seen s = kv.Value;
                if (string.Equals(kv.Key, BarKey, StringComparison.OrdinalIgnoreCase) || !s.Target || s.Frame < _frame - 1
                    || Links.ContainsKey(kv.Key) || !PanelSnapMath.SavableKey(kv.Key)) continue;
                if (!PanelSnapMath.Touching(new SnapRect(s.Pos, s.Size), mine, out SnapSide side, out float along, out _)) continue;
                (joined ??= new List<string>()).Add(kv.Key);
                Link(kv.Key, new SnapLink(BarKey, side, along));
            }
            if (joined != null) RebuildChildren();
            return;
        }

        string? best = null;
        SnapLink bestLink = default;
        float bestShared = 0f;
        Group.Clear();
        AddGroup(key, 0);
        foreach (KeyValuePair<string, Seen> kv in Rects)
        {
            Seen s = kv.Value;
            if (!s.Target || s.Frame < _frame - 1 || Group.Contains(kv.Key) || !PanelSnapMath.SavableKey(kv.Key)) continue;
            if (!PanelSnapMath.Touching(mine, new SnapRect(s.Pos, s.Size), out SnapSide side, out float along, out float shared)) continue;
            // The most shared edge wins; on a tie, the bar.
            if (shared < bestShared || (shared == bestShared && !string.Equals(kv.Key, BarKey, StringComparison.OrdinalIgnoreCase))) continue;
            best = kv.Key;
            bestLink = new SnapLink(kv.Key, side, along);
            bestShared = shared;
        }
        if (best == null || PanelSnapMath.WouldLoop(key, best, ParentOf)) return;
        Link(key, bestLink);
        RebuildChildren();
    }

    private static void Link(string child, SnapLink link)
    {
        Links[child] = link;
        Save(child, link);
        RynthLog.UI($"PanelSnap: {Name(child)} snapped to the {link.Side.ToString().ToLowerInvariant()} of {Name(link.Parent)} (offset {link.Along:0}).");
    }

    private static string Name(string key) =>
        string.Equals(key, BarKey, StringComparison.OrdinalIgnoreCase) ? "the bar" : key;

    private static void Save(string child, SnapLink? link)
    {
        string name = LinkPrefix + child;
        string? value = link is SnapLink l ? PanelSnapMath.Format(l.Parent, l.Side, l.Along / _scale) : null;
        UiBackgroundWriter.Enqueue("snap " + child, () => PanelStateStore.SetValue(name, value));
    }

    private static bool Live(string key, out Seen seen) => Rects.TryGetValue(key, out seen) && seen.Frame >= _frame - 1;

    private static void RebuildChildren()
    {
        foreach (List<string> list in Children.Values) list.Clear();
        foreach (KeyValuePair<string, SnapLink> kv in Links)
        {
            if (!Children.TryGetValue(kv.Value.Parent, out List<string>? list))
                Children[kv.Value.Parent] = list = new List<string>();
            list.Add(kv.Key);
        }
        List<string>? empty = null;
        foreach (KeyValuePair<string, List<string>> kv in Children)
            if (kv.Value.Count == 0) (empty ??= new List<string>()).Add(kv.Key);
        if (empty != null) foreach (string k in empty) Children.Remove(k);
    }

    // The layout in use (or the placement scale) changed: its links, read again. Bad or looping rows are skipped.
    private static void Load(float scale)
    {
        _loadedGeneration = PanelStateStore.Generation;
        _scale = scale > 0f ? scale : 1f;
        _dragKey = null;
        Links.Clear();
        _enabled = !(PanelStateStore.TryGetValue(OffValue, out string off) && string.Equals(off, "off", StringComparison.OrdinalIgnoreCase));
        int bad = 0;
        foreach (KeyValuePair<string, string> kv in PanelStateStore.ValuesStartingWith(LinkPrefix))
        {
            string child = kv.Key[LinkPrefix.Length..];
            if (!PanelSnapMath.SavableKey(child) || string.Equals(child, BarKey, StringComparison.OrdinalIgnoreCase)
                || !PanelSnapMath.TryParse(kv.Value, out string parent, out SnapSide side, out float along)
                || PanelSnapMath.WouldLoop(child, parent, ParentOf))
            {
                bad++;
                continue;
            }
            Links[child] = new SnapLink(parent, side, along * _scale);
        }
        RebuildChildren();
        if (Links.Count > 0 || bad > 0 || !_enabled)
            RynthLog.UI($"PanelSnap: {Links.Count} snapped window(s) in {PanelStateStore.CurrentPath}"
                + (bad > 0 ? $", {bad} unreadable row(s) skipped" : "") + (_enabled ? "." : "; snapping is off."));
    }

    /// <summary>Settings > Interface > Windows: snapping on or off for this layout. Off lets go of every link.</summary>
    public static void SetEnabled(bool on)
    {
        if (on == _enabled) return;
        _enabled = on;
        UiBackgroundWriter.Enqueue("snapping", () => PanelStateStore.SetValue(OffValue, on ? null : "off"));
        if (!on) UnsnapAll();
        RynthLog.UI("PanelSnap: snapping " + (on ? "on." : "off."));
    }

    /// <summary>Lets go of every link in the layout in use (the windows stay where they are).</summary>
    public static void UnsnapAll()
    {
        _dragKey = null;
        _guideX = _guideY = null;
        if (Links.Count == 0) return;
        var keys = new List<string>(Links.Keys);
        Links.Clear();
        RebuildChildren();
        foreach (string k in keys) Save(k, null);
        RynthLog.UI($"PanelSnap: {keys.Count} window(s) unsnapped.");
    }

    /// <summary>How many windows are linked to another (Settings shows it).</summary>
    public static int LinkCount => Links.Count;
}
