// ============================================================================
//  RynthCore.Engine - ImGui/Panels/LootWindowFace.cs
//  The Rynth loot window: a replacement for AC's loot window (the panel AC
//  shows when a corpse or chest is opened), in the Inventory window's style.
//  Engine only, beside the Inventory replacement; data and takes in
//  Compatibility/LootWindowModel.cs.
//
//    title     the container's name and item count; the ⋯ menu (Hide AC's
//              loot window, turn this window off, the Inventory); close, which
//              closes the container as AC's own close does
//    items     one row each: icon, name, stack count; hover for the tooltip the
//              Inventory window shows (asks the server to identify, throttled);
//              click takes the item into the main pack; drag it onto a pack
//              (the strip below, or a pack in the Inventory window); right-click
//              selects it in the game
//    packs     your main pack and side packs as drop targets, with their fill
//    bottom    Loot all (every item that fits, in this order), Stop while it
//              runs, and the status line
//
//  Opens and closes itself with the container (LootWindowModel). With "Hide
//  AC's loot window" on it is drawn over AC's own window, opaque, at its place
//  and at least its size, and can't be dragged off it; AC's window stays open
//  underneath, never hidden or closed (see LootWindowModel's header for why).
//  Off by default (Settings > Interface > Hide The Game's Own, /rc ui lootwindow).
//
//  Per frame: no allocation except a newly hovered item's tooltip lines.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.ScriptWindows;
using static RynthCore.Engine.ImGuiBackend.Panels.FaceKit;

namespace RynthCore.Engine.ImGuiBackend.Panels;

/// <summary>
/// An item dragged out of the loot window, and the packs of the Inventory window it can be dropped on
/// (InventoryFace publishes its pack targets each frame while a loot drag is on). AC's render thread.
/// </summary>
internal static class LootDropTargets
{
    private struct Target { public Vector2 Min, Max; public uint Id; public string Name; }
    private static readonly List<Target> Targets = new(16);
    private static int _frame = -10;

    /// <summary>The loot item being dragged (0 = none).</summary>
    public static uint Dragging;

    /// <summary>InventoryFace, once per frame while <see cref="Dragging"/> is set: its pack targets start again.</summary>
    public static void BeginFrame()
    {
        Targets.Clear();
        _frame = ImGuiNET.ImGui.GetFrameCount();
    }

    public static void Add(Vector2 min, Vector2 max, uint packId, string name) =>
        Targets.Add(new Target { Min = min, Max = max, Id = packId, Name = name });

    /// <summary>The Inventory pack under <paramref name="m"/> (published this frame or the last).</summary>
    public static bool TryHit(Vector2 m, out uint packId, out string name)
    {
        packId = 0;
        name = string.Empty;
        if (ImGuiNET.ImGui.GetFrameCount() - _frame > 1) return false;
        foreach (Target t in Targets)
        {
            if (m.X < t.Min.X || m.Y < t.Min.Y || m.X >= t.Max.X || m.Y >= t.Max.Y) continue;
            packId = t.Id;
            name = t.Name;
            return true;
        }
        return false;
    }
}

internal sealed class LootWindowFace : IImGuiPanel
{
    public const string Title = LootWindowModel.Title;

    // Chromeless like the Inventory: it draws its own title row (drag, menu, close). No pop-out: it
    // follows the container, and covering AC's window needs it docked.
    public static void Register() => ImGuiPanelHost.Register(Title,
        new PanelSpec(new Vector2(280, 360), new Vector2(210, 220), PanelChrome.None,
            Background: 0, Rounding: 0, EdgeToEdge: true, NoPopOut: true, OpenCentered: true),
        () => new LootWindowFace());

    private const float TitleH = 24, RowH = 34, Icon = 32, PackBox = 34, BottomH = 26, StatusH = 18;
    private static readonly uint RowHot = RynthTheme.Argb(0xFF1C3148), DropHot = RynthTheme.Argb(0xFF1F5A3A),
        Placeholder = RynthTheme.Argb(0xFF1A2633), StackCol = RynthTheme.Argb(0xFFFFFFFF), StackShadow = RynthTheme.Argb(0xE0000000);

    internal const string CloseTip = "Close: closes the corpse or chest, as the game's own close button does.";
    internal const string HideTip =
        "Hide AC's loot window: while this window shows, it sits over the game's own loot window and covers it.\n" +
        "The game's window stays open underneath (it is never closed or hidden), so the container stays open and looting\n" +
        "(yours and RynthAi's) works as before. While it covers, this window can't be dragged away. Also: /rc ui retailloot on|off.";
    internal const string EnableTip =
        "The Rynth loot window: opens when you open a corpse or chest, shows what is in it, and takes items with a click,\n" +
        "a drag onto a pack, or Loot all. Off: only the game's own loot window. Saved for this PC. Also: /rc ui lootwindow on|off.";

    private LootItem? _hover, _tipItem, _pressItem, _dragItem;
    private Vector2 _pressAt;
    private string[] _tipBase = Array.Empty<string>();
    private bool _openMenu;
    private long _lastCoverAsk;
    private struct PackTarget { public Vector2 Min, Max; public LootPack Pack; }
    private readonly List<PackTarget> _packTargets = new(8);

    public void OnShown()
    {
        // The pack strip and "does it fit" come from the Inventory panel's capture.
        InventoryModel.Subscribe();
    }

    public void OnHidden()
    {
        InventoryModel.Unsubscribe();
        LootWindowModel.Hover(0);
        _dragItem = _pressItem = null;
        LootDropTargets.Dragging = 0;
    }

    /// <summary>No container: nothing to draw (the model closes the window on its next tick).</summary>
    public bool HiddenWhileDocked => LootWindowModel.View.ContainerId == 0;

    public void Draw()
    {
        LootView view = LootWindowModel.View;
        _hover = null;
        _packTargets.Clear();

        // Opaque: with "Hide AC's loot window" on, AC's window is under this one.
        Vector2 o0 = ImGuiNET.ImGui.GetCursorScreenPos(), s0 = ImGuiNET.ImGui.GetContentRegionAvail();
        ImGuiNET.ImGui.GetWindowDrawList().AddRectFilled(o0, o0 + s0, ShellBg | 0xFF000000u, 4);
        float w = Begin(out Vector2 origin, out Vector2 size);
        bool covering = CoverAcWindow(origin, size);

        TitleRow(view, w, covering);
        if (view.ContainerId == 0)
        {
            Label("No corpse or chest is open.", Mute);
            End(origin, size);
            LootWindowModel.Hover(0);
            return;
        }

        float listH = Math.Max(40, origin.Y + size.Y - 6 - (PackBox + 6) - BottomH - StatusH - 8 - ImGuiNET.ImGui.GetCursorScreenPos().Y);
        ItemList(view, w, listH);
        PackStrip(view, w);
        BottomRow(view, w);

        LootWindowModel.Hover(_dragItem == null ? _hover?.Item.Id ?? 0 : 0);
        FinishDrag();
        End(origin, size);

        Tooltip();
        DrawDragGhost();
        Menu();
    }

    // ── Over AC's own loot window ───────────────────────────────────────

    /// <summary>
    /// "Hide AC's loot window": keeps this window over AC's (its place, at least its size). Only asks the
    /// host to move it when it doesn't cover AC's any more (AC's moved, the game window was resized).
    /// </summary>
    private bool CoverAcWindow(Vector2 origin, Vector2 size)
    {
        if (!LootWindowSettings.HideRetail || ImGuiPopOuts.InPopOutFrame || ImGuiPanelHost.DrawingEmbedded) return false;
        LootCoverBox box = LootWindowModel.Cover;
        if (!box.Valid) return false;
        if (!LootCover.Covers(origin.X, origin.Y, size.X, size.Y, box.X0, box.Y0, box.X1, box.Y1))
        {
            long now = Environment.TickCount64;
            if (now - _lastCoverAsk >= 250)
            {
                _lastCoverAsk = now;
                float s = ImGuiPanelHost.PlacementScale();
                var (x, y, cw, ch) = LootCover.Place(box.X0, box.Y0, box.X1, box.Y1, 210 * s, 220 * s, size.X, size.Y);
                ImGuiPanelHost.RequestPos(Title, new Vector2(x, y) / s);
                ImGuiPanelHost.RequestSize(Title, new Vector2(cw, ch) / s);
            }
        }
        return true;
    }

    // ── Title row ───────────────────────────────────────────────────────

    private void TitleRow(LootView view, float w, bool covering)
    {
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        const float Btn = 22;
        float dragW = Math.Max(20, w - 2 * (Btn + 2));
        ImGuiNET.ImGui.InvisibleButton("##loot_title", new Vector2(dragW, TitleH - 2));
        if (!covering) ImGuiPanelHost.DragWindowWithLastItem();
        SafeImGui.SetItemTooltip(covering
            ? "Over the game's own loot window (Hide AC's loot window is on): it can't be moved while it covers it."
            : "Drag to move.");

        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        PhosphorIcons.DrawCentered(dl, ImGuiFonts.Get(UiFont.Ui14), PhosphorIcons.Package, p, new Vector2(18, TitleH - 2), Teal);
        string name = view.ContainerId != 0 ? view.ContainerName : "Loot";
        string count = view.ContainerId != 0 ? view.CountText : string.Empty;
        float cw = count.Length > 0 ? ImGuiNET.ImGui.CalcTextSize(count).X : 0;
        float ty = p.Y + (TitleH - 2 - ImGuiNET.ImGui.GetFontSize()) * 0.5f;
        dl.PushClipRect(new Vector2(p.X + 20, p.Y), new Vector2(p.X + dragW - cw - 6, p.Y + TitleH), true);
        dl.AddText(new Vector2(p.X + 20, ty), Amber, name);
        dl.PopClipRect();
        if (count.Length > 0) dl.AddText(new Vector2(p.X + dragW - cw - 2, ty), Mute, count);

        if (IconButton("##loot_menu", PhosphorIcons.DotsThree, new Vector2(p.X + dragW + 2, p.Y), new Vector2(Btn, TitleH - 2), Text, BtnFill))
            _openMenu = true;
        SafeImGui.SetItemTooltip("Hide AC's loot window, turn this window off, open the Inventory");
        if (IconButton("##loot_close", PhosphorIcons.X, new Vector2(p.X + dragW + Btn + 4, p.Y), new Vector2(Btn, TitleH - 2), Text, BtnFill))
            LootWindowModel.Close();
        SafeImGui.SetItemTooltip(CloseTip);
        NextLine(p, TitleH + 2);
    }

    private void Menu()
    {
        if (_openMenu)
        {
            _openMenu = false;
            ImGuiNET.ImGui.OpenPopup("##loot_menu_popup");
        }
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, ShellBg | 0xFF000000u);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        if (ImGuiNET.ImGui.BeginPopup("##loot_menu_popup"))
        {
            if (ImGuiNET.ImGui.MenuItem("Hide AC's loot window", "/rc ui retailloot", LootWindowSettings.HideRetail))
                LootWindowSettings.HideRetail = !LootWindowSettings.HideRetail;
            SafeImGui.SetItemTooltip(HideTip);
            if (ImGuiNET.ImGui.MenuItem("Inventory window", "/rc inv", ImGuiPanelHost.IsOpen(InventoryFace.Title), ImGuiPanelHost.HasFace(InventoryFace.Title)))
                PanelRouter.Toggle(InventoryFace.Title);
            SafeImGui.SetItemTooltip("Open or close RynthCore's Inventory window: drag an item from here onto one of its packs.");
            ImGuiNET.ImGui.Separator();
            if (ImGuiNET.ImGui.MenuItem("Turn the Rynth loot window off", "/rc ui lootwindow off"))
            {
                LootWindowSettings.Enabled = false;   // the model closes the window on its next tick
            }
            SafeImGui.SetItemTooltip("Back to the game's own loot window only. Turn it on again: Settings > Interface > Hide The Game's Own,\n" +
                                     "the Inventory window's menu, or /rc ui lootwindow on.");
            ImGuiNET.ImGui.EndPopup();
        }
        ImGuiNET.ImGui.PopStyleColor(2);
    }

    // ── Items ───────────────────────────────────────────────────────────

    private void ItemList(LootView view, float w, float h)
    {
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, PanelBg);
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(2, 2));
        ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, 2));
        ImGuiNET.ImGui.BeginChild("##loot_items", new Vector2(w, h), ImGuiChildFlags.AlwaysUseWindowPadding);
        ImGuiNET.ImGui.PopStyleVar(2);
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float iw = ImGuiNET.ImGui.GetContentRegionAvail().X;
        if (view.Items.Length == 0)
        {
            Label("Empty.", Mute);
        }
        Vector2 mouse = ImGuiNET.ImGui.GetMousePos();
        Vector2 clipMin = ImGuiNET.ImGui.GetWindowPos(), clipMax = clipMin + ImGuiNET.ImGui.GetWindowSize();
        for (int i = 0; i < view.Items.Length; i++)
        {
            LootItem it = view.Items[i];
            Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
            var sz = new Vector2(iw, RowH);
            if (p.Y > clipMax.Y || p.Y + RowH < clipMin.Y)
            {
                ImGuiNET.ImGui.Dummy(sz);   // scrolled out of view: keeps the list's height
                continue;
            }
            ImGuiNET.ImGui.PushID(i);
            bool clicked = ImGuiNET.ImGui.InvisibleButton("##row", sz, ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
            bool hot = ImGuiNET.ImGui.IsItemHovered();
            if (ImGuiNET.ImGui.IsItemActivated() && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                _pressItem = it;
                _pressAt = mouse;
            }
            if (clicked && _dragItem == null && ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left) && _pressItem?.Item.Id == it.Item.Id)
                LootWindowModel.Take(it.Item.Id);
            if (hot && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Right) && ClientHelperHooks.GetSelectedItemId() != it.Item.Id)
                AcMainThreadQueue.EnqueueSetSelectedObject(it.Item.Id);   // select it in the game (AC's appraisal shows it)
            ImGuiNET.ImGui.PopID();
            if (hot) _hover = it;

            bool dragged = _dragItem != null && _dragItem.Item.Id == it.Item.Id;
            dl.AddRectFilled(p, p + sz, hot && _dragItem == null ? RowHot : i % 2 == 0 ? BtnFill : RowAlt, 3);
            DrawIcon(dl, it.Item.Id, new Vector2(p.X + 1, p.Y + 1), Icon, dragged ? 0x60FFFFFFu : 0xFFFFFFFFu);
            string stack = it.Item.Stack > 1 ? "x" + it.Item.Stack.ToString("N0", CultureInfo.InvariantCulture) : string.Empty;
            float sw = stack.Length > 0 ? ImGuiNET.ImGui.CalcTextSize(stack).X : 0;
            float ty = p.Y + (RowH - ImGuiNET.ImGui.GetFontSize()) * 0.5f;
            float tx = p.X + Icon + 6;
            dl.PushClipRect(new Vector2(tx, p.Y), new Vector2(p.X + iw - sw - 8, p.Y + RowH), true);
            dl.AddText(new Vector2(tx, ty), dragged ? Mute : Text, it.Item.Name);
            dl.PopClipRect();
            if (stack.Length > 0) dl.AddText(new Vector2(p.X + iw - sw - 4, ty), Amber, stack);
        }
        if (_pressItem != null && _dragItem == null && ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left)
            && Vector2.DistanceSquared(mouse, _pressAt) > 25)
        {
            _dragItem = _pressItem;
            LootDropTargets.Dragging = _dragItem.Item.Id;
        }
        ImGuiNET.ImGui.EndChild();
        ImGuiNET.ImGui.PopStyleColor();
    }

    private static void DrawIcon(ImDrawListPtr dl, uint objectId, Vector2 min, float size, uint tint = 0xFFFFFFFF)
    {
        if (ScriptIcons.TryGet(ScriptIconKind.Object, objectId, out IntPtr tex))
        {
            IconSampling.Begin(dl);   // retail draws icons crisp
            dl.AddImage(tex, min, min + new Vector2(size, size), Vector2.Zero, Vector2.One, tint);
            IconSampling.End(dl);
        }
        else
            dl.AddRectFilled(min, min + new Vector2(size, size), Placeholder, 2);
    }

    // ── Packs (drop targets) ────────────────────────────────────────────

    private void PackStrip(LootView view, float w)
    {
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        p.Y += 2;
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        const string Lead = "Into:";
        float lw = ImGuiNET.ImGui.CalcTextSize(Lead).X;
        dl.AddText(new Vector2(p.X, p.Y + (PackBox - ImGuiNET.ImGui.GetFontSize()) * 0.5f), Mute, Lead);
        float x = p.X + lw + 6;
        Vector2 mouse = ImGuiNET.ImGui.GetMousePos();
        if (view.Packs.Length == 0)
            dl.AddText(new Vector2(x, p.Y + (PackBox - ImGuiNET.ImGui.GetFontSize()) * 0.5f), Mute, "your packs (reading...)");
        for (int i = 0; i < view.Packs.Length; i++)
        {
            LootPack pk = view.Packs[i];
            if (x + PackBox > p.X + w) break;   // more packs than fit: the Inventory window takes drops too
            var min = new Vector2(x, p.Y);
            var max = min + new Vector2(PackBox, PackBox);
            ImGuiNET.ImGui.SetCursorScreenPos(min);
            ImGuiNET.ImGui.PushID(i);
            ImGuiNET.ImGui.InvisibleButton("##pk", new Vector2(PackBox, PackBox));
            bool hot = ImGuiNET.ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)
                       || (_dragItem != null && mouse.X >= min.X && mouse.Y >= min.Y && mouse.X < max.X && mouse.Y < max.Y);
            ImGuiNET.ImGui.PopID();
            bool dropHot = _dragItem != null && hot;
            dl.AddRectFilled(min, max, dropHot ? DropHot : hot ? RowHot : BtnFill, 3);
            dl.AddRect(min, max, dropHot ? Teal : pk.Full ? Red : BtnBord, 3);
            if (pk.IsMain)
                PhosphorIcons.DrawCentered(dl, ImGuiFonts.Get(UiFont.Ui14), PhosphorIcons.Backpack, min, new Vector2(PackBox, PackBox), Teal);
            else
                DrawIcon(dl, pk.Id, min + new Vector2(1, 1), Icon);
            if (hot && _dragItem == null)
                SafeImGui.SetTooltip($"{pk.Name} ({pk.FillText}){(pk.Full ? " - full" : string.Empty)}\nDrag an item here to take it into this pack.");
            _packTargets.Add(new PackTarget { Min = min, Max = max, Pack = pk });
            x += PackBox + 3;
        }
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(p.X, p.Y + PackBox + 4));
        ImGuiNET.ImGui.Dummy(new Vector2(0, 0));
    }

    // ── Loot all, Stop, status ──────────────────────────────────────────

    private void BottomRow(LootView view, float w)
    {
        Vector2 p = ImGuiNET.ImGui.GetCursorScreenPos();
        LootStatus? st = LootWindowModel.Status;
        bool busy = st?.Busy == true;
        string all = view.Items.Length > 0 ? $"Loot all ({view.Items.Length})" : "Loot all";
        float bw = ButtonWidth(all);
        if (Button("##loot_all", all, p, new Vector2(bw, BottomH - 4), Text, StartBg, enabled: view.Items.Length > 0))
            LootWindowModel.LootAll();
        SafeImGui.SetItemTooltip("Take every item that fits, one after another, in this window's order (into your main pack).\n" +
                                 "Items that join a stack you carry need no free slot; the rest stop when the main pack is full.");
        if (busy)
        {
            if (Button("##loot_stop", "Stop", new Vector2(p.X + bw + 4, p.Y), new Vector2(ButtonWidth("Stop"), BottomH - 4), Text, StopBg))
                LootWindowModel.Stop();
            SafeImGui.SetItemTooltip("Stop taking items (an item already on its way finishes).");
        }
        else if (view.RoomKnown)
        {
            string room = $"{view.MainFree} free in your main pack";
            ImGuiNET.ImGui.GetWindowDrawList().AddText(new Vector2(p.X + bw + 8, p.Y + (BottomH - 4 - ImGuiNET.ImGui.GetFontSize()) * 0.5f),
                view.MainFree > 0 ? Mute : Red, room);
        }
        ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(p.X, p.Y + BottomH));
        string text = st?.Text ?? "Click an item to take it, or drag it onto a pack.";
        uint col = st == null ? Mute : st.Ok ? Text : Red;
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        Vector2 sp = ImGuiNET.ImGui.GetCursorScreenPos();
        float gripRoom = 18;   // the host's resize grip sits in this corner
        dl.PushClipRect(sp, new Vector2(sp.X + w - gripRoom, sp.Y + StatusH), true);
        dl.AddText(sp, col, text);
        dl.PopClipRect();
        if (ImGuiNET.ImGui.IsMouseHoveringRect(sp, new Vector2(sp.X + w - gripRoom, sp.Y + StatusH)) && st != null)
            SafeImGui.SetTooltip(text);
        ImGuiNET.ImGui.Dummy(new Vector2(w, StatusH));
    }

    // ── Drag and drop ───────────────────────────────────────────────────

    private void FinishDrag()
    {
        if (ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        LootItem? item = _dragItem;
        _dragItem = null;
        _pressItem = null;
        LootDropTargets.Dragging = 0;
        if (item == null) return;
        Vector2 m = ImGuiNET.ImGui.GetMousePos();
        foreach (PackTarget t in _packTargets)
        {
            if (m.X < t.Min.X || m.Y < t.Min.Y || m.X >= t.Max.X || m.Y >= t.Max.Y) continue;
            LootWindowModel.Take(item.Item.Id, t.Pack.Id, t.Pack.Name);
            return;
        }
        // A pack in the Inventory window.
        if (LootDropTargets.TryHit(m, out uint packId, out string name))
            LootWindowModel.Take(item.Item.Id, packId, name);
    }

    private void DrawDragGhost()
    {
        if (_dragItem == null) return;
        var fg = ImGuiNET.ImGui.GetForegroundDrawList();
        Vector2 m = ImGuiNET.ImGui.GetMousePos() - new Vector2(Icon * 0.5f, Icon * 0.5f);
        DrawIcon(fg, _dragItem.Item.Id, m, Icon, 0xD0FFFFFF);
        ImGuiNET.ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
    }

    // ── Tooltip ─────────────────────────────────────────────────────────

    private void Tooltip()
    {
        LootItem? it = _hover;
        if (it == null || _dragItem != null || ImGuiNET.ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId)) return;
        if (!ReferenceEquals(it, _tipItem))
        {
            _tipItem = it;
            _tipBase = BaseLines(it);
        }
        InventoryTooltip? extra = LootWindowModel.Tooltip;
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.PopupBg, ShellBg);
        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, Teal);
        if (ImGuiNET.ImGui.BeginTooltip())
        {
            ImGuiNET.ImGui.PushTextWrapPos(ImGuiNET.ImGui.GetFontSize() * 24);
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Amber);
            ImGuiNET.ImGui.TextUnformatted(it.Item.Name);
            ImGuiNET.ImGui.PopStyleColor();
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Text);
            foreach (string line in _tipBase) ImGuiNET.ImGui.TextUnformatted(line);
            ImGuiNET.ImGui.PopStyleColor();
            if (extra != null && extra.Id == it.Item.Id)
            {
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Mute);
                foreach (string line in extra.Lines) ImGuiNET.ImGui.TextUnformatted(line);
                ImGuiNET.ImGui.PopStyleColor();
            }
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Text, Mute);
            ImGuiNET.ImGui.TextUnformatted("Click: take it. Drag: onto a pack. Right-click: select it.");
            ImGuiNET.ImGui.PopStyleColor();
            ImGuiNET.ImGui.PopTextWrapPos();
            ImGuiNET.ImGui.EndTooltip();
        }
        ImGuiNET.ImGui.PopStyleColor(2);
    }

    /// <summary>The Inventory window's tooltip lines for an item (stack, value, burden, workmanship, packs).</summary>
    private static string[] BaseLines(LootItem li)
    {
        InventoryItem it = li.Item;
        var lines = new List<string>(6);
        if (it.Stack > 1)
            lines.Add(it.MaxStack > 1 ? $"Stack {it.Stack:N0} of {it.MaxStack:N0}" : $"Stack {it.Stack:N0}");
        lines.Add($"Value {it.Value:N0}    Burden {it.Burden:N0}");
        if (it.Workmanship > 0)
            lines.Add("Workmanship " + it.Workmanship.ToString("0.##", CultureInfo.InvariantCulture));
        if (it.IsPack) lines.Add($"Pack: {it.ItemsCapacity} slots (takes a pack slot)");
        else if (it.RequiresPackSlot) lines.Add("Uses a pack slot (main pack only)");
        if (li.JoinsStack) lines.Add("Joins a stack you carry");
        return lines.ToArray();
    }
}
