using RynthCore.Engine.Compatibility;

namespace LootWindowTests;

/// <summary>
/// LootWindowLogic: the loot window's open/close state, the item list, room, "Loot all", how a take ends
/// and covering AC's own loot window. No game client.
/// </summary>
internal static class Program
{
    private static int _checks, _failed;

    private const uint Corpse = 0x80001000, Chest = 0x80002000, Other = 0x80003000;

    private static int Main()
    {
        StateChecks();
        OrderChecks();
        RoomChecks();
        LootAllChecks();
        JudgeChecks();
        CoverChecks();
        Console.WriteLine($"{_checks} check(s), {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    // ── Open / close ────────────────────────────────────────────────────

    private static void StateChecks()
    {
        // Off: never opens, and an open window (restored from the last session) is closed.
        var s = new LootWindowState();
        Check(s.Update(false, Corpse, false) == LootWindowAction.None, "option off, a corpse open -> nothing");
        Check(s.Shown == 0, "option off -> shows nothing");
        Check(s.Update(false, 0, true) == LootWindowAction.Close, "option off, the window open anyway -> close it");
        Check(s.Update(true, 0, true) == LootWindowAction.Close, "no container, the window open (restored) -> close it");

        // A corpse opens: open once, not every tick while the host gets to it.
        s = new LootWindowState();
        Check(s.Update(true, 0, false) == LootWindowAction.None, "on, nothing open -> nothing");
        Check(s.Update(true, Corpse, false) == LootWindowAction.Open, "a corpse opens -> open the window");
        Check(s.Shown == Corpse && s.Changed, "it shows the corpse (changed)");
        Check(s.Update(true, Corpse, false) == LootWindowAction.None, "the host hasn't opened it yet -> not asked again");
        Check(!s.Changed, "same corpse -> not changed");
        Check(s.Update(true, Corpse, true) == LootWindowAction.None, "open -> nothing");

        // The container closes (looted, walked away, the server closed it): the window closes.
        Check(s.Update(true, 0, true) == LootWindowAction.Close, "the container closes -> close the window");
        Check(s.Shown == 0 && s.Changed, "shows nothing (changed)");
        Check(s.Update(true, 0, false) == LootWindowAction.None, "closed and nothing open -> nothing");

        // One container straight after another (the looter's next corpse): stays open, new contents.
        s = new LootWindowState();
        s.Update(true, Corpse, false);
        s.Update(true, Corpse, true);
        Check(s.Update(true, Chest, true) == LootWindowAction.None, "another container while open -> stays open");
        Check(s.Shown == Chest && s.Changed, "and shows the new one (changed)");

        // The close button: dismissed for that container until it closes or another opens.
        s = new LootWindowState();
        s.Update(true, Corpse, false);
        s.Update(true, Corpse, true);
        s.Dismiss(Corpse);
        Check(s.Shown == 0 && s.Dismissed == Corpse && s.Changed, "close button -> shows nothing, the corpse dismissed");
        Check(s.Update(true, Corpse, true) == LootWindowAction.Close, "the server hasn't closed it yet, window still up -> close");
        Check(s.Update(true, Corpse, false) == LootWindowAction.None, "still open on the server -> not reopened");
        Check(s.Update(true, 0, false) == LootWindowAction.None, "the server closes it -> nothing");
        Check(s.Dismissed == 0, "and the dismissal is over");
        Check(s.Update(true, Corpse, false) == LootWindowAction.Open, "the same corpse opened again -> opens (as AC's would)");

        s = new LootWindowState();
        s.Update(true, Corpse, false);
        s.Update(true, Corpse, true);
        s.Dismiss(Corpse);
        Check(s.Update(true, Chest, false) == LootWindowAction.Open, "dismissed, then another container opens -> opens for that one");
        Check(s.Dismissed == 0 && s.Shown == Chest, "the old dismissal dropped");

        // Closed some other way (/rc ui close): not reopened for that container.
        s = new LootWindowState();
        s.Update(true, Corpse, false);
        s.Update(true, Corpse, true);
        Check(s.Update(true, Corpse, false) == LootWindowAction.None, "the player closed the window another way -> not reopened");
        Check(s.Dismissed == Corpse && s.Shown == 0, "it counts as dismissed");
        Check(s.Update(true, Corpse, false) == LootWindowAction.None, "and stays closed");
        Check(s.Update(true, Other, false) == LootWindowAction.Open, "another container -> opens");

        // Turned on while a container is open; turned off while open.
        s = new LootWindowState();
        Check(s.Update(false, Corpse, false) == LootWindowAction.None, "off with a corpse open -> nothing");
        Check(s.Update(true, Corpse, false) == LootWindowAction.Open, "turned on with the corpse still open -> opens");
        s.Update(true, Corpse, true);
        Check(s.Update(false, Corpse, true) == LootWindowAction.Close, "turned off while open -> closes");
        Check(s.Shown == 0, "and shows nothing");
        Check(s.Update(false, Corpse, false) == LootWindowAction.None, "off -> stays closed");

        // Dismiss of nothing, or of another container, changes nothing shown.
        s = new LootWindowState();
        s.Update(true, Corpse, false);
        s.Dismiss(0);
        Check(s.Shown == Corpse && s.Dismissed == 0, "dismiss(0) -> nothing");
        s.Dismiss(Other);
        Check(s.Shown == Corpse, "dismissing another container keeps this one shown");
        s.Reset();
        Check(s.Shown == 0 && s.Dismissed == 0, "reset -> nothing");
    }

    // ── The item list ───────────────────────────────────────────────────

    private static void OrderChecks()
    {
        uint[] present = { 30, 10, 20, 40, 50 };
        Check(Same(LootList.Order(present, new uint[] { 20, 10, 30 }, new uint[] { 40 }), 20, 10, 30, 40, 50),
            "server item order, then its pack-slot order, then the rest by id");
        Check(Same(LootList.Order(present, null, null), 10, 20, 30, 40, 50), "no server lists -> by id");
        Check(Same(LootList.Order(new uint[] { 10, 20 }, new uint[] { 99, 20, 98, 10 }, null), 20, 10),
            "ids the server lists but the client doesn't have are left out");
        Check(Same(LootList.Order(new uint[] { 10, 10, 0, 20 }, new uint[] { 20, 20 }, new uint[] { 20 }), 20, 10),
            "duplicates and 0 are listed once / not at all");
        Check(LootList.Order(Array.Empty<uint>(), new uint[] { 1, 2 }, null).Length == 0, "an empty container -> empty");
        Check(Same(LootList.Order(new uint[] { 5, 4, 3 }, Array.Empty<uint>(), Array.Empty<uint>()), 3, 4, 5), "empty lists -> by id");
    }

    // ── Room ────────────────────────────────────────────────────────────

    private static void RoomChecks()
    {
        Check(LootRoom.Fits(false, false, 1, 0), "an item with one free main-pack slot fits");
        Check(!LootRoom.Fits(false, false, 0, 5), "an item with a full main pack doesn't (side-pack room doesn't help)");
        Check(LootRoom.Fits(false, true, 0, 0), "an item that joins a carried stack fits with a full main pack");
        Check(LootRoom.Fits(true, false, 0, 1), "a pack with a free pack slot fits (item slots don't matter)");
        Check(!LootRoom.Fits(true, false, 50, 0), "a pack with no pack slot doesn't");
        Check(!LootRoom.Fits(true, true, 50, 0), "a pack-slot thing never rides on a stack");
    }

    // ── Loot all ────────────────────────────────────────────────────────

    private static void LootAllChecks()
    {
        var items = new[]
        {
            new LootCandidate(1, false, false), new LootCandidate(2, false, true), new LootCandidate(3, true, false),
            new LootCandidate(4, false, false), new LootCandidate(5, false, false),
        };
        LootPlan all = LootAllPlan.Plan(items, 10, 2);
        Check(Same(all.Take, 1, 2, 3, 4, 5) && all.NoRoom == 0 && all.Skipped == 0, "room for all -> every item, in the window's order");

        LootPlan two = LootAllPlan.Plan(items, 2, 1);
        Check(Same(two.Take, 1, 2, 3, 4), "two free slots: 1 and 4 take them, 2 joins a stack, 3 takes the pack slot");
        Check(two.NoRoom == 1, "5 is left for want of room");

        LootPlan full = LootAllPlan.Plan(items, 0, 0);
        Check(Same(full.Take, 2) && full.NoRoom == 4, "a full main pack and no pack slot -> only the stack joiner");

        LootPlan noSlot = LootAllPlan.Plan(items, 9, 0);
        Check(Same(noSlot.Take, 1, 2, 4, 5) && noSlot.NoRoom == 1, "no pack slot -> the pack stays, the rest go");

        LootPlan skip = LootAllPlan.Plan(items, 10, 2, new HashSet<uint> { 1, 3 });
        Check(Same(skip.Take, 2, 4, 5) && skip.Skipped == 2, "items already on their way are skipped and counted");

        var dupes = new[] { new LootCandidate(7, false, false), new LootCandidate(7, false, false), new LootCandidate(0, false, false) };
        LootPlan d = LootAllPlan.Plan(dupes, 5, 0);
        Check(Same(d.Take, 7), "a duplicate or 0 id is taken once / never");

        // The slot count goes down as the plan fills (one slot, two items).
        LootPlan one = LootAllPlan.Plan(new[] { new LootCandidate(8, false, false), new LootCandidate(9, false, false) }, 1, 0);
        Check(Same(one.Take, 8) && one.NoRoom == 1, "one free slot, two items -> the first only");
        LootPlan packs = LootAllPlan.Plan(new[] { new LootCandidate(8, true, false), new LootCandidate(9, true, false) }, 10, 1);
        Check(Same(packs.Take, 8) && packs.NoRoom == 1, "one pack slot, two packs -> the first only");
        Check(LootAllPlan.Plan(Array.Empty<LootCandidate>(), 10, 1).Take.Length == 0, "empty -> nothing");
    }

    // ── One take ────────────────────────────────────────────────────────

    private static void JudgeChecks()
    {
        const long T = 10_000;
        Check(LootTakeJudge.Judge(true, false, true, false, true, 100, T) == LootTakeOutcome.Waiting, "still in the container, no answer -> waiting");
        Check(LootTakeJudge.Judge(true, true, false, false, true, 900, T) == LootTakeOutcome.Taken, "in a pack -> taken");
        Check(LootTakeJudge.Judge(true, true, false, false, false, 900, T) == LootTakeOutcome.Taken, "in a pack, container closed after -> still taken");
        Check(LootTakeJudge.Judge(true, false, true, true, true, 900, T) == LootTakeOutcome.Refused, "the server refused it -> refused");
        Check(LootTakeJudge.Judge(false, false, false, false, true, 900, T) == LootTakeOutcome.Merged, "gone while the container is open -> merged onto a stack");
        Check(LootTakeJudge.Judge(false, false, false, false, false, 900, T) == LootTakeOutcome.ContainerClosed, "gone with the container -> container closed");
        Check(LootTakeJudge.Judge(true, false, true, false, false, 900, T) == LootTakeOutcome.ContainerClosed, "still inside a closed container -> container closed");
        Check(LootTakeJudge.Judge(true, false, true, false, true, T, T) == LootTakeOutcome.TimedOut, "no answer for the timeout -> timed out");
        Check(LootTakeJudge.Judge(true, true, false, true, true, 900, T) == LootTakeOutcome.Taken, "in a pack wins over a stale refusal");
    }

    // ── Covering AC's loot window ───────────────────────────────────────

    private static void CoverChecks()
    {
        Check(LootCover.Plausible(100, 200, 400, 600), "an ordinary box is plausible");
        Check(!LootCover.Plausible(100, 200, 100, 600), "an empty box isn't");
        Check(!LootCover.Plausible(0, 0, 20000, 600), "an absurd box isn't");
        Check(!LootCover.Plausible(-9000, 0, 10, 10), "a far-off box isn't");

        Check(LootCover.Covers(100, 200, 300, 400, 100, 200, 400, 600), "exactly its box -> covers");
        Check(LootCover.Covers(90, 190, 400, 500, 100, 200, 400, 600), "bigger around it -> covers");
        Check(LootCover.Covers(100.5f, 200.5f, 299.5f, 399.5f, 100, 200, 400, 600), "within a pixel -> covers");
        Check(!LootCover.Covers(110, 200, 300, 400, 100, 200, 400, 600), "moved right -> doesn't");
        Check(!LootCover.Covers(100, 200, 250, 400, 100, 200, 400, 600), "too narrow -> doesn't");
        Check(!LootCover.Covers(100, 200, 300, 350, 100, 200, 400, 600), "too short -> doesn't");

        var (x, y, w, h) = LootCover.Place(100, 200, 400, 600, 210, 220, 150, 150);
        Check(x == 100 && y == 200 && w == 300 && h == 400, "placed at AC's corner, AC's size");
        Check(LootCover.Covers(x, y, w, h, 100, 200, 400, 600), "and then it covers");
        (_, _, w, h) = LootCover.Place(100, 200, 200, 260, 210, 220, 150, 150);
        Check(w == 210 && h == 220, "never below its own smallest size");
        (_, _, w, h) = LootCover.Place(100, 200, 400, 600, 210, 220, 500, 450);
        Check(w == 500 && h == 450, "never smaller than it is now");
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static bool Same(uint[] got, params uint[] want) => got.SequenceEqual(want);

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine($"[FAIL] {what}");
    }
}
