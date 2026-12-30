// ============================================================================
//  RynthCore.Engine - ImGui/Panels/Classic/ClassicMetaTab.cs
//  The Classic look's Meta tab (2026-12-11 rebuild). The layout is the old
//  VTank-style one, as OpenAC MossTank lays it out: one wide list of the
//  meta's rules, a row each, with delete, move up and move down at its left
//  and State, Condition and Action columns; under it the current state picker
//  and the buttons. Only the layout was taken (MossTank's panel markup is GPL:
//  nothing of it was copied); every control is RynthAi's own feature, drawn in
//  the Classic look's Rynth colours:
//
//    x          delete_rule (click twice, like the Meta panel's delete)
//    up / down  move_rule: one place in the whole list, across states
//               (MossTank's way, 2026-12-11; dim at the list's ends)
//    light      set_rule_enabled (the rule on or off)
//    the row    opens the Edit Meta Rule window on it: the Meta panel's
//               rule editor in a window of its own (MetaFace.RuleWindow.cs;
//               2026-12-12, in place of the Classic Meta Rule window)
//    Current State   set_state
//    New Rule   the Edit Meta Rule window on a new rule in the current
//               state, added once it is filled in (the Meta panel's way)
//    Save As    save_file to MetaFiles\<name>.af (the Meta panel's Save As)
//
//  Rules are listed in the meta's own order (MossTank's way, 12-11: they were
//  grouped by state), the current state's names in gold, off rules dimmed. Meta on/off is
//  on the Options tab and the meta file on the Profiles tab, as in that layout.
//  Data: UiSources.Meta; changes: ClassicMetaEdits. AC's render thread only.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.ImGuiBackend.Panels.Classic.ClassicKit;

namespace RynthCore.Engine.ImGuiBackend.Panels.Classic;

internal sealed class ClassicMetaTab : IClassicTab
{
    public string Name => "Meta";

    private const float RowH = 17, HeadH = 16, BottomH = 24, CellW = 18, StateW = 110;
    private const long ConfirmMs = 3000;

    private MetaPayload? _builtFor;
    private readonly List<int> _order = new();          // rule indexes, in list order
    private readonly List<string> _condText = new(), _actText = new();
    private string[] _states = Array.Empty<string>();
    private int _first;
    private float _grab;
    private int _confirmDelete = -1;          // the rule whose x was clicked once (and what it was, in case rules moved)
    private MetaRuleDto? _confirmRule;
    private long _confirmUntil;

    private bool _saveAs;
    private bool _saveAsFocus;
    private readonly byte[] _saveName = new byte[128];

    public void Shown()
    {
        UiSources.Meta.Subscribe();
        UiSources.Meta.RequestRefresh();
        ClassicMetaEdits.NewSession();
    }

    public void Hidden()
    {
        UiSources.Meta.Unsubscribe();
        _saveAs = false;
        _confirmDelete = -1;
    }

    public float Draw(ClassicContext ctx, Vector2 o, float w)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        MetaPayload? d = UiSources.Meta.Current?.Value;
        if (d != null && !ReferenceEquals(d, _builtFor)) Build(d);
        if (d == null) _order.Clear();
        float y = o.Y;
        string current = d?.CurrentState ?? ctx.Raw.CurrentState;

        // Columns: x, up, down, on/off, State, Condition, Action (Condition and Action share what's left).
        float listW = w - Px(16), cell = Px(CellW);
        float stateX = o.X + 4 * cell + Px(4), stateW = Px(StateW);
        float condX = stateX + stateW, condW = (o.X + listW - condX) * 0.5f, actX = condX + condW;

        // Column names.
        TextMid(dl, stateX, y, Px(HeadH), "State", Dim, 10);
        TextMid(dl, condX, y, Px(HeadH), "Condition", Dim, 10);
        TextMid(dl, actX, y, Px(HeadH), "Action", Dim, 10);
        TextRight(dl, o.X + w, y, Px(HeadH), d == null ? "" : d.Rules.Count + (d.Rules.Count == 1 ? " rule" : " rules"), Faint, 10);
        y += Px(HeadH);

        // The list.
        float rh = Px(RowH);
        int visible = ListRows(y, Px(BottomH) + Px(4), rh);
        float listH = rh * visible;
        var listMin = new Vector2(o.X, y);
        dl.AddRectFilled(listMin, listMin + new Vector2(listW, listH), ListBg);
        _first = Wheel(listMin, listMin + new Vector2(w, listH), _first, _order.Count, visible);
        _first = Math.Clamp(_first, 0, Math.Max(0, _order.Count - visible));
        long now = Environment.TickCount64;
        if (_confirmDelete >= 0 && now > _confirmUntil) _confirmDelete = -1;
        int editing = MetaFace.WindowRuleIndex;

        for (int r = 0; r < visible && _first + r < _order.Count; r++)
        {
            int i = _order[_first + r];
            int li = _first + r;
            MetaRuleDto rule = d!.Rules[i];
            var p = new Vector2(o.X, y + r * rh);
            if (i == editing) RowSelected(dl, p, p + new Vector2(listW, rh));
            else if ((li & 1) == 1) dl.AddRectFilled(p, p + new Vector2(listW, rh), Bg(WithAlpha(AltRow, 0x60)));
            ImGuiNET.ImGui.PushID(i);

            // Delete: the first click arms it (the x turns red), the second deletes.
            bool armed = _confirmDelete == i && _confirmRule != null && MetaRuleEdit.SameContent(rule, _confirmRule);
            if (Cell("##del", armed ? PhosphorIcons.Trash : PhosphorIcons.X, p, cell, rh, armed ? Red : Dim, true))
            {
                if (armed)
                {
                    _confirmDelete = -1;
                    if (editing == i) MetaFace.CloseWindowUnsaved();
                    ClassicMetaEdits.Send(d, new MetaCmd { Op = "delete_rule", Index = i }, "Deleted a rule from " + rule.State + ".");
                }
                else
                {
                    _confirmDelete = i;
                    _confirmRule = rule.Clone();
                    _confirmUntil = now + ConfirmMs;
                }
            }
            SafeImGui.SetItemTooltip(armed ? "Click again to delete this rule" : "Delete this rule");

            bool idle = !ClassicMetaEdits.Busy(d);   // the last move is in before the next
            bool up = idle && i > 0, down = idle && i < d.Rules.Count - 1;
            if (Cell("##up", PhosphorIcons.ArrowUp, p + new Vector2(cell, 0), cell, rh, Dim, up))
                MoveRule(d, i, -1);
            SafeImGui.SetItemTooltip(i == 0 ? "First rule" : MoveTip(d, i, -1));
            if (Cell("##down", PhosphorIcons.ArrowDown, p + new Vector2(2 * cell, 0), cell, rh, Dim, down))
                MoveRule(d, i, +1);
            SafeImGui.SetItemTooltip(i == d.Rules.Count - 1 ? "Last rule" : MoveTip(d, i, +1));

            // On / off.
            var gp = p + new Vector2(3 * cell, 0);
            ImGuiNET.ImGui.SetCursorScreenPos(gp);
            if (ImGuiNET.ImGui.InvisibleButton("##on", new Vector2(cell, rh)))
                ClassicMetaEdits.Send(d, new MetaCmd { Op = "set_rule_enabled", Index = i, Value = rule.Enabled ? "false" : "true" },
                    (rule.Enabled ? "Turned off" : "Turned on") + " a " + rule.State + " rule.");
            SafeImGui.SetItemTooltip(rule.Enabled ? "On: the rule runs. Click to turn it off." : "Off: the rule never fires. Click to turn it on.");
            GemPicture(dl, gp + new Vector2((cell - Px(13)) * 0.5f, (rh - Px(13)) * 0.5f), rule.Enabled);

            // State, Condition, Action: the row opens the Edit Meta Rule window.
            bool on = rule.Enabled, isCur = rule.State.Equals(current, StringComparison.OrdinalIgnoreCase);
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(stateX, p.Y));
            if (ImGuiNET.ImGui.InvisibleButton("##row", new Vector2(o.X + listW - stateX, rh)))
                MetaFace.EditInWindow(i, rule);
            bool hot = ImGuiNET.ImGui.IsItemHovered();
            if (hot && i != editing) dl.AddRectFilled(new Vector2(stateX, p.Y), p + new Vector2(listW, rh), Hover);
            SafeImGui.SetItemTooltip((rule.Name.Length > 0 ? rule.Name + "\n" : "") + "State: " + rule.State
                + "\nWhen: " + MetaVocabulary.CondText(rule) + "\nDo: " + RowActionTip(rule)
                + (on ? "" : "\n(off)") + "\nClick to edit.");
            TextClip(dl, stateX + Px(3), p.Y, rh, condX - Px(4), rule.State, !on ? Faint : isCur ? Gold : GoldDim, 10, bold: isCur);
            TextClip(dl, condX, p.Y, rh, actX - Px(6), _condText[li], on ? White : Faint, 10);
            TextClip(dl, actX, p.Y, rh, o.X + listW - Px(4), _actText[li], on ? Amber : Faint, 10);
            ImGuiNET.ImGui.PopID();
        }
        if (_order.Count == 0)
            TextMid(dl, o.X + Px(6), y, rh, d == null ? "Waiting for RynthAi…"
                : string.IsNullOrEmpty(d.CurrentMetaPath) && d.Rules.Count == 0 ? "No meta loaded. Pick one on the Profiles tab, or add a rule with New Rule."
                : "No rules yet. Add one with New Rule.", Dim, 10);
        _first = Scrollbar("##cme_sb", new Vector2(o.X + listW, y), listH, _order.Count, visible, _first, ref _grab);
        y += listH + Px(4);

        BottomRow(ctx, d, current, o.X, y, w);
        y += Px(BottomH);
        return y - o.Y;
    }

    // Current State: [state v]   status   [New Rule] [Save As]   (Save As: [name] [Save] [Cancel])
    private void BottomRow(ClassicContext ctx, MetaPayload? d, string current, float x, float y, float w)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float h = Px(BottomH), bh = Px(19), by = y + (h - bh) * 0.5f;
        float labelW = Measure("Current State:", 11).X + Px(6);
        TextMid(dl, x + Px(2), y, h, "Current State:", Text);
        var ddPos = new Vector2(x + labelW, by);
        float ddW = Px(130);
        if (Dropdown("##cme_state", current.Length > 0 ? current : "Default", ddPos, ddW, ctx.Popup.IsOpen) && d != null)
        {
            string[] states = _states;
            ctx.Popup.Open(ddPos + new Vector2(0, bh), ddW, states, Array.IndexOf(states, current),
                i => MetaCommands.Simple("set_state", value: states[i]));
        }
        SafeImGui.SetItemTooltip("The state the meta is in: pick one to switch to it now");

        float right = x + w;
        if (_saveAs)
        {
            float saveW = Px(52), cancelW = Px(60);
            float cancelX = right - cancelW, saveX = cancelX - Px(4) - saveW;
            float boxX = ddPos.X + ddW + Px(12), boxW = Math.Max(Px(60), saveX - Px(6) - boxX);
            TextMid(dl, boxX, y, h, "Save as", Dim, 10);
            float tx = boxX + Measure("Save as", 10).X + Px(6);
            if (_saveAsFocus) { ImGuiNET.ImGui.SetKeyboardFocusHere(); _saveAsFocus = false; }
            bool done = TextField("##cme_saveas", _saveName, new Vector2(tx, by), Math.Max(Px(40), saveX - Px(6) - tx), bh, "file name (.af)", out _);
            bool enter = done && (ImGuiNET.ImGui.IsKeyDown(ImGuiNET.ImGuiKey.Enter) || ImGuiNET.ImGui.IsKeyDown(ImGuiNET.ImGuiKey.KeypadEnter));
            if ((Button("##cme_save_go", "Save", new Vector2(saveX, by), saveW, ButtonColor.Blue, d != null, 19) || enter) && d != null)
                SaveAs(d);
            if (Button("##cme_save_x", "Cancel", new Vector2(cancelX, by), cancelW, ButtonColor.Red, true, 19))
                _saveAs = false;
            return;
        }

        float saveAsW = Px(62), newW = Px(72);
        float saveAsX = right - saveAsW, newX = saveAsX - Px(4) - newW;
        if (Button("##cme_new", "New Rule", new Vector2(newX, by), newW, ButtonColor.Blue, d != null, 19) && d != null)
            MetaFace.NewInWindow(current);
        SafeImGui.SetItemTooltip("Write a new rule in the current state, in the Edit Meta Rule window\n(it is added to the meta once its condition and action are filled in)");
        if (Button("##cme_saveas", "Save As", new Vector2(saveAsX, by), saveAsW, ButtonColor.Blue, d != null, 19) && d != null)
        {
            _saveAs = true;
            _saveAsFocus = true;
            Array.Clear(_saveName);
            string cur = string.IsNullOrEmpty(d.CurrentMetaPath) ? "" : System.IO.Path.GetFileNameWithoutExtension(d.CurrentMetaPath);
            Encoding.UTF8.GetBytes(cur, 0, Math.Min(cur.Length, _saveName.Length - 1), _saveName, 0);
        }
        SafeImGui.SetItemTooltip(d != null && string.IsNullOrEmpty(d.CurrentMetaPath)
            ? "Name a file for this meta; after that every change saves on its own."
            : "Save this meta under a new name, as an .af file in RynthAi's MetaFiles folder");

        // The status line between the state picker and the buttons.
        (string text, uint color, string tip) = ClassicMetaEdits.Status(d);
        float sx = ddPos.X + ddW + Px(10), sr = newX - Px(8);
        if (text.Length > 0 && sr > sx + Px(20))
        {
            TextClip(dl, sx, y, h, sr, text, color, 10);
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(sx, y));
            ImGuiNET.ImGui.InvisibleButton("##cme_status", new Vector2(sr - sx, h));
            SafeImGui.SetItemTooltip(text + (tip.Length > 0 && tip != text ? "\n" + tip : ""));
        }
    }

    private void SaveAs(MetaPayload d)
    {
        int len = Array.IndexOf(_saveName, (byte)0);
        string name = Encoding.UTF8.GetString(_saveName, 0, len < 0 ? _saveName.Length : len).Trim();
        if (name.EndsWith(".af", StringComparison.OrdinalIgnoreCase)) name = name[..^3].Trim();
        if (name.Length == 0) { ClassicMetaEdits.Note("Type a file name first."); return; }
        if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) { ClassicMetaEdits.Note("A file name can't contain \\ / : * ? \" < > |"); return; }
        string target = System.IO.Path.Combine(MetaVocabulary.MetaFolder, name + ".af");
        // Saving over another meta keeps that one's old copy as <file>.bak (the Meta panel's Save As does the same).
        MetaCommands.Backup(target, MetaBackupPlan.BackupOf(target));
        ClassicMetaEdits.Send(d, new MetaCmd { Op = "save_file", Path = target }, "Saved as " + name + ".af.");
        _saveAs = false;
    }

    /// <summary>A small icon button in a list cell; false (and dimmer) when not enabled.</summary>
    private static bool Cell(string id, string glyph, Vector2 pos, float w, float h, uint color, bool enabled)
    {
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(w, h)) && enabled;
        bool hot = enabled && ImGuiNET.ImGui.IsItemHovered();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        if (hot) dl.AddRectFilled(pos, pos + new Vector2(w, h), Hover, Px(2));
        Icon(dl, glyph, pos, new Vector2(w, h), !enabled ? WithAlpha(Faint, 0x60) : hot ? Accent : color, 10);
        return clicked;
    }

    private static string RowActionTip(MetaRuleDto rule)
    {
        if (!MetaVocabulary.IsAllAction(rule.Action) || rule.ActionChildren.Count == 0) return MetaVocabulary.ActText(rule);
        var sb = new StringBuilder("All:");
        foreach (MetaRuleDto a in rule.ActionChildren) sb.Append("\n  ").Append(MetaVocabulary.ActText(a));
        return sb.ToString();
    }

    /// <summary>A second click without moving the mouse moves the same rule on (<see cref="MetaMoveAgain"/>).</summary>
    private readonly MetaMoveAgain _moveAgain = new();

    private void MoveRule(MetaPayload d, int row, int direction)
    {
        Vector2 mouse = ImGuiNET.ImGui.GetMousePos();
        int i = _moveAgain.Target(d.Rules, row, mouse), to = i + direction;
        if (to < 0 || to >= d.Rules.Count) return;
        ClassicMetaEdits.Send(d, new MetaCmd { Op = "move_rule", Index = i, Value = direction < 0 ? "up" : "down" },
            "Moved a " + d.Rules[i].State + " rule " + (direction < 0 ? "up." : "down."));
        _moveAgain.Moved(d.Rules[i], to, mouse);
    }

    private static string MoveTip(MetaPayload d, int i, int direction)
    {
        string way = direction < 0 ? "Move up one place" : "Move down one place";
        return MetaVocabulary.SwapPartner(d.Rules, i, direction) >= 0
            ? way + " (rules run top to bottom within their state)"
            : way + ". It is already the " + (direction < 0 ? "first" : "last") + " rule of state " + d.Rules[i].State + ", so this changes only the list,\n"
              + "not what runs. To put it in another state, click the rule and pick that state.";
    }

    private void Build(MetaPayload d)
    {
        _builtFor = d;
        _order.Clear();
        _condText.Clear();
        _actText.Clear();
        for (int i = 0; i < d.Rules.Count; i++)
        {
            _order.Add(i);
            _condText.Add(MetaVocabulary.RowConditionText(d.Rules[i]));
            _actText.Add(MetaVocabulary.RowActionText(d.Rules[i]));
        }
        _states = MetaVocabulary.StatePicks(d);
        if (_confirmDelete >= d.Rules.Count) _confirmDelete = -1;   // the armed rule is checked by content too
    }
}
