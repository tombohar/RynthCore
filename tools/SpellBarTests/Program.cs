using RynthCore.Engine.Compatibility;
using RynthCore.Engine.UI.Data;

namespace SpellBarTests;

/// <summary>
/// SpellBarModel (AC's favourites lists read from a fake client memory, tabs, AC's open tab, the icon grid) and
/// SpellbarHidePolicy, alone and driven by a model of AC's combat panel window through combat-mode changes.
/// </summary>
internal static class Program
{
    private static int _checks, _failed;

    private static int Main()
    {
        ListWalk();
        Tabs();
        Grid();
        PolicyAlone();
        WindowModel();
        ItemSpells();
        WeaponSpecials();
        Console.WriteLine($"{_checks} check(s), {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    // ── Salvage material, weapon imbues and slayer (the item tooltip) ──

    private static void WeaponSpecials()
    {
        Check(WeaponSpecialsText.MaterialLine("Steel", "Salvage") == "Material: Steel", "salvage says its material");
        Check(WeaponSpecialsText.MaterialLine("Steel", "Salvaged Steel") == null && WeaponSpecialsText.MaterialLine("", "Salvage") == null,
            "no line when the name already says it, or there is no material");

        const string desc = "Property Details:\n- Armor Rending: 12.5% Ignored\n- Fire Damage: +3% Dmg\n- Fire Rending: +176% Dmg\n- Crippling Blow: 2.5x Crit Dmg";
        Check(WeaponSpecialsText.ImbueLine(0x0004 | 0x0200, desc) == "Imbues: Armor Rending 12.5%, Fire Rending +176%",
            "imbue strengths from the description; a plain damage line isn't the rending");
        Check(WeaponSpecialsText.ImbueLine(0x0002, desc) == "Imbues: Crippling Blow 2.5x", "crit damage as a multiplier");
        Check(WeaponSpecialsText.ImbueLine(0x0001 | 0x0400, "") == "Imbues: Critical Strike, Melee Defense imbue", "no description: the names alone");
        Check(WeaponSpecialsText.ImbueLine(0, desc) == null, "no imbue: no line");
        Check(WeaponSpecialsText.SlayerLine("Undead", 0) == "Slayer: Undead", "slayer without a bonus");
        Check(WeaponSpecialsText.SlayerLine("Undead", 1.5) == "Slayer: Undead (1.5x damage)", "slayer with the server's bonus");
    }

    // ── An item's spells vs the buffs cast on it (#rynth-issues 2026-12-01) ──

    private static void ItemSpells()
    {
        string Name(uint id) => id switch { 2149 => "Blessing of the Blade Turner", 4407 => "Acid Bane VI", 1 => "Strength", _ => "spell " + id };
        const uint Cast = ItemSpellText.CastOnItemFlag;
        var l = ItemSpellText.Lines(new uint[] { 2149, 4407 | Cast, 1 | Cast }, 3, Name);
        Check(l.Count == 2 && l[0] == "Spells: Blessing of the Blade Turner" && l[1] == "Buffs on it: Acid Bane VI, Strength",
            "a worn shirt: its own spell, then the banes cast on it, on their own line");
        l = ItemSpellText.Lines(new uint[] { 4407 | Cast }, 1, Name);
        Check(l.Count == 1 && l[0] == "Buffs on it: Acid Bane VI", "only buffs: no empty Spells line");
        l = ItemSpellText.Lines(new uint[] { 2149, 0x00010000 | 2149 }, 2, Name);
        Check(l.Count == 1 && l[0] == "Spells: Blessing of the Blade Turner", "the layer in the high word is ignored; a spell is listed once");
        Check(ItemSpellText.Lines(new uint[] { 2149 }, 0, Name).Count == 0, "count 0: no lines");
        Check(ItemSpellText.IsCastOnItem(4407 | Cast) && !ItemSpellText.IsCastOnItem(4407), "the flag is ACE's 0x80000000");
    }

    private static void Check(bool ok, string what)
    {
        _checks++;
        if (ok) { Console.WriteLine("[PASS] " + what); return; }
        _failed++;
        Console.WriteLine("[FAIL] " + what);
    }

    // ── AC's favourites lists (PackableList<uint>: node +0 spell, +4 next) ──

    /// <summary>A client memory of list nodes: address -> (spell, next). Unknown addresses can't be read.</summary>
    private sealed class FakeMemory
    {
        private readonly Dictionary<uint, (uint Spell, uint Next)> _nodes = new();
        public int Reads;

        /// <summary>Lays out <paramref name="spells"/> as a list from <paramref name="at"/> (0x10 apart); returns the head.</summary>
        public uint List(uint at, params uint[] spells)
        {
            for (int i = 0; i < spells.Length; i++)
                _nodes[at + (uint)i * 0x10] = (spells[i], i + 1 < spells.Length ? at + (uint)(i + 1) * 0x10 : 0);
            return spells.Length == 0 ? 0 : at;
        }

        public void Set(uint address, uint spell, uint next) => _nodes[address] = (spell, next);
        public void Forget(uint address) => _nodes.Remove(address);

        public SpellBarModel.Node Read(uint address)
        {
            Reads++;
            return _nodes.TryGetValue(address, out var n) ? new SpellBarModel.Node(true, n.Spell, n.Next) : new SpellBarModel.Node(false, 0, 0);
        }
    }

    private static bool Is(uint[] got, params uint[] want) => got.SequenceEqual(want);

    private static void ListWalk()
    {
        var m = new FakeMemory();
        uint head = m.List(0x1000, 2074, 1636, 4325);
        Check(Is(SpellBarModel.ReadList(head, 3, m.Read), 2074, 1636, 4325), "a list reads head to tail, in AC's order");
        Check(SpellBarModel.ReadList(0, 3, m.Read).Length == 0, "no first node: an empty tab");
        Check(SpellBarModel.ReadList(head, 0, m.Read).Length == 0, "count 0: an empty tab (the nodes aren't read)");
        Check(Is(SpellBarModel.ReadList(head, 2, m.Read), 2074, 1636), "the list's own count bounds the walk");
        Check(Is(SpellBarModel.ReadList(head, -5, m.Read), 2074, 1636, 4325), "a nonsense count is ignored: walked to the last node");
        Check(Is(SpellBarModel.ReadList(head, 1_000_000, m.Read), 2074, 1636, 4325), "a huge count is ignored too");

        // A loop (a node pointing back) never runs on.
        var loop = new FakeMemory();
        loop.Set(0x2000, 10, 0x2010);
        loop.Set(0x2010, 11, 0x2020);
        loop.Set(0x2020, 12, 0x2000);
        Check(Is(SpellBarModel.ReadList(0x2000, -1, loop.Read), 10, 11, 12) && loop.Reads == 3, "a loop stops at the first node seen again");

        // An unreadable node ends the list there.
        var broken = new FakeMemory();
        uint bh = broken.List(0x3000, 1, 2, 3, 4);
        broken.Forget(0x3020);
        Check(Is(SpellBarModel.ReadList(bh, 4, broken.Read), 1, 2), "an unreadable node ends the list (what came before is kept)");

        // Spell 0 is never a spell.
        var zero = new FakeMemory();
        uint zh = zero.List(0x4000, 5, 0, 6);
        Check(Is(SpellBarModel.ReadList(zh, 3, zero.Read), 5, 6), "a spell id 0 is skipped");

        // A long list is cut at 128.
        var big = new FakeMemory();
        uint[] many = Enumerable.Range(1, 300).Select(i => (uint)i).ToArray();
        uint gh = big.List(0x10000, many);
        uint[] cut = SpellBarModel.ReadList(gh, -1, big.Read);
        Check(cut.Length == SpellBarModel.MaxSpellsPerTab && cut[0] == 1 && cut[^1] == 128, "a list longer than 128 is cut at 128, in order");
        Check(SpellBarModel.ReadList(gh, 300, big.Read).Length == SpellBarModel.MaxSpellsPerTab, "even when its count says more");
    }

    // ── Tabs ────────────────────────────────────────────────────────────

    private static void Tabs()
    {
        Check(SpellBarModel.TabCount == 8, "AC's spell bar has 8 tabs (PlayerModule::AddSpellFavorite refuses tab 8+)");
        Check(SpellBarModel.TabLabel(0) == "1" && SpellBarModel.TabLabel(7) == "8" && SpellBarModel.TabLabel(8) == "?", "tab labels 1..8");
        Check(SpellBarModel.ClampTab(3) == 3 && SpellBarModel.ClampTab(-1) == 0 && SpellBarModel.ClampTab(8) == 0, "a tab outside 0..7 is the first");
        Check(SpellBarModel.ParseTab("5") == 5 && SpellBarModel.ParseTab(null) == 0 && SpellBarModel.ParseTab("x") == 0 && SpellBarModel.ParseTab("12") == 0,
            "a saved tab is read safely");

        // AC's open tab: gmSpellcastingUI::GetOpenSubMenuIndex's ids.
        Check(SpellBarModel.AcTabFromElementId(0x100000AA) == 0, "0x100000AA is tab 1");
        Check(SpellBarModel.AcTabFromElementId(0x100000AB) == 1 && SpellBarModel.AcTabFromElementId(0x100000B0) == 6, "0x100000AB..B0 are tabs 2..7");
        Check(SpellBarModel.AcTabFromElementId(0x100005C3) == 7, "0x100005C3 is tab 8");
        // R-20261130-201657-0c9d: the Rynth bar opens AC's tab by its button id, as AC's own tab keys do
        // (RecvNotice_FirstSpellTab 0x100000A3, GetNextTabID ..0x100000A9 then 0x100005C2 = RecvNotice_LastSpellTab).
        Check(SpellBarModel.TabButtonId(0) == 0x100000A3 && SpellBarModel.TabButtonId(6) == 0x100000A9, "tabs 1..7 open by 0x100000A3..A9");
        Check(SpellBarModel.TabButtonId(7) == 0x100005C2, "tab 8 opens by 0x100005C2");
        Check(SpellBarModel.TabButtonId(-1) == 0 && SpellBarModel.TabButtonId(8) == 0, "no id outside the 8 tabs");
        Check(SpellBarModel.AcTabFromElementId(0) == -1 && SpellBarModel.AcTabFromElementId(0x100000B1) == -1
              && SpellBarModel.AcTabFromElementId(0x100005C2) == -1 && SpellBarModel.AcTabFromElementId(0x100000A9) == -1,
            "anything else is unknown (-1), never a wrong tab");

        uint[][] a = SpellBarModel.EmptyTabs();
        Check(a.Length == 8 && a.All(t => t.Length == 0) && SpellBarModel.Total(a) == 0, "eight empty tabs");
        uint[][] b = SpellBarModel.EmptyTabs();
        b[1] = new uint[] { 1, 2 };
        b[7] = new uint[] { 3 };
        Check(SpellBarModel.Total(b) == 3, "the total counts every tab");
        Check(Is(SpellBarModel.Spells(b, 1), 1, 2) && SpellBarModel.Spells(b, 9).Length == 0 && SpellBarModel.Spells(null, 0).Length == 0,
            "a tab's spells; none for a tab that isn't there or nothing read");
        Check(!SpellBarModel.Same(a, b), "different tabs differ");
        uint[][] c = SpellBarModel.EmptyTabs();
        c[1] = new uint[] { 1, 2 };
        c[7] = new uint[] { 3 };
        Check(SpellBarModel.Same(b, c), "the same spells in the same order are the same read");
        c[1] = new uint[] { 2, 1 };
        Check(!SpellBarModel.Same(b, c), "a reorder is a change");
        Check(SpellBarModel.Same(null, null) && !SpellBarModel.Same(null, a), "nothing read vs read");
        string d = SpellBarModel.DescribeTabs(b);
        Check(d.StartsWith("3 spell(s)", StringComparison.Ordinal) && d.Contains("2: 2") && d.Contains("8: 1"), "the status line: " + d);
    }

    // ── The icon grid ───────────────────────────────────────────────────

    private static void Grid()
    {
        Check(SpellBarModel.Columns(300, 28, 3) == 9, "9 icons of 28 with 3 between fit in 300");
        Check(SpellBarModel.Columns(28, 28, 3) == 1 && SpellBarModel.Columns(10, 28, 3) == 1, "at least one column");
        Check(SpellBarModel.Columns(59, 28, 3) == 2, "two fit exactly (28 + 3 + 28)");
        Check(SpellBarModel.Columns(100, 0, 3) == 1, "a zero cell is one column");
        Check(SpellBarModel.Rows(0, 5) == 0 && SpellBarModel.Rows(5, 5) == 1 && SpellBarModel.Rows(6, 5) == 2 && SpellBarModel.Rows(3, 0) == 3,
            "rows round up");
    }

    // ── The hide policy ─────────────────────────────────────────────────

    private static void PolicyAlone()
    {
        Check(SpellbarHidePolicy.Decide(true, true, true, true, false) == SpellbarStep.Hide, "on, AC shows the spell bar -> hide");
        Check(SpellbarHidePolicy.Decide(true, true, true, true, true) == SpellbarStep.Hide, "on, AC showed it again -> hide again");
        Check(SpellbarHidePolicy.Decide(true, false, true, true, true) == SpellbarStep.None, "on, already hidden -> nothing");
        Check(SpellbarHidePolicy.Decide(true, true, false, true, false) == SpellbarStep.None, "on, the window shows the melee panel -> never hidden");
        Check(SpellbarHidePolicy.Decide(true, false, false, true, true) == SpellbarStep.Show,
            "on, AC switched the hidden window to the melee panel -> shown again");
        Check(SpellbarHidePolicy.Decide(true, true, true, false, false) == SpellbarStep.None,
            "the spellcasting panel is current but AC hid it (closed) -> nothing");
        Check(SpellbarHidePolicy.Decide(false, false, true, true, true) == SpellbarStep.Show, "off, RynthCore hid it, AC has it open -> shown again");
        Check(SpellbarHidePolicy.Decide(false, false, true, false, true) == SpellbarStep.Forget,
            "off, AC closed it meanwhile (peace mode) -> stays closed, forgotten");
        Check(SpellbarHidePolicy.Decide(false, false, false, false, true) == SpellbarStep.Forget, "off, nothing open in it -> forgotten");
        Check(SpellbarHidePolicy.Decide(false, true, true, true, true) == SpellbarStep.Forget, "AC showed it itself -> forgotten");
        Check(SpellbarHidePolicy.Decide(false, true, true, true, false) == SpellbarStep.None, "off and never hidden -> nothing ever");
        Check(SpellbarHidePolicy.Decide(false, false, false, false, false) == SpellbarStep.None, "off, a closed window -> nothing");
    }

    // ── AC's combat panel window, modelled ──────────────────────────────

    /// <summary>
    /// gmFloatyCombatPanelUI as gmPanelUI::RecvNotice_SetPanelVisibility drives it: opening a panel shows it and the
    /// window and makes it current (the panel it replaces is hidden); closing the current one hides it, clears
    /// current and hides the window. RynthCore's TickHide applies the policy each frame.
    /// </summary>
    private sealed class CombatWindow
    {
        public const int Combat = 1, Spell = 2;
        public bool WindowVisible;
        public int Current;
        public readonly bool[] PanelVisible = new bool[3];
        public bool HiddenByUs;
        public int Hides, Shows;

        public void Open(int panel)
        {
            if (Current != 0 && Current != panel) PanelVisible[Current] = false;
            Current = panel;
            PanelVisible[panel] = true;
            WindowVisible = true;
        }

        public void Close(int panel)
        {
            PanelVisible[panel] = false;
            if (Current != panel) return;
            Current = 0;
            WindowVisible = false;
        }

        public void Tick(bool want)
        {
            bool currentShown = Current != 0 && PanelVisible[Current];
            switch (SpellbarHidePolicy.Decide(want, WindowVisible, Current == Spell, currentShown, HiddenByUs))
            {
                case SpellbarStep.Hide: WindowVisible = false; HiddenByUs = true; Hides++; break;
                case SpellbarStep.Show: WindowVisible = true; HiddenByUs = false; Shows++; break;
                case SpellbarStep.Forget: HiddenByUs = false; break;
            }
        }

        public bool SpellbarOnScreen => WindowVisible && Current == Spell && PanelVisible[Spell];
        public bool CombatOnScreen => WindowVisible && Current == Combat && PanelVisible[Combat];
    }

    private static void WindowModel()
    {
        // Off: nothing ever changes.
        var off = new CombatWindow();
        off.Open(CombatWindow.Spell); off.Tick(false);
        off.Close(CombatWindow.Spell); off.Tick(false);
        off.Open(CombatWindow.Combat); off.Tick(false);
        Check(off.Hides == 0 && off.Shows == 0 && off.CombatOnScreen, "option off: RynthCore never hides or shows anything");

        // Peace -> magic: hidden. Magic -> peace: stays closed. Peace -> melee: the melee bar shows, untouched.
        var w = new CombatWindow();
        w.Open(CombatWindow.Spell); w.Tick(true);
        Check(!w.SpellbarOnScreen && w.Hides == 1, "magic mode: AC's spell bar is hidden the first frame");
        w.Tick(true);
        Check(w.Hides == 1, "and stays hidden without calling SetVisible again");
        w.Close(CombatWindow.Spell); w.Tick(true);
        Check(!w.WindowVisible && !w.HiddenByUs && w.Shows == 0, "back to peace: AC closed it; nothing shown, nothing remembered");
        w.Open(CombatWindow.Combat); w.Tick(true);
        Check(w.CombatOnScreen && w.Hides == 1, "melee mode: the melee / missile bar in the same window shows, never hidden");
        w.Close(CombatWindow.Combat); w.Tick(true);
        w.Open(CombatWindow.Spell); w.Tick(true);
        Check(!w.SpellbarOnScreen && w.Hides == 2, "magic again: hidden again");

        // AC switching the hidden window straight to the melee panel shows the window itself: forgotten.
        w.Open(CombatWindow.Combat); w.Tick(true);
        Check(w.CombatOnScreen && !w.HiddenByUs && w.Shows == 0, "magic -> melee: AC shows the window for the melee panel; RynthCore lets go");
        // A switch that left the window hidden (not AC's gmPanelUI, but covered): shown again for the melee panel.
        w.Close(CombatWindow.Combat); w.Tick(true);
        w.Open(CombatWindow.Spell); w.Tick(true);
        w.Open(CombatWindow.Combat); w.WindowVisible = false;
        w.Tick(true);
        Check(w.CombatOnScreen && w.Shows == 1 && !w.HiddenByUs, "the melee panel in a window RynthCore hid: shown again");

        // The option goes off in magic mode: AC's bar comes back at once.
        var o = new CombatWindow();
        o.Open(CombatWindow.Spell); o.Tick(true);
        o.Tick(false);
        Check(o.SpellbarOnScreen && o.Shows == 1, "switched off in magic mode: AC's spell bar shows again");

        // The option goes off in peace mode: nothing pops up.
        var p = new CombatWindow();
        p.Open(CombatWindow.Spell); p.Tick(true);
        p.Close(CombatWindow.Spell);
        p.Tick(false);
        Check(!p.WindowVisible && p.Shows == 0, "switched off in peace mode: nothing pops up");

        // Edit in AC's bar: shown while editing, hidden again after.
        var e = new CombatWindow();
        e.Open(CombatWindow.Spell); e.Tick(true);
        e.Tick(false);   // editing: want = false
        Check(e.SpellbarOnScreen, "edit in AC's bar: AC's bar shows to drag spells onto");
        e.Tick(true);
        Check(!e.SpellbarOnScreen && e.Hides == 2, "editing done: hidden again");
    }
}
