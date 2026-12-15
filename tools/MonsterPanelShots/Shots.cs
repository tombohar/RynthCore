// The pictures taken. The pointer positions are in panel pixels and follow the panel's layout.

namespace MonsterPanelShots;

internal static class Shots
{
    private const int Rule = 1, Prio = 2, Weapon = 5, Sec = 11, Spells = 13;   // MonsterColumns.Col*

    // Panel pixels: the Full view's first rows below the panel's header, the top bar, the table's
    // header and the Default line.
    private const float Row1 = 140, Row2 = 168, Row3 = 196, Row5 = 252;
    // Monster Detail's "Passed over" line, under the sample monster's decision.
    private const float PassedOver = 286;
    // "Delete rule" on a rule's page, 560 wide, under a two-line header.
    private const float DeleteRuleButton = 72;
    // The Attack power box on a name rule's page, 560 wide.
    private const float RuleAttackPower = 470;
    // The Classic tab's second list row.
    private const float ClassicRow2 = 93;
    // The middle of the Full view's top bar.
    private const float BarMid = 47;
    // The tier named in that bar, on the 1280 panel.
    private const float TierX = 1000;

    public static void All()
    {
        // The Full view at the design's size and at a narrower one, a monster's weapon pointed at.
        Program.Shot("full-1280x600", 1280, 600, simple: false, s => s.Hover(In(s, Weapon, 40), Row2));
        Program.Shot("full-1060x460", 1060, 460, simple: false, s => s.Hover(In(s, Weapon, 40), Row2));
        // The Default line pointed at nowhere: the table as it rests.
        Program.Shot("full-1280x600-rest", 1280, 600, simple: false, s => s.Frames(2));
        // The Simple view, the Olthoi rule selected and a listed rule pointed at.
        Program.Shot("simple-860x600", 860, 600, simple: true, s => SimpleHover(s, 150, 150));
        Program.Shot("simple-620x420", 620, 420, simple: true, s => SimpleHover(s, 120, 130));
        // The editor of a rule with a condition, and of the Default rule.
        Program.Shot("simple-860x600-condition", 860, 600, simple: true, s => SimpleSelect(s, s.Engine.RuleKey("Tusker", "range>5")));
        Program.Shot("simple-860x600-default", 860, 600, simple: true, s => SimpleSelect(s, s.Engine.RuleKey("Default", "")));
        // A picker open: a monster's weapon. The row is covered by a name rule, so it asks first
        // whose weapon it picks: this monster's, or the rule's.
        Program.Shot("full-1280x600-picker", 1280, 600, simple: false, s =>
        {
            float x = In(s, Weapon, 40);
            s.Click(x, Row1);
            if (s.PickerItems == 0) Console.WriteLine("no picker opened at " + x);
            s.Hover(x + 20, Row1 + 60);
        });
        // The rule's (all matches): then the weapons.
        Program.Shot("full-1280x600-picker-rule", 1280, 600, simple: false, s =>
        {
            float x = In(s, Weapon, 40);
            s.Click(x, Row1);
            s.Click(x + 20, Row1 + 50);
            if (s.PickerItems < 3) Console.WriteLine("no weapon list after the rule's scope");
            s.Hover(x + 20, Row1 + 90);
        });
        // A monster's name pointed at long enough for its tooltip.
        Program.Shot("full-1280x600-name-tip", 1280, 600, simple: false, s => s.Hover(40, Row1, 90));
        // The priority pointed at: its - / + and box.
        Program.Shot("full-1280x600-prio", 1280, 600, simple: false, s => s.Hover(In(s, Prio, 36), Row1));
        // The top bar's "..." menu, and Add by name's popup.
        Program.Shot("full-1280x600-more", 1280, 600, simple: false, s => s.Click(1254, BarMid));
        Program.Shot("full-1280x600-add", 1280, 600, simple: false, s => s.Click(1180, BarMid));
        // A narrow panel: the top bar on two lines, the table scrolling sideways.
        Program.Shot("full-620x420", 620, 420, simple: false, s => s.Frames(2));
        // A row's menu, by right click.
        Program.Shot("full-1280x600-menu", 1280, 600, simple: false, s =>
        {
            s.RightClick(In(s, Rule, 40), Row2);
            s.Hover(In(s, Rule, 70), Row2 + 40);
        });
        // Monster Detail at its default size, and tall enough for all of it.
        Program.DetailShot("detail-560x620", 560, 620, s => s.Frames(2));
        Program.DetailShot("detail-560x1300", 560, 1300, s => s.Frames(2));
        // Monster Detail's weapons passed over, unfolded.
        Program.DetailShot("detail-560x620-passed", 560, 620, s => s.Click(60, PassedOver));
        // Monster Detail as narrow as it goes.
        Program.DetailShot("detail-360x620", 360, 620, s => s.Frames(2));
        // A rule cell marked "if" pointed at.
        Program.Shot("full-1280x600-rule-if", 1280, 600, simple: false, s => s.Hover(In(s, Rule, 20), Row2, 90));
        // A monster's weakness pointed at.
        Program.Shot("full-1280x600-weak", 1280, 600, simple: false, s => s.Hover(In(s, 4, 30), Row2 + 28, 90));
        // A name rule's page, and Default's.
        Program.RuleShot("detail-560x620-namerule", 560, 620, "Olthoi", s => s.Frames(2));
        Program.RuleShot("detail-560x620-default", 560, 620, "Default", s => s.Frames(2));
        // "Delete rule" asked, on a name rule's page.
        Program.RuleShot("detail-560x620-namerule-delete", 560, 620, "Olthoi", s =>
        {
            s.Click(34, DeleteRuleButton);
            s.Hover(300, 12, 5);   // off the button, so its tooltip doesn't cover the question
        });
        // A name rule's whole page, as narrow as it goes too.
        Program.RuleShot("detail-560x960-namerule", 560, 960, "Olthoi", s => s.Frames(2));
        Program.RuleShot("detail-360x1200-namerule", 360, 1200, "Olthoi", s => s.Frames(2));
        // Its Attack power picker open.
        Program.RuleShot("detail-560x960-namerule-picker", 560, 960, "Olthoi", s =>
        {
            s.Click(110, RuleAttackPower);
            s.Hover(130, RuleAttackPower + 50);
        });
        // The Classic look's Monsters tab: Default selected, and the rule under it.
        Program.ClassicShot("classic-392x620", 392, 620, s => s.Frames(2));
        Program.ClassicShot("classic-392x620-rule", 392, 620, s => s.Click(60, ClassicRow2));
        // The HP editor.
        Program.Shot("full-1280x600-hp", 1280, 600, simple: false, s => s.Click(In(s, 3, 40), Row5));
        // The Spells column: a cell pointed at long enough for its tooltip, and its popup.
        Program.Shot("full-1280x600-spells-tip", 1280, 600, simple: false, s => s.Hover(In(s, Spells, 30), Row2, 90));
        Program.Shot("full-1280x600-spells-popup", 1280, 600, simple: false, s =>
        {
            s.Click(In(s, Spells, 30), Row2);
            s.Frames(5);
        });
        // The Simple view's Spells cell pointed at.
        Program.Shot("simple-860x600-spells-tip", 860, 600, simple: true, s =>
        {
            SimpleSelect(s, s.Engine.RuleKey("Olthoi", ""));
            s.Hover(710, 144, 90);
        });
        Narrow();
        Tiers();
        Inheriting();
    }

    // The Full view in less room than its columns' own widths.
    private static void Narrow()
    {
        Program.Shot("full-920x460", 920, 460, simple: false, s => s.Hover(In(s, Weapon, 40), Row2));
        Program.Shot("full-760x420", 760, 420, simple: false, s => s.Hover(In(s, Weapon, 40), Row2));
        Program.Shot("simple-480x420", 480, 420, simple: true, s => SimpleHover(s, 120, 130));
        Program.Shot("simple-520x420", 520, 420, simple: true, s => SimpleHover(s, 120, 130));
        Program.Shot("simple-620x320", 620, 320, simple: true, s => SimpleHover(s, 120, 130));
        Program.Shot("simple-620x600", 620, 600, simple: true, s => SimpleHover(s, 120, 130));
    }

    // A server with difficulty tiers: the top bar names the tier shown.
    private static void Tiers()
    {
        Program.UseTiers();
        Program.Shot("tiers-full-1280x600", 1280, 600, simple: false, s => s.Frames(2));
        Program.Shot("tiers-full-1280x600-tip", 1280, 600, simple: false, s => s.Hover(TierX, BarMid, 90));
        Program.Shot("tiers-full-1280x600-sec", 1280, 600, simple: false, s => s.Hover(In(s, Sec, 30), Row2, 90));
        Program.Shot("tiers-full-1060x460", 1060, 460, simple: false, s => s.Frames(2));
    }

    // The same panel on rules that inherit: gold for a value the monster's own rule sets, teal for a
    // name rule's, dim for Default's.
    private static void Inheriting()
    {
        Program.UseInheritingRules();
        Program.Shot("inherit-full-1280x600", 1280, 600, simple: false, s => s.Frames(2));
        // The Simple view: a monster's rule under a name rule, a name rule, and a rule of picks.
        Program.Shot("inherit-simple-860x600", 860, 600, simple: true, s => SimpleSelect(s, s.Engine.RuleKey("Drudge Skulker", "")));
        Program.Shot("inherit-simple-860x600-soldier", 860, 600, simple: true, s => SimpleSelect(s, s.Engine.RuleKey("Olthoi Soldier", "")));
        Program.Shot("inherit-simple-860x600-namerule", 860, 600, simple: true, s => SimpleSelect(s, s.Engine.RuleKey("Olthoi", "")));
        Program.Shot("inherit-simple-860x600-picks", 860, 600, simple: true, s => SimpleSelect(s, s.Engine.RuleKey("Mosswart Mire Witch", "")));
        // Its "Remove rule", up to the question.
        Program.Shot("inherit-simple-860x600-picks-remove", 860, 600, simple: true, s =>
        {
            SimpleSelect(s, s.Engine.RuleKey("Mosswart Mire Witch", ""));
            s.Click(806, 298);
            s.Frames(3);
        });
        Program.Shot("inherit-simple-620x420", 620, 420, simple: true, s => SimpleSelect(s, s.Engine.RuleKey("Drudge Skulker", "")));
        // What a set field's arrow, an inherited one's, a set toggle and an inherited one say.
        foreach (var (what, x, y) in new[] { ("arrow-set", 265f, 385f), ("arrow-inherited", 549f, 385f), ("toggle-set", 255f, 438f), ("toggle-inherited", 41f, 438f) })
            Program.Shot("inherit-simple-860x600-tip-" + what, 860, 600, simple: true, s =>
            {
                SimpleSelect(s, s.Engine.RuleKey("Drudge Skulker", ""));
                s.Hover(x, y, 90);
            });
        // The Full view's debuff popup on that monster, a debuff its rule sets pointed at.
        Program.Shot("inherit-full-1280x600-debuffs", 1280, 600, simple: false, s =>
        {
            s.Click(1150, Row3);
            s.Frames(5);
        });
        Program.Shot("inherit-full-1280x600-spells", 1280, 600, simple: false, s =>
        {
            s.Click(In(s, Spells, 30), Row3);
            s.Frames(5);
        });
        // Monster Detail of a monster with a rule of its own, and a name rule's page.
        Program.DetailShot("inherit-detail-560x1300", 560, 1300, s => s.Frames(2));
        Program.DetailShot("inherit-detail-360x1500", 360, 1500, s => s.Frames(2));
        Program.RuleShot("inherit-detail-560x960-namerule", 560, 960, "Drudge", s => s.Frames(2));
        // The page of a rule that only holds picks, with "Delete rule" asked.
        Program.RuleShot("inherit-detail-560x620-picks-delete", 560, 620, "Mosswart Mire Witch", s =>
        {
            s.Click(34, DeleteRuleButton - 11);   // one line of header
            s.Hover(300, 12, 5);
        });
    }

    /// <summary>A panel x <paramref name="dx"/> into a Full table column.</summary>
    private static float In(Program.Stage s, int column, float dx) => s.Column(column) + dx;

    private static void SimpleSelect(Program.Stage s, object key)
    {
        Engine.Set(s.Face, "_selected", key);
        s.Frames(4);
    }

    private static void SimpleHover(Program.Stage s, float x, float y)
    {
        Engine.Set(s.Face, "_selected", s.Engine.RuleKey("Olthoi", ""));
        s.Frames(3);
        s.Hover(x, y);
    }
}
