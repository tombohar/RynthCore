// ============================================================================
//  RynthCore.Headless - Host/HostContext.Surroundings.cs
//  The objects around the character and where it stands, for the engine's panels
//  that read them (Sense, the Ranges drawer's selected monster, the Meta and Nav
//  editors' "where I am now"): HostUi's IHostWorld over the world model. In the
//  engine these are main-thread snapshots of the client's object table; here they
//  are the world's own objects, read on the thread that ticks the plugins and
//  draws the panels, like everything the plugin API answers.
// ============================================================================

using RynthCore.Headless.Host.Objects;
using RynthCore.Headless.Messages;
using RynthCore.Headless.World;
using RynthCore.HostUi;

namespace RynthCore.Headless.Host;

public sealed partial class HostContext
{
    /// <summary>The world as HostUi's panels read it (HostUiLink).</summary>
    internal IHostWorld WorldSource() => new WorldReads(this);

    private sealed class WorldReads : IHostWorld
    {
        private readonly HostContext _c;

        public WorldReads(HostContext c) => _c = c;

        private WorldState World => _c.World;

        public bool Portaling => _c.Portaling;

        /// <summary>Not the stubs an inventory event made: the engine's table has only what a CreateObject described.</summary>
        public uint[] ObjectIds()
        {
            var ids = new List<uint>(World.Objects.Count);
            foreach (WorldObject o in World.Objects.Values)
                if (ObjectProps.Created(o)) ids.Add(o.Id);
            return ids.ToArray();
        }

        public bool TryGetHeader(uint id, out uint itemType, out uint bitfield, out uint container, out uint wielder, out uint wcid)
        {
            itemType = bitfield = container = wielder = wcid = 0;
            if (World.Get(id) is not { } o || !ObjectProps.Created(o)) return false;
            itemType = o.ItemType;
            bitfield = o.Desc.DescriptionFlags;
            container = o.ContainerId;
            wielder = o.WielderId;
            wcid = o.WeenieClassId;
            return true;
        }

        public bool TryGetPosition(uint id, out uint cell, out float x, out float y, out float z)
        {
            cell = 0;
            x = y = z = 0;
            if (World.Get(id)?.Position is not { } p || p.Cell == 0) return false;
            (cell, x, y, z) = (p.Cell, p.X, p.Y, p.Z);
            return true;
        }

        public bool TryGetAttackable(uint id, out bool attackable)
        {
            attackable = false;
            if (World.Get(id) is not { } o || !ObjectProps.Created(o)) return false;
            attackable = ObjectProps.IsAttackable(o, World.PlayerObject);
            return true;
        }

        public bool TryGetInstanceId(uint id, uint stype, out uint value)
        {
            value = 0;
            return World.Get(id) is { } o && ObjectProps.TryGetInstanceId(o, stype, out value);
        }

        public bool TryGetPlayerPose(out uint cell, out float x, out float y, out float z, out float qw, out float qz)
        {
            cell = 0;
            x = y = z = qw = qz = 0;
            if (World.Player.Id == 0 || World.PlayerObject?.Position is not { } p || p.Cell == 0) return false;
            (cell, x, y, z, qw, qz) = (p.Cell, p.X, p.Y, p.Z, p.Qw, p.Qz);
            return true;
        }
    }
}
