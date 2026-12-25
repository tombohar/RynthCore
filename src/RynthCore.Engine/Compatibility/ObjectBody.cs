// ============================================================================
//  RynthCore.Engine - Compatibility/ObjectBody.cs
//  An object's model id and size as AC's own physics has them (plugin API v105,
//  GetObjectBody), and the character's option flags (GetCharacterOptions).
//
//  Reads only, the fields these functions of the client return:
//    CPhysicsObj::GetSetupID 0x0050F430, GetHeight 0x0050F4B0, GetRadius
//    0x0050F490: part_array +0x10, then CPartArray's setup +0x54 and scale.z
//    +0x68 (0x005195E0, 0x00518BE0, 0x00518BD0), then CSetup's id +0x28,
//    height +0x60 and radius +0x64. ACE works out the same height from the same
//    setup and scale and aims every projectile by it.
//    PlayerModule's options_ +0x8C and options2_ +0x90 (UseFastMissiles
//    0x005D4470 is bit 0x10000 of the second).
//
//  Pure: the caller gives it a way to read memory (tools/ObjectBodyTests feeds
//  it blocks laid out like the client's).
// ============================================================================

using System;

namespace RynthCore.Engine.Compatibility;

internal static class ObjectBody
{
    internal readonly record struct Size(uint SetupId, float Height, float Radius);

    /// <summary>Whether <c>length</c> bytes at an address can be read.</summary>
    internal delegate bool CanRead(uint address, int length);
    /// <summary>The four bytes at an address (asked only after <see cref="CanRead"/>).</summary>
    internal delegate uint Read32(uint address);

    internal const int PartArrayOffset = 0x10, SetupOffset = 0x54, ScaleZOffset = 0x68;
    internal const int SetupIdOffset = 0x28, SetupHeightOffset = 0x60, SetupRadiusOffset = 0x64;
    internal const int Options1Offset = 0x8C, Options2Offset = 0x90;
    // A freed block's leftovers aren't a size: nothing AC places is this tall.
    internal const float MostMetres = 500f;

    /// <summary>The body of the CPhysicsObj at <paramref name="physicsObj"/>. False: no parts (yet), or what is there is no setup.</summary>
    internal static bool TryRead(uint physicsObj, CanRead canRead, Read32 read, out Size size)
    {
        size = default;
        if (physicsObj == 0 || !canRead(physicsObj + PartArrayOffset, 4)) return false;
        uint parts = read(physicsObj + PartArrayOffset);
        if (parts == 0 || !canRead(parts + SetupOffset, ScaleZOffset + 4 - SetupOffset)) return false;
        uint setup = read(parts + SetupOffset);
        float scale = BitConverter.UInt32BitsToSingle(read(parts + ScaleZOffset));
        if (setup == 0 || !canRead(setup + SetupIdOffset, SetupRadiusOffset + 4 - SetupIdOffset)) return false;
        uint id = read(setup + SetupIdOffset);
        // A setup from the dat, or one the client made itself around a single part (no id).
        if (id != 0 && (id >> 24) != 0x02) return false;
        float height = BitConverter.UInt32BitsToSingle(read(setup + SetupHeightOffset)) * scale;
        float radius = BitConverter.UInt32BitsToSingle(read(setup + SetupRadiusOffset)) * scale;
        if (!(height >= 0f && height <= MostMetres && radius >= 0f && radius <= MostMetres)) return false;   // NaN too
        size = new Size(id, height, radius);
        return true;
    }

    /// <summary>The character's two option words from its PlayerModule.</summary>
    internal static bool TryReadOptions(uint playerModule, CanRead canRead, Read32 read, out uint options1, out uint options2)
    {
        options1 = options2 = 0;
        if (playerModule == 0 || !canRead(playerModule + Options1Offset, 8)) return false;
        options1 = read(playerModule + Options1Offset);
        options2 = read(playerModule + Options2Offset);
        return true;
    }
}
