// ============================================================================
//  RynthCore.Engine - UI/PanelPlacement.cs
//  Where a docked window is drawn versus where it belongs (2026-11-12, "a few
//  of the panels still move around on reload and login (shortcuts, our own
//  toolbar)").
//
//  A docked panel (ImGuiPanelHost) and the toolbar (ImGuiBar) each keep a home:
//  the spot read from panel_state.txt, or the one the player dragged it to (or
//  a script / face asked for). It is drawn at its home pulled onto the screen:
//  [0, display - size] on each axis, the home itself while the display is not
//  known. The pull is worked out again whenever the window's size or the
//  display changes, always from the home, so it lets go as soon as the window
//  fits again: a fit-height plugin window (the Shortcuts bar) that comes up one
//  frame at its saved, taller height, or one whose content is a line long until
//  the game's slots are read, or a client smaller than the place for a moment,
//  only moves the window while it lasts. The home is what is saved: a pull on
//  screen is never written over the saved spot.
//
//  Before, the open's save wrote the pulled-in spot (ImGuiPanelHost.Apply ->
//  Persist(entry.Pos)), a later size change was never undone (only a display
//  change re-applied the saved spot), and the toolbar's pull on screen stayed
//  for the session and was saved by the next size step (its _sizeWatch), so a
//  window near the right or bottom edge came back further in after the next
//  reload or login.
//
//  Pure (no ImGui, no files): tools/PanelLayoutTests. One instance per window,
//  AC's render thread.
// ============================================================================

using System;
using System.Globalization;
using System.Numerics;

namespace RynthCore.Engine.UI;

internal sealed class HomePlace
{
    private Vector2 _size, _display;
    // A window other windows are snapped to (ImGui/PanelSnap): how far its group reaches left of / above it
    // and right of / below it, so the whole group is pulled onto the screen, not only this window.
    private Vector2 _lead, _trail;

    /// <summary>The window's own spot (client px): saved, the player's, or asked for. Never a pull on screen.</summary>
    public Vector2 Home { get; private set; }

    /// <summary>Where it is drawn (client px): the home, pulled onto the screen.</summary>
    public Vector2 Drawn { get; private set; }

    /// <summary>A home has been set (a window never placed has none).</summary>
    public bool IsSet { get; private set; }

    /// <summary>Drawn somewhere else than its home (pulled onto the screen).</summary>
    public bool Pulled => IsSet && Drawn != Home;

    /// <summary>The home, and where that draws for <paramref name="size"/> on <paramref name="display"/>.</summary>
    public void Set(Vector2 home, Vector2 size, Vector2 display)
    {
        Home = home;
        IsSet = true;
        _size = size;
        _display = display;
        Drawn = PanelSnapMath.OnScreen(home, size, display, _lead, _trail);
    }

    /// <summary>
    /// The window's size or the display changed (or not): drawn from the home again. True when where it
    /// draws changed. Cheap when neither changed. Without a home: nothing.
    /// </summary>
    public bool Fit(Vector2 size, Vector2 display) => Fit(size, display, Vector2.Zero, Vector2.Zero);

    /// <summary>
    /// <see cref="Fit(Vector2, Vector2)"/> for a window windows are snapped to: its group reaches <paramref name="lead"/>
    /// px left of / above it and <paramref name="trail"/> px right of / below it, and the whole group is pulled onto
    /// the screen (UI/PanelSnapMath.OnScreen). Kept for <see cref="MoveTo"/>.
    /// </summary>
    public bool Fit(Vector2 size, Vector2 display, Vector2 lead, Vector2 trail)
    {
        if (!IsSet || (size == _size && display == _display && lead == _lead && trail == _trail)) return false;
        _size = size;
        _display = display;
        _lead = lead;
        _trail = trail;
        Vector2 next = PanelSnapMath.OnScreen(Home, size, display, lead, trail);
        if (next == Drawn) return false;
        Drawn = next;
        return true;
    }

    /// <summary>The player (or a script, a face) put the window at <paramref name="pos"/>: that is its home now.</summary>
    public void MoveTo(Vector2 pos, Vector2 size, Vector2 display) => Set(pos, size, display);

    /// <summary>
    /// Client px: <paramref name="pos"/> pulled into [0, display - size] on each axis (0 when the window is
    /// bigger than the display); <paramref name="pos"/> itself while the display is not known (1 px or less).
    /// </summary>
    public static Vector2 OnScreen(Vector2 pos, Vector2 size, Vector2 display)
    {
        if (display.X <= 1 || display.Y <= 1) return pos;
        return new Vector2(
            Math.Clamp(pos.X, 0, Math.Max(0, display.X - size.X)),
            Math.Clamp(pos.Y, 0, Math.Max(0, display.Y - size.Y)));
    }

    /// <summary>
    /// The size a window opens at when its panel once had another default, <paramref name="former"/>:
    /// the saved one, unless nothing is saved or what is saved is that former default (opening a panel
    /// saves its size, so everyone who opened it has it saved without ever choosing it). Then
    /// <paramref name="first"/>, no bigger than <paramref name="display"/> once that is known. All in
    /// one unit (the panel specs' logical one).
    /// </summary>
    public static Vector2 OpeningSize(Vector2 saved, Vector2 first, Vector2 former, Vector2 display)
    {
        // A pixel or two off: a size saved through a display scale does not always come back exact.
        bool never = saved.X <= 0 || saved.Y <= 0 || (MathF.Abs(saved.X - former.X) <= 2 && MathF.Abs(saved.Y - former.Y) <= 2);
        if (!never) return saved;
        return display.X <= 1 || display.Y <= 1 ? first : Vector2.Min(first, display);
    }

    /// <summary>Within half a pixel on both axes (ImGui truncates window positions).</summary>
    public static bool Near(Vector2 a, Vector2 b) => MathF.Abs(a.X - b.X) <= 0.5f && MathF.Abs(a.Y - b.Y) <= 0.5f;

    /// <summary>"(1301,811)" for the log.</summary>
    public static string Xy(Vector2 v) =>
        "(" + v.X.ToString("0", CultureInfo.InvariantCulture) + "," + v.Y.ToString("0", CultureInfo.InvariantCulture) + ")";

    /// <summary>"299x89" for the log.</summary>
    public static string Wh(Vector2 v) =>
        v.X.ToString("0", CultureInfo.InvariantCulture) + "x" + v.Y.ToString("0", CultureInfo.InvariantCulture);

    /// <summary>
    /// The load line (one per window per placement): where it draws and why. <paramref name="source"/>: where
    /// the home came from ("the saved row", "its first-open corner", ...).
    /// </summary>
    public string Describe(string what, string source)
    {
        string size = _size.X > 0 && _size.Y > 0 ? " " + Wh(_size) : string.Empty;
        string where = $"{what} placed at {Xy(Drawn)}{size} from {source} {Xy(Home)}";
        if (_display.X <= 1 || _display.Y <= 1) return where + "; the display size isn't known yet: drawn at its home.";
        string display = Wh(_display);
        return Pulled
            ? where + $"; pulled onto the {display} display (its home is kept and saved; it goes back when it fits)."
            : where + $" on the {display} display: as saved.";
    }

    /// <summary>The line when a size or display change pulls the window off its home (once per window per load).</summary>
    public string DescribePull(string what) =>
        $"{what} pulled onto the screen at {Xy(Drawn)}: its home {Xy(Home)} at {Wh(_size)} doesn't fit the {Wh(_display)} display. Not saved; it goes back when it fits.";
}
