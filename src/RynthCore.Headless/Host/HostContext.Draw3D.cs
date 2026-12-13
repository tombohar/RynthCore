// ============================================================================
//  RynthCore.Headless - Host/HostContext.Draw3D.cs
//  Shapes in the world (Nav3D: RynthAi's route lines and rings, RynthNav's, RynthVision's slope and
//  water overlay) and the client's camera (WorldToScreen, GetViewportSize), for a client that offers
//  "draw3d" (RynthLink draft 0.5). The engine draws these itself (D3D9/Nav3DRenderer.cs,
//  GameMatrixCapture.cs); here they go to the client, which draws them in its own world.
//
//  Frame: as the engine's contract says, plugins give points in the player's landblock, D3D axes:
//  X east, Y up, Z north, metres from the landblock's south-west corner. Each tick's set is sent
//  with that landblock (DRAW3D), so the client can place it whatever its own frame. The client's
//  CAMERA says which landblock its view-projection matrix is relative to; WorldToScreen shifts a
//  point by the landblocks between (192 m each) before projecting, as the engine's renderer does.
//
//  Ticks: PluginHost clears the set before the plugins tick and commits it after (the engine's pump
//  does ClearFrame / CommitFrame); Nav3DClear clears it too, as in the engine. A commit that equals
//  the last one sent sends nothing. Limits are the engine's (256 rings, 512 lines, 8192 triangles).
// ============================================================================

using System.Buffers.Binary;

namespace RynthCore.Headless.Host;

public sealed partial class HostContext
{
    public const int MaxRings = 256, MaxLines = 512, MaxTriangles = 8192;
    public const byte ShapeLine = 1, ShapeRing = 2, ShapeTriangle = 3;
    private const float LandblockSize = 192f;

    private readonly MemoryStream _shapes = new();
    private int _shapeCount, _rings, _lines, _triangles;
    private byte[] _lastSent = Array.Empty<byte>();
    private bool _drawnOnce;

    // The client's camera (CAMERA): row-vector view-projection in its landblock's frame.
    private readonly float[] _viewProj = new float[16];
    private uint _cameraLandblock;
    private float _viewW, _viewH;
    private bool _hasCamera;

    /// <summary>True when the client draws shapes (it offered "draw3d"); the slots answer as without a camera otherwise.</summary>
    public bool Draws3D { get; set; }

    /// <summary>The player's landblock (cell's high 16 bits, as 0xXXYY0000), 0 when unknown.</summary>
    public uint PlayerLandblock => World.PlayerObject?.Position is { } p ? p.Cell & 0xFFFF0000u : 0;

    // ── the plugins' side ──────────────────────────────────────────────────

    /// <summary>Before the plugins tick (and Nav3DClear): an empty set.</summary>
    public void Draw3DClear()
    {
        _shapes.SetLength(0);
        _shapeCount = _rings = _lines = _triangles = 0;
    }

    public void Draw3DLine(float x1, float y1, float z1, float x2, float y2, float z2, float thickness, uint argb)
    {
        if (_lines >= MaxLines) return;
        _lines++;
        Shape(ShapeLine, argb, x1, y1, z1, x2, y2, z2, thickness);
    }

    public void Draw3DRing(float x, float y, float z, float radius, float thickness, float height, uint argb)
    {
        if (_rings >= MaxRings) return;
        _rings++;
        Shape(ShapeRing, argb, x, y, z, radius, thickness, height);
    }

    public void Draw3DTriangle(float x1, float y1, float z1, float x2, float y2, float z2, float x3, float y3, float z3, uint argb)
    {
        if (_triangles >= MaxTriangles) return;
        _triangles++;
        Shape(ShapeTriangle, argb, x1, y1, z1, x2, y2, z2, x3, y3, z3);
    }

    private void Shape(byte kind, uint argb, params float[] values)
    {
        Span<byte> b = stackalloc byte[5 + 4 * 9];
        b[0] = kind;
        BinaryPrimitives.WriteUInt32LittleEndian(b.Slice(1), argb);
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(b.Slice(5 + 4 * i), float.IsFinite(values[i]) ? values[i] : 0f);
        _shapes.Write(b.Slice(0, 5 + 4 * values.Length));
        _shapeCount++;
    }

    /// <summary>
    /// After the plugins tick: the DRAW3D body to send (u32 landblock, u32 count, the shapes), or null when it
    /// equals the last one sent or the client doesn't draw shapes.
    /// </summary>
    public byte[]? Draw3DCommit()
    {
        if (!Draws3D) return null;
        var body = new byte[8 + _shapes.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(body, _shapeCount == 0 ? 0 : PlayerLandblock);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4), (uint)_shapeCount);
        _shapes.GetBuffer().AsSpan(0, (int)_shapes.Length).CopyTo(body.AsSpan(8));
        if (_drawnOnce && body.AsSpan().SequenceEqual(_lastSent)) return null;
        if (!_drawnOnce && _shapeCount == 0) return null;   // nothing was ever drawn: nothing to clear
        _drawnOnce = true;
        _lastSent = body;
        return body;
    }

    // ── the client's camera ────────────────────────────────────────────────

    /// <summary>CAMERA: u32 landblock, 16 x f32 view-projection (row vectors), f32 width, f32 height. False when malformed.</summary>
    public bool SetCamera(ReadOnlySpan<byte> body)
    {
        if (body.Length < 4 + 16 * 4 + 8) return false;
        float[] m = new float[16];
        for (int i = 0; i < 16; i++)
        {
            m[i] = BinaryPrimitives.ReadSingleLittleEndian(body.Slice(4 + 4 * i));
            if (!float.IsFinite(m[i])) return false;
        }
        float w = BinaryPrimitives.ReadSingleLittleEndian(body.Slice(68)), h = BinaryPrimitives.ReadSingleLittleEndian(body.Slice(72));
        if (!(w >= 1f && h >= 1f && w <= 65535f && h <= 65535f)) return false;
        m.CopyTo(_viewProj, 0);
        _cameraLandblock = BinaryPrimitives.ReadUInt32LittleEndian(body) & 0xFFFF0000u;
        (_viewW, _viewH) = (w, h);
        _hasCamera = true;
        return true;
    }

    /// <summary>A point in the player's landblock (D3D axes) to pixels in the client's view, as the engine's GameMatrixCapture does.</summary>
    public bool WorldToScreen(float x, float y, float z, out float sx, out float sy)
    {
        sx = sy = 0f;
        if (!_hasCamera) return false;
        uint player = PlayerLandblock;
        if (player != 0 && _cameraLandblock != 0 && player != _cameraLandblock)
        {
            x += ((int)(player >> 24) - (int)(_cameraLandblock >> 24)) * LandblockSize;
            z += ((int)((player >> 16) & 0xFF) - (int)((_cameraLandblock >> 16) & 0xFF)) * LandblockSize;
        }
        float[] m = _viewProj;
        float cx = x * m[0] + y * m[4] + z * m[8] + m[12];
        float cy = x * m[1] + y * m[5] + z * m[9] + m[13];
        float cw = x * m[3] + y * m[7] + z * m[11] + m[15];
        if (cw <= 0.001f) return false;
        sx = (cx / cw + 1f) * 0.5f * _viewW;
        sy = (1f - cy / cw) * 0.5f * _viewH;
        return true;
    }

    /// <summary>The client's view size in pixels, from its CAMERA.</summary>
    public bool ViewportSize(out uint width, out uint height)
    {
        (width, height) = _hasCamera ? ((uint)_viewW, (uint)_viewH) : (0u, 0u);
        return _hasCamera;
    }
}
