using System.Globalization;
using RynthCore.Engine.UI.Data;

namespace MetaEditTests;

/// <summary>
/// The Meta editor's rules without AC or ImGui: what a new state may be called, when an edit is
/// saved, which file is backed up once per session, the "Set current" landblock / landcell text,
/// and the rule edits behind "+ New state..." and "+ Add".
/// </summary>
internal static class Program
{
    private static int _checks, _failed;
    private static string _case = "";

    private static int Main()
    {
        StateNames();
        AutosaveDebounce();
        BackupOncePerSession();
        LocationText();
        Placeholder();
        AddCondition();
        AddAction();
        TakesData();
        NoKillsMinutes();
        SameContentAndLocate();
        RuleNames();
        StateClock();
        RowTextLeaves();
        RowTextLists();
        RowTextActions();
        SaveIndicator();
        EmbedLoadedMarker();
        ClassicRuleDraft();
        ClassicRuleNumbers();

        Console.WriteLine();
        Console.WriteLine(_failed == 0 ? $"PASS ({_checks} checks)" : $"FAIL: {_failed} of {_checks} checks");
        return _failed == 0 ? 0 : 1;
    }

    // ── "Embed loaded" (2026-11-30): the marker goes to RynthAi once ───────

    private static void EmbedLoadedMarker()
    {
        Case("embed loaded marker");
        Eq(MetaRuleEdit.RouteName("Hunt" + MetaRuleEdit.LoadedMarker), "Hunt", "the route name without the marker");
        Eq(MetaRuleEdit.RouteName("Hunt"), "Hunt", "a plain name is left alone");
        Eq(MetaRuleEdit.RouteName("Route 2;LOADED"), "Route 2", "any case");

        var rule = new MetaRuleDto { Action = MetaRuleEdit.DoAll };
        rule.ActionChildren.Add(new MetaRuleDto { Action = 1, ActionData = "/say a;loaded" });   // a chat command is not touched
        rule.ActionChildren.Add(new MetaRuleDto { Action = MetaRuleEdit.EmbedNav, ActionData = "Hunt" + MetaRuleEdit.LoadedMarker });
        MetaRuleDto sent = rule.Clone();
        Eq(MetaRuleEdit.StripLoadedMarker(rule), true, "a marker was there");
        Eq(rule.ActionChildren[1].ActionData, "Hunt", "stripped from the DoAll step");
        Eq(rule.ActionChildren[0].ActionData, "/say a;loaded", "other actions keep their text");
        Eq(sent.ActionChildren[1].ActionData, "Hunt;loaded", "the copy sent to RynthAi keeps it");
        Eq(MetaRuleEdit.StripLoadedMarker(rule), false, "nothing left to strip");

        // The rule RynthAi keeps is the plain one: Locate finds it again by content.
        var list = new List<MetaRuleDto> { new() { Action = 1, ActionData = "/say x" }, rule.Clone() };
        Eq(MetaRuleEdit.Locate(list, rule, 0), 1, "found by content after the strip");
    }

    // ── The "Saved" indicator waits for RynthAi's answer (2026-11-01) ───────

    private static void SaveIndicator()
    {
        Case("save indicator follows RynthAi's result");
        var w = new MetaSaveWatch();
        var loaded = new MetaSaveResult { Seq = 1, Ok = true, Text = "Loaded farm.af" };
        Eq(w.State(0, loaded, 0), MetaSaveState.Saved, "nothing sent: saved");

        w.Sent(1000, loaded.Seq, 0);
        Eq(w.State(1100, loaded, 0), MetaSaveState.Saving, "sent, no answer yet");
        var saved = new MetaSaveResult { Seq = 2, Ok = true, Text = "Saved farm.af (3 rules)" };
        Eq(w.State(1200, saved, 0), MetaSaveState.Saved, "answered: saved");
        Eq(w.State(99999, saved, 0), MetaSaveState.Saved, "and stays saved");

        w.Sent(2000, saved.Seq, 0);
        var failed = new MetaSaveResult { Seq = 3, Ok = false, Text = "NOT saved to farm.af: the file is open in another program." };
        Eq(w.State(2100, failed, 0), MetaSaveState.Failed, "answered: failed");
        Eq(w.State(60000, failed, 0), MetaSaveState.Failed, "a failure stays up until the next result");
        w.Sent(61000, failed.Seq, 0);
        Eq(w.State(61100, failed, 0), MetaSaveState.Saving, "the next change waits again");
        Eq(w.State(61200, new MetaSaveResult { Seq = 4, Ok = true }, 0), MetaSaveState.Saved, "and its save clears the failure");

        w.Sent(70000, 4, 0);
        Eq(w.State(70000 + MetaSaveWatch.ConfirmMs - 1, new MetaSaveResult { Seq = 4 }, 0), MetaSaveState.Saving, "still waiting just before the limit");
        Eq(w.State(70000 + MetaSaveWatch.ConfirmMs, new MetaSaveResult { Seq = 4 }, 0), MetaSaveState.Unconfirmed, "no answer: not confirmed (it used to say Saved)");

        var d = new MetaSaveWatch();
        d.Sent(0, 4, 7);
        Eq(d.State(10, new MetaSaveResult { Seq = 4 }, 8), MetaSaveState.NotSent, "the command never reached RynthAi");
        d.Sent(20, 4, 8);   // a second change in the same burst
        Eq(d.State(30, new MetaSaveResult { Seq = 4 }, 8), MetaSaveState.NotSent, "a dropped command earlier in the burst still shows");

        var old = new MetaSaveWatch();
        old.Sent(0, 0, 0);
        Eq(old.State(100, null, 0), MetaSaveState.Saving, "a RynthAi without results: the old timer");
        Eq(old.State(MetaSaveWatch.LegacySavingMs, null, 0), MetaSaveState.Saved, "then saved, as before");

        var r = new MetaSaveWatch();
        r.Sent(0, 1, 0);
        r.Reset();
        Eq(r.State(MetaSaveWatch.ConfirmMs * 2, new MetaSaveResult { Seq = 1 }, 0), MetaSaveState.Saved, "reopened panel: nothing pending");
    }

    // ── New state names ──────────────────────────────────────────────────

    private static void StateNames()
    {
        Case("new state names");
        string[] states = { "Default", "Combat", "Loot Run" };
        Eq(MetaStateName.Problem("  Buff  ", states, out string n), null, "a new name is fine");
        Eq(n, "Buff", "trimmed");
        True(MetaStateName.Problem("", states, out _) != null, "empty refused");
        True(MetaStateName.Problem("   ", states, out _) != null, "blank refused");
        True(MetaStateName.Problem(null, states, out _) != null, "null refused");
        True(MetaStateName.Problem("Combat", states, out _) != null, "duplicate refused");
        True(MetaStateName.Problem(" combat ", states, out _)?.Contains("Combat") == true, "duplicate ignoring case, names the existing one");
        True(MetaStateName.Problem("loot run", states, out _) != null, "duplicate with a space, any case");
        True(MetaStateName.Problem("A{b}", states, out _) != null, "braces refused (.af writes STATE: {name})");
        True(MetaStateName.Problem("a\tb", states, out _) != null, "tab refused");
        True(MetaStateName.Problem(new string('x', MetaStateName.MaxLength + 1), states, out _) != null, "too long refused");
        Eq(MetaStateName.Problem(new string('x', MetaStateName.MaxLength), states, out _), null, "longest allowed");
        Eq(MetaStateName.Problem("Default 2", states, out _), null, "a name containing an existing one is fine");
        Eq(MetaStateName.Problem("Ärger", Array.Empty<string>(), out _), null, "non-ASCII fine");
    }

    // ── Autosave ─────────────────────────────────────────────────────────

    private static void AutosaveDebounce()
    {
        Case("autosave debounce");
        var a = new MetaAutosave();
        False(a.Dirty, "clean at start");
        False(a.Due(10_000, typing: false), "nothing to save");
        False(a.Take(), "nothing to take");

        a.Changed(1000);
        True(a.Dirty, "dirty after a change");
        False(a.Due(1000 + 749, typing: false), "not before 750 ms");
        True(a.Due(1000 + 750, typing: false), "due at 750 ms");

        a.Changed(1500);   // another change restarts the clock
        False(a.Due(1000 + 800, typing: false), "a later change restarts the clock");
        True(a.Due(1500 + 750, typing: false), "due 750 ms after the last change");

        False(a.Due(1500 + 5000, typing: true), "never while a box is being typed in");
        True(a.Due(1500 + 5000, typing: false), "due as soon as the box is left");

        True(a.Take(), "take the pending edit");
        False(a.Dirty, "clean after taking");
        False(a.Due(99_999, typing: false), "nothing due after a save");

        a.Changed(2000);
        True(a.Take(), "a flush (Back / close / meta switch) takes it before the debounce");
        False(a.Take(), "only once");

        a.Changed(3000);
        a.Clear();
        False(a.Dirty, "Clear drops it (deleted rule / discarded draft)");

        // Typing burst: one save, not one per key.
        var b = new MetaAutosave();
        int saves = 0;
        for (int t = 0; t <= 3000; t += 16)
        {
            bool typing = t < 2000;
            if (typing && t % 160 == 0) b.Changed(t);   // a key every 160 ms for 2 s
            if (b.Due(t, typing) && b.Take()) saves++;
        }
        Eq(saves, 1, "a 2 s typing burst saves once, after the box is left");
    }

    // ── Backup ───────────────────────────────────────────────────────────

    private static void BackupOncePerSession()
    {
        Case("one backup per session");
        var p = new MetaBackupPlan();
        string farm = Path.Combine("C:\\Games", "RynthSuite", "RynthAi", "MetaFiles", "farm.af");
        Eq(p.Before(farm), (farm, farm + ".bak"), "first save backs the file up");
        Eq(p.Before(farm), null, "not again this session");
        Eq(p.Before(farm.ToUpperInvariant()), null, "same file in another case");
        string other = Path.ChangeExtension(farm, null) + "2.af";
        Eq(p.Before(other), (other, other + ".bak"), "another meta: its own backup");
        Eq(p.Before(farm), null, "switching back: still once per file");
        p.NewSession();
        Eq(p.Before(farm), (farm, farm + ".bak"), "a new session backs up again (overwrites the .bak)");
        Eq(p.Before(""), null, "a meta without a file: nothing");
        Eq(p.Before(null), null, "null path: nothing");

        string met = Path.ChangeExtension(farm, ".met");
        string metAf = Path.ChangeExtension(farm, ".af");
        var q = new MetaBackupPlan();
        Eq(q.Before(met), (metAf, metAf + ".bak"), "a .met meta saves as the .af beside it: that is what is backed up");
        Eq(MetaBackupPlan.WrittenFile(farm), farm, ".af written as is");
    }

    // ── Set current ──────────────────────────────────────────────────────

    private static void LocationText()
    {
        Case("set current (landblock / landcell)");
        Eq(MetaLocation.LandblockText(0xA9B4001C), "A9B40000", "landblock: 8 digits, low word zero");
        Eq(MetaLocation.LandcellText(0xA9B4001C), "A9B4001C", "landcell: the whole cell");
        Eq(MetaLocation.LandcellText(0x00070143), "00070143", "leading zeros kept");
        Eq(MetaLocation.Text(16, 0x8B370105), "8B370000", "Landblock == is condition 16");
        Eq(MetaLocation.Text(17, 0x8B370105), "8B370105", "Landcell == is condition 17");
        Eq(MetaLocation.Text(15, 0x8B370105), null, "other conditions: none");
        True(MetaLocation.TakesPosition(16) && MetaLocation.TakesPosition(17) && !MetaLocation.TakesPosition(18), "TakesPosition");

        // A copy of RynthAi's MetaManager reading (Landblock_EQ / Landcell_EQ); RynthAiHostTests
        // run the real one against MetaLocation.
        foreach (uint cell in new uint[] { 0xA9B4001C, 0x00070143, 0x0000FFFF, 0x00010001, 0xFFFF0100, 0x12340031 })
        {
            True(BlockMatches(MetaLocation.LandblockText(cell), cell), $"landblock text matches its own cell {cell:X8}");
            True(CellMatches(MetaLocation.LandcellText(cell), cell), $"landcell text matches its own cell {cell:X8}");
            False(BlockMatches(MetaLocation.LandblockText(cell), cell ^ 0x00010000), $"not the next landblock {cell:X8}");
            False(CellMatches(MetaLocation.LandcellText(cell), cell ^ 1), $"not the next cell {cell:X8}");
        }
    }

    private static bool BlockMatches(string data, uint cellId)
    {
        uint landblock = cellId >> 16;
        if (uint.TryParse(data, NumberStyles.HexNumber, null, out uint hex))
        {
            if (hex > 0xFFFF) hex >>= 16;
            return landblock == hex;
        }
        return false;
    }

    private static bool CellMatches(string data, uint cellId) =>
        uint.TryParse(data, NumberStyles.HexNumber, null, out uint hex) && cellId == hex;

    // ── Rule edits ───────────────────────────────────────────────────────

    private static void Placeholder()
    {
        Case("a new state's first rule");
        MetaRuleDto r = MetaRuleEdit.Placeholder("Buff");
        Eq(r.State, "Buff", "in the new state");
        Eq(r.Condition, 0, "Never");
        Eq(r.Action, 0, "None");
        True(r.Enabled, "enabled (it can't fire anyway)");
        True(MetaRuleEdit.IsPlaceholder(r), "is the placeholder");
        r.ActionData = "x";
        False(MetaRuleEdit.IsPlaceholder(r), "with data it isn't");
        False(MetaRuleEdit.IsPlaceholder(new MetaRuleDto { Condition = 1 }), "Always isn't");
    }

    private static void AddCondition()
    {
        Case("+ Add condition");
        var r = new MetaRuleDto { State = "S", Condition = 16, ConditionData = "A9B40000" };
        True(MetaRuleEdit.CanAddCondition(r), "can add to a single condition");
        MetaRuleEdit.AddCondition(r);
        Eq(r.Condition, MetaRuleEdit.All, "a single condition becomes an All");
        Eq(r.ConditionData, "", "the All has no data");
        Eq(r.Children.Count, 2, "old + new");
        Eq(r.Children[0].Condition, 16, "the old condition first");
        Eq(r.Children[0].ConditionData, "A9B40000", "with its data");
        Eq(r.Children[1].Condition, MetaRuleEdit.Never, "the new one is Never until picked");
        Eq(r.Children[1].State, "S", "same state");
        MetaRuleEdit.AddCondition(r);
        Eq(r.Children.Count, 3, "an All gets one more");

        var any = new MetaRuleDto { Condition = MetaRuleEdit.Any };
        MetaRuleEdit.AddCondition(any);
        Eq(any.Children.Count, 1, "an empty Any gets its first");

        var not = new MetaRuleDto { Condition = MetaRuleEdit.Not };
        True(MetaRuleEdit.CanAddCondition(not), "an empty Not can take one");
        MetaRuleEdit.AddCondition(not);
        Eq(not.Children.Count, 1, "Not got its operand");
        False(MetaRuleEdit.CanAddCondition(not), "a full Not can't");
        MetaRuleEdit.AddCondition(not);
        Eq(not.Children.Count, 1, "adding to a full Not does nothing");
        Eq(not.Condition, MetaRuleEdit.Not, "still a Not");
    }

    private static void AddAction()
    {
        Case("+ Add action");
        var r = new MetaRuleDto { Action = 1, ActionData = "/say hi" };
        MetaRuleEdit.AddAction(r);
        Eq(r.Action, MetaRuleEdit.DoAll, "a single action becomes a DoAll");
        Eq(r.ActionData, "", "the DoAll has no data");
        Eq(r.ActionChildren.Count, 2, "old + new");
        Eq(r.ActionChildren[0].ActionData, "/say hi", "old first, data kept");
        Eq(r.ActionChildren[1].Action, MetaRuleEdit.NoAction, "the new one is None until picked");
        MetaRuleEdit.AddAction(r);
        Eq(r.ActionChildren.Count, 3, "a DoAll gets one more");
    }

    private static void TakesData()
    {
        Case("which conditions / actions have a value");
        foreach (int c in new[] { 0, 1, 7, 8, 9, 14, 18, 19, 28, 2, 3, 20 })
            False(MetaRuleEdit.ConditionTakesData(c), $"condition {c} has no value");
        foreach (int c in new[] { 4, 5, 6, 10, 11, 12, 13, 15, 16, 17, 21, 22, 23, 24, 25, 26, 27, 29, 30, 31, 32, 33, 34, 35 })
            True(MetaRuleEdit.ConditionTakesData(c), $"condition {c} has a value");
        foreach (int a in new[] { 0, 4, 6, 10, 15 })
            False(MetaRuleEdit.ActionTakesData(a), $"action {a} has no value");
        foreach (int a in new[] { 1, 2, 3, 5, 7, 8, 9, 11, 12, 13, 14 })
            True(MetaRuleEdit.ActionTakesData(a), $"action {a} has a value");

        Case("a new rule is added once filled in");
        False(MetaRuleEdit.ReadyToAdd(new MetaRuleDto { Condition = 1, Action = 1 }), "Always -> Chat with no command: not yet");
        True(MetaRuleEdit.ReadyToAdd(new MetaRuleDto { Condition = 1, Action = 1, ActionData = "/say hi" }), "Always -> /say hi");
        False(MetaRuleEdit.ReadyToAdd(new MetaRuleDto { Condition = 1, Action = 1, ActionData = "   " }), "blank command: not yet");
        False(MetaRuleEdit.ReadyToAdd(new MetaRuleDto { Condition = 16, Action = 6 }), "Landblock with no value: not yet");
        True(MetaRuleEdit.ReadyToAdd(new MetaRuleDto { Condition = 16, ConditionData = "A9B40000", Action = 6 }), "Landblock -> Return");
        True(MetaRuleEdit.ReadyToAdd(MetaRuleEdit.Placeholder("S")), "Never -> None");
        var all = new MetaRuleDto { Condition = MetaRuleEdit.All, Action = 6 };
        False(MetaRuleEdit.ReadyToAdd(all), "an empty All: not yet");
        all.Children.Add(new MetaRuleDto { Condition = 4 });
        False(MetaRuleEdit.ReadyToAdd(all), "an All with an empty Chat Message: not yet");
        all.Children[0].ConditionData = "hello";
        True(MetaRuleEdit.ReadyToAdd(all), "All(Chat Message: hello) -> Return");
        var doAll = new MetaRuleDto { Condition = 1, Action = MetaRuleEdit.DoAll };
        False(MetaRuleEdit.ReadyToAdd(doAll), "an empty DoAll: not yet");
        doAll.ActionChildren.Add(new MetaRuleDto { Action = 2 });
        False(MetaRuleEdit.ReadyToAdd(doAll), "DoAll(Set Meta State with no state): not yet");
        doAll.ActionChildren[0].ActionData = "Buff";
        True(MetaRuleEdit.ReadyToAdd(doAll), "DoAll(Set Meta State Buff)");
    }

    // ── No Kills Within Minutes (2026-10-06) ─────────────────────────────

    private static void NoKillsMinutes()
    {
        Case("No Kills Within Minutes: the minutes box");
        Eq(MetaRuleEdit.NoKillsWithinMinutes, 35, "RynthAi's enum value (appended after Vitae % >=)");
        True(MetaRuleEdit.ConditionTakesData(MetaRuleEdit.NoKillsWithinMinutes), "takes a value");
        False(MetaRuleEdit.ReadyToAdd(new MetaRuleDto { Condition = 35, Action = 6 }), "no minutes yet: not added");
        True(MetaRuleEdit.ReadyToAdd(new MetaRuleDto { Condition = 35, ConditionData = "5", Action = 6 }), "5 minutes -> Return");
        foreach (string ok in new[] { "5", "0", "2.5", " 10 ", "0,5", "1e1" })
            True(MetaRuleEdit.MinutesOk(ok), $"'{ok}' is minutes");
        foreach (string bad in new[] { "", "abc", "-1", "5m", "NaN", "Infinity" })
            False(MetaRuleEdit.MinutesOk(bad), $"'{bad}' is not");
        False(MetaRuleEdit.NoKillsTooltip("5").Contains("isn't a number"), "a number: the plain explanation");
        True(MetaRuleEdit.NoKillsTooltip("five").Contains("never holds"), "not a number: says it never holds");
        False(MetaRuleEdit.NoKillsTooltip("").Contains("isn't a number"), "empty: the plain explanation");
    }

    private static void SameContentAndLocate()
    {
        Case("finding the edited rule again");
        MetaRuleDto R(string state, int cond, string data) => new() { State = state, Condition = cond, ConditionData = data, Action = 1, ActionData = "/x" };
        var a = R("S", 4, "a");
        var b = R("S", 4, "b");
        var c = R("T", 4, "a");
        True(MetaRuleEdit.SameContent(a, a.Clone()), "a clone is the same");
        var fired = a.Clone();
        fired.LastFiredMs = 5;
        True(MetaRuleEdit.SameContent(a, fired), "LastFiredMs doesn't count");
        False(MetaRuleEdit.SameContent(a, b), "data differs");
        False(MetaRuleEdit.SameContent(a, c), "state differs");
        var child1 = a.Clone(); child1.Children.Add(R("S", 1, ""));
        var child2 = a.Clone(); child2.Children.Add(R("S", 0, ""));
        False(MetaRuleEdit.SameContent(child1, child2), "children compared");
        False(MetaRuleEdit.SameContent(a, child1), "child count compared");

        var list = new List<MetaRuleDto> { b, a, c };
        Eq(MetaRuleEdit.Locate(list, a, 1), 1, "still at its index");
        Eq(MetaRuleEdit.Locate(list, a, 0), 1, "moved: found by content");
        Eq(MetaRuleEdit.Locate(list, R("S", 4, "zzz"), 2), 2, "not in the snapshot yet: the hint");
        Eq(MetaRuleEdit.Locate(list, a, 7), 1, "a hint past the end: found");
        var dupes = new List<MetaRuleDto> { a.Clone(), b, a.Clone(), c, a.Clone() };
        Eq(MetaRuleEdit.Locate(dupes, a, 3), 2, "duplicates: the nearest to the hint");
    }

    // ── Checks ───────────────────────────────────────────────────────────

    // ── Rule list text (MetaRowText) ─────────────────────────────────────

    private static MetaRuleDto Cnd(int condition, string data = "", params MetaRuleDto[] kids)
    {
        var r = new MetaRuleDto { Condition = condition, ConditionData = data };
        r.Children.AddRange(kids);
        return r;
    }

    private static MetaRuleDto Act(int action, string data = "", params MetaRuleDto[] kids)
    {
        var r = new MetaRuleDto { Action = action, ActionData = data };
        r.ActionChildren.AddRange(kids);
        return r;
    }

    private static string CondLine(MetaRuleDto c, MetaTextContext? ctx = null) =>
        MetaRowText.Plain(MetaRowText.ConditionCompact(c, ctx ?? new MetaTextContext()));

    private static string ActLine(MetaRuleDto a, MetaTextContext? ctx = null) =>
        MetaRowText.Plain(MetaRowText.ActionCompact(a, ctx ?? new MetaTextContext()));

    private static string Lines(MetaLine[] lines)
    {
        var parts = new List<string>();
        foreach (MetaLine l in lines)
            parts.Add($"{l.Depth}{(l.Slot ? "s" : "")}:{l.Plain()}");
        return string.Join(" | ", parts);
    }

    private static void RuleNames()
    {
        Case("rule names");
        var a = new MetaRuleDto { State = "Hunt", Condition = 1, Action = 1, ActionData = "/x", Name = "Start" };
        var b = a.Clone();
        Eq(b.Name, "Start", "Clone keeps the name");
        True(MetaRuleEdit.SameContent(a, b), "same name, same content");
        b.Name = "Other";
        False(MetaRuleEdit.SameContent(a, b), "a renamed rule is a different rule (Locate, delete confirm)");

        var placeholder = MetaRuleEdit.Placeholder("Loot");
        True(MetaRuleEdit.IsPlaceholder(placeholder), "an unnamed Never -> None is a placeholder");
        placeholder.Name = "Parked";
        False(MetaRuleEdit.IsPlaceholder(placeholder), "a named one isn't (delete asks first)");

        Eq(MetaRuleEdit.CleanName("a\r\nb\tc"), "a  b c", "one line");
        Eq(MetaRuleEdit.CleanName(" keep the space "), " keep the space ", "ends kept while typing (trimmed when sent)");
        Eq(MetaRuleEdit.CleanName(new string('x', 200)).Length, MetaRuleEdit.MaxNameLength, "cut to the longest name");
        Eq(MetaRuleEdit.CleanName(null), "", "null");
    }

    private static void StateClock()
    {
        Case("seconds in state / watchdog clock");
        var clock = new MetaStateClock();
        False(clock.Known, "nothing before a snapshot");
        Eq(clock.WatchdogLeft(0, out _), -1.0, "no watchdog before a snapshot");
        clock.Snapshot(new MetaStateSnapshot { SecondsInState = 10, WatchdogActive = true, WatchdogState = "Default", WatchdogSecondsRemaining = 30 }, 1000);
        True(clock.Known, "known");
        Eq(clock.SecondsInState(1000), 10.0, "as snapshotted");
        Eq(clock.SecondsInState(3500), 12.5, "counted on between snapshots");
        Eq(clock.SecondsInState(500), 10.0, "a clock that went back doesn't count down");
        Eq(clock.WatchdogLeft(3500, out string wdState), 27.5, "watchdog counts down");
        Eq(wdState, "Default", "and says where it goes");
        Eq(clock.WatchdogLeft(100_000, out _), 0.0, "never below 0");
        clock.StateSet(4000);
        Eq(clock.SecondsInState(4000), 0.0, "a state picked in the panel starts at 0");
        Eq(clock.WatchdogLeft(4000, out _), -1.0, "...and drops the old state's watchdog");
        clock.Snapshot(new MetaStateSnapshot { SecondsInState = 3 }, 5000);
        Eq(clock.WatchdogLeft(5000, out _), -1.0, "no watchdog set");
        clock.Snapshot(null, 6000);
        False(clock.Known, "a RynthAi without the snapshot");

        Eq(MetaStateClock.Format(42.9), "42 s", "whole seconds");
        Eq(MetaStateClock.Format(3599), "3599 s", "seconds under an hour (rules count seconds)");
        Eq(MetaStateClock.Format(3723), "1:02:03", "h:mm:ss from an hour");
        Eq(MetaStateClock.Format(-5), "0 s", "never negative");
    }

    private static void RowTextLeaves()
    {
        Case("row text: conditions");
        Eq(CondLine(Cnd(10, "Prismatic Taper,50")), "Count Prismatic Taper ≤ 50", "item count <=");
        Eq(CondLine(Cnd(11, "Prismatic Taper, 50")), "Count Prismatic Taper ≥ 50", "item count >=, spaces trimmed");
        Eq(CondLine(Cnd(10, "Foo, Bar,3")), "Count Foo, Bar ≤ 3", "a comma in the item name: the count is after the last one");
        Eq(CondLine(Cnd(16, "5c45")), "Landblock 5C45", "landblock upper-cased");
        Eq(CondLine(Cnd(26, "getcharintprop[25]<30")), "Expr getcharintprop[25]<30", "expression");
        Eq(CondLine(Cnd(4, "")), "Chat matches (not set)", "an empty pattern says so");
        Eq(CondLine(Cnd(12, "Drudge|Mite{1,2},20,3")), "Mobs Drudge|Mite{1,2} ≥ 3 within 20", "mob name regex with a comma");
        Eq(CondLine(Cnd(13, "1,20")), "Priority mobs ≥ 1 within 20", "priority mobs");
        Eq(CondLine(Cnd(15, "")), "No mobs within 20 (default)", "no mobs: RynthAi's default distance");
        Eq(CondLine(Cnd(24, "250")), "Burden ≥ 250%", "burden");
        Eq(CondLine(Cnd(35, "2.5")), "No kill for 2.5 min", "no kills");
        Eq(CondLine(Cnd(6, "10")), "In state ≥ 10 s", "seconds in state");
        Eq(CondLine(Cnd(99, "x")), "Condition 99 x", "an unknown condition shows its number and data");

        var ctx = new MetaTextContext { SpellName = id => id == 2293 ? "Strength Other VI" : null };
        Eq(CondLine(Cnd(22, "2293,30"), ctx), "Spell Strength Other VI ≥ 30 s left", "spell by name");
        False(ctx.MissedSpellName, "no name missed yet");
        Eq(CondLine(Cnd(23, "512,305"), ctx), "Spell 512 ≤ 305 s left", "unknown spell: its id");
        True(ctx.MissedSpellName, "a missed name is noted (rebuild once the spell table loads)");
    }

    private static void RowTextLists()
    {
        Case("row text: all / any / not");
        var ctx = new MetaTextContext();
        MetaRuleDto one = Cnd(2, "", Cnd(16, "5C45"));
        Eq(CondLine(one), "Landblock 5C45", "an All of one is that condition");
        Eq(Lines(MetaRowText.ConditionLines(one, ctx)), "0:Landblock 5C45", "...on one line, no slot");

        MetaRuleDto andNot = Cnd(2, "", Cnd(26, "a<1"), Cnd(20, "", Cnd(22, "512,305")));
        Eq(CondLine(andNot), "Expr a<1 and not Spell 512 ≥ 305 s left", "compact: and, not");
        Eq(Lines(MetaRowText.ConditionLines(andNot, ctx)), "0s:Expr a<1 | 0s:and not Spell 512 ≥ 305 s left",
            "full: one line per condition, the second joined by and");

        MetaRuleDto anyAll = Cnd(3, "", Cnd(1), Cnd(2, "", Cnd(8), Cnd(9)));
        Eq(CondLine(anyAll), "Always or (Vendor open and Vendor closed)", "compact: nested list in brackets");
        Eq(Lines(MetaRowText.ConditionLines(anyAll, ctx)),
            "0s:Always | 0s:or all of | 1s:Vendor open | 1s:and Vendor closed", "full: nested list under an 'or all of' line");

        MetaRuleDto notAll = Cnd(20, "", Cnd(2, "", Cnd(8), Cnd(9)));
        Eq(CondLine(notAll), "not (Vendor open and Vendor closed)", "compact: not of a list");
        Eq(Lines(MetaRowText.ConditionLines(notAll, ctx)), "0:not all of | 1s:Vendor open | 1s:and Vendor closed", "full: not all of");

        Eq(CondLine(Cnd(3)), "any of (nothing)", "an empty Any says so");
        Eq(CondLine(Cnd(20)), "not (nothing)", "an empty Not says so");
        Eq(CondLine(Cnd(20, "", Cnd(20, "", Cnd(1)))), "not not Always", "not not");

        MetaRuleDto deep = Cnd(1);
        for (int i = 0; i < 20; i++) deep = Cnd(20, "", deep);
        True(MetaRowText.ConditionLines(deep, ctx).Length == 1, "a very deep chain stops (no runaway recursion)");
    }

    private static void RowTextActions()
    {
        Case("row text: actions");
        var ctx = new MetaTextContext { States = new[] { "Default", "ReBuff" } };
        Eq(ActLine(Act(1, "/vt opt set enablecombat true"), ctx), "/vt opt set enablecombat true", "a command reads as itself");
        Eq(ActLine(Act(1, "hello"), ctx), "Chat hello", "plain chat text");
        Eq(ActLine(Act(1, ""), ctx), "Chat (empty)", "an empty chat command says so");
        Eq(ActLine(Act(2, "rebuff"), ctx), "→ rebuff", "set state (a state in any case exists)");
        MetaSeg[] missing = MetaRowText.ActionLeaf(Act(2, "ReBuf"), ctx);
        Eq(MetaRowText.Plain(missing), "→ ReBuf (no such state)", "set state to a missing state");
        True(Array.Exists(missing, s => s.Tone == MetaTone.Warn), "...in the warning colour");
        Eq(ActLine(Act(5, "ReBuff"), ctx), "Call → ReBuff", "call state");
        Eq(ActLine(Act(9, "Default;5;30"), ctx), "Watchdog 5 m in 30 s → Default", "watchdog");
        Eq(ActLine(Act(3, "Tusker_Abode;205"), ctx), "Nav Tusker_Abode", "embedded nav: the name before ';'");
        Eq(ActLine(Act(3, "Patrol"), ctx), "Nav Patrol (dungeon patrol)", "Patrol: RynthAi's dungeon patrol");
        var withPatrolRoute = new MetaTextContext { RouteExists = n => n.Equals("patrol", StringComparison.OrdinalIgnoreCase) };
        Eq(ActLine(Act(3, "Patrol"), withPatrolRoute), "Nav Patrol", "...unless a route is called Patrol");
        Eq(ActLine(Act(12, "EnableBuffing;False"), ctx), "Set EnableBuffing = False", "set option");
        Eq(ActLine(Act(11, "doors;OpenDoors"), ctx), "Get option OpenDoors → doors", "get option (variable;option)");
        Eq(ActLine(Act(0), ctx), "None", "none");

        MetaRuleDto all = Act(4, "", Act(1, "/a"), Act(4, "", Act(2, "Default")), Act(6));
        Eq(Lines(MetaRowText.ActionLines(all, ctx)), "0:/a | 0:→ Default | 0:Return from call", "DoAll: one line per action, nested DoAll flattened");
        Eq(ActLine(all, ctx), "/a  ·  → Default  ·  Return from call", "compact: joined by a dot");
        Eq(ActLine(Act(4), ctx), "do all (nothing)", "an empty DoAll says so");
    }


    // ── The Classic look's Meta Rule window (2026-12-11) ──────────────────

    private static void ClassicRuleDraft()
    {
        Case("classic rule draft");
        var rule = new MetaRuleDto { State = "Hunt", Condition = 5, ConditionData = "5", Action = 1, ActionData = "/say full", Name = "packs", Enabled = false };
        MetaRuleDraft d = MetaRuleDraft.Of(rule, 3);
        Eq(d.Changed, false, "a draft of a rule starts unchanged");
        Eq(d.Index, 3, "it knows where the rule is");
        d.ConditionData = " 6 ";
        Eq(d.Changed, true, "typing changes it");
        MetaRuleDto built = d.Build();
        Eq(built.ConditionData, "6", "values are trimmed");
        Eq(built.Name, "packs", "the rule's name is kept");
        Eq(built.Enabled, false, "on/off is kept");
        Eq(rule.ConditionData, "5", "the rule itself is untouched");

        d.State = "   ";
        Eq(d.Build().State, "Default", "a blank state is Default");
        d.State = "a{b";
        True(d.StateProblem() != null, "braces are refused");
        d.State = "Hunt";
        Eq(d.StateProblem(), null, "a plain state is fine");

        // Plain -> All keeps the old condition as the first part; back to plain drops the parts.
        d.SetCondition(MetaRuleEdit.All);
        Eq(d.Children.Count, 1, "the old condition is the first part");
        Eq(d.Children[0].Condition, 5, "...with its kind");
        Eq(d.Children[0].ConditionData, "6", "...and its value");
        Eq(d.Build().ConditionData, "", "an All has no value of its own");
        d.SetCondition(MetaRuleEdit.Any);
        Eq(d.Children.Count, 1, "All -> Any keeps the parts");
        d.Children.Add(new MetaRuleDto { Condition = 7 });
        d.SetCondition(MetaRuleEdit.Not);
        Eq(d.Children.Count, 1, "Not of several parts: one part");
        Eq(d.Children[0].Condition, MetaRuleEdit.All, "...an All of them");
        Eq(d.Children[0].Children.Count, 2, "...holding both");
        d.SetCondition(6);
        Eq(d.Children.Count, 0, "back to plain: the parts go");
        Eq(d.Build().Children.Count, 0, "and none are sent");

        // Composite rules opened here keep their parts.
        var all = new MetaRuleDto { State = "Default", Condition = MetaRuleEdit.All, Action = MetaRuleEdit.DoAll };
        all.Children.Add(new MetaRuleDto { Condition = 4, ConditionData = "hi" });
        all.ActionChildren.Add(new MetaRuleDto { Action = 1, ActionData = "/a" });
        all.ActionChildren.Add(new MetaRuleDto { Action = 2, ActionData = "Next" });
        MetaRuleDraft c = MetaRuleDraft.Of(all, 0);
        Eq(c.Changed, false, "an All rule opens unchanged");
        Eq(c.Build().Children.Count, 1, "its parts are sent back as they were");
        Eq(c.Build().ActionChildren.Count, 2, "its steps too");
        c.SetAction(1);
        Eq(c.Build().ActionChildren.Count, 0, "a plain action drops the steps");
        c.SetAction(MetaRuleEdit.DoAll);
        Eq(c.ActionChildren.Count, 1, "plain -> All: the old action is the first step");

        // Kinds with nothing to type send no value.
        MetaRuleDraft n = MetaRuleDraft.Of(rule, 0);
        n.SetAction(MetaRuleEdit.NoAction);
        Eq(n.Build().ActionData, "", "None sends no text");
        n.SetCondition(1);
        Eq(n.Build().ConditionData, "", "Always sends no value");

        MetaRuleDraft fresh = MetaRuleDraft.New("Combat");
        Eq(fresh.IsNew, true, "a new draft");
        Eq(fresh.Changed, true, "a new rule can always be added");
        Eq(fresh.Build().State, "Combat", "in the state given");
        Eq(fresh.Build().Condition, MetaRuleDraft.Always, "Always");
        Eq(fresh.Build().Action, MetaRuleEdit.NoAction, "doing nothing until an action is picked");
        Eq(MetaRuleDraft.New("").Build().State, "Default", "no state: Default");
    }

    private static void ClassicRuleNumbers()
    {
        Case("classic rule N / N2");
        // Pack Slots <= 5: one number, no text.
        MetaRuleDraft p = MetaRuleDraft.Of(new MetaRuleDto { State = "Hunt", Condition = 5, ConditionData = "5", Action = 1, ActionData = "/a" }, 0);
        Eq(p.Numbers?.NLabel, "Slots", "Pack Slots has N");
        Eq(p.NumberText(false), "5", "N is its value");
        Eq(p.NumberText(true), "", "no N2");
        p.StepNumber(false, 1);
        Eq(p.Build().ConditionData, "6", "+ steps it up");
        p.StepNumber(false, -10);
        Eq(p.Build().ConditionData, "0", "never under 0");
        p.SetNumber(false, "abc");
        Eq(p.Build().ConditionData, "0", "a typed word is left out");
        p.SetNumber(false, "12");
        Eq(p.Build().ConditionData, "12", "a typed number goes in");

        // Monster Priority Count Within Dist: count,distance.
        MetaRuleDraft m = MetaRuleDraft.Of(new MetaRuleDto { Condition = 13, ConditionData = "1,20" }, 0);
        Eq(m.NumberText(false), "1", "N is the count");
        Eq(m.NumberText(true), "20", "N2 the distance");
        m.StepNumber(true, 1);
        Eq(m.Build().ConditionData, "1,21", "N2 + steps the distance");

        // Monster Name Count Within Dist: name regex,distance,count; a comma in the regex is fine.
        MetaRuleDraft n = MetaRuleDraft.Of(new MetaRuleDto { Condition = 12, ConditionData = "Drudge (Sneaker|Slinker),{1,2},15,3" }, 0);
        Eq(n.ConditionText, "Drudge (Sneaker|Slinker),{1,2}", "the text box shows the regex, commas and all");
        Eq(n.NumberText(false), "3", "N the count (last)");
        Eq(n.NumberText(true), "15", "N2 the distance");
        n.ConditionText = "Olthoi";
        Eq(n.Build().ConditionData, "Olthoi,15,3", "typing the name keeps the numbers");

        // Item count: name,count.
        MetaRuleDraft i = MetaRuleDraft.Of(new MetaRuleDto { Condition = 10, ConditionData = "Mana Stone,5" }, 0);
        Eq(i.ConditionText, "Mana Stone", "the item name");
        i.StepNumber(false, -1);
        Eq(i.Build().ConditionData, "Mana Stone,4", "N - on the count");

        // A value that doesn't read as numbers stays one typed value.
        MetaRuleDraft x = MetaRuleDraft.Of(new MetaRuleDto { Condition = 5, ConditionData = "$slots" }, 0);
        Eq(x.Numbers, null, "no numbers for an odd value");
        Eq(x.ConditionText, "$slots", "the text box has all of it");

        // Switching: N and N2 carry over (MossTank keeps them), the text too.
        MetaRuleDraft s1 = MetaRuleDraft.Of(new MetaRuleDto { Condition = 13, ConditionData = "2,30" }, 0);
        s1.SetCondition(12);
        Eq(s1.Build().ConditionData, ",30,2", "count and distance carried to the name count");
        s1.ConditionText = "Tusker";
        Eq(s1.Build().ConditionData, "Tusker,30,2", "then the name typed");
        s1.SetCondition(15);
        Eq(s1.Build().ConditionData, "2", "No Monsters Within Dist takes N");
        s1.SetCondition(4);
        Eq(s1.Build().ConditionData, "", "a text-only condition: no text carried from numbers");
        MetaRuleDraft s2 = MetaRuleDraft.Of(new MetaRuleDto { Condition = 4, ConditionData = "You have entered" }, 0);
        s2.SetCondition(26);
        Eq(s2.Build().ConditionData, "You have entered", "text to text keeps the text");
        s2.SetCondition(1);
        Eq(s2.Build().ConditionData, "", "Always has no value");

        // Minutes take decimals.
        MetaRuleDraft k = MetaRuleDraft.Of(new MetaRuleDto { Condition = MetaRuleEdit.NoKillsWithinMinutes, ConditionData = "2.5" }, 0);
        k.StepNumber(false, 1);
        Eq(k.Build().ConditionData, "3.5", "minutes step by one and keep the half");
    }


    private static void Case(string name)
    {
        _case = name;
        Console.WriteLine("== " + name);
    }

    private static void True(bool ok, string what)
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine($"  FAIL [{_case}] {what}");
    }

    private static void False(bool ok, string what) => True(!ok, what);

    private static void Eq<T>(T actual, T expected, string what)
    {
        _checks++;
        if (EqualityComparer<T>.Default.Equals(actual, expected)) return;
        _failed++;
        Console.WriteLine($"  FAIL [{_case}] {what}: expected <{expected}>, got <{actual}>");
    }
}
