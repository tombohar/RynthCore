using System.Text.Json;
using RynthCore.Engine.UI.Data;
using RynthCore.Engine.UI.Panels;
using Rule = RynthCore.Engine.UI.Panels.MonstersPanel.Rule;

namespace MonsterPanelTests;

/// <summary>
/// The Monsters panel's rule logic (MonsterRuleLogic). The order checked here is RynthAi's
/// (RynthSuite RynthAiHostTests MonsterRuleMatchTests checks RynthAi's side of it).
/// Report c-monster-rule-matching, 9dff.
/// </summary>
internal static class Program
{
    private static int _checks, _failed;

    private static void Check(bool cond, string what)
    {
        _checks++;
        if (cond) return;
        _failed++;
        Console.WriteLine("  [FAIL] " + what);
    }

    private static void Eq<T>(T actual, T expected, string what)
        => Check(EqualityComparer<T>.Default.Equals(actual, expected), $"{what}: expected '{expected}', got '{actual}'");

    private static int Main()
    {
        Covering();
        NewRules();
        Applies();
        OffHand();
        Prefer();
        Held();
        Reset();
        Pickers();
        Casts();
        Pets();
        RulesJson();
        Columns();
        FullCells();
        Weapons();
        Simple();
        AddByName();
        SentRows();
        Decision();
        WeakSamples();
        Targets();
        Inheriting();
        PickRules();
        PickMarker();
        Commands();
        RowReading();
        Origins();
        Elements();
        Console.WriteLine($"MonsterPanelTests: {_checks} checks, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    // RynthAi's own word on the rule covering a monster (a damage row's rule, ruleFrom, instead).
    private static void SentRows()
    {
        // The row of the contract's example, and one of an older plugin.
        static MonsterRuleLogic.SentRule? Read(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return MonsterRuleLogic.SentRule.Read(doc.RootElement);
        }
        MonsterRuleLogic.SentRule? row = Read("""{"wcid":616161,"name":"Drudge Skulker","rule":"Drudge","ruleFrom":"name","instead":["Drudge Skulker"]}""");
        Eq(row?.Label ?? "", "Drudge", "the row's rule");
        Eq(row?.From ?? "", "name", "whose it is");
        Eq(string.Join("|", row?.Instead ?? new string[0]), "Drudge Skulker", "what takes its place");
        Check(Read("""{"wcid":1,"name":"Wasp"}""") == null, "no rule field: an older plugin");
        Eq(Read("""{"rule":"Default","ruleFrom":"default"}""")!.Instead.Length, 0, "instead is left out when empty");

        static MonsterRuleLogic.SentRule Sent(string label, string from, params string[] instead) => new(label, from, instead);
        static string Shown(MonsterRuleLogic.AppliedRule a) =>
            a.Rule.Name + "/" + a.Origin + (a.Conditional ? "/if" : "");

        var rules = Rules(R("Default"), R("Drudge", 3), R("Drudge Skulker", 7, "range<8"), R("Wasp", 4), R("Tusker", 2, "range>5"));
        MonsterRuleLogic.AppliedRule a = MonsterRuleLogic.Applying(rules, "Wasp", null);
        Eq(Shown(a), "Wasp/Own", "nothing sent: worked out here");

        Eq(Shown(MonsterRuleLogic.Applying(rules, "Wasp", Sent("Wasp", "own"))), "Wasp/Own", "own, nothing conditional");
        Eq(Shown(MonsterRuleLogic.Applying(rules, "Wasp Drone", Sent("Wasp", "name"))), "Wasp/NameRule", "a name rule");
        Eq(Shown(MonsterRuleLogic.Applying(rules, "Mite", Sent("Default", "default"))), "Default/Default", "Default");

        a = MonsterRuleLogic.Applying(rules, "Tusker Guard", Sent("Default", "default", "Tusker"));
        Eq(Shown(a), "Default/Default/if", "Default, with a rule that can take its place: marked");
        Eq(a.Instead, "Rule Tusker applies instead while its condition is true.", "and said");

        a = MonsterRuleLogic.Applying(rules, "Mite", Sent("Default", "default", "if level>200", "Tusker"));
        Eq(a.Instead, "Rules \"if level>200\", Tusker apply instead while their conditions are true.", "a rule without a name is quoted");

        // The monster's own rule has a condition: its cells stay on it, since edits change it.
        a = MonsterRuleLogic.Applying(rules, "Drudge Skulker", Sent("Drudge", "name", "Drudge Skulker"));
        Eq(Shown(a), "Drudge Skulker/Own/if", "own rule with a condition: still what the cells show");
        Eq(a.Instead, "While its match expression is false, rule Drudge applies.", "and what applies otherwise");
        a = MonsterRuleLogic.Applying(Rules(R("Default"), R("Mite", 2, "range<8")), "Mite", Sent("Default", "default", "Mite", "if level>200"));
        Eq(a.Instead, "While its match expression is false, Default applies.\nRule \"if level>200\" applies instead of that while its condition is true.",
            "other conditions come on top of the fallback");
        Eq(MonsterRuleLogic.OriginText(a).Split('\n')[0], "From this monster's own rule (it applies only while its match expression is true).",
            "the tooltip says it is conditional");

        // Rows older than the rules (an edit just made): worked out here until the next rows.
        Eq(Shown(MonsterRuleLogic.Applying(rules, "Wasp", Sent("Default", "default"))), "Wasp/Own", "the rules have an own rule the row has not seen");
        Eq(Shown(MonsterRuleLogic.Applying(rules, "Mite", Sent("Mite", "own"))), "Default/Default", "an own rule the rules no longer have");
        Eq(Shown(MonsterRuleLogic.Applying(rules, "Gnat", Sent("Midge", "name"))), "Default/Default", "a rule the list does not have");
        Eq(Shown(MonsterRuleLogic.Applying(rules, "Gnat", Sent("Wasp", "name"))), "Default/Default", "a rule that does not name the monster");
        Eq(Shown(MonsterRuleLogic.Applying(rules, "Drudge Skulker", Sent("Drudge", "name"))), "Drudge Skulker/Own", "a conditional own rule the row has not seen");
        Eq(Shown(MonsterRuleLogic.Applying(rules, "Mite", Sent("", "default"))), "Default/Default", "no rule at all");
        Eq(Shown(MonsterRuleLogic.Applying(rules, "Mite", Sent("Wasp", "newkind"))), "Default/Default", "a source this engine does not know");
        Eq(Shown(MonsterRuleLogic.Applying(rules, "Default", Sent("Default", "default"))), "Default/Default", "the DEFAULT line");
    }

    // The decision RynthAi gives for one monster (the contract's example, shortened).
    private static void Decision()
    {
        const string Answer = """
            {"wcid":616161,"name":"Drudge Skulker","id":0,"live":false,"rule":"Drudge","ruleFrom":"name","instead":["Drudge Skulker"],
             "entries":[
              {"key":"rule","value":"Drudge","source":"name-rule","why":"\u0027Drudge\u0027 is part of the monster\u0027s name"},
              {"key":"weapon","value":"Fire Wand","source":"learned","why":""},
              {"key":"offhand","value":"nothing","source":"setting","why":"nothing with a caster"},
              {"key":"debuff","value":"Imperil: Gossamer Flesh","source":"own-rule","why":"ticked"},
              {"key":"debuff","value":"Fester: not cast","source":"brand-new","why":"no spell"},
              {"key":"stance","value":"low","source":"pick","why":"x"}],
             "skipped":[{"id":2147485188,"name":"Spare Wand","from":"Damage tab","why":"not in the Items list"},
                        {"id":3000000000,"name":"","from":"listed weapon","why":""}]}
            """;
        MonsterDecision d = MonsterDecision.Read(Answer, 616161, "Drudge Skulker");
        Check(d.State == DecisionState.Answered, "an answer");
        Eq(d.Basis, MonsterDecision.NameBasis, "by name");
        Eq(d.Instead, "Can take over while its condition is true: Drudge Skulker", "the conditional rules");
        Eq(string.Join(",", d.Lines.Select(l => l.Label)), "Rule,Weapon,Off hand,Debuff,,stance",
            "a label a line, not repeated for a second debuff; a key not known shows as it is");
        Eq(d.Lines[0].Why, "'Drudge' is part of the monster's name", "escapes read");
        Eq(string.Join(",", d.Lines.Select(l => l.Tone)), "Named,Worked,Inherited,Own,Plain,Own", "coloured by source");
        Eq(d.SkippedTitle, "Passed over (2)###dec_skipped", "the fold's label");
        Eq(d.Skipped[0], "Spare Wand (Damage tab): not in the Items list", "a weapon passed over");
        Eq(d.Skipped[1], "item 0xB2D05E00 (listed weapon)", "one whose name is not known");
        Check(d.Shapes == null, "no word on the shapes");
        MonsterDecision shaped = MonsterDecision.Read("""
            {"wcid":7,"name":"Wasp","entries":[{"key":"shapes","value":"Arc, Ring","source":"name-rule","why":"from Monsters rule 'Wasp'; Ring when 4 or more are within 5"}]}
            """, 7, "Wasp");
        Eq(shaped.Shapes?.Value, "Arc, Ring", "the shapes' line is kept apart too");
        Shapes(shaped.Shapes!);

        foreach (string source in new[] { "pick", "own-rule" }) Check(MonsterDecision.ToneOf(source) == DecisionTone.Own, source);
        foreach (string source in new[] { "default-rule", "stored-default", "setting", "auto", "none" })
            Check(MonsterDecision.ToneOf(source) == DecisionTone.Inherited, source);
        foreach (string source in new[] { "learned", "weakness", "slayer" }) Check(MonsterDecision.ToneOf(source) == DecisionTone.Worked, source);

        MonsterDecision live = MonsterDecision.Read("""{"wcid":7,"name":"Wasp","live":true,"instead":[],"entries":[],"skipped":[]}""", 616161, "wasp");
        Check(live.State == DecisionState.Answered && live.Wcid == 616161, "the one being fought can be another wcid of the name");
        Eq(live.Basis, MonsterDecision.LiveBasis, "live");
        Eq(live.Instead + live.SkippedTitle, "", "nothing to take over, nothing passed over");

        Check(MonsterDecision.Read("""{"wcid":616161,"pending":true}""", 616161, "Drudge Skulker").State == DecisionState.Pending, "pending");
        Check(MonsterDecision.Read(Answer, 5, "Wasp").State == DecisionState.Pending, "an answer about another monster is not this one's");
        Check(MonsterDecision.Read("{}", 5, "Wasp").State == DecisionState.Nothing, "nothing to say");
        Check(MonsterDecision.Read("[1]", 5, "Wasp").State == DecisionState.Nothing, "not the shape expected");
        Check(MonsterDecision.Read("{\"entries\":", 5, "Wasp").State == DecisionState.Nothing, "cut off");
        MonsterDecision odd = MonsterDecision.Read("""{"wcid":null,"name":"Wasp","entries":[],"skipped":[{"id":"x","why":"gone"}]}""", 5, "Wasp");
        Eq((odd.State, string.Join("|", odd.Skipped)), (DecisionState.Answered, "item 0x00000000: gone"), "a number sent as something else is none");
    }

    private static void WeakSamples()
    {
        Eq(MonsterFullView.WeakSamples("learned", 42), " (42 counted kills or hits)", "a learned ranking's count");
        Eq(MonsterFullView.WeakSamples("learned, then Drudge type", 1), " (1 counted kill or hit)", "one");
        Eq(MonsterFullView.WeakSamples("learned by trying 4 elements", 8), " (8 hits of the elements tried)", "an element trial");
        Eq(MonsterFullView.WeakSamples("the monster's armor (appraised)", 0), "", "nothing sent: nothing said");
        foreach (var (row, want) in new[] { ("""{"weakN":12}""", 12), ("""{}""", 0), ("""{"weakN":null}""", 0),
            ("""{"weakN":"12"}""", 0), ("""{"weakN":2.5}""", 0) })
        {
            using var doc = System.Text.Json.JsonDocument.Parse(row);
            Eq(MonsterFullView.SamplesSent(doc.RootElement), want, "weakN of " + row);
        }
        Eq(MonsterFullView.WeakTip("Fire 1.0, Cold 0.67", "learned", 6).Split('\n')[1],
            "Damage taken: 1.0 = full, 0.5 = half. From learned (6 counted kills or hits).", "in the tooltip");
        Eq(MonsterFullView.WeakTip("Fire 1.0", "Drudge type", 0).Split('\n')[1], "Damage taken: 1.0 = full, 0.5 = half. From Drudge type.",
            "as before without a count");
    }

    // What a rule editor shows and changes (RuleTarget): the Simple view's, Monster Detail's and the
    // Classic tab's.
    private static void Targets()
    {
        List<Rule> list = Rules(R("Default", 1), R("Olthoi", 5), R("Tusker", 2, "range>5"), R("tusker", 7), R("", 3, "maxhp>1"));
        Rule def = list[0], olthoi = list[1], near = list[2], tusker = list[3], nameless = list[4];
        var key = (Rule r) => MonsterSimpleView.KeyOf(list, r);

        var d = MonsterSimpleView.RuleTarget.OfMonster("default");
        Check(d.IsDefault && !d.ByMonster, "Default by name is the Default line");
        Check(ReferenceEquals(d.Shown(list), def) && ReferenceEquals(d.Edited(list), def) && list.Count == 5, "and it is itself that changes");

        var second = MonsterSimpleView.RuleTarget.Listed(key(tusker));
        Check(ReferenceEquals(second.Shown(list), tusker) && ReferenceEquals(second.Edited(list), tusker), "a listed rule: that one of a name");
        var gone = MonsterSimpleView.RuleTarget.Listed(new("Wasp", "", 0));
        Check(gone.Shown(list) == null && gone.Edited(list) == null && list.Count == 5, "a listed rule that is gone is not made again");

        var own = MonsterSimpleView.RuleTarget.OfMonster("Tusker");
        Check(ReferenceEquals(own.Shown(list), tusker) && ReferenceEquals(own.Edited(list), tusker) && list.Count == 5,
            "a monster with rules of its own: the one without a condition, shown and changed");
        var onlyIf = Rules(R("Default"), R("Wasp", 4, "range>5"));
        Check(ReferenceEquals(MonsterSimpleView.RuleTarget.OfMonster("Wasp").Edited(onlyIf), onlyIf[1]), "with no other, the one with a condition");
        // A row's change goes to the rule its cells show.
        var copy = Rules(R("Default"), R("Wasp", 9, "range>5"), R("Wasp", 4));
        // A conditional copy ahead of the monster's rule: RynthAi's row shows the plain one.
        MonsterRuleLogic.AppliedRule shows = MonsterRuleLogic.Applying(copy, "Wasp", new("Wasp", "own", new[] { "Wasp" }));
        var row = MonsterSimpleView.RuleTarget.OfRow(copy, "Wasp", shows);
        Check(ReferenceEquals(shows.Rule, copy[2]) && ReferenceEquals(row.Edited(copy), copy[2]) && copy.Count == 3, "its changes go to the plain one");
        // Without a row's word (an older RynthAi) the cells show the higher one, and changes go there.
        shows = MonsterRuleLogic.Applying(copy, "Wasp");
        Check(ReferenceEquals(shows.Rule, copy[1]) && ReferenceEquals(MonsterSimpleView.RuleTarget.OfRow(copy, "Wasp", shows).Edited(copy), copy[1]),
            "whichever rule is shown, that one changes");
        var editor = MonsterSimpleView.RuleTarget.OfMonster("Wasp");
        Check(ReferenceEquals(editor.Shown(copy), copy[2]) && ReferenceEquals(editor.Edited(copy), copy[2]), "an editor by name shows and changes the plain one");
        Eq(MonsterRuleLogic.Edits(copy, "Wasp").Instead, "Rule Wasp applies instead while its condition is true.", "and says what goes before it");
        Eq(MonsterSimpleView.RuleTarget.OfRow(copy, "Wasp Drone", MonsterRuleLogic.Applying(copy, "Wasp Drone")),
            MonsterSimpleView.RuleTarget.OfMonster("Wasp Drone"), "a monster without its own: by name, which gets it one");
        Eq(MonsterSimpleView.RuleTarget.OfRow(copy, "Default", MonsterRuleLogic.Applying(copy, "Default")),
            MonsterSimpleView.RuleTarget.Listed(MonsterSimpleView.DefaultKey), "Default's row");
        string plainGoes = MonsterRuleLogic.ResetText(copy, "Wasp", "", Array.Empty<string>());
        Check(plainGoes.StartsWith("Drops its own rule without a match expression, one of 2 (", StringComparison.Ordinal)
            && plainGoes.Contains("It then follows its next own rule (while its match expression is true).", StringComparison.Ordinal),
            "the reset question names the rule that goes");
        var soldier = MonsterSimpleView.RuleTarget.OfMonster("Olthoi Soldier");
        Check(ReferenceEquals(soldier.Shown(list), olthoi) && list.Count == 5, "a monster without one shows the rule covering it");
        Rule? made = soldier.Edited(list);
        Check(list.Count == 6 && made != null && made.Name == "Olthoi Soldier" && made.Priority == 5 && olthoi.Priority == 5,
            "and a change gives it its own, a copy of that");
        Check(ReferenceEquals(soldier.Shown(list), made), "which it then shows");
        list.Remove(made!);

        Eq(MonsterSimpleView.RuleTarget.PageOf(list, key(olthoi)), MonsterSimpleView.RuleTarget.OfMonster("Olthoi"), "a rule's page: its name's");
        Eq(MonsterSimpleView.RuleTarget.PageOf(list, key(tusker)), MonsterSimpleView.RuleTarget.OfMonster("tusker"), "the monster's own among two of its name");
        Eq(MonsterSimpleView.RuleTarget.PageOf(list, key(near)), MonsterSimpleView.RuleTarget.Listed(key(near)), "the other one: that rule alone");
        Eq(MonsterSimpleView.RuleTarget.PageOf(list, key(nameless)), MonsterSimpleView.RuleTarget.Listed(key(nameless)), "a rule without a name: that rule alone");
        Eq(MonsterSimpleView.RuleTarget.PageOf(list, key(def)), d, "Default's page");
        var pending = new MonsterSimpleView.RuleKey("Wasp", "range>5", 0);
        Eq(MonsterSimpleView.RuleTarget.PageOf(list, pending), MonsterSimpleView.RuleTarget.Listed(pending), "a rule not in the list yet stays as asked");

        MonsterSimpleView.RuleKey renamed = MonsterSimpleView.Renamed(list, key(tusker), "Olthoi");
        tusker.Name = "Olthoi";
        Check(ReferenceEquals(MonsterSimpleView.Find(list, renamed), tusker) && renamed.Nth == 1, "a rename: the key finds the rule under its new name, behind its namesake");
        Eq(MonsterSimpleView.Renamed(list, MonsterSimpleView.DefaultKey, "x"), MonsterSimpleView.DefaultKey, "Default keeps its name");
    }

    // Rules that inherit (RynthAi's "Set" lists): what is read and sent back, what a new rule and an
    // edit set, and which rule gives a monster a field.
    private static void Inheriting()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, IncludeFields = true };
        string plain = JsonSerializer.Serialize(R("Drudge"), options);
        foreach (string key in new[] { "\"Set\"", "RulesSchema", "WeaponName", "WeaponPick", "OffhandPick", "PetPick" })
            Check(!plain.Contains(key, StringComparison.Ordinal), "an older RynthAi gets no " + key);
        const string sent = """
            {"Name":"Drudge","Set":["Priority","WeaponId"],"RulesSchema":3,"WeaponId":5,"WeaponName":"Fire Sword",
             "WeaponElement":"Fire","WeaponNameId":5,"WeaponPick":6,"WeaponPickName":"Ice Bow","WeaponPickElement":"Cold",
             "WeaponPickNameId":6,"OffhandPick":7,"PetPick":"E:Cold"}
            """;
        string back = JsonSerializer.Serialize(JsonSerializer.Deserialize<Rule>(sent, options)!, options);
        foreach (string part in new[] { "\"Set\":[\"Priority\",\"WeaponId\"]", "\"RulesSchema\":3", "\"WeaponName\":\"Fire Sword\"",
            "\"WeaponElement\":\"Fire\"", "\"WeaponNameId\":5", "\"WeaponPick\":6", "\"WeaponPickName\":\"Ice Bow\"",
            "\"WeaponPickElement\":\"Cold\"", "\"WeaponPickNameId\":6", "\"OffhandPick\":7", "\"PetPick\":\"E:Cold\"" })
            Check(back.Contains(part, StringComparison.Ordinal), "written back as read: " + part);
        Rule empty = R("Drudge");
        empty.Set = new List<string>();
        Check(JsonSerializer.Serialize(empty, options).Contains("\"Set\":[]", StringComparison.Ordinal), "a rule that sets nothing says so");

        Eq(string.Join(",", MonsterInherit.FieldNames),
            "Priority,DamageType,PreferredDamage,WeaponId,Fester,Broadside,GravityWell,Imperil,Yield,Vuln,Corrosion,Corruption,"
            + "DestructiveCurse,WeakeningCurse,FesteringCurse,UseArc,UseRing,UseStreak,UseBolt,UseBlast,UseWall,ExVuln,OffhandId,"
            + "PreferredAmmoItemId,PetDamage,CustomDebuffs,AttackPower,Kite", "every field RynthAi names");

        Rule Def(int schema) { Rule d = R("Default", 1); d.RulesSchema = schema; return d; }
        static Rule Setting(Rule r, params string[] names) { r.Set = new List<string>(names); return r; }
        Check(!MonsterInherit.Inherits(Rules(Def(0), R("Drudge"))), "no lists: an older RynthAi");
        Check(MonsterInherit.Inherits(Rules(Def(2))), "a slimmed list inherits");
        Check(MonsterInherit.Inherits(Rules(Def(0), Setting(R("Drudge")))), "as does one with a Set list");

        // An edit sets what it changes, and the field a value was chosen for.
        Rule rule = Setting(R("Drudge", 2), "Priority");
        MonsterInherit.Apply(rule, r => r.Priority = 4);
        Eq(string.Join(",", rule.Set!), "Priority", "set already: listed once");
        MonsterInherit.Apply(rule, r => r.DamageType = "Fire");
        MonsterInherit.Apply(rule, r => r.Kite = r.Kite, "Kite");
        Eq(string.Join(",", rule.Set!), "Priority,DamageType,Kite", "what changed, and a value chosen though it is the one shown");
        MonsterInherit.Apply(rule, r => r.Name = "Wasp");
        MonsterInherit.Apply(rule, r => r.MatchExpression = "range>5");
        Eq(rule.Set!.Count, 3, "name and expression are not fields");
        rule.UseBolt = true;
        MonsterInherit.Apply(rule, r => DamageToggle(r, "UseBolt"));
        Eq(string.Join(",", rule.Set!), "Priority,DamageType,Kite,UseBolt", "a toggle");
        Rule all = R("Olthoi");
        MonsterInherit.Apply(all, r => r.Priority = 9, "Priority");
        Check(all.Set == null && all.Priority == 9, "a rule that sets everything stays so");
        MonsterInherit.Apply(rule, r => { r.WeaponPick = 5; r.OffhandPick = 6; r.PetPick = "E:Cold"; });
        Eq(rule.Set!.Count, 4, "nor are the picks");

        // A new rule sets nothing, and shows what the monster is given.
        Rule def = Def(3);
        def.Priority = 1; def.Imperil = false;
        Rule champion = Setting(R("Champion", 6), "Priority", "Imperil");
        champion.Imperil = true;
        Rule rampager = Setting(R("Rampager", 1), "DamageType", "WeaponId");
        rampager.DamageType = "Fire"; rampager.WeaponId = 11; rampager.OffhandPick = 12;
        Rule longer = Setting(R("pager Champion", 1), "Kite");
        longer.Kite = "PullAway";
        var list = Rules(def, rampager, champion, longer);
        const string monster = "Rampager Champion";
        Rule cover = MonsterRuleLogic.CoveringRule(list, monster)!;
        Eq(cover.Name, "pager Champion", "the longest name covers");
        string From(string field) => MonsterInherit.Source(list, monster, cover, field).Name;
        Eq((From("Kite"), From("Priority"), From("Imperil"), From("DamageType"), From("Vuln")),
            ("pager Champion", "Champion", "Champion", "Rampager", "Default"), "each field from the most specific rule that sets it");
        Rule unjudged = Setting(R("Rampager Champ", 9, "range<5"), "Vuln");
        list.Add(unjudged);
        Eq(From("Vuln"), "Default", "a rule with a condition is not counted");
        list.Remove(unjudged);
        Eq(MonsterInherit.Source(list, monster, def, "Priority").Name, "Default", "Default alone applies");

        Rule made = MonsterRuleLogic.EnsureOwnRule(list, monster);
        Check(made.Set is { Count: 0 }, "a monster's new rule sets nothing");
        Eq((made.Kite, made.Priority, made.Imperil, made.DamageType, made.WeaponId), ("PullAway", 6, true, "Fire", 11),
            "and shows what the monster is given");
        Check(!MonsterInherit.HasPick(made), "no pick comes with it");
        MonsterInherit.Apply(made, r => DamageToggle(r, "Imperil"));
        Eq(string.Join(",", made.Set!), "Imperil", "its first change sets that field alone");

        var named = Rules(Def(3));
        Rule added = MonsterRuleLogic.AddNameRule(named, "Wasp", "", out _)!;
        Check(added.Set is { Count: 0 }, "a new name rule sets nothing");
        var older = Rules(Def(0));
        Check(MonsterRuleLogic.EnsureOwnRule(older, "Wasp").Set == null, "with an older RynthAi the new rule sets everything, as before");

    }

    // A rule that only holds what was picked for its monster: it covers none until it sets
    // something, and a rule that holds picks stays for them when it is dropped.
    // A value of the wrong kind in a damage row: not sent, and no other row is lost to it.
    private static void RowReading()
    {
        static string Row(string name, string more = "") => "{\"wcid\":7,\"name\":\"" + name + "\",\"wid\":0,\"weapon\":\"\",\"elem\":\"\",\"tier\":0,"
            + "\"hp\":10,\"hpManual\":false,\"crit\":0,\"critN\":0,\"noncrit\":0,\"noncritN\":0,\"casts\":0,\"kills\":1,\"key\":\"" + name + "\""
            + (more.Length > 0 ? "," + more : "") + "}";
        string[] optional =
        {
            "wcids", "secKill", "hitRate", "targeted", "nearby", "assignedWid", "assignedWeapon", "bestWid", "bestWeapon", "assignedOff",
            "assignedOffName", "isDefault", "hpEst", "pet", "petLabel", "weak", "weakSrc", "weakN",
        };
        foreach (string wrong in new[] { "null", "\"x\"", "7.5", "[]", "{}" })
        {
            string all = string.Join(",", optional.Select(f => "\"" + f + "\":" + wrong));
            List<DamageRow> rows = DamageRows.Parse("[" + Row("First") + "," + Row("Odd", all) + "," + Row("Last", "\"secKill\":2.5") + "]");
            Eq((rows.Count, rows.Count > 2 ? rows[2].Name : "", rows.Count > 2 ? rows[2].SecKill : 0), (3, "Last", 2.5), "every row read, with " + wrong);
            if (rows.Count < 3 || wrong is "\"x\"" or "7.5") continue;
            DamageRow odd = rows[1];
            Eq((odd.SecKill, odd.HitRate, odd.Targeted, odd.Nearby, odd.Wcids.Length, odd.AssignedWid, odd.PetLabel), (-1d, -1d, false, false, 0, 0u, "Auto"),
                "and the odd one as if not sent, with " + wrong);
        }
        List<DamageRow> kinds = DamageRows.Parse("[" + Row("A", "\"wcids\":[7,null,\"8\",9]") + "," + Row("B") + "]");
        Eq((kinds.Count, string.Join(",", kinds[0].Wcids)), (2, "7,9"), "a wcid that isn't a number is left out alone");
        List<DamageRow> broken = DamageRows.Parse("[" + Row("A") + ",{\"wcid\":null},5," + Row("B") + "]");
        Eq(string.Join(",", broken.Select(r => r.Name)), "A,B", "a row that can't be read is left out by itself");
        Eq(DamageRows.Parse("not json").Count + DamageRows.Parse("{}").Count, 0, "nothing from what is no list");
    }

    // Each write of the rules from end to end: RynthAi's list read, changed and written back.
    private static void Commands()
    {
        static void Rynth(params Rule[] rules)
        {
            DamageCommands.Rules = JsonSerializer.Serialize(new MonstersPanel.Payload { Rules = rules.ToList() }, MonstersPanelJsonContext.Default.Payload);
            DamageCommands.Writes = 0;
            DamageCommands.DefaultWeaponSent = null;
        }
        static List<Rule> Now() => JsonSerializer.Deserialize(DamageCommands.Rules!, MonstersPanelJsonContext.Default.Payload)!.Rules;
        static Rule Setting(Rule r, params string[] names) { r.Set = new List<string>(names); return r; }
        static Rule Def() { Rule d = R("Default"); d.RulesSchema = 3; return d; }

        // Edit: a listed rule by its key, a monster by name (which gets it a rule first).
        Rynth(Def(), Setting(R("Olthoi", 3), "Priority"), Setting(R("Olthoi", 5, "range>5"), "Priority"));
        DamageCommands.Edit(MonsterSimpleView.RuleTarget.Listed(new("Olthoi", "range>5", 0)), r => r.Imperil = true);
        List<Rule> now = Now();
        Eq((DamageCommands.Writes, now.Count, now[1].Imperil, now[2].Imperil, string.Join(",", now[2].Set!)), (1, 3, false, true, "Priority,Imperil"),
            "Edit: the listed rule asked for, which then sets the field");
        DamageCommands.EditRule("Olthoi Soldier", r => r.Priority = 3, "Priority");
        now = Now();
        Eq((now.Count, now[1].Name, string.Join(",", now[1].Set!)), (4, "Olthoi Soldier", "Priority"),
            "EditRule: a monster without a rule gets one, setting the value chosen even when it is the one shown");
        Rynth(Def());
        DamageCommands.Edit(MonsterSimpleView.RuleTarget.Listed(new("Gone", "", 0)), r => r.Imperil = true);
        Eq(DamageCommands.Writes, 0, "a listed rule that is gone: nothing written");
        DamageCommands.Rules = "{\"rules\":[]}";
        DamageCommands.EditRule("Wasp", r => r.Priority = 2);
        Eq(DamageCommands.Writes, 0, "rules not loaded: nothing written");

        // Inherit.
        Rynth(Def(), Setting(R("Wasp", 3), "Priority", "Imperil"));
        DamageCommands.Inherit(MonsterSimpleView.RuleTarget.OfMonster("Wasp"), "Imperil");
        Eq(string.Join(",", Now()[1].Set!), "Priority", "Inherit: the rule stops setting the field");
        DamageCommands.Writes = 0;
        DamageCommands.Inherit(MonsterSimpleView.RuleTarget.OfMonster("Drone"), "Imperil");
        Eq(DamageCommands.Writes, 0, "a monster without a rule has nothing to let go");

        // ResetRule: the rule goes, but for its picks.
        Rule picked = Setting(R("Wasp", 3), "Priority");
        picked.OffhandPick = 7;
        Rynth(Def(), picked, Setting(R("Fly", 2), "Priority"));
        DamageCommands.ResetRule("Wasp");
        now = Now();
        Eq((now.Count, now[1].PicksOnly, now[1].Set!.Count, now[1].OffhandPick), (3, true, 0, (int?)7), "ResetRule: it stays for the pick, marked so");
        DamageCommands.Writes = 0;
        DamageCommands.ResetRule("Wasp");
        Eq(DamageCommands.Writes, 0, "a rule that only holds picks is left");
        DamageCommands.ResetRule("Fly");
        Eq(Now().Count, 2, "one without picks goes");

        // RemoveListed: only while it is as it was asked about.
        Rynth(Def(), Setting(R("Wasp", 3), "Priority"), Setting(R("Fly", 2), "Priority"));
        MonsterSimpleView.Removal asked = MonsterSimpleView.Removal.Of(Now(), new("Wasp", "", 0))!;
        DamageCommands.Edit(MonsterSimpleView.RuleTarget.Listed(new("Wasp", "", 0)), r => r.Priority = 4);
        DamageCommands.Writes = 0;
        DamageCommands.RemoveListed(asked);
        Eq((DamageCommands.Writes, Now().Count, asked.Refused), (0, 3, true), "RemoveListed: a rule changed since is not removed");
        asked = MonsterSimpleView.Removal.Of(Now(), new("Wasp", "", 0))!;
        DamageCommands.RemoveListed(asked);
        Eq((DamageCommands.Writes, Now().Count, Now()[1].Name), (1, 2, "Fly"), "the rule asked about is");

        // SetRuleWeapon: a rule's own; Default's goes in as its pick.
        Rule def = Def();
        def.WeaponId = 5;
        Rynth(def, Setting(R("Wasp"), "Priority"));
        DamageCommands.SetRuleWeapon(MonsterSimpleView.RuleTarget.OfMonster("Wasp"), 9);
        Eq((Now()[1].WeaponId, Now()[1].Set!.Contains("WeaponId"), DamageCommands.DefaultWeaponSent), (9, true, (uint?)null), "SetRuleWeapon: the rule's");
        DamageCommands.Writes = 0;
        DamageCommands.SetRuleWeapon(MonsterSimpleView.RuleTarget.OfMonster("Default"), 8);
        Eq((DamageCommands.DefaultWeaponSent, Now()[0].WeaponId, DamageCommands.Writes), ((uint?)8u, 0, 1),
            "Default: the pick is sent, and the rule's own weapon cleared");
        DamageCommands.SetRuleWeapon(MonsterSimpleView.RuleTarget.OfMonster("Default"), 0);
        Eq((DamageCommands.DefaultWeaponSent, DamageCommands.Writes), ((uint?)0u, 1), "with nothing to clear, nothing more is written");

        // "Add target": nothing to do once the monster has a rule that covers it.
        Rule holder = Setting(R("Wasp", 3));
        holder.OffhandPick = 7;
        holder.PicksOnly = true;
        Rynth(Def(), holder);
        Check(MonsterRuleLogic.CanAddTarget(Now(), "Wasp"), "a monster whose rule only holds picks can be added");
        Eq((MonsterRuleLogic.AddTargetTip(Now(), "Wasp"), MonsterRuleLogic.AddTargetTip(Now(), "Fly")),
            ("Have Wasp's rule, which only holds what was picked for it, cover it.",
                "Make a rule for Fly (a copy of the name rule that covers it, else of Default)."), "and the button says which it does");
        DamageCommands.MakeOwnRule("Wasp");
        now = Now();
        Eq((DamageCommands.Writes, now.Count, now[1].PicksOnly, string.Join(",", now[1].Set!), now[1].Priority, now[1].OffhandPick),
            (1, 2, false, "Priority", 3, (int?)7), "adding it has that rule cover, the pick kept");
        Check(!MonsterRuleLogic.CanAddTarget(now, "Wasp"), "and there is nothing more to add");
        Check(MonsterRuleLogic.CanAddTarget(now, "Fly") && !MonsterRuleLogic.CanAddTarget(now, "") && !MonsterRuleLogic.CanAddTarget(now, "Default"),
            "a monster without a rule can; no target and Default can't");

        // "Delete rule" on a rule's own page: what it says, and what its Yes does.
        Rule keeps = Setting(R("Wasp", 3), "Priority");
        keeps.OffhandPick = 7;
        Rynth(Def(), keeps);
        MonsterSimpleView.RuleTarget page = MonsterSimpleView.RuleTarget.OfMonster("Wasp");
        MonsterSimpleView.Deletion ask = MonsterSimpleView.AskDelete(Now(), page, new[] { "Wasp" })!.Value;
        Eq(ask.Title, "Delete the rule Wasp?", "a page opened by name asks about its rule");
        Check(ask.Text.Contains("It stays listed, holding only what was picked for Wasp.", StringComparison.Ordinal), "and says what stays");
        DamageCommands.RemoveListed(ask.Asked);
        now = Now();
        Eq((ask.Asked.Removed, now.Count, now[1].PicksOnly), (true, 2, true), "which is what happens");
        DamageCommands.Writes = 0;
        MonsterSimpleView.Deletion picks = MonsterSimpleView.AskDelete(now, page, new[] { "Wasp" })!.Value;
        Eq((picks.Title, picks.Text.Split('\n')[0]), ("Drop what was picked for Wasp?", "Drops what was picked for Wasp in the Full view (off hand)."),
            "a rule that only holds picks: the question is about them");
        DamageCommands.RemoveListed(picks.Asked);
        Eq((DamageCommands.Writes, Now().Count), (1, 1), "and Yes drops them");
        Check(MonsterSimpleView.AskDelete(Now(), page, Array.Empty<string>()) == null, "no rule, no question");
        Check(MonsterSimpleView.AskDelete(Now(), MonsterSimpleView.RuleTarget.OfMonster("Default"), Array.Empty<string>()) == null, "none about Default");
        Rynth(Def(), Setting(R("Wasp", 3), "Priority"));
        ask = MonsterSimpleView.AskDelete(Now(), page, Array.Empty<string>())!.Value;
        DamageCommands.EditRule("Wasp", r => r.Priority = 9);
        DamageCommands.Writes = 0;
        DamageCommands.RemoveListed(ask.Asked);
        Eq((DamageCommands.Writes, ask.Asked.Refused), (0, true), "a rule changed since it was asked about stays");

        // The debuff popup's texts, made with the rest of the popup.
        Rynth(Def(), Setting(R("Olthoi", 3), "Priority"), Setting(R("Olthoi Soldier", 4), "Priority"));
        MonsterSimpleView.DebuffPopupText popup = MonsterSimpleView.DebuffPopup(Now(), "Olthoi Soldier", own: true);
        Eq((popup.Title, popup.Back), ("Debuffs · Olthoi Soldier", "Back to rule Olthoi###db_back"), "the popup's title and its way back");
        Check(popup.BackTip.Contains("follow rule Olthoi again", StringComparison.Ordinal), "and what that does");
        popup = MonsterSimpleView.DebuffPopup(Now(), "Fly", own: false);
        Eq((popup.Title, popup.Back, popup.BackTip), ("Debuffs · Fly", "", ""), "no way back without a rule of its own");

        // AddRule.
        Rynth(Def());
        DamageCommands.AddRule("Drudge", "");
        DamageCommands.AddRule("drudge", "");
        Eq((DamageCommands.Writes, Now().Count), (1, 2), "AddRule: once");
    }

    // The Simple list in less room than its columns' least widths: columns give way.
    private static void NarrowColumns()
    {
        static string W(float available) => string.Join(" ", MonsterSimpleView.Widths(available, 10));
        Eq(W(412), "100 60 56 54 60 52 30", "the least width with every column");
        Eq(W(411), "133 80 56 54 68 0 30", "a pixel less: Spells is left out, and its gap goes to the others");
        // The panel at its least width, 480: 12 px each side, six gaps of 10 and the scrollbar of 12 off.
        const float Least = 480 - 24 - 60 - 12;
        Eq(W(Least), "132 86 56 54 36 0 30", "at the panel's least width the debuffs are only counted");
        Eq((MonsterSimpleView.CountsDebuffs(MonsterSimpleView.Widths(Least, 10)), MonsterSimpleView.CountsDebuffs(MonsterSimpleView.Widths(411, 10)),
            MonsterSimpleView.CountsDebuffs(MonsterSimpleView.Widths(412, 10))), (true, false, false), "only then");
        var x = new float[7];
        foreach (float available in new[] { 290f, 340f, Least, 400f, 411f, 412f, 429f, 600f, 900f })
        {
            float[] w = MonsterSimpleView.Widths(available, 10);
            MonsterSimpleView.Positions(w, 12, 10, x);
            Eq(x[MonsterSimpleView.SimpleRemove] + w[MonsterSimpleView.SimpleRemove], 12 + available + 60,
                "the remove button ends where the columns' room does, " + available);
            Check(w[MonsterSimpleView.SimpleName] >= 60 && w[MonsterSimpleView.SimpleWeapon] >= 60, "name and weapon keep some room, " + available);
        }
        MonsterSimpleView.Positions(MonsterSimpleView.Widths(Least, 10), 12, 10, x);
        Eq(x[MonsterSimpleView.SimpleSpells], x[MonsterSimpleView.SimpleRemove], "a column left out takes no place");
    }

    // A rule is there only for its picks when it says so, not for setting nothing.
    private static void PickMarker()
    {
        static Rule Slim(string name) => new() { Name = name, Priority = 1, Set = new List<string>(), OffhandPick = 7 };
        Rule def = R("Default");
        def.RulesSchema = 3;

        Rule own = Slim("Wasp");
        var list = Rules(def, own);
        Check(!MonsterInherit.IsPickRule(own) && MonsterRuleLogic.Names(own, "Wasp Queen"), "the player's own rule that sets nothing still covers");
        Check(MonsterRuleLogic.Applying(list, "Wasp").Rule == own, "and applies to its monster");
        Rule holder = Slim("Wasp");
        holder.PicksOnly = true;
        Check(MonsterInherit.IsPickRule(holder) && !MonsterRuleLogic.Names(holder, "Wasp Queen"), "a marked one covers none");
        Check(!MonsterInherit.SameOwn(own, holder), "the two are not the same rule");
        Check(!MonsterInherit.IsPickRule(new Rule { Name = "Fly", Set = new List<string>(), PicksOnly = true }), "without a pick it holds nothing");

        Rule covered = holder.Clone();
        covered.Set = new List<string>();
        MonsterInherit.Cover(covered);
        Eq((covered.PicksOnly, covered.Set.Count, covered.Set[0]), (false, 1, "Priority"), "having it cover takes the mark away");
        Rule edited = holder.Clone();
        edited.Set = new List<string>();
        MonsterInherit.Apply(edited, r => r.Imperil = true);
        Check(!edited.PicksOnly && !MonsterInherit.IsPickRule(edited), "so does setting any field");
        Rule picked = holder.Clone();
        MonsterInherit.Apply(picked, r => r.PetPick = "E:Fire");
        Check(picked.PicksOnly, "a pick alone leaves it");

        Rule full = new() { Name = "Wasp", Priority = 4, Set = new List<string> { "Priority" }, OffhandPick = 7 };
        list = Rules(def, full);
        MonsterInherit.Drop(list, 1);
        Check(list.Count == 2 && full.PicksOnly && MonsterInherit.IsPickRule(full), "a dropped rule that stays for its picks is marked");
        list = Rules(def, Slim("Wasp"));
        MonsterInherit.Drop(list, 1);
        Check(list.Count == 2 && MonsterInherit.IsPickRule(list[1]), "so is the player's own that set nothing");

        // The mark and a field this engine doesn't know, read and written as the engine does.
        MonstersPanel.Payload read = JsonSerializer.Deserialize(
            """{"rules":[{"Name":"Default"},{"Name":"Wasp","Set":[],"OffhandPick":7,"PicksOnly":true,"Later":{"a":[1,"b"]},"Other":3},{"Name":"Fly"}]}""",
            MonstersPanelJsonContext.Default.Payload)!;
        Check(MonsterInherit.IsPickRule(read.Rules[1]) && !read.Rules[2].PicksOnly, "the mark is read; left out it is off");
        MonsterInherit.Apply(read.Rules[1], r => r.Priority = 3);
        string sent = JsonSerializer.Serialize(new MonstersPanel.Payload { Rules = read.Rules }, MonstersPanelJsonContext.Default.Payload);
        using JsonDocument doc = JsonDocument.Parse(sent);
        JsonElement[] rules = doc.RootElement.GetProperty("rules").EnumerateArray().ToArray();
        Eq((rules[1].GetProperty("Later").GetRawText(), rules[1].GetProperty("Other").GetInt32()), ("{\"a\":[1,\"b\"]}", 3),
            "unknown fields go back as they came");
        Check(!rules[1].TryGetProperty("PicksOnly", out _) && !rules[2].TryGetProperty("PicksOnly", out _) && !rules[2].TryGetProperty("Unknown", out _),
            "a rule without the mark sends none");
        Check(JsonSerializer.Serialize(new MonstersPanel.Payload { Rules = Rules(holder) }, MonstersPanelJsonContext.Default.Payload)
            .Contains("\"PicksOnly\":true"), "a marked one says so");
    }

    private static void PickRules()
    {
        static Rule Holding(string name) => new() { Name = name, Priority = 1, Set = new List<string>(), OffhandPick = 7, PetPick = "E:Cold", PicksOnly = true };
        static Rule Setting(Rule r, params string[] names) { r.Set = new List<string>(names); return r; }
        Rule def = R("Default", 1);
        def.RulesSchema = 3;

        Rule held = Holding("Wasp");
        var list = Rules(def, held);
        Check(MonsterInherit.IsPickRule(held) && MonsterInherit.Inherits(list), "sets nothing and holds a pick");
        Check(!MonsterInherit.IsPickRule(Setting(R("Wasp"))), "one that holds none covers");
        def.Set = new List<string>(); def.WeaponPick = 4;
        Check(!MonsterInherit.IsPickRule(def), "Default is never one");
        def.Set = null; def.WeaponPick = null;
        Eq((Covers(list, "Wasp"), Covers(list, "Wasp Drone")), ("(Default)", "(Default)"), "it covers no monster");
        Eq(MonsterRuleLogic.Applying(list, "Wasp").Origin, MonsterRuleLogic.RuleOrigin.Default, "its own among them");
        Check(ReferenceEquals(MonsterSimpleView.RuleTarget.OfMonster("Wasp").Own(list), held), "it is still the rule of the monster's name");
        Check(ReferenceEquals(MonsterRuleLogic.EnsureOwnRule(list, "wasp"), held) && list.Count == 2, "which an edit goes into");
        MonsterInherit.Apply(held, r => r.Priority = 4);
        Check(!MonsterInherit.IsPickRule(held), "once it sets something it is a rule like any other");
        Eq(Covers(list, "Wasp Drone"), "Wasp", "and covers");

        held = Holding("Wasp");
        MonsterInherit.Apply(held, MonsterInherit.Cover);
        Eq(string.Join(",", held.Set!), "Priority", "made to cover, it takes the priority it shows");
        Rule bare = Setting(R("Fly"));
        MonsterInherit.Cover(bare);
        Check(bare.Set!.Count == 0, "any other rule is left alone");

        held = Holding("Wasp");
        list = Rules(def, held);
        var tried = new List<Rule>(list);
        MonsterRuleLogic.AddNameRule(tried, "Wasp", "", out bool added);
        Check(added && tried.Count == 2 && !MonsterInherit.IsPickRule(tried[1]) && tried[1].OffhandPick == 7, "Add by name has it cover");
        Check(held.Set!.Count == 0, "in a copy: the list tried on is shared");
        Rule real = Setting(R("Wasp", 3), "Priority");
        var both = Rules(def, held, real);
        Check(ReferenceEquals(MonsterRuleLogic.AddNameRule(both, "Wasp", "", out added), real) && !added, "a rule of the name that covers is the one");
        Eq((MonsterRuleLogic.OwnAt(both, "wasp"), MonsterRuleLogic.OwnAt(both, "Fly")), (2, -1), "and the one an edit changes");
        Check(ReferenceEquals(MonsterSimpleView.Find(both, MonsterSimpleView.TargetKey(both, "Wasp")), real), "and Add target selects");

        Rule mine = Setting(R("Wasp", 5), "Priority");
        mine.OffhandPick = 7;
        list = Rules(def, mine);
        Check(MonsterSimpleView.RemoveText(list, mine, new[] { "Wasp" }).Contains("It stays listed, holding only what was picked for Wasp.", StringComparison.Ordinal),
            "removing a rule with a pick says it stays");
        MonsterInherit.Drop(list, 1);
        Check(list.Count == 2 && MonsterInherit.IsPickRule(mine) && mine.Priority == 5, "it stays for the pick, its values as they came");
        Eq(MonsterSimpleView.RemoveText(list, mine, new[] { "Wasp" }),
            "Drops what was picked for Wasp in the Full view (off hand).\nKept: HP and what has been learned.", "removing that one");
        Eq(MonsterSimpleView.UsedFor(mine, true), "Only holds what was picked for Wasp in the Full view, until something is set here", "its editor says what it is");
        Check(Take(list, mine) && list.Count == 1, "takes it out");
        Rule conditional = Setting(R("Wasp", 5, "range<5"), "Priority");
        conditional.OffhandPick = 7;
        list = Rules(def, conditional);
        MonsterInherit.Drop(list, 1);
        Eq(list.Count, 1, "a rule with a condition, which no pick counts on, goes whole");
        list = Rules(def, Setting(R("Wasp"), "Priority"));
        MonsterInherit.Drop(list, 1);
        Eq(list.Count, 1, "so does one without picks");

        // Two rules of one name and expression: each says what it holds, so neither gets the other's.
        Rule one = Setting(R("Wasp", 2), "Priority"), two = Holding("wasp"), other = Setting(R("Fly"), "Priority");
        var pair = Rules(def, one, two, other);
        MonsterInherit.SpellOutPicks(pair);
        Eq((one.WeaponPick, one.OffhandPick, one.PetPick, two.WeaponPick, two.OffhandPick, two.PetPick), ((int?)0, (int?)0, "", (int?)0, (int?)7, "E:Cold"),
            "like-named rules spell their picks out");
        Check(other.WeaponPick == null && other.PetPick == null && def.WeaponPick == null && !MonsterInherit.HasPick(one) && MonsterInherit.IsPickRule(two),
            "others leave them out, and nothing is picked by saying so");
        var apart = Rules(def, R("Wasp"), R("Wasp", expression: "range>5"));
        apart[1].Set = new List<string>();
        MonsterInherit.SpellOutPicks(apart);
        Check(apart[1].WeaponPick == null && apart[2].WeaponPick == null, "another expression is another rule");
        var olderPair = Rules(R("Default"), R("Wasp"), R("Wasp"));
        MonsterInherit.SpellOutPicks(olderPair);
        Check(olderPair[1].WeaponPick == null, "an older RynthAi gets none");

        // The default weapon picked: the DEFAULT rule's own weapon goes, with either RynthAi, and the pick stays.
        Rule older = R("Default");
        older.WeaponId = 5;
        Check(MonsterRuleLogic.ClearDefaultWeapon(Rules(older)) && older.WeaponId == 0 && older.WeaponPick == null, "older RynthAi: the rule's weapon goes");
        Rule newer = R("Default");
        newer.RulesSchema = 3; newer.WeaponId = 5; newer.WeaponPick = 7;
        Check(MonsterRuleLogic.ClearDefaultWeapon(Rules(newer)) && newer.WeaponId == 0 && newer.WeaponPick == 7, "newer: the pick is a field of its own and stays");
        Check(!MonsterRuleLogic.ClearDefaultWeapon(Rules(newer)), "nothing to do the second time");

        string drop = MonsterRuleLogic.ResetText(Rules(def, Holding("Wasp")), "Wasp", "Bow", Array.Empty<string>());
        Check(drop.StartsWith("Drops the weapon picked for it (Bow).", StringComparison.Ordinal), "resetting a monster with only picks drops the weapon alone");
    }

    // Where a field of rules that inherit comes from, as the cells and editors colour and word it,
    // and letting a field go.
    private static void Origins()
    {
        static Rule Setting(Rule r, params string[] names) { r.Set = new List<string>(names); return r; }
        Rule def = R("Default", 1);
        def.RulesSchema = 3;
        Rule rampager = Setting(R("Rampager", 1), "DamageType");
        rampager.DamageType = "Fire"; rampager.PetPick = "E:Cold";
        Rule champion = Setting(R("Champion", 6), "Priority", "Imperil");
        champion.Imperil = true;
        const string monster = "Rampager Champion";
        Rule mine = Setting(R(monster, 6), "Priority", "Fester");
        mine.Fester = true;
        var list = Rules(def, rampager, champion, mine);

        string Parent(Rule r, string field) => MonsterInherit.Parent(list, r, field).Name;
        Eq((Parent(mine, "Priority"), Parent(mine, "DamageType"), Parent(mine, "Vuln")), ("Champion", "Rampager", "Default"),
            "what a field would come from without the rule's own value");
        Eq(Parent(champion, "Priority"), "Default", "a rule that doesn't name this one gives it nothing");
        Eq(Parent(def, "Priority"), "Default", "Default has nothing under it");
        Rule conditional = Setting(R("Champ", 9, "range<5"), "Vuln");
        list.Add(conditional);
        Eq(Parent(mine, "Vuln"), "Default", "a rule with a condition is not counted as what is under");
        list.Remove(conditional);
        Rule first = Setting(R("Wasp", 2), "Priority"), second = Setting(R("Wasp", 3), "Priority");
        var twice = Rules(def, first, second);
        Check(ReferenceEquals(MonsterInherit.Parent(twice, first, "Priority"), second), "a later rule of the same name is under the earlier");
        Check(ReferenceEquals(MonsterInherit.Parent(twice, second, "Priority"), def), "not the other way round");
        // One chain asked about rules of one name, wherever they stand, one of them with a condition.
        Rule third = Setting(R("Wasp", 4, "range<5"), "Priority");
        var thrice = Rules(def, first, third, second);
        MonsterInherit.Chain wasps = MonsterInherit.For(thrice, "wasp");
        Eq((wasps.Parent(first, "Priority").Priority, wasps.Parent(second, "Priority").Name, wasps.Parent(third, "Priority").Priority,
                wasps.Parent(first, "Priority").Priority),
            (3, "Default", 3, 3), "under each: only those after it in the list");
        Eq((wasps.Source(second, "Vuln").Name, wasps.Source(third, "Vuln").Name), ("Default", "Default"), "what none of them sets is Default's");
        Check(ReferenceEquals(wasps.Parent(champion, "Priority"), def), "a rule of another name is judged by its own");

        MonsterInherit.Origin Of(string field) => MonsterInherit.Of(list, monster, mine, true, field);
        Eq((Of("Fester").Set, Of("Fester").From.Name), (true, "Default"), "set here, with what is under it");
        Eq((Of("Imperil").Set, Of("Imperil").From.Name), (false, "Champion"), "inherited, with the rule that gives it");
        MonsterInherit.Origin uncovered = MonsterInherit.Of(list, "Champion Drone", champion, false, "Priority");
        Eq((uncovered.Set, uncovered.From.Name), (false, "Champion"), "a monster without a rule sets nothing");

        Eq((MonsterFullView.ToneOf(Of("Fester")), MonsterFullView.Said(Of("Fester"))), (MonsterFullView.Tone.Own, "set here"), "gold: set here");
        Eq((MonsterFullView.ToneOf(Of("Imperil")), MonsterFullView.Said(Of("Imperil"))), (MonsterFullView.Tone.Named, "from Champion"), "teal: a name rule's");
        Eq((MonsterFullView.ToneOf(Of("Vuln")), MonsterFullView.Said(Of("Vuln"))), (MonsterFullView.Tone.Inherited, "from Default"), "dim: Default's");
        (string, MonsterFullView.Tone) Group(params string[] fields) => MonsterFullView.Said(fields.Select(Of).ToArray());
        Eq(Group("Fester", "Priority", "Imperil"), ("2 set here", MonsterFullView.Tone.Own), "several: how many are set here");
        Eq(Group("Imperil"), ("from Champion", MonsterFullView.Tone.Named), "several from one rule");
        Eq(Group("Vuln", "Yield"), ("from Default", MonsterFullView.Tone.Inherited), "several from Default");
        Eq(Group("Imperil", "Vuln"), ("inherited", MonsterFullView.Tone.Named), "from more than one rule");

        Rule given = MonsterInherit.Effective(list, monster, mine);
        Check(!ReferenceEquals(given, mine), "what a monster is given is a copy");
        Eq((given.DamageType, given.Imperil, given.Fester, given.Priority), ("Fire", true, true, 6),
            "with each field from the rule that gives it");
        Check(given.PetPick == null, "but no pick of another's");
        Check(mine.DamageType == "Auto" && !mine.Imperil, "the rule itself is left alone");
        Rule whole = R("Wasp");
        Check(ReferenceEquals(MonsterInherit.Effective(list, "Wasp", whole), whole), "a rule that sets everything is what is given");

        MonsterRuleLogic.AppliedRule applied = MonsterRuleLogic.Applying(list, monster);
        (string, MonsterRuleLogic.RuleOrigin) Giving(string field)
        {
            var a = MonsterRuleLogic.Giving(list, monster, applied, field);
            return (a.Rule.Name, a.Origin);
        }
        Eq(Giving("Priority"), (monster, MonsterRuleLogic.RuleOrigin.Own), "a cell from the monster's own rule");
        Eq(Giving("DamageType"), ("Rampager", MonsterRuleLogic.RuleOrigin.NameRule), "from a name rule");
        Eq(Giving("Vuln"), ("Default", MonsterRuleLogic.RuleOrigin.Default), "from Default");

        var pet = MonsterRuleLogic.Pet(MonsterRuleLogic.Giving(list, monster, applied, "PetDamage"),
            MonsterRuleLogic.Giving(list, monster, applied, "DamageType"), def);
        Eq((pet.Element, pet.From.Rule.Name, pet.FromDamageType), ("Fire", "Rampager", true), "the pet from a name rule's Damage type");

        Eq(string.Join(",", MonsterSimpleView.Debuffs(given).Select(w => w.Field)), "Imperil,Fester", "each debuff word knows its field");
        Check(MonsterSimpleView.Debuffs(Full("x")).All(w => MonsterSimpleView.DebuffFields.Contains(w.Field)), "every one is a debuff field");
        Check(MonsterSimpleView.DebuffFields.All(f => MonsterInherit.FieldNames.Contains(f)), "and a field RynthAi names");

        Check(MonsterSimpleView.RuleTarget.Listed(MonsterSimpleView.DefaultKey).Own(list) == null, "Default is nobody's own rule");
        Check(MonsterSimpleView.RuleTarget.OfMonster("Champion Drone").Own(list) == null, "a monster without a rule has none");
        Check(ReferenceEquals(MonsterSimpleView.RuleTarget.OfMonster(monster).Own(list), mine), "its rule of exactly its name");
        Check(ReferenceEquals(MonsterSimpleView.RuleTarget.Listed(MonsterSimpleView.KeyOf(list, champion)).Own(list), champion), "the listed rule");

        MonsterInherit.Release(mine, "fester");
        Eq(string.Join(",", mine.Set!), "Priority", "a field let go is no longer set");
        MonsterInherit.Release(mine, "Kite");
        Eq(mine.Set!.Count, 1, "letting go of an inherited one changes nothing");
        Rule everything = R("Olthoi");
        MonsterInherit.Release(everything, "Priority");
        Check(everything.Set!.Count == MonsterInherit.FieldNames.Count() - 1 && !everything.Set.Contains("Priority"),
            "a rule that set everything then sets all the others");
    }

    // The Element cell (2026-12-08): the Damage type the rules give a monster, from the rule that gives
    // the field, coloured by where that rule is. Combat reads the same field (CombatManager.NamedElementOf).
    private static void Elements()
    {
        static Rule Setting(Rule r, params string[] names) { r.Set = new List<string>(names); return r; }
        Check(!MonsterRuleLogic.IsElementSet(null) && !MonsterRuleLogic.IsElementSet("") && !MonsterRuleLogic.IsElementSet(" auto ")
            && MonsterRuleLogic.IsElementSet("Fire"), "Auto or blank names no element");

        Rule def = R("Default");
        def.RulesSchema = 3;
        def.DamageType = "Cold";
        Rule shadow = Setting(R("Shadow", 3), "DamageType");
        shadow.DamageType = " Fire ";
        Rule lord = Setting(R("Shadow Lord", 4), "Priority");
        Rule wasp = Setting(R("Wasp", 2), "Priority", "DamageType");
        wasp.DamageType = "Auto";
        Rule gloom = Setting(R("Gloom Shadow", 5), "Priority");
        var list = Rules(def, shadow, lord, wasp, gloom);

        (string, MonsterRuleLogic.RuleOrigin) Cell(string monster)
        {
            MonsterRuleLogic.AppliedRule applied = MonsterRuleLogic.Applying(list, monster);
            MonsterRuleLogic.AppliedRule given = MonsterRuleLogic.Giving(list, monster, applied, "DamageType");
            return (MonsterRuleLogic.Element(given), given.Origin);
        }
        Eq(Cell("Shadow Hunter"), ("Fire", MonsterRuleLogic.RuleOrigin.NameRule), "a name rule's element, trimmed");
        Eq(Cell("Shadow Lord"), ("Fire", MonsterRuleLogic.RuleOrigin.NameRule), "an own rule that leaves it: the name rule under it gives it");
        Eq(Cell("Wasp"), ("Auto", MonsterRuleLogic.RuleOrigin.Own), "an own rule's Auto is its own: Default's is not read in its place");
        Eq(Cell("Drudge"), ("Cold", MonsterRuleLogic.RuleOrigin.Default), "no rule: Default's");
        Eq(Cell("Gloom Shadow Wisp"), ("Fire", MonsterRuleLogic.RuleOrigin.NameRule),
            "the longest name covers it; what that rule leaves comes from the shorter one under it");
        Eq(MonsterRuleLogic.CoveringRule(list, "Gloom Shadow Wisp")?.Name, "Gloom Shadow", "the cover is the longest name");
        Eq((MonsterFullView.ToneOf(MonsterRuleLogic.RuleOrigin.Own), MonsterFullView.ToneOf(MonsterRuleLogic.RuleOrigin.NameRule),
                MonsterFullView.ToneOf(MonsterRuleLogic.RuleOrigin.Default)),
            (MonsterFullView.Tone.Own, MonsterFullView.Tone.Named, MonsterFullView.Tone.Inherited), "gold own, teal a name rule's, dim Default's");

        MonsterRuleLogic.AppliedRule hunter = MonsterRuleLogic.Applying(list, "Shadow Hunter");
        string tip = MonsterFullView.ElementTip(MonsterRuleLogic.Giving(list, "Shadow Hunter", hunter, "DamageType"), false, false);
        Check(tip.StartsWith("From rule \"Shadow\".", StringComparison.Ordinal), "the tip says which rule gives it");
        Check(tip.EndsWith("a copy of the one it follows.", StringComparison.Ordinal), "and that a pick makes the monster a rule of its own");
        MonsterRuleLogic.AppliedRule waspRule = MonsterRuleLogic.Applying(list, "Wasp");
        Check(!MonsterFullView.ElementTip(waspRule, false, true).Contains("a copy", StringComparison.Ordinal), "a monster with its own rule has nothing made");
        Check(MonsterFullView.ElementTip(MonsterRuleLogic.Applying(list, "Drudge"), true, true).StartsWith("Default element:", StringComparison.Ordinal),
            "the DEFAULT line's tip");
        Check(tip.Contains("A weapon picked for the monster still comes first.", StringComparison.Ordinal), "a weapon pick still wins over the element");

        // A pick on a covered monster's Element cell makes its own rule a copy of the cover, then sets the field there.
        DamageCommands.Rules = JsonSerializer.Serialize(new MonstersPanel.Payload { Rules = list.ToList() }, MonstersPanelJsonContext.Default.Payload);
        DamageCommands.Writes = 0;
        DamageCommands.Edit(MonsterSimpleView.RuleTarget.OfMonster("Shadow Hunter"), r => r.DamageType = "Acid", "DamageType");
        List<Rule> now = JsonSerializer.Deserialize(DamageCommands.Rules!, MonstersPanelJsonContext.Default.Payload)!.Rules;
        Rule? made = now.FirstOrDefault(r => r.Name == "Shadow Hunter");
        Eq((DamageCommands.Writes, now.Count, made?.DamageType, made?.Set != null && made.Set.Contains("DamageType")), (1, 6, "Acid", true),
            "the pick: one write, the monster's own rule, setting the element");
        Eq(now.Count(r => r.Name.Equals("Shadow", StringComparison.OrdinalIgnoreCase)), 1, "the rule it followed is left as it was, and not made twice");
        Eq(now.First(r => r.Name == "Shadow").DamageType, " Fire ", "and keeps its own element");
    }

    // As DamageCommands.FlipToggle changes one (that class is not compiled here).
    private static void DamageToggle(Rule r, string field) => r.SetToggle(field, !r.GetToggle(field));

    // Asks about a listed rule and answers at once.
    private static bool Take(List<Rule> rules, Rule rule) =>
        MonsterSimpleView.Removal.Of(rules, MonsterSimpleView.KeyOf(rules, rule))!.From(rules);

    // A list that changed between the question and the answer.
    private static void Removals()
    {
        // The list as asked about, the answer given after `change`.
        static (bool Removed, bool Refused, int Left) After(Func<List<Rule>> make, int ask, Action<List<Rule>> change)
        {
            List<Rule> list = make();
            MonsterSimpleView.Removal removal = MonsterSimpleView.Removal.Of(list, MonsterSimpleView.KeyOf(list, list[ask]))!;
            change(list);
            bool removed = removal.From(list);
            Eq(removal.Removed, removed, "the answer is kept");
            return (removed, removal.Refused, list.Count);
        }
        static List<Rule> Three() => Rules(R("Default"), R("Wasp", 2), R("Wasp", 3), R("Wasp", 4));
        static List<Rule> Alike() => Rules(R("Default"), R("Wasp", 2), R("Wasp", 2));

        Eq(After(Three, 2, l => l.RemoveAt(1)), (false, true, 3), "an earlier rule of the name went: the next is not removed for it");
        Eq(After(Three, 2, l => l.RemoveAt(2)), (false, true, 3), "the rule itself went");
        Eq(After(Alike, 1, l => l.RemoveAt(1)), (false, true, 2), "one of two alike went: the other stays");
        Eq(After(Three, 2, l => l[2].Priority = 9), (false, true, 4), "the rule was changed");
        Eq(After(Three, 2, l => l[2].OffhandPick = 7), (false, true, 4), "something was picked for it");
        Eq(After(Three, 2, l => { l.Add(R("Fly")); l[1].Priority = 7; }), (true, false, 4), "other rules changing is no matter");
        Eq(After(Three, 2, l => { l[2] = l[2].Clone(); l[2].OffhandPick = 0; l[2].PetPick = ""; l[2].WeaponName = "Sword"; }), (true, false, 3),
            "nor picks said to be none, or a name RynthAi filled in");

        static List<Rule> Inheriting()
        {
            Rule def = R("Default"), wasp = R("Wasp", 2);
            def.RulesSchema = 3;
            wasp.Set = new List<string> { "Priority" };
            return Rules(def, wasp);
        }
        Eq(After(Inheriting, 1, l => l[1].Imperil = !l[1].Imperil), (true, false, 1), "what the rule only inherits may change");
        Eq(After(Inheriting, 1, l => l[1].Set!.Add("Imperil")), (false, true, 2), "not what it sets");
    }

    private static Rule R(string name, int priority = 1, string expression = "") =>
        new() { Name = name, Priority = priority, MatchExpression = expression };

    private static List<Rule> Rules(params Rule[] rules) => new(rules);

    private static string Covers(List<Rule> rules, string monster) => MonsterRuleLogic.CoveringRule(rules, monster)?.Name ?? "(Default)";

    // A rule with everything set, so a copy shows what it keeps and what it leaves on follow.
    private static Rule Full(string name) => new()
    {
        Name = name, Category = "Olthoi", MatchExpression = "range>5", Priority = 5, DamageType = "Fire", PreferredDamage = "Melee",
        WeaponId = 1234, OffhandId = 2, PreferredAmmoItemId = -2147000001, PetDamage = "Acid", AttackPower = "Reckless", Kite = "PullAway", ExVuln = "Cold",
        Fester = true, Broadside = true, GravityWell = true, Imperil = true, Yield = true, Vuln = true,
        Corrosion = true, Corruption = true, DestructiveCurse = true, WeakeningCurse = true, FesteringCurse = true,
        UseArc = true, UseBolt = false, UseRing = true, UseStreak = true, UseBlast = true, UseWall = true,
        CustomDebuffs = "Harm Other",
    };

    private static readonly string[] Toggles =
    {
        "Fester", "Broadside", "GravityWell", "Imperil", "Yield", "Vuln", "Corrosion", "Corruption", "DestructiveCurse",
        "WeakeningCurse", "FesteringCurse", "UseArc", "UseBolt", "UseRing", "UseStreak", "UseBlast", "UseWall",
    };

    private static void SameSpells(Rule copy, Rule from, string what)
    {
        foreach (string f in Toggles) Eq(copy.GetToggle(f), from.GetToggle(f), $"{what}: {f}");
        Eq((copy.Priority, copy.DamageType, copy.ExVuln, copy.CustomDebuffs, copy.Category),
            (from.Priority, from.DamageType, from.ExVuln, from.CustomDebuffs, from.Category), what + ": priority, damage, extra vuln, own debuffs, category");
    }

    private static void NewRules()
    {
        Rule def = Full("Default");
        Rule own = MonsterRuleLogic.CopyOfDefault(def, "Drudge Skulker");
        Eq(own.Name, "Drudge Skulker", "a copy of Default takes the new name");
        SameSpells(own, def, "a copy of Default");
        Eq(own.WeaponId, 0, "it doesn't take Default's weapon: 0 follows the DEFAULT line");
        Eq((own.OffhandId, own.PetDamage, own.AttackPower, own.Kite, own.PreferredDamage, own.MatchExpression),
            (0, "PAuto", "Default", "Default", "Auto", ""), "off hand, pet, power, kite, prefer follow Default; no match expression");

        Rule olthoi = Full("Olthoi");
        Rule copy = MonsterRuleLogic.CopyOfNameRule(olthoi, "Olthoi Soldier");
        Eq(copy.Name, "Olthoi Soldier", "a copy of a name rule takes the new name");
        SameSpells(copy, olthoi, "a copy of a name rule");
        Eq((copy.WeaponId, copy.OffhandId, copy.PetDamage, copy.AttackPower, copy.Kite, copy.PreferredDamage, copy.MatchExpression),
            (1234, 2, "Acid", "Reckless", "PullAway", "Melee", ""), "it keeps the name rule's weapon and own choices; no match expression");
        Eq((copy.PreferredAmmoItemId, own.PreferredAmmoItemId), (-2147000001, 0), "a copy of a name rule keeps its ammo; one of Default is on auto");

        var rules = Rules(Full("Default"));
        Rule made = MonsterRuleLogic.EnsureOwnRule(rules, "Drudge Skulker");
        Check(rules.Count == 2 && ReferenceEquals(rules[1], made), "a first edit makes the monster's rule, right after Default");
        Eq(made.WeaponId, 0, "made from Default: no weapon of its own");
        made.Priority = 9;
        Check(ReferenceEquals(MonsterRuleLogic.EnsureOwnRule(rules, "drudge skulker"), made) && rules.Count == 2, "the next edit changes that rule");
        Check(ReferenceEquals(MonsterRuleLogic.EnsureOwnRule(rules, "Default"), rules[0]) && rules[0].WeaponId == 1234, "an edit of Default is Default itself, its weapon untouched");

        // A monster a name rule covers starts from that rule, whatever is edited first.
        var covered = Rules(Full("Default"), R("Olthoi", priority: 3), Full("Olthoi Soldier"));
        covered[2].MatchExpression = ""; covered[2].Fester = false; covered[2].DamageType = "Cold";
        Rule fromRule = MonsterRuleLogic.EnsureOwnRule(covered, "Elite Olthoi Soldier");
        SameSpells(fromRule, covered[3], "a covered monster's first rule is a copy of the name rule that covers it");
        Eq((fromRule.Name, fromRule.WeaponId, fromRule.OffhandId, fromRule.PreferredDamage), ("Elite Olthoi Soldier", 1234, 2, "Melee"),
            "with that rule's weapon and own choices");
        Check(covered.Count == 4 && ReferenceEquals(covered[1], fromRule), "it too goes right after Default");
        Check(!ReferenceEquals(fromRule, covered[3]) && covered[3].Name == "Olthoi Soldier", "the name rule itself is left as it is");

        var uncovered = Rules(Full("Default"), R("Olthoi", priority: 3));
        Eq(MonsterRuleLogic.EnsureOwnRule(uncovered, "Drudge Skulker").Priority, 5, "no name rule covers it: a copy of Default");

        var conditional = Rules(Full("Default"), R("Olthoi", priority: 3, expression: "range>5"));
        Rule fromConditional = MonsterRuleLogic.EnsureOwnRule(conditional, "Olthoi Larvae");
        Eq((fromConditional.Priority, fromConditional.MatchExpression), (5, ""), "a name rule with an expression is not copied: Default is");
        var under = Rules(Full("Default"), R("Olthoi Larvae Queen", priority: 8), R("Olthoi", priority: 3, expression: "range>5"), R("Olth", priority: 4));
        Eq(MonsterRuleLogic.EnsureOwnRule(under, "Olthoi Larvae").Priority, 4, "the best name rule without an expression is copied");

        var none = Rules();
        Check(MonsterRuleLogic.EnsureOwnRule(none, "Default").UseBolt && none.Count == 1, "a list without a DEFAULT line gets one when edited");
        var bare = Rules();
        Check(MonsterRuleLogic.EnsureOwnRule(bare, "Wasp").UseBolt && bare.Count == 1, "a monster's first rule in an empty list starts from a plain Default");
    }

    private static (string, MonsterRuleLogic.RuleOrigin) Applied(MonsterRuleLogic.AppliedRule a) => (a.Rule.Name, a.Origin);

    // Which rule a monster's cells show.
    private static void Applies()
    {
        var rules = Rules(R("Default"), R("Olthoi", priority: 3), R("Olthoi Soldier", priority: 6));
        Eq(Applied(MonsterRuleLogic.Applying(rules, "Olthoi Soldier")), ("Olthoi Soldier", MonsterRuleLogic.RuleOrigin.Own), "its exact-name rule is its own");
        Eq(Applied(MonsterRuleLogic.Applying(rules, "OLTHOI soldier")), ("Olthoi Soldier", MonsterRuleLogic.RuleOrigin.Own), "own without case");
        Eq(Applied(MonsterRuleLogic.Applying(rules, "Olthoi Larvae")), ("Olthoi", MonsterRuleLogic.RuleOrigin.NameRule), "else the name rule covering it");
        Eq(Applied(MonsterRuleLogic.Applying(rules, "Drudge")), ("Default", MonsterRuleLogic.RuleOrigin.Default), "else Default");
        Eq(Applied(MonsterRuleLogic.Applying(rules, "Default")), ("Default", MonsterRuleLogic.RuleOrigin.Default), "the DEFAULT row is Default");
        Eq(Applied(MonsterRuleLogic.Applying(Rules(), "Drudge")), ("Default", MonsterRuleLogic.RuleOrigin.Default), "no rules: a plain Default");
        var dup = Rules(R("Default"), R("Banderling", 2, expression: "range>5"), R("banderling", 7));
        var mine = MonsterRuleLogic.Applying(dup, "Banderling");
        Eq((mine.Rule.Priority, mine.Origin, mine.Instead), (2, MonsterRuleLogic.RuleOrigin.Own, ""),
            "two rules of its exact name: the higher one is its own, with an expression or without");

        Eq(Applied(MonsterRuleLogic.WithoutOwn(rules, "Olthoi Soldier")), ("Olthoi", MonsterRuleLogic.RuleOrigin.NameRule), "dropping its own rule leaves the shorter name rule");
        Eq(Applied(MonsterRuleLogic.WithoutOwn(rules, "Olthoi")), ("Default", MonsterRuleLogic.RuleOrigin.Default), "dropping the only rule covering it leaves Default");
        Eq(Applied(MonsterRuleLogic.WithoutOwn(rules, "Olthoi Larvae")), ("Olthoi", MonsterRuleLogic.RuleOrigin.NameRule), "nothing of its own to drop");
        Check(rules.Count == 3, "asking does not change the list");

        Eq(MonsterRuleLogic.OriginText(MonsterRuleLogic.Applying(rules, "Olthoi Soldier")), "From this monster's own rule.", "tooltip: own");
        Eq(MonsterRuleLogic.OriginText(MonsterRuleLogic.Applying(rules, "Olthoi Larvae")), "From rule \"Olthoi\".", "tooltip: name rule");
        Eq(MonsterRuleLogic.OriginText(MonsterRuleLogic.Applying(rules, "Drudge")), "From Default.", "tooltip: Default");
        Conditional();
    }

    // Name rules with a match expression: never shown as the cover, but named where they would win.
    private static void Conditional()
    {
        static string Instead(List<Rule> rules, string monster) => MonsterRuleLogic.Applying(rules, monster).Instead;
        const string one = "Rule Olthoi applies instead while its condition is true.";

        var rules = Rules(R("Default"), R("Olthoi", expression: "range>5"));
        Eq(Applied(MonsterRuleLogic.Applying(rules, "Olthoi Larvae")), ("Default", MonsterRuleLogic.RuleOrigin.Default), "only a conditional rule names it: Default is shown");
        Eq(MonsterRuleLogic.OriginText(MonsterRuleLogic.Applying(rules, "Olthoi Larvae")), "From Default.\n" + one, "and the tooltip says what takes over");
        Eq(Instead(rules, "Drudge"), "", "a monster it doesn't name hears nothing of it");
        Eq(Instead(rules, "Default"), "", "the DEFAULT row hears nothing of it");

        Eq(Instead(Rules(R("Olthoi", expression: "x"), R("Larvae Queen")), "Olthoi Larvae Queen"), "", "ranked below the cover: it never wins, so no line");
        Eq(Instead(Rules(R("Larvae"), R("Olthoi", expression: "x")), "Olthoi Larvae"), "", "equally long but lower in the list than the cover: no line");
        Eq(Instead(Rules(R("Olthoi", expression: "x"), R("Larvae")), "Olthoi Larvae"), one, "equally long and higher in the list: it wins while true");
        Eq(Instead(Rules(R("Olt"), R("Olthoi", expression: "x")), "Olthoi Larvae"), one, "longer than the cover: it wins while true");
        Eq(Instead(Rules(R("Olt", expression: "x"), R("Olthoi", expression: "y")), "Olthoi Larvae"),
            "Rules Olthoi, Olt apply instead while their conditions are true.", "several, best first");
        Eq(Instead(Rules(R("Olthoi Larvae"), R("Olthoi", expression: "x")), "Olthoi Larvae"), "", "nothing outranks its own rule");
        Eq(Instead(Rules(R("", expression: "x")), "Olthoi"), "", "a rule without a name names nobody");

        var def = Rules(R("Default"), R("Olthoi", expression: "x"));
        var (_, from) = MonsterRuleLogic.Preferred(MonsterRuleLogic.Applying(def, "Olthoi Larvae"), def[0]);
        Eq(from.Instead, one, "a value that comes from Default keeps the line");

        var own = Rules(R("Default"), R("Olthoi", expression: "x"));
        Eq(MonsterRuleLogic.AlsoCovered(own, "Olthoi", new[] { "Olthoi", "Olthoi Larvae", "Drudge" }).Count, 1, "dropping a conditional rule changes those it takes while true");
        string drop = MonsterRuleLogic.ResetText(Rules(R("Olthoi", expression: "x"), R("Olthoi Larvae")), "Olthoi Larvae", "", Array.Empty<string>());
        Check(drop.Contains("It then follows Default.\n" + one, StringComparison.Ordinal), "dropping an own rule says what a conditional rule then does");
    }

    // The off hand the rules give, read the way CombatManager.OffhandChoiceFor reads them.
    private static void OffHand()
    {
        const int item = -2147000000, other = 777777;   // item ids; one past int.MaxValue reads negative
        // rule's value, Default's value → the value that applies, and whether it is the rule's
        var cases = new (int Rule, int Default, int Value, bool FromRule, string What)[]
        {
            (0, 0, 0, false, "nothing set anywhere: Auto"),
            (0, 2, 2, false, "unset rule: Default's mode"),
            (0, item, item, false, "unset rule: Default's item"),
            (1, 3, 1, true, "a rule's explicit Auto beats Default's mode"),
            (1, item, 1, true, "a rule's explicit Auto doesn't take Default's item"),
            (2, 4, 2, true, "a rule's mode beats Default's None"),
            (4, item, 4, true, "a rule's None takes no item"),
            (0, 4, 4, false, "Default's None"),
            (other, 0, other, true, "a rule's item"),
            (other, item, other, true, "a rule's item beats Default's"),
            (other, 2, other, true, "a rule's item under Default's mode"),
            (other, 4, 4, false, "Default's None ignores a rule's item"),
        };
        foreach (var c in cases)
        {
            var rules = Rules(new Rule { Name = "Default", OffhandId = c.Default }, new Rule { Name = "Olthoi", OffhandId = c.Rule });
            var (value, from) = MonsterRuleLogic.Offhand(MonsterRuleLogic.Applying(rules, "Olthoi Larvae"), rules[0]);
            Eq((value, from.Origin), (c.Value, c.FromRule ? MonsterRuleLogic.RuleOrigin.NameRule : MonsterRuleLogic.RuleOrigin.Default), c.What);
        }
        var own = Rules(new Rule { Name = "Default" }, new Rule { Name = "Wasp", OffhandId = 2 });
        Eq(MonsterRuleLogic.Offhand(MonsterRuleLogic.Applying(own, "Wasp"), own[0]).From.Origin, MonsterRuleLogic.RuleOrigin.Own, "from its own rule");
        var def = Rules(new Rule { Name = "Default", OffhandId = 3 });
        var shown = MonsterRuleLogic.Offhand(MonsterRuleLogic.Applying(def, "Wasp"), def[0]);
        Eq((shown.Value, shown.From.Origin), (3, MonsterRuleLogic.RuleOrigin.Default), "a monster no rule covers: Default's");
    }

    // The preferred damage the rules give, read the way CombatManager.PreferredDamageFor reads them.
    private static void Prefer()
    {
        (string, MonsterRuleLogic.RuleOrigin) Given(string rule, string def, string monster)
        {
            var rules = Rules(new Rule { Name = "Default", PreferredDamage = def }, new Rule { Name = "Olthoi", PreferredDamage = rule });
            var (value, from) = MonsterRuleLogic.Preferred(MonsterRuleLogic.Applying(rules, monster), rules[0]);
            return (value, from.Origin);
        }
        Eq(Given("Melee", "Missile", "Olthoi"), ("Melee", MonsterRuleLogic.RuleOrigin.Own), "the monster's own rule's");
        Eq(Given("Melee", "Missile", "Olthoi Larvae"), ("Melee", MonsterRuleLogic.RuleOrigin.NameRule), "the covering name rule's");
        Eq(Given("Auto", "Missile", "Olthoi"), ("Missile", MonsterRuleLogic.RuleOrigin.Default), "its own rule on Auto: Default's");
        Eq(Given("", "Missile", "Olthoi Larvae"), ("Missile", MonsterRuleLogic.RuleOrigin.Default), "a name rule that sets none: Default's");
        Eq(Given("Melee", "Missile", "Drudge"), ("Missile", MonsterRuleLogic.RuleOrigin.Default), "no rule covers it: Default's");
        Eq(Given("Auto", "Auto", "Olthoi"), ("Auto", MonsterRuleLogic.RuleOrigin.Default), "set nowhere: Auto");
        Check(!MonsterRuleLogic.IsPreferSet("auto") && !MonsterRuleLogic.IsPreferSet(null) && MonsterRuleLogic.IsPreferSet("War Magic"), "what counts as a kind");
    }

    // Rows keep their places while the player aims at them (HeldOrder).
    private static void Held()
    {
        static string Kept(string sorted, string before)
        {
            // A row is "name" or "name#key"; without a '#' the name is the key.
            List<(string Name, string Key)> Rows(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Split('#') is var p && p.Length > 1 ? (p[0], p[1]) : (x, x)).ToList();
            var rows = Rows(sorted);
            HeldOrder.Keep(rows, Rows(before), r => r.Key, r => r.Name);
            return string.Join(" ", rows.Select(r => r.Name));
        }
        Eq(Kept("Default C A B", "Default A B C"), "Default A B C", "new numbers don't move a row");
        Eq(Kept("Default N C M A B", "Default A B C"), "Default A B C N M", "rows not shown before follow, in sorted order");
        Eq(Kept("Default C A", "Default A B C"), "Default A C", "a row that is gone leaves the others in order");
        Eq(Kept("C A#9 B", "A#1 B C"), "A B C", "a row whose key changed is found by its name");
        Eq(Kept("a#2 b A#1", "A#1 b a#2"), "A b a", "two rows of one name are told apart by key");
        Eq(Kept("C B A", ""), "C B A", "nothing shown before: the sorted order");
        Eq(Kept("", "A B"), "", "nothing to show");
    }

    // What the D button says it will drop.
    private static void Reset()
    {
        var rules = Rules(R("Default"), R("Olthoi"), R("Olthoi Soldier"));
        string[] listed = { "Olthoi", "Olthoi Soldier", "Olthoi Larvae", "Drudge" };
        static bool Has(string text, string part) => text.Contains(part, StringComparison.Ordinal);

        string soldier = MonsterRuleLogic.ResetText(rules, "Olthoi Soldier", "Fire Sword", listed);
        Check(Has(soldier, "its own rule (priority") && Has(soldier, "and the weapon picked for it (Fire Sword)"), "own rule and weapon pick both named");
        Check(Has(soldier, "It then follows rule Olthoi."), "it then follows the name rule that remains");
        Check(Has(soldier, "Kept: an off hand or pet picked for it") && !Has(soldier, "they change too"), "what stays; its rule covers no other listed monster");

        string olthoi = MonsterRuleLogic.ResetText(rules, "Olthoi", "", listed);
        Check(Has(olthoi, "It then follows Default.") && !Has(olthoi, "weapon picked"), "rule only, back to Default");
        Check(Has(olthoi, "That rule also covers Olthoi Larvae: they change too."), "a rule that also covers others says which (not those with a longer rule)");

        string keeps = MonsterRuleLogic.ResetText(rules, "Olthoi Soldier", "", listed, "Fire Sword");
        Check(Has(keeps, "Kept: the weapon picked for it (Fire Sword), an off hand or pet picked for it"), "dropping the rule alone: the weapon pick is kept, and said so");
        Check(!Has(keeps, "and the weapon picked") && Has(keeps, "its own rule (priority") && Has(keeps, "It then follows rule Olthoi."), "only the rule goes");

        string weaponOnly = MonsterRuleLogic.ResetText(rules, "Olthoi Larvae", "Bow", listed);
        Check(Has(weaponOnly, "Drops the weapon picked for it (Bow).") && !Has(weaponOnly, "its own rule") && Has(weaponOnly, "It then follows rule Olthoi."),
            "only a weapon pick: only that is dropped, and the name rule stays");

        var two = Rules(R("Default"), R("Olthoi", expression: "range>5"), R("Olthoi"));
        string firstOfTwo = MonsterRuleLogic.ResetText(two, "Olthoi", "", listed);
        Check(Has(firstOfTwo, "Drops its own rule without a match expression, one of 2 (priority"), "two rules of its name: only one goes, and says which");
        Check(Has(firstOfTwo, "It then follows its next own rule (while its match expression is true).") && !Has(firstOfTwo, "follows Default"),
            "the other one applies then, not Default");
        string thenConditional = MonsterRuleLogic.ResetText(Rules(R("Default"), R("Olthoi"), R("Olthoi", expression: "range>5")), "Olthoi", "", listed);
        Check(Has(thenConditional, "It then follows its next own rule (while its match expression is true)."), "the one left has a condition");

        string many = MonsterRuleLogic.ResetText(Rules(R("a")), "a", "", new[] { "a", "ab", "ac", "ad", "ae", "af" });
        Check(Has(many, "also covers ab, ac, ad and 2 more"), "a long list is cut short");
        Eq(MonsterRuleLogic.ResetText(rules, "Drudge", "", listed), "Nothing of its own to drop.", "nothing to drop");
        Eq(MonsterRuleLogic.AlsoCovered(rules, "Olthoi Larvae", listed).Count, 0, "a monster without its own rule drops nobody's");
    }

    // What the weapon and off hand pickers offer, from RynthAi's Items list.
    private static void Casts()
    {
        Eq(CastsPerKill.Text(2.5, 4), "2.50", "casts per kill: two decimals");
        Eq(CastsPerKill.Text(0, 4), "—", "kills without a cast count: a dash");
        Eq(CastsPerKill.Text(0, 0), "—", "nothing killed: a dash");
        Eq(CastsPerKill.Text(3, 0), "—", "casts without a kill: a dash");
    }

    // The Pet cell without a per-monster pick: what RynthAi's PetManager takes from the rules.
    private static void Pets()
    {
        // One rule gives both fields, as where nothing is inherited.
        static MonsterRuleLogic.PetShown Shown(MonsterRuleLogic.AppliedRule a, Rule def) => MonsterRuleLogic.Pet(a, a, def);
        static (string, MonsterRuleLogic.RuleOrigin, bool) Pet(string monster, params Rule[] list)
        {
            List<Rule> rules = Rules(list);
            var p = Shown(MonsterRuleLogic.Applying(rules, monster), MonsterRuleLogic.DefaultOf(rules));
            return (p.Element, p.From.Origin, p.FromDamageType);
        }
        Rule Def(string pet = "PAuto") { Rule d = R("Default"); d.PetDamage = pet; return d; }
        Rule Of(string name, string pet = "PAuto", string type = "Auto") { Rule r = R(name); r.PetDamage = pet; r.DamageType = type; return r; }

        Eq(Pet("Drudge", Def()), ("", MonsterRuleLogic.RuleOrigin.Default, false), "nothing named: Auto");
        Eq(Pet("Drudge", Def("Fire")), ("Fire", MonsterRuleLogic.RuleOrigin.Default, false), "Default's pet damage");
        Eq(Pet("Drudge", Def("Fire"), Of("Drudge", "Cold")), ("Cold", MonsterRuleLogic.RuleOrigin.Own, false), "own rule's pet damage");
        Eq(Pet("Drudge Skulker", Def("Fire"), Of("Drudge", "Acid")), ("Acid", MonsterRuleLogic.RuleOrigin.NameRule, false), "name rule's pet damage");
        Eq(Pet("Drudge", Def("Fire"), Of("Drudge", "PAuto", "Slash")), ("Slash", MonsterRuleLogic.RuleOrigin.Own, true), "a rule on Auto: its Damage type, before Default's pet damage");
        Eq(Pet("Drudge", Def("Fire"), Of("Drudge", "Pierce", "Slash")), ("Pierce", MonsterRuleLogic.RuleOrigin.Own, false), "pet damage before damage type");
        Eq(Pet("Drudge", Def("Fire"), Of("Drudge")), ("Fire", MonsterRuleLogic.RuleOrigin.Default, false), "a rule naming neither: Default's pet damage");
        Rule defType = Def(); defType.DamageType = "Cold";
        Eq(Pet("Drudge", defType), ("", MonsterRuleLogic.RuleOrigin.Default, false), "Default's Damage type summons nothing");
        Eq((MonsterRuleLogic.PetElement("electric"), MonsterRuleLogic.PetElement("PAuto"), MonsterRuleLogic.PetElement("Auto"), MonsterRuleLogic.PetElement(null)),
            ("Lightning", "", "", ""), "elements as RynthAi normalizes them");

        List<Rule> typed = Rules(Def(), Of("Olthoi", "PAuto", "Cold"));
        Eq(MonsterRuleLogic.PetOriginText(Shown(MonsterRuleLogic.Applying(typed, "Olthoi Larvae"), typed[0])),
            "The Damage type of rule \"Olthoi\".", "tooltip: a name rule's damage type");
        List<Rule> fire = Rules(Def("Fire"));
        Eq(MonsterRuleLogic.PetOriginText(Shown(MonsterRuleLogic.Applying(fire, "Drudge"), fire[0])),
            "From Default.\nThe Summons settings' Pet element, when set, comes first.", "tooltip: Default's, which the setting beats");
    }

    // The rule class as the panels send it back: RynthAi's preferred ammo goes out as it came in,
    // under the plugin's key, a 0 included (without the key RynthAi keeps its own value).
    private static void RulesJson()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, IncludeFields = true };
        Rule read = JsonSerializer.Deserialize<Rule>("{\"Name\":\"Drudge\",\"PreferredAmmoItemId\":-2147000001}", options)!;
        Eq(read.PreferredAmmoItemId, -2147000001, "preferred ammo is read");
        Check(JsonSerializer.Serialize(read, options).Contains("\"PreferredAmmoItemId\":-2147000001", StringComparison.Ordinal), "and written back");
        Check(JsonSerializer.Serialize(R("Drudge"), options).Contains("\"PreferredAmmoItemId\":0", StringComparison.Ordinal), "a 0 is written too");
    }

    // The Full table's columns: their order, saved widths and where each is drawn.
    // The Spells column's words and what is said of them.
    private static void Shapes(DecisionLine decided)
    {
        static string On(Rule r) => string.Join(",", MonsterShapes.Chips(r).Select(c => c.Word));
        static string Casts(Rule r, ShapeRanges? ranges) => string.Join(" | ", MonsterShapes.Casts(r, ranges));
        static Rule With(params string[] on)
        {
            Rule r = R("x");
            foreach (string field in MonsterShapes.Fields) r.SetToggle(field, false);
            foreach (string word in on) r.SetToggle("Use" + word, true);
            return r;
        }
        var off = new ShapeRanges(0, 4, 0, 3, 0, 3);
        var on = new ShapeRanges(5, 4, 40, 3, 20, 2);

        Eq(On(With("Wall", "Bolt", "Ring", "Blast", "Streak", "Arc")), "Arc,Streak,Blast,Bolt,Ring,Wall", "the words in their order");
        Eq(On(With()), "", "none on");
        Eq(Casts(With(), on), "No shape is on: no attack spell is cast.", "no shape");
        Eq(Casts(With("Bolt"), on), "Casts Bolt by default.", "one shape");
        Eq(Casts(With("Bolt", "Arc", "Streak"), off), "Casts Arc by default (the first one on of Arc, Streak, Blast, Bolt).", "Arc first");
        Eq(Casts(With("Bolt", "Streak", "Blast"), off), "Casts Streak by default (the first one on of Arc, Streak, Blast, Bolt).", "then Streak");
        Eq(Casts(With("Bolt", "Blast"), off), "Casts Blast by default (the first one on of Arc, Streak, Blast, Bolt).", "then Blast, with no Blast Range");
        Eq(Casts(With("Bolt", "Blast"), on), "Casts Bolt by default. | Blast instead when 2 or more monsters are in its fan within 20 yd.",
            "with a Blast Range a blast waits for its monsters");
        Eq(Casts(With("Ring"), on), "Casts Bolt by default. | Ring instead when 4 or more monsters are within 5 yd.", "a ring-only rule casts Bolt between");
        Eq(Casts(With("Arc", "Wall"), on), "Casts Arc by default. | Wall instead when 3 or more monsters are in its path to the target within 40 yd.", "a wall");
        Eq(Casts(With("Arc", "Ring", "Wall"), on), "Casts Arc by default. | Ring instead when 4 or more monsters are within 5 yd. | "
            + "Wall instead when 3 or more monsters are in its path to the target within 40 yd (a ring that is due comes first).", "ring before wall");
        Eq(Casts(With("Arc", "Ring", "Wall"), off), "Casts Arc by default. | Ring Range is 0: rings are never cast. | Wall Range is 0: walls are never cast.",
            "ranges that are off");
        Eq(Casts(With("Ring"), on with { MinRing = 1 }), "Casts Bolt by default. | Ring instead when a monster is within 5 yd.", "one is enough");
        Eq(Casts(With("Blast", "Ring", "Wall"), null), "Casts Blast by default. | Ring takes over when enough monsters are near. | "
            + "Wall takes over when enough monsters stand in its path.", "before RynthAi's settings are read");

        Eq(MonsterShapes.Tip(With("Arc", "Ring"), off, null, "From Default.", "Click to change them."),
            "Spell shapes: Arc, Ring\nCasts Arc by default.\nRing Range is 0: rings are never cast.\nFrom Default.\nClick to change them.", "the tooltip");
        Eq(MonsterShapes.Tip(With("Arc", "Ring"), on, decided, "", "Click to change them."),
            "Spell shapes: Arc, Ring\nRynthAi now: Arc, Ring\n  from Monsters rule 'Wasp'\n  Ring when 4 or more are within 5\nClick to change them.",
            "RynthAi's own word stands in for the general rules");
        Eq(MonsterShapes.Tip(With(), null, decided with { Value = "none", Why = "no spell shape is ticked" }, "", "Click to change them."),
            "Spell shapes: none\nRynthAi now: no attack spell\n  no spell shape is ticked\nClick to change them.", "and says when it casts none");
    }

    private static void Columns()
    {
        const int n = MonsterColumns.Count;
        Eq(string.Join("|", MonsterColumns.Headers), "Monster|Rule|Prio|HP|Weak to|Weapon|Element|Offhand|Pet|Prefer|Kills|Sec/kill|Debuffs|Spells", "the columns, in order");
        Eq((n, MonsterColumns.Keys.Length, MonsterColumns.DefaultWidths.Length), (14, 14, 14), "a key and a default for each");
        Eq(MonsterColumns.StoreKey(MonsterColumns.ColElement), "Damage3.element", "the Element column's width is saved by its own name");
        Eq(new HashSet<string>(MonsterColumns.Keys).Count, n, "no key twice");

        // Widths saved by the table before this one are under other keys: the new look starts afresh.
        var saved = new Dictionary<string, float> { ["Damage2.col0"] = 400, ["Damage2.col2"] = 300, ["Damage3.weapon"] = 240, ["Damage3.pet"] = 3, ["Damage3.monster"] = 900 };
        float[] w = MonsterColumns.Widths((key, fallback) => saved.TryGetValue(key, out float v) ? v : fallback);
        Eq((w[MonsterColumns.ColPrio], w[MonsterColumns.ColWeapon]), (50f, 240f), "an old layout is not read; a width saved now is");
        Eq(w[MonsterColumns.ColPet], MonsterColumns.MinWidth, "never narrower than the narrowest");
        Eq(w[MonsterColumns.ColMonster], 136f, "Monster's minimum is not the player's to set");

        float[] fresh = MonsterColumns.Widths((_, fallback) => fallback);
        for (int i = 0; i < n; i++) Eq(fresh[i], MonsterColumns.DefaultWidths[i], "nothing saved: default " + i);

        var x = new float[n];
        var d = new float[n];
        float table = MonsterColumns.Layout(fresh, 1280, x, d);
        Eq((table, d[MonsterColumns.ColMonster], x[MonsterColumns.ColMonster]), (1280f, 150f, 12f), "at 1280 Monster takes what the others leave");
        Eq(x[MonsterColumns.ColSpells] + d[MonsterColumns.ColSpells] + MonsterColumns.Gutter, 1280f, "the last column ends where the gutter starts");
        Eq(x[MonsterColumns.ColRule], 12f + 150 + 8, "a gap between columns");
        float part = MonsterColumns.Layout(fresh, 1279.6f, x, d);
        Check(part <= 1279.6f && d[MonsterColumns.ColMonster] == 149f, "a fraction of a pixel never makes it scroll");
        NarrowColumns(fresh, x, d);
        DragColumns(fresh);

        Check(MonsterColumns.RightAligned(MonsterColumns.ColPrio) && MonsterColumns.RightAligned(MonsterColumns.ColKills)
            && !MonsterColumns.RightAligned(MonsterColumns.ColWeapon), "numbers are set to the right");

        var rules = Rules(R("Default"), R("Olthoi"), R("Olthoi Soldier"));
        Eq((MonsterRuleLogic.RuleCell(MonsterRuleLogic.Applying(rules, "Olthoi Soldier")), MonsterRuleLogic.RuleCell(MonsterRuleLogic.Applying(rules, "Olthoi Larvae")),
            MonsterRuleLogic.RuleCell(MonsterRuleLogic.Applying(rules, "Drudge"))), ("own rule", "Olthoi", "Default"), "the Rule cell's words");
    }

    // A header edge trades width between the two columns beside it; nothing else moves.
    private static void DragColumns(float[] fresh)
    {
        int n = MonsterColumns.Count;
        var x = new float[n]; var d = new float[n];
        int weapon = MonsterColumns.ColWeapon, elem = MonsterColumns.ColElement, off = MonsterColumns.ColOffhand, rule = MonsterColumns.ColRule,
            mon = MonsterColumns.ColMonster;

        var w = (float[])fresh.Clone();
        MonsterColumns.Layout(w, 1280, x, d);
        var before = (float[])d.Clone(); var bx = (float[])x.Clone();
        Check(MonsterColumns.Drag(w, d, elem, 20), "Weapon|Element edge dragged right");
        MonsterColumns.Layout(w, 1280, x, d);
        Eq((d[weapon], d[elem], d[mon]), (before[weapon] + 20, before[elem] - 20, before[mon]), "Weapon widens, Element narrows, Monster stays");
        Eq((x[elem], x[weapon]), (bx[elem] + 20, bx[weapon]), "the edge follows the pointer; columns left of it stay put");
        for (int i = off; i < n; i++) Eq((x[i], d[i]), (bx[i], before[i]), "columns right of the pair don't move: " + i);

        w = (float[])fresh.Clone();
        MonsterColumns.Layout(w, 1280, x, d);
        before = (float[])d.Clone();
        MonsterColumns.Drag(w, d, rule, 30);
        MonsterColumns.Layout(w, 1280, x, d);
        Eq((d[mon], d[rule], d[MonsterColumns.ColPrio]), (before[mon] + 30, before[rule] - 30, before[MonsterColumns.ColPrio]), "Monster|Rule edge: Rule narrows, Monster takes it");

        w = (float[])fresh.Clone();
        MonsterColumns.Layout(w, 1280, x, d);
        MonsterColumns.Drag(w, d, off, 500);
        Eq(w[off], MonsterColumns.MinWidth, "a drag stops at the narrowest");
        Check(!MonsterColumns.Drag(w, (float[])w.Clone(), off, 5), "and goes no further");
        Check(!MonsterColumns.Drag(w, d, mon, 5) && !MonsterColumns.Drag(w, d, n, 5) && !MonsterColumns.Drag(w, d, off, 0), "no edge left of Monster or past the end");

        // In a narrow panel, where columns gave way, the drag starts from what is drawn.
        w = (float[])fresh.Clone();
        MonsterColumns.Layout(w, 1140, x, d);
        before = (float[])d.Clone(); bx = (float[])x.Clone();
        MonsterColumns.Drag(w, d, MonsterColumns.ColPet, 10);
        float table = MonsterColumns.Layout(w, 1140, x, d);
        Eq((table, d[off], d[MonsterColumns.ColPet], d[weapon], d[mon]), (1140f, before[off] + 10, before[MonsterColumns.ColPet] - 10, before[weapon], before[mon]),
            "narrow panel: only the pair changes, nothing springs back");
    }

    // A table narrower than its columns: some give way in turn, and only then does it scroll.
    private static void NarrowColumns(float[] fresh, float[] x, float[] d)
    {
        (float Table, float Rule, float Monster, float Weapon, float Element, float Offhand, float Pet, float Prefer, float Spells) At(float room) =>
            (MonsterColumns.Layout(fresh, room, x, d), d[MonsterColumns.ColRule], d[MonsterColumns.ColMonster], d[MonsterColumns.ColWeapon],
                d[MonsterColumns.ColElement], d[MonsterColumns.ColOffhand], d[MonsterColumns.ColPet], d[MonsterColumns.ColPrefer], d[MonsterColumns.ColSpells]);

        // The columns as they come take 1266, as before the Element column.
        Eq(At(1266), (1266f, 80f, 136f, 144f, 58f, 80f, 58f, 64f, 92f), "they all fit exactly");
        Eq(At(1256), (1256f, 70f, 136f, 144f, 58f, 80f, 58f, 64f, 92f), "Rule gives way first");
        Eq(At(1236), (1236f, 60f, 126f, 144f, 58f, 80f, 58f, 64f, 92f), "then Monster");
        Eq(At(1190), (1190f, 60f, 120f, 104f, 58f, 80f, 58f, 64f, 92f), "then Weapon");
        Eq(At(1150), (1150f, 60f, 120f, 92f, 58f, 56f, 54f, 64f, 92f), "then Offhand, then Pet");
        Eq(At(1130), (1130f, 60f, 120f, 92f, 48f, 56f, 44f, 64f, 92f), "then Element");
        Eq(At(1100), (1100f, 60f, 120f, 92f, 44f, 56f, 44f, 48f, 82f), "then Prefer, then Spells");
        Eq((At(1048).Spells, d[MonsterColumns.ColDebuffs]), (56f, 96f), "then Debuffs: a 1060 panel's table still fits");
        Eq(At(900), (1032f, 60f, 120f, 92f, 44f, 56f, 44f, 48f, 56f), "and only then is the table wider than the room");
        Eq((d[MonsterColumns.ColHp], d[MonsterColumns.ColSec], d[MonsterColumns.ColDebuffs]), (58f, 58f, 80f), "the others keep their widths");
        Eq(At(1189.5f).Weapon, 103f, "a fraction of a pixel never makes it scroll");
        for (int i = 1; i < MonsterColumns.Count; i++) Eq(x[i], x[i - 1] + d[i - 1] + MonsterColumns.Gap, "each column after the last: " + i);

        var slim = (float[])fresh.Clone();
        slim[MonsterColumns.ColRule] = 30;
        MonsterColumns.Layout(slim, 900, x, d);
        Eq(d[MonsterColumns.ColRule], 30f, "a column the player made narrower still stays");
        Eq((MonsterColumns.ShortHeaders.Length, MonsterColumns.ShrunkWidths.Length), (MonsterColumns.Count, MonsterColumns.Count), "a short header and a floor for each");
    }

    // What the Full table's cells say, and where their colour comes from.
    private static void FullCells()
    {
        Eq((MonsterFullView.ToneOf(MonsterRuleLogic.RuleOrigin.Own), MonsterFullView.ToneOf(MonsterRuleLogic.RuleOrigin.NameRule), MonsterFullView.ToneOf(MonsterRuleLogic.RuleOrigin.Default)),
            (MonsterFullView.Tone.Own, MonsterFullView.Tone.Named, MonsterFullView.Tone.Inherited), "a rule's value is coloured by its rule");
        Eq((MonsterFullView.ToneOf(MonsterRuleLogic.WeaponFrom.Pick), MonsterFullView.ToneOf(MonsterRuleLogic.WeaponFrom.OwnRule),
            MonsterFullView.ToneOf(MonsterRuleLogic.WeaponFrom.NameRule), MonsterFullView.ToneOf(MonsterRuleLogic.WeaponFrom.Auto)),
            (MonsterFullView.Tone.Own, MonsterFullView.Tone.Own, MonsterFullView.Tone.Named, MonsterFullView.Tone.Inherited), "a pick is the monster's own");

        Eq((MonsterFullView.AutoWeapon(""), MonsterFullView.AutoWeapon("Fire Sword")), ("Auto", "Auto · Fire Sword"), "the Auto weapon names the learned best");
        Eq((MonsterFullView.HpText(1850, false, false), MonsterFullView.HpText(1850, false, true), MonsterFullView.HpText(1850, true, true), MonsterFullView.HpText(0, false, false)),
            ("1,850", "~1,850", "1,850", "–"), "HP: grouped, an estimate marked, a hand-set number not");
        Check(MonsterFullView.HpTip(1850, true, false).Contains("set by you", StringComparison.Ordinal)
            && MonsterFullView.HpTip(1850, true, false).Contains("learned one", StringComparison.Ordinal), "a hand-set HP offers the learned one");
        Check(MonsterFullView.HpTip(900, false, true).StartsWith("Estimated", StringComparison.Ordinal)
            && MonsterFullView.HpTip(0, false, false).StartsWith("Max HP not known", StringComparison.Ordinal), "an estimate and an unknown say so");

        Eq((MonsterFullView.MonstersText(793, 793), MonsterFullView.MonstersText(12, 793), MonsterFullView.MonstersText(1, 1)),
            ("793 monsters", "12 of 793 monsters", "1 monster"), "the count of monsters");
        Eq((MonsterFullView.RulesText(13), MonsterFullView.RulesText(1), MonsterFullView.RulesText(0)), ("13 rules", "1 rule", "0 rules"), "the count of rules");

        float[] chips = { 40, 50, 60 };
        Eq(MonsterFullView.ChipsThatFit(chips, 4, 10, 158), 3, "all fit exactly");
        Eq(MonsterFullView.ChipsThatFit(chips, 4, 10, 157), 2, "one too many: the mark takes its place");
        Eq(MonsterFullView.ChipsThatFit(chips, 4, 10, 107), 1, "the second would leave no room for the mark");
        Eq(MonsterFullView.ChipsThatFit(chips, 4, 10, 30), 0, "none fit");
        Eq(MonsterFullView.ChipsThatFit(Array.Empty<float>(), 4, 10, 0), 0, "no chips");

        Eq(MonsterFullView.TierLine("R6", "Cold", 40, 812.4, 3, 240, 12, "3.2"), "R6 Cold: kills 40, crit 812, non-crit 240, casts per kill 3.2", "a spell tier's line");
        Eq(MonsterFullView.TierLine("—", "Slash", 2, 0, 0, 0, 0, "—"), "Slash: kills 2, crit –, non-crit –, casts per kill —", "no tier, nothing learned");
        Eq(MonsterFullView.NameTip("Details.", "", "", Array.Empty<string>()), "Details.", "a name with nothing learned");
        Eq(MonsterFullView.NameTip("Details.", "It evades 5%  ·  You evade 9%", "Since you logged in.", new[] { "R6 Cold: kills 1" }),
            "Details.\n\nIt evades 5%\nYou evade 9%\n\nSince you logged in.\n\nDamage per cast by spell tier:\nR6 Cold: kills 1",
            "the evades line a part to a line, the full numbers, the tiers");
    }

    // The Weapon cell: the pick, else the own or name rule's weapon, else Auto.
    private static void Weapons()
    {
        const int sword = -2147000000, bow = 555;
        static Rule With(string name, int weapon) { Rule r = R(name); r.WeaponId = weapon; return r; }
        static (MonsterRuleLogic.WeaponFrom, uint) Cell(uint pick, string monster, params Rule[] list)
        {
            var s = MonsterRuleLogic.Weapon(pick, MonsterRuleLogic.Applying(Rules(list), monster));
            return (s.From, s.Id);
        }
        const uint swordId = unchecked((uint)sword);
        Eq(Cell(7, "Drudge", With("Default", bow), With("Drudge", sword)), (MonsterRuleLogic.WeaponFrom.Pick, 7u), "the monster's pick comes first");
        Eq(Cell(0, "Drudge", With("Default", bow), With("Drudge", sword)), (MonsterRuleLogic.WeaponFrom.OwnRule, swordId), "then its own rule's weapon");
        Eq(Cell(0, "Drudge Skulker", With("Default", bow), With("Drudge", sword)), (MonsterRuleLogic.WeaponFrom.NameRule, swordId), "or the name rule's");
        Eq(Cell(0, "Drudge", With("Default", bow), With("Drudge", 0)), (MonsterRuleLogic.WeaponFrom.Auto, 0u), "a rule without a weapon: Auto");
        Eq(Cell(0, "Drudge", With("Default", bow), With("Drud", sword), With("Drudge", 0)), (MonsterRuleLogic.WeaponFrom.Auto, 0u), "its own rule has none: the name rule's is not used");
        Eq(Cell(0, "Mosswart", With("Default", bow)), (MonsterRuleLogic.WeaponFrom.Auto, 0u), "Default's weapon stays on the DEFAULT row");
        Eq(MonsterRuleLogic.Weapon(0, null).From, MonsterRuleLogic.WeaponFrom.Auto, "rules not loaded: Auto");
        Eq((MonsterRuleLogic.DefaultWeapon(7, With("Default", bow)), MonsterRuleLogic.DefaultWeapon(0, With("Default", sword)), MonsterRuleLogic.DefaultWeapon(0, R("Default"))),
            (7u, swordId, 0u), "the DEFAULT line's weapon: the kept one, else the Default rule's");
    }

    // The Simple view: the saved view choice, which rules it lists and their tags, what differs
    // from Default, and how an edit finds a listed rule again.
    private static void AddByName()
    {
        // The list after an add, each rule as name[expression]priority.
        static string Listed(List<Rule> rules) => string.Join(",", rules.ConvertAll(r => r.Name + "[" + r.MatchExpression + "]" + r.Priority));
        static (string, bool) Add(List<Rule> rules, string name, string expression)
        {
            Rule? r = MonsterRuleLogic.AddNameRule(rules, name, expression, out bool added);
            return (r == null ? "(none)" : r.Name + "[" + r.MatchExpression + "]" + r.Priority, added);
        }

        Rule def = Full("Default");
        var fresh = Rules(def, R("Drudge", 3));
        Eq(Add(fresh, "  Olthoi  ", " range>5 "), ("Olthoi[range>5]5", true), "a new name: added, trimmed, with Default's priority");
        Eq(Listed(fresh), "Default[range>5]5,Drudge[]3,Olthoi[range>5]5", "at the end of the list");
        Eq((fresh[2].WeaponId, fresh[2].OffhandId, fresh[2].PetDamage), (0, 0, "PAuto"), "a copy of Default: weapon, off hand and pet follow");
        Eq(Add(new List<Rule>(), "Olthoi", ""), ("Olthoi[]1", true), "no Default row: a plain one is copied");

        var same = Rules(def, R("Olthoi", 2, " range>5 "), R("Drudge", 3));
        string before = Listed(same);
        Eq(Add(same, "olthoi", "range>5"), ("Olthoi[ range>5 ]2", false), "same name and expression: found, without case, expressions trimmed");
        Eq(Listed(same), before, "and nothing changes");
        var plain = Rules(def, R("Olthoi", 2));
        Eq(Add(plain, "Olthoi", "   "), ("Olthoi[]2", false), "same name, no expression either: nothing changes");
        Eq(plain.Count, 2, "no second rule");

        var other = Rules(def, R("Olthoi", 2, "range>5"));
        Eq(Add(other, "Olthoi", "maxhp>1000"), ("Olthoi[maxhp>1000]5", true), "same name, another expression: a second rule");
        Eq(Listed(other), "Default[range>5]5,Olthoi[range>5]2,Olthoi[maxhp>1000]5", "the first keeps its expression and stays ahead");
        Eq(Add(other, "Olthoi", "Maxhp>1000").Item2, true, "expressions compare with case");

        var conditional = Rules(def, R("Olthoi", 2, "range>5"));
        Eq(Add(conditional, "Olthoi", ""), ("Olthoi[]5", true), "same name, no expression, beside a conditional rule: a second rule");
        Eq(Listed(conditional), "Default[range>5]5,Olthoi[range>5]2,Olthoi[]5", "behind it, so the condition still takes over");

        var behind = Rules(def, R("Drudge", 3), R("Olthoi", 2), R("Olthoi", 4, "range>9"));
        Eq(Add(behind, "OLTHOI", "range>5"), ("OLTHOI[range>5]5", true), "an expression beside a rule without one");
        Eq(Listed(behind), "Default[range>5]5,Drudge[]3,OLTHOI[range>5]5,Olthoi[]2,Olthoi[range>9]4", "goes ahead of it, or it would never be used");

        var nothing = Rules(def);
        Eq((Add(nothing, "   ", "range>5"), Add(nothing, "default", "range>5"), nothing.Count), (("(none)", false), ("(none)", false), 1), "a blank name or Default adds nothing");

        // The rule the Simple view selects.
        var keys = Rules(def, R("Olthoi", 2), R("Olthoi", 3, "range>5"), R("Olthoi", 4, "range>5"), R("Drudge", 6, " range>5 "));
        Eq(MonsterSimpleView.AddKey(keys, "olthoi", ""), MonsterSimpleView.KeyOf(keys, keys[1]), "found: that rule, not one with a condition");
        Eq(MonsterSimpleView.AddKey(keys, "Olthoi", "range>5"), MonsterSimpleView.KeyOf(keys, keys[2]), "found: the first of two alike");
        Check(ReferenceEquals(MonsterSimpleView.Find(keys, MonsterSimpleView.AddKey(keys, "Drudge", "range>5")!.Value), keys[4]), "found with its spaces: the key still finds it");
        MonsterSimpleView.RuleKey coming = MonsterSimpleView.AddKey(keys, "Olthoi", "maxhp>9")!.Value;
        Eq((keys.Count, MonsterSimpleView.Find(keys, coming)), (5, null), "asking for the key changes nothing");
        Rule? made = MonsterRuleLogic.AddNameRule(keys, "Olthoi", "maxhp>9", out _);
        Check(ReferenceEquals(MonsterSimpleView.Find(keys, coming), made), "the key finds the rule once it is made");
        Eq(MonsterSimpleView.AddKey(keys, " ", ""), null, "nothing to add: no key");
        // Typing a rule's "Only when": the key it will have, so it stays selected.
        keys = Rules(def, R("Olthoi", 2), R("Olthoi", 3, "range>5"), R("Olthoi", 4, "range>5"));
        MonsterSimpleView.RuleKey unconditional = MonsterSimpleView.KeyOf(keys, keys[1]);
        MonsterSimpleView.RuleKey retyped = MonsterSimpleView.Retyped(keys, unconditional, "range>5");
        Eq(retyped, new MonsterSimpleView.RuleKey("Olthoi", "range>5", 0), "ahead of the two that had that condition: the first of three");
        MonsterSimpleView.RuleKey last = MonsterSimpleView.Retyped(keys, MonsterSimpleView.KeyOf(keys, keys[3]), "range>5");
        Eq(last, new MonsterSimpleView.RuleKey("Olthoi", "range>5", 1), "behind one of that condition: the second");
        keys[1].MatchExpression = "range>5";
        Check(ReferenceEquals(MonsterSimpleView.Find(keys, retyped), keys[1]), "and once saved it finds the rule");
        keys[1].MatchExpression = "";
        Eq(MonsterSimpleView.Retyped(keys, MonsterSimpleView.DefaultKey, "x"), MonsterSimpleView.DefaultKey, "Default has no condition");
    }

    private static void Simple()
    {
        Eq((MonsterSimpleView.IsSimple(0f), MonsterSimpleView.IsSimple(MonsterSimpleView.Saved(true)), MonsterSimpleView.IsSimple(MonsterSimpleView.Saved(false))),
            (false, true, false), "nothing saved is Full; the choice reads back");
        Eq(MonsterSimpleView.IsSimple(17f), false, "anything else saved is Full");
        Eq(Array.IndexOf(MonsterColumns.Keys, "simple"), -1, "the view's key is no column's");

        Rule def = R("Default");
        Rule olthoi = R("Olthoi"), drudge = R("Drudge Skulker"), shadow = R("Shadow Lieutenant", expression: "range>5 && maxhp>1000 && metastate==\"Hunt\"");
        Rule nameless = R("", expression: "maxhp>5000");
        var rules = Rules(olthoi, def, drudge, shadow, nameless);
        var monsters = new[] { "Olthoi Soldier", "Olthoi Legionary", "Drudge Skulker", "Shadow Lieutenant" };

        var tags = new MonsterSimpleView.GroupTags();
        tags.Know(monsters);
        var list = MonsterSimpleView.List(rules, tags, "");
        Eq(string.Join("|", list.ConvertAll(l => MonsterSimpleView.ShownName(l.Rule))), "Olthoi|Drudge Skulker|Shadow Lieutenant|(any monster)",
            "every rule but Default, in list order");
        Eq((list[0].NameContains, list[1].NameContains, list[2].NameContains, list[3].NameContains), (true, false, false, false), "the name-contains tag");
        Eq(MonsterSimpleView.IsGroup("Drudge", new[] { "Drudge", "Drudge Skulker" }), true, "a met monster's name that covers others too is a group rule");
        Eq(MonsterSimpleView.IsGroup("drudge skulker", monsters), false, "case ignored");
        Eq(MonsterSimpleView.IsGroup("Mosswart", monsters), true, "a monster never met: by name");
        Eq((list[0].IfTag, list[2].IfTag.StartsWith("if: range>5", StringComparison.Ordinal), list[2].IfTag.EndsWith("…", StringComparison.Ordinal), list[3].IfTag),
            ("", true, true, "if: maxhp>5000"), "the if tag, shortened");
        Eq(MonsterSimpleView.List(rules, tags, "oLt").Count, 1, "the search filters by name");
        Eq(MonsterSimpleView.UsedFor(olthoi, true), "Used for every monster with “Olthoi” in its name", "a group rule's subtitle");
        Eq(MonsterSimpleView.UsedFor(drudge, false), "Used for Drudge Skulker", "one monster's subtitle");

        // The "name contains" tags are kept while the rule and monster names are.
        var kept = new MonsterSimpleView.GroupTags();
        kept.Know(monsters);
        MonsterSimpleView.List(rules, kept, "");
        Eq(kept.Searches, 4, "each rule name is searched for once");
        kept.Know(new[] { "Shadow Lieutenant", "Drudge Skulker", "olthoi legionary", "Olthoi Soldier" });
        MonsterSimpleView.List(rules, kept, "");
        Eq(kept.Searches, 4, "the same monsters, in another order and case: nothing searched");
        var longer = Rules(olthoi, def, drudge, shadow, nameless, R("Mosswart"), R("olthoi", expression: "range>2"));
        var again = MonsterSimpleView.List(longer, kept, "");
        Eq((kept.Searches, again[4].NameContains, again[5].NameContains), (5, true, true), "only a new rule name is searched for; one already known is not");
        kept.Know(new[] { "Olthoi Soldier", "Olthoi Legionary", "Drudge Skulker", "Shadow Lieutenant", "Drudge Skulker Elder" });
        Eq((MonsterSimpleView.List(rules, kept, "")[1].NameContains, kept.Searches), (true, 9), "another monster met: searched again, with the new answer");
        kept.Know(monsters);
        Eq((MonsterSimpleView.List(rules, kept, "")[1].NameContains, kept.Searches), (false, 13), "one gone: searched again");
        kept.Know(Array.Empty<string>());
        Eq(kept.IsGroup("Drudge Skulker"), true, "no monsters known: by name");

        // Finding a listed rule again.
        Rule first = R("Olthoi", priority: 2), second = R("olthoi", priority: 3), third = R("Olthoi", priority: 4, expression: "range>5");
        var twice = Rules(R("Default"), first, second, third);
        foreach (Rule r in twice) Check(ReferenceEquals(MonsterSimpleView.Find(twice, MonsterSimpleView.KeyOf(twice, r)), r), "a rule's key finds it: priority " + r.Priority);
        Eq(MonsterSimpleView.KeyOf(twice, second).Nth, 1, "the second of two like-named rules");
        Eq(MonsterSimpleView.Find(Rules(R("Default"), R("Olthoi")), MonsterSimpleView.KeyOf(twice, second)), null, "gone: null, never another");
        Check(ReferenceEquals(MonsterSimpleView.Find(twice, MonsterSimpleView.DefaultKey), twice[0]), "the Default key");
        Eq(MonsterSimpleView.TargetKey(twice, "OLTHOI"), MonsterSimpleView.KeyOf(twice, first), "Add target on a monster with a rule selects it");
        Eq(MonsterSimpleView.TargetKey(twice, "Olthoi Larvae"), new MonsterSimpleView.RuleKey("Olthoi Larvae", "", 0), "else the one about to be made");
        var made = Rules(R("Default"), R("Olthoi", priority: 6));
        Rule own = MonsterRuleLogic.EnsureOwnRule(made, "Olthoi Larvae");
        Check(ReferenceEquals(MonsterSimpleView.Find(made, new MonsterSimpleView.RuleKey("Olthoi Larvae", "", 0)), own), "which finds it once made");
        Eq(own.Priority, 6, "as a copy of its cover");

        // Taking out the listed rule that was clicked.
        Rule one = R("Olthoi", priority: 2), two = R("Olthoi", priority: 3), cond = R("Olthoi", priority: 4, expression: "range>5");
        var gone = Rules(R("Default"), one, two, cond);
        MonsterSimpleView.Removal clicked = MonsterSimpleView.Removal.Of(gone, MonsterSimpleView.KeyOf(gone, two))!;
        Check(!clicked.Removed && !clicked.Refused, "asked, not answered");
        Check(clicked.From(gone) && clicked.Removed, "the second of two like-named rules is removed");
        Check(gone.Count == 3 && gone.Contains(one) && !gone.Contains(two) && gone.Contains(cond), "that one, not the first of its name");
        Check(!clicked.From(gone) && clicked.Refused && gone.Count == 3, "gone already: no other of the name goes in its place");
        Check(Take(gone, cond) && gone.Count == 2 && gone.Contains(one), "the conditional one by its key");
        Check(MonsterSimpleView.Removal.Of(gone, MonsterSimpleView.DefaultKey) == null, "never the DEFAULT line");
        Removals();

        // Against Default.
        Rule d = R("Default");
        Rule same = MonsterRuleLogic.CopyOfDefault(d, "Drudge");
        Eq(MonsterSimpleView.FromDefault(same, d, 0), default, "a fresh copy of Default differs in nothing");
        same.DamageType = ""; d.ExVuln = "";
        Eq(MonsterSimpleView.FromDefault(same, d, 0), default, "unset and Auto / None are the same");
        Rule other = MonsterRuleLogic.CopyOfDefault(d, "Drudge");
        other.Priority = d.Priority + 1;
        Eq(MonsterSimpleView.FromDefault(other, d, 0), new MonsterSimpleView.Differences(false, false, true, false, false), "priority");
        other = MonsterRuleLogic.CopyOfDefault(d, "Drudge"); other.DamageType = "Cold"; other.Imperil = !d.Imperil;
        Eq(MonsterSimpleView.FromDefault(other, d, 0), new MonsterSimpleView.Differences(false, true, false, true, false), "damage and a debuff");
        Eq((MonsterSimpleView.ToggleDiffers(other, d, "Imperil"), MonsterSimpleView.ToggleDiffers(other, d, "Vuln")), (true, false), "which toggle");
        foreach (var (change, what) in new (Action<Rule>, string)[] { (r => r.Corrosion = !r.Corrosion, "a Void debuff"), (r => r.ExVuln = "Cold", "extra vuln"), (r => r.CustomDebuffs = "Harm Other", "own debuffs") })
        {
            other = MonsterRuleLogic.CopyOfDefault(d, "Drudge"); change(other);
            Eq(MonsterSimpleView.FromDefault(other, d, 0).Debuffs, true, what + " counts as debuffs");
        }
        other = MonsterRuleLogic.CopyOfDefault(d, "Drudge"); other.UseArc = !d.UseArc;
        Eq(MonsterSimpleView.FromDefault(other, d, 0), new MonsterSimpleView.Differences(false, false, false, false, true), "a spell shape");
        other = MonsterRuleLogic.CopyOfDefault(d, "Drudge"); other.WeaponId = 7;
        Eq((MonsterSimpleView.FromDefault(other, d, 0).Weapon, MonsterSimpleView.FromDefault(other, d, 7).Weapon), (true, false), "a weapon differs unless it is Default's");
        Eq((MonsterSimpleView.Weapon(other, 9), MonsterSimpleView.Weapon(same, 9), MonsterSimpleView.Weapon(same, 0)), ((7u, true), (9u, false), (0u, false)),
            "the weapon cell: the rule's, else Default's, else Auto");
        Eq(MonsterSimpleView.FromDefault(d, d, 7), default, "Default differs from nothing");

        // Debuff words.
        Rule words = R("x");
        words.Imperil = true; words.GravityWell = true; words.Corrosion = true; words.ExVuln = "Cold"; words.CustomDebuffs = "Harm Other";
        words.Vuln = false; words.Fester = false; words.Yield = false; words.Broadside = false;
        Eq(string.Join(",", MonsterSimpleView.Debuffs(words).Select(w => w.Word)), "Imperil,Gravity,Corrosion,+Cold vuln,+own", "debuffs as words");

        // Removing.
        string remove = MonsterSimpleView.RemoveText(rules, olthoi, monsters);
        Check(remove.Contains("Used by Olthoi Soldier, Olthoi Legionary: they then follow", StringComparison.Ordinal), "remove says who uses the rule");
        Check(MonsterSimpleView.RemoveText(rules, R("Mosswart"), monsters).Contains("No monster met so far uses it.", StringComparison.Ordinal), "or that nobody does");

        float[] wide = MonsterSimpleView.Widths(860, 10), narrow = MonsterSimpleView.Widths(500, 10);
        Eq((wide[MonsterSimpleView.SimpleWeapon], wide[MonsterSimpleView.SimpleDamage], wide[MonsterSimpleView.SimplePriority], wide[MonsterSimpleView.SimpleDebuffs],
                wide[MonsterSimpleView.SimpleSpells], wide[MonsterSimpleView.SimpleRemove]),
            (176f, 80f, 66f, 150f, 100f, 30f), "the columns' own widths in a wide panel");
        Eq(wide[MonsterSimpleView.SimpleName], 860f - 602f, "the monster takes the rest");
        Check(narrow[MonsterSimpleView.SimpleWeapon] < 176 && narrow[MonsterSimpleView.SimpleName] >= MonsterSimpleView.NameMin,
            "a narrow panel narrows the others");
        float[] slimmest = MonsterSimpleView.Widths(430, 10);
        Check(slimmest[MonsterSimpleView.SimpleName] >= 100 && slimmest[MonsterSimpleView.SimpleSpells] >= 52,
            "narrower still, the monster gives some of its room up");
        foreach (float available in new[] { 430f, 500f, 530f, 640f, 860f })
            Eq(MonsterSimpleView.Widths(available, 10).Sum(), available, "the columns fill " + available + " px and no more");
        NarrowColumns();

        // The name and its tags stay inside their column. 124 px: the narrowest it gets.
        static string Parts(float room, float name, float kind, float condition)
        {
            var (n, k, c) = MonsterSimpleView.NameParts(room, name, kind, condition);
            return n + " " + k + " " + c;
        }
        Eq(Parts(124, 44, 66, 0), "44 66 0", "a short name and its tag");
        Eq(Parts(124, 90, 66, 0), "50 66 0", "a longer name is cut to make room for the tag");
        Eq(Parts(110, 90, 66, 0), "90 0 0", "no room even then: the tag goes, the name keeps the room");
        Eq(Parts(124, 200, 0, 0), "124 0 0", "a long name is cut at the column's end");
        Eq(Parts(180, 44, 66, 90), "44 66 54", "a condition is cut to what is left");
        Eq(Parts(180, 200, 0, 60), "112 0 60", "a long name gives a whole condition its room");
        Eq(Parts(124, 200, 66, 90), "50 66 0", "and no condition where there is no room for one");
        foreach (float room in new[] { 40f, 90f, 124f, 200f, 400f })
            foreach (float name in new[] { 20f, 75f, 300f })
                foreach (float condition in new[] { 0f, 30f, 150f })
                {
                    var (n, k, c) = MonsterSimpleView.NameParts(room, name, 66, condition);
                    Check(n + (k > 0 ? 8 + k : 0) + (c > 0 ? 8 + c : 0) <= room && n <= name, "nothing past the room: " + room + " " + name + " " + condition);
                }

        // The list keeps four rows and two fifths of the room; the editor scrolls in the rest.
        Eq(MonsterSimpleView.ListHeight(500, 170, 30), 330f, "the editor takes what it needs");
        Eq(MonsterSimpleView.ListHeight(500, 450, 30), 200f, "but the list keeps two fifths");
        Eq(MonsterSimpleView.ListHeight(250, 450, 30), 120f, "and four rows");
        Eq(MonsterSimpleView.ListHeight(500, 0, 30), 440f, "an editor with little in it still has its place");
        Eq(MonsterSimpleView.ListHeight(140, 450, 30), 100f, "very low: the editor keeps its title line");
        Eq(MonsterSimpleView.ListHeight(50, 450, 30), 30f, "lower still: one row");

        Eq(MonsterSimpleView.ToggleSpacing(160, 6, 310), (20f, 6f, true), "toggles with room");
        Eq(MonsterSimpleView.ToggleSpacing(160, 6, 260), (12f, 4f, true), "closed up to stay on one line");
        Eq(MonsterSimpleView.ToggleSpacing(160, 6, 180), (20f, 6f, false), "else they wrap");
    }

    private static void Pickers()
    {
        static string Names(List<(uint Id, string Name)> list) => string.Join(",", list.Select(x => x.Name));
        const string json = """
            [{"id":1,"name":"Sword","kind":"weapon"},{"id":2,"name":"Aegis","kind":"shield"},
             {"id":3,"name":"Orb","kind":"wand"},{"id":4,"name":"Bow","kind":"Launcher"},
             {"id":5,"name":"Mystery","kind":""},{"id":6,"name":"Trinket","kind":"other"},
             {"id":3000000000,"name":"Axe","kind":"weapon"},{"id":0,"name":"Nothing","kind":"weapon"},{"id":1,"name":"Sword again","kind":"weapon"}]
            """;
        var learned = new List<(uint, string)> { (2, "Aegis"), (9, "Old Dagger") };
        CombatChoices c = CombatItems.Choices(CombatItems.Parse(json), learned);
        Eq(Names(c.All), "Aegis,Axe,Bow,Mystery,Old Dagger,Orb,Sword,Trinket", "names are looked up in everything, once each, by name");
        Eq(Names(c.MainHand), "Axe,Bow,Mystery,Old Dagger,Orb,Sword,Trinket", "weapon picker: no shields, not even a learned one");
        Eq(Names(c.OffHand), "Aegis,Axe,Mystery,Sword,Trinket", "off hand picker: no wands or launchers, listed items only");
        Check(c.All.Any(x => x.Id == 3000000000u), "an item id past int.MaxValue");

        CombatChoices old = CombatItems.Choices(CombatItems.Parse("""[{"id":1,"name":"Sword"},{"id":2,"name":"Aegis"},{"id":3,"name":"Orb"}]"""), learned);
        Eq(Names(old.MainHand), "Aegis,Old Dagger,Orb,Sword", "a RynthAi that gives no kinds: the weapon picker offers everything");
        Eq(Names(old.OffHand), Names(old.MainHand), "and so does the off hand picker");

        // Weapons the character no longer has: a learned one RynthAi can't name is only looked up,
        // never offered; a listed one RynthAi marks (missing) is offered after the carried ones.
        const string gone = """
            [{"id":11,"name":"Olthoi Voidclaw - Tinks 4","kind":"weapon"},{"id":12,"name":"Olthoi Voidclaw - Tinks 2","kind":"weapon"},
             {"id":13,"name":"Axe (missing)","kind":"weapon"},{"id":14,"name":"Zweihander","kind":"weapon"}]
            """;
        var gl = new List<(uint, string)> { (2147483900, "Weapon 2147483900"), (15, ""), (16, "Spear"), (17, "Zweihander") };
        CombatChoices g = CombatItems.Choices(CombatItems.Parse(gone), gl);
        Eq(Names(g.MainHand), "Olthoi Voidclaw - Tinks 2,Olthoi Voidclaw - Tinks 4,Spear,Zweihander #000E,Zweihander #0011,Axe (missing)",
            "gone learned weapons left out, missing last, twins RynthAi didn't tag get id digits");
        Check(g.All.Any(x => x.Id == 2147483900u) && g.All.Any(x => x.Id == 15), "a gone learned weapon is still looked up");
        Eq(Names(g.OffHand), "Olthoi Voidclaw - Tinks 2,Olthoi Voidclaw - Tinks 4,Zweihander #000E,Axe (missing)", "off hand: listed only, missing last");
        Check(CombatItems.IsUnnamed(7, "Weapon 7") && CombatItems.IsUnnamed(7, " ") && !CombatItems.IsUnnamed(7, "Weapon 8"), "unnamed means RynthAi's stand-in");
        CombatChoices tm = CombatItems.Choices(CombatItems.Parse("""[{"id":1,"name":"Bow (missing)"},{"id":2,"name":"Bow (missing)"}]"""), new List<(uint, string)>());
        Eq(Names(tm.MainHand), "Bow #0001 (missing),Bow #0002 (missing)", "the tag goes ahead of (missing)");

        Eq(CombatItems.Parse("not json").Count, 0, "unreadable: nothing");
        Eq(string.Join(",", CombatItems.Parse("""[{"id":null,"name":"Ghost"},{"id":"4","name":"Word"},{"id":2,"name":"Aegis"}]""").Select(i => i.Name)),
            "Aegis", "an entry without a number for its id is left out, not the rest");
        Eq(CombatItems.Parse("""[{"id":1,"name":"Sword","kind":7}]""").Single().Kind, "", "a kind that isn't text is no kind");
    }

    private static void Covering()
    {
        var rules = Rules(R("Default"), R("Olthoi"), R("Olthoi Soldier"), R("Soldier"), R("Olthoi Soldier Nymph"));
        Eq(Covers(rules, "Olthoi Larvae"), "Olthoi", "a name rule covers a monster whose name contains it");
        Eq(Covers(rules, "Drudge Skulker"), "(Default)", "no rule's name in it: only Default");
        Eq(Covers(rules, "Olthoi Soldier"), "Olthoi Soldier", "the monster's exact name wins over a shorter one higher up");
        Eq(Covers(rules, "Elite Olthoi Soldier"), "Olthoi Soldier", "the longest rule name wins, not the first in the list");
        Eq(Covers(rules, "olthoi SOLDIER"), "Olthoi Soldier", "names compare without case");
        Eq(Covers(rules, "Olthoi Soldier Nymph"), "Olthoi Soldier Nymph", "exact beats every shorter name");

        Eq(Covers(Rules(R("Drudge"), R("Skulker"), R("Default")), "Drudge Skulker"), "Skulker", "7 letters beat 6, whatever the order");
        Eq(Covers(Rules(R("Mosswart"), R("Gargoyle")), "Mosswart Gargoyle"), "Mosswart", "equally long names: the one higher in the list");
        Eq(Covers(Rules(R("Gargoyle"), R("Mosswart")), "Mosswart Gargoyle"), "Gargoyle", "equally long names, the other way round");

        var twice = Rules(R("Banderling", 2), R("banderling", 7));
        Eq(MonsterRuleLogic.CoveringRule(twice, "Banderling")?.Priority ?? -1, 2, "two rules of one name: the one higher in the list");

        Eq(Covers(Rules(R("Default")), "Default"), "(Default)", "Default is never a name rule");
        Eq(Covers(Rules(R("default"), R("")), "Defaulter"), "(Default)", "Default however it is spelled, and a rule without a name, cover nothing");
        Eq(Covers(Rules(R("   ")), "Big   Wasp"), "(Default)", "a blank name covers nothing");

        var expr = Rules(R("Olthoi"), R("Olthoi Soldier", expression: "range>5"));
        Eq(Covers(expr, "Olthoi Soldier"), "Olthoi Soldier", "the monster's exact-name rule is its own with an expression or without");
        Eq(Covers(expr, "Elite Olthoi Soldier"), "Olthoi", "a name rule with an expression is never the cover");
        Eq(Covers(new List<Rule>(), "Olthoi"), "(Default)", "no rules at all");
    }
}
