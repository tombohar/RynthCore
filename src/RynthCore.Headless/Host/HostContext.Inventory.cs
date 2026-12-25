// ============================================================================
//  RynthCore.Headless - Host/HostContext.Inventory.cs
//  The engine's Inventory panel (InventoryModel, linked into HostUi unchanged)
//  reads the player's items and acts on them through the client hooks HostUi's
//  Shims/Inventory.cs answers with this (HostBridge.Inventory, HostUiLink):
//
//    items    the player's own items: in the main pack, in a side pack, or worn
//             (World container / wielder); each one's weenie header as the engine's
//             ItemPwdFields, read through ObjectProps (the client's own stack size,
//             container, wielder and wielded location win, as in the engine)
//    player   burden (5), pyreals (20), carrying augmentations, pack slots: its
//             property tables; Strength buffed through the character sheet
//    actions  the Act* sends the plugin API uses: use, move or put at a slot, split,
//             wield, give, select; drop (DropItem 0x001B) is ActDrop here
//    answers  UseDone and WeenieError sequences (HostContext.Actions)
//
//  The panel runs on the frame (HostDashboard.BeginFrame), on the thread that ticks
//  the plugins, so every read here is that thread's, like the plugin API's.
// ============================================================================

using RynthCore.Engine.Compatibility;
using RynthCore.Headless.Host.Objects;
using RynthCore.Headless.World;
using RynthCore.HostUi;

namespace RynthCore.Headless.Host;

public sealed partial class HostContext
{
    /// <summary>DropItem (0x001B): the item to the ground at the player's feet.</summary>
    public bool ActDrop(uint obj)
    {
        if (!ActInWorld || obj == 0) return false;
        Session.Drop(obj);
        return true;
    }

    /// <summary>
    /// The spell bar's favourites: the eight tabs as the server's PlayerDescription sent them (null before it,
    /// or out of the world). AC keeps a change made in its bar to itself until the next login.
    /// </summary>
    internal uint[][]? SpellBarTabs()
    {
        if (!ActInWorld || World.Player.Description is not { } pd) return null;
        var tabs = new uint[8][];
        for (int i = 0; i < 8; i++) tabs[i] = i < pd.SpellBars.Length ? pd.SpellBars[i].ToArray() : Array.Empty<uint>();
        return tabs;
    }

    /// <summary>
    /// A cast as AC's spell bar makes it (the engine's EnqueueCast with target 0, AC's ClientMagicSystem::CastSpell):
    /// a spell cast on yourself goes on you, any other on the selected target; with none selected AC refuses
    /// ("You must select a suitable target") and nothing is sent. A target given is cast on as asked.
    /// </summary>
    internal bool CastFromBar(uint target, uint spellId)
    {
        if (!ActInWorld || spellId == 0) return false;
        if (target != 0) return ActCast(target, (int)spellId);
        if (Spells?.Get(spellId) is { SelfTargeted: true }) return ActCast(0, (int)spellId);
        uint selected = SelectedId;
        if (selected == 0 || selected == World.Player.Id)
        {
            ActWriteToChat("You must select a suitable target", 0);
            return true;   // AC took the click and said why, as its own bar does
        }
        return ActCast(selected, (int)spellId);
    }

    /// <summary>The Inventory panel's reads and actions over this context (HostUiLink).</summary>
    internal IHostInventory InventorySource() => new InventoryReads(this);

    private sealed class InventoryReads : IHostInventory
    {
        private readonly HostContext _c;

        public InventoryReads(HostContext c) => _c = c;

        private WorldState World => _c.World;

        public uint PlayerId => _c.ActInWorld && _c.PlayerKnown ? World.Player.Id : 0;
        public uint GroundContainer => _c.ActInWorld ? _c.GroundContainer : 0;

        public int CollectOwned(uint container, Span<uint> dest)
        {
            if (container == 0) return 0;
            int n = 0;
            foreach (WorldObject o in World.Objects.Values)
            {
                if (n >= dest.Length) break;
                if (o.Id != container && (o.ContainerId == container || o.WielderId == container)) dest[n++] = o.Id;
            }
            return n;
        }

        public bool TryReadItem(uint id, out ClientObjectHooks.ItemPwdFields f)
        {
            f = default;
            if (World.Get(id) is not { } o || !ObjectProps.Created(o)) return false;
            ObjectProps.TryGetDataId(o, 28, out uint spell);
            f = new ClientObjectHooks.ItemPwdFields
            {
                Wcid = o.WeenieClassId,
                Icon = o.Icon,
                Container = o.ContainerId,
                Wielder = o.WielderId,
                ValidLocations = (uint)Int(o, 9),
                Location = o.WieldedLocation,
                Type = o.ItemType,
                Value = (uint)Int(o, 19),
                Useability = (uint)Int(o, 16),
                StackSize = (uint)Math.Max(Int(o, 12), 0),
                MaxStackSize = (uint)Math.Max(Int(o, 11), 0),
                Bitfield = o.Desc.DescriptionFlags,
                SpellId = spell,
                ItemsCapacity = Int(o, 6),
                Burden = Int(o, 5),
                MaterialType = Int(o, 131),
                Structure = Int(o, 92),
                MaxStructure = Int(o, 91),
                Workmanship = o.Desc.Workmanship is float w && float.IsFinite(w) ? w : 0f,
            };
            return true;
        }

        private static int Int(WorldObject o, uint stype) => ObjectProps.TryGetInt(o, stype, out int v) ? v : 0;

        public bool TryGetInt(uint id, uint stype, out int value)
        {
            value = 0;
            return World.Get(id) is { } o && ObjectProps.TryGetInt(o, stype, out value);
        }

        public bool TryGetBool(uint id, uint stype, out bool value)
        {
            value = false;
            return World.Get(id) is { } o && ObjectProps.TryGetBool(o, stype, out value);
        }

        public bool TryGetFloat(uint id, uint stype, out double value)
        {
            value = 0;
            return World.Get(id) is { } o && ObjectProps.TryGetFloat(o, stype, out value);
        }

        public bool TryGetString(uint id, uint stype, out string value)
        {
            value = string.Empty;
            return World.Get(id) is { } o && ObjectProps.TryGetString(o, stype, out value);
        }

        public bool TryGetItemType(uint id, out uint type)
        {
            type = 0;
            if (World.Get(id) is not { } o || o.ItemType == 0) return false;
            type = o.ItemType;
            return true;
        }

        public bool TryGetAttribute(uint id, uint stype, int raw, out uint value)
        {
            value = 0;
            if (id != World.Player.Id || !_c.PlayerKnown || stype is < 1 or > 6) return false;
            var sheet = _c.Sheet();
            if (!sheet.HasAttribute(stype)) return false;
            value = raw != 0 ? sheet.AttributeBase(stype) : sheet.AttributeBuffed(stype);
            return true;
        }

        public bool HasAppraisalData(uint id) => _c.HasAppraisalData(id);

        public int SpellIds(uint id, uint[] output, int max)
        {
            uint[]? spells = _c.IdentifySpells(id);
            if (spells == null) return 0;
            int n = Math.Min(Math.Min(max, output.Length), spells.Length);
            Array.Copy(spells, output, n);
            return n;
        }

        public bool RequestId(uint id)
        {
            if (!_c.ActInWorld || id == 0) return false;
            _c.Session.Identify(id);
            return true;
        }

        public bool Use(uint id) => _c.ActUse(id);
        public bool Move(uint id, uint container, int slot, int amount) => _c.ActMoveItemInternal(id, container, slot, Math.Max(1, amount));
        public bool PutInContainer(uint id, uint container, int placement) => _c.ActPutItemInContainer(id, container, placement) != 0;
        public bool Split(uint id, uint container, int slot, int amount) => _c.ActSplitStack(id, container, slot, amount);
        public bool Wield(uint id, uint equipMask) => _c.ActWield(id, equipMask);
        public bool Drop(uint id) => _c.ActDrop(id);
        public bool Give(uint id, uint target, int amount) => _c.ActGive(id, target, amount);
        public bool OwnedContainerFull(uint container) => _c.IsFullOwnedContainer(container, 0);
        public bool Select(uint id) => _c.ActSetSelected(id);

        public int UseDoneSeq => _c.UseDoneSeq;
        public (int Seq, uint Error) LastUseDone => _c.LastUseDone;
        public (int Seq, uint Error, uint EventType, uint ObjectId) LastWeenieError => _c.LastWeenieError;
    }
}
