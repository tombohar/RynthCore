// ============================================================================
//  RynthCore.Headless - Session/ClientSession.Actions.cs
//  What only our own client adds to the actions in GameSession.cs. Movement is in
//  ClientSession.Movement.cs.
// ============================================================================

using RynthCore.Headless.Messages;
using RynthCore.Headless.World;

namespace RynthCore.Headless.Session;

public sealed partial class ClientSession
{
    /// <summary>Picks an item up into the main pack (the server asks us to walk over first if needed).</summary>
    public void PickUp(uint item) => MoveItem(item, PlayerId, 0);

    /// <summary>A game action built elsewhere (an adapter relay), numbered like our own.</summary>
    public void SendGameAction(uint type, ReadOnlySpan<byte> payload) => SendAction(type, payload);

    /// <summary>
    /// A position moved to (x, y) in <paramref name="p"/>'s landblock frame. Outdoors the cell
    /// (and, past an edge, the landblock) is recomputed; indoors the cell is kept.
    /// </summary>
    internal static WorldPosition Relocate(WorldPosition p, float x, float y)
    {
        if ((p.Cell & 0xFFFF) >= 0x100)
            return p with { X = x, Y = y };
        int lbx = (int)(p.Cell >> 24), lby = (int)((p.Cell >> 16) & 0xFF);
        while (x < 0 && lbx > 0) { x += 192; lbx--; }
        while (x >= 192 && lbx < 254) { x -= 192; lbx++; }
        while (y < 0 && lby > 0) { y += 192; lby--; }
        while (y >= 192 && lby < 254) { y -= 192; lby++; }
        x = Math.Clamp(x, 0, 191.999f);
        y = Math.Clamp(y, 0, 191.999f);
        uint cell = (uint)((int)(x / 24) * 8 + (int)(y / 24) + 1);
        return p with { Cell = ((uint)lbx << 24) | ((uint)lby << 16) | cell, X = x, Y = y };
    }
}
