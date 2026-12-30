// ============================================================================
//  RynthCore.Engine - D3D9/NavMesh.cs
//  One tick's v107 meshes (Nav3DAddMesh): triangles with a colour at every corner, drawn blended or as light
//  (additive), in front of the world or only where something hides them, with corners that can be pushed out
//  along the camera's own axes so a shape faces the camera in every frame drawn, not just every plugin tick.
//  The arrays grow with what is submitted. Part of Nav3DRenderer's triple buffer: the pump fills a pending
//  one, the render thread reads a committed one.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RynthCore.Engine.D3D9;

/// <summary>A mesh corner (24 bytes). Mirrors RynthCore.PluginSdk.Nav3DVertex.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct NavMeshVertex
{
    /// <summary>East, height, north: the Nav3D frame.</summary>
    public float X, Y, Z;
    public uint Argb;
    /// <summary>Metres along the camera's right and up from there; 0, 0 for a corner fixed in the world.</summary>
    public float Right, Up;
}

internal sealed class NavMesh
{
    /// <summary>Colours add to the picture (light) instead of covering it.</summary>
    public const uint Additive = 1;
    /// <summary>Drawn only where the world hides it (seen through walls and hills); without it, only where it doesn't.</summary>
    public const uint Hidden = 2;
    public const uint KnownFlags = Additive | Hidden;

    /// <summary>Against a runaway plugin only: 24 MB a tick.</summary>
    public const int MaxVertices = 1 << 20;

    internal readonly record struct Batch(int First, int Count, uint Flags);

    private NavMeshVertex[] _vertices = Array.Empty<NavMeshVertex>();
    private readonly List<Batch> _batches = new();

    public int Count { get; private set; }
    public IReadOnlyList<Batch> Batches => _batches;
    public ReadOnlySpan<NavMeshVertex> Vertices => _vertices.AsSpan(0, Count);

    public void Reset() { Count = 0; _batches.Clear(); }

    /// <summary>
    /// Adds triangles (three corners each). All or nothing: false for a count that isn't whole triangles, flags this
    /// engine doesn't know, or no room. Meshes draw in the order added; neighbours with the same flags draw in one call.
    /// </summary>
    public bool Add(ReadOnlySpan<NavMeshVertex> corners, uint flags)
    {
        if (corners.Length == 0 || corners.Length % 3 != 0 || (flags & ~KnownFlags) != 0 || corners.Length > MaxVertices - Count) return false;
        if (_vertices.Length < Count + corners.Length)
            Array.Resize(ref _vertices, Math.Max(Count + corners.Length, Math.Max(3072, _vertices.Length * 2)));
        corners.CopyTo(_vertices.AsSpan(Count));
        if (_batches.Count > 0 && _batches[^1].Flags == flags)
            _batches[^1] = _batches[^1] with { Count = _batches[^1].Count + corners.Length };
        else
            _batches.Add(new Batch(Count, corners.Length, flags));
        Count += corners.Length;
        return true;
    }

    /// <summary>Where a corner is with the camera's axes (unit, in the Nav3D frame) as they are this frame.</summary>
    public static (float X, float Y, float Z) Place(in NavMeshVertex v, float rx, float ry, float rz, float ux, float uy, float uz) =>
        (v.X + rx * v.Right + ux * v.Up, v.Y + ry * v.Right + uy * v.Up, v.Z + rz * v.Right + uz * v.Up);
}
