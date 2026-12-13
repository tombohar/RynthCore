// ============================================================================
//  RynthCore.Headless - Host/HostContext.Salvage.cs
//  The SALVAGE PANEL area: the retail salvage panel (gmSalvageUI) without a client.
//  HostApi.Salvage.cs is the thin unmanaged layer over this.
//
//  The engine's three calls (ClientHelperHooks.SalvagePanelOpen / AddItem / Execute):
//    Open(tool)  CM_Inventory::SendNotice_OpenSalvagePanel(tool): a UI notice, nothing goes
//                to the server. 1 for any tool but 0.
//    AddItem(id) gmSalvageUI::AddNewItem on the captured panel: 0 for id 0 or before the
//                panel was ever opened, else 1. The client's panel decides whether the item
//                goes in; the engine can't see that, so its answer is 1 either way.
//    Execute()   gmSalvageUI::Salvage (the Salvage button): 0 before the panel was ever
//                opened, else 1. The button sends the 0x027D salvage action (the panel's
//                tool, count, ids) when the panel holds items, and the panel empties.
//  The panel opens in retail when the player uses a UST: RynthAi and RynthLua open it with
//  UseObject(UST) (gmSalvageUI::OpenSalvagePanel, where the engine captures the panel).
//  Here the same: a use the host sends of a carried UST (wcid 20646) opens it with that
//  tool (HostApi.Salvage.cs sees the use); so does Open.
//
//  Kept per character: open or not, the tool, the items in order. What the panel takes
//  (AddItem still answers 1 for the rest, as the engine does): an item the player carries
//  (in the pack or a side pack, or worn), not the tool, not one already in it. An item
//  that leaves the world drops out; at Execute anything no longer carried is left out.
//  Out of the world (logout, failure) the panel is gone: closed, empty, no tool.
//  The busy count is not touched (the server answers 0x027D with the items' removal and
//  the new bags, not a UseDone).
// ============================================================================

using RynthCore.Headless.Session;

namespace RynthCore.Headless.Host;

public sealed partial class HostContext
{
    /// <summary>Every UST shares this weenie class (the server checks it on 0x027D).</summary>
    public const uint UstWcid = 20646;

    private bool _salvOpen;
    private uint _salvTool;
    private readonly List<uint> _salvItems = new();

    partial void InitSalvagePanel()
    {
        World.ObjectDeleted += id => _salvItems.Remove(id);
        Session.StateChanged += s =>
        {
            if (s == SessionState.InWorld) return;
            _salvOpen = false;
            _salvTool = 0;
            _salvItems.Clear();
        };
    }

    /// <summary>Whether the panel has been opened (the engine's "gmSalvageUI captured").</summary>
    public bool SalvagePanelIsOpen => _salvOpen;
    /// <summary>The panel's tool (0 while it was never opened).</summary>
    public uint SalvagePanelTool => _salvTool;
    /// <summary>The items in the panel, in the order they went in.</summary>
    public IReadOnlyList<uint> SalvagePanelItems => _salvItems;

    /// <summary>SalvagePanelOpen: opens the panel for <paramref name="tool"/>; false only for tool 0 (the engine's answer).</summary>
    public bool SalvagePanelOpen(uint tool)
    {
        if (tool == 0) return false;
        OpenSalvagePanelWith(tool);
        return true;
    }

    /// <summary>A use the host sent: a carried UST opens the panel, as double-clicking one does.</summary>
    internal void SalvageNoteUse(uint obj)
    {
        if (obj == 0 || World.Get(obj) is not { WeenieClassId: UstWcid }) return;
        if (!World.Inventory().Any(o => o.Id == obj)) return;
        OpenSalvagePanelWith(obj);
    }

    private void OpenSalvagePanelWith(uint tool)
    {
        if (tool != _salvTool) _salvItems.Remove(tool);
        if (TraceActions && (!_salvOpen || tool != _salvTool)) Log($"[salvage] panel open, tool 0x{tool:X8}");
        _salvOpen = true;
        _salvTool = tool;
    }

    /// <summary>
    /// SalvagePanelAddItem: false for item 0 or a panel never opened; otherwise true, and the item
    /// goes in when the panel takes it (carried, not the tool, not already in).
    /// </summary>
    public bool SalvagePanelAddItem(uint item)
    {
        if (item == 0 || !_salvOpen) return false;
        string? why = item == _salvTool ? "the tool"
            : _salvItems.Contains(item) ? "already in the panel"
            : !World.Inventory().Any(o => o.Id == item) ? "not carried"
            : null;
        if (why != null)
        {
            if (TraceActions) Log($"[salvage] panel keeps 0x{item:X8} out ({why})");
            return true;
        }
        _salvItems.Add(item);
        return true;
    }

    /// <summary>
    /// SalvagePanelExecute (the Salvage button): false for a panel never opened; otherwise true. With
    /// items still carried it sends one 0x027D (the tool, the items) and the panel empties.
    /// </summary>
    public bool SalvagePanelExecute()
    {
        if (!_salvOpen) return false;
        var carried = new HashSet<uint>(World.Inventory().Select(o => o.Id));
        var items = _salvItems.Where(carried.Contains).ToList();
        _salvItems.Clear();
        if (items.Count == 0 || Session.State != SessionState.InWorld) return true;
        Session.Salvage(_salvTool, items);
        if (TraceActions) Log($"[salvage] salvage 0x{_salvTool:X8}: {items.Count} item(s)");
        return true;
    }
}
