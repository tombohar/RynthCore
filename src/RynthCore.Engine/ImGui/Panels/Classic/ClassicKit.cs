// ============================================================================
//  RynthCore.Engine - ImGui/Panels/Classic/ClassicKit.cs
//  The pieces the RynthAi dashboard's Classic look is drawn from (Tom
//  2026-12-05: the classic tabbed layout players already know, in Rynth's own
//  colours and fonts): flat Rynth-theme drawing of the window, text tabs, the
//  round toggle lights, buttons, drop-downs, number boxes, small plate
//  buttons, the vitals meters, a scrollbar and a popup list. Every colour is
//  read from RynthTheme each frame, so a theme change shows at once.
//
//  Until 2026-12-05 these were AC's own window pictures (RetailSprites); the
//  names (Gem, Plate, Header) stay so the tabs didn't have to change.
//
//  Geometry is in layout pixels times S (set by the face each frame: the UI
//  scale times the dashboard's size).
//
//  AC's render thread only (inside the dashboard face's Draw). No per-frame
//  allocation.
// ============================================================================

using System;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI;

namespace RynthCore.Engine.ImGuiBackend.Panels.Classic;

internal static class ClassicKit
{
    // ── Colours (ABGR), from the theme ──────────────────────────────────
    /// <summary>Titles, the open tab, values: the theme's highlight.</summary>
    public static uint Gold => RynthTheme.Highlight;
    public static uint GoldDim => FaceKit.Faded(RynthTheme.Highlight);
    public static uint White => RynthTheme.Text;
    public static uint Text => RynthTheme.Text;
    public static uint Dim => RynthTheme.TextMuted;
    public static uint Faint => RynthTheme.Faint;
    public static readonly uint Black = C(0xFF000000), Shadow = C(0x90000000);
    public static uint Red => FaceKit.Red;
    public static uint Green => FaceKit.Green;
    public static uint Amber => RynthTheme.Highlight;
    public static uint Down => FaceKit.Red;
    public static uint Hover => RynthTheme.FrameHover;
    public static uint Field => RynthTheme.Field;
    public static uint AltRow => RynthTheme.RowAlt;
    /// <summary>The toggle light when on, and the open tab's underline: the theme's accent.</summary>
    public static uint Accent => RynthTheme.Accent;

    private static uint C(uint argb) => RynthTheme.Argb(argb);

    internal static uint WithAlpha(uint abgr, byte a) => (abgr & 0x00FFFFFF) | ((uint)a << 24);

    /// <summary>
    /// The window's background opacity this frame, 0..1 (RynthAiDashboardState.ClassicOpacity, set by the
    /// face). Only backgrounds follow it (the backdrop, list areas, striped rows): text, buttons, boxes
    /// and highlights stay solid (2026-12-12).
    /// </summary>
    public static float BgOpacity { get; set; } = 1f;

    /// <summary>A background colour at <see cref="BgOpacity"/>: its own alpha scaled.</summary>
    public static uint Bg(uint abgr) => WithAlpha(abgr, (byte)Math.Clamp(MathF.Round((abgr >> 24) * BgOpacity), 0, 255));

    /// <summary>A list's dark well, at the window's opacity.</summary>
    public static uint ListBg => Bg(RynthTheme.Argb(0x8C000000));

    /// <summary>Layout pixels to screen pixels this frame (UI scale x dashboard size x the Classic text size). Set by the face.</summary>
    public static float S = 1f;

    public static float Px(float v) => v * S;

    /// <summary>
    /// The screen y the open tab's body ends at this frame (set by the dashboard): the window is one size for
    /// every tab, so a tab's list takes the rows that fit (<see cref="ListRows"/>).
    /// </summary>
    public static float BodyBottom;

    /// <summary>A list took this frame's mouse wheel (<see cref="Wheel"/>): the body doesn't also scroll. Reset by the dashboard.</summary>
    public static bool WheelUsed;

    /// <summary>Rows of <paramref name="rowH"/> that fit from <paramref name="top"/> down, leaving <paramref name="below"/> under them (screen px).</summary>
    public static int ListRows(float top, float below, float rowH, int min = 2)
        => Math.Max(min, (int)MathF.Floor((BodyBottom - top - below + 0.5f) / Math.Max(1f, rowH)));

    private static float Round => Px(3);

    // ── Window ──────────────────────────────────────────────────────────

    /// <summary>The window's 1 px border around min..max.</summary>
    public static void Frame(ImDrawListPtr dl, Vector2 min, Vector2 max)
        => dl.AddRect(min, max, RynthTheme.RynthAiBorder, Px(4), ImDrawFlags.None, Math.Max(1f, Px(1)));

    /// <summary>The body: the dashboard's background at the panel's opacity.</summary>
    public static void Backdrop(ImDrawListPtr dl, Vector2 min, Vector2 max, byte alpha)
        => dl.AddRectFilled(min, max, WithAlpha(RynthTheme.Background, alpha), Px(4));

    /// <summary>A small close button (an X) at pos, size x size; true when clicked.</summary>
    public static bool CloseButton(string id, Vector2 pos, float size)
    {
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(size, size));
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        if (hot) dl.AddRectFilled(pos, pos + new Vector2(size, size), WithAlpha(FaceKit.Red, 0x50), Px(2));
        Icon(dl, PhosphorIcons.X, pos, new Vector2(size, size), hot ? White : Dim);
        return clicked;
    }

    /// <summary>A Phosphor icon centred in pos..pos+size, at the window's text size (11 layout px).</summary>
    public static void Icon(ImDrawListPtr dl, string glyph, Vector2 pos, Vector2 size, uint color, float px = 11)
        => PhosphorIcons.DrawCentered(dl, Font(false, px), Px(px), glyph, pos, size, color);

    // ── Text ────────────────────────────────────────────────────────────

    /// <summary>
    /// The font for text drawn at layout size <paramref name="px"/>: the smallest baked size at least that
    /// big on screen, shrunk (ImGuiFonts.Sharp), so text stays sharp at any size.
    /// </summary>
    public static ImFontPtr Font(bool bold = false, float px = 11) => ImGuiFonts.Sharp(Px(px), bold);

    /// <summary>Text size in screen px at layout size <paramref name="px"/>.</summary>
    public static Vector2 Measure(string text, float px, bool bold = false)
    {
        ImFontPtr f = Font(bold, px);
        ImGuiNET.ImGui.PushFont(f);
        Vector2 v = ImGuiNET.ImGui.CalcTextSize(text) * (Px(px) / f.FontSize);
        ImGuiNET.ImGui.PopFont();
        return v;
    }

    /// <summary>
    /// Text width in layout px at layout size <paramref name="px"/>, the same at every text size (measured at the
    /// normal size, with a little room for a bigger bake's slightly wider text): for layouts that must not
    /// move as the text size changes.
    /// </summary>
    public static float LayoutWidth(string text, float px, bool bold = false)
    {
        float ui = EngineFrameController.FontScale;
        if (!(ui > 0f) || !float.IsFinite(ui)) ui = 1f;
        ImFontPtr f = ImGuiFonts.Sharp(px * ui, bold);
        ImGuiNET.ImGui.PushFont(f);
        float w = ImGuiNET.ImGui.CalcTextSize(text).X * (px / f.FontSize);
        ImGuiNET.ImGui.PopFont();
        return MathF.Ceiling(w * 1.06f);
    }

    /// <summary>Text with a soft 1 px shadow under it, so it reads over a see-through window.</summary>
    public static void Print(ImDrawListPtr dl, Vector2 pos, string text, uint color, float px = 11, bool bold = false)
    {
        ImFontPtr f = Font(bold, px);
        float size = Px(px);
        float o = Math.Max(1f, Px(1));
        dl.AddText(f, size, pos + new Vector2(o, o), Shadow, text);
        dl.AddText(f, size, pos, color, text);
    }

    /// <summary>Text centred vertically in a row of height h starting at y.</summary>
    public static void TextMid(ImDrawListPtr dl, float x, float y, float h, string text, uint color, float px = 11, bool bold = false)
        => Print(dl, new Vector2(x, y + (h - Px(px) * 1.15f) * 0.5f), text, color, px, bold);

    /// <summary>Right-aligned text ending at <paramref name="right"/>.</summary>
    public static void TextRight(ImDrawListPtr dl, float right, float y, float h, string text, uint color, float px = 11, bool bold = false)
    {
        float w = Measure(text, px, bold).X;
        TextMid(dl, right - w, y, h, text, color, px, bold);
    }

    /// <summary>Text clipped to [x, right).</summary>
    public static void TextClip(ImDrawListPtr dl, float x, float y, float h, float right, string text, uint color, float px = 11, bool bold = false)
    {
        dl.PushClipRect(new Vector2(x, y), new Vector2(Math.Max(x + 1, right), y + h), true);
        TextMid(dl, x, y, h, text, color, px, bold);
        dl.PopClipRect();
    }

    // ── Widgets ─────────────────────────────────────────────────────────

    /// <summary>A section header: a title in the highlight colour over a hairline, an optional note on the right.</summary>
    public static void Header(ImDrawListPtr dl, Vector2 pos, float w, string title, string? right = null)
    {
        float h = Px(18);
        var max = new Vector2(pos.X + w, pos.Y + h);
        dl.AddRectFilled(pos, max, WithAlpha(RynthTheme.Inset, 0x80), Px(2));
        dl.AddLine(new Vector2(pos.X, max.Y - 1), new Vector2(max.X, max.Y - 1), RynthTheme.Hairline, 1f);
        TextMid(dl, pos.X + Px(6), pos.Y, h, title, Gold, 11, bold: true);
        if (!string.IsNullOrEmpty(right)) TextRight(dl, max.X - Px(6), pos.Y, h, right!, Dim, 10);
    }

    /// <summary>The width a text tab needs for <paramref name="label"/>.</summary>
    public static float TabWidth(string label) => Measure(label, 11).X + Px(12);

    /// <summary>One text tab, h high: the open one in the highlight colour with an accent underline; true when clicked.</summary>
    public static bool Tab(string id, string label, Vector2 pos, float w, float h, bool open)
    {
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(w, h));
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        if (hot && !open) dl.AddRectFilled(pos, pos + new Vector2(w, h), Hover, Px(2));
        float tw = Measure(label, 11).X;
        TextMid(dl, pos.X + (w - tw) * 0.5f, pos.Y, h, label, open ? Gold : hot ? Text : Dim, 11);
        if (open)
            dl.AddRectFilled(new Vector2(pos.X + Px(4), pos.Y + h - Px(2)), new Vector2(pos.X + w - Px(4), pos.Y + h), Accent);
        return clicked;
    }

    public enum ButtonColor { Red, Blue }

    /// <summary>A flat button, h high (any width); true when clicked. Red is for stop/cancel, Blue for the rest.</summary>
    public static bool Button(string id, string label, Vector2 pos, float w, ButtonColor color, bool enabled = true, float h = 32)
    {
        float bh = Px(h);
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(w, bh)) && enabled;
        bool hot = enabled && ImGuiNET.ImGui.IsItemHovered();
        bool down = enabled && ImGuiNET.ImGui.IsItemActive();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        // The old tabs lay out 32 px buttons; drawn flat they read better slimmer, centred in the same slot.
        float inset = h >= 30 ? Px(3) : 0;
        var min = new Vector2(pos.X, pos.Y + inset);
        var max = new Vector2(pos.X + w, pos.Y + bh - inset);
        uint fill = color == ButtonColor.Red ? FaceKit.Darken(FaceKit.Darken(FaceKit.Red)) : RynthTheme.Button;
        if (down) fill = FaceKit.Darken(fill);
        else if (hot) fill = FaceKit.Lighten(fill);
        if (!enabled) fill = FaceKit.Faded(fill);
        dl.AddRectFilled(min, max, fill, Round);
        dl.AddRect(min, max, hot ? Accent : RynthTheme.Border, Round);
        float tw = Measure(label, 11).X;
        TextMid(dl, pos.X + (w - tw) * 0.5f, pos.Y, bh, label, enabled ? Text : Faint);
        return clicked;
    }

    /// <summary>
    /// A toggle light with its label: the whole row is the button. Returns true when clicked (the caller flips
    /// the value). <paramref name="w"/> is the row's width.
    /// </summary>
    public static bool Gem(string id, string label, Vector2 pos, float w, bool on, float h = 18)
    {
        float rh = Px(h);
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(w, rh));
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        if (hot) dl.AddRectFilled(pos, pos + new Vector2(w, rh), Hover, Px(2));
        GemPicture(dl, new Vector2(pos.X + Px(3), pos.Y + (rh - Px(13)) * 0.5f), on);
        TextClip(dl, pos.X + Px(21), pos.Y, rh, pos.X + w, label, on ? White : Text);
        return clicked;
    }

    /// <summary>The 13 px toggle light: a lit accent dot when on, a dark socket when off.</summary>
    public static void GemPicture(ImDrawListPtr dl, Vector2 pos, bool on)
    {
        var c = pos + new Vector2(Px(6.5f), Px(6.5f));
        float r = Px(5.5f);
        if (on)
        {
            dl.AddCircleFilled(c, r + Px(1.5f), WithAlpha(Accent, 0x40), 16);
            dl.AddCircleFilled(c, r, Accent, 16);
            dl.AddCircleFilled(c - new Vector2(Px(1.5f), Px(1.5f)), r * 0.4f, WithAlpha(0x00FFFFFFu, 0x70), 12);
        }
        else
        {
            dl.AddCircleFilled(c, r, RynthTheme.Inset, 16);
            dl.AddCircle(c, r, RynthTheme.Border, 16, Math.Max(1f, Px(1)));
        }
    }

    /// <summary>A drop-down showing <paramref name="text"/>; true when clicked.</summary>
    public static bool Dropdown(string id, string text, Vector2 pos, float w, bool open = false)
    {
        float h = Px(19), capW = Px(17);
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, new Vector2(w, h));
        bool hot = ImGuiNET.ImGui.IsItemHovered() || open;
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        var max = new Vector2(pos.X + w, pos.Y + h);
        dl.AddRectFilled(pos, max, Field, Round);
        dl.AddRect(pos, max, hot ? Accent : RynthTheme.Border, Round);
        Icon(dl, open ? PhosphorIcons.CaretUp : PhosphorIcons.CaretDown, new Vector2(max.X - capW, pos.Y), new Vector2(capW, h), hot ? Accent : Dim);
        TextClip(dl, pos.X + Px(5), pos.Y, h, max.X - capW, text, White, 10);
        return clicked;
    }

    /// <summary>A small button (46x17 layout px); true when clicked.</summary>
    public static bool Plate(string id, string label, Vector2 pos)
    {
        var size = new Vector2(Px(46), Px(17));
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        bool clicked = ImGuiNET.ImGui.InvisibleButton(id, size);
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        bool down = ImGuiNET.ImGui.IsItemActive();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        uint fill = down ? FaceKit.Darken(RynthTheme.Button) : hot ? FaceKit.Lighten(RynthTheme.Button) : RynthTheme.Button;
        dl.AddRectFilled(pos, pos + size, fill, Round);
        dl.AddRect(pos, pos + size, hot ? Accent : RynthTheme.Border, Round);
        float tw = Measure(label, 10).X;
        TextMid(dl, pos.X + (size.X - tw) * 0.5f, pos.Y, size.Y, label, Text, 10);
        return clicked;
    }

    /// <summary>A selected list row's highlight.</summary>
    public static void RowSelected(ImDrawListPtr dl, Vector2 min, Vector2 max)
        => dl.AddRectFilled(min, max, RynthTheme.Selected);

    /// <summary>The frame of a number box; the caller draws the input over it.</summary>
    public static void FieldFrame(ImDrawListPtr dl, Vector2 min, Vector2 max)
    {
        dl.AddRectFilled(min, max, Field, Px(2));
        dl.AddRect(min, max, RynthTheme.Border, Px(2));
    }

    /// <summary>
    /// A number box: the field with an ImGui text input over it (keys kept out of AC while it's typed in,
    /// like FaceKit's boxes). Returns true when an edit was finished (Enter or focus loss) with
    /// <paramref name="buffer"/> holding the text.
    /// </summary>
    public static bool NumberBox(string id, byte[] buffer, Vector2 pos, float w, out bool active)
        => InputBox(id, buffer, pos, w, Px(17), ImGuiInputTextFlags.CharsDecimal | ImGuiInputTextFlags.AutoSelectAll, "", out active);

    /// <summary>
    /// A text box like <see cref="NumberBox"/>, <paramref name="h"/> high, any text, with <paramref name="hint"/> shown
    /// faint while it's empty and not typed in. True when an edit was finished (Enter or focus loss).
    /// </summary>
    public static bool TextField(string id, byte[] buffer, Vector2 pos, float w, float h, string hint, out bool active)
        => InputBox(id, buffer, pos, w, h, ImGuiInputTextFlags.None, hint, out active);

    private static bool InputBox(string id, byte[] buffer, Vector2 pos, float w, float h, ImGuiInputTextFlags flags, string hint, out bool active)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        FieldFrame(dl, pos, pos + new Vector2(w, h));
        ImFontPtr f = Font(false, 10);
        ImGuiNET.ImGui.PushFont(f);
        ImGuiNET.ImGui.SetWindowFontScale(Px(10) / f.FontSize);
        float fs = ImGuiNET.ImGui.GetFontSize();
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.FrameBg, 0u);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, 0u);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.FrameBgActive, 0u);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, 0u);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, White);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.TextSelectedBg, WithAlpha(Accent, 0x66));
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(Px(4), Math.Max(0, (h - fs) * 0.5f)));
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        ImGuiNET.ImGui.SetNextItemWidth(w);
        ImGuiNET.ImGui.InputText(id, buffer, (uint)buffer.Length, flags);
        active = ImGuiNET.ImGui.IsItemActive();
        if (active) ImGuiTextFocus.NoteActive(id);   // keys stay out of AC from this frame on
        bool done = ImGuiNET.ImGui.IsItemDeactivatedAfterEdit();
        ImGuiNET.ImGui.PopStyleVar(2);
        ImGuiNET.ImGui.PopStyleColor(6);
        ImGuiNET.ImGui.SetWindowFontScale(1f);
        ImGuiNET.ImGui.PopFont();
        if (active) dl.AddRect(pos, pos + new Vector2(w, h), Accent, Px(2));
        else if (buffer[0] == 0 && hint.Length > 0)
            TextClip(dl, pos.X + Px(5), pos.Y, h, pos.X + w - Px(4), hint, Faint, 10);
        return done;
    }

    public enum Vital { Health, Stamina, Mana }

    internal static uint VitalColor(Vital vital) => vital switch
    {
        Vital.Health => C(0xFFC83A3A), Vital.Stamina => C(0xFFD8B02E), _ => C(0xFF2E7EDC),
    };

    /// <summary>A vitals meter (16 px high): the empty bar, the filled part to <paramref name="frac"/>.</summary>
    public static void Meter(ImDrawListPtr dl, Vector2 pos, float w, Vital vital, float frac)
    {
        float h = Px(16);
        var max = new Vector2(pos.X + w, pos.Y + h);
        dl.AddRectFilled(pos, max, RynthTheme.Inset, Px(2));
        float fx = pos.X + w * Math.Clamp(frac, 0f, 1f);
        if (fx > pos.X) dl.AddRectFilled(pos, new Vector2(fx, max.Y), VitalColor(vital), Px(2));
        dl.AddRect(pos, max, RynthTheme.Border, Px(2));
    }

    /// <summary>The vital's marker left of its meter (25 px square): a dot in the vital's colour.</summary>
    public static void Heart(ImDrawListPtr dl, Vector2 pos, Vital vital)
        => dl.AddCircleFilled(pos + new Vector2(Px(12.5f), Px(12.5f)), Px(6), VitalColor(vital), 16);

    /// <summary>
    /// A scrollbar beside a list (16 px wide, <paramref name="h"/> high): arrows step one row, the thumb
    /// drags, the track pages. Returns the first visible row.
    /// </summary>
    public static int Scrollbar(string id, Vector2 pos, float h, int total, int visible, int first, ref float grab)
    {
        int maxFirst = Math.Max(0, total - visible);
        first = Math.Clamp(first, 0, maxFirst);
        float w = Px(16), arrow = Px(16);
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + new Vector2(w, h), WithAlpha(RynthTheme.Inset, 0xA0), Px(2));
        ImGuiNET.ImGui.PushID(id);
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        if (ImGuiNET.ImGui.InvisibleButton("##up", new Vector2(w, arrow))) first = Math.Max(0, first - 1);
        Icon(dl, PhosphorIcons.CaretUp, pos, new Vector2(w, arrow), ImGuiNET.ImGui.IsItemHovered() ? Accent : Dim);
        var dn = new Vector2(pos.X, pos.Y + h - arrow);
        ImGuiNET.ImGui.SetCursorScreenPos(dn);
        if (ImGuiNET.ImGui.InvisibleButton("##down", new Vector2(w, arrow))) first = Math.Min(maxFirst, first + 1);
        Icon(dl, PhosphorIcons.CaretDown, dn, new Vector2(w, arrow), ImGuiNET.ImGui.IsItemHovered() ? Accent : Dim);

        // Thumb: its height is the visible share of the track, at least 24 px.
        float trackY = pos.Y + arrow, trackH = h - 2 * arrow;
        if (maxFirst > 0 && trackH > Px(24))
        {
            float thumbH = Math.Max(Px(24), trackH * visible / Math.Max(1, total));
            float travel = trackH - thumbH;
            float ty = trackY + travel * first / maxFirst;
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(pos.X, trackY));
            ImGuiNET.ImGui.InvisibleButton("##track", new Vector2(w, trackH));
            bool hot = ImGuiNET.ImGui.IsItemHovered() || ImGuiNET.ImGui.IsItemActive();
            if (ImGuiNET.ImGui.IsItemActivated())
            {
                float my = ImGuiNET.ImGui.GetMousePos().Y;
                if (my >= ty && my <= ty + thumbH) grab = my - ty;
                else { grab = -1; first = Math.Clamp(first + (my < ty ? -visible : visible), 0, maxFirst); }
            }
            if (ImGuiNET.ImGui.IsItemActive() && grab >= 0 && travel > 0)
            {
                float y = ImGuiNET.ImGui.GetMousePos().Y - grab - trackY;
                first = (int)MathF.Round(Math.Clamp(y / travel, 0f, 1f) * maxFirst);
                ty = trackY + travel * first / maxFirst;
            }
            dl.AddRectFilled(new Vector2(pos.X + Px(3), ty), new Vector2(pos.X + w - Px(3), ty + thumbH),
                hot ? Accent : RynthTheme.Border, Px(3));
        }
        ImGuiNET.ImGui.PopID();
        return first;
    }

    /// <summary>Mouse wheel over min..max scrolls the list (one row a notch).</summary>
    public static int Wheel(Vector2 min, Vector2 max, int first, int total, int visible)
    {
        if (!ImGuiNET.ImGui.IsWindowHovered() || !ImGuiNET.ImGui.IsMouseHoveringRect(min, max)) return first;
        float wheel = ImGuiNET.ImGui.GetIO().MouseWheel;
        if (wheel == 0 || ImGuiNET.ImGui.GetIO().KeyCtrl) return first;   // Ctrl+wheel is the text size
        WheelUsed = true;
        return Math.Clamp(first - (int)MathF.Round(wheel * 3), 0, Math.Max(0, total - visible));
    }

    // ── Popup list (one per face) ───────────────────────────────────────

    /// <summary>
    /// A popup list under a drop-down: Open from the drop-down's click, Draw once a frame at the end of the
    /// face's Draw. The picked row is the highlighted one.
    /// </summary>
    internal sealed class Popup
    {
        private readonly string _id;
        private string[] _items = Array.Empty<string>();
        private int _selected = -1, _first;
        private Action<int>? _onPick;
        private Vector2 _pos;
        private float _w;
        private bool _openRequested;
        private float _grab;

        public Popup(string id) => _id = id;

        public bool IsOpen => ImGuiNET.ImGui.IsPopupOpen(_id);

        public void Open(Vector2 below, float w, string[] items, int selected, Action<int> onPick)
        {
            _items = items;
            _selected = selected;
            _onPick = onPick;
            _pos = below;
            _w = w;
            _first = Math.Max(0, selected - 4);
            _openRequested = items.Length > 0;
        }

        public void Draw()
        {
            if (_openRequested)
            {
                _openRequested = false;
                ImGuiNET.ImGui.SetNextWindowPos(_pos);
                ImGuiNET.ImGui.OpenPopup(_id);
            }
            const int MaxRows = 12;
            float rowH = Px(17);
            int rows = Math.Min(MaxRows, Math.Max(1, _items.Length));
            ImGuiNET.ImGui.SetNextWindowSize(new Vector2(_w, rows * rowH + Px(4)));
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, WithAlpha(RynthTheme.Background, 0xF4));
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Accent);
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Px(2), Px(2)));
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, Px(3));
            bool open = ImGuiNET.ImGui.BeginPopup(_id, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            ImGuiNET.ImGui.PopStyleVar(2);
            ImGuiNET.ImGui.PopStyleColor(2);
            if (!open) return;
            try
            {
                var dl = ImGuiNET.ImGui.GetWindowDrawList();
                Vector2 o = ImGuiNET.ImGui.GetCursorScreenPos();
                bool scroll = _items.Length > MaxRows;
                float listW = _w - Px(4) - (scroll ? Px(16) : 0);
                _first = Wheel(o, o + new Vector2(_w, rows * rowH), _first, _items.Length, rows);
                for (int r = 0; r < rows && _first + r < _items.Length; r++)
                {
                    int i = _first + r;
                    var p = new Vector2(o.X, o.Y + r * rowH);
                    ImGuiNET.ImGui.SetCursorScreenPos(p);
                    ImGuiNET.ImGui.PushID(i);
                    bool clicked = ImGuiNET.ImGui.InvisibleButton("##row", new Vector2(listW, rowH));
                    bool hot = ImGuiNET.ImGui.IsItemHovered();
                    ImGuiNET.ImGui.PopID();
                    if (i == _selected) dl.AddRectFilled(p, p + new Vector2(listW, rowH), RynthTheme.Selected, Px(2));
                    else if (hot) dl.AddRectFilled(p, p + new Vector2(listW, rowH), Hover, Px(2));
                    TextClip(dl, p.X + Px(6), p.Y, rowH, p.X + listW - Px(4), _items[i], i == _selected ? Gold : Text, 10);
                    if (clicked)
                    {
                        _onPick?.Invoke(i);
                        ImGuiNET.ImGui.CloseCurrentPopup();
                    }
                }
                if (scroll)
                    _first = Scrollbar("##popsb", new Vector2(o.X + listW, o.Y), rows * rowH, _items.Length, rows, _first, ref _grab);
            }
            finally
            {
                ImGuiNET.ImGui.EndPopup();
            }
        }
    }
}
