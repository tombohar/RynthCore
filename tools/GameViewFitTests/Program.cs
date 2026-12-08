using P = RynthCore.Engine.D3D9.GameViewFitPolicy;

namespace GameViewFitTests;

/// <summary>The 3D view fit's rules (GameViewFitPolicy).</summary>
internal static class Program
{
    private static int _checks, _failed;
    private static string _case = "";

    private static int Main()
    {
        ShortMeansTopLeftAndSmaller();
        WaitsForTheHoldThenFits();
        RetriesThenGivesUp();
        AFittedViewEndsTheRun();
        BusyOnlyRestartsTheWait();
        LeavingTheWorldForgetsEverything();
        ANewFrameSizeStartsAfresh();
        LayoutLineAndCommand();

        Console.WriteLine(_failed == 0 ? $"PASS ({_checks} assertions)" : $"FAIL ({_failed} of {_checks} assertions)");
        return _failed == 0 ? 0 : 1;
    }

    private static void Case(string name) { _case = name; Console.WriteLine("ok   " + name); }

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine($"FAIL {_case}: {what}");
    }

    // One sample, short at 1920x1080 unless said otherwise.
    private static P.Step Short(P.State s, long t, int w = 1920, int h = 1080) =>
        P.Next(s, t, inWorld: true, busy: false, isShort: true, w, h);

    private static void ShortMeansTopLeftAndSmaller()
    {
        Case("short = AC's view at the top-left, smaller than the frame");
        // The client that had it (2026-12-04): 800x600 at (0,0) in 1920x1080.
        Check(P.IsShort(0, 0, 800, 600, 1920, 1080), "800x600 in 1920x1080 is short");
        Check(P.IsShort(0, 0, 1600, 900, 1920, 1080), "1600x900 (UI-Default.txt's SBOX) is short");
        Check(!P.IsShort(0, 0, 1920, 1080, 1920, 1080), "the full frame is not");
        Check(!P.IsShort(0, 0, 1914, 1074, 1920, 1080), "within the slack is not");
        Check(P.IsShort(0, 0, 1920, 1080, 1920, 1200), "short on one side only is");
        // R-20261206-183440-489f: sizes the player dragged the view to are theirs.
        Check(!P.IsShort(0, 0, 1615, 953, 1920, 1080), "a dragged 1615x953 is the player's");
        Check(!P.IsShort(0, 0, 1612, 1080, 1920, 1080), "a dragged 1612x1080 is the player's");
        Check(!P.IsShort(0, 0, 1920, 1070, 1920, 1080), "a few rows short (dragged) is the player's");
        Check(P.IsShort(0, 0, 1024, 768, 2560, 1440), "1024x768 in 2560x1440 is a dropped mode");
        Check(!P.IsShort(40, 60, 200, 300, 1920, 1080), "a view elsewhere (a paperdoll) is not AC's 3D view");
        Check(!P.IsShort(0, 0, 2560, 1440, 1920, 1080), "a view bigger than the frame is not ours to fit");
        Check(!P.IsShort(0, 0, 0, 0, 1920, 1080), "no view is not short");
        Check(!P.IsShort(0, 0, 300, 200, 320, 240), "a frame under 640x480 is left alone");
    }

    private static void WaitsForTheHoldThenFits()
    {
        Case("waits the hold, then fits once");
        var s = new P.State();
        Check(Short(s, 1_000) == P.Step.Wait, "first short sample starts the wait");
        Check(Short(s, 1_000 + P.HoldMs - 1) == P.Step.Wait, "still waiting just before the hold");
        Check(Short(s, 1_000 + P.HoldMs) == P.Step.Fit, "fits at the hold");
        Check(s.Tries == 1, "one try counted");
        Check(Short(s, 1_000 + P.HoldMs + 500) == P.Step.Wait, "no second try at once");
    }

    private static void RetriesThenGivesUp()
    {
        Case("tries again after the retry gap, gives up after the last");
        var s = new P.State();
        long t = 0;
        Short(s, t);
        t += P.HoldMs;
        Check(Short(s, t) == P.Step.Fit, "try 1");
        Check(Short(s, t + P.RetryMs - 1) == P.Step.Wait, "not before the retry gap");
        t += P.RetryMs;
        Check(Short(s, t) == P.Step.Fit, "try 2");
        t += P.RetryMs;
        Check(Short(s, t) == P.Step.Fit, "try 3");
        t += P.RetryMs;
        Check(Short(s, t) == P.Step.GiveUp, "gives up after MaxTries");
        Check(Short(s, t + P.RetryMs * 10) == P.Step.Wait, "and stays quiet");
    }

    private static void AFittedViewEndsTheRun()
    {
        Case("a fitted view ends the run; a later drop is fitted again");
        var s = new P.State();
        Short(s, 0);
        Check(Short(s, P.HoldMs) == P.Step.Fit, "fit");
        Check(P.Next(s, P.HoldMs + 500, true, false, isShort: false, 1920, 1080) == P.Step.Wait, "full again");
        Check(s.Tries == 0 && s.ShortSinceMs < 0, "the run is over");
        long t = P.HoldMs + 60_000;
        Check(Short(s, t) == P.Step.Wait, "a later drop waits the hold again");
        Check(Short(s, t + P.HoldMs) == P.Step.Fit, "and is fitted");
    }

    private static void BusyOnlyRestartsTheWait()
    {
        Case("portal space restarts the wait, keeps the tries");
        var s = new P.State();
        Short(s, 0);
        Check(Short(s, P.HoldMs) == P.Step.Fit, "try 1");
        Check(P.Next(s, P.HoldMs + 100, true, busy: true, isShort: false, 0, 0) == P.Step.Wait, "busy waits");
        Check(s.Tries == 1, "tries kept through portal space");
        long t = P.HoldMs + P.RetryMs;
        Check(Short(s, t) == P.Step.Wait, "the wait starts over after it");
        Check(Short(s, t + P.HoldMs) == P.Step.Fit, "try 2 after a full hold");
        Check(s.Tries == 2, "counted on from 1");
    }

    private static void LeavingTheWorldForgetsEverything()
    {
        Case("leaving the world forgets the tries and the give-up");
        var s = new P.State();
        long t = 0;
        Short(s, t);
        for (int i = 0; i < P.MaxTries; i++) { t += P.RetryMs + P.HoldMs; Short(s, t); }
        t += P.RetryMs;
        Short(s, t);
        Check(s.GaveUp, "gave up");
        Check(P.Next(s, t + 1, inWorld: false, busy: false, isShort: false, 0, 0) == P.Step.Wait, "logged out");
        Check(!s.GaveUp && s.Tries == 0 && s.FrameW == 0, "all forgotten");
        Short(s, t + 2);
        Check(Short(s, t + 2 + P.HoldMs) == P.Step.Fit, "the next login fits again");
    }

    private static void ANewFrameSizeStartsAfresh()
    {
        Case("a new frame size starts the tries afresh");
        var s = new P.State();
        long t = 0;
        Short(s, t);
        for (int i = 0; i < P.MaxTries; i++) { t += P.RetryMs + P.HoldMs; Short(s, t); }
        t += P.RetryMs;
        Check(Short(s, t) == P.Step.GiveUp, "gave up at 1920x1080");
        Check(Short(s, t + 500, 2560, 1440) == P.Step.Wait, "2560x1440 is not given up");
        Check(s.Tries == 0 && !s.GaveUp, "tries reset for the new size");
        Check(Short(s, t + 500 + P.HoldMs, 2560, 1440) == P.Step.Fit, "and is fitted");
    }

    private static void LayoutLineAndCommand()
    {
        Case("the layout line and the command");
        // AC's parser: sscanf("%s X:%d Y: %d W: %d H: %d"), like the lines in UI-Default.txt.
        Check(P.LayoutText(1920, 1080) == "<SBOX> X:0 Y: 0 W: 1920 H: 1080\r\n", "SBOX line at the frame size");
        Check(P.LayoutText(2560, 1440).Contains("W: 2560 H: 1440"), "any size");
        Check(P.Command == "@loadui rynthfit", "the @loadui command");
        Check(P.LayoutName.Length <= 16, "AC refuses a name over 16 characters");
    }
}
