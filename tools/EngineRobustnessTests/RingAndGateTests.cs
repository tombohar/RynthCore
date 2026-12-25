using System.Text.RegularExpressions;
using RynthCore.Engine;
using RynthCore.Engine.Compatibility;
using RynthCore.Install;

namespace EngineRobustnessTests;

/// <summary>Checks for the action ring, the mutator gate, appraisal retention, the dump rules and the cast slot.</summary>
internal static partial class Program
{
    private static void RunRingAndGateTests()
    {
        RingTakesAStopWhenFullOfStarts();
        GestureDeferWaitsForAPlayingMotion();
        GestureDeferStopsWaitingOnAStuckMotion();
        GestureDeferHeldTimeIsNotLateness();
        GestureDeferStopsWaitingOnABusyListWithNoSwing();
        GestureDeferSeesSwingsWhileTheRingIsEmpty();
        MotionQueueWatchLogsABusyList();
        SwingHoldWaitsForThePendingSwing();
        RingRefusesStartsDuringATransition();
        RingStopRunsFirstAfterTheWindow();
        CancelGoesAtOnceAndTakesBackQueuedAttacks();
        CastStopFindsAnOutOfOrderStop();

        GateTruthTable();
        GateCallSitesAllUseTheSameShape();

        RequestIdNeverMergesIntoAHeldEntry();

        ReleasedDataKeptSoRecreateSkips();
        ReleasedDataStaleOnLongAbsenceIsDroppedAtRecreate();
        DumpBudgetRules();
        ReleasedDataExpiresAndServerDeleteEvicts();

        TeleportMessageStartsTheWindow();

        OutOfMemoryBoxMatchesOnlyAcsBox();
        LauncherHoldsTheKillDuringADump();

        // The cast slot, the dump hold cap and the crash exits
        CastRefusedDuringATransition();
        RingPeekAtWalksWithoutRemoving();
        EnqueueCastPassesTheTransitionState();
        LauncherDumpHoldIsCapped();
        CrashExitExcludesExitMinusOne();
        CrashExitPathsFlushTheCrashLog();
    }

    // ---- the action ring (the real ActionRing, the one AcMainThreadQueue uses) --------

    private readonly record struct Act(string What, long At, bool Teardown);

    // ---- the gesture defer (GestureDeferRule, R-20261123-152528-b02d) --------------------

    private static void GestureDeferWaitsForAPlayingMotion()
    {
        _case = "gesture defer";
        var r = new GestureDeferRule(2_500);
        Check(!r.Defer(0, 1_000, out _), "an empty motion list: nothing waits");
        Check(r.Defer(0x100, 1_000, out _), "a motion in flight: the ring waits");
        Check(r.Defer(0x100, 3_400, out _), "2.4 s on it: still waiting");
        // Swing after swing: a new motion at the head each time keeps the waits, capped as before.
        Check(r.Defer(0x200, 3_450, out bool w1) && !w1, "the next swing: still waiting, not stuck");
        Check(!r.Defer(0x300, 3_502, out bool w2) && !w2, "the wait is 2.5 s at most: then the ring runs (not stuck)");
        Check(r.Defer(0x400, 3_503, out _), "and a new wait starts");
        r.RingEmptied(3_600);
        Check(r.Defer(0x500, 7_000, out _), "after the ring emptied, a full wait again");
    }

    private static void GestureDeferStopsWaitingOnAStuckMotion()
    {
        _case = "gesture defer stuck";
        var r = new GestureDeferRule(2_500);
        Check(r.Defer(0x100, 10_000, out _), "a motion at the head: the ring waits");
        Check(r.Defer(0x100, 12_400, out bool w1) && !w1, "2.4 s on the same motion: still waiting");
        Check(!r.Defer(0x100, 12_501, out bool w2) && w2 && r.Wedged, "the same motion there past 2.5 s: taken as stuck (logged once), the ring runs");
        int waits = 0;
        bool again = false;
        for (long t = 12_600; t < 20_000; t += 33)
        {
            if (r.Defer(0x100, t, out bool w)) waits++;
            again |= w;
        }
        Check(waits == 0 && !again, $"while it stays stuck the ring never waits on it (was a 2.5 s wait each time; {waits} waits)");
        Check(r.Defer(0x200, 20_000, out _) && !r.Wedged, "a new motion at the head: waited on again");
        Check(!r.Defer(0, 20_100, out _) && !r.Wedged, "an empty list clears it");
        Check(r.Defer(0x200, 20_200, out _), "the same pointer coming back after an empty read is a new motion");
    }

    // R-20261211-215744-dd10: the list stayed non-empty after the fight with no swing, its head
    // changing on every burst the ring sent, so it waited 2.5 s at a time for 77 s.
    private static void GestureDeferStopsWaitingOnABusyListWithNoSwing()
    {
        _case = "gesture defer busy, no swing";
        var r = new GestureDeferRule(2_500);
        // The fight: swing after swing, the attack flag set now and then. The old waits hold.
        nint head = 0x100;
        int fightWaits = 0;
        long last = 0;
        for (long t = 0; t < 30_000; t += 33, head += 4)
        {
            bool swing = (t / 1_000) % 2 == 0;   // set half of each second
            if (swing) last = t;
            if (r.Defer(head, t, swing, out bool w)) fightWaits++;
            Check(!w, $"a fight with swings is never taken as stuck (t={t})");
        }
        Check(fightWaits > 0 && !r.Wedged, "swings keep the waits");

        // After the last kill: no swing, the head changes each burst.
        bool wedgedAt = false;
        long when = 0;
        int waitsAfter = 0;
        for (long t = 30_000; t < 60_000; t += 33, head += 4)
        {
            bool d = r.Defer(head, t, false, out bool w);
            if (w && !wedgedAt) { wedgedAt = true; when = t; }
            if (wedgedAt && d) waitsAfter++;
        }
        Check(wedgedAt && r.WedgedBusy, "a list busy with no swing is taken as stuck");
        Check(when - last > 2_500 && when - last < 2_600, $"once no swing has been read for 2.5 s (took {when - last} ms)");
        Check(waitsAfter == 0, $"and the ring no longer waits on it ({waitsAfter} waits)");

        Check(r.Defer(head, 60_000, true, out _) && !r.Wedged, "a swing starts: waited on again");
        Check(!r.Defer(0, 60_100, false, out _) && !r.Wedged, "an empty list clears everything");

        // Unknown attack flag: only the stuck-head rule, as before.
        var u = new GestureDeferRule(2_500);
        bool any = false;
        for (long t = 0; t < 20_000; t += 33, head += 4) { u.Defer(head, t, null, out bool w); any |= w; }
        Check(!any && !u.Wedged, "with the attack flag unreadable a changing head is still waited on");

        // A short busy list (a cast, a use) is waited on as before.
        var c = new GestureDeferRule(2_500);
        Check(c.Defer(0x900, 0, false, out _), "a cast's gesture: the ring waits");
        Check(c.Defer(0x904, 2_000, false, out bool cw) && !cw, "2 s into it: still waiting, not stuck");
    }

    // 5ad9, 18:25:35-41 (flight-34988-20261217-182708): a fight with the attack flag set throughout, but
    // the ring looked only when an attack was queued, about once a second and as one swing ended, so the
    // rule read "no swing" and fired 10 ms after a server swing.
    private static void GestureDeferSeesSwingsWhileTheRingIsEmpty()
    {
        _case = "gesture defer, looks between entries";
        bool Fight(bool observe)
        {
            var r = new GestureDeferRule(2_500);
            bool fired = false;
            nint head = 0x100;
            for (long t = 1; t < 20_000; t += 50, head += 4)
            {
                bool entry = t % 1_000 == 1;          // the flag reads clear just then
                if (observe) r.Observe(head, !entry, t);
                if (!entry) continue;
                r.Defer(head, t, false, out bool w);
                fired |= w;
            }
            return fired;
        }
        Check(Fight(observe: false), "looking only with an entry queued, a fight reads as no swing (the shipped rule)");
        Check(!Fight(observe: true), "with the looks in between it doesn't");

        // The list emptied while nothing was queued: the busy time starts over.
        var e = new GestureDeferRule(2_500);
        e.Defer(0x100, 1, false, out _);
        e.Observe(0, false, 3_000);
        e.Defer(0x200, 5_500, false, out bool early);
        Check(!early && e.BusyAgeMs(5_500) == 0, "an empty list seen in between restarts the busy time");

        // Looks alone never start a wedge or shorten a wait (a 14 s recall, then one action queued).
        var c = new GestureDeferRule(2_500);
        for (long t = 1; t < 10_000; t += 50) c.Observe(0x300, false, t);
        Check(c.Defer(0x300, 10_000, false, out bool cw) && !cw, "a long gesture is still waited on when the first action comes");

        // A real no-swing spell still fires with the looks on.
        var s = new GestureDeferRule(2_500);
        long when = 0;
        nint h = 0x100;
        for (long t = 1; t < 10_000 && when == 0; t += 50, h += 4)
        {
            s.Observe(h, false, t);
            s.Defer(h, t, false, out bool w);
            if (w) when = t;
        }
        Check(when > 5_000 && when < 5_200, $"no swing at all: not waited on after 5 s (took {when})");
        s.Observe(h, true, when + 50);
        Check(!s.Wedged, "a swing seen in between ends it");
    }

    private static void SwingHoldWaitsForThePendingSwing()
    {
        _case = "swing hold";
        var r = new SwingHoldRule();
        Check(!r.Hold(0, 1_000), "nothing pending: the attack goes");
        Check(r.Hold(1, 2_000), "a swing still to play: held");
        Check(r.Hold(3, 6_900), "still held just under the limit");
        Check(!r.Hold(3, 7_000), "after 5 s of holding, one goes");
        Check(r.Hold(3, 7_050), "and the next waits again");
        Check(!r.Hold(0, 8_000), "queue played out: goes");
        Check(r.Hold(1, 20_000), "a new swing: its own time");
        r.Emptied();
        Check(r.Hold(1, 30_000), "emptied between two requests: the time starts over");
    }

    private static void MotionQueueWatchLogsABusyList()
    {
        _case = "motion queue watch";
        var w = new MotionQueueWatch();
        int lines = 0;
        long first = 0;
        for (long t = 1_000; t < 31_000; t += 50)      // a 30 s fight
            if (w.Look(true, true, t) != MotionQueueWatch.Say.Nothing) lines++;
        Check(lines == 0, "a fight logs nothing");
        for (long t = 31_000; t < 64_000; t += 50)     // then 33 s of swings still playing
            if (w.Look(true, false, t) == MotionQueueWatch.Say.Busy) { lines++; if (first == 0) first = t; }
        Check(first >= 33_400 && first <= 33_600, $"first line 2.5 s after the last swing ({first})");
        Check(lines == 7, $"then one every 5 s ({lines})");
        Check(w.Look(false, false, 64_000) == MotionQueueWatch.Say.Emptied && w.LastBusyMs == 63_000, $"and one when it empties ({w.LastBusyMs})");
        Check(w.Look(false, false, 64_050) == MotionQueueWatch.Say.Nothing, "only once");
        w.Look(true, false, 70_000);
        Check(w.Look(false, false, 72_000) == MotionQueueWatch.Say.Nothing, "a short gesture logs nothing");
        w.Look(true, false, 80_000);
        w.Look(true, false, 86_000);
        w.Reset();
        Check(w.Look(false, false, 87_000) == MotionQueueWatch.Say.Nothing, "nothing carried over a portal");

        string text = MotionQueueWatch.Describe(58, 29, 0x8000003E, 57, 28, 0x10000197, 40, 1, 30f, 0x41000003, 0, 600);
        Check(text == "Queues: motions 58 (29 actions, first 0x8000003E), animations 57 (28 actions, first 0x10000197, 40 to finish, counter 1), " +
                      "playing at 30 fps, forward 0x41000003, jump charge 0.", text);
        Check(MotionQueueWatch.Describe(601, 300, 1, 0, 0, 0, 0, 0, float.NaN, 0, 1, 600).Contains("motions over 600 (300 actions"), "past the cap");
    }

    // R-20261209-002250-6372: a busy motion list with a new head each time held every wait to the
    // 2.5 s cap; each SetAutoRun(on) was then older than 1.5 s and dropped, so the character
    // couldn't walk. The held time no longer counts toward a start's age.
    private static void GestureDeferHeldTimeIsNotLateness()
    {
        _case = "gesture defer held time";
        var r = new GestureDeferRule(2_500);
        Check(r.HeldTotalMs == 0, "nothing held yet");
        long stamp = r.HeldTotalMs;                       // a SetAutoRun(on) queued at t=1000
        long t = 1_000;
        nint head = 0x100;
        bool ran = false;
        while (t <= 3_600)
        {
            if (!r.Defer(head, t, out _)) { ran = true; break; }
            head += 0x10;                                 // the head moves on: not a wedge
            t += 33;
        }
        Check(ran && t > 3_500 && t < 3_600, $"a wait with the head changing runs to the cap (ran at {t})");
        long age = t - 1_000;
        long held = r.HeldTotalMs - stamp;
        Check(held >= 2_450 && held <= age, $"the held time is counted ({held} ms of {age})");
        Check(age > 1_500, "its age alone is over the 1.5 s limit");
        Check(!GestureDeferRule.StartIsStale(age, held, 1_500, 4_000), "but held time left out: the start runs");
        Check(GestureDeferRule.StartIsStale(1_600, 0, 1_500, 4_000), "a start late for its own sake (nothing held) is dropped as before");
        Check(!GestureDeferRule.StartIsStale(1_400, 0, 1_500, 4_000), "a start under the limit runs");
        Check(GestureDeferRule.StartIsStale(4_100, 4_100, 1_500, 4_000), "over the hard limit it is dropped however long it was held");
        Check(!GestureDeferRule.StartIsStale(1_000, 5_000, 1_500, 4_000), "held time over the age is clamped");

        // An entry queued after the wait ended gets no credit for it.
        long stamp2 = r.HeldTotalMs;
        Check(!r.Defer(0, t + 100, out _), "the list empties");
        Check(r.HeldTotalMs - stamp2 == 0, "no held time while nothing waits");
        // A gap with no drains after an empty read isn't counted either.
        Check(r.Defer(0x900, t + 5_000, out _), "a new wait");
        Check(r.HeldTotalMs - stamp2 == 0, "the gap before it isn't held time");
        r.RingEmptied(t + 5_100);
        Check(r.HeldTotalMs - stamp2 == 100, $"the 100 ms wait is ({r.HeldTotalMs - stamp2})");
        r.Unread(t + 9_000);
        Check(r.HeldTotalMs - stamp2 == 100, "nothing counted after the ring emptied");
    }

    private static void RingTakesAStopWhenFullOfStarts()
    {
        _case = "ring reserve";
        var ring = new ActionRing<Act>(256, 32);
        int queued = 0, full = 0;
        for (int i = 0; i < 300; i++)
        {
            var r = ring.TryEnqueue(new Act("start", 1000, false), teardown: false, inTransition: false);
            if (r == ActionRing<Act>.Admit.Queued) queued++;
            else if (r == ActionRing<Act>.Admit.Full) full++;
        }
        Check(queued == 224 && full == 76, $"300 starts: 224 taken, the rest refused at the reserve (got {queued}/{full})");
        Check(ring.TryEnqueue(new Act("stop", 1001, true), teardown: true, inTransition: false) == ActionRing<Act>.Admit.Queued,
            "a stop is still taken");
        for (int i = 0; i < 31; i++)
            ring.TryEnqueue(new Act("cancel", 1002, true), teardown: true, inTransition: false);
        Check(ring.Count == 256, $"the reserve fills only with teardown (count {ring.Count})");
        Check(ring.TryEnqueue(new Act("stop", 1003, true), teardown: true, inTransition: false) == ActionRing<Act>.Admit.Full,
            "a completely full ring refuses even a stop");
    }

    private static void RingRefusesStartsDuringATransition()
    {
        _case = "ring transition";
        var ring = new ActionRing<Act>(256, 32);
        int rejected = 0;
        for (int i = 0; i < 300; i++)
            if (ring.TryEnqueue(new Act("start", 2000, false), teardown: false, inTransition: true) == ActionRing<Act>.Admit.RejectedTransition)
                rejected++;
        Check(rejected == 300 && ring.Count == 0, $"300 starts during a hold are refused, none stored (rejected {rejected}, count {ring.Count})");
        Check(ring.TryEnqueue(new Act("stop", 2001, true), teardown: true, inTransition: true) == ActionRing<Act>.Admit.Queued,
            "a stop during the hold is taken");
    }

    /// <summary>
    /// The flood scenario against the real ring: a bot floods starts before the transition is
    /// seen (the ring fills to the reserve), the player dies, 300 more starts arrive during the
    /// hold, then a stop. Nothing runs during the hold; after it the stale starts are dropped and
    /// the stops are the first things to run.
    /// </summary>
    private static void RingStopRunsFirstAfterTheWindow()
    {
        _case = "ring drain";
        var ring = new ActionRing<Act>(256, 32);
        var s = new WorldTransitionState();
        s.Sample(900, false, false, 0x00AE);
        for (int i = 0; i < 300; i++)
            ring.TryEnqueue(new Act("start", 1000, false), false, s.InTransition(1000));
        s.Sample(1500, true, false, 0x00AE);                                   // dies
        for (int i = 0; i < 300; i++)
            ring.TryEnqueue(new Act("start-held", 2000, false), false, s.InTransition(2000));
        var stopAdmit = ring.TryEnqueue(new Act("stop", 2500, true), true, s.InTransition(2500));
        Check(stopAdmit == ActionRing<Act>.Admit.Queued, $"the stop is accepted ({stopAdmit})");

        var ran = new List<string>();
        int dropped = 0;
        bool heldClean = true;
        for (long now = 1500; now < 20_000; now += 16)
        {
            s.Sample(now, now < 9000, false, 0x00AE);
            int before = ring.Count;
            if (s.CheckHolding(now)) { heldClean &= ring.Count == before; continue; }   // Drain's early return
            while (ring.TryDequeue(out Act e))
            {
                var v = s.Decide(now, e.At, e.Teardown);
                if (v == WorldTransitionState.Verdict.Drop) dropped++;
                else ran.Add(e.What);
            }
        }
        Check(heldClean, "nothing leaves the ring while held");
        Check(ran.Count > 0 && ran[0] == "stop", $"the stop runs first after the window (ran [{string.Join(",", ran.Take(3))}])");
        Check(ran.Count == 1 && dropped == 224, $"the 224 stale starts are dropped, nothing else runs (ran {ran.Count}, dropped {dropped})");
    }

    /// <summary>
    /// A cancel waited in the ring: behind the attack queued before it, a swing, and all of portal space,
    /// while the server went on shooting a bow at a wall (2026-12-24, the wall test).
    /// </summary>
    private static void CancelGoesAtOnceAndTakesBackQueuedAttacks()
    {
        _case = "cancel slot";
        var c = new AttackCancelSlot();
        Check(!c.Take(1000, 1, out _), "nothing asked for: nothing to send");
        int before = c.Generation;
        c.Request(1000, 1);
        int after = c.Generation;
        Check(c.Withdrawn(before), "the attack queued before the cancel is not sent");
        Check(!c.Withdrawn(after), "the one queued after it is");
        c.Request(1200, 1);
        Check(c.Withdrawn(after), "a second cancel takes that one back too");
        Check(c.Take(1500, 1, out long age) && age == 500, $"one cancel is sent for both, aged from the first ({age})");
        Check(!c.Take(1501, 1, out _), "and only once");
        int queued = c.Generation;
        c.WithdrawQueued();
        Check(c.Withdrawn(queued) && !c.Take(1600, 1, out _), "a cancel sent straight from the main thread takes back the queued ones and leaves none to send");
        c.Request(2000, 1);
        Check(!c.Take(2100, 2, out _) && !c.Take(2100, 2, out _), "one asked for before a new login is forgotten");
        c.Request(2200, 1);
        c.Request(2300, 2);
        Check(c.Take(2400, 2, out age) && age == 100, "one from the new login replaces it");

        // The queue itself: the cancel is drained before the early return that holds the ring in portal space
        // or behind a swing, and a withdrawn attack never reaches the client.
        string? compat = FindRepoDir(Path.Combine("src", "RynthCore.Engine", "Compatibility"));
        string src = compat == null ? "" : File.ReadAllText(Path.Combine(compat, "AcMainThreadQueue.cs"));
        int drain = src.IndexOf("private static void DrainCore()", StringComparison.Ordinal);
        int cancel = drain < 0 ? -1 : src.IndexOf("DrainCancel();", drain, StringComparison.Ordinal);
        int held = drain < 0 ? -1 : src.IndexOf("if (holding)", drain, StringComparison.Ordinal);
        int withdrawn = drain < 0 ? -1 : src.IndexOf("_cancel.Withdrawn(e.Cancels)", drain, StringComparison.Ordinal);
        int dispatch = drain < 0 ? -1 : src.IndexOf("switch (e.Kind)", drain, StringComparison.Ordinal);
        Check(cancel > drain && held > cancel, "the drain sends the cancel before it holds the ring");
        Check(withdrawn > held && dispatch > withdrawn, "and drops a withdrawn attack before the dispatch");
    }

    // ---- the cast drain's stop check (the real CastStopRules over the real ActionRing) ------

    /// <summary>
    /// A stop queued at or before the cast is found wherever it sits in the ring, including
    /// behind an entry stamped after the cast (two producers can land out of time order).
    /// </summary>
    private static void CastStopFindsAnOutOfOrderStop()
    {
        _case = "cast stop check";
        static bool Any(ActionRing<Act> r, long at) =>
            CastStopRules.AnyStopAtOrBefore(r, at, static e => e.At, static e => e.Teardown);

        var empty = new ActionRing<Act>(8, 2);
        Check(!Any(empty, 1000), "an empty ring has no stop");

        var outOfOrder = new ActionRing<Act>(8, 2);
        outOfOrder.TryEnqueue(new Act("start", 1200, false), false, false);   // newer than the cast
        outOfOrder.TryEnqueue(new Act("stop", 900, true), true, false);       // older, queued behind it
        Check(Any(outOfOrder, 1000), "a stop older than the cast, behind a newer entry, is found");

        var onlyNewer = new ActionRing<Act>(8, 2);
        onlyNewer.TryEnqueue(new Act("start", 500, false), false, false);
        onlyNewer.TryEnqueue(new Act("stop", 1500, true), true, false);
        Check(!Any(onlyNewer, 1000), "a stop queued after the cast does not count");

        var sameTime = new ActionRing<Act>(8, 2);
        sameTime.TryEnqueue(new Act("stop", 1000, true), true, false);
        Check(Any(sameTime, 1000), "a stop queued at the cast's own time counts");

        var noStop = new ActionRing<Act>(8, 2);
        noStop.TryEnqueue(new Act("start", 100, false), false, false);
        noStop.TryEnqueue(new Act("start", 200, false), false, false);
        Check(!Any(noStop, 1000), "older entries that are not stops do not count");
        Check(noStop.Count == 2 && outOfOrder.Count == 2, "the check removes nothing");
    }

    // ---- the mutator gate --------------------------------------------------------

    private static void GateTruthTable()
    {
        _case = "mutator gate";
        int asked = 0;
        Func<bool> holding = () => { asked++; return true; };
        Func<bool> clear = () => { asked++; return false; };
        Check(MutatorGate.MustQueue(false, false, false, clear), "off the main thread: queue");
        Check(MutatorGate.MustQueue(false, true, true, clear), "off the main thread, even teardown in a drain: queue");
        Check(!MutatorGate.MustQueue(true, false, false, clear), "main thread, no transition: call now");
        Check(MutatorGate.MustQueue(true, false, false, holding), "main thread in a transition (render-thread host action): queue");
        Check(!MutatorGate.MustQueue(true, true, false, holding), "main thread in a transition, a stop: call now");
        asked = 0;
        Check(!MutatorGate.MustQueue(true, false, true, holding) && asked == 0, "called by a drain: call now, without asking the transition state");
        asked = 0;
        MutatorGate.MustQueue(false, false, false, holding);
        Check(asked == 0, "off the main thread the (main-thread-only) transition state is never asked");
    }

    /// <summary>
    /// Every AC-mutating helper opens with the same gate: no helper may still decide with the old
    /// bare IsOnMainThread() check before an AcMainThreadQueue.Enqueue*, and each stop/cancel
    /// passes teardown: true while every other passes false (or !enabled for the two toggles).
    /// </summary>
    private static void GateCallSitesAllUseTheSameShape()
    {
        _case = "gate call sites";
        string? compat = FindRepoDir(Path.Combine("src", "RynthCore.Engine", "Compatibility"));
        Check(compat != null, "found src\\RynthCore.Engine\\Compatibility by walking up");
        if (compat == null) return;
        string[] files = { "ClientCombatHooks.cs", "CommandInterpreterHooks.cs", "ClientHelperHooks.cs", "CombatActionHooks.cs",
                           "MovementActionHooks.cs", "PlayerPhysicsHooks.cs", "PlayerTrade.cs", "PlayerTraining.cs",
                           "DeleteObjectHooks.cs" };
        var enqueue = new Regex(@"AcMainThreadQueue\.(Enqueue\w+)\(");
        var gate = new Regex(@"AcMainThreadQueue\.MustQueue\(teardown: (true|false|!enabled)\)");
        string[] teardownTrue = { "EnqueueStopCompletely", "EnqueueStopMovement", "EnqueueCancelAttack", "EnqueueCloseContainer" };
        string[] toggles = { "EnqueueSetAutoRun", "EnqueueSetMotion", "EnqueueSetMotionSpeed" };
        int sites = 0, bad = 0;
        foreach (string f in files)
        {
            string[] lines = File.ReadAllLines(Path.Combine(compat, f));
            for (int i = 0; i < lines.Length; i++)
            {
                Match m = enqueue.Match(lines[i]);
                if (!m.Success) continue;
                string name = m.Groups[1].Value;
                if (name is "EnqueueWriteToChat" or "EnqueueChatCommand") continue;
                sites++;
                // The gate line is the nearest "if (" line above the enqueue (within 3 lines).
                string? gateLine = null;
                for (int j = i; j >= Math.Max(0, i - 3); j--)
                    if (lines[j].TrimStart().StartsWith("if (", StringComparison.Ordinal)) { gateLine = lines[j]; break; }
                Match g = gateLine == null ? Match.Empty : gate.Match(gateLine);
                string want = teardownTrue.Contains(name) ? "true" : toggles.Contains(name) ? "!enabled" : "false";
                if (!g.Success || g.Groups[1].Value != want || gateLine!.Contains("IsOnMainThread"))
                {
                    bad++;
                    Console.WriteLine($"[gate] {f}:{i + 1} {name}: gate line '{gateLine?.Trim()}' (want teardown: {want})");
                }
            }
        }
        // 45 in PR #8, + SalvageDirect (v82, ClientHelperHooks) + RemoveClientObject (v83, DeleteObjectHooks).
        Check(sites == 48, $"48 gated mutator call sites found (got {sites})");
        Check(bad == 0, $"every one opens with AcMainThreadQueue.MustQueue(teardown: ...) and the right teardown value ({bad} wrong)");
    }

    private static string? FindRepoDir(string relative)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null)
        {
            string candidate = Path.Combine(dir, relative);
            if (Directory.Exists(candidate)) return candidate;
            dir = Path.GetDirectoryName(dir);
        }
        return null;
    }

    // ---- no merge into an entry a transition will drop -------------------------------

    private static void RequestIdNeverMergesIntoAHeldEntry()
    {
        _case = "requestid merge floor";
        var q = new PendingIdQueue(8);
        q.Enqueue(42, 1000, 1, 7_500);
        // A transition held the drains up to 1500: the entry from 1000 will be dropped.
        Check(q.Enqueue(42, 2000, 1, 7_500, mergeOnlyAfterMs: 1500) == PendingIdQueue.Result.Queued,
            "a request after the window does not merge into the doomed entry");
        Check(q.Count == 2, "so it survives the drop");
        Check(q.Enqueue(42, 2100, 1, 7_500, mergeOnlyAfterMs: 1500) == PendingIdQueue.Result.Merged,
            "it merges into the new one");
        var r = new PendingIdQueue(8);
        r.Enqueue(43, 1000, 1, 7_500);
        Check(r.Enqueue(43, 2000, 1, 7_500, mergeOnlyAfterMs: 0) == PendingIdQueue.Result.Merged, "no transition: merges as before");
    }

    // ---- identify data kept across a client release ---------------------------------

    /// <summary>
    /// Wired as the engine wires them: AppraisalHooks' cache (here a set) keeps an object while
    /// ReleasedObjectRetention says so; AutoIdEligibility decides the re-create.
    /// </summary>
    private static void ReleasedDataKeptSoRecreateSkips()
    {
        _case = "release keeps data";
        var cache = new HashSet<uint>();
        var keep = new ReleasedObjectRetention();
        var elig = new AutoIdEligibility();
        long t = 1000;
        Check(elig.OnCreate(50, t, cache.Contains(50)) == AutoIdEligibility.CreateDecision.Appraise, "first create: appraised");
        elig.OnSent(50, t + 100);
        cache.Add(50);                                     // the identify arrived
        // Client release (BeingDeleted): AppraisalHooks.OnClientRelease
        if (!keep.OnRelease(50, t + 60_000)) cache.Remove(50);
        elig.OnClientRelease(50);
        // Re-created 30 s later (out of view and back): AutoIdService.Enqueue (MarkLive, then the decision)
        if (keep.TakeLive(50, t + 90_000)) cache.Remove(50);
        var d = elig.OnCreate(50, t + 90_000, cache.Contains(50));
        Check(d == AutoIdEligibility.CreateDecision.SkipRecent, $"re-created soon after the release with the data kept: skipped ({d})");
        Check(elig.SkippedRecentTotal == 1, $"SkippedRecentCount moves (got {elig.SkippedRecentTotal})");
    }

    /// <summary>
    /// Review fix 2026-10-18: data kept since a release ReleasedObjectRetention.StaleAfterMs ago or
    /// more is dropped when the object is re-created (the client sent no updates meanwhile, so a
    /// stack count could be minutes old), and the re-create is appraised again.
    /// </summary>
    private static void ReleasedDataStaleOnLongAbsenceIsDroppedAtRecreate()
    {
        _case = "release stale";
        var cache = new HashSet<uint>();
        var keep = new ReleasedObjectRetention();
        var elig = new AutoIdEligibility();
        long t = 1000;
        elig.OnCreate(60, t, cache.Contains(60));
        elig.OnSent(60, t + 100);
        cache.Add(60);
        if (!keep.OnRelease(60, t + 1000)) cache.Remove(60);
        elig.OnClientRelease(60);
        Check(keep.IsReleased(60), "released: kept");

        // 5 minutes later it comes back.
        long back = t + 1000 + 5 * 60_000;
        bool stale = keep.TakeLive(60, back);
        Check(stale, "re-created 5 min after the release: its kept data is stale");
        if (stale) cache.Remove(60);   // AppraisalHooks.MarkLive evicts it
        Check(!keep.IsReleased(60), "and it is current again");
        var d = elig.OnCreate(60, back, cache.Contains(60));
        Check(d == AutoIdEligibility.CreateDecision.Appraise, $"the re-create is a candidate again ({d})");

        // Exactly at the bound, and just under it.
        var k2 = new ReleasedObjectRetention();
        k2.OnRelease(1, 10_000); k2.OnRelease(2, 10_000);
        Check(!k2.TakeLive(1, 10_000 + ReleasedObjectRetention.StaleAfterMs - 1), "just under StaleAfterMs: kept");
        Check(k2.TakeLive(2, 10_000 + ReleasedObjectRetention.StaleAfterMs), "at StaleAfterMs: stale");
        Check(!k2.TakeLive(3, 99_999), "never released: not stale");
        Check(!k2.TakeLive(2, 99_999_999), "and a second create finds nothing to expire");
    }

    /// <summary>DumpBudget: the full OUT OF MEMORY dump needs room on the volume and a cap across clients.</summary>
    private static void DumpBudgetRules()
    {
        _case = "dump budget";
        const long GB = 1024L * 1024 * 1024, MB = 1024L * 1024;
        long est = DumpBudget.EstimateFullDumpBytes(3 * GB);
        Check(est == 3 * GB + DumpBudget.FullDumpOverheadBytes, "the estimate is the private bytes plus the overhead");
        Check(DumpBudget.EstimateFullDumpBytes(0) == DumpBudget.FallbackProcessBytes + DumpBudget.FullDumpOverheadBytes,
            "unknown size: the 32-bit maximum");

        Check(DumpBudget.Evaluate(100 * GB, est, 0, 0) == DumpVerdict.Full, "plenty of room, no other dumps: full");
        Check(DumpBudget.Evaluate(-1, est, 0, 0) == DumpVerdict.LowDisk, "free space unknown: not full");
        Check(DumpBudget.Evaluate(est + DumpBudget.MinFreeAfterFullDump - 1, est, 0, 0) == DumpVerdict.LowDisk,
            "one byte short of leaving the margin free: low disk");
        Check(DumpBudget.Evaluate(est + DumpBudget.MinFreeAfterFullDump, est, 0, 0) == DumpVerdict.Full, "exactly the margin: full");
        Check(DumpBudget.Evaluate(2 * GB, est, 0, 0) == DumpVerdict.LowDisk, "a nearly full disk: small dump instead");

        // N clients hitting the OOM box together: placeholders count, so only a few get a full dump.
        int full = 0;
        int count = 0;
        long bytes = 0;
        for (int client = 0; client < 10; client++)
        {
            if (DumpBudget.Evaluate(500 * GB, est, count, bytes) == DumpVerdict.Full) { full++; count++; bytes += 0; /* a placeholder is empty */ }
        }
        Check(full == DumpBudget.MaxFullDumpsAllPids, $"10 clients at once: {DumpBudget.MaxFullDumpsAllPids} full dumps at most, got {full}");
        Check(DumpBudget.Evaluate(500 * GB, est, 2, 12 * GB) == DumpVerdict.TooManyBytes, "two dumps already at 12 GB: the bytes cap");
        Check(DumpBudget.Evaluate(500 * GB, est, DumpBudget.MaxFullDumpsAllPids, 1 * MB) == DumpVerdict.TooManyDumps, "the count cap");
        Check(DumpBudget.Evaluate(1 * GB, est, DumpBudget.MaxFullDumpsAllPids, 0) == DumpVerdict.LowDisk, "low disk is reported first");

        Check(DumpBudget.SmallDumpAllowed(DumpBudget.SmallDumpMinFree) && !DumpBudget.SmallDumpAllowed(DumpBudget.SmallDumpMinFree - 1)
              && !DumpBudget.SmallDumpAllowed(-1), "the small dump needs its own margin, and not an unknown disk");
    }

    private static void ReleasedDataExpiresAndServerDeleteEvicts()
    {
        _case = "release expiry";
        var keep = new ReleasedObjectRetention(10 * 60_000, 4);
        var expired = new List<uint>();
        keep.OnRelease(1, 1000);
        keep.OnRelease(2, 2000);
        Check(keep.Expire(1000 + 10 * 60_000 - 1, expired) == 0, "kept inside the 10 minutes");
        Check(keep.Expire(2000 + 10 * 60_000, expired) == 2 && expired.SequenceEqual(new uint[] { 1, 2 }), "both dropped once past it");
        Check(keep.Count == 0, "and no longer tracked");
        for (uint i = 10; i < 14; i++) keep.OnRelease(i, 5000);
        Check(!keep.OnRelease(99, 5000), "at the bound a release is not kept (the caller evicts it at once)");
        keep.Forget(10);
        Check(keep.OnRelease(99, 5000), "room again once one is forgotten (re-created or server-deleted)");
    }

    // ---- 0xF751: the teleport message as its own signal ----------------------------------

    private static void TeleportMessageStartsTheWindow()
    {
        _case = "teleport message";
        var s = new WorldTransitionState();
        s.Sample(1000, false, false, 0xA9B4);
        Check(!s.InTransition(2000), "no transition before the message");
        Check(s.OnTeleportMessage(2000), "PlayerTeleport received: the window starts");
        // No portal flag, no landblock change, alive: only the message.
        s.Sample(2016, false, false, 0xA9B4);
        Check(s.InTransition(2000 + WorldTransitionState.SettleMs - 1), "held for the full settle on the message alone");
        Check(s.Decide(2000 + WorldTransitionState.SettleMs / 2, 2000 + WorldTransitionState.SettleMs / 4, false) == WorldTransitionState.Verdict.Hold, "queued work held");
        Check(!s.InTransition(2000 + WorldTransitionState.SettleMs), "window ends SettleMs after it");
        Check(s.Decide(2000 + WorldTransitionState.SettleMs, 2000 + WorldTransitionState.SettleMs / 4, false) == WorldTransitionState.Verdict.Drop, "then stale work is dropped");
        Check(!s.OnTeleportMessage(1500), "an older message never shortens a running window");
    }

    // ---- the OOM dump trigger ------------------------------------------------------

    private static void OutOfMemoryBoxMatchesOnlyAcsBox()
    {
        _case = "oom box rule";
        // The real text, from a real log line.
        const string real = "OUT OF MEMORY: Failed to allocate -778718788 bytes.";
        Check(OutOfMemoryBoxRule.IsOutOfMemoryBox(real, onMainThread: true), "AC's box on its main thread: dump");
        Check(!OutOfMemoryBoxRule.IsOutOfMemoryBox(real, onMainThread: false), "the same text off the main thread: no dump");
        Check(!OutOfMemoryBoxRule.IsOutOfMemoryBox("Plugin X: OUT OF MEMORY: Failed to allocate 4 bytes.", true), "prefix not at the start: no dump");
        Check(!OutOfMemoryBoxRule.IsOutOfMemoryBox("out of memory: failed to allocate 4 bytes.", true), "other case: no dump (ordinal)");
        Check(!OutOfMemoryBoxRule.IsOutOfMemoryBox("OUT OF MEMORY", true), "the bare words: no dump");
        Check(!OutOfMemoryBoxRule.IsOutOfMemoryBox(null, true), "no text: no dump");
    }

    // ---- the launcher holds its kill while a dump is written ---------------------------

    private static void LauncherHoldsTheKillDuringADump()
    {
        _case = "dump in progress";
        var now = new DateTime(2026, 10, 10, 22, 18, 30, DateTimeKind.Utc);
        string started = $"[18:18:16] {DumpInProgressRule.MarkerStarted} pid=123 - ...\n";
        string ended = $"[18:20:01] {DumpInProgressRule.MarkerEnded} pid=123.\n";
        Check(DumpInProgressRule.IsDumping("hb #1\n" + started, now.AddMinutes(-3), null, now), "marker 3 min old, no end: hold the kill");
        Check(!DumpInProgressRule.IsDumping("hb #1\n" + started, now.AddMinutes(-11), null, now), "marker over 10 min old: a client that died mid-dump is killed");
        Check(!DumpInProgressRule.IsDumping(started + ended, now.AddMinutes(-3), null, now), "dump ended: no hold");
        Check(DumpInProgressRule.IsDumping(started + ended + started, now.AddMinutes(-1), null, now), "the LAST marker decides");
        Check(DumpInProgressRule.IsDumping("hb #1\n", now.AddMinutes(-5), now.AddSeconds(-10), now), "no marker, but the dump file was written 10 s ago: hold");
        Check(!DumpInProgressRule.IsDumping("hb #1\n", now.AddMinutes(-5), now.AddMinutes(-2), now), "a dump file quiet for 2 min: no hold");
        Check(!DumpInProgressRule.IsDumping(null, now, null, now), "nothing at all: no hold");
    }

    // ---- the cast slot refuses during a transition (the real CastSlot) -------------

    private static void CastRefusedDuringATransition()
    {
        _case = "cast slot transition";
        var slot = new CastSlot();
        Check(slot.TryEnqueue(0x50000001, 1234, 1000, inTransition: true) == CastSlot.Admit.RejectedTransition,
            "an empty slot refuses a cast during a transition");
        Check(slot.Pending == 0 && slot.TargetId == 0 && slot.SpellId == 0 && slot.QueuedAt == 0,
            "and stays untouched");

        Check(slot.TryEnqueue(0x50000002, 99, 2000, inTransition: false) == CastSlot.Admit.Queued, "outside one, a cast is queued");
        Check(slot.TryEnqueue(0x50000003, 77, 2500, inTransition: true) == CastSlot.Admit.RejectedTransition,
            "a transition refuses even with a cast pending (counted as a transition refusal, not busy)");
        Check(slot.Pending == 1 && slot.TargetId == 0x50000002 && slot.SpellId == 99 && slot.QueuedAt == 2000,
            "the pending cast is unchanged");
        Check(slot.TryEnqueue(0x50000004, 55, 2600, inTransition: false) == CastSlot.Admit.Busy, "busy outside a transition");
        slot.Pending = 0;
        Check(slot.TryEnqueue(0x50000005, 66, 9000, inTransition: false) == CastSlot.Admit.Queued
              && slot.SpellId == 66 && slot.QueuedAt == 9000, "after the transition, casts queue again");

        // The drain's once-per-cast stop-wait note belongs to the cast: a new cast clears it, a
        // refused one leaves the pending cast's note alone.
        slot.StopWaitNoted = true;
        Check(slot.TryEnqueue(0x50000006, 67, 9100, inTransition: false) == CastSlot.Admit.Busy && slot.StopWaitNoted,
            "a busy refusal keeps the pending cast's stop-wait note");
        slot.Pending = 0;
        Check(slot.TryEnqueue(0x50000007, 68, 9200, inTransition: false) == CastSlot.Admit.Queued && !slot.StopWaitNoted,
            "a newly queued cast starts with no stop-wait note");
    }

    // ---- The cast drain's walk of the ring (ActionRing.TryPeekAt) --------------------------

    private static void RingPeekAtWalksWithoutRemoving()
    {
        _case = "ring peek-at";
        var ring = new ActionRing<Act>(8, 2);
        Check(!ring.TryPeekAt(0, out _), "an empty ring has nothing at 0");
        // Wrap the ring once so the walk crosses the end of the storage.
        for (int i = 0; i < 5; i++) ring.TryEnqueue(new Act("old" + i, i, false), false, false);
        for (int i = 0; i < 5; i++) ring.TryDequeue(out _);
        for (int i = 0; i < 6; i++) ring.TryEnqueue(new Act("e" + i, 100 + i, i == 4), i == 4, false);
        var seen = new List<string>();
        for (int i = 0; ring.TryPeekAt(i, out Act e); i++) seen.Add(e.What);
        Check(string.Join(",", seen) == "e0,e1,e2,e3,e4,e5", $"oldest first across the wrap, got [{string.Join(",", seen)}]");
        Check(ring.Count == 6, $"nothing removed (count {ring.Count})");
        Check(!ring.TryPeekAt(6, out _) && !ring.TryPeekAt(-1, out _), "out of range is false");
        Check(ring.TryDequeue(out Act head) && head.What == "e0" && ring.TryPeekAt(0, out Act next) && next.What == "e1",
            "after a dequeue, offset 0 is the new oldest");
    }

    private static void EnqueueCastPassesTheTransitionState()
    {
        _case = "EnqueueCast wiring";
        string? compat = FindRepoDir(Path.Combine("src", "RynthCore.Engine", "Compatibility"));
        Check(compat != null, "found src\\RynthCore.Engine\\Compatibility by walking up");
        if (compat == null) return;
        string src = File.ReadAllText(Path.Combine(compat, "AcMainThreadQueue.cs"));
        int start = src.IndexOf("public static bool EnqueueCast(", StringComparison.Ordinal);
        int end = start < 0 ? -1 : src.IndexOf("\n    }", start, StringComparison.Ordinal);
        string body = start < 0 || end < 0 ? "" : src.Substring(start, end - start);
        Check(body.Contains("_cast.TryEnqueue(targetId, spellId, NowMs, PlayerLifecycleLog.InWorldTransition)", StringComparison.Ordinal),
            "EnqueueCast hands CastSlot the live transition state");
        Check(Regex.IsMatch(body, @"RejectedTransition\)\s*Interlocked\.Increment\(ref _transitionRejected\)"),
            "and counts a refusal in TransitionRejectedCount (the heartbeat's qrej)");
        Check(!Regex.IsMatch(src, @"_cast\.(TargetId|SpellId|QueuedAt)\s*=[^=]"),
            "nothing else writes the slot's cast fields");
    }

    // ---- the launcher's dump hold is capped per client --------------------------------

    private static void LauncherDumpHoldIsCapped()
    {
        _case = "dump hold cap";
        var now = new DateTime(2026, 10, 10, 22, 18, 30, DateTimeKind.Utc);
        string open = $"hb #1\n[18:00:00] {DumpInProgressRule.MarkerStarted} pid=123 - ...\nhb #2\n";
        DateTime freshLog = now.AddSeconds(-5);
        Check(DumpInProgressRule.Decide(open, freshLog, null, null, now) == DumpInProgressRule.Hold.Holding,
            "an open marker, first seen now: hold");
        Check(DumpInProgressRule.Decide(open, freshLog, null, now.AddMinutes(-5), now) == DumpInProgressRule.Hold.Holding,
            "held 5 min: still holding");
        Check(DumpInProgressRule.Decide(open, freshLog, null, now.AddMinutes(-16), now) == DumpInProgressRule.Hold.Expired,
            "fresh log, marker held over 15 min: the kill checks run");
        Check(DumpInProgressRule.Decide("hb #1\n", freshLog, now.AddSeconds(-3), now.AddMinutes(-16), now) == DumpInProgressRule.Hold.Expired,
            "a dump file still being written does not extend the cap either");
        Check(DumpInProgressRule.Decide(open, freshLog, null, DateTime.MinValue, now) == DumpInProgressRule.Hold.Expired,
            "the launcher's 'expired, logged' mark stays expired");
        Check(DumpInProgressRule.Decide("hb #1\n", freshLog, null, now.AddMinutes(-16), now) == DumpInProgressRule.Hold.None,
            "no sign of a dump: None (the launcher forgets the pid)");
    }

    // ---- which exit codes are crash exits ---------------------------------------------

    private static void CrashExitExcludesExitMinusOne()
    {
        _case = "crash exit rule";
        Check(CrashExitRule.IsCrashExit(0xC0000005u), "0xC0000005 access violation: crash");
        Check(CrashExitRule.IsCrashExit(0xC0000409u), "0xC0000409 stack buffer overrun: crash");
        Check(CrashExitRule.IsCrashExit(0xC0000374u), "0xC0000374 heap corruption: crash");
        Check(CrashExitRule.IsCrashExit(0xC00000FDu), "0xC00000FD stack overflow: crash");
        Check(CrashExitRule.IsCrashExit(0xE0434352u), "0xE0434352 CLR unhandled exception: crash (as before)");
        Check(!CrashExitRule.IsCrashExit(0xFFFFFFFFu), "ExitProcess(-1): not a crash");
        Check(!CrashExitRule.IsCrashExit(0u), "0: not a crash");
        Check(!CrashExitRule.IsCrashExit(1u), "1: not a crash");
        Check(!CrashExitRule.IsCrashExit(0x80000003u), "0x80000003 (warning severity): not a crash");
        Check(!CrashExitRule.IsCrashExit(0x40010004u), "0x40010004 (informational): not a crash");
    }

    private static void CrashExitPathsFlushTheCrashLog()
    {
        _case = "crash exit flush";
        string? compat = FindRepoDir(Path.Combine("src", "RynthCore.Engine", "Compatibility"));
        Check(compat != null, "found src\\RynthCore.Engine\\Compatibility by walking up");
        if (compat == null) return;
        string src = File.ReadAllText(Path.Combine(compat, "ProcessExitHooks.cs"));
        Check(src.Contains("private static bool IsCrashExit(uint code) => CrashExitRule.IsCrashExit(code);", StringComparison.Ordinal),
            "ProcessExitHooks uses CrashExitRule");
        foreach (string detour in new[] { "ExitProcessDetour", "TerminateProcessDetour", "RtlExitUserProcessDetour", "NtTerminateProcessDetour" })
        {
            int start = src.IndexOf($"private static {(detour.Contains("Terminate") ? (detour.StartsWith("Nt") ? "uint" : "bool") : "void")} {detour}(", StringComparison.Ordinal);
            int end = start < 0 ? -1 : src.IndexOf("\n    }", start, StringComparison.Ordinal);
            string body = start < 0 || end < 0 ? "" : src.Substring(start, end - start);
            int flush = body.IndexOf("SehTrampoline.FlushCrashLog(", StringComparison.Ordinal);
            int orig = body.IndexOf("Original!(", StringComparison.Ordinal);
            Check(flush >= 0 && orig > flush, $"{detour}: a crash exit flushes the crash log before the original");
        }
    }
}
