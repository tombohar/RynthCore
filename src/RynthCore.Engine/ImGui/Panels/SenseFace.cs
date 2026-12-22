// ============================================================================
//  RynthCore.Engine - ImGui/Panels/SenseFace.cs
//  The Sense panel, our take on Virindi Sense: type a name, and every object
//  the client knows about anywhere (not just in radar range) whose name
//  matches shows up here. Engine only, ImGui only.
//
//    add row   a text box (Enter adds), Exact (2026-11-26: the typed name
//              matches the whole name only), Add, Add selected (the crosshair:
//              the selected object's name, as an exact term), Import (the file
//              icon: Virindi Sense's list, Documents\Decal Plugins\Virindi
//              Sense\patterns.txt), the look buttons, the settings gear, the
//              help mark (2026-11-22)
//    terms     one chip per term: click it to switch it on/off, = switches
//              Exact (lit = whole name only), X removes it; right-click for a
//              menu with the Exact match checkbox; past four rows of chips they
//              scroll in a box (an imported list can be a few hundred names).
//              An empty list offers the import.
//    status    how many matches among how many known objects (or why none)
//    rows      direction arrow (relative to where you face), name, kind,
//              distance, compass point, map coordinates; nearest first; a new
//              match flashes. Click selects it in game, hover for details.
//    gear      a chat line and/or the system beep when a new match appears
//              (both off by default; they work with the panel closed), and
//              Remove all names (two clicks).
//
//  Compact (2026-10-31, the owner: "we should make a small version of it"; in
//  item-counter.lua's spirit): only the match rows, tighter, and docked no
//  frame or background (IImGuiPanel.Bare); clicks go through to the game except
//  over the rows (ClickThrough, worked out from the last frame's rows, as the
//  radar's dots). Each row: arrow, name, distance; the coordinates, then the
//  kind, when the window is wide enough (SenseLayout.Compact). After the first
//  row, two small buttons are always there (faint until the mouse is on the
//  panel; SenseLayout.OtherViews): collapse, and back to the full panel.
//  Collapsed: one line, "Sense: N"; a click on it (or the caret beside it)
//  opens it to compact. The full panel's add row has the compact and collapse
//  buttons. The look is kept in sense.txt
//  (view=...) and set by /rc sense compact on|off, collapse on|off. Moving and
//  resizing are the full panel's (the window keeps its place and size). Popped
//  out, or embedded in the Mini Remote, the frame stays; embedded is always full.
//
//  Data: SenseStore (the list, sense.txt) and UiSources.Sense (the 2 Hz scan on
//  the pump thread, snapshots only; UI/Data/SenseData.cs). This face only reads
//  the published view and the player pose snapshot (for the arrows, per frame)
//  and parks a click's select with AcMainThreadQueue.EnqueueOverlaySelect, the
//  path the Radar and the nameplates use. AC's render thread; no AC calls, no
//  file I/O, no per-frame allocation except a hovered row's tooltip.
// ============================================================================

using System;
using System.Numerics;
using System.Threading;
using ImGuiNET;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.ImGuiBackend.Panels.FaceKit;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed class SenseFace : IImGuiPanel
{
    public const string Title = "Sense";

    /// <summary>Registers the face (engine init) and queues the list's load so alerts work before it opens.</summary>
    public static void Register()
    {
        ImGuiPanelHost.Register(Title,
            new PanelSpec(new Vector2(470, 360), new Vector2(300, 220), EdgeToEdge: true, GripInBody: true),
            () => new SenseFace());
        SenseStore.EnsureLoadQueued();
    }

    /// <summary>Arrows turn with you: 10 Hz idle popped out, 30 Hz while a new match flashes.</summary>
    public int PopOutIdleHz => _flashing ? 30 : 10;

    // ── Layout (px) and palette ──────────────────────────────────────────
    private const float RowH = 20f, ArrowW = 20f, KindW = 58f, DistW = 64f, DirW = 34f, LocW = 116f, ChipH = 20f;
    private const long FlashMs = 2500;

    private static readonly uint Purple = RynthTheme.Argb(0xFFBF4DFF), ChipOff = RynthTheme.Argb(0xFF0E161E);

    private const string HelpText =
        "Sense lists every object the client knows about whose name matches a term on your list, however far away it is.\n\n" +
        "How far: the client only knows what the server has sent it. That is everything in the landblocks it has loaded " +
        "around you (outdoors: your landblock and the ones around it, a few hundred yards, far past the radar), or the whole " +
        "dungeon you are in. Nothing beyond that reaches the client, so no plugin can see it.\n\n" +
        "Terms ignore case. Without * or ? a name only has to contain the term (drake finds Dragon's Isle Drake). " +
        "With them the whole name must match: Drake* starts with Drake, ? is any one letter. " +
        "Exact (the box by Add, or a name's = button): only that whole name matches, so Drake finds Drake but not Drake Hatchling.\n\n" +
        "The distance shows when you and the object are both outdoors (or in surface buildings), or in the same dungeon. " +
        "Otherwise the row says elsewhere and gives the landblock.\n\n" +
        "Click a row to select it in game. Gear: a chat line or a beep when a new match appears.\n" +
        "The crosshair adds the selected monster's or item's exact name. The file icon imports your Virindi Sense list " +
        "(Documents\\Decal Plugins\\Virindi Sense\\patterns.txt).\n" +
        "The arrows-in button (or /rc sense compact on) shows just the matches, without the frame.\n" +
        "/rc sense opens and closes this panel.";

    // ── State ───────────────────────────────────────────────────────────
    private readonly byte[] _input = new byte[SenseStore.MaxTermLength + 1];
    private string _message = "";
    private uint _messageColor;
    private long _messageUntilMs;
    private bool _openSettings;
    private bool _flashing;
    // The add row's Exact box (this session; off, so a typed name matches as before).
    private bool _addExact;
    // The term whose right-click menu is open (by text: the list can change under it).
    private string _menuTerm = "";
    private long _clearArmedUntilMs;

    // Compact / collapsed: the mouse is over what the last frame drew (rows, the line, the
    // buttons), so the window takes input; elsewhere it lets clicks through. A press that began
    // there keeps it until the button is released.
    private bool _hot, _pressHot;

    /// <summary>Compact and collapsed are bare: docked, no frame or background.</summary>
    public bool Bare => SenseStore.Layout != SenseLayoutMode.Full;

    public bool ClickThrough => Bare && !_hot && !_pressHot;

    public void OnShown()
    {
        SenseStore.EnsureLoadQueued();
        UiSources.Sense.Subscribe();
        UiSources.Sense.RequestRefresh();
    }

    public void OnHidden() => UiSources.Sense.Unsubscribe();

    public void Draw()
    {
        SenseLayoutMode layout = SenseStore.Layout;
        if (layout != SenseLayoutMode.Full && !ImGuiPanelHost.DrawingEmbedded)
        {
            DrawSmall(layout);
            return;
        }
        _hot = _pressHot = false;
        DrawFull();
    }

    private void DrawFull()
    {
        TakePendingMessage();
        float w = Begin(out Vector2 origin, out Vector2 size);
        DrawAddRow(w);
        DrawTerms(w);

        SenseView view = UiSources.Sense.Current?.Value ?? SenseView.Empty;
        DrawStatus(view);
        bool showLoc = w - (ArrowW + KindW + DistW + DirW + LocW) >= 110;
        DrawColumnHeader(w, showLoc);

        float bodyH = Math.Max(40, Remaining(origin, size) - GripOverlap());
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, PanelBg);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, 0));
        ImGuiNET.ImGui.BeginChild("##sense_rows", new Vector2(w, bodyH));
        DrawRows(view, showLoc);
        ImGuiNET.ImGui.EndChild();
        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopStyleColor();
        End(origin, size);

        DrawSettingsPopup();
    }

    // ── Add row ─────────────────────────────────────────────────────────

    private void DrawAddRow(float w)
    {
        Vector2 start = ImGuiNET.ImGui.GetCursorScreenPos();
        const float h = 22, iconW = 22;
        string addLabel = PhosphorIcons.Plus + " Add";
        float addW = ButtonWidth(addLabel);
        // Exact (2026-11-26): the next typed name matches the whole name only. A checkbox of its own.
        string exactLabel = (_addExact ? PhosphorIcons.CheckSquare : PhosphorIcons.Square) + " Exact";
        float exactW = ButtonWidth(exactLabel);
        float boxW = Math.Max(60, w - addW - exactW - iconW * 6 - 32);

        bool enter = TextBox("##sense_input", _input, start, boxW,
            PhosphorIcons.MagnifyingGlass + " Name to watch for (* and ? wildcards)", out _,
            ImGuiInputTextFlags.EnterReturnsTrue, h);
        float ex = start.X + boxW + 4;
        if (Button("##sense_add_exact", exactLabel, new Vector2(ex, start.Y), new Vector2(exactW, h), _addExact ? Teal : Mute, BtnFill))
            _addExact = !_addExact;
        SafeImGui.SetItemTooltip(_addExact
            ? "Exact match is on: the name you add matches only that whole name, any case\n(\"Drake\" finds Drake, not Dragon's Isle Drake). Click for names containing it."
            : "Exact match is off: the name you add matches every name containing it\n(\"Drake\" also finds Dragon's Isle Drake). Click so it matches the whole name only.\nEach name's = button switches it later.");
        bool add = Button("##sense_add", addLabel, new Vector2(ex + exactW + 4, start.Y), new Vector2(addW, h), Text, BtnFill,
            enabled: SenseStore.Loaded);
        ImGuiNET.ImGui.SetItemTooltip("Add the name to the watch list (Enter in the box does the same)");
        if (enter || add) AddTerm();

        float gx = ex + exactW + 4 + addW + 4;
        // Add selected (2026-11-22): the selected monster's or item's name onto the list.
        bool haveSel = SenseStore.Loaded && ClientHelperHooks.GetSelectedItemId() != 0;
        if (IconButton("##sense_addsel", PhosphorIcons.Crosshair, new Vector2(gx, start.Y), new Vector2(iconW, h), Text, BtnFill,
                enabled: haveSel))
        {
            bool ok = SenseStore.AddSelected(out string message);
            ShowMessage(message, ok ? Mute : Amber);
        }
        SafeImGui.SetItemTooltip(haveSel
            ? "Add selected: watch for the selected object's exact name (/rc sense addselected;\n/rc sense addselected contains for names containing it)"
            : "Add selected: select a monster or an item in game, then click here to watch for its exact name");
        gx += iconW + 4;
        // Import Virindi Sense's list (Documents\Decal Plugins\Virindi Sense\patterns.txt).
        if (IconButton("##sense_import", PhosphorIcons.FilePlus, new Vector2(gx, start.Y), new Vector2(iconW, h), Text, BtnFill,
                enabled: SenseStore.Loaded))
            ImportVirindiSense();
        SafeImGui.SetItemTooltip(_importTip ??= "Import your Virindi Sense list: its names are added here, switched on\n" +
            "(from " + SenseStore.VirindiSensePath + "; names already here are left alone).\n/rc sense import [file] does the same.");
        gx += iconW + 4;
        // The view switch: compact, then collapsed (one line).
        if (IconButton("##sense_compact", PhosphorIcons.ArrowsInLineVertical, new Vector2(gx, start.Y), new Vector2(iconW, h), Text, BtnFill,
                enabled: SenseStore.Loaded))
            SenseStore.SetLayout(SenseLayoutMode.Compact);
        SafeImGui.SetItemTooltip(SenseLayout.SwitchTip(SenseLayoutMode.Compact));
        gx += iconW + 4;
        if (IconButton("##sense_collapse", PhosphorIcons.CaretUp, new Vector2(gx, start.Y), new Vector2(iconW, h), Text, BtnFill,
                enabled: SenseStore.Loaded))
            SenseStore.SetLayout(SenseLayoutMode.Collapsed);
        SafeImGui.SetItemTooltip(SenseLayout.SwitchTip(SenseLayoutMode.Collapsed));
        gx += iconW + 4;
        if (IconButton("##sense_gear", PhosphorIcons.Gear, new Vector2(gx, start.Y), new Vector2(iconW, h), Text, BtnFill))
            _openSettings = true;
        ImGuiNET.ImGui.SetItemTooltip("Alerts");
        IconButton("##sense_help", PhosphorIcons.Info, new Vector2(gx + iconW + 4, start.Y), new Vector2(iconW, h), Mute, BtnFill);
        if (ImGuiNET.ImGui.IsItemHovered())
        {
            ImGuiNET.ImGui.BeginTooltip();
            ImGuiNET.ImGui.PushTextWrapPos(ImGuiNET.ImGui.GetFontSize() * 30);
            ImGuiNET.ImGui.TextUnformatted(HelpText);
            ImGuiNET.ImGui.PopTextWrapPos();
            ImGuiNET.ImGui.EndTooltip();
        }
        NextLine(start, h + 4);
    }

    private void AddTerm()
    {
        string text = Utf8(_input);
        bool ok = SenseStore.Add(text, out string message, _addExact);
        if (ok) WriteUtf8(_input, "");
        ShowMessage(message, ok ? Mute : Amber);
    }

    private void ShowMessage(string text, uint color, long ms = 3000)
    {
        _message = text;
        _messageColor = color;
        _messageUntilMs = Environment.TickCount64 + ms;
    }

    /// <summary>The import button (and the empty list's): reads the list off this thread; the line shows when it's done.</summary>
    private void ImportVirindiSense()
    {
        ShowMessage("Reading the Virindi Sense list...", Mute);
        SenseStore.ImportVirindiSense(null, (text, ok) => Volatile.Write(ref _pendingMessage, new PendingMessage(text, ok)));
    }

    private sealed record PendingMessage(string Text, bool Ok);

    // Set by the import's background thread, shown by the next frame.
    private PendingMessage? _pendingMessage;

    private void TakePendingMessage()
    {
        PendingMessage? m = Interlocked.Exchange(ref _pendingMessage, null);
        if (m != null) ShowMessage(m.Text, m.Ok ? Mute : Amber, 8000);
    }

    // ── Terms ───────────────────────────────────────────────────────────

    private void DrawTerms(float w)
    {
        if (!SenseStore.Loaded)
        {
            Label("Loading the watch list...", Mute);
            return;
        }
        SensePattern[] terms = SenseStore.Terms;
        if (terms.Length == 0)
        {
            Label("No names yet: type one above and press Enter, or select something and use the crosshair.", Mute);
            // Coming from Virindi Sense: its list in one click (the file icon above does the same).
            Vector2 bp = ImGuiNET.ImGui.GetCursorScreenPos();
            string label = PhosphorIcons.FilePlus + " Import my Virindi Sense list";
            if (Button("##sense_import_empty", label, bp, new Vector2(Math.Min(w, ButtonWidth(label) + 8), 22), Text, BtnFill))
                ImportVirindiSense();
            SafeImGui.SetItemTooltip(_importTip ??= "Import your Virindi Sense list: its names are added here, switched on\n" +
                "(from " + SenseStore.VirindiSensePath + "; names already here are left alone).\n/rc sense import [file] does the same.");
            NextLine(bp, 26);
            return;
        }

        const float iconW = 18, xW = 16 + EqW;   // the = (Exact) and X segments at the chip's end
        float[] textWidths = ChipTextWidths(terms);

        // A long list (an imported one can be a few hundred names) scrolls in a box of a few rows,
        // so the matches below keep their room.
        float needed = ChipsHeight(textWidths, w, iconW, xW);
        bool scroll = needed > MaxChipRows * (ChipH + 4);
        if (scroll)
        {
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, 0));
            ImGuiNET.ImGui.BeginChild("##sense_terms", new Vector2(w, MaxChipRows * (ChipH + 4)));
            w = ImGuiNET.ImGui.GetContentRegionAvail().X;   // the scrollbar's width comes off
        }

        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        ImFontPtr iconFont = ImGuiFonts.Get(UiFont.Ui11);
        Vector2 start = ImGuiNET.ImGui.GetCursorScreenPos();
        float x = start.X, y = start.Y;
        int toggle = -1, remove = -1, exactFlip = -1, menu = -1;
        for (int i = 0; i < terms.Length; i++)
        {
            SensePattern t = terms[i];
            float textW = textWidths[i];
            float chipW = Math.Min(w, iconW + textW + 6 + xW);
            if (x > start.X && x + chipW > start.X + w) { x = start.X; y += ChipH + 4; }
            var p = new Vector2(x, y);
            uint fg = t.Enabled ? Text : Faded(Mute);

            ImGuiNET.ImGui.PushID(i);
            ImGuiNET.ImGui.SetCursorScreenPos(p);
            if (ImGuiNET.ImGui.InvisibleButton("##t", new Vector2(chipW - xW, ChipH))) toggle = i;
            bool hotT = ImGuiNET.ImGui.IsItemHovered();
            if (hotT && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Right)) menu = i;
            if (hotT)
                SafeImGui.SetItemTooltip((t.Enabled
                    ? (t.Exact ? "On: only this exact name matches (any case)." : t.IsGlob ? "On: the whole name must match (wildcards)." : "On: names containing this match.") + " Click to switch off."
                    : "Off. Click to switch on.") + "\nRight-click: Exact match and Remove.");
            // Exact (2026-11-26): = lit when only the whole name matches; click to switch.
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(x + chipW - xW, y));
            if (ImGuiNET.ImGui.InvisibleButton("##eq", new Vector2(EqW, ChipH))) exactFlip = i;
            bool hotE = ImGuiNET.ImGui.IsItemHovered();
            if (hotE && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Right)) menu = i;
            if (hotE)
                SafeImGui.SetItemTooltip(t.Exact
                    ? "Exact match: on. Only the whole name \"" + t.Text + "\" matches (any case).\nClick to match every name containing it."
                    : "Exact match: off. Every name containing \"" + t.Text + "\" matches" + (t.IsGlob ? " its wildcards" : "") + ".\nClick to match only this exact name.");
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(x + chipW - xW + EqW, y));
            if (ImGuiNET.ImGui.InvisibleButton("##x", new Vector2(xW - EqW, ChipH))) remove = i;
            bool hotX = ImGuiNET.ImGui.IsItemHovered();
            if (hotX) ImGuiNET.ImGui.SetItemTooltip("Remove");
            ImGuiNET.ImGui.PopID();

            uint bg = t.Enabled ? BtnFill : ChipOff;
            if (hotT) bg = Lighten(bg);
            dl.AddRectFilled(p, p + new Vector2(chipW, ChipH), bg, 3);
            dl.AddRect(p, p + new Vector2(chipW, ChipH), t.Enabled ? Teal : BtnBord, 3);
            PhosphorIcons.DrawCentered(dl, iconFont, t.Enabled ? PhosphorIcons.CheckSquare : PhosphorIcons.Square,
                p, new Vector2(iconW, ChipH), t.Enabled ? Teal : fg);
            dl.PushClipRect(p, p + new Vector2(chipW - xW, ChipH), true);
            dl.AddText(new Vector2(x + iconW, y + (ChipH - ImGuiNET.ImGui.GetFontSize()) * 0.5f), fg, t.Text);
            dl.PopClipRect();
            // The = mark: lit (teal) for an exact term, faint for the others.
            Vector2 eqAt = new(x + chipW - xW, y);
            if (hotE) dl.AddRectFilled(eqAt + new Vector2(1, 2), eqAt + new Vector2(EqW - 1, ChipH - 2), Lighten(bg), 2);
            float eqTw = ImGuiNET.ImGui.CalcTextSize("=").X;
            dl.AddText(new Vector2(eqAt.X + (EqW - eqTw) * 0.5f, y + (ChipH - ImGuiNET.ImGui.GetFontSize()) * 0.5f),
                t.Exact ? Teal : hotE ? Mute : Faded(Faded(Mute)), "=");
            PhosphorIcons.DrawCentered(dl, iconFont, PhosphorIcons.X, new Vector2(x + chipW - xW + EqW, y), new Vector2(xW - EqW, ChipH),
                hotX ? Red : Faded(Mute));
            x += chipW + 4;
        }
        NextLine(start, y - start.Y + ChipH + 4);
        if (menu >= 0)
        {
            _menuTerm = terms[menu].Text;
            ImGuiNET.ImGui.OpenPopup("##sense_term_menu");
        }
        DrawTermMenu(terms);
        if (scroll)
        {
            ImGuiNET.ImGui.EndChild();
            ImGuiNET.ImGui.PopStyleVar();
            Label($"{terms.Length} names (scroll for more)", Faded(Mute));
        }

        if (exactFlip >= 0)
        {
            bool exact = !terms[exactFlip].Exact;
            SenseStore.SetExact(exactFlip, exact);
            ShowMessage(SenseFile.ExactReply(terms[exactFlip].Text, exact), Mute);
        }
        if (toggle >= 0) SenseStore.SetEnabled(toggle, !terms[toggle].Enabled);
        if (remove >= 0)
        {
            ShowMessage($"Stopped watching for \"{terms[remove].Text}\".", Mute);
            SenseStore.Remove(remove);
        }
    }

    /// <summary>Rows of term chips shown before the chips scroll.</summary>
    private const int MaxChipRows = 4;

    /// <summary>The = (Exact) segment of a chip, before its X.</summary>
    private const float EqW = 14;

    private const string ExactMenuTip =
        "On: only a name that is exactly this matches, any case (Drake finds Drake, not Drake Hatchling).\n" +
        "Off: every name containing it matches (or, with * or ?, the whole name matches them).\n" +
        "The = on the chip switches it too.";

    /// <summary>A chip's right-click menu: the Exact match checkbox, on/off, Remove.</summary>
    private void DrawTermMenu(SensePattern[] terms)
    {
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, ShellBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Text);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.FrameBg, BtnFill);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.CheckMark, Teal);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 8));
        bool open = ImGuiNET.ImGui.BeginPopup("##sense_term_menu");
        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopStyleColor(5);
        if (!open) return;
        try
        {
            int i = SenseFile.IndexOf(terms, _menuTerm);
            if (i < 0) { ImGuiNET.ImGui.CloseCurrentPopup(); return; }
            SensePattern t = terms[i];
            ImGuiNET.ImGui.TextUnformatted(t.Text);
            bool exact = t.Exact;
            if (ImGuiNET.ImGui.Checkbox("Exact match (whole name, any case)", ref exact))
            {
                SenseStore.SetExact(i, exact);
                ShowMessage(SenseFile.ExactReply(t.Text, exact), Mute);
            }
            SafeImGui.SetItemTooltip(ExactMenuTip);
            bool on = t.Enabled;
            if (ImGuiNET.ImGui.Checkbox("Watching", ref on)) SenseStore.SetEnabled(i, on);
            SafeImGui.SetItemTooltip("Off: kept on the list, but not looked for (a click on the chip does the same).");
            ImGuiNET.ImGui.Spacing();
            if (ImGuiNET.ImGui.Button("Remove"))
            {
                ShowMessage($"Stopped watching for \"{t.Text}\".", Mute);
                SenseStore.Remove(i);
                ImGuiNET.ImGui.CloseCurrentPopup();
            }
        }
        finally { ImGuiNET.ImGui.EndPopup(); }
    }

    // The chips' text widths, measured once per list (and text size), not every frame.
    private SensePattern[]? _widthsFor;
    private float _widthsFontSize;
    private float[] _chipTextW = Array.Empty<float>();
    private string? _importTip;

    private float[] ChipTextWidths(SensePattern[] terms)
    {
        float fs = ImGuiNET.ImGui.GetFontSize();
        if (!ReferenceEquals(terms, _widthsFor) || fs != _widthsFontSize)
        {
            var widths = new float[terms.Length];
            for (int i = 0; i < terms.Length; i++) widths[i] = ImGuiNET.ImGui.CalcTextSize(terms[i].Text).X;
            _chipTextW = widths;
            _widthsFor = terms;
            _widthsFontSize = fs;
        }
        return _chipTextW;
    }

    /// <summary>How tall the chips are at width <paramref name="w"/> (the same wrapping as DrawTerms).</summary>
    private static float ChipsHeight(float[] textWidths, float w, float iconW, float xW)
    {
        float x = 0, y = 0;
        foreach (float tw in textWidths)
        {
            float chipW = Math.Min(w, iconW + tw + 6 + xW);
            if (x > 0 && x + chipW > w) { x = 0; y += ChipH + 4; }
            x += chipW + 4;
        }
        return y + ChipH + 4;
    }

    // ── Status and header ───────────────────────────────────────────────

    private void DrawStatus(SenseView view)
    {
        bool msg = _message.Length > 0 && Environment.TickCount64 < _messageUntilMs;
        Label(msg ? _message : view.Status.Length > 0 ? view.Status : "Scanning...", msg ? _messageColor : Mute);
    }

    private static void DrawColumnHeader(float w, bool showLoc)
    {
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float ty = p.Y + 1;
        float nameW = NameWidth(w, showLoc);
        float x = p.X + ArrowW;
        dl.AddText(new Vector2(x, ty), Mute, "Name");
        x += nameW;
        dl.AddText(new Vector2(x, ty), Mute, "Kind");
        x += KindW;
        dl.AddText(new Vector2(x, ty), Mute, "Dist");
        x += DistW;
        dl.AddText(new Vector2(x, ty), Mute, "Dir");
        x += DirW;
        if (showLoc) dl.AddText(new Vector2(x, ty), Mute, "Location");
        ImGuiNET.ImGui.Dummy(new Vector2(w, ImGuiNET.ImGui.GetFontSize() + 2));
        Separator(w);
    }

    private static float NameWidth(float w, bool showLoc) =>
        Math.Max(40, w - ArrowW - KindW - DistW - DirW - (showLoc ? LocW : 0));

    // ── Rows ────────────────────────────────────────────────────────────

    private void DrawRows(SenseView view, bool showLoc)
    {
        float bw = ImGuiNET.ImGui.GetContentRegionAvail().X;
        SenseRow[] rows = view.Rows;
        _flashing = false;
        if (rows.Length == 0)
        {
            Vector2 at = ImGuiNET.ImGui.GetCursorScreenPos() + new Vector2(6, 6);
            ImGuiNET.ImGui.GetWindowDrawList().AddText(at, Faded(Mute),
                SenseStore.AnyEnabled ? "Nothing matching is in the client's range right now." : "Switch a term on to start watching.");
            return;
        }

        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        long now = Environment.TickCount64;
        uint selected = ClientHelperHooks.GetSelectedItemId();
        float heading = PlayerHeading(out bool haveHeading);
        float nameW = NameWidth(bw, showLoc);
        float fontH = ImGuiNET.ImGui.GetFontSize();

        Vector2 start = ImGuiNET.ImGui.GetCursorScreenPos();
        float scroll = ImGuiNET.ImGui.GetScrollY();
        float visible = ImGuiNET.ImGui.GetWindowHeight();
        int first = Math.Max(0, (int)(scroll / RowH) - 1);
        int last = Math.Min(rows.Length, (int)((scroll + visible) / RowH) + 2);
        int clicked = -1, hovered = -1;

        for (int i = first; i < last; i++)
        {
            SenseRow r = rows[i];
            var p = new Vector2(start.X, start.Y + i * RowH);
            ImGuiNET.ImGui.SetCursorScreenPos(p);
            ImGuiNET.ImGui.PushID(i);
            if (ImGuiNET.ImGui.InvisibleButton("##row", new Vector2(bw, RowH))) clicked = i;
            bool hot = ImGuiNET.ImGui.IsItemHovered();
            ImGuiNET.ImGui.PopID();
            if (hot) hovered = i;

            bool isSel = r.Id == selected;
            uint bg = isSel ? Selected : hot ? Lighten(PanelBg) : (i & 1) == 1 ? RowAlt : 0;
            if (bg != 0) dl.AddRectFilled(p, p + new Vector2(bw, RowH), bg);
            if (r.FirstSeenMs != 0)
            {
                long age = now - r.FirstSeenMs;
                if (age >= 0 && age < FlashMs)
                {
                    _flashing = true;
                    float pulse = 0.5f + 0.5f * MathF.Cos(age * 0.0126f);
                    float a = (1f - age / (float)FlashMs) * (0.2f + 0.35f * pulse);
                    dl.AddRectFilled(p, p + new Vector2(bw, RowH), WithAlpha(Amber, a));
                }
            }
            if (isSel) dl.AddRect(p, p + new Vector2(bw, RowH), Teal);

            Vector2 mid = p + new Vector2(ArrowW * 0.5f, RowH * 0.5f);
            if (r.Measured && haveHeading && !float.IsNaN(r.Bearing))
                DrawArrow(dl, mid, r.Bearing - heading, KindColor(r.Kind));
            else if (r.Measured)
                dl.AddCircleFilled(mid, 2.5f, KindColor(r.Kind));
            else
                dl.AddCircle(mid, 3.5f, Faded(Mute), 12, 1.2f);

            float ty = p.Y + (RowH - fontH) * 0.5f;
            uint nameCol = r.Measured ? Text : Mute;
            float x = p.X + ArrowW;
            Cell(dl, r.Name, x, ty, nameW - 4, nameCol);
            x += nameW;
            Cell(dl, SenseSource.KindName(r.Kind), x, ty, KindW - 4, KindColor(r.Kind));
            x += KindW;
            Cell(dl, r.DistanceText, x, ty, DistW - 4, r.Measured ? Text : Faded(Mute));
            x += DistW;
            Cell(dl, r.CompassText, x, ty, DirW - 4, Mute);
            x += DirW;
            if (showLoc) Cell(dl, r.LocationText, x, ty, bw - (x - p.X) - 4, Mute);
        }

        ImGuiNET.ImGui.SetCursorScreenPos(start);
        ImGuiNET.ImGui.Dummy(new Vector2(bw, rows.Length * RowH));

        if (clicked >= 0)
            AcMainThreadQueue.EnqueueOverlaySelect(rows[clicked].Id);
        if (hovered >= 0)
        {
            ImGuiNET.ImGui.BeginTooltip();
            ImGuiNET.ImGui.TextUnformatted(rows[hovered].Tooltip);
            ImGuiNET.ImGui.EndTooltip();
        }
    }

    // ── Compact and collapsed (bare) ────────────────────────────────────

    private static readonly uint Shadow = 0xB0000000;

    /// <summary>
    /// The bare looks: compact (the match rows only) or collapsed ("Sense: N"). Works out
    /// <see cref="_hot"/> for the next frame's <see cref="ClickThrough"/> from what it draws.
    /// </summary>
    private void DrawSmall(SenseLayoutMode layout)
    {
        Vector2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
        Vector2 size = ImGuiNET.ImGui.GetContentRegionAvail();
        bool popped = ImGuiPopOuts.InPopOutFrame;
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui10));
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        try
        {
            SenseView view = UiSources.Sense.Current?.Value ?? SenseView.Empty;
            Vector2 mouse = ImGuiNET.ImGui.GetIO().MousePos;
            bool wasHot = _hot;
            float k = MathF.Max(0.5f, ImGuiNET.ImGui.GetFontSize() / 10f);
            _flashing = false;

            Vector2 drawnMax = layout == SenseLayoutMode.Collapsed || view.Rows.Length == 0
                ? DrawCollapsedLine(origin, view, collapsed: layout == SenseLayoutMode.Collapsed, k)
                : DrawCompactRows(origin, size, view, k);

            // The view switch after the first line, always there (2026-10-31: a control you can
            // see, not one that shows on hover): faint until the mouse is on the panel.
            float bh = MathF.Round(SenseLayout.CompactRowHeight * k), bw = bh + 2;
            Vector2 bp = new(drawnMax.X + 4, origin.Y);
            Vector2 buttonsMax = bp + new Vector2(bw * 2 + 2, bh);
            if (SenseStore.Loaded)
            {
                bool lit = wasHot || popped;
                var dl = ImGuiNET.ImGui.GetWindowDrawList();
                dl.AddRectFilled(bp - new Vector2(2, 0), buttonsMax + new Vector2(2, 0), WithAlpha(ShellBg, lit ? 0.85f : 0.45f), 3);
                (SenseLayoutMode first, SenseLayoutMode second) = SenseLayout.OtherViews(layout);
                ViewButton("##sense_v1", first, bp, new Vector2(bw, bh), lit);
                ViewButton("##sense_v2", second, bp + new Vector2(bw + 2, 0), new Vector2(bw, bh), lit);
            }

            // Hot for the next frame: the mouse over what was drawn or the view switch, or (once hot)
            // the strip out to the buttons.
            bool over = SenseStore.Loaded
                ? SenseLayout.TakesMouse(mouse.X, mouse.Y, origin.X, origin.Y, drawnMax.X, drawnMax.Y, bp.X - 2, buttonsMax.X + 2, buttonsMax.Y, wasHot)
                : SenseLayout.IsHot(mouse.X, mouse.Y, origin.X, origin.Y, drawnMax.X, drawnMax.Y, buttonsMax.X, buttonsMax.Y, wasHot);
            _hot = over;
            bool down = ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left);
            if (!down) _pressHot = false;
            else if (over && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left)) _pressHot = true;
        }
        finally
        {
            ImGuiNET.ImGui.PopStyleVar();
            ImGuiNET.ImGui.PopFont();
        }
        ImGuiNET.ImGui.SetCursorScreenPos(origin);
        ImGuiNET.ImGui.Dummy(new Vector2(1, 1));
    }

    /// <summary>One button of the view switch: to <paramref name="to"/> (its own glyph). <paramref name="lit"/>: full strength.</summary>
    private static void ViewButton(string id, SenseLayoutMode to, Vector2 pos, Vector2 size, bool lit)
    {
        string glyph = to switch
        {
            SenseLayoutMode.Compact => PhosphorIcons.CaretDown,
            SenseLayoutMode.Collapsed => PhosphorIcons.CaretUp,
            _ => PhosphorIcons.ArrowsOutLineVertical,
        };
        if (IconButton(id, glyph, pos, size, lit ? Text : Faded(Text), lit ? BtnFill : WithAlpha(BtnFill, 0.5f), font: UiFont.Ui11))
            SenseStore.SetLayout(to);
        SafeImGui.SetItemTooltip(SenseLayout.SwitchTip(to));
    }

    /// <summary>"Sense: N" (collapsed, or compact with nothing to show). Click opens a collapsed one. Returns its far corner.</summary>
    private Vector2 DrawCollapsedLine(Vector2 origin, SenseView view, bool collapsed, float k)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float rowH = MathF.Round(SenseLayout.CompactRowHeight * k);
        string text = SenseLayout.CollapsedText(view.Rows.Length);
        float tw = ImGuiNET.ImGui.CalcTextSize(text).X;
        float iconW = rowH;
        Vector2 size = new(iconW + tw + 4, rowH);
        ImGuiNET.ImGui.SetCursorScreenPos(origin);
        bool clicked = ImGuiNET.ImGui.InvisibleButton("##sense_line", size);
        bool hot = ImGuiNET.ImGui.IsItemHovered();
        if (hot)
        {
            dl.AddRectFilled(origin, origin + size, WithAlpha(ShellBg, 0.7f), 3);
            ImGuiNET.ImGui.BeginTooltip();
            ImGuiNET.ImGui.TextUnformatted(view.Status.Length > 0 ? view.Status : "Scanning...");
            ImGuiNET.ImGui.TextUnformatted(collapsed ? "Click to show the matches." : "Nothing matching to show.");
            ImGuiNET.ImGui.EndTooltip();
        }
        if (clicked && collapsed) SenseStore.SetLayout(SenseLayoutMode.Compact);

        uint col = view.Rows.Length > 0 ? Amber : Faded(Text);
        PhosphorIcons.DrawCentered(dl, ImGuiFonts.Get(UiFont.Ui11), PhosphorIcons.Binoculars, origin + new Vector2(1, 1), new Vector2(iconW, rowH), Shadow);
        PhosphorIcons.DrawCentered(dl, ImGuiFonts.Get(UiFont.Ui11), PhosphorIcons.Binoculars, origin, new Vector2(iconW, rowH), col);
        ShadowText(dl, new Vector2(origin.X + iconW + 2, origin.Y + (rowH - ImGuiNET.ImGui.GetFontSize()) * 0.5f), view.Rows.Length > 0 ? Text : Faded(Text), text);
        return origin + size;
    }

    /// <summary>The compact rows: arrow, name, distance, then the coordinates and the kind when they fit. Returns the far corner.</summary>
    private Vector2 DrawCompactRows(Vector2 origin, Vector2 size, SenseView view, float k)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        SenseRow[] rows = view.Rows;
        float rowH = MathF.Max(MathF.Round(SenseLayout.CompactRowHeight * k), MathF.Ceiling(ImGuiNET.ImGui.GetFontSize() + 3));
        (int shown, bool more) = SenseLayout.CompactFit(size.Y, rowH, rows.Length);
        SenseCompactColumns cols = SenseLayout.Compact(size.X, k);
        float arrowW = SenseLayout.CompactArrowWidth * k, distW = SenseLayout.CompactDistWidth * k,
            locW = SenseLayout.CompactLocWidth * k, kindW = SenseLayout.CompactKindWidth * k;

        // The name column is as wide as the longest name shown (up to what the layout allows),
        // so the rows end where their text does: past that, clicks reach the game.
        float nameW = 0;
        for (int i = 0; i < shown; i++) nameW = MathF.Max(nameW, ImGuiNET.ImGui.CalcTextSize(rows[i].Name).X);
        nameW = MathF.Min(nameW + 8, cols.NameWidth);
        float used = arrowW + nameW + distW + (cols.Location ? locW : 0) + (cols.Kind ? kindW : 0);

        long now = Environment.TickCount64;
        uint selected = ClientHelperHooks.GetSelectedItemId();
        float heading = PlayerHeading(out bool haveHeading);
        float fontH = ImGuiNET.ImGui.GetFontSize();
        int clicked = -1, hovered = -1;
        for (int i = 0; i < shown; i++)
        {
            SenseRow r = rows[i];
            var p = new Vector2(origin.X, origin.Y + i * rowH);
            ImGuiNET.ImGui.SetCursorScreenPos(p);
            ImGuiNET.ImGui.PushID(i);
            if (ImGuiNET.ImGui.InvisibleButton("##crow", new Vector2(used, rowH))) clicked = i;
            bool hot = ImGuiNET.ImGui.IsItemHovered();
            ImGuiNET.ImGui.PopID();
            if (hot) hovered = i;

            bool isSel = r.Id == selected;
            if (hot) dl.AddRectFilled(p, p + new Vector2(used, rowH), WithAlpha(ShellBg, 0.7f), 2);
            if (r.FirstSeenMs != 0)
            {
                long age = now - r.FirstSeenMs;
                if (age >= 0 && age < FlashMs)
                {
                    _flashing = true;
                    float pulse = 0.5f + 0.5f * MathF.Cos(age * 0.0126f);
                    float a = (1f - age / (float)FlashMs) * (0.2f + 0.35f * pulse);
                    dl.AddRectFilled(p, p + new Vector2(used, rowH), WithAlpha(Amber, a), 2);
                }
            }
            if (isSel) dl.AddRect(p, p + new Vector2(used, rowH), Teal, 2);

            Vector2 mid = p + new Vector2(arrowW * 0.5f, rowH * 0.5f);
            uint kc = KindColor(r.Kind);
            if (r.Measured && haveHeading && !float.IsNaN(r.Bearing))
            {
                DrawArrow(dl, mid + new Vector2(1, 1), r.Bearing - heading, Shadow);
                DrawArrow(dl, mid, r.Bearing - heading, kc);
            }
            else if (r.Measured)
                dl.AddCircleFilled(mid, 2.5f, kc);
            else
                dl.AddCircle(mid, 3.5f, Faded(Mute), 12, 1.2f);

            float ty = p.Y + (rowH - fontH) * 0.5f;
            float x = p.X + arrowW;
            ShadowCell(dl, r.Name, x, ty, nameW - 4, r.Measured ? Text : Mute);
            x += nameW;
            ShadowCell(dl, r.DistanceText, x, ty, distW - 4, r.Measured ? Text : Faded(Text));
            x += distW;
            if (cols.Location) { ShadowCell(dl, r.LocationText, x, ty, locW - 4, Mute); x += locW; }
            if (cols.Kind) ShadowCell(dl, SenseSource.KindName(r.Kind), x, ty, kindW - 4, kc);
        }
        int slots = shown;
        if (more)
        {
            // Rows that don't fit (the window keeps the full panel's size): how many, in the last slot.
            var p = new Vector2(origin.X, origin.Y + shown * rowH);
            ImGuiNET.ImGui.SetCursorScreenPos(p);
            ImGuiNET.ImGui.InvisibleButton("##cmore", new Vector2(used, rowH));
            ImGuiNET.ImGui.SetItemTooltip("More matches than fit: make the panel taller in its full view (/rc sense compact off).");
            ShadowText(dl, new Vector2(p.X + arrowW, p.Y + (rowH - fontH) * 0.5f), Mute, SenseLayout.MoreText(rows.Length - shown));
            slots++;
        }

        if (clicked >= 0)
            AcMainThreadQueue.EnqueueOverlaySelect(rows[clicked].Id);
        if (hovered >= 0)
        {
            ImGuiNET.ImGui.BeginTooltip();
            ImGuiNET.ImGui.TextUnformatted(rows[hovered].Tooltip);
            ImGuiNET.ImGui.EndTooltip();
        }
        return origin + new Vector2(used, slots * rowH);
    }

    private static void ShadowText(ImDrawListPtr dl, Vector2 at, uint color, string text)
    {
        if (text.Length == 0) return;
        dl.AddText(at + new Vector2(1, 1), Shadow, text);
        dl.AddText(at, color, text);
    }

    private static void ShadowCell(ImDrawListPtr dl, string text, float x, float y, float width, uint color)
    {
        if (text.Length == 0 || width <= 0) return;
        dl.PushClipRect(new Vector2(x, y - 2), new Vector2(x + width, y + 40), true);
        ShadowText(dl, new Vector2(x, y), color, text);
        dl.PopClipRect();
    }

    private static void Cell(ImDrawListPtr dl, string text, float x, float y, float width, uint color)
    {
        if (text.Length == 0 || width <= 0) return;
        dl.PushClipRect(new Vector2(x, y - 2), new Vector2(x + width, y + 40), true);
        dl.AddText(new Vector2(x, y), color, text);
        dl.PopClipRect();
    }

    /// <summary>
    /// An arrow pointing <paramref name="degrees"/> clockwise from straight up
    /// (up = the way you face).
    /// </summary>
    private static void DrawArrow(ImDrawListPtr dl, Vector2 c, float degrees, uint color)
    {
        float rad = degrees * (MathF.PI / 180f);
        float s = MathF.Sin(rad), co = MathF.Cos(rad);
        Vector2 tip = Rot(c, 0, -6.5f, s, co), left = Rot(c, -4.5f, 5f, s, co),
            notch = Rot(c, 0, 2.5f, s, co), right = Rot(c, 4.5f, 5f, s, co);
        dl.AddTriangleFilled(tip, left, notch, color);
        dl.AddTriangleFilled(tip, notch, right, color);
    }

    private static Vector2 Rot(Vector2 c, float x, float y, float s, float co) =>
        new(c.X + x * co - y * s, c.Y + x * s + y * co);

    /// <summary>Your compass heading this frame from the pose snapshot's quaternion; no AC call.</summary>
    private static float PlayerHeading(out bool ok)
    {
        ok = PlayerPhysicsHooks.TryGetPlayerCompassSnapshot(out float heading);
        return heading;
    }

    private static uint KindColor(SenseKind kind) => kind switch
    {
        SenseKind.Monster => Red,
        SenseKind.Npc => Amber,
        SenseKind.Player => Green,
        SenseKind.Portal => Purple,
        SenseKind.Corpse => Mute,
        _ => Teal,
    };

    private static uint WithAlpha(uint abgr, float a) =>
        (abgr & 0x00FFFFFF) | ((uint)Math.Clamp((int)(a * 255f), 0, 255) << 24);

    // ── Settings (gear) ─────────────────────────────────────────────────

    private void DrawSettingsPopup()
    {
        if (_openSettings)
        {
            _openSettings = false;
            ImGuiNET.ImGui.OpenPopup("##sense_settings");
        }
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, ShellBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Text);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.FrameBg, BtnFill);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.CheckMark, Teal);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 8));
        bool open = ImGuiNET.ImGui.BeginPopup("##sense_settings");
        ImGuiNET.ImGui.PopStyleVar();
        ImGuiNET.ImGui.PopStyleColor(5);
        if (!open) return;

        Label("When a new match appears:", Mute);
        bool chat = SenseStore.AlertChat, beep = SenseStore.AlertBeep;
        if (ImGuiNET.ImGui.Checkbox("Chat line", ref chat))
            SenseStore.SetAlerts(chat, beep);
        ImGuiNET.ImGui.SetItemTooltip("A line in chat such as: Sense: Dragon's Isle Drake 140 yd NE\n" +
            "(at most three at once; the same object again only after two minutes).");
        if (ImGuiNET.ImGui.Checkbox("System beep", ref beep))
            SenseStore.SetAlerts(chat, beep);
        ImGuiNET.ImGui.SetItemTooltip("Windows' default sound, at most every 3 seconds.");
        Label("Alerts keep working with the panel closed.", Faded(Mute));
        Label(SenseStore.FolderOverride == null
            ? "Saved in %LocalAppData%\\RynthCore\\sense.txt"
            : "Saved in %LocalAppData%\\RynthCore\\rynth-host\\sense.txt", Faded(Mute));

        // Remove every name (an imported list is long to take apart chip by chip): two clicks.
        int count = SenseStore.Terms.Length;
        if (count > 0)
        {
            ImGuiNET.ImGui.Spacing();
            bool armed = _clearArmedUntilMs > Environment.TickCount64;
            if (ImGuiNET.ImGui.Button(armed ? $"Click again to remove all {count}" : "Remove all names"))
            {
                if (armed)
                {
                    SenseStore.Clear();
                    _clearArmedUntilMs = 0;
                    ShowMessage($"Removed all {count} names.", Mute);
                }
                else _clearArmedUntilMs = Environment.TickCount64 + 4000;
            }
            ImGuiNET.ImGui.SetItemTooltip("Empties the watch list (asks once more first).");
        }
        ImGuiNET.ImGui.EndPopup();
    }
}
