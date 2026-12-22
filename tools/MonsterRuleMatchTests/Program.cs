using RynthCore.MonsterRules;

namespace MonsterRuleMatchTests;

/// <summary>
/// Which Monsters rule covers a monster (MonsterRuleMatch, 2026-12-08): the engine's view (no
/// expression evaluator: names only), as the Damage panel uses it, and RynthAi's (with one).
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

    private sealed class Rule
    {
        public string Name = "";
        public string MatchExpression = "";
        public Rule(string name, string expr = "") { Name = name; MatchExpression = expr; }
    }

    private static Rule? Cover(List<Rule> rules, string monster) => MonsterRuleMatch.Find(rules, monster, r => r.Name);

    private static int Main()
    {
        RootAndKind();
        ExactAndTies();
        EngineIgnoresExpressions();
        WithEvaluator();
        DefaultAndBlank();
        Console.WriteLine($"MonsterRuleMatchTests: {_checks} checks, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    // The Damage panel inserts a monster's own rule right after Default and a name rule at the end:
    // either order, the kind's own rule covers the kind and the root rule the rest.
    private static void RootAndKind()
    {
        var def = new Rule("Default");
        var root = new Rule("Gloom Shadow");
        var kind = new Rule("Gloom Shadow Bowyer");
        foreach (var rules in new[] { new List<Rule> { def, root, kind }, new List<Rule> { def, kind, root } })
        {
            Check(ReferenceEquals(Cover(rules, "Gloom Shadow Bowyer"), kind), "the kind's own rule covers the kind");
            Check(ReferenceEquals(Cover(rules, "Gloom Shadow Battlemage"), root), "the root rule covers another kind");
            Check(ReferenceEquals(Cover(rules, "gloom shadow"), root), "any case");
            Check(Cover(rules, "Drudge") == null, "nothing: Default (null)");
        }
    }

    private static void ExactAndTies()
    {
        var rules = new List<Rule> { new("Shadow"), new("Gloom Shadow"), new("Gloom") };
        Eq(MonsterRuleMatch.Pick(rules, "Gloom Shadow", r => r.Name), 1, "the exact name");
        var ties = new List<Rule> { new("Shadow A"), new("Shadow B") };
        Eq(MonsterRuleMatch.Pick(ties, "Shadow A Shadow B", r => r.Name), 0, "equal lengths: list order");
    }

    private static void EngineIgnoresExpressions()
    {
        var rules = new List<Rule> { new("", "true"), new("Gloom", "false") };
        Eq(MonsterRuleMatch.Pick(rules, "Gloom Shadow", r => r.Name), 1, "no evaluator: a named rule by its name alone");
        Eq(MonsterRuleMatch.Pick(rules, "Drudge", r => r.Name), -1, "no evaluator: a nameless rule never");
    }

    private static void WithEvaluator()
    {
        var rules = new List<Rule> { new("Gloom"), new("Gloom Shadow", "false"), new("", "true") };
        Eq(MonsterRuleMatch.Pick(rules, "Gloom Shadow", r => r.Name, r => r.MatchExpression, (r, e) => e == "true"), 0,
            "a false expression drops the longer rule");
        Eq(MonsterRuleMatch.Pick(rules, "Drudge", r => r.Name, r => r.MatchExpression, (r, e) => e == "true"), 2,
            "no named match: the nameless expression rule");
        const string label = "* species==Drudge";   // as 2026.12.22.1 saved it
        Eq(MonsterRuleMatch.NameWithoutLabel(label, "species==Drudge").Length, 0, "load: the label goes");
        Eq(MonsterRuleMatch.NameWithoutLabel("Gloom", "x").Length, 5, "load: a name stays");
        var labelled = new List<Rule> { new(label, "true"), new("Gloom") };
        Eq(MonsterRuleMatch.Pick(labelled, "Drudge", r => r.Name, r => r.MatchExpression, (r, e) => e == "true"), 0, "a labelled expression rule matches by its expression");
        Eq(MonsterRuleMatch.Pick(labelled, "Gloom Shadow", r => r.Name, r => r.MatchExpression, (r, e) => e == "true"), 1, "a name rule wins over it");
        Eq(MonsterRuleMatch.Pick(labelled, "Drudge", r => r.Name), -1, "no evaluator (the engine): never");
    }

    private static void DefaultAndBlank()
    {
        var rules = new List<Rule> { new("Default"), new("DEFAULT"), new(""), new("  ") };
        Eq(MonsterRuleMatch.Pick(rules, "Default", r => r.Name), -1, "Default is never a match");
        Eq(MonsterRuleMatch.Pick(rules, "Anything", r => r.Name), -1, "blank names never match");
        Check(MonsterRuleMatch.IsDefault("default"), "IsDefault any case");
        Eq(MonsterRuleMatch.Pick(new List<Rule>(), "x", r => r.Name), -1, "no rules");
    }
}
