using RynthCore.Engine.Compatibility;

namespace AutoLoginTests;

/// <summary>
/// The char-select auto-login pacing (AutoLoginPacer): first try, waiting on a try that is
/// being answered, quick retries after a turned-down login, clicking the list after calls
/// that went nowhere, the "really in the world" rule and the list's row positions.
/// </summary>
internal static class Program
{
    private static int _checks, _failed;

    private static int Main()
    {
        FirstTickCalls();
        WaitsWhileTheCallIsAnswered();
        SilentCallsAgainThenClicks();
        SilentWithoutARowNeverClicks();
        TurnedDownRetriesQuickly();
        TurnedDownPausesDouble();
        ClicksFromTheFifthTurnDown();
        TurnDownWithoutARowKeepsCalling();
        WaitStepIsNotRecorded();
        ResetStartsOver();
        SettledInWorld();
        RowPositions();

        Console.WriteLine($"{_checks} checks, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine("FAIL: " + what);
    }

    private static void Same<T>(T expected, T actual, string what) =>
        Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: expected {expected}, got {actual}");

    private static void FirstTickCalls()
    {
        var p = new AutoLoginPacer();
        Same(AutoLoginStep.CallLogOn, p.Next(0, 0, canClick: true), "first tick at char-select");
        Same(AutoLoginStep.CallLogOn, p.Next(0, 7, canClick: false), "first tick, any world count, no row");
        Same(0, p.Attempts, "nothing recorded before Record");
    }

    // The common case: one call, the client goes into the world within a second. The poll
    // must not call again while the answer is on its way (the old poll did every 600 ms).
    private static void WaitsWhileTheCallIsAnswered()
    {
        var p = new AutoLoginPacer();
        p.Record(AutoLoginStep.CallLogOn, 1_000, 0);
        for (long t = 1_600; t < 1_000 + AutoLoginPacer.SilentWaitMs; t += 600)
            Same(AutoLoginStep.Wait, p.Next(t, 0, canClick: true), $"no screen change yet at +{t - 1_000} ms");
        Same(1, p.Attempts, "one try");
    }

    private static void SilentCallsAgainThenClicks()
    {
        var p = new AutoLoginPacer();
        p.Record(AutoLoginStep.CallLogOn, 0, 0);
        Same(AutoLoginStep.CallLogOn, p.Next(5_000, 0, canClick: true), "one call with no effect: call again");
        p.Record(AutoLoginStep.CallLogOn, 5_000, 0);
        Same(AutoLoginStep.Wait, p.Next(9_999, 0, canClick: true), "second call still being answered");
        Same(AutoLoginStep.Click, p.Next(10_000, 0, canClick: true), "two calls with no effect: click");
        p.Record(AutoLoginStep.Click, 10_000, 0);
        Same(AutoLoginStep.CallLogOn, p.Next(15_000, 0, canClick: true), "a click with no effect: call again");
        p.Record(AutoLoginStep.CallLogOn, 15_000, 0);
        Same(AutoLoginStep.Click, p.Next(20_000, 0, canClick: true), "then click again");
        Same(0, p.TurnDowns, "nothing was turned down");
    }

    private static void SilentWithoutARowNeverClicks()
    {
        var p = new AutoLoginPacer();
        long t = 0;
        for (int i = 0; i < 6; i++)
        {
            Same(AutoLoginStep.CallLogOn, p.Next(t, 0, canClick: false), $"no row known, try {i + 1}");
            p.Record(AutoLoginStep.CallLogOn, t, 0);
            t += AutoLoginPacer.SilentWaitMs;
        }
    }

    // The PC's slow logins: World for ~110 ms, back at char-select, 3-4 times, then in.
    private static void TurnedDownRetriesQuickly()
    {
        var p = new AutoLoginPacer();
        p.Record(AutoLoginStep.CallLogOn, 1_000, 0);
        // World entered (count 1) and dropped back; the poll sees char-select at 1600.
        Same(AutoLoginStep.Wait, p.Next(1_600, 1, canClick: true), "first sight of the turn-down: pause");
        Same(AutoLoginStep.Wait, p.Next(2_199, 1, canClick: true), "pause runs 0.6 s");
        Same(AutoLoginStep.CallLogOn, p.Next(2_200, 1, canClick: true), "0.6 s after the turn-down: call");
        p.Record(AutoLoginStep.CallLogOn, 2_200, 1);
        Same(1, p.TurnDowns, "one turned down");
        Same(2, p.Attempts, "two tries");
        Same(AutoLoginStep.Wait, p.Next(2_800, 1, canClick: true), "second call being answered");
        Same(AutoLoginStep.Wait, p.Next(2_800, 2, canClick: true), "second turn-down seen");
        Same(AutoLoginStep.Wait, p.Next(3_999, 2, canClick: true), "second pause runs 1.2 s");
        Same(AutoLoginStep.CallLogOn, p.Next(4_000, 2, canClick: true), "1.2 s after the second turn-down: call");
    }

    private static void TurnedDownPausesDouble()
    {
        Same(600, AutoLoginPacer.TurnedDownRetryMs(0), "pause before any turn-down");
        Same(600, AutoLoginPacer.TurnedDownRetryMs(1), "pause after 1");
        Same(1_200, AutoLoginPacer.TurnedDownRetryMs(2), "pause after 2");
        Same(2_400, AutoLoginPacer.TurnedDownRetryMs(3), "pause after 3");
        Same(4_800, AutoLoginPacer.TurnedDownRetryMs(4), "pause after 4");
        Same(9_600, AutoLoginPacer.TurnedDownRetryMs(5), "pause after 5");
        Same(10_000, AutoLoginPacer.TurnedDownRetryMs(6), "pause after 6 is capped");
        Same(10_000, AutoLoginPacer.TurnedDownRetryMs(500), "huge count stays capped");
    }

    // Raajik's Wine case: every call turned down. From the 5th turn-down on, every other try clicks.
    private static void ClicksFromTheFifthTurnDown()
    {
        var p = new AutoLoginPacer();
        long t = 0;
        int world = 0;
        p.Record(AutoLoginStep.CallLogOn, t, world);
        var steps = new List<AutoLoginStep>();
        for (int i = 0; i < 8; i++)
        {
            world++;                       // this try reached World and dropped back
            t += 100;
            AutoLoginStep s;
            while ((s = p.Next(t, world, canClick: true)) == AutoLoginStep.Wait)
                t += 100;
            steps.Add(s);
            p.Record(s, t, world);
        }
        // Turn-downs 1-4 -> calls; 5 -> click; 6 (the click turned down) -> call; 7 -> click; 8 -> call.
        AutoLoginStep[] expected =
        [
            AutoLoginStep.CallLogOn, AutoLoginStep.CallLogOn, AutoLoginStep.CallLogOn, AutoLoginStep.CallLogOn,
            AutoLoginStep.Click, AutoLoginStep.CallLogOn, AutoLoginStep.Click, AutoLoginStep.CallLogOn,
        ];
        Same(string.Join(",", expected), string.Join(",", steps), "steps after each turn-down");
        Same(8, p.TurnDowns, "eight turned down");
        Same(9, p.Attempts, "nine tries");
    }

    private static void TurnDownWithoutARowKeepsCalling()
    {
        var p = new AutoLoginPacer();
        long t = 0;
        int world = 0;
        p.Record(AutoLoginStep.CallLogOn, t, world);
        for (int i = 0; i < 7; i++)
        {
            world++;
            t += 100;
            AutoLoginStep s;
            while ((s = p.Next(t, world, canClick: false)) == AutoLoginStep.Wait)
                t += 100;
            Same(AutoLoginStep.CallLogOn, s, $"turn-down {i + 1} with no row known");
            p.Record(s, t, world);
        }
    }

    private static void WaitStepIsNotRecorded()
    {
        var p = new AutoLoginPacer();
        p.Record(AutoLoginStep.Wait, 0, 0);
        Same(0, p.Attempts, "Wait isn't an attempt");
        Same(AutoLoginStep.Wait, p.Last, "nothing tried yet");
        Same(AutoLoginStep.CallLogOn, p.Next(0, 0, canClick: true), "still the first call");
    }

    private static void ResetStartsOver()
    {
        var p = new AutoLoginPacer();
        p.Record(AutoLoginStep.CallLogOn, 0, 0);
        p.Record(AutoLoginStep.CallLogOn, 1_000, 1);
        p.Reset();
        Same(0, p.Attempts, "attempts cleared");
        Same(0, p.TurnDowns, "turn-downs cleared");
        Same(AutoLoginStep.CallLogOn, p.Next(1_100, 5, canClick: true), "calls at once after a reset");
    }

    private static void SettledInWorld()
    {
        Check(AutoLoginPacer.IsSettledInWorld(true, false, 10_000, 9_999), "LoginComplete counts at once");
        Check(!AutoLoginPacer.IsSettledInWorld(false, false, 10_000, 1), "not in World mode");
        Check(AutoLoginPacer.IsSettledInWorld(false, true, 10_000, 0), "no screen tracking: World mode counts");
        Check(!AutoLoginPacer.IsSettledInWorld(false, true, 10_000, 9_890), "World up 110 ms (a turn-down) doesn't count");
        Check(!AutoLoginPacer.IsSettledInWorld(false, true, 10_000, 8_501), "World up 1.499 s doesn't count yet");
        Check(AutoLoginPacer.IsSettledInWorld(false, true, 10_000, 8_500), "World up 1.5 s counts");
    }

    private static void RowPositions()
    {
        Same(222, AutoLoginPacer.CharacterRowY(0), "first row centre");
        Same(249, AutoLoginPacer.CharacterRowY(1), "second row centre (measured in PR 5)");
        Check(AutoLoginPacer.CharacterRowY(11) < AutoLoginPacer.CharacterListBottom, "last row inside the box");
        Check(AutoLoginPacer.CharacterRowY(11) > AutoLoginPacer.CharacterRowY(10), "rows go down");
        Check(!AutoLoginPacer.IsClickableRow(-1), "unknown row");
        Check(AutoLoginPacer.IsClickableRow(0), "row 0");
        Check(AutoLoginPacer.IsClickableRow(11), "row 11");
        Check(!AutoLoginPacer.IsClickableRow(12), "row 12 is outside the box");
    }
}
