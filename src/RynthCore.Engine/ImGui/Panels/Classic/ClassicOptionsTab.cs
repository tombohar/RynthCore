// ============================================================================
//  RynthCore.Engine - ImGui/Panels/Classic/ClassicOptionsTab.cs
//  The Classic look's Options tab (2026-12-05): the everyday switches in the
//  layout players know from the classic bot window, eight rows of six
//  columns, wired to RynthAi:
//
//    1 ranges        Monster, Ring Range, Approach, Follow/Nav: label over box
//    2 macro         Force Buff, Cancel Force Buff; then the five systems
//                    (buffing, combat, navigation, looting, meta)
//    3 packs, magic  Autostack, Autocram, Autosort (RynthSort's auto-sort,
//                    dark while RynthSort isn't loaded), Dispel items, Dispel self;
//                    rows 7-8: Auto Fellow Mgmt, M. Charges When Off
//    4 priorities    Boost Nav / Loot Priority, Loot Only Rare Corpses,
//                    Peace Mode / Rebuff When Idle, Fastcast Buffs;
//                    rows 7-8: Don't Shoot at Walls, Fallback Debuffs
//    5 pets          Summon Pets, Custom Pet Range, Pet Min. Monsters
//    6 (rows 7-8)    Advanced Options (opens RynthAi's Settings panel; lit
//                    while it is open; 2026-12-12, it showed the Loot and
//                    Advanced tabs before), Run Macro
//
//  Settings are the Settings panel's rows (ClassicSettings), saved the same
//  way; the macro, systems and force buff go through RynthAiCommands.
//  "Don't Shoot at Walls" is RynthAi's line-of-sight check (Enable
//  Raycasting). RynthAi has no Fastcast Buffs or Fallback Debuffs: those two
//  keep their places, dark, with a tooltip saying so.
//
//  Column widths come from the labels (LayoutWidth, in layout px, the same at
//  every text size), so nothing is cut off; the dashboard sizes the window to them.
//  Eight rows of 18 px (Height): this tab sets the window's default size, and
//  a window dragged bigger leaves the tab as it is. AC's render thread only.
// ============================================================================

using System;
using System.Numerics;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.ImGuiBackend.Panels.Classic.ClassicKit;

namespace RynthCore.Engine.ImGuiBackend.Panels.Classic;

internal sealed class ClassicOptionsTab : IClassicTab
{
    public string Name => "Options";

    private const float RowH = 18, RowCount = 8, Gap = 10, GemW = 21, BoxW = 44, SmallBoxW = 34, ButtonH = 22;

    private readonly ClassicSettings _settings = new();

    // ── Column 1: ranges (label over box) ──
    private readonly ClassicSettings.NumberRow[] _ranges =
    {
        new("Monster Range", "Monster"),
        new("Ring Range", "Ring Range:"),
        new("Approach Range", "Approach"),
        new(SettingsSchema.NavPointReachLabel, "Follow/Nav"),
    };

    // ── Columns 3 and 4: (schema label, shown label); null schema = RynthAi has no such switch ──
    private static readonly (string? Schema, string Label)[] Col3Top =
    {
        ("Enable Autostack", "Enable Autostack"), ("Enable Autocram", "Enable Autocram"),
        ("Use Dispel Items", "Use Dispel Items"), ("Cast Dispel Self", "Cast Dispel Self"),
    };
    private static readonly (string? Schema, string Label)[] Col3Bottom =
    {
        ("Auto Fellowship Management", "Auto Fellow Mgmt"), ("M. Charges When Off", "M. Charges When Off"),
    };
    private static readonly (string? Schema, string Label)[] Col4Top =
    {
        ("Boost Nav Priority", "Boost Nav. Priority"), ("Boost Loot Priority", "Boost Loot Priority"),
        ("Loot Only Rare Corpses", "Loot Only Rare Corpses"), ("Peace Mode When Idle", "Peace Mode When Idle"),
        ("Rebuff When Idle", "Rebuff When Idle"), (null, "Fastcast Buffs"),
    };
    private static readonly (string? Schema, string Label)[] Col4Bottom =
    {
        ("Enable Raycasting", "Don't Shoot at Walls"), (null, "Fallback Debuffs if Blocked"),
    };

    private const string FastcastTip = "RynthAi has no fastcast for buffs yet.\nHow quickly it casts buffs one after another is Buff Spell Interval (Advanced tab, Buffing).";
    private const string AutosortLabel = "Enable Autosort";
    private const string FallbackTip = "RynthAi has no fallback debuffs yet: a debuff a wall blocks waits for a clear line.";
    private const string WallsTip = "RynthAi's line-of-sight check (Enable Raycasting): no spells or arrows at a monster behind a wall.\nSettings: Advanced tab, Combat.";

    // ── Column 5: pets ──
    private readonly SettingRow? _summonPets = ClassicSettings.Row("Summon Pets");
    private readonly ClassicSettings.NumberRow _petRange = new("Pet Range", "Custom Pet Range");
    private readonly ClassicSettings.NumberRow _petMin = new("Pet Min Monsters", "Pet Min. Monsters:");

    // Schema rows, looked up once (SettingsSchema.Find isn't for per-frame use).
    private readonly SettingRow?[] _col3Top = Rows(Col3Top), _col3Bottom = Rows(Col3Bottom),
        _col4Top = Rows(Col4Top), _col4Bottom = Rows(Col4Bottom);

    private static SettingRow?[] Rows((string? Schema, string Label)[] list) =>
        Array.ConvertAll(list, x => x.Schema == null ? null : ClassicSettings.Row(x.Schema));

    // The systems in this tab's order (buffing first), as RynthAiCommands' subsystem index.
    private static readonly (int Index, string Label)[] Systems =
    {
        (1, "Enable Buffing"), (0, "Enable Combat"), (2, "Enable Navigation"), (3, "Enable Looting"), (4, "Enable Meta"),
    };

    // ── Layout (layout px), measured from the labels at the normal size: the same at every text size ──
    private static float _c1, _c2, _c3, _c4, _c5, _c6, _c5Label;
    private static ImGuiNET.ImFontPtr _measuredFont;

    /// <summary>The tab's width in layout px (the six columns and their gaps); 0 before it was measured.</summary>
    public static float LayoutWidth { get; private set; }

    /// <summary>The tab's height in layout px: its eight rows.</summary>
    public const float Height = RowH * RowCount;

    /// <summary>The width (screen px) the columns spread their gaps to: the window's default body, never a window dragged wider.</summary>
    public static float SpreadWidth;

    /// <summary>Measures the columns when the fonts changed (a UI scale change re-bakes them). Called by the dashboard every frame.</summary>
    public static void EnsureLayout()
    {
        ImGuiNET.ImFontPtr f = ImGuiFonts.Sharp(11f, bold: false);
        unsafe
        {
            if (LayoutWidth > 0 && _measuredFont.NativePtr == f.NativePtr) return;
        }
        _measuredFont = f;
        float M(string t) => ClassicKit.LayoutWidth(t, 11);
        float Widest(params string[] labels) { float m = 0; foreach (string l in labels) m = Math.Max(m, M(l)); return m; }
        float WidestOf((string? Schema, string Label)[] a, (string? Schema, string Label)[] b)
        {
            float m = 0;
            foreach (var x in a) m = Math.Max(m, M(x.Label));
            foreach (var x in b) m = Math.Max(m, M(x.Label));
            return m;
        }

        _c1 = Math.Max(BoxW, Widest("Monster", "Ring Range:", "Approach", "Follow/Nav")) + 2;
        _c2 = Math.Max(Widest("Cancel Force Buff", "Force Buff") + 20,
                       GemW + Widest("Enable Buffing", "Enable Combat", "Enable Navigation", "Enable Looting", "Enable Meta")) + 4;
        _c3 = GemW + Math.Max(WidestOf(Col3Top, Col3Bottom), M(AutosortLabel)) + 4;
        _c4 = GemW + WidestOf(Col4Top, Col4Bottom) + 4;
        _c5Label = Math.Max(M("Custom Pet Range"), M("Pet Min. Monsters:")) + 6;
        _c5 = Math.Max(GemW + M("Summon Pets"), GemW - 3 + _c5Label + SmallBoxW) + 4;
        _c6 = GemW + Widest("Advanced Options", "Run Macro") + 4;
        // Column 6 shares column 5's space (it uses only rows 7 and 8), starting a little in.
        float c6Start = _c5 * 0.35f;
        LayoutWidth = _c1 + _c2 + _c3 + _c4 + Math.Max(_c5, c6Start + _c6) + 4 * Gap;
    }

    public void Shown() => _settings.Subscribe();

    public void Hidden() => _settings.Unsubscribe();

    public float Draw(ClassicContext ctx, Vector2 o, float w)
    {
        _settings.Sync();
        EnsureLayout();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        RynthAiSnapshot raw = ctx.Raw;
        float rh = Px(RowH);
        float height = Px(Height);
        bool busy = false;

        // Spread any width beyond what the columns need evenly over the gaps, so the strip fills the window.
        float need = Px(LayoutWidth);
        float gap = Px(Gap) + Math.Max(0, Math.Min(w, SpreadWidth) - need) / 4;
        float x1 = o.X, x2 = x1 + Px(_c1) + gap, x3 = x2 + Px(_c2) + gap, x4 = x3 + Px(_c3) + gap, x5 = x4 + Px(_c4) + gap;
        float x6 = x5 + Px(_c5) * 0.35f;
        float Row(int r) => o.Y + r * rh;

        // ── Column 2: Force Buff / Cancel, then the systems (no settings copy needed) ──
        {
            float bw = Px(_c2) - Px(4);
            if (Button("##co_force", "Force Buff", new Vector2(x2, Row(0)), bw, ButtonColor.Blue, h: ButtonH))
                RynthAiCommands.ForceRebuff();
            SafeImGui.SetItemTooltip("Force rebuff: recast every buff now.");
            if (Button("##co_cancel", "Cancel Force Buff", new Vector2(x2, Row(0) + Px(ButtonH + 4)), bw, ButtonColor.Blue, h: ButtonH))
                RynthAiCommands.CancelForceRebuff();
            SafeImGui.SetItemTooltip("Stop a force rebuff.");
            for (int i = 0; i < Systems.Length; i++)
            {
                var (index, label) = Systems[i];
                bool on = ClassicDashboard.SubsystemOn(raw, index);
                if (Gem("##co_sys" + index, label, new Vector2(x2, Row(3 + i)), Px(_c2), on))
                    RynthAiCommands.SetSubsystemEnabled(index, !on);
                SafeImGui.SetItemTooltip(ClassicDashboard.SubsystemNames[index] + (on ? " on. Click to turn it off." : " off. Click to turn it on."));
            }
        }

        // ── Column 6: Advanced Options, Run Macro ──
        {
            bool adv = ImGuiPanelHost.IsOpen(SettingsFace.Title);
            if (Gem("##co_adv", "Advanced Options", new Vector2(x6, Row(6)), Px(_c6), adv))
            {
                PanelRouter.Toggle(SettingsFace.Title);
                if (!adv) ImGuiPanelHost.BringToFront(SettingsFace.Title);   // above this window, where they overlap
            }
            SafeImGui.SetItemTooltip(adv ? "RynthAi's Settings is open. Click to close it."
                                         : "Open RynthAi's Settings: every setting, with search.");
            bool run = raw.MacroRunning;
            if (Gem("##co_run", "Run Macro", new Vector2(x6, Row(7)), Px(_c6), run))
                RynthAiCommands.ToggleMacro();
            SafeImGui.SetItemTooltip(run ? "Macro running. Click to stop it." : "Macro stopped. Click to start it.");
        }

        if (_settings.Data == null)
        {
            string wait = UiSources.Settings.Current == null ? "Waiting for RynthAi…" : "Loading…";
            TextMid(dl, x1, Row(0), rh, wait, Dim);
            return height;
        }

        // ── Column 1: ranges ──
        float pair = height / _ranges.Length;
        for (int i = 0; i < _ranges.Length; i++)
            busy |= _settings.DrawNumberStacked(_ranges[i], new Vector2(x1, o.Y + i * pair), BoxW);

        // ── Columns 3 and 4 ──
        // Autocram, then Autosort under it; the dispels below.
        Column(Col3Top[..2], _col3Top[..2], x3, Row(0), rh, _c3);
        Autosort(new Vector2(x3, Row(2)), Px(_c3));
        Column(Col3Top[2..], _col3Top[2..], x3, Row(3), rh, _c3);
        Column(Col3Bottom, _col3Bottom, x3, Row(6), rh, _c3);
        Column(Col4Top, _col4Top, x4, Row(0), rh, _c4);
        Column(Col4Bottom, _col4Bottom, x4, Row(6), rh, _c4);

        // ── Column 5: pets ──
        _settings.DrawGem(_summonPets, "Summon Pets", new Vector2(x5, Row(0)), Px(_c5));
        busy |= PetNumber(_petRange, new Vector2(x5, Row(1)));
        busy |= PetNumber(_petMin, new Vector2(x5, Row(2)));

        _settings.Busy = busy;
        return height;
    }

    /// <summary>One run of switches down a column from y; a null schema row is drawn dark (RynthAi has no such switch).</summary>
    private void Column((string? Schema, string Label)[] list, SettingRow?[] rows, float x, float y, float rh, float colW)
    {
        for (int i = 0; i < list.Length; i++)
        {
            var pos = new Vector2(x, y + i * rh);
            string label = list[i].Label;
            if (list[i].Schema == null)
                ClassicSettings.DrawUnavailable(label, pos, Px(colW), label == "Fastcast Buffs" ? FastcastTip : FallbackTip);
            else if (rows[i] == null)
                ClassicSettings.DrawUnavailable(label, pos, Px(colW), "This needs a newer RynthAi.");
            else
            {
                _settings.DrawGem(rows[i], label, pos, Px(colW));
                if (list[i].Schema == "Enable Raycasting") SafeImGui.SetItemTooltip(WallsTip);
            }
        }
    }

    /// <summary>
    /// RynthSort's auto-sort for this character (the Modern dashboard's sort key; the dashboard polls it while
    /// it shows). Dark while RynthSort isn't loaded or doesn't know the character yet. Autocram, above, is
    /// greyed out while it's on: they would fight over the main pack.
    /// </summary>
    private static void Autosort(Vector2 pos, float w)
    {
        int state = RynthSortWatch.State;
        if (state < 0)
        {
            ClassicSettings.DrawUnavailable(AutosortLabel, pos, w,
                "RynthSort's auto-sort. RynthSort isn't loaded, or doesn't know this character yet.");
            return;
        }
        bool on = state == 1;
        if (Gem("##co_autosort", AutosortLabel, pos, w, on))
            RynthSortCommands.SetAuto(!on);
        SafeImGui.SetItemTooltip(on
            ? "Auto-sort (RynthSort) on: it sorts your packs by its rules. Click to turn it off.\nAutocram is off while it's on."
            : "Auto-sort (RynthSort) off. Click to turn it on: it sorts your packs by its rules.");
    }

    /// <summary>A pet number: its label, then a small box right after it (the label lines up with the switches').</summary>
    private bool PetNumber(ClassicSettings.NumberRow r, Vector2 pos)
        => _settings.DrawNumber(r, new Vector2(pos.X + Px(GemW - 3), pos.Y), Px(_c5Label + SmallBoxW), SmallBoxW, RowH);
}
