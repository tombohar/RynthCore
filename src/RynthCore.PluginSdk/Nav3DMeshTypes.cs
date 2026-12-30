using System;
using System.Runtime.InteropServices;

namespace RynthCore.PluginSdk;

/// <summary>A corner of a v107 <see cref="RynthCoreHost.Nav3DAddMesh"/> triangle (24 bytes).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Nav3DVertex
{
    /// <summary>East, height, north, in metres in the player's landblock (the Nav3D frame).</summary>
    public float X, Y, Z;
    /// <summary>0xAARRGGBB; the colour is shaded between a triangle's corners.</summary>
    public uint Argb;
    /// <summary>
    /// Metres from there along the camera's right and up, applied in every frame drawn: a shape made of these faces the
    /// camera. 0, 0 for a corner fixed in the world.
    /// </summary>
    public float Right, Up;
}

/// <summary>How a v107 mesh is drawn.</summary>
[Flags]
public enum Nav3DMeshFlags : uint
{
    None = 0,
    /// <summary>The colours add to the picture, as light does, instead of covering it.</summary>
    Additive = 1,
    /// <summary>Drawn only where the world hides it: the part seen through walls and hills.</summary>
    Hidden = 2,
}
