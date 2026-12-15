// ============================================================================
//  RynthCore.Engine - UI/PanelSnapMath.cs
//  The geometry of windows that snap together (Tom 2026-12-05: "A cool UI feature
//  would be if we can SNAP panels together... The bar and RynthAi, etc.. so they
//  move together").
//
//  A docked window dragged near another window's edge (or the screen's) jumps to
//  it; dropped touching another window it is linked to it: it sits on one side
//  of that window (its parent), at an offset along that side, and moves with it
//  from then on. Dragging it away again lets go. The toolbar is never linked to a
//  window: windows dropped against it are linked to it instead.
//
//  A link is saved in panel_state.txt as value.snap.<window>=<parent>|<side>|<offset>
//  (the offset in logical units, like the saved spots). ImGui/PanelSnap.cs keeps
//  the links and the windows' rectangles and tells the panel host and the bar
//  where to draw.
//
//  Pure (no ImGui, no files): tools/PanelSnapTests. AC's render thread.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace RynthCore.Engine.UI;

/// <summary>The side of its parent a linked window sits on.</summary>
internal enum SnapSide { Left, Right, Top, Bottom }

/// <summary>A window's rectangle (client px).</summary>
internal readonly record struct SnapRect(Vector2 Pos, Vector2 Size)
{
    public float Left => Pos.X;
    public float Top => Pos.Y;
    public float Right => Pos.X + Size.X;
    public float Bottom => Pos.Y + Size.Y;
}

/// <summary>A window linked to <paramref name="Parent"/>: on its <paramref name="Side"/>, <paramref name="Along"/> px from its top (Left/Right) or left (Top/Bottom).</summary>
internal readonly record struct SnapLink(string Parent, SnapSide Side, float Along);

/// <summary>A guide line drawn while a window is held against an edge: vertical at x = At (From..To in y), or horizontal at y = At.</summary>
internal readonly record struct SnapGuide(bool Vertical, float At, float From, float To);

internal static class PanelSnapMath
{
    /// <summary>Edges this close touch (ImGui truncates window positions; sizes can be fractional).</summary>
    public const float TouchSlack = 1.5f;

    /// <summary>Two windows link only when the edge they share is at least this long (px): a corner touching a corner doesn't.</summary>
    public const float MinShared = 8f;

    /// <summary>
    /// Where a window held at <paramref name="free"/> (where the mouse has taken it) draws: each axis jumps to the
    /// nearest edge within <paramref name="reach"/> px, of another window or of the screen. Side by side (the windows'
    /// heights overlap) its left edge goes to a window's right edge or its right to a left; stacked (one just above or
    /// below the other) its left lines up with the other's left, or its right with its right. The same for y. X is
    /// worked out first, and y from where x went. <paramref name="display"/> 0 or less: no screen edges.
    /// </summary>
    public static Vector2 Snap(Vector2 free, Vector2 size, IReadOnlyList<SnapRect> targets, Vector2 display, float reach,
        out SnapGuide? guideX, out SnapGuide? guideY)
    {
        guideX = guideY = null;
        float x = free.X, y = free.Y;

        // ── x ──
        float best = reach + 0.001f, dx = 0f;
        SnapRect me = new(free, size);
        foreach (SnapRect t in targets)
        {
            bool sideBySide = me.Top < t.Bottom && me.Bottom > t.Top;
            if (sideBySide)
            {
                Try(t.Right - me.Left, t.Right, t, ref best, ref dx, ref guideX, vertical: true, me);
                Try(t.Left - me.Right, t.Left, t, ref best, ref dx, ref guideX, vertical: true, me);
            }
            else if (Stacked(me, t, reach))
            {
                Try(t.Left - me.Left, t.Left, t, ref best, ref dx, ref guideX, vertical: true, me);
                Try(t.Right - me.Right, t.Right, t, ref best, ref dx, ref guideX, vertical: true, me);
            }
        }
        if (display.X > 1)
        {
            if (TryEdge(0f - me.Left, ref best, ref dx)) guideX = null;
            if (TryEdge(display.X - me.Right, ref best, ref dx)) guideX = null;
        }
        x += dx;

        // ── y, from where x went ──
        best = reach + 0.001f;
        float dy = 0f;
        me = new SnapRect(new Vector2(x, free.Y), size);
        foreach (SnapRect t in targets)
        {
            bool stackedOver = me.Left < t.Right && me.Right > t.Left;
            if (stackedOver)
            {
                Try(t.Bottom - me.Top, t.Bottom, t, ref best, ref dy, ref guideY, vertical: false, me);
                Try(t.Top - me.Bottom, t.Top, t, ref best, ref dy, ref guideY, vertical: false, me);
            }
            else if (Beside(me, t, reach))
            {
                Try(t.Top - me.Top, t.Top, t, ref best, ref dy, ref guideY, vertical: false, me);
                Try(t.Bottom - me.Bottom, t.Bottom, t, ref best, ref dy, ref guideY, vertical: false, me);
            }
        }
        if (display.Y > 1)
        {
            if (TryEdge(0f - me.Top, ref best, ref dy)) guideY = null;
            if (TryEdge(display.Y - me.Bottom, ref best, ref dy)) guideY = null;
        }
        y += dy;

        // The guides span both windows where they end up.
        if (guideX is SnapGuide gx)
            guideX = gx with { From = MathF.Min(gx.From, y), To = MathF.Max(gx.To, y + size.Y) };
        if (guideY is SnapGuide gy)
            guideY = gy with { From = MathF.Min(gy.From, x), To = MathF.Max(gy.To, x + size.X) };
        return new Vector2(x, y);
    }

    // One above or below the other, within reach, their widths overlapping or nearly.
    private static bool Stacked(SnapRect me, SnapRect t, float reach) =>
        (MathF.Abs(me.Top - t.Bottom) <= reach || MathF.Abs(me.Bottom - t.Top) <= reach)
        && me.Left < t.Right + reach && me.Right > t.Left - reach;

    // One left or right of the other, within reach, their heights overlapping or nearly.
    private static bool Beside(SnapRect me, SnapRect t, float reach) =>
        (MathF.Abs(me.Left - t.Right) <= reach || MathF.Abs(me.Right - t.Left) <= reach)
        && me.Top < t.Bottom + reach && me.Bottom > t.Top - reach;

    private static void Try(float d, float at, SnapRect t, ref float best, ref float delta, ref SnapGuide? guide, bool vertical, SnapRect me)
    {
        if (MathF.Abs(d) >= best) return;
        best = MathF.Abs(d);
        delta = d;
        guide = vertical
            ? new SnapGuide(true, at, MathF.Min(t.Top, me.Top), MathF.Max(t.Bottom, me.Bottom))
            : new SnapGuide(false, at, MathF.Min(t.Left, me.Left), MathF.Max(t.Right, me.Right));
    }

    private static bool TryEdge(float d, ref float best, ref float delta)
    {
        if (MathF.Abs(d) >= best) return false;
        best = MathF.Abs(d);
        delta = d;
        return true;
    }

    /// <summary>
    /// <paramref name="child"/> touches <paramref name="parent"/> along an edge at least <see cref="MinShared"/> long:
    /// the side of the parent it is on, its offset along that side, and how long the shared edge is.
    /// </summary>
    public static bool Touching(SnapRect child, SnapRect parent, out SnapSide side, out float along, out float shared)
    {
        float overlapY = MathF.Min(child.Bottom, parent.Bottom) - MathF.Max(child.Top, parent.Top);
        float overlapX = MathF.Min(child.Right, parent.Right) - MathF.Max(child.Left, parent.Left);
        SnapSide bestSide = SnapSide.Right;
        float bestAlong = 0f, bestShared = 0f;
        if (overlapY >= MinShared)
        {
            if (MathF.Abs(child.Left - parent.Right) <= TouchSlack) Pick(SnapSide.Right, child.Top - parent.Top, overlapY, ref bestSide, ref bestAlong, ref bestShared);
            if (MathF.Abs(child.Right - parent.Left) <= TouchSlack) Pick(SnapSide.Left, child.Top - parent.Top, overlapY, ref bestSide, ref bestAlong, ref bestShared);
        }
        if (overlapX >= MinShared)
        {
            if (MathF.Abs(child.Top - parent.Bottom) <= TouchSlack) Pick(SnapSide.Bottom, child.Left - parent.Left, overlapX, ref bestSide, ref bestAlong, ref bestShared);
            if (MathF.Abs(child.Bottom - parent.Top) <= TouchSlack) Pick(SnapSide.Top, child.Left - parent.Left, overlapX, ref bestSide, ref bestAlong, ref bestShared);
        }
        side = bestSide;
        along = bestAlong;
        shared = bestShared;
        return bestShared > 0f;
    }

    private static void Pick(SnapSide s, float a, float len, ref SnapSide side, ref float along, ref float shared)
    {
        if (len <= shared) return;
        shared = len;
        side = s;
        along = a;
    }

    /// <summary>Where a window of <paramref name="childSize"/> linked to <paramref name="parent"/> by (side, along) draws.</summary>
    public static Vector2 Place(SnapSide side, float along, SnapRect parent, Vector2 childSize) => side switch
    {
        SnapSide.Right => new Vector2(parent.Right, parent.Top + along),
        SnapSide.Left => new Vector2(parent.Left - childSize.X, parent.Top + along),
        SnapSide.Bottom => new Vector2(parent.Left + along, parent.Bottom),
        _ => new Vector2(parent.Left + along, parent.Top - childSize.Y),
    };

    /// <summary>
    /// <paramref name="pos"/> pulled so a window of <paramref name="size"/> whose group reaches <paramref name="lead"/> px
    /// left of / above it and <paramref name="trail"/> px right of / below it is all on the screen; the group's left and
    /// top edges win when it is bigger than the screen. <paramref name="pos"/> itself while the display is not known.
    /// With no group (both zero) this is <see cref="HomePlace.OnScreen"/>.
    /// </summary>
    public static Vector2 OnScreen(Vector2 pos, Vector2 size, Vector2 display, Vector2 lead, Vector2 trail)
    {
        if (display.X <= 1 || display.Y <= 1) return pos;
        return new Vector2(
            Math.Clamp(pos.X, lead.X, Math.Max(lead.X, display.X - size.X - trail.X)),
            Math.Clamp(pos.Y, lead.Y, Math.Max(lead.Y, display.Y - size.Y - trail.Y)));
    }

    /// <summary>A window key that can be saved in a link: no '=', '|' or line break (panel_state.txt's own separators).</summary>
    public static bool SavableKey(string key) =>
        key.Length > 0 && key.Length <= 200 && key.IndexOfAny(BadKeyChars) < 0 && key.Trim().Length == key.Length;

    private static readonly char[] BadKeyChars = { '=', '|', '\r', '\n' };

    /// <summary>"RynthAi|Bottom|12" (the offset in logical units, as saved).</summary>
    public static string Format(string parent, SnapSide side, float along) =>
        parent + "|" + side.ToString() + "|" + along.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Reads <see cref="Format"/>'s text (the offset in logical units). False for anything else.</summary>
    public static bool TryParse(string text, out string parent, out SnapSide side, out float along)
    {
        parent = string.Empty;
        side = SnapSide.Right;
        along = 0f;
        if (string.IsNullOrWhiteSpace(text)) return false;
        int last = text.LastIndexOf('|');
        if (last <= 0) return false;
        int mid = text.LastIndexOf('|', last - 1);
        if (mid <= 0) return false;
        if (!float.TryParse(text.AsSpan(last + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out along)
            || !float.IsFinite(along) || MathF.Abs(along) > 100_000f)
            return false;
        if (!Enum.TryParse(text.AsSpan(mid + 1, last - mid - 1), ignoreCase: true, out side) || !Enum.IsDefined(side)) return false;
        parent = text[..mid];
        return SavableKey(parent);
    }

    /// <summary>
    /// True when linking <paramref name="child"/> to <paramref name="parent"/> would make a loop (or is the window
    /// itself): <paramref name="parent"/> is <paramref name="child"/> or follows it, through <paramref name="parentOf"/>.
    /// </summary>
    public static bool WouldLoop(string child, string parent, Func<string, string?> parentOf)
    {
        string? at = parent;
        for (int i = 0; at != null && i < 64; i++)
        {
            if (string.Equals(at, child, StringComparison.OrdinalIgnoreCase)) return true;
            at = parentOf(at);
        }
        return at != null;   // 64 deep: something is wrong; don't add to it
    }
}
