// ============================================================================
//  RynthCore.Engine - ImGui/Panels/Classic/ClassicConsumablesTab.cs
//  The Classic look's Consumables tab (2026-12-11 rebuild). The layout is the
//  old VTank-style one, as OpenAC MossTank lays it out: the consumables list
//  at the left with Add / Remove under it, two framed boxes of switches beside it.
//  Only the layout was taken (MossTank's markup is GPL: nothing of it was
//  copied); every control is RynthAi's own, in the Rynth colours:
//
//    left    RynthAi's consumables list (UiSources.Items, the Items panel's
//            source): name and kind (a drop-down); a click selects a row.
//            Add (the item selected in game), Clean (drop the missing ones),
//            Remove (the selected row).
//    right   two boxes side by side: "Mana Tapping": tap stones, tap below mana, stones to keep (the
//            same Items payload); "Using Them": RynthAi's settings rows for
//            buff items, field rations, lockpicks on doors, ammo crafting.
//
//  MossTank's Comps HUD, Add All Peas and excluded scarab list are left out:
//  RynthAi has no such feature. Saved like the Items panel: the whole payload
//  (ItemsCommands.SetJson), older snapshots ignored after a save so an edit
//  doesn't flicker back. AC's render thread only.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using RynthCore.Engine.UI.Panels;
using static RynthCore.Engine.ImGuiBackend.Panels.Classic.ClassicKit;

namespace RynthCore.Engine.ImGuiBackend.Panels.Classic;

internal sealed class ClassicConsumablesTab : IClassicTab
{
    public string Name => "Consumables";

    private const float RowH = 18, BoxW = 152, Gap = 8, BottomH = 24, TitleH = 16;

    // ItemsPanel's choice list (the plugin's names).
    private static readonly string[] Kinds =
        { "General", "Lockpick", "HealthKit", "HealthPotion", "ManaPotion", "StaminaPotion", "ManaStone", "Stamina", "Pet" };

    private readonly ClassicSettings _settings = new();
    private readonly SettingRow? _buffItems = ClassicSettings.Row("Use Buff Items");
    private readonly SettingRow? _unlock = ClassicSettings.Row("Auto-Unlock Doors");
    private readonly SettingRow? _ammo = ClassicSettings.Row("Enable Missile Crafting");
    private readonly ClassicSettings.NumberRow _rations = new("Make Field Rations Below", "Field rations below");

    private ItemsPanel.Payload _data = new();
    private long _seenVersion = -1, _savedAtVersion = -1;
    private readonly HashSet<int> _missing = new();
    private int _first, _selectedId = -1;
    private float _grab;
    private readonly byte[] _minMana = new byte[16], _keepStones = new byte[16];
    private int _minManaShown = int.MinValue, _keepShown = int.MinValue;
    private bool _typingMana, _typingKeep;

    public void Shown()
    {
        UiSources.Items.Subscribe();
        UiSources.Items.RequestRefresh();
        _settings.Subscribe();
    }

    public void Hidden()
    {
        UiSources.Items.Unsubscribe();
        _settings.Unsubscribe();
    }

    private void TakeSnapshot()
    {
        var snap = UiSources.Items.Current;
        if (snap == null) { _seenVersion = -1; return; }   // RynthAi gone or reloaded: this face's list is no longer its list
        if (snap.Version == _seenVersion || snap.Version <= _savedAtVersion || _typingMana || _typingKeep) return;
        _seenVersion = snap.Version;
        _data = snap.Value.ParseCopy();
        _missing.Clear();
        foreach (int id in _data.MissingIds) _missing.Add(id);
    }

    private void Save()
    {
        if (_seenVersion < 0) return;   // no list from RynthAi yet (or RynthAi reloaded): saving would send an empty or old one
        _savedAtVersion = UiSources.Items.Current?.Version ?? _savedAtVersion;
        ItemsCommands.SetJson(ItemsCommands.Serialize(_data));
    }

    public float Draw(ClassicContext ctx, Vector2 o, float w)
    {
        TakeSnapshot();
        _settings.Sync();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        bool loaded = UiSources.Items.Current != null;
        List<ItemsPanel.ConsumableEntry> list = _data.Consumables;
        float boxW = Px(BoxW), leftW = w - 2 * (boxW + Px(Gap)), rh = Px(RowH);
        float y = o.Y;

        // ── Left: the list ──
        TextMid(dl, o.X + Px(3), y, Px(TitleH), "Kits / Potions / Food / Stones / Lockpicks", Text);
        TextRight(dl, o.X + leftW, y, Px(TitleH), loaded ? list.Count + " listed" : "waiting for RynthAi", Dim, 10);
        float listTop = y + Px(TitleH + 2);
        int visible = ListRows(listTop, Px(BottomH + 6), rh);
        float listW = leftW - Px(16), listH = rh * visible;
        var listMin = new Vector2(o.X, listTop);
        dl.AddRectFilled(listMin, listMin + new Vector2(listW, listH), ListBg);
        _first = Wheel(listMin, listMin + new Vector2(leftW, listH), _first, list.Count, visible);
        _first = Math.Clamp(_first, 0, Math.Max(0, list.Count - visible));
        int selected = list.FindIndex(e => e.Id == _selectedId);
        float ddW = Math.Min(Px(96), listW * 0.4f);
        for (int r = 0; r < visible && _first + r < list.Count; r++)
        {
            int i = _first + r;
            ItemsPanel.ConsumableEntry e = list[i];
            var p = new Vector2(o.X, listTop + r * rh);
            if (i == selected) RowSelected(dl, p, p + new Vector2(listW, rh));
            else if ((i & 1) == 1) dl.AddRectFilled(p, p + new Vector2(listW, rh), Bg(AltRow));
            bool missing = _missing.Contains(e.Id);
            float nameRight = p.X + listW - ddW - Px(6);
            ImGuiNET.ImGui.PushID(1000 + i);
            ImGuiNET.ImGui.SetCursorScreenPos(p);
            if (ImGuiNET.ImGui.InvisibleButton("##row", new Vector2(Math.Max(1, nameRight - p.X), rh))) _selectedId = e.Id;
            if (ImGuiNET.ImGui.IsItemHovered() && i != selected) dl.AddRectFilled(p, new Vector2(nameRight, p.Y + rh), Hover);
            if (ImGuiNET.ImGui.IsItemHovered())
                SafeImGui.SetItemTooltip(missing ? e.Name + ": not in your pack (Clean drops it)" : "Click to select it (Remove takes it off the list)");
            TextClip(dl, p.X + Px(4), p.Y, rh, nameRight, (e.Name.Length > 0 ? e.Name : "#" + e.Id) + (missing ? "  (missing)" : ""),
                missing ? Faint : White, 10);
            var ddPos = new Vector2(p.X + listW - ddW - Px(2), p.Y + (rh - Px(19)) * 0.5f);
            int t = Math.Max(0, Array.IndexOf(Kinds, e.Type));
            if (Dropdown("##ty", Kinds[t], ddPos, ddW))
            {
                int idx = i;
                ctx.Popup.Open(ddPos + new Vector2(0, Px(19)), ddW, Kinds, t, k =>
                {
                    if (idx < _data.Consumables.Count) { _data.Consumables[idx].Type = Kinds[k]; Save(); }
                });
            }
            SafeImGui.SetItemTooltip("What it's used for");
            ImGuiNET.ImGui.PopID();
        }
        if (list.Count == 0)
            TextMid(dl, o.X + Px(6), listTop, rh, loaded ? "No consumables. Select one in game and press Add." : "Waiting for RynthAi…", Dim, 10);
        _first = Scrollbar("##cc_sb", new Vector2(o.X + listW, listTop), listH, list.Count, visible, _first, ref _grab);

        // Add / Clean / Remove.
        float by = listTop + listH + Px(6);
        {
            float g = Px(6), addW = MathF.Floor((leftW - 2 * g) * 0.42f), cleanW = MathF.Floor((leftW - 2 * g) * 0.30f);
            float remW = leftW - addW - cleanW - 2 * g;
            if (Button("##cc_add", "Add", new Vector2(o.X, by), addW, ButtonColor.Blue, loaded, BottomH))
                ItemsCommands.AddSelectedConsumable();
            SafeImGui.SetItemTooltip("Add the item selected in game as a consumable (kits, potions, food, stones, lockpicks).");
            int missing = _missing.Count;
            if (Button("##cc_clean", missing > 0 ? $"Clean ({missing})" : "Clean", new Vector2(o.X + addW + g, by), cleanW, ButtonColor.Blue, loaded, BottomH))
                ItemsCommands.CleanMissing();
            SafeImGui.SetItemTooltip("Remove listed weapons and consumables that are no longer in your inventory.\n" +
                "An entry whose item is gone but with an unlisted item of the same name in your pack is pointed at that item.");
            bool canRemove = selected >= 0;
            bool remove = Button("##cc_remove", "Remove", new Vector2(o.X + addW + cleanW + 2 * g, by), remW, ButtonColor.Red, canRemove, BottomH);
            if (ImGuiNET.ImGui.IsItemHovered())
                SafeImGui.SetItemTooltip(canRemove ? "Take " + list[selected].Name + " off the list" : "Select a row to remove it");
            if (remove && canRemove)
            {
                list.RemoveAt(selected);
                _selectedId = -1;
                Save();
            }
        }
        float bottom = by + Px(BottomH);

        // ── Right: the boxes ──
        float bx = o.X + leftW + Px(Gap), inner = boxW - Px(12);
        float yy = Math.Max(ManaBox(dl, new Vector2(bx, listTop), boxW, inner, loaded),
                            UsingBox(dl, new Vector2(bx + boxW + Px(Gap), listTop), boxW, inner));
        return Math.Max(bottom, yy) - o.Y;
    }

    /// <summary>"Mana Tapping": the Items payload's tapping switch and its two numbers; returns the box's bottom.</summary>
    private float ManaBox(ImDrawListPtr dl, Vector2 at, float boxW, float inner, bool loaded)
    {
        float h = Px(4 + TitleH + 20 + 22 + 22 + 4);
        BoxFrame(dl, at, boxW, h);
        float x = at.X + Px(6), y = at.Y + Px(4);
        TextMid(dl, x, y, Px(TitleH), "Mana Tapping", Gold, 11, bold: true);
        y += Px(TitleH);
        if (!loaded)
        {
            TextMid(dl, x, y, Px(20), "waiting for RynthAi", Dim, 10);
            return at.Y + h;
        }
        if (Gem("##cc_tap", "Tap mana stones", new Vector2(x - Px(3), y), inner + Px(3), _data.EnableManaTapping, 20))
        {
            _data.EnableManaTapping = !_data.EnableManaTapping;
            Save();
        }
        SafeImGui.SetItemTooltip("Use mana stones on your gear's mana when it runs low.");
        y += Px(20);
        ClassicGearTab.NumberField("##cc_minmana", "Tap below mana", _minMana, ref _minManaShown, ref _typingMana, _data.ManaTapMinMana, 0, 100000,
            v => { _data.ManaTapMinMana = v; Save(); }, new Vector2(x - Px(3), y), inner + Px(3));
        y += Px(22);
        ClassicGearTab.NumberField("##cc_keep", "Keep stones", _keepStones, ref _keepShown, ref _typingKeep, _data.ManaStoneKeepCount, 0, 100,
            v => { _data.ManaStoneKeepCount = v; Save(); }, new Vector2(x - Px(3), y), inner + Px(3));
        return at.Y + h;
    }

    /// <summary>"Using Them": RynthAi's settings rows about consumables; returns the box's bottom.</summary>
    private float UsingBox(ImDrawListPtr dl, Vector2 at, float boxW, float inner)
    {
        float h = Px(4 + TitleH + 18 + 20 + 18 + 18 + 4);
        BoxFrame(dl, at, boxW, h);
        float x = at.X + Px(3), y = at.Y + Px(4), w = inner + Px(3);
        TextMid(dl, x + Px(3), y, Px(TitleH), "Using Them", Gold, 11, bold: true);
        y += Px(TitleH);
        if (_settings.Data == null)
        {
            TextMid(dl, x + Px(3), y, Px(18), "waiting for RynthAi", Dim, 10);
            return at.Y + h;
        }
        _settings.DrawGem(_buffItems, "Buff items (Benedictions)", new Vector2(x, y), w);
        y += Px(18);
        _settings.Busy = _settings.DrawNumber(_rations, new Vector2(x, y), w, 40, 20);
        y += Px(20);
        if (_settings.Data.OpenDoors) _settings.DrawGem(_unlock, "Lockpicks on doors", new Vector2(x, y), w);
        else ClassicSettings.DrawUnavailable("Lockpicks on doors", new Vector2(x, y), w,
            "Uses a lockpick from this list on a locked door. It needs Open Doors While Navigating on\n(Settings > Navigation > Doors).");
        y += Px(18);
        _settings.DrawGem(_ammo, "Craft missile ammo", new Vector2(x, y), w);
        return at.Y + h;
    }

    private static void BoxFrame(ImDrawListPtr dl, Vector2 at, float w, float h)
    {
        dl.AddRectFilled(at, at + new Vector2(w, h), WithAlpha(RynthTheme.Inset, 0xB0), Px(3));
        dl.AddRect(at, at + new Vector2(w, h), RynthTheme.Border, Px(3));
    }
}
