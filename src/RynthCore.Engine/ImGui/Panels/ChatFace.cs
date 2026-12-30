// ============================================================================
//  RynthCore.Engine - ImGui/Panels/ChatFace.cs
//  ImGui face of RynthChat's main window (docked or popped out; the old
//  Avalonia face is UI/Panels/RynthChatPanel.cs): channel and custom tabs with
//  unread counts (right-click a tab: mark read, rename, delete, open in a new
//  window), Filters (the ChatFilters rule editor), the settings gear (with a
//  colour per kind of line under "Line colours", ChatLineColors), the New chat
//  window button, search, the coloured scrollback, and the input line with
//  the chat target's button (retail's talk focus menu, ChatTalkTargets) on its
//  left, and Tell and the panel's resize grip on its right.
//
//  The scrollback, its menus and the unread counts are a ChatView (ChatView.cs,
//  2026-11-09), shared with the extra chat windows (ChatWindowFace.cs, "Chat 2"
//  to "Chat 7"), each of which has its own view and tab. This window shows
//  ChatModel's current tab, as before; the settings and the input line are
//  this window's only.
//
//  The input line belongs to ChatModel (UI/Data/ChatData.cs): Win32Backend
//  turns the chat keys into ChatModel edits on AC's thread, which is also
//  this face's thread. Clicking the box starts typing, like Enter. While
//  typing, Ctrl+V pastes and Ctrl+C / Ctrl+X copy / cut the whole line;
//  /r and /rt reply and retell (TellMemory). The extra windows have no input
//  line: there is one chat entry (Enter, the typed line, the Tell button), and
//  it stays here.
//
//  Minimal mode (2026-11-28, the gear's "Minimal mode", ChatMinimalTop and
//  UI/Data/ChatMinimal.cs): the top (tabs or channel button, search, the
//  buttons, the drawer's tab, and the host's header and frame) isn't drawn
//  unless Ctrl is held, so only the lines and the input line show. Its room
//  is kept (laid out, not drawn), so the lines don't move when Ctrl is pressed
//  or let go.
//
//  The panel has no strip under the body for the resize grip (PanelSpec.
//  GripInBody): the input row stops short of the bottom-right corner by
//  ImGuiPanelHost.BodyGripReserve and the host draws the grip there.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.ImGuiBackend.Panels.FaceKit;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed class ChatFace : IImGuiPanel
{
    public const string Title = "Chat";

    // The channel tabs live in a drawer on the window's left edge (2026-10-09: the wrapped
    // tab rows took too much room), the way the dashboard's ranges do; "Tabs across the
    // top" (ChatModel.TabsAcross, 2026-10-20) puts the row back for those who want it.
    private readonly ChannelsDrawer _channels;
    private readonly DashboardDrawers _drawers;
    private readonly ChatView _view;

    /// <summary>/rc ui channels: the channels drawer opens or closes on the next draw, as its button does.</summary>
    public static volatile bool ToggleChannelsRequested;

    public ChatFace()
    {
        _channels = new ChannelsDrawer(this);
        _drawers = new DashboardDrawers("##chat_drawers", _channels);
        _view = new ChatView(Title, isMain: true, ChatModel.CurrentTab, ChatModel.SelectTab);
    }

    /// <summary>The window spec, shared with the extra chat windows (ChatWindowFace).</summary>
    internal static PanelSpec Spec => new(new Vector2(460, 300), new Vector2(260, 140), Background: 0, EdgeToEdge: true, GripInBody: true);

    public static void Register() => ImGuiPanelHost.Register(Title, Spec, () => new ChatFace());

    private static readonly uint InputActive = RynthTheme.Argb(0xFFFFD700), TellBg = RynthTheme.Argb(0xFF0E2E3A);
    private static uint TabActive => RynthTheme.AccentFill;
    private static uint InputBg => RynthTheme.BoxBg;
    private static uint InputBorder => RynthTheme.AccentFill;

    private readonly byte[] _mentionWords = new byte[256];
    private float _inputScroll;

    private bool _openSettings;
    /// <summary>The chat target button was clicked: open its menu above it (at _targetsAt).</summary>
    private bool _openTargets;
    private Vector2 _targetsAt;
    /// <summary>The Line colours button was clicked: open its popup (2026-12-02).</summary>
    private bool _openColours;
    /// <summary>A line colour changed and isn't saved yet (saved once the picker is let go).</summary>
    private bool _coloursDirty;
    /// <summary>The Chat history slider's value while it's held (0: not held).</summary>
    private int _historyEdit;
    /// <summary>The Player chat history slider's value while it's held (0: not held).</summary>
    private int _playerHistoryEdit;

    public bool ClickThrough => (ChatModel.CtrlGatedClickThrough && !ImGuiNET.ImGui.GetIO().KeyCtrl && !OverTargetButton()) || _top.ClickThrough;

    // The chat target button takes its click without Ctrl, click-through or not (asked for in #rynthsuite 2026-12-22).
    private Vector2 _targetMin, _targetMax;
    private bool _overTarget;

    /// <summary>The mouse is on the chat target button (as last drawn). A press keeps what it began with, so a drag from the game over it stays the game's.</summary>
    private bool OverTargetButton()
    {
        if (!ImGuiNET.ImGui.IsAnyMouseDown())
            _overTarget = ChatTalkTargets.OverButton(ImGuiNET.ImGui.GetIO().MousePos, _targetMin, _targetMax);
        return _overTarget;
    }

    // Minimal mode (ChatMinimalTop): no top unless Ctrl is held; the lines and the input line stay.
    private readonly ChatMinimalTop _top = new(Title);
    public bool HideTop() => _top.Evaluate();
    public bool TopFollowsCtrl => ChatModel.IsMinimal(Title);

    /// <summary>New lines arrive a few times a second at most; popped out and idle, 5 Hz is plenty.</summary>
    public int PopOutIdleHz => 5;
    public bool ShowsChatTyping => true;

    public void OnShown()
    {
        ChatModel.EnsureSettingsLoaded();
        UiSources.Chat.Subscribe();
        UiSources.Chat.RequestRefresh();
        ChatModel.SetShown(true);
        _view.OnShown();
    }

    public void OnHidden()
    {
        ChatModel.SetShown(false);
        UiSources.Chat.Unsubscribe();
        _view.OnHidden();
    }

    public void Draw()
    {
        Vector2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
        Vector2 size = ImGuiNET.ImGui.GetContentRegionAvail();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        uint bg = RynthTheme.Argb(((uint)Math.Clamp(ChatModel.BackgroundAlpha, 0, 255) << 24) | 0x0A121A);
        // The top: the tabs (or the channel button), search and the buttons. In Minimal mode without
        // Ctrl (ChatMinimalTop) it is laid out but not drawn, so the lines start where they always do,
        // and the background starts at the lines (drawn below, once the top's height is known).
        bool draw = !_top.Hidden;
        if (draw) dl.AddRectFilled(origin, origin + size, bg, 4);
        ImGuiNET.ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui10));
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 4));
        float x0 = origin.X + 4, w = size.X - 8;

        var snap = UiSources.Chat.Current;
        ChatLine[] lines = snap?.Value ?? Array.Empty<ChatLine>();
        string tab = _view.BeginFrame(lines, snap?.Version ?? -1);

        bool across = ChatModel.TabsAcross;
        float y;
        if (across)
        {
            y = DrawTabStrip(new Vector2(x0, origin.Y + 4), w, draw);
            if (draw) _view.DrawSearch(new Vector2(x0, y), w);
            y += 26;
        }
        else y = DrawHeader(new Vector2(x0, origin.Y + 4), w, draw);
        _top.NoteLines(origin.X, origin.X + size.X, y - 4);   // where a hidden top ends
        if (!draw) dl.AddRectFilled(new Vector2(origin.X, y - 4), origin + size, bg, 4);

        _view.SyncLines(snap, lines, tab);

        // Scrollback, then the input row along the bottom; the grip takes its
        // bottom-right corner (ImGuiPanelHost.BodyGripReserve).
        const float inputH = 22, bottomPad = 2;
        float reserve = ImGuiPanelHost.BodyGripReserve;
        float inputY = origin.Y + size.Y - bottomPad - inputH;
        float listH = Math.Max(20, inputY - 4 - y);
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(x0, y));
        _view.DrawLines(new Vector2(w, listH));
        float inputRight = reserve > 0 ? origin.X + size.X - reserve - 3 : x0 + w;
        DrawInput(new Vector2(x0, inputY), inputRight - x0, inputH);

        ImGuiNET.ImGui.PopStyleVar();
        DrawPopups();
        ImGuiNET.ImGui.PopFont();
        // Last: its own window, placed against this one. Its tab on the edge is part of the top's
        // chrome: with the top hidden (Minimal mode, no Ctrl) it isn't drawn, open or not.
        if (!across && draw) _drawers.Draw();
    }

    // ── Tabs ─────────────────────────────────────────────────────────────

    /// <summary>
    /// The buttons at the right of the top row: the gear, Filters, Line colours and New chat
    /// window, right to left. Returns the x left of them.
    /// </summary>
    private float DrawRightButtons(Vector2 start, float w, float h, bool draw = true)
    {
        const float gearW = 22, filtW = 22, colW = 22, winW = 22, gap = 3;
        float right = start.X + w;
        float filtX = right - gearW - gap - filtW, colX = filtX - gap - colW, winX = colX - gap - winW;
        if (!draw) return winX;   // laid out only (a hidden top)
        if (IconButton("##chat_gear", PhosphorIcons.Gear, new Vector2(right - gearW, start.Y), new Vector2(gearW, h), Text, BtnFill))
            _openSettings = true;
        ImGuiNET.ImGui.SetItemTooltip("Chat settings");
        if (IconButton("##chat_filters", PhosphorIcons.Funnel, new Vector2(filtX, start.Y), new Vector2(filtW, h), Text, BtnFill))
            PanelRouter.Toggle("ChatFilters");
        ImGuiNET.ImGui.SetItemTooltip("Filters: move, copy or hide lines by regex, and colour them");
        // Line colours (2026-12-02): its own button and popup. Inside the gear menu it opened at the
        // bottom of a long menu and ran off the screen.
        if (IconButton("##chat_colours", PhosphorIcons.Drop, new Vector2(colX, start.Y), new Vector2(colW, h), Text, BtnFill))
            _openColours = true;
        ImGuiNET.ImGui.SetItemTooltip("Line colours: a colour for each kind of line (say, tells, NPC tells, channels...)");
        _view.DrawNewWindowButton("##chat_newwin_btn", new Vector2(winX, start.Y), new Vector2(winW, h));
        return winX;
    }

    /// <summary>
    /// One row: the channel button (current tab, unread elsewhere; it opens the channels
    /// drawer, or a list when popped out), search, New chat window, Filters and the gear.
    /// Returns the y below it. <paramref name="draw"/> false: only the y (a hidden top).
    /// </summary>
    private float DrawHeader(Vector2 start, float w, bool draw)
    {
        const float h = 22;
        if (!draw) return start.Y + h + 4;
        float buttonsX = DrawRightButtons(start, w, h);

        bool drawerOpen = _drawers.IsOpen(_channels);
        if (_view.DrawTabButton("##chat_channel", start, w * 0.45f, h, drawerOpen))
        {
            if (ImGuiPopOuts.InPopOutFrame) _view.OpenTabsPopup();   // no drawer beside a popped-out window
            else _drawers.Toggle(_channels);
        }
        if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right)) _view.OpenTabMenu(ChatModel.CurrentTab());

        // Search fills the rest.
        float sx = start.X + _view.LastTabButtonWidth + 4, sw = buttonsX - 4 - sx;
        if (sw > 40) _view.DrawSearch(new Vector2(sx, start.Y), sw);
        return start.Y + h + 4;
    }

    /// <summary>
    /// "Tabs across the top" (ChatModel.TabsAcross): every tab in a row that wraps left of
    /// the buttons, as before the drawer; right-click a tab to rename, delete or open it in a
    /// new window, + adds one. Returns the y below the strip. <paramref name="draw"/> false: the
    /// same layout (the same wrapping), nothing drawn, so a hidden top keeps the lines where they are.
    /// </summary>
    private float DrawTabStrip(Vector2 start, float w, bool draw)
    {
        const float h = 20;
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float stripRight = DrawRightButtons(start, w, h, draw) - 5;
        float x = start.X, y = start.Y;
        string current = ChatModel.CurrentTab();
        var unreadAll = _view.Unread;
        foreach (string tab in ChatModel.AllTabs())
        {
            bool active = string.Equals(tab, current, StringComparison.OrdinalIgnoreCase);
            unreadAll.TryGetValue(tab, out var unread);
            string? badge = !active && unread.Count > 0 ? (unread.Count > 99 ? "99+" : unread.Count.ToString()) : null;
            float badgeW = badge != null ? ChatView.BadgeWidth(badge) : 0;
            float textW = ImGuiNET.ImGui.CalcTextSize(tab).X;
            float bw = textW + 12 + (badge != null ? badgeW + 3 : 0);
            if (x > start.X && x + bw > stripRight) { x = start.X; y += h + 2; }
            if (!draw) { x += bw + 2; continue; }
            ImGuiNET.ImGui.PushID(tab);
            var p = new Vector2(x, y);
            if (Button("##tab", "", p, new Vector2(bw, h), Text, active ? TabActive : BtnFill))
                ChatModel.SelectTab(tab);
            if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right)) _view.OpenTabMenu(tab);
            if (unread.Mention && !active) ImGuiNET.ImGui.SetItemTooltip("Someone mentioned you here");
            else ImGuiNET.ImGui.SetItemTooltip(ChatModel.IsBaseTab(tab)
                ? "Right-click: open in a new window"
                : "Right-click to rename, delete or open this tab in a new window");
            dl.AddText(new Vector2(x + 6, y + (h - ImGuiNET.ImGui.GetFontSize()) * 0.5f), Text, tab);
            if (badge != null) ChatView.DrawBadge(dl, new Vector2(x + 6 + textW + 3, y + 4), badgeW, h - 8, badge, unread.Mention);
            ImGuiNET.ImGui.PopID();
            x += bw + 2;
        }
        if (x > start.X && x + 18 > stripRight) { x = start.X; y += h + 2; }
        if (!draw) return y + h + 4;
        if (IconButton("##chat_addtab", PhosphorIcons.Plus, new Vector2(x, y), new Vector2(18, h), ChatView.TabAdd, BtnFill, font: UiFont.Ui11))
            _view.OpenNewTab();
        ImGuiNET.ImGui.SetItemTooltip("New tab (fill it with a rule: right-click a line, or Filters)");
        return y + h + 4;
    }

    /// <summary>
    /// The channel rows (the drawer's panel; the popped-out list draws its own): each tab with
    /// its unread count, the current one highlighted; click picks it, right-click its menu
    /// (open in a new window; rename or delete a created tab); "+ New tab" at the end.
    /// </summary>
    private void DrawChannelRows(Vector2 start, float w, float rowH)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        string current = ChatModel.CurrentTab();
        var unreadAll = _view.Unread;
        float y = start.Y;
        foreach (string tab in ChatModel.AllTabs())
        {
            bool active = string.Equals(tab, current, StringComparison.OrdinalIgnoreCase);
            unreadAll.TryGetValue(tab, out var unread);
            string? badge = !active && unread.Count > 0 ? (unread.Count > 99 ? "99+" : unread.Count.ToString()) : null;
            ImGuiNET.ImGui.PushID(tab);
            var p = new Vector2(start.X, y);
            if (Button("##row", "", p, new Vector2(w, rowH), Text, active ? TabActive : BtnFill))
                ChatModel.SelectTab(tab);
            if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right)) _view.OpenTabMenu(tab);
            if (unread.Mention && !active) ImGuiNET.ImGui.SetItemTooltip("Someone mentioned you here");
            else ImGuiNET.ImGui.SetItemTooltip(ChatModel.IsBaseTab(tab)
                ? "Right-click: open in a new window"
                : "Right-click to rename, delete or open this tab in a new window");
            float badgeW = badge != null ? ChatView.BadgeWidth(badge) : 0;
            float ty = y + (rowH - ImGuiNET.ImGui.GetFontSize()) * 0.5f;
            dl.PushClipRect(p, p + new Vector2(w - (badge != null ? badgeW + 8 : 0), rowH), true);
            dl.AddText(new Vector2(p.X + 6, ty), active ? Teal : Text, tab);
            dl.PopClipRect();
            if (badge != null) ChatView.DrawBadge(dl, new Vector2(p.X + w - badgeW - 4, y + 3), badgeW, rowH - 6, badge, unread.Mention);
            ImGuiNET.ImGui.PopID();
            y += rowH + 2;
        }
        if (Button("##chat_addtab", PhosphorIcons.Plus + " New tab", new Vector2(start.X, y), new Vector2(w, rowH), ChatView.TabAdd, BtnFill))
            _view.OpenNewTab();
        ImGuiNET.ImGui.SetItemTooltip("New tab (fill it with a rule: right-click a line, or Filters)");
    }

    /// <summary>The channels drawer on the chat window's left edge (DashboardDrawers' mechanics).</summary>
    private sealed class ChannelsDrawer : DashboardDrawer
    {
        // The chat window often sits against the screen's left edge: the channels then open on its right.
        public override bool FlipsWhenNoRoom => true;

        private const float RowH = 20;
        private static bool s_open;   // this session only
        private readonly ChatFace _face;

        public ChannelsDrawer(ChatFace face) => _face = face;

        public override string Key => "chat_channels";
        public override string Icon => PhosphorIcons.ChatCircleText;
        public override string Name => "channels";
        public override string TabTooltip(bool right) => "Channels: every tab, with what's unread";
        public override float Width(float k) => 150 * k;
        public override float Height(float k) =>
            (2 * Pad + TitleH + 4) * k + (ChatModel.AllTabs().Length + 1) * (RowH + 2) * k;
        public override bool SavedOpen => s_open;
        public override void SaveOpen(bool open) => s_open = open;

        public override void DrawPanel(Vector2 origin, float width, float height, float k)
        {
            float y = PanelFrame(origin, width, height, k, Icon, "CHANNELS", null, "Hide the channels");
            _face.DrawChannelRows(new Vector2(origin.X + Pad * k, y), width - 2 * Pad * k, RowH * k);
        }
    }

    // ── Input ────────────────────────────────────────────────────────────

    private void DrawInput(Vector2 p, float w, float h)
    {
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        // The chat target, left of the box as in the client; lit while it isn't Chat to All.
        TalkTarget target = ChatModel.TalkTarget;
        string targetLabel = ChatTalkTargets.ShortLabel(target) + " " + PhosphorIcons.CaretDown;
        float targetW = ButtonWidth(targetLabel);
        if (Button("##chat_target", targetLabel, p, new Vector2(targetW, h), target == TalkTarget.All ? Text : Amber, TellBg))
        {
            _openTargets = true;
            _targetsAt = p;
        }
        if (ImGuiNET.ImGui.IsItemHovered())
            ImGuiNET.ImGui.SetTooltip(TargetTip(target));
        _targetMin = p;
        _targetMax = p + new Vector2(targetW, h);
        p.X += targetW + 4;
        w -= targetW + 4;

        float tellW = ButtonWidth("Tell");
        float boxW = Math.Max(20, w - tellW - 4);
        bool typing = Win32Backend.ChatCaptureActive;

        ImGuiNET.ImGui.SetCursorScreenPos(p);
        if (ImGuiNET.ImGui.InvisibleButton("##chat_input", new Vector2(boxW, h)))
            ChatModel.BeginTyping();
        if (!typing && ChatHooks.RynthChatOwnsChat) ImGuiNET.ImGui.SetItemTooltip("Click or press Enter to chat (Ctrl+V pastes, Ctrl+A selects all; /r replies, /rt retells;\n/me, /e, *wave* and /wave emote, @ and / commands work as in the game's chat)");
        dl.AddRectFilled(p, p + new Vector2(boxW, h), InputBg, 3);
        dl.AddRect(p, p + new Vector2(boxW, h), typing ? InputActive : InputBorder, 3);

        ChatInputLine line = ChatModel.InputLine;
        string text = line.Text;
        float fh = ImGuiNET.ImGui.GetFontSize();
        float ty = p.Y + (h - fh) * 0.5f;
        dl.PushClipRect(p + new Vector2(2, 1), p + new Vector2(boxW - 2, h - 1), true);
        if (text.Length == 0 && !typing)
        {
            _inputScroll = 0;
            dl.AddText(new Vector2(p.X + 5, ty), Faded(Mute), ChatModel.InputHint ?? "Press Enter to chat…");
        }
        else
        {
            int cursor = Math.Clamp(line.Cursor, 0, text.Length);
            float caretX = cursor == 0 ? 0 : ImGuiNET.ImGui.CalcTextSize(text[..cursor]).X;
            float room = boxW - 12;
            if (caretX - _inputScroll > room) _inputScroll = caretX - room;
            if (caretX < _inputScroll) _inputScroll = caretX;
            float tx = p.X + 5 - _inputScroll;
            // The selected range (Ctrl+A, or Shift with a caret key: report R-20261208-173730-db55)
            // shows behind its glyphs in the chat's selection colour; the next key typed replaces it.
            if (typing && line.HasSelection)
            {
                int s0 = line.SelectionStart, s1 = line.SelectionEnd;
                float x0 = s0 == 0 ? 0 : ImGuiNET.ImGui.CalcTextSize(text[..s0]).X;
                float x1 = ImGuiNET.ImGui.CalcTextSize(text[..s1]).X;
                dl.AddRectFilled(new Vector2(tx + x0 - (s0 == 0 ? 1 : 0), ty),
                    new Vector2(tx + x1 + (s1 == text.Length ? 1 : 0), ty + fh), ChatView.SelBg);
            }
            dl.AddText(new Vector2(tx, ty), Text, text);
            if (typing && ImGuiNET.ImGui.GetTime() % 1.0 < 0.6)
                dl.AddLine(new Vector2(tx + caretX, ty), new Vector2(tx + caretX, ty + fh), Text);
        }
        dl.PopClipRect();

        if (Button("##chat_tell", "Tell", new Vector2(p.X + boxW + 4, p.Y), new Vector2(tellW, h), Text, TellBg))
            Win32Backend.RequestTellSelected();
        ImGuiNET.ImGui.SetItemTooltip("Select an NPC or player in the game, then click to start /tell <name>, — or type /tell and press Enter.");
    }

    private static string TargetTip(TalkTarget target)
    {
        string to = target == TalkTarget.Selected && ChatModel.TalkState.SelectedName is { Length: > 0 } name
            ? $"Tell to Selected ({name})" : ChatTalkTargets.Label(target);
        string tip = $"Chat target: {to}\nLines you type here without a command go to it. Click to change.";
        return ChatHooks.RynthChatOwnsChat ? tip : tip + "\nThe game's own chat box is showing: it has its own target.";
    }

    /// <summary>The chat target menu, two columns as the client's. What can't be used now is greyed.</summary>
    private void DrawTargetsPopup()
    {
        LimitPopupHeight();
        ImGuiNET.ImGui.SetNextWindowPos(_targetsAt - new Vector2(0, 2), ImGuiCond.Appearing, new Vector2(0, 1));
        if (!ImGuiNET.ImGui.BeginPopup("##chat_targets")) return;
        TalkState state = ChatModel.TalkState;
        TalkTarget current = ChatModel.TalkTarget;
        float colW = 0;
        foreach ((TalkTarget l, TalkTarget r) in ChatTalkTargets.Rows)
            colW = Math.Max(colW, Math.Max(ImGuiNET.ImGui.CalcTextSize(ChatTalkTargets.Label(l)).X, ImGuiNET.ImGui.CalcTextSize(ChatTalkTargets.Label(r)).X));
        foreach ((TalkTarget l, TalkTarget r) in ChatTalkTargets.Rows)
        {
            TargetItem(l, state, current, colW);
            ImGuiNET.ImGui.SameLine(0, 16);
            TargetItem(r, state, current, colW);
        }
        KeepPopupOnScreen();
        ImGuiNET.ImGui.EndPopup();
    }

    private static void TargetItem(TalkTarget t, TalkState state, TalkTarget current, float width)
    {
        bool on = t == current;
        var flags = ChatTalkTargets.IsEnabled(t, state) ? ImGuiSelectableFlags.None : ImGuiSelectableFlags.Disabled;
        if (on) ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Amber);
        if (ImGuiNET.ImGui.Selectable(ChatTalkTargets.Label(t), on, flags, new Vector2(width, 0)))
            ChatModel.PickTalkTarget(t);
        if (on) ImGuiNET.ImGui.PopStyleColor();
        if (t == TalkTarget.Squelch)
            ImGuiNET.ImGui.SetItemTooltip("Puts /squelch <selected player> in the chat line; Enter sends it.");
    }

    // ── Popups ───────────────────────────────────────────────────────────

    private void DrawPopups()
    {
        if (ToggleChannelsRequested)
        {
            ToggleChannelsRequested = false;
            if (ImGuiPopOuts.InPopOutFrame) _view.OpenTabsPopup();
            else _drawers.Toggle(_channels);
        }
        if (_openSettings)
        {
            _openSettings = false;
            WriteUtf8(_mentionWords, ChatModel.MentionWords);
            ImGuiNET.ImGui.OpenPopup("##chat_settings");
        }
        if (_openColours)
        {
            _openColours = false;
            ImGuiNET.ImGui.OpenPopup("##chat_colours");
        }

        if (_openTargets)
        {
            _openTargets = false;
            ChatModel.NoteTalkMenuOpened();
            ImGuiNET.ImGui.OpenPopup("##chat_targets");
        }

        ChatView.PushPopupStyle();
        DrawTargetsPopup();
        DrawSettingsPopup();
        DrawColoursPopup();
        _view.DrawPopups();
        ChatView.PopPopupStyle();
    }

    /// <summary>
    /// The Line colours popup (2026-12-02): DrawLineColours, opened by its own button on the top row.
    /// </summary>
    private void DrawColoursPopup()
    {
        LimitPopupHeight();
        if (!ImGuiNET.ImGui.BeginPopup("##chat_colours"))
        {
            if (_coloursDirty) SaveColours();   // closed mid-drag
            return;
        }
        Label("Line colours", Teal);
        DrawLineColours();
        // A colour drag changes it every frame: save once the picker lets go.
        if (_coloursDirty && !ImGuiNET.ImGui.IsAnyItemActive()) SaveColours();
        KeepPopupOnScreen();
        ImGuiNET.ImGui.EndPopup();
    }

    /// <summary>
    /// Before BeginPopup: no taller than the screen (or the popped-out window), so a long popup
    /// scrolls instead of running off the bottom.
    /// </summary>
    private static void LimitPopupHeight()
    {
        Vector2 display = ImGuiNET.ImGui.GetIO().DisplaySize;
        if (display.Y > 1)
            ImGuiNET.ImGui.SetNextWindowSizeConstraints(Vector2.Zero, new Vector2(float.MaxValue, Math.Max(120, display.Y - 16)));
    }

    /// <summary>
    /// Inside the popup: moves it back inside the screen when it would run past an edge. A popup
    /// opens where the mouse is, and grows as sections open, so its bottom can pass the screen's.
    /// </summary>
    private static void KeepPopupOnScreen()
    {
        Vector2 display = ImGuiNET.ImGui.GetIO().DisplaySize;
        if (display.X <= 1 || display.Y <= 1) return;
        Vector2 pos = ImGuiNET.ImGui.GetWindowPos(), size = ImGuiNET.ImGui.GetWindowSize();
        var fit = new Vector2(
            Math.Clamp(pos.X, 0, Math.Max(0, display.X - size.X)),
            Math.Clamp(pos.Y, 0, Math.Max(0, display.Y - size.Y)));
        if (fit != pos) ImGuiNET.ImGui.SetWindowPos(fit);
    }

    // The fonts the chat can use (ChatFontList), listed once per session by a worker the first
    // time the settings popup is drawn: listing reads every font file's tables.
    private static volatile List<ChatFontList.Entry>? _fontList;
    private static int _fontListStarted;

    private static void StartFontList()
    {
        if (System.Threading.Interlocked.Exchange(ref _fontListStarted, 1) != 0) return;
        try
        {
            EngineThreads.Start("ChatFontList.Scan", () =>
            {
                try { _fontList = ChatFontList.Scan(ChatFontList.Folders()); }
                catch (Exception ex)
                {
                    RynthLog.UI($"ChatFace: listing fonts failed - {ex.GetType().Name}: {ex.Message}");
                    _fontList = new List<ChatFontList.Entry>();
                }
            });
        }
        catch (Exception ex)
        {
            RynthLog.UI($"ChatFace: no thread to list fonts - {ex.GetType().Name}: {ex.Message}");
            _fontList = new List<ChatFontList.Entry>();
        }
    }

    /// <summary>The chat's font: Consolas, or any usable font installed on this PC. Changes at once (a re-bake), saved for every client.</summary>
    private static void DrawFontCombo()
    {
        StartFontList();
        List<ChatFontList.Entry>? list = _fontList;
        string current = ChatModel.FontFile;
        string shown = ChatFontList.DefaultLabel;
        if (current.Length > 0)
        {
            shown = current;
            if (list != null)
                foreach (ChatFontList.Entry e in list)
                    if (string.Equals(e.File, current, StringComparison.OrdinalIgnoreCase)) { shown = e.Label; break; }
        }
        if (ImGuiNET.ImGui.BeginCombo("Font", shown, ImGuiComboFlags.HeightLarge))
        {
            if (ImGuiNET.ImGui.Selectable(ChatFontList.DefaultLabel, current.Length == 0) && current.Length != 0)
            {
                ChatModel.SetFontFile("");
                ChatModel.SaveSettings();
            }
            if (list == null) ImGuiNET.ImGui.TextDisabled("Listing fonts...");
            else
                for (int i = 0; i < list.Count; i++)
                {
                    ChatFontList.Entry e = list[i];
                    bool selected = string.Equals(e.File, current, StringComparison.OrdinalIgnoreCase);
                    ImGuiNET.ImGui.PushID(i);
                    if (ImGuiNET.ImGui.Selectable(e.Label, selected) && !selected)
                    {
                        ChatModel.SetFontFile(e.File);
                        ChatModel.SaveSettings();
                    }
                    ImGuiNET.ImGui.PopID();
                }
            ImGuiNET.ImGui.EndCombo();
        }
        ImGuiNET.ImGui.SetItemTooltip("The font the chat's lines are drawn in: any font installed on this PC.\n" +
            "It changes a moment after you pick it, on all your clients. A font that is not\n" +
            "on a PC draws as Consolas there.");
    }

    private void DrawSettingsPopup()
    {
        LimitPopupHeight();
        if (!ImGuiNET.ImGui.BeginPopup("##chat_settings")) return;
        ImGuiNET.ImGui.PushItemWidth(150);
        int font = (int)MathF.Round(ChatModel.FontSize);
        if (ImGuiNET.ImGui.SliderInt("Font size", ref font, 8, 18)) ChatModel.FontSize = font;
        if (ImGuiNET.ImGui.IsItemDeactivatedAfterEdit()) ChatModel.SaveSettings();
        DrawFontCombo();
        int pct = (int)MathF.Round(ChatModel.BackgroundAlpha / 2.55f);
        if (ImGuiNET.ImGui.SliderInt("Background", ref pct, 0, 100, "%d%%"))
            ChatModel.BackgroundAlpha = (int)MathF.Round(pct * 2.55f);
        if (ImGuiNET.ImGui.IsItemDeactivatedAfterEdit()) ChatModel.SaveSettings();
        // How many lines the chat keeps (ChatHistory): applied when the slider is let go, so
        // dragging it down doesn't cut the history at every step on the way.
        int history = _historyEdit > 0 ? _historyEdit : ChatModel.HistoryLines;
        if (ImGuiNET.ImGui.SliderInt("Chat history", ref history, ChatHistory.MinLines, ChatHistory.MaxLines, "%d lines"))
            _historyEdit = ChatHistory.Clamp(history);
        if (ImGuiNET.ImGui.IsItemDeactivated() && _historyEdit > 0)
        {
            ChatModel.SetHistoryLines(_historyEdit);
            _historyEdit = 0;
        }
        ImGuiNET.ImGui.SetItemTooltip("How many lines the chat keeps, all tabs together (default 2000).\n" +
            "About 2 MB of memory per 1000 lines. Lowering it drops the oldest lines.\n" +
            "Player chat is kept longer: see Player chat history.");
        // Player chat kept past that (ChatHistory.MergeKeep), applied when let go like the one above.
        int playerHistory = _playerHistoryEdit > 0 ? _playerHistoryEdit : ChatModel.PlayerHistoryLines;
        if (ImGuiNET.ImGui.SliderInt("Player chat history", ref playerHistory, ChatHistory.MinPlayerLines, ChatHistory.MaxPlayerLines, "%d lines"))
            _playerHistoryEdit = ChatHistory.ClampPlayer(playerHistory);
        if (ImGuiNET.ImGui.IsItemDeactivated() && _playerHistoryEdit > 0)
        {
            ChatModel.SetPlayerHistoryLines(_playerHistoryEdit);
            _playerHistoryEdit = 0;
        }
        ImGuiNET.ImGui.SetItemTooltip("How many lines of player chat the chat keeps (default 5000): tells, say,\n" +
            "emotes, fellowship, allegiance and the channels. They stay this long even when\n" +
            "combat and system lines fill Chat history, in every tab that shows them.");
        ImGuiNET.ImGui.PopItemWidth();
        bool allChat = ChatModel.ChannelsAllPlayerChat;
        if (ImGuiNET.ImGui.Checkbox("Channels shows all player chat", ref allChat))
            ChatModel.SetChannelsAllPlayerChat(allChat);
        ImGuiNET.ImGui.SetItemTooltip("On: the Channels tab has every line players type: tells (yours too; not NPCs'), say,\n" +
            "emotes, fellowship, allegiance and General / Trade / LFG and the other channels.\n" +
            "Off: only the channel lines; tells, say and the rest are under Chat.");

        bool across = ChatModel.TabsAcross;
        if (ImGuiNET.ImGui.Checkbox("Tabs across the top", ref across))
        {
            ChatModel.TabsAcross = across;
            if (across) _drawers.Close(_channels);
            ChatModel.SaveSettings();
        }
        ImGuiNET.ImGui.SetItemTooltip("On: every tab in a row across the top, with search under it.\n" +
            "Off: one channel button that opens the tabs in a drawer beside the chat.");
        bool ts = ChatModel.ShowTimestamps;
        if (ImGuiNET.ImGui.Checkbox("Timestamps", ref ts))
        {
            ChatModel.ShowTimestamps = ts;
            ChatModel.SaveSettings();
        }
        bool fold = ChatModel.CollapseRepeats;
        if (ImGuiNET.ImGui.Checkbox("Collapse repeated lines", ref fold))
        {
            ChatModel.CollapseRepeats = fold;
            ChatModel.SaveSettings();
        }
        ImGuiNET.ImGui.SetItemTooltip("A line that comes again within 10 seconds (\"You're too busy!\", \"Your spell fizzled.\")\n" +
            "replaces its earlier copy with a ×N count and a short flash, instead of piling up.\n" +
            "Never player chat. The chat log and the Discord relay still get every line; so do plugins and metas.\n" +
            "Applies to lines from now on.");
        bool compact = ChatModel.CompactCombat;
        if (ImGuiNET.ImGui.Checkbox("Compact combat lines", ref compact))
            ChatModel.SetCompactCombat(compact);
        ImGuiNET.ImGui.SetItemTooltip("Damage lines shortened, the number and element in the element's colour:\n" +
            "\"You eradicate Drudge for 120 points with Incantation of Flame Bolt.\" shows as \"→ Drudge 120 (Flame Bolt)\",\n" +
            "\"Drudge slashes your arm for 12 points of fire damage!\" as \"← Drudge 12 fire\".\n" +
            "Only how this chat shows them: rules, the chat log, Copy line, plugins and metas keep the game's line.");
        bool auto = ChatModel.AutoScroll;
        if (ImGuiNET.ImGui.Checkbox("Auto-scroll", ref auto))
        {
            ChatModel.AutoScroll = auto;
            if (auto) _view.Restick();
            ChatModel.SaveSettings();
        }
        bool hide = ChatHooks.SuppressOriginalChat;
        if (ImGuiNET.ImGui.Checkbox("Hide retail chat (Enter types here)", ref hide))
        {
            ChatHooks.SuppressOriginalChat = hide;
            ChatModel.SaveSettings();
        }
        ImGuiNET.ImGui.SetItemTooltip("On: the retail chatbox is hidden and Enter types in RynthChat.\n" +
            "Off: the retail chatbox is shown and Enter types there; RynthChat keeps showing lines and its Tell button still works.");
        bool log = ChatModel.LogEnabled;
        if (ImGuiNET.ImGui.Checkbox("Log to file", ref log))
        {
            ChatModel.LogEnabled = log;
            ChatModel.SaveSettings();
        }
        ImGuiNET.ImGui.SetItemTooltip("%%AppData%%\\RynthCore\\ChatLogs\\<character>.log"); // a format string: %% is a literal %
        bool through = ChatModel.CtrlGatedClickThrough;
        if (ImGuiNET.ImGui.Checkbox("Click-through (hold Ctrl to interact)", ref through))
            ChatModel.SetCtrlGatedClickThrough(through);
        ImGuiNET.ImGui.SetItemTooltip("Docked chat only; popped out it's always interactive.\n" +
            "On: clicks pass through to the game; hold Ctrl to use the chat.\nThe chat target button (left of the chat box) always takes its click.");
        DrawMinimalOptions(Title);

        ImGuiNET.ImGui.Separator();
        bool mention = ChatModel.MentionHighlight;
        if (ImGuiNET.ImGui.Checkbox("Highlight my name", ref mention))
        {
            ChatModel.MentionHighlight = mention;
            ChatModel.FiltersChanged();   // re-highlights the kept lines
        }
        ImGuiNET.ImGui.SetItemTooltip("When another player's chat or channel line says your character's name\n" +
            "(or a word below), the name is highlighted, the line tinted and the tab's count turns gold.");
        if (mention)
        {
            Label("Also highlight (comma-separated):", Mute);
            Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
            TextBox("##mention_words", _mentionWords, p, 230, "e.g. Drak, buffs", out _);
            if (ImGuiNET.ImGui.IsItemDeactivatedAfterEdit())
            {
                ChatModel.MentionWords = Utf8(_mentionWords).Trim();
                ChatModel.FiltersChanged();
            }
            NextLine(p, 26);
            bool sound = ChatModel.MentionSound;
            if (ImGuiNET.ImGui.Checkbox("Beep when mentioned", ref sound))
            {
                ChatModel.MentionSound = sound;
                ChatModel.SaveSettings();
            }
        }
        DrawDiscordSettings();
        // Line colours moved to their own button on the top row (2026-12-02).
        ImGuiNET.ImGui.Separator();
        Label("Line colours: the drop button on the chat's top row.", Mute);

        if (!ChatModel.PluginBound) Label("Plugin not bound", Mute);
        KeepPopupOnScreen();
        ImGuiNET.ImGui.EndPopup();
    }

    /// <summary>
    /// Minimal mode in a chat window's gear menu (this one's, or an extra window's,
    /// ChatWindowFace): the window's own switch and a button that sets every chat window the same.
    /// </summary>
    internal static void DrawMinimalOptions(string key)
    {
        bool minimal = ChatModel.IsMinimal(key);
        if (ImGuiNET.ImGui.Checkbox("Minimal mode (hold Ctrl for the top)##chat_minimal", ref minimal))
            ChatModel.SetMinimal(key, minimal);
        ImGuiNET.ImGui.SetItemTooltip("On: this window's top (tabs, search, buttons, title bar and frame) is hidden,\n" +
            "so only the lines" + (key == Title ? " and the input line" : "") + " show. Hold Ctrl to bring the top back while it's held:\n" +
            "switch tabs, move, resize, pop out or close the window. The lines don't move.\n" +
            "Each chat window has its own switch. Also: /rc chat minimal on|off.");
        ImGuiNET.ImGui.SameLine();
        if (ImGuiNET.ImGui.SmallButton("Same for all##chat_minimal_all"))
            ChatModel.SetMinimalAll(minimal);
        ImGuiNET.ImGui.SetItemTooltip(minimal ? "Minimal mode on for every chat window (the main chat and Chat 2 to Chat 7)."
            : "Minimal mode off for every chat window (the main chat and Chat 2 to Chat 7).");
    }

    private void SaveColours()
    {
        _coloursDirty = false;
        ChatModel.SaveSettings();
    }

    /// <summary>
    /// A colour per kind of line (ChatLineColors), two to a row: say, tells,
    /// allegiance, fellowship, emotes; each chat channel by its [Tag] (and any
    /// other tag seen this session); then the tab colours everything else takes.
    /// A rule's line colour still wins over all of these. x puts one back to its default.
    /// </summary>
    private void DrawLineColours()
    {
        bool retail = ChatLineColors.RetailColors;
        if (ImGuiNET.ImGui.Checkbox("Retail colours", ref retail))
        {
            ChatLineColors.RetailColors = retail;
            SaveColours();
        }
        SafeImGui.SetItemTooltip("Each kind of line in AC's own colour: magic and spells blue, combat red, tells yellow,\n" +
            "system purple, allegiance orange. A tell from an NPC is grey, like NPC speech, so it stands\n" +
            "apart from players' tells. RynthCore's own lines (the Rynth and Items tabs) keep theirs.\n" +
            "Off: every line takes its tab's colour. A colour you set below still wins.");
        Label("A rule's colour wins over these.", Mute);
        ColourGroup("Chat", ChatLineColors.ChatKinds);

        var channels = new List<ChatColorKind>(ChatLineColors.ChannelKinds);
        var others = new List<string>(ChatLineColors.SeenTags);
        foreach (string key in ChatLineColors.SetKeys)
            if (ChatLineColors.IsOtherChannel(key)) others.Add(key[ChatLineColors.ChanPrefix.Length..]);
        foreach (string tag in others)
            if (!channels.Exists(c => string.Equals(c.Label, tag, StringComparison.OrdinalIgnoreCase)))
                channels.Add(new ChatColorKind(ChatLineColors.ChanPrefix + tag, tag, $"[{tag}] lines", "Channels"));
        ColourGroup("Channels", channels);

        ColourGroup("Tabs (everything else)", ChatLineColors.TabKinds);

        if (ChatLineColors.AnySet)
        {
            if (ImGuiNET.ImGui.SmallButton("Reset all colours"))
            {
                ChatLineColors.ResetAll();
                SaveColours();
            }
        }
    }

    private void ColourGroup(string title, IReadOnlyList<ChatColorKind> kinds)
    {
        Label(title, Teal);
        float x0 = ImGuiNET.ImGui.GetCursorPosX();
        for (int i = 0; i < kinds.Count; i++)
        {
            if (i % 2 == 1) ImGuiNET.ImGui.SameLine(x0 + 150);
            ColourRow(kinds[i]);
        }
    }

    private void ColourRow(ChatColorKind kind)
    {
        uint argb = ChatLineColors.EffectiveArgb(kind);
        bool set = ChatLineColors.Get(kind.Key) != null;
        ImGuiNET.ImGui.PushID(kind.Key);
        Vector4 v = RynthTheme.Vec(argb);
        var rgb = new Vector3(v.X, v.Y, v.Z);
        if (ImGuiNET.ImGui.ColorEdit3("##col", ref rgb, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel))
        {
            ChatLineColors.Set(kind.Key, 0xFF000000
                | ((uint)Math.Clamp((int)MathF.Round(rgb.X * 255), 0, 255) << 16)
                | ((uint)Math.Clamp((int)MathF.Round(rgb.Y * 255), 0, 255) << 8)
                | (uint)Math.Clamp((int)MathF.Round(rgb.Z * 255), 0, 255));
            _coloursDirty = true;
        }
        ImGuiNET.ImGui.SameLine();
        Label(kind.Label, RynthTheme.Argb(argb));
        SafeImGui.SetItemTooltip(kind.Hint + (set ? "" : kind.Key.StartsWith(ChatLineColors.TabPrefix, StringComparison.Ordinal)
            ? (ChatLineColors.RetailColors ? "\nThe built-in colour, for lines AC has no colour for (Retail colours on)." : "\nThe built-in colour.")
            : ChatLineColors.RetailColors && ChatLineColors.Get(ChatLineColors.TabPrefix + kind.Tab) == null
                ? "\nNot set: AC's own colour." : $"\nNot set: the {kind.Tab} tab's colour."));
        if (set)
        {
            ImGuiNET.ImGui.SameLine();
            if (ImGuiNET.ImGui.SmallButton("x"))
            {
                ChatLineColors.Reset(kind.Key);
                SaveColours();
            }
            ImGuiNET.ImGui.SetItemTooltip("Back to the default colour");
        }
        ImGuiNET.ImGui.PopID();
    }

    /// <summary>
    /// Settings menu: this character's Discord relay switch, its status and the way into the
    /// Discord panel, in two compact rows like the rest of the menu.
    /// </summary>
    private static void DrawDiscordSettings()
    {
        ImGuiNET.ImGui.Separator();
        ChatDiscordFace.DrawSwitch();
        ImGuiNET.ImGui.SameLine();
        if (ImGuiNET.ImGui.SmallButton("Discord…##chat_discord"))
        {
            if (!ImGuiPanelHost.IsOpen(ChatDiscordFace.Title)) PanelRouter.Toggle(ChatDiscordFace.Title);
            ImGuiNET.ImGui.CloseCurrentPopup();
        }
        ImGuiNET.ImGui.SetItemTooltip("Discord panel: connection (webhook or bot), which channels and tabs go where,\n" +
            "keywords, how often, and the send log.");
        Label(UI.Data.Discord.ChatDiscord.SwitchLine() + " " + UI.Data.Discord.ChatDiscord.StatusLine(), Mute);
    }
}
