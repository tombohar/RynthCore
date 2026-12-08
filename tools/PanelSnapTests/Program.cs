using System.Numerics;
using RynthCore.Engine.UI;

namespace PanelSnapTests;

// Offline tests for windows that snap together. See the csproj.
internal static class Program
{
    private static int _fails, _asserts;
    private static readonly Vector2 Screen = new(1000, 800);

    private static void Check(bool cond, string msg)
    {
        _asserts++;
        if (!cond) { _fails++; Console.WriteLine($"  [FAIL] {msg}"); }
    }
    private static void Eq<T>(T actual, T expected, string msg) =>
        Check(EqualityComparer<T>.Default.Equals(actual, expected), $"{msg}: expected '{expected}', got '{actual}'");
    private static Vector2 V(float x, float y) => new(x, y);
    private static SnapRect R(float x, float y, float w, float h) => new(V(x, y), V(w, h));

    private static int Main()
    {
        SnapSideBySide();
        SnapStacked();
        SnapScreenEdges();
        SnapNearestAndReach();
        Guides();
        TouchingSides();
        PlaceIsTouchingsInverse();
        GroupOnScreen();
        HomePlaceWithGroup();
        SavedText();
        Keys();
        Loops();
        Console.WriteLine();
        Console.WriteLine(_fails == 0 ? $"PASS ({_asserts} checks)" : $"FAIL ({_fails} of {_asserts} checks failed)");
        return _fails == 0 ? 0 : 1;
    }

    private static Vector2 Snap(Vector2 free, Vector2 size, params SnapRect[] targets) =>
        PanelSnapMath.Snap(free, size, targets, Screen, 10f, out _, out _);

    private static void SnapSideBySide()
    {
        Console.WriteLine("Side by side");
        SnapRect dash = R(100, 100, 200, 300);   // the dashboard
        Eq(Snap(V(305, 150), V(150, 100), dash), V(300, 150), "5 px right of the dashboard: its left edge goes to the dashboard's right");
        Eq(Snap(V(295, 150), V(150, 100), dash), V(300, 150), "5 px over the dashboard's right edge: out to it");
        Eq(Snap(V(-45, 150), V(150, 100), dash), V(-50, 150), "5 px left of the dashboard: its right edge goes to the dashboard's left");
        Eq(Snap(V(305, 104), V(150, 100), dash), V(300, 100), "beside it with the tops 4 px apart: the tops line up too");
        Eq(Snap(V(305, 296), V(150, 100), dash), V(300, 300), "beside it with the bottoms 4 px apart: the bottoms line up");
        Eq(Snap(V(305, 230), V(150, 100), dash), V(300, 230), "beside it, no edge near in y: y stays");
        Eq(Snap(V(305, 450), V(150, 100), dash), V(305, 450), "below the dashboard's bottom, not beside it: no side jump");
    }

    private static void SnapStacked()
    {
        Console.WriteLine("Stacked");
        SnapRect bar = R(100, 20, 400, 30);   // the toolbar
        Eq(Snap(V(105, 56), V(200, 300), bar), V(100, 50), "6 px under the bar, 5 px right of its left: under it, lined up left");
        Eq(Snap(V(304, 56), V(200, 300), bar), V(300, 50), "its right 4 px past the bar's right: lined up right");
        Eq(Snap(V(220, 56), V(200, 300), bar), V(220, 50), "under the bar, no edge near in x: only y jumps");
        Eq(Snap(V(105, -286), V(200, 300), bar), V(100, -280), "6 px above the bar: its bottom goes to the bar's top, lined up left");
        Eq(Snap(V(105, 75), V(200, 300), bar), V(105, 75), "25 px under the bar: out of reach, nothing moves");
    }

    private static void SnapScreenEdges()
    {
        Console.WriteLine("Screen edges");
        Eq(Snap(V(6, 300), V(100, 50)), V(0, 300), "6 px from the left edge: to it");
        Eq(Snap(V(895, 300), V(100, 50)), V(900, 300), "its right 5 px from the screen's right: to it");
        Eq(Snap(V(400, 4), V(100, 50)), V(400, 0), "4 px from the top: to it");
        Eq(Snap(V(400, 742), V(100, 50)), V(400, 750), "its bottom 8 px from the bottom: to it");
        Eq(PanelSnapMath.Snap(V(6, 4), V(100, 50), Array.Empty<SnapRect>(), V(0, 0), 10f, out _, out _), V(6, 4),
            "the display not known: no screen edges");
    }

    private static void SnapNearestAndReach()
    {
        Console.WriteLine("Nearest within reach");
        SnapRect a = R(100, 100, 200, 300), b = R(308, 100, 100, 300);
        // A 100-wide window at x 302: a's right edge is 2 px away (left edge to 300), b's left edge 6 px from its right edge (402 vs 408).
        Eq(Snap(V(302, 150), V(4, 100), a, b), V(300, 150), "two edges in reach: the nearer wins");
        Eq(Snap(V(311, 150), V(150, 100), R(100, 100, 200, 300)), V(311, 150), "11 px away with a 10 px reach: stays");
        Eq(Snap(V(310, 150), V(150, 100), R(100, 100, 200, 300)), V(300, 150), "10 px away: in reach");
        Eq(PanelSnapMath.Snap(V(305, 150), V(150, 100), new[] { R(100, 100, 200, 300) }, Screen, 0f, out _, out _), V(305, 150),
            "reach 0: nothing jumps");
        Eq(Snap(V(305, 150), V(150, 100)), V(305, 150), "no other windows, away from the edges: where the mouse took it");
    }

    private static void Guides()
    {
        Console.WriteLine("Guides");
        PanelSnapMath.Snap(V(305, 150), V(150, 100), new[] { R(100, 100, 200, 300) }, Screen, 10f, out SnapGuide? gx, out SnapGuide? gy);
        Check(gx is { Vertical: true, At: 300f }, $"a side jump draws a vertical line at the shared edge ({gx})");
        Check(gx is { From: 100f, To: 400f }, "the line spans both windows (100..400)");
        Check(gy == null, "no y jump: no horizontal line");
        PanelSnapMath.Snap(V(6, 4), V(100, 50), Array.Empty<SnapRect>(), Screen, 10f, out gx, out gy);
        Check(gx == null && gy == null, "the screen's edges draw no line");
        PanelSnapMath.Snap(V(105, 56), V(200, 300), new[] { R(100, 20, 400, 30) }, Screen, 10f, out gx, out gy);
        Check(gy is { Vertical: false, At: 50f, From: 100f, To: 500f }, $"under the bar: a horizontal line along the bar's bottom ({gy})");
        Check(gx is { Vertical: true, At: 100f }, "and a vertical one where the left edges line up");
    }

    private static void TouchingSides()
    {
        Console.WriteLine("Touching");
        SnapRect p = R(0, 100, 200, 80);
        Check(PanelSnapMath.Touching(R(200, 100, 100, 50), p, out SnapSide s, out float along, out float shared)
            && s == SnapSide.Right && along == 0 && shared == 50, $"flush right, tops level: Right, 0, 50 shared ({s}, {along}, {shared})");
        Check(PanelSnapMath.Touching(R(200.8f, 120, 100, 50), p, out s, out along, out _) && s == SnapSide.Right && along == 20,
            "0.8 px off (ImGui truncates): still touching, 20 down");
        Check(!PanelSnapMath.Touching(R(203, 120, 100, 50), p, out _, out _, out _), "3 px apart: not touching");
        Check(!PanelSnapMath.Touching(R(200, 175, 100, 50), p, out _, out _, out _), "only 5 px of edge shared: not linked");
        Check(!PanelSnapMath.Touching(R(200, 180, 100, 50), p, out _, out _, out _), "corner to corner: not linked");
        Check(PanelSnapMath.Touching(R(-100, 90, 100, 50), p, out s, out along, out _) && s == SnapSide.Left && along == -10,
            "flush left, 10 higher: Left, -10");
        Check(PanelSnapMath.Touching(R(50, 180, 100, 40), p, out s, out along, out shared) && s == SnapSide.Bottom && along == 50 && shared == 100,
            "under it: Bottom, 50 in, 100 shared");
        Check(PanelSnapMath.Touching(R(150, 60, 100, 40), p, out s, out along, out shared) && s == SnapSide.Top && along == 150 && shared == 50,
            "over it, hanging off the right: Top, 150 in, 50 shared");
        Check(!PanelSnapMath.Touching(R(50, 120, 100, 40), p, out _, out _, out _), "overlapping, no edge touching: not linked");
    }

    private static void PlaceIsTouchingsInverse()
    {
        Console.WriteLine("Place");
        SnapRect p = R(300, 200, 250, 120);
        foreach (SnapRect child in new[] { R(550, 230, 90, 60), R(160, 180, 140, 70), R(320, 320, 200, 50), R(280, 150, 120, 50) })
        {
            Check(PanelSnapMath.Touching(child, p, out SnapSide side, out float along, out _), $"{child} touches");
            Eq(PanelSnapMath.Place(side, along, p, child.Size), child.Pos, $"{side}: drawn back where it touched");
        }
        SnapRect moved = R(10, 40, 250, 120);
        Eq(PanelSnapMath.Place(SnapSide.Right, 30, moved, V(90, 60)), V(260, 70), "the parent moved: the window follows (right side)");
        Eq(PanelSnapMath.Place(SnapSide.Top, 20, moved, V(90, 60)), V(30, -20), "top side: above it by its own height");
        SnapRect grown = R(300, 200, 320, 120);
        Eq(PanelSnapMath.Place(SnapSide.Right, 30, grown, V(90, 60)), V(620, 230), "the parent grew wider: a window on its right moves out");
    }

    private static void GroupOnScreen()
    {
        Console.WriteLine("A group on the screen");
        foreach (var (pos, size, display) in new[] { (V(1301, 811), V(299, 89), V(1600, 900)), (V(1700, -5), V(100, 50), V(1600, 900)),
                     (V(50, 50), V(2000, 1000), V(1600, 900)), (V(1301, 811), V(299, 89), V(0, 0)) })
            Eq(PanelSnapMath.OnScreen(pos, size, display, Vector2.Zero, Vector2.Zero), HomePlace.OnScreen(pos, size, display),
                $"no group: as before ({pos}, {size}, {display})");
        // The bar at the top with the 400-high dashboard under it.
        Eq(PanelSnapMath.OnScreen(V(50, 5), V(300, 30), Screen, V(0, 0), V(0, 400)), V(50, 5), "the group fits: unchanged");
        Eq(PanelSnapMath.OnScreen(V(50, 500), V(300, 30), Screen, V(0, 0), V(0, 400)), V(50, 370), "the dashboard would hang off the bottom: the group comes up");
        Eq(PanelSnapMath.OnScreen(V(50, 5), V(300, 30), V(1000, 400), V(0, 0), V(0, 400)), V(50, 0), "taller than the screen: its top edge wins");
        Eq(PanelSnapMath.OnScreen(V(100, 50), V(300, 30), Screen, V(200, 0), V(0, 0)), V(200, 50), "a window 200 wide on its left: kept on the screen");
        Eq(PanelSnapMath.OnScreen(V(900, 50), V(300, 30), Screen, V(0, 0), V(150, 0)), V(550, 50), "a window 150 wide on its right: pulled in");
    }

    private static void HomePlaceWithGroup()
    {
        Console.WriteLine("HomePlace with a group");
        var p = new HomePlace();
        p.Set(V(50, 5), V(300, 30), Screen);
        Check(!p.Fit(V(300, 30), Screen, V(0, 0), V(0, 400)), "a group that fits: drawn where it was");
        Eq(p.Drawn, V(50, 5), "at its home");
        Check(p.Fit(V(300, 30), V(1000, 400), V(0, 0), V(0, 400)), "the screen got shorter: drawn again");
        Eq(p.Drawn, V(50, 0), "the group pulled up as far as it goes");
        Eq(p.Home, V(50, 5), "the home kept");
        p.MoveTo(V(60, 100), V(300, 30), V(1000, 400));
        Eq(p.Drawn, V(60, 0), "a move keeps the group's reach");
        Check(p.Fit(V(300, 30), V(1000, 400), V(0, 0), V(0, 0)), "the dashboard closed: drawn again");
        Eq(p.Drawn, V(60, 100), "back at its home");
        Check(!p.Fit(V(300, 30), V(1000, 400)), "the two-argument fit is a fit with no group");
    }

    private static void SavedText()
    {
        Console.WriteLine("Saved text");
        string t = PanelSnapMath.Format("RynthAi", SnapSide.Bottom, 12.5f);
        Eq(t, "RynthAi|Bottom|12.5", "format");
        Check(PanelSnapMath.TryParse(t, out string parent, out SnapSide side, out float along) && parent == "RynthAi" && side == SnapSide.Bottom && along == 12.5f, "read back");
        Check(PanelSnapMath.TryParse("Chat 2|left|-30", out parent, out side, out along) && parent == "Chat 2" && side == SnapSide.Left && along == -30,
            "a key with a space, the side in lower case, a negative offset");
        Check(PanelSnapMath.TryParse("__bar|Right|0", out parent, out _, out _) && parent == "__bar", "the bar as a parent");
        foreach (string bad in new[] { "", "x", "RynthAi|Bottom", "RynthAi|Up|3", "RynthAi|Right|NaN", "|Right|3", "RynthAi|Right|", "A=B|Right|3",
                     "RynthAi|Right|1e9", "RynthAi|7|3" })
            Check(!PanelSnapMath.TryParse(bad, out _, out _, out _), $"'{bad}' is not read");
        Eq(PanelSnapMath.Format("A", SnapSide.Top, 1f / 3f), "A|Top|0.33", "two decimals");
    }

    private static void Keys()
    {
        Console.WriteLine("Keys");
        Check(PanelSnapMath.SavableKey("RynthAi") && PanelSnapMath.SavableKey("Chat 2") && PanelSnapMath.SavableKey("__bar"), "ordinary keys");
        foreach (string bad in new[] { "", "a=b", "a|b", "a\nb", " lead", "trail ", new string('x', 201) })
            Check(!PanelSnapMath.SavableKey(bad), $"'{bad.Replace("\n", "\\n")}' can't be saved");
    }

    private static void Loops()
    {
        Console.WriteLine("Loops");
        var parents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Settings"] = "RynthAi", ["Nav"] = "Settings", ["RynthAi"] = "__bar" };
        string? Of(string k) => parents.TryGetValue(k, out string? p) ? p : null;
        Check(PanelSnapMath.WouldLoop("RynthAi", "Nav", Of), "RynthAi to Nav (Nav follows Settings, which follows RynthAi): a loop");
        Check(PanelSnapMath.WouldLoop("rynthai", "NAV", Of), "keys compared without case");
        Check(PanelSnapMath.WouldLoop("Meta", "Meta", Of), "a window to itself: a loop");
        Check(!PanelSnapMath.WouldLoop("Meta", "Nav", Of), "Meta to Nav: fine");
        Check(!PanelSnapMath.WouldLoop("Nav", "__bar", Of), "Nav to the bar: fine");
        var ring = new Dictionary<string, string> { ["A"] = "B", ["B"] = "A" };
        Check(PanelSnapMath.WouldLoop("C", "A", k => ring.TryGetValue(k, out string? p) ? p : null), "a broken file's ring: refused rather than added to");
    }
}
