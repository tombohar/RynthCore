// ============================================================================
//  RynthCore.Engine - ImGui/Panels/Classic/ClassicVitalsTab.cs
//  The Classic look's Vitals tab (2026-12-11 rebuild). The layout is the old
//  VTank-style one, as OpenAC MossTank lays it out: a column of labelled
//  0-100 sliders at the left, switches at the right. Only the layout was
//  taken (MossTank's markup is GPL: nothing of it was copied); the controls
//  are RynthAi's own Recharge settings, the Settings panel's rows
//  (ClassicSettings), saved the same way, in the Rynth colours:
//
//    left    Heal at / Restam at / Restam to / Get mana at  (in combat)
//            Top-off HP / stam / mana                        (nothing in range)
//            each slider shows its vital's current level as a white tick
//    right   Use Potions, Use Kits In Magic Mode, Peace Mode For Kits,
//            Emergency Heal At, Stamina To Health At (+ its min stamina),
//            Kit Min Success %
//
//  MossTank's helper rows (heal / restam / infuse others, help fellows and
//  peers, focus debuffed, team overlay) are left out: RynthAi has no such
//  feature. AC's render thread only.
// ============================================================================

using System;
using System.Globalization;
using System.Numerics;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.ImGuiBackend.Panels.Classic.ClassicKit;

namespace RynthCore.Engine.ImGuiBackend.Panels.Classic;

internal sealed class ClassicVitalsTab : IClassicTab
{
    public string Name => "Vitals";

    private const float RowH = 18, GroupGap = 8, LabelW = 82, ValueW = 34;

    private readonly ClassicSettings _settings = new();

    // (schema row, label, vital, first row of a group).
    private static readonly (string Schema, string Label, Vital Vital, bool Group)[] Sliders =
    {
        ("Heal At", "Heal at", Vital.Health, false),
        ("Re-stam At", "Restam at", Vital.Stamina, false),
        ("Re-stam To", "Restam to", Vital.Stamina, false),
        ("Get Mana At", "Get mana at", Vital.Mana, false),
        ("Top HP", "Top-off HP", Vital.Health, true),
        ("Top Stam", "Top-off stam", Vital.Stamina, false),
        ("Top Mana", "Top-off mana", Vital.Mana, false),
    };
    private static readonly string[] SliderIds = Array.ConvertAll(Sliders, static s => "##cv_" + s.Schema);
    private static readonly string[] Percents = BuildPercents();

    private static readonly string[] Switches = { "Use Potions", "Use Kits In Magic Mode", "Peace Mode For Kits" };

    private readonly ClassicSettings.NumberRow[] _numbers =
    {
        new("Emergency Heal At", "Emergency Heal At"),
        new("Stamina To Health At", "Stamina To Health At"),
        new("Stamina To Health Min Stamina", "  min stamina"),
        new("Kit Min Success %", "Kit Min Success %"),
        new("Stamina Kit Min Success %", "Stamina Kit Min Success %"),
    };

    // Schema rows, looked up once (SettingsSchema.Find isn't for per-frame use).
    private readonly SettingRow?[] _sliders = Array.ConvertAll(Sliders, s => ClassicSettings.Row(s.Schema));
    private readonly SettingRow?[] _switches = Array.ConvertAll(Switches, ClassicSettings.Row);

    private int _dragging = -1;
    private double _dragValue;

    public void Shown() => _settings.Subscribe();

    public void Hidden() => _settings.Unsubscribe();

    public float Draw(ClassicContext ctx, Vector2 o, float w)
    {
        _settings.Sync();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        if (_settings.Data == null)
        {
            TextMid(dl, o.X, o.Y, Px(20), UiSources.Settings.Current == null ? "Waiting for RynthAi…" : "Loading…", Dim);
            return Px(20);
        }
        bool busy = false;
        float leftW = MathF.Round(Math.Min(w * 0.52f, Px(330))), rightX = o.X + leftW + Px(22), rightW = w - leftW - Px(22);
        RynthAiView? view = ctx.View;

        // ── Left: the sliders ──
        float y = o.Y;
        for (int i = 0; i < Sliders.Length; i++)
        {
            if (Sliders[i].Group) y += Px(GroupGap);
            float now = Sliders[i].Vital switch
            {
                Vital.Health => view?.Health.Fraction ?? -1,
                Vital.Stamina => view?.Stamina.Fraction ?? -1,
                _ => view?.Mana.Fraction ?? -1,
            };
            busy |= Slider(i, now, new Vector2(o.X, y), leftW);
            y += Px(RowH);
        }
        float leftEnd = y;

        // A hairline between the columns.
        float sx = o.X + leftW + Px(11);
        dl.AddLine(new Vector2(sx, o.Y + Px(2)), new Vector2(sx, leftEnd - Px(2)), WithAlpha(RynthTheme.Border, 0x70), Math.Max(1f, Px(1)));

        // ── Right: potions, kits, emergencies ──
        y = o.Y;
        for (int i = 0; i < Switches.Length; i++)
        {
            _settings.DrawGem(_switches[i], Switches[i], new Vector2(rightX, y), rightW, RowH);
            y += Px(RowH);
        }
        y += Px(GroupGap * 0.5f);
        for (int i = 0; i < _numbers.Length; i++)
        {
            busy |= _settings.DrawNumber(_numbers[i], new Vector2(rightX, y), rightW, 40, RowH);
            y += Px(RowH);
        }

        _settings.Busy = busy;
        return Math.Max(leftEnd, y) - o.Y;
    }

    /// <summary>One slider row: label, a 0-100 track (drag or click; the vital's level as a tick), the value. True while dragged.</summary>
    private bool Slider(int i, float now, Vector2 o, float w)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        var (_, label, vital, _) = Sliders[i];
        SettingRow? row = _sliders[i];
        float rh = Px(RowH);
        if (row == null || !row.IsVisible(_settings.Data!))
        {
            TextClip(dl, o.X + Px(3), o.Y, rh, o.X + w, label, Faint, 10);
            return false;
        }
        TextClip(dl, o.X + Px(3), o.Y, rh, o.X + Px(LabelW), label, Text, 10);
        float tx = o.X + Px(LabelW), tw = Math.Max(Px(40), w - Px(LabelW) - Px(ValueW) - Px(6));
        float ty = o.Y + rh * 0.5f, th = Px(6);
        uint col = VitalColor(vital);

        double value = Math.Clamp(_settings.Get(row), row.Min, row.Max);
        bool dragging = false;
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(tx - Px(4), o.Y));
        ImGuiNET.ImGui.InvisibleButton(SliderIds[i], new Vector2(tw + Px(8), rh));
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        if (ImGuiNET.ImGui.IsItemActive())
        {
            float f = Math.Clamp((ImGuiNET.ImGui.GetMousePos().X - tx) / Math.Max(1, tw), 0f, 1f);
            _dragValue = Math.Clamp(Math.Round(f * 100), row.Min, row.Max);
            _dragging = i;
            dragging = true;
            value = _dragValue;
        }
        if (ImGuiNET.ImGui.IsItemDeactivated() && _dragging == i)
        {
            _dragging = -1;
            if (_dragValue != _settings.Get(row)) _settings.Set(row, _dragValue);
            value = _dragValue;
        }
        SafeImGui.SetItemTooltip(row.Tooltip ?? label);

        // Track, the setting's fill, the vital's level, the knob.
        var t0 = new Vector2(tx, ty - th * 0.5f);
        var t1 = new Vector2(tx + tw, ty + th * 0.5f);
        dl.AddRectFilled(t0, t1, RynthTheme.Inset, th * 0.5f);
        float kx = tx + tw * (float)(value / 100);
        if (kx > tx + Px(1)) dl.AddRectFilled(t0, new Vector2(kx, t1.Y), WithAlpha(col, 0xB0), th * 0.5f);
        dl.AddRect(t0, t1, WithAlpha(RynthTheme.Border, 0x90), th * 0.5f, ImGuiNET.ImDrawFlags.None, Math.Max(1f, Px(1)));
        if (now >= 0)
        {
            float nx = tx + tw * Math.Clamp(now, 0f, 1f);
            dl.AddRectFilled(new Vector2(nx - Px(0.75f), ty - Px(5)), new Vector2(nx + Px(0.75f), ty + Px(5)), FaceKit.Faded(White));
        }
        float kr = Px(hot || dragging ? 5.5f : 5f);
        dl.AddCircleFilled(new Vector2(kx, ty), kr + Px(1), Black, 16);
        dl.AddCircleFilled(new Vector2(kx, ty), kr, dragging ? White : Gold, 16);

        // The value.
        string text = Percents[(int)Math.Clamp(value, 0, 100)];
        float vw = Measure(text, 10).X;
        TextMid(dl, o.X + w - vw - Px(2), o.Y, rh, text, dragging ? White : Gold, 10);
        return dragging;
    }

    private static string[] BuildPercents()
    {
        var p = new string[101];
        for (int i = 0; i <= 100; i++) p[i] = i.ToString(CultureInfo.InvariantCulture) + "%";
        return p;
    }
}
