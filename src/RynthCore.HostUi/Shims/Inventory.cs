// ============================================================================
//  RynthCore.HostUi - Shims/Inventory.cs
//  The client hooks the engine's InventoryModel (linked unchanged) reads and acts
//  through, answered from rynth-host's world model and sent through HostContext's
//  Act* methods (HostBridge.Inventory, filled by Adapter/HostUiLink.cs):
//
//    reads    the player's items (container or wielder), each item's weenie header
//             (ItemPwdFields), int properties, names, item types, Strength
//    actions  use, move (PutItemInContainer at a slot, or a whole move), split,
//             wield, drop, give, identify: each one game action, as the client sends it
//    answers  UseDone and WeenieError sequences (the model's "the server answered")
//
//  The client's pending-request slot and attack flag (ClientActionGates) are AC
//  memory; there is none here, so IsRequestGateAvailable is false and the model
//  runs as the engine does without them: an action ends on its effect, a refusal,
//  or its timeout. Vendor buying from the panel (VendorTrade) and the Aelrynth
//  vault (VaultFeed) are not in rynth-host: no vendor snapshot, no vault.
// ============================================================================

using System;
using RynthCore.HostUi;

namespace RynthCore.HostUi
{
    /// <summary>What the Inventory panel reads and does, from rynth-host's world (one client: the one attached last).</summary>
    internal interface IHostInventory
    {
        uint PlayerId { get; }
        /// <summary>The ids whose container or wielder is <paramref name="container"/>; the count written.</summary>
        int CollectOwned(uint container, Span<uint> dest);
        bool TryReadItem(uint id, out Engine.Compatibility.ClientObjectHooks.ItemPwdFields fields);
        bool TryGetInt(uint id, uint stype, out int value);
        bool TryGetBool(uint id, uint stype, out bool value);
        bool TryGetFloat(uint id, uint stype, out double value);
        bool TryGetString(uint id, uint stype, out string value);
        bool TryGetItemType(uint id, out uint type);
        /// <summary>The player's attribute (1..6): buffed (raw 0) or base (raw 1).</summary>
        bool TryGetAttribute(uint id, uint stype, int raw, out uint value);
        bool HasAppraisalData(uint id);
        int SpellIds(uint id, uint[] output, int max);
        bool RequestId(uint id);

        bool Use(uint id);
        bool Move(uint id, uint container, int slot, int amount);
        bool PutInContainer(uint id, uint container, int placement);
        bool Split(uint id, uint container, int slot, int amount);
        bool Wield(uint id, uint equipMask);
        bool Drop(uint id);
        bool Give(uint id, uint target, int amount);
        bool OwnedContainerFull(uint container);
        /// <summary>Select an object in the game (the client shows it as selected).</summary>
        bool Select(uint id);
        /// <summary>The container open on the ground (ViewContents, 0 when none or closed).</summary>
        uint GroundContainer { get; }

        int UseDoneSeq { get; }
        (int Seq, uint Error) LastUseDone { get; }
        (int Seq, uint Error, uint EventType, uint ObjectId) LastWeenieError { get; }
    }
}

namespace RynthCore.Engine.Compatibility
{
    internal static partial class ClientObjectHooks
    {
        internal struct ItemPwdFields
        {
            public uint Wcid, Icon, Container, Wielder, ValidLocations, Location, Type, Value, Useability,
                StackSize, MaxStackSize, Bitfield, SpellId;
            public int ItemsCapacity, Burden, MaterialType;
            public int Structure, MaxStructure;
            public float Workmanship;
        }

        private static IHostInventory? Inv => HostBridge.Inventory;

        internal static bool TryReadItemFields(uint objectId, out ItemPwdFields f)
        {
            f = default;
            return Inv?.TryReadItem(objectId, out f) == true;
        }

        public static bool TryGetObjectIntProperty(uint objectId, uint stype, out int value)
        {
            value = 0;
            return Inv?.TryGetInt(objectId, stype, out value) == true;
        }

        public static bool TryGetObjectDoubleProperty(uint objectId, uint stype, out double value)
        {
            value = 0;
            return Inv?.TryGetFloat(objectId, stype, out value) == true;
        }

        public static bool TryGetObjectStringProperty(uint objectId, uint stype, out string value)
        {
            value = string.Empty;
            return Inv?.TryGetString(objectId, stype, out value) == true;
        }

        public static bool TryGetObjectName(uint objectId, out string name) => TryGetSnapshotName(objectId, out name);

        public static bool TryGetItemType(uint objectId, out uint typeFlags)
        {
            typeFlags = 0;
            return Inv?.TryGetItemType(objectId, out typeFlags) == true;
        }

        internal static int CollectOwnedIdsFromSnapshot(uint containerId, Span<uint> dest) => Inv?.CollectOwned(containerId, dest) ?? 0;

        public static bool TryGetObjectAttribute(uint objectId, uint stype, int raw, out uint value)
        {
            value = 0;
            return Inv?.TryGetAttribute(objectId, stype, raw, out value) == true;
        }
    }

    internal static partial class ClientHelperHooks
    {
        private static IHostInventory? Inv => HostBridge.Inventory;

        public static uint GetPlayerId() => Inv?.PlayerId ?? 0;
        /// <summary>The engine's: the container open on the ground (the Inventory's Chest zone and Move to).</summary>
        public static uint GetGroundContainerId() => Inv?.GroundContainer ?? 0;
        public static bool HasWieldItem => Inv != null;
        public static bool HasPutItemInContainer => Inv != null;
        public static bool HasGiveObjectTo => Inv != null;
        public static bool HasDropItem => Inv != null;
        public static bool UseObject(uint objectId) => Inv?.Use(objectId) == true;
        public static bool MoveItemInternal(uint objectId, uint targetContainerId, int slot, int amount) =>
            Inv?.Move(objectId, targetContainerId, slot, amount) == true;
        public static bool PutItemInContainerAt(uint objectId, uint containerId, int slot) =>
            Inv?.PutInContainer(objectId, containerId, slot) == true;
        public static bool SplitStackInternal(uint objectId, uint targetContainerId, int slot, int amount) =>
            Inv?.Split(objectId, targetContainerId, slot, amount) == true;
        public static bool WieldItem(uint objectId, uint equipMask) => Inv?.Wield(objectId, equipMask) == true;
        public static bool DropItem(uint objectId) => Inv?.Drop(objectId) == true;
        public static bool GiveObjectTo(uint objectId, uint targetId, int amount = 0) => Inv?.Give(objectId, targetId, amount) == true;
        internal static bool IsOwnedContainerFull(uint target) => Inv?.OwnedContainerFull(target) == true;

        /// <summary>AC's split-amount box on its toolbar: there is none here.</summary>
        public static bool TryReadSplitAmount(out int amount)
        {
            amount = 0;
            return false;
        }
    }

    /// <summary>AC's pending inventory request slot and attack flag: AC memory, not here (the model runs without the gate).</summary>
    internal static class ClientActionGates
    {
        public static bool IsRequestGateAvailable => false;

        public static bool TryReadPending(out uint type, out uint objectId, out double ageSeconds)
        {
            type = objectId = 0;
            ageSeconds = -1;
            return false;
        }

        public static bool TryReadAttacking(out bool attacking)
        {
            attacking = false;
            return false;
        }

        public static string RequestTypeName(uint type) => type switch
        {
            0 => "none",
            1 => "merge",
            2 => "split",
            3 => "move",
            4 => "pick up",
            5 => "put in container",
            6 => "drop",
            7 => "wield",
            9 => "give",
            10 => "vendor buy/sell",
            _ => $"request {type}",
        };
    }

    internal static class SmartBoxHooks
    {
        public static int GetUseDoneSeq() => HostBridge.Inventory?.UseDoneSeq ?? 0;

        public static bool TryGetLastUseDone(out int seq, out uint error)
        {
            (seq, error) = HostBridge.Inventory?.LastUseDone ?? (0, 0u);
            return seq != 0;
        }

        public static bool TryGetLastWeenieError(out int seq, out uint error, out uint eventType, out uint objectId)
        {
            (seq, error, eventType, objectId) = HostBridge.Inventory?.LastWeenieError ?? (0, 0u, 0u, 0u);
            return seq != 0;
        }
    }

    internal static class ClientActionHooks
    {
        /// <summary>Identify (0x00C8).</summary>
        public static bool RequestId(uint objectId) => HostBridge.Inventory?.RequestId(objectId) == true;
    }

    /// <summary>The identify data the model and the attribute filter read: the world's property tables (identify replies merged in).</summary>
    internal static class AppraisalHooks
    {
        public static bool HasAppraisalData(uint guid) => HostBridge.Inventory?.HasAppraisalData(guid) == true;

        public static int GetObjectSpellIds(uint guid, uint[] output, int maxCount) =>
            HostBridge.Inventory?.SpellIds(guid, output, Math.Min(maxCount, output.Length)) ?? 0;

        public static bool TryGetCachedIntProperty(uint guid, uint stype, out int value)
        {
            value = 0;
            return HostBridge.Inventory?.TryGetInt(guid, stype, out value) == true;
        }

        public static bool TryGetCachedBoolProperty(uint guid, uint stype, out bool value)
        {
            value = false;
            return HostBridge.Inventory?.TryGetBool(guid, stype, out value) == true;
        }

        public static bool TryGetCachedDoubleProperty(uint guid, uint stype, out double value)
        {
            value = 0;
            return HostBridge.Inventory?.TryGetFloat(guid, stype, out value) == true;
        }
    }

    // ── Vendor buying from the panel: not in rynth-host (no vendor is ever open here) ──

    internal sealed class VendorItemInfo
    {
        public uint ObjectId, Wcid, ItemType, IconId;
        public int Amount, StackSize, MaxStackSize, Value, Burden;
        public uint Bitfield;
        public int ItemsCapacity, ContainersCapacity;
        public string Name = string.Empty;
        public bool Unlimited => Amount < 0;
        public int UnitValue => StackSize > 1 ? Value / StackSize : Value;
    }

    internal sealed class VendorSnapshot
    {
        public uint VendorId;
        public float BuyRate, SellRate;
        public string Name = string.Empty;
        public VendorItemInfo[] Items = Array.Empty<VendorItemInfo>();

        public VendorItemInfo? Find(uint objectId)
        {
            foreach (VendorItemInfo it in Items)
                if (it.ObjectId == objectId)
                    return it;
            return null;
        }
    }

    internal static class VendorTrade
    {
        public static VendorSnapshot? TradableSnapshot => null;
        public static bool IsVendorItem(uint id) => false;
        public static long MoneyFor(VendorSnapshot snap) => 0;
        public static string CurrencyName(VendorSnapshot snap) => "Pyreals";
        public static (uint Seq, int State, int Result, string Message) LastStatus() => (0, 0, 0, "buying isn't in rynth-host");
        public static uint RequestBuy(uint vendorId, ReadOnlySpan<uint> ids, ReadOnlySpan<int> amounts, bool echo = false) => 0;

        internal static void EstimateBuy(VendorItemInfo item, int amount, float sellRate,
            out long cost, out long slots, out bool containerSlot, out long burden)
        {
            cost = slots = burden = 0;
            containerSlot = false;
        }

        internal static int UnitPrice(VendorItemInfo item, float sellRate) => 0;
    }

    // ── The Aelrynth vault: never Aelrynth here ──

    internal sealed class VaultSnapshot
    {
        public required Net.VaultItem[] Items { get; init; }
        public required int Max { get; init; }
        public required long ReceivedMs { get; init; }
    }

    internal static class VaultFeed
    {
        public static bool Available => false;
        public static bool Awaiting => false;
        public static bool Unsupported => true;
        public static string Status => "The vault is not open on this server.";
        public static VaultSnapshot? Snapshot => null;
        public static void RequestRefresh() { }
        public static void ViewOpened() { }
        public static void Withdraw(Net.VaultItem item) { }
    }
}

namespace RynthCore.Engine.Compatibility
{
    /// <summary>
    /// The character the per-character files are kept for (Item Count's item_huds.txt): the world name the
    /// server reports (the engine's is the launcher's server name) and the character in the world.
    /// </summary>
    internal static class SessionStateRegistry
    {
        internal static string LastCharacterName => HostBridge.Character().Character;
        internal static string LastServerName => HostBridge.Character().Server;
    }

    /// <summary>AC's own windows (its backpack): AC's UI, not here.</summary>
    internal static class AcPanels
    {
        public enum Op { Toggle = 0, Open = 1, Close = 2 }
        public static string Status => "AC's windows are the game client's";
        public static bool CanToggle => false;
        public static bool Enqueue(uint id, Op op) => false;
    }

    /// <summary>A drag out of AC's own item lists: there are none here.</summary>
    internal static class UiElementHooks
    {
        public static uint CurrentDragObject => 0;
    }

    internal static partial class AcMainThreadQueue
    {
        /// <summary>A click on an item selects it in the game (the client is told, as a plugin's SetSelectedObjectId).</summary>
        public static bool EnqueueSetSelectedObject(uint id) => HostBridge.Inventory?.Select(id) == true;

        /// <summary>The same, from a list on the screen (a Sense row).</summary>
        public static bool EnqueueOverlaySelect(uint id) => EnqueueSetSelectedObject(id);
    }
}

namespace RynthCore.Engine.ImGuiBackend
{
    /// <summary>
    /// The engine's point sampling for icon draws is a draw-list callback its DX9 backend answers;
    /// the draw data sent to a client carries no callbacks, so icons draw with the client's own sampling.
    /// </summary>
    internal static class IconSampling
    {
        public static void Begin(ImGuiNET.ImDrawListPtr dl) { }
        public static void End(ImGuiNET.ImDrawListPtr dl) { }
    }

    /// <summary>Items dropped on a panel from AC's own windows, and engine drags onto them: AC's UI, not here.</summary>
    internal static class UiDropTargets
    {
        public static uint EngineDragObject { get; set; }
        public static bool AnyDragInProgress => EngineDragObject != 0;
        public static void Publish(string key, string panelTitle, System.Numerics.Vector2 min, System.Numerics.Vector2 max, bool accepting,
            Predicate<uint>? accepts = null) { }
        public static bool TryClaim(uint itemId, uint spellId, out string key) { key = string.Empty; return false; }
        public static bool TryTake(string key, out uint itemId) { itemId = 0; return false; }
        public static bool IsCursorOver(string key) => false;
    }

    /// <summary>A drag from a popped-out panel into the game window: no pop-outs here.</summary>
    internal static class ItemDragBridge
    {
        public static void NotePopOutDrag(uint itemId) { }
        public static void EndPopOutDrag() { }
    }

    namespace Panels
    {
        /// <summary>The loot window's drag onto the Inventory's packs: the loot window isn't here, so nothing is dragged.</summary>
        internal static class LootDropTargets
        {
            public static uint Dragging;
            public static void BeginFrame() { }
            public static void Add(System.Numerics.Vector2 min, System.Numerics.Vector2 max, uint packId, string name) { }
        }
    }
}

namespace RynthCore.Engine.Net
{
    internal sealed class VaultItem
    {
        public uint Id, Wcid, Icon, Underlay, Overlay, ItemType, Effects;
        public int Stack = 1, MaxStack;
        public string Name = string.Empty;
    }
}
