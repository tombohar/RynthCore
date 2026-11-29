// ============================================================================
//  RynthCore.Engine - UI/PopOutPlacement.cs
//  Where a popped-out window opens and where "bring the windows back" puts it.
//  Pure (no Win32, no ImGui): ImGuiPopOuts and LayeredWindow feed it the game
//  window's client rectangle and the monitor's work area; tools/PanelLayoutTests
//  checks it.
//
//  A pop-out's spot is saved in screen pixels (panel_state.txt). Saved alone, it
//  stays where it was on the desktop when the game window doesn't: a client the
//  launcher opens somewhere else, another client using the same layout, a game
//  window dragged since. Players then lost them "outside the window" at launch
//  and moved the game window around to find them (2026-11-24 report). So each
//  saved spot carries the game window's client rectangle at that moment (a
//  panel_state value, AnchorKey(title)): a pop-out that was over the game window
//  then opens at the same place on it now; one put away from it (another monitor)
//  keeps its screen spot. Either way it then comes onto the nearest monitor's
//  work area: wholly when it fits, else its top-left corner, so the title bar is
//  there to drag.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;

namespace RynthCore.Engine.UI;

/// <summary>A rectangle in screen pixels: left/top inclusive, right/bottom exclusive.</summary>
internal readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool IsEmpty => Right <= Left || Bottom <= Top;

    public static ScreenRect FromSize(int left, int top, int width, int height) => new(left, top, left + width, top + height);

    public bool Intersects(ScreenRect o) => !IsEmpty && !o.IsEmpty && Left < o.Right && o.Left < Right && Top < o.Bottom && o.Top < Bottom;
}

internal static class PopOutPlacement
{
    /// <summary>The panel_state value that holds a pop-out's game window rectangle: "popout.anchor.&lt;title&gt;".</summary>
    public const string AnchorKeyPrefix = "popout.anchor.";

    /// <summary>Cascade step between windows "bring the windows back" lines up (unscaled px).</summary>
    public const int GatherStep = 30;

    /// <summary>Where the first gathered window goes, from the game window's top-left (unscaled px).</summary>
    public const int GatherInset = 40;

    public static string AnchorKey(string title) => AnchorKeyPrefix + title;

    /// <summary>"left,top,width,height" of the game window's client area on the screen.</summary>
    public static string FormatAnchor(ScreenRect client) =>
        string.Create(CultureInfo.InvariantCulture, $"{client.Left},{client.Top},{client.Width},{client.Height}");

    /// <summary>Reads <see cref="FormatAnchor"/>'s text; false for anything else (or an empty rectangle).</summary>
    public static bool TryParseAnchor(string? text, out ScreenRect client)
    {
        client = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string[] p = text.Split(',');
        if (p.Length != 4) return false;
        var v = new int[4];
        for (int i = 0; i < 4; i++)
            if (!int.TryParse(p[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i])) return false;
        if (v[2] <= 0 || v[3] <= 0) return false;
        client = ScreenRect.FromSize(v[0], v[1], v[2], v[3]);
        return true;
    }

    /// <summary>
    /// A saved pop-out spot for the game window as it is now: when the pop-out was over the game
    /// window when it was saved (<paramref name="savedClient"/>), it moves as far as the game
    /// window has moved since (<paramref name="clientNow"/>); otherwise, or when either rectangle
    /// isn't known, the spot stays. True when it moved.
    /// </summary>
    public static bool FollowGameWindow(ref int left, ref int top, int width, int height, ScreenRect? savedClient, ScreenRect? clientNow)
    {
        if (savedClient is not { IsEmpty: false } was || clientNow is not { IsEmpty: false } now) return false;
        if (!ScreenRect.FromSize(left, top, Math.Max(1, width), Math.Max(1, height)).Intersects(was)) return false;
        int dx = now.Left - was.Left, dy = now.Top - was.Top;
        if (dx == 0 && dy == 0) return false;
        left += dx;
        top += dy;
        return true;
    }

    /// <summary>
    /// Whether a panel popping out opens at its saved screen spot (panel_state's FloatingLeft/Top)
    /// instead of where it sits in the game window. A spot of (0,0) counts as none saved. A reopen
    /// from the saved layout, or a panel still saved as popped out, always uses it. A panel popped
    /// out again after a dock (the dock keeps the last pop-out spot but marks it docked) uses it
    /// when <paramref name="returnToLastSpot"/> is on (Settings > Interface > Window Layout); before,
    /// it opened over its docked spot and that then replaced the saved pop-out spot.
    /// Spotted by SilentKelpie (rynth PR #6); re-implemented here.
    /// </summary>
    public static bool OpensAtSavedSpot(double savedLeft, double savedTop, bool savedPopped, bool fromSaved, bool returnToLastSpot) =>
        (savedLeft != 0 || savedTop != 0) && (fromSaved || savedPopped || returnToLastSpot);

    /// <summary>
    /// Pulls a window inside <paramref name="work"/> (a monitor's work area): wholly when it fits,
    /// else its top-left corner, so its title bar is on the screen. True when it had to move.
    /// </summary>
    public static bool ClampInside(ref int left, ref int top, int width, int height, ScreenRect work)
    {
        if (work.IsEmpty) return false;
        int x = Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - width));
        int y = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - height));
        if (x == left && y == top) return false;
        left = x;
        top = y;
        return true;
    }

    /// <summary>"Bring the windows back"'s answer: <paramref name="count"/> open pop-outs, <paramref name="moved"/> of them moved.</summary>
    public static string GatherReply(int count, int moved) => count <= 0
        ? "No popped-out windows are open. Docked panels always stay inside the game window."
        : $"Brought {count} popped-out window{(count == 1 ? "" : "s")} onto the game window"
          + (moved < count ? $" ({count - moved} already there)." : ".");

    /// <summary>
    /// "Bring the windows back": where the <paramref name="index"/>th open pop-out goes on the game
    /// window, a cascade from its top-left, starting over at the top when the next step would put
    /// the window's corner past the client's middle. Kept inside the client when it fits.
    /// </summary>
    public static (int Left, int Top) GatherSpot(int index, int width, int height, ScreenRect client, float scale = 1f)
    {
        scale = float.IsFinite(scale) && scale > 0.25f ? scale : 1f;
        int step = Math.Max(8, (int)(GatherStep * scale)), inset = Math.Max(0, (int)(GatherInset * scale));
        int room = Math.Max(1, Math.Min(client.Width, client.Height) / 2 - inset);
        int perColumn = Math.Max(1, room / step + 1);
        int row = Math.Max(0, index) % perColumn, column = Math.Max(0, index) / perColumn;
        int left = client.Left + inset + row * step + column * step * 2;
        int top = client.Top + inset + row * step;
        ClampInside(ref left, ref top, width, height, client);
        return (left, top);
    }

    // ── A display change (2026-11-27) ────────────────────────────────────
    //
    // A second monitor unplugged while the game ran: four pop-outs kept their spots, two half off the
    // remaining screen's edge and two wholly on the monitor that was gone. Pop-outs were only put on the
    // screen when they opened or their picture changed size, and that saved the pulled spot, so the
    // spots the player chose were lost. As for the docked windows (UI/PanelPlacement): a pop-out keeps
    // a home (its saved spot: where it opened from, or where the player dragged it), and a display
    // change draws it from that home pulled onto a monitor's work area, never saving the pull. When the
    // monitor comes back (the next display change), a pop-out whose home fits goes back to it.

    /// <summary>
    /// The rectangle lies wholly inside the screen made of <paramref name="areas"/> (it may span two
    /// monitors that touch). False with no areas.
    /// </summary>
    public static bool FitsOnScreen(ScreenRect r, IReadOnlyList<ScreenRect> areas)
    {
        if (r.IsEmpty || areas.Count == 0) return false;
        // Cut the rectangle at every area edge inside it; each piece must lie inside one area.
        var xs = new List<int>(2 + areas.Count * 2) { r.Left, r.Right };
        var ys = new List<int>(2 + areas.Count * 2) { r.Top, r.Bottom };
        foreach (ScreenRect a in areas)
        {
            if (a.IsEmpty) continue;
            if (a.Left > r.Left && a.Left < r.Right) xs.Add(a.Left);
            if (a.Right > r.Left && a.Right < r.Right) xs.Add(a.Right);
            if (a.Top > r.Top && a.Top < r.Bottom) ys.Add(a.Top);
            if (a.Bottom > r.Top && a.Bottom < r.Bottom) ys.Add(a.Bottom);
        }
        xs.Sort();
        ys.Sort();
        for (int i = 0; i + 1 < xs.Count; i++)
        {
            if (xs[i] == xs[i + 1]) continue;
            for (int j = 0; j + 1 < ys.Count; j++)
            {
                if (ys[j] == ys[j + 1]) continue;
                bool inside = false;
                foreach (ScreenRect a in areas)
                    if (a.Left <= xs[i] && a.Right >= xs[i + 1] && a.Top <= ys[j] && a.Bottom >= ys[j + 1]) { inside = true; break; }
                if (!inside) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// The work area a window off the screen is pulled onto: the one it overlaps most; wholly off every one,
    /// the one the game window (<paramref name="game"/>, its client area) is on, so it comes back near the
    /// game; else the one nearest its middle.
    /// </summary>
    public static ScreenRect PickArea(ScreenRect r, IReadOnlyList<ScreenRect> areas, ScreenRect? game)
    {
        ScreenRect best = MostOverlap(r, areas, out long overlap);
        if (overlap > 0) return best;
        if (game is { IsEmpty: false } g)
        {
            ScreenRect onGame = MostOverlap(g, areas, out long gameOverlap);
            if (gameOverlap > 0) return onGame;
        }
        long cx = r.Left + (long)r.Width / 2, cy = r.Top + (long)r.Height / 2, bestDist = long.MaxValue;
        foreach (ScreenRect a in areas)
        {
            if (a.IsEmpty) continue;
            long dx = cx < a.Left ? a.Left - cx : cx >= a.Right ? cx - a.Right + 1 : 0;
            long dy = cy < a.Top ? a.Top - cy : cy >= a.Bottom ? cy - a.Bottom + 1 : 0;
            long dist = dx * dx + dy * dy;
            if (dist < bestDist) { bestDist = dist; best = a; }
        }
        return best;
    }

    private static ScreenRect MostOverlap(ScreenRect r, IReadOnlyList<ScreenRect> areas, out long overlap)
    {
        ScreenRect best = areas.Count > 0 ? areas[0] : default;
        overlap = 0;
        foreach (ScreenRect a in areas)
        {
            long ow = (long)Math.Min(r.Right, a.Right) - Math.Max(r.Left, a.Left);
            long oh = (long)Math.Min(r.Bottom, a.Bottom) - Math.Max(r.Top, a.Top);
            long o = ow > 0 && oh > 0 ? ow * oh : 0;
            if (o > overlap) { overlap = o; best = a; }
        }
        return best;
    }

    /// <summary>Where a window at <paramref name="r"/> is drawn on the screen: <see cref="ClampInside"/> on <see cref="PickArea"/>.</summary>
    public static (int Left, int Top) PullOnScreen(ScreenRect r, IReadOnlyList<ScreenRect> areas, ScreenRect? game)
    {
        int left = r.Left, top = r.Top;
        if (areas.Count > 0) ClampInside(ref left, ref top, r.Width, r.Height, PickArea(r, areas, game));
        return (left, top);
    }

    /// <summary>What a display change does to a pop-out: nothing, a pull onto the screen, or back to its home.</summary>
    internal enum DisplayStep { Stay, Pull, Home }

    /// <summary><see cref="AfterDisplayChange"/>'s answer: the step and where the window goes (its spot now for Stay).</summary>
    internal readonly record struct DisplayPlace(DisplayStep Step, int Left, int Top);

    /// <summary>
    /// A pop-out after a display change, from its home (<paramref name="homeLeft"/>, <paramref name="homeTop"/>),
    /// never from where it is drawn (<paramref name="left"/>, <paramref name="top"/>): a home that fits the screen
    /// is where it goes (Home, or Stay when it is there); one that doesn't is pulled onto a work area (Pull, or
    /// Stay when it is drawn there already). No monitor information: Stay.
    /// </summary>
    public static DisplayPlace AfterDisplayChange(int homeLeft, int homeTop, int left, int top, int width, int height,
        IReadOnlyList<ScreenRect> workAreas, ScreenRect? game)
    {
        if (workAreas.Count == 0) return new(DisplayStep.Stay, left, top);
        ScreenRect home = ScreenRect.FromSize(homeLeft, homeTop, Math.Max(1, width), Math.Max(1, height));
        if (FitsOnScreen(home, workAreas))
            return homeLeft == left && homeTop == top ? new(DisplayStep.Stay, left, top) : new(DisplayStep.Home, homeLeft, homeTop);
        (int x, int y) = PullOnScreen(home, workAreas, game);
        return x == left && y == top ? new(DisplayStep.Stay, left, top) : new(DisplayStep.Pull, x, y);
    }
}

/// <summary>
/// A pop-out's home on the desktop (screen px) versus where its window is: the spot it opened from or the
/// player dragged it to (saved in panel_state.txt), and whether the window is drawn somewhere else for now,
/// pulled onto the screen (2026-11-27, a monitor unplugged). Only a move by the player (a drag, a resize, a
/// gather) changes the home; a pull never does, and is never saved. Pure: tools/PanelLayoutTests. AC thread.
/// </summary>
internal sealed class PopOutHome
{
    public int Left { get; private set; }
    public int Top { get; private set; }

    /// <summary>A home has been set.</summary>
    public bool IsSet { get; private set; }

    /// <summary>The window is drawn away from its home (pulled onto the screen).</summary>
    public bool Pulled { get; private set; }

    /// <summary>The player's spot (a drag, a resize, a gather, or the spot it opened from): the home now, drawn there.</summary>
    public void Set(int left, int top)
    {
        Left = left;
        Top = top;
        IsSet = true;
        Pulled = false;
    }

    /// <summary>The window is drawn at (<paramref name="left"/>, <paramref name="top"/>) for now; the home stays.</summary>
    public void DrawnAt(int left, int top) => Pulled = IsSet && (left != Left || top != Top);

    /// <summary>
    /// The display changed: where the window at (<paramref name="left"/>, <paramref name="top"/>) goes
    /// (PopOutPlacement.AfterDisplayChange, from the home). With no home yet, the spot it is at is its home.
    /// </summary>
    public PopOutPlacement.DisplayPlace OnDisplayChange(int left, int top, int width, int height,
        IReadOnlyList<ScreenRect> workAreas, ScreenRect? game)
    {
        if (!IsSet) Set(left, top);
        PopOutPlacement.DisplayPlace p = PopOutPlacement.AfterDisplayChange(Left, Top, left, top, width, height, workAreas, game);
        DrawnAt(p.Left, p.Top);
        return p;
    }

    /// <summary>"(3850,12)" for the log.</summary>
    public string HomeXy => string.Create(CultureInfo.InvariantCulture, $"({Left},{Top})");
}
