// ============================================================================
//  RynthCore.Engine - ImGui/Panels/DamageDetailFace.cs
//  "Monster Detail": everything the Monsters panel knows about one monster,
//  opened by clicking its name there. The Damage panel keeps only what you
//  set and sort by; the numbers behind it live here:
//    header      HP (and where it came from), seconds per kill, hit rate
//    What RynthAi will do  its decision against this monster, value and why,
//                coloured by where each comes from, and the weapons passed over
//                (when the plugin tells)
//    Weak to     all eight elements as damage taken (1.0 = full) + source
//    Accuracy    per weapon: hits, misses, hit %, seconds per kill
//    Damage      per weapon / element / spell tier: avg, crit, non-crit,
//                crit rate, casts per kill, kills
//    Summons     kills and seconds per kill per summon element (and none)
//    Damage taken  per element: hits, average, biggest
//    Evades, resists and hits taken  the monster's Monsters row's (DamageRowStats),
//                when the plugin sends them: the short lines and the full numbers
//    Rule        the Simple view's editor (DamageFace.Hosted.cs): weapon,
//                damage, priority, debuffs, spell shapes, extra vuln, own
//                debuffs, attack power, kite, prefer, match expression
//  "Default" shows only Rule: the settings every monster on Default uses.
//  A rule alone (wcid 0 + a rule name, e.g. "Olthoi") shows only Rule, plus
//  its off hand, pet, rename and delete: it has no row in the Monsters panel
//  to hold them.
//
//  Data: UiSources.MonsterDetail (the selected wcid), MonsterDecision, MonsterRules and Damage
//  (the row's evades and resists, the tier); edits go through DamageCommands on the pump thread. No Avalonia twin; pops out as ImGui.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using ImGuiNET;
using RynthCore.Engine.UI.Data;
using Rule = RynthCore.Engine.UI.Panels.MonstersPanel.Rule;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed class DamageDetailFace : IImGuiPanel
{
    public const string Title = "Monster Detail";

    public static void Register() => ImGuiPanelHost.Register(Title,
        new PanelSpec(new Vector2(560, 620), new Vector2(360, 240)),
        () => new DamageDetailFace());

    private static string _selectedName = "";
    /// <summary>The rule asked for with the monster; null = the one its name leads to.</summary>
    private static MonsterSimpleView.RuleTarget? _askedRule;

    /// <summary>
    /// Shows <paramref name="wcid"/> in the Monster Detail panel, opening it. wcid 0 shows a
    /// rule only: <paramref name="name"/>'s (a name rule, or a monster not met yet), or the
    /// Default settings when the name is empty or "Default". <paramref name="rule"/>: the rule
    /// its Rule section edits, when it was asked for from a list of rules (RuleTarget.PageOf).
    /// </summary>
    public static void Show(uint wcid, string name, MonsterSimpleView.RuleTarget? rule = null)
    {
        bool isDefault = rule is { } asked ? asked.IsDefault : string.IsNullOrWhiteSpace(name) || IsDefaultName(name);
        _selectedName = wcid == 0 && isDefault ? "Default" : name;
        _askedRule = rule;
        MonsterDetailSource.SelectedWcid = wcid;
        MonsterDecisionSource.Selected = wcid != 0 ? new MonsterQuestion(wcid, name) : null;
        _showCount++;
        UiSources.MonsterDetail.RequestRefresh();
        UiSources.MonsterDecision.RequestRefresh();
        ImGuiPanelHost.Open(Title);
    }

    private static uint C(uint argb) => RynthTheme.Argb(argb);
    private static readonly uint Gold = C(0xFFFFD16A),
        BarBg = C(0xFF16222E), Good = C(0xFF33CC66), Bad = C(0xFFE05A5A), DeleteBg = C(0xFF6E1E1E),
        DeleteBorder = C(0xFFFF8A8A);
    private static uint Teal => RynthTheme.Accent;
    private static uint Dim => RynthTheme.MuteAlt;
    private static uint White => RynthTheme.Text;
    private static uint EntryBg => RynthTheme.Button;
    private static uint EntryBorder => RynthTheme.Border;
    private static uint Mid => RynthTheme.Highlight;

    private MonsterDetail? _detail;
    private MonsterDecision? _decision;
    private long _seenVersion = -1, _seenRulesVersion = -1, _seenDecision = -1;
    private MonsterRulesSnapshot? _rules;
    private bool _confirmRemove;
    // "Back to …" or "Delete this rule" clicked: the question, what it will drop and which rule
    // (null = the monster's own, by name), until answered.
    private (string Title, string Text, string Yes, MonsterSimpleView.Removal? Rule)? _backAsk;
    // A rule alone's "Delete rule" question is about this listed rule (null = by name).
    private MonsterSimpleView.Deletion? _deleteAsk;
    // A removal sent, until RynthAi's thread has answered; the page closes once its own rule is gone.
    private MonsterSimpleView.Removal? _sent;
    private bool _closeWhenRemoved;
    private static int _showCount;
    private int _seenShow = -1;

    // The Rule section's editor, and the rename box of a rule alone with the name it holds.
    private readonly DamageFace _ruleEditor = new();
    private string _bufFor = "";
    private readonly byte[] _renameBuf = new byte[128];
    private string? _renaming;   // a rename just sent: "Loading…" until the rule comes back under it

    public void OnShown()
    {
        UiSources.MonsterDetail.Subscribe();
        UiSources.MonsterDecision.Subscribe();
        UiSources.MonsterRules.Subscribe();
        UiSources.Damage.Subscribe();
        UiSources.MonsterDetail.RequestRefresh();
        UiSources.MonsterDecision.RequestRefresh();
        UiSources.MonsterRules.RequestRefresh();
    }

    public void OnHidden()
    {
        UiSources.MonsterDetail.Unsubscribe();
        UiSources.MonsterDecision.Unsubscribe();
        UiSources.MonsterRules.Unsubscribe();
        UiSources.Damage.Unsubscribe();
    }

    public void Draw()
    {
        var snap = UiSources.MonsterDetail.Current;
        if (snap != null && snap.Version != _seenVersion) { _seenVersion = snap.Version; _detail = snap.Value; }
        var decision = UiSources.MonsterDecision.Current;
        if (decision != null && decision.Version != _seenDecision) { _seenDecision = decision.Version; _decision = decision.Value; }
        var rules = UiSources.MonsterRules.Current;
        if (rules != null && rules.Version != _seenRulesVersion) { _seenRulesVersion = rules.Version; _rules = rules.Value; }

        uint wcid = MonsterDetailSource.SelectedWcid;
        bool isDefault = wcid == 0 && IsDefaultName(_selectedName);
        bool nameRule = wcid == 0 && !isDefault;
        if (_seenShow != _showCount)
        {
            // Another monster or rule: no stale question, and the editor turns to it.
            _seenShow = _showCount;
            _confirmRemove = false;
            _backAsk = null;
            _deleteAsk = null;
            _sent = null;
            _renaming = null;
            _bufFor = "";
            MonsterSimpleView.RuleTarget target = _askedRule ?? MonsterSimpleView.RuleTarget.OfMonster(_selectedName);
            _ruleEditor.Host(target, ruleAlone: nameRule || (!target.ByMonster && !target.IsDefault));
        }
        MonsterDetail? d = _detail != null && _detail.Wcid == wcid && wcid != 0 ? _detail : null;

        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 4));

        // ── Header ───────────────────────────────────────────────────────
        string name = d != null && d.Name.Length > 0 ? d.Name : _selectedName;
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.UiBold11));
        SafeImGui.TextColored(Vec(Teal), isDefault ? "DEFAULT" : string.IsNullOrWhiteSpace(name) ? "(any monster)" : name);
        ImGuiNET.ImGui.PopFont();
        if (isDefault)
        {
            ImGuiNET.ImGui.TextColored(Vec(Dim), "The spell settings every monster set to Default uses.");
        }
        else if (nameRule)
        {
            NameRuleHeader(name);
        }
        else if (d == null)
        {
            SafeImGui.TextColored(Vec(Dim), _detail != null && !_detail.Bound ? "Waiting for RynthAi…" : "Loading…");
        }
        else
        {
            ImGuiNET.ImGui.SameLine();
            SafeImGui.TextColored(Vec(Dim), "wcid " + wcid.ToString(CultureInfo.InvariantCulture));
            // Where the server plugin reports tiers: which difficulty tier these numbers are (the Damage panel's chip picks it).
            if (UiSources.Damage.Current?.Value.Tier is { Show: true } tier)
            {
                ImGuiNET.ImGui.SameLine();
                SafeImGui.TextColored(Vec(tier.View == tier.Current ? Teal : Gold),
                    tier.View <= 0 ? "· Tier 0 (unscaled)" : "· Tier " + tier.View.ToString(CultureInfo.InvariantCulture));
                ImGuiNET.ImGui.SetItemTooltip("HP, casts to kill, seconds per kill, hits and damage taken are this difficulty tier's.\n" +
                                              "Damage per cast and weaknesses are the same at every tier. Change it on the Monsters panel.");
            }
            string hp = d.Hp > 0 ? $"HP {d.Hp:N0} ({d.HpSrc})" : "HP unknown";
            string sec = d.SecKill > 0 ? $"{d.SecKill:0.0} s per kill" : "no timed kills yet";
            string hit = d.HitRate >= 0 ? $"{d.HitRate * 100:0}% hits" : "no hits yet";
            SafeImGui.TextColored(Vec(White), $"{hp}   ·   {sec}   ·   {hit}");

            float bw = ImGuiNET.ImGui.CalcTextSize(RemoveLabel).X + 16;
            ImGuiNET.ImGui.SameLine();
            float room = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (room > bw) ImGuiNET.ImGui.SetCursorPosX(ImGuiNET.ImGui.GetCursorPosX() + room - bw);
            Vector2 bp = ImGuiNET.ImGui.GetCursorScreenPos();
            if (FaceKit.Button("##remove", RemoveLabel, bp, new Vector2(bw, ImGuiNET.ImGui.GetFrameHeight()), White, DeleteBg, border: DeleteBorder))
                _confirmRemove = true;
            ImGuiNET.ImGui.SetItemTooltip("Take this monster off the Monsters panel: its learned numbers and your settings for it. It comes back if you meet it again.");
            if (_confirmRemove)
            {
                SafeImGui.TextColored(Vec(Gold), "Remove " + name + " and everything learned about it?");
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("Remove##yes"))
                {
                    DamageCommands.RemoveMonster(wcid);
                    _confirmRemove = false;
                    ImGuiPanelHost.Close(Title);
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("Cancel##no")) _confirmRemove = false;
            }

            DecisionSection(wcid);
            WeakSection(d);
            AccuracySection(d);
            DamageSection(d);
            SummonSection(d);
            TakenSection(d);
            StatsSection(wcid);
        }

        RemovalAnswer();
        RuleSection(isDefault ? "Default" : name, nameRule);

        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopFont();
    }

    private static bool IsDefaultName(string name) => name.Equals("Default", StringComparison.OrdinalIgnoreCase);

    // A rule alone's header: what it matches, and Delete rule (confirmed).
    private void NameRuleHeader(string name)
    {
        MonsterSimpleView.RuleTarget target = _ruleEditor.HostedTarget;
        // A page opened by name works on the rule of that name an edit changes.
        Rule? rule = _rules == null ? null : target.Own(_rules.Parsed.Rules);
        if (rule != null) _renaming = null;
        ImGuiNET.ImGui.PushTextWrapPos(0);
        SafeImGui.TextColored(Vec(Dim), rule == null
            ? (_rules == null || _renaming == name ? "Loading…" : "There is no rule with this name (deleted?).")
            : MonsterInherit.IsPickRule(rule) ? "A rule that only holds what was picked for " + name + " in the Full view: it covers no other monster."
            : string.IsNullOrWhiteSpace(name) ? "A rule without a name: used for any monster while its match expression is true, unless a rule with a name matches it."
            : "A name rule: used for every monster whose name contains \"" + name + "\""
              + (string.IsNullOrWhiteSpace(rule.MatchExpression) ? "" : " and its match expression is true")
              + ", unless a rule with a longer name (or an equally long one higher in the list) matches it too.");
        ImGuiNET.ImGui.PopTextWrapPos();
        if (rule == null) return;

        Vector2 bp = ImGuiNET.ImGui.GetCursorScreenPos();
        float bw = ImGuiNET.ImGui.CalcTextSize(DeleteRuleLabel).X + 16;
        if (FaceKit.Button("##delrule", DeleteRuleLabel, bp, new Vector2(bw, ImGuiNET.ImGui.GetFrameHeight()), White, DeleteBg, border: DeleteBorder))
            _deleteAsk = MonsterSimpleView.AskDelete(_rules!.Parsed.Rules, target, ListedMonsters());
        ImGuiNET.ImGui.SetItemTooltip("Delete this rule (asks first). Monsters it covered go back to Default (or another rule that matches).");
        if (_deleteAsk is not { } ask) return;
        ImGuiNET.ImGui.PushTextWrapPos(0);
        SafeImGui.TextColored(Vec(Gold), ask.Title);
        SafeImGui.TextColored(Vec(White), ask.Text);
        ImGuiNET.ImGui.PopTextWrapPos();
        if (ImGuiNET.ImGui.SmallButton("Delete##yes"))
        {
            // The page closes once the rule has gone; a list that changed meanwhile is said instead.
            Send(ask.Asked, close: true);
            _deleteAsk = null;
        }
        ImGuiNET.ImGui.SameLine();
        if (ImGuiNET.ImGui.SmallButton("Cancel##no")) _deleteAsk = null;
    }

    // What "Back to …" and "Delete this rule" ask before they drop a rule.
    private void BackQuestion(string name)
    {
        if (_backAsk is not { } ask) return;
        ImGuiNET.ImGui.PushTextWrapPos(0);
        SafeImGui.TextColored(Vec(Gold), ask.Title);
        SafeImGui.TextColored(Vec(White), ask.Text);
        ImGuiNET.ImGui.PopTextWrapPos();
        if (ImGuiNET.ImGui.SmallButton(ask.Yes))
        {
            if (ask.Rule is { } listed) Send(listed, close: false);
            else DamageCommands.ResetRule(name);
            _backAsk = null;
        }
        ImGuiNET.ImGui.SameLine();
        if (ImGuiNET.ImGui.SmallButton("Cancel##backno")) _backAsk = null;
    }

    private void Send(MonsterSimpleView.Removal removal, bool close)
    {
        DamageCommands.RemoveListed(removal);
        _sent = removal;
        _closeWhenRemoved = close;
    }

    // What became of a removal sent: nothing to say of one that was done.
    private void RemovalAnswer()
    {
        if (_sent is { Removed: true })
        {
            _sent = null;
            if (_closeWhenRemoved) ImGuiPanelHost.Close(Title);
        }
        else if (_sent is { Refused: true })
        {
            ImGuiNET.ImGui.PushTextWrapPos(0);
            SafeImGui.TextColored(Vec(Gold), MonsterSimpleView.ListChanged);
            ImGuiNET.ImGui.PopTextWrapPos();
            if (ImGuiNET.ImGui.SmallButton("OK##refused")) _sent = null;
        }
    }

    // ── Sections ─────────────────────────────────────────────────────────

    private static bool Section(string title)
    {
        ImGuiNET.ImGui.Dummy(new Vector2(0, 4));
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Header, EntryBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.HeaderHovered, FaceKit.Lighten(EntryBg));
        bool open = ImGuiNET.ImGui.CollapsingHeader(title, ImGuiTreeNodeFlags.DefaultOpen);
        ImGuiNET.ImGui.PopStyleColor(2);
        return open;
    }

    // ── What RynthAi will do ─────────────────────────────────────────────

    private static readonly uint Worked = C(0xFF6FD98B), Inherited = C(0xFFB4C3D2);

    private static uint ColourOf(DecisionTone tone) => tone switch
    {
        DecisionTone.Own => Gold,
        DecisionTone.Named => Teal,
        DecisionTone.Inherited => Inherited,
        DecisionTone.Worked => Worked,
        _ => White,
    };

    // RynthAi's decision against the monster: a line to each thing it decides, the value coloured by
    // where it comes from and RynthAi's reason after it. Nothing when RynthAi does not tell.
    private void DecisionSection(uint wcid)
    {
        if (_decision is not { } d || d.Wcid != wcid || d.State == DecisionState.Unavailable) return;
        if (!Section("What RynthAi will do")) return;
        if (d.State != DecisionState.Answered)
        {
            Unformatted(d.State == DecisionState.Pending ? "Asking RynthAi…" : "RynthAi has nothing to say about this monster.", Dim);
            return;
        }
        ImGuiNET.ImGui.PushTextWrapPos(0);
        Unformatted(d.Basis, Dim);
        if (d.Instead.Length > 0) Unformatted(d.Instead, Teal);

        float labels = ImGuiNET.ImGui.CalcTextSize("Off hand   ").X;
        float left = ImGuiNET.ImGui.GetCursorPosX();
        foreach (DecisionLine line in d.Lines)
        {
            Unformatted(line.Label, Dim);
            ImGuiNET.ImGui.SameLine(left + labels);
            Unformatted(line.Value, ColourOf(line.Tone));
            if (line.Why.Length == 0) continue;
            // The reason follows the value when it fits there, else it goes under it.
            ImGuiNET.ImGui.SameLine(0, 12);
            if (ImGuiNET.ImGui.CalcTextSize(line.Why).X > ImGuiNET.ImGui.GetContentRegionAvail().X)
            {
                ImGuiNET.ImGui.NewLine();
                ImGuiNET.ImGui.SetCursorPosX(left + labels);
            }
            Unformatted(line.Why, Dim);
        }
        if (d.Skipped.Length > 0 && ImGuiNET.ImGui.TreeNodeEx(d.SkippedTitle, ImGuiTreeNodeFlags.None))
        {
            foreach (string passed in d.Skipped) Unformatted(passed, Dim);
            ImGuiNET.ImGui.TreePop();
        }
        ImGuiNET.ImGui.PopTextWrapPos();
        ImGuiNET.ImGui.Dummy(new Vector2(0, 2));
        Key("set for this monster", Gold, first: true);
        Key("name rule", Teal);
        Key("worked out from the monster", Worked);
        Key("Default, setting or automatic", Inherited);
    }

    /// <summary>Text drawn as it is (no format string), in a colour.</summary>
    private static void Unformatted(string text, uint colour)
    {
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, colour);
        ImGuiNET.ImGui.TextUnformatted(text);
        ImGuiNET.ImGui.PopStyleColor();
    }

    // One entry of the colour key: a square and its words, on the line when there is room.
    private static void Key(string words, uint colour, bool first = false)
    {
        const float Square = 8;
        float w = Square + 5 + ImGuiNET.ImGui.CalcTextSize(words).X;
        if (!first)
        {
            ImGuiNET.ImGui.SameLine(0, 14);
            if (w > ImGuiNET.ImGui.GetContentRegionAvail().X) ImGuiNET.ImGui.NewLine();
        }
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        float h = ImGuiNET.ImGui.GetTextLineHeight();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        dl.AddRectFilled(p + new Vector2(0, (h - Square) * 0.5f), p + new Vector2(Square, (h + Square) * 0.5f), colour, 2);
        dl.AddText(p + new Vector2(Square + 5, 0), Dim, words);
        ImGuiNET.ImGui.Dummy(new Vector2(w, h));
    }

    private static void WeakSection(MonsterDetail d)
    {
        if (!Section("Weak to")) return;
        if (d.Weak.Count == 0)
        {
            ImGuiNET.ImGui.TextColored(Vec(Dim), "Nothing known yet: not in the server data, no creature type, nothing learned.");
            return;
        }
        ImGuiNET.ImGui.PushTextWrapPos(0);
        Unformatted(d.WeakLine, Dim);
        ImGuiNET.ImGui.PopTextWrapPos();
        float labelW = ImGuiNET.ImGui.CalcTextSize("Lightning  ").X;
        float barW = Math.Max(80, ImGuiNET.ImGui.GetContentRegionAvail().X - labelW - ImGuiNET.ImGui.CalcTextSize(" 0.00x").X - 8);
        double top = 1.0;
        foreach (var (_, m) in d.Weak) if (m > top) top = m;
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float h = ImGuiNET.ImGui.GetTextLineHeight();
        foreach (var (e, m) in d.Weak)
        {
            Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
            dl.AddText(p, White, e);
            Vector2 b0 = p + new Vector2(labelW, 2), b1 = b0 + new Vector2(barW, h - 4);
            dl.AddRectFilled(b0, b1, BarBg, 2);
            if (m >= 0)
            {
                float f = (float)Math.Clamp(m / top, 0, 1);
                uint col = m >= 1.0 ? Good : m >= 0.6 ? Mid : Bad;
                dl.AddRectFilled(b0, b0 + new Vector2(barW * f, h - 4), col, 2);
                dl.AddText(new Vector2(b1.X + 6, p.Y), White, m.ToString("0.00", CultureInfo.InvariantCulture) + "x");
            }
            else
                dl.AddText(new Vector2(b1.X + 6, p.Y), Dim, "learned");
            ImGuiNET.ImGui.Dummy(new Vector2(labelW + barW + 60, h));
        }
    }

    private static void AccuracySection(MonsterDetail d)
    {
        if (!Section("Accuracy and speed")) return;
        if (d.Weapons.Count == 0) { ImGuiNET.ImGui.TextColored(Vec(Dim), "No attacks recorded yet."); return; }
        if (!BeginTable("##acc", "Weapon", "Hit %", "Hits", "Misses", "Sec/Kill", "Timed kills")) return;
        foreach (var (w, hits, misses, sec, secN) in d.Weapons)
        {
            ImGuiNET.ImGui.TableNextRow();
            Cell(w);
            Cell(hits + misses > 0 ? $"{100.0 * hits / (hits + misses):0}%" : "—");
            Cell(hits.ToString(CultureInfo.InvariantCulture));
            Cell(misses.ToString(CultureInfo.InvariantCulture));
            Cell(sec > 0 ? sec.ToString("0.0", CultureInfo.InvariantCulture) : "—");
            Cell(secN.ToString(CultureInfo.InvariantCulture));
        }
        ImGuiNET.ImGui.EndTable();
    }

    private static void DamageSection(MonsterDetail d)
    {
        if (!Section("Damage")) return;
        if (d.Casts.Count == 0) { ImGuiNET.ImGui.TextColored(Vec(Dim), "No damage recorded yet."); return; }
        if (!BeginTable("##dmg", "Weapon", "Element", "Tier", "Avg", "Crit", "Non-crit", "Crit %", "Casts/Kill", "Kills")) return;
        foreach (DetailCast c in d.Casts)
        {
            ImGuiNET.ImGui.TableNextRow();
            Cell(c.Weapon);
            Cell(c.Elem);
            Cell(DamageSource.FormatTier(c.Tier));
            Cell(c.Hits > 0 ? c.Avg.ToString("0", CultureInfo.InvariantCulture) : "—");
            Cell(c.CritN > 0 ? c.Crit.ToString("0", CultureInfo.InvariantCulture) : "—");
            Cell(c.NonCritN > 0 ? c.NonCrit.ToString("0", CultureInfo.InvariantCulture) : "—");
            Cell(c.CritN + c.NonCritN > 0 ? $"{100.0 * c.CritN / (c.CritN + c.NonCritN):0}%" : "—");
            Cell(CastsPerKill.Text(c.Casts, c.Kills));
            Cell(c.Kills.ToString(CultureInfo.InvariantCulture));
        }
        ImGuiNET.ImGui.EndTable();
    }

    // The evades, resists and hits taken the plugin sends with a monster's row (DamageRowStats).
    // Their strings are built when the rows or the monster shown change.
    private (long Rows, uint Wcid) _statsFor = (-2, 0);
    private string _statsLines = "", _statsFull = "";

    private void StatsSection(uint wcid)
    {
        var rows = UiSources.Damage.Current;
        var now = (rows?.Version ?? -1, wcid);
        if (now != _statsFor)
        {
            _statsFor = now;
            ReadStats(rows?.Value, wcid);
        }
        if (_statsLines.Length == 0 && _statsFull.Length == 0) return;   // the plugin sends none
        if (!Section("Evades, resists and hits taken")) return;
        ImGuiNET.ImGui.PushTextWrapPos(0);
        if (_statsLines.Length > 0) SafeImGui.TextColored(Vec(White), _statsLines);
        if (_statsFull.Length > 0) SafeImGui.TextColored(Vec(Dim), _statsFull);
        ImGuiNET.ImGui.PopTextWrapPos();
    }

    private void ReadStats(DamageView? view, uint wcid)
    {
        DamageRow? row = view?.Rows.Find(r => !r.IsDefault && (r.Wcid == wcid || Array.IndexOf(r.Wcids, wcid) >= 0));
        _statsLines = row?.Stats?.Line().Replace("  ·  ", "\n") ?? "";
        _statsFull = row?.Stats?.Tip() ?? "";
    }

    private static void SummonSection(MonsterDetail d)
    {
        if (!Section("Summons")) return;
        if (d.Summons.Count == 0)
        {
            ImGuiNET.ImGui.TextColored(Vec(Dim), "No timed kills yet. (The game doesn't report a summon's own damage, so this compares kill times.)");
            return;
        }
        if (!BeginTable("##pets", "Summon", "Kills", "Sec/Kill")) return;
        foreach (var (e, kills, sec) in d.Summons)
        {
            ImGuiNET.ImGui.TableNextRow();
            Cell(e);
            Cell(kills.ToString(CultureInfo.InvariantCulture));
            Cell(sec > 0 ? sec.ToString("0.0", CultureInfo.InvariantCulture) : "—");
        }
        ImGuiNET.ImGui.EndTable();
    }

    private static void TakenSection(MonsterDetail d)
    {
        if (!Section("Damage taken")) return;
        if (d.Taken.Count == 0) { ImGuiNET.ImGui.TextColored(Vec(Dim), "It hasn't hit you yet."); return; }
        if (!BeginTable("##taken", "Element", "Hits", "Average", "Biggest")) return;
        foreach (var (e, hits, avg, max) in d.Taken)
        {
            ImGuiNET.ImGui.TableNextRow();
            Cell(e);
            Cell(hits.ToString(CultureInfo.InvariantCulture));
            Cell(avg.ToString("0", CultureInfo.InvariantCulture));
            Cell(max.ToString("0", CultureInfo.InvariantCulture));
        }
        ImGuiNET.ImGui.EndTable();
    }

    // The rule a monster (or Default, or a rule alone) uses, in the Simple view's editor. A monster
    // without its own shows the rule covering it and gets its own on the first change: a copy, or
    // where the rules inherit, one that follows it.
    private void RuleSection(string name, bool nameRule)
    {
        if (!Section("Rule")) return;
        if (_rules == null || _rules.Parsed.Rules.Count == 0)
        {
            ImGuiNET.ImGui.TextColored(Vec(Dim), "Monster rules not loaded yet.");
            return;
        }
        List<Rule> rules = _rules.Parsed.Rules;
        if (_ruleEditor.HostedRuleGone(rules))
        {
            if (nameRule) return;   // the header says so
            _ruleEditor.Host(MonsterSimpleView.RuleTarget.OfMonster(name), ruleAlone: false);
        }
        MonsterSimpleView.RuleTarget target = _ruleEditor.HostedTarget;
        if (nameRule && target.ByMonster && _rules.FindRule(name) == null) return;   // deleted: editing would make it again
        if (!nameRule)
        {
            if (target.ByMonster || target.IsDefault) FollowedRule(rules, name, target.IsDefault);
            else OtherRule(rules, name, target.Key);
        }
        _ruleEditor.HostedEditor();
        if (nameRule) RenameBox(name, target);
    }

    /// <summary>The words over a page's editor, built when the rules or the page change. Back: the
    /// way back from a rule of the monster's own, null without one.</summary>
    private sealed record Followed(List<Rule> For, string Name, string Says, bool Own, string Instead, string? Back);

    private Followed? _followed;

    private static Followed Follows(List<Rule> rules, string name, bool isDefault)
    {
        MonsterRuleLogic.AppliedRule applied = MonsterRuleLogic.Edits(rules, name);
        bool custom = applied.Origin == MonsterRuleLogic.RuleOrigin.Own;
        bool conditional = !string.IsNullOrWhiteSpace(applied.Rule.MatchExpression);
        bool inherits = MonsterInherit.Inherits(rules);
        string says = isDefault ? "Applies to every monster set to Default."
            : custom ? (inherits ? "This monster's own rule: what it doesn't set, it inherits." : "Custom settings for this monster.")
                + (conditional ? (inherits ? " It applies" : " They apply") + " only while the match expression is true." : "")
            : applied.Origin == MonsterRuleLogic.RuleOrigin.NameRule
                ? "From rule \"" + applied.Rule.Name + (inherits ? "\" (a change here is set on this monster's own rule; the rest stays inherited)."
                    : "\" (a change here gives this monster its own settings, a copy of that rule's).")
                : inherits ? "Following Default (a change here is set on this monster's own rule; the rest stays inherited)."
                    : "Following Default (a change here gives it its own settings).";
        string? back = custom && !isDefault ? "Back to " + MonsterRuleLogic.BackTo(MonsterRuleLogic.WithoutOwn(rules, name)) + "###back" : null;
        return new(rules, name, says, custom || isDefault, applied.Instead, back);
    }

    // Which rule a monster's page (or Default's) edits, and the way back from a rule of its own.
    private void FollowedRule(List<Rule> rules, string name, bool isDefault)
    {
        if (_followed == null || !ReferenceEquals(_followed.For, rules) || _followed.Name != name) _followed = Follows(rules, name, isDefault);
        Followed shown = _followed;
        ImGuiNET.ImGui.PushTextWrapPos(0);
        SafeImGui.TextColored(Vec(shown.Own ? Gold : Dim), shown.Says);   // Dim follows the theme
        if (shown.Instead.Length > 0) SafeImGui.TextColored(Vec(Dim), shown.Instead);
        ImGuiNET.ImGui.PopTextWrapPos();
        if (shown.Back == null)
        {
            _backAsk = null;
            return;
        }
        if (ImGuiNET.ImGui.SmallButton(shown.Back))
            _backAsk = ("Reset " + name + "?", DamageCommands.RuleDropText(rules, name, UiSources.Damage.Current?.Value), "Reset##backyes", null);
        BackQuestion(name);
    }

    // A rule asked for from the list that is not the one its name leads to: a later one of the name.
    private void OtherRule(List<Rule> rules, string name, MonsterSimpleView.RuleKey key)
    {
        ImGuiNET.ImGui.PushTextWrapPos(0);
        SafeImGui.TextColored(Vec(Gold), "One more rule of this name, not the first: what is changed here is changed in it alone.");
        ImGuiNET.ImGui.PopTextWrapPos();
        if (ImGuiNET.ImGui.SmallButton("Delete this rule###delthis") && MonsterSimpleView.Find(rules, key) is { } rule)
            AskDeleteThis(rules, rule, key);
        BackQuestion(name);
    }

    private void AskDeleteThis(List<Rule> rules, Rule rule, MonsterSimpleView.RuleKey key)
    {
        if (MonsterSimpleView.Removal.Of(rules, key) is { } removal)
            _backAsk = ("Remove rule " + MonsterSimpleView.ShownName(rule) + "?", MonsterSimpleView.RemoveText(rules, rule, ListedMonsters()),
                "Remove##backyes", removal);
    }

    /// <summary>The monsters listed, for a question to name the ones a rule is used for.</summary>
    private static List<string> ListedMonsters()
    {
        var monsters = new List<string>();
        if (UiSources.Damage.Current?.Value is { } view)
            foreach (DamageRow r in view.Rows)
                if (!r.IsDefault) monsters.Add(r.Name);
        return monsters;
    }

    // The name a rule alone looks for.
    private void RenameBox(string name, MonsterSimpleView.RuleTarget target)
    {
        if (_bufFor != name)
        {
            _bufFor = name;
            WriteUtf8(_renameBuf, name);
        }
        ImGuiNET.ImGui.Dummy(new Vector2(0, 2));
        ImGuiNET.ImGui.Indent(DamageFace.EditorPadX);   // in line with the editor's fields
        ImGuiNET.ImGui.AlignTextToFramePadding();
        ImGuiNET.ImGui.TextColored(Vec(Dim), "Name");
        ImGuiNET.ImGui.SameLine();
        ImGuiNET.ImGui.SetNextItemWidth(Math.Min(260, ImGuiNET.ImGui.GetContentRegionAvail().X));
        bool renamed = ImGuiNET.ImGui.InputText("##rename", _renameBuf, (uint)_renameBuf.Length, ImGuiInputTextFlags.EnterReturnsTrue);
        if (renamed || ImGuiNET.ImGui.IsItemDeactivatedAfterEdit()) Rename(name, target, Utf8(_renameBuf).Trim());
        ImGuiNET.ImGui.SetItemTooltip("The part of a monster's name this rule looks for. Enter to rename.");
        ImGuiNET.ImGui.Unindent(DamageFace.EditorPadX);
    }

    private void Rename(string name, MonsterSimpleView.RuleTarget target, string to)
    {
        bool free = _rules != null && (_rules.FindRule(to) == null || to.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (to.Length == 0 || to == name || IsDefaultName(to) || !free)
        {
            WriteUtf8(_renameBuf, name);
            return;
        }
        MonsterSimpleView.RuleTarget after = target.ByMonster ? MonsterSimpleView.RuleTarget.OfMonster(to)
            : MonsterSimpleView.RuleTarget.Listed(MonsterSimpleView.Renamed(_rules!.Parsed.Rules, target.Key, to));
        DamageCommands.Edit(target, r => r.Name = to);
        _ruleEditor.Host(after, ruleAlone: true, pending: true);
        _selectedName = to;
        _bufFor = to;
        _renaming = to;
    }

    private const string RemoveLabel = PhosphorIcons.Trash + " Remove monster";
    private const string DeleteRuleLabel = PhosphorIcons.Trash + " Delete rule";

    // ── Helpers ──────────────────────────────────────────────────────────

    private static bool BeginTable(string id, params string[] headers)
    {
        if (!ImGuiNET.ImGui.BeginTable(id, headers.Length,
                ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.PadOuterX))
            return false;
        foreach (string h in headers) ImGuiNET.ImGui.TableSetupColumn(h);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Teal);
        ImGuiNET.ImGui.TableHeadersRow();
        ImGuiNET.ImGui.PopStyleColor();
        return true;
    }

    private static void Cell(string text)
    {
        ImGuiNET.ImGui.TableNextColumn();
        SafeImGui.TextColored(Vec(White), text);
    }

    private static Vector4 Vec(uint abgr) => ImGuiNET.ImGui.ColorConvertU32ToFloat4(abgr);

    private static string Utf8(byte[] buffer)
    {
        int len = Array.IndexOf(buffer, (byte)0);
        return Encoding.UTF8.GetString(buffer, 0, len < 0 ? buffer.Length : len);
    }

    /// <summary>Writes <paramref name="text"/> NUL-terminated, cut at a character boundary if it doesn't fit.</summary>
    private static void WriteUtf8(byte[] buffer, string text)
    {
        byte[] all = Encoding.UTF8.GetBytes(text);
        int n = Math.Min(all.Length, buffer.Length - 1);
        while (n > 0 && n < all.Length && (all[n] & 0xC0) == 0x80) n--;   // don't split a sequence
        Array.Copy(all, buffer, n);
        buffer[n] = 0;
    }
}
