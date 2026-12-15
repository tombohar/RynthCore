// ImGui's draw data drawn in software: textured triangles (the font atlas, bilinear), clip rects
// and vertex colours, blended as the game's DX9 backend does (source over). And a PNG writer.

using System.IO.Compression;
using System.Numerics;
using ImGuiNET;

namespace MonsterPanelShots;

internal sealed unsafe class SoftRaster
{
    public readonly int Width, Height;
    private readonly float[] _rgb;   // r, g, b per pixel, 0..255
    private byte* _atlas;
    private int _atlasW, _atlasH;

    public SoftRaster(int width, int height, byte r, byte g, byte b)
    {
        Width = width;
        Height = height;
        _rgb = new float[width * height * 3];
        for (int i = 0; i < width * height; i++)
        {
            _rgb[i * 3] = r;
            _rgb[i * 3 + 1] = g;
            _rgb[i * 3 + 2] = b;
        }
    }

    /// <summary>The one texture drawn with: the font atlas as RGBA32.</summary>
    public void SetAtlas(byte* rgba, int width, int height)
    {
        _atlas = rgba;
        _atlasW = width;
        _atlasH = height;
    }

    public void Draw(ImDrawDataPtr data)
    {
        Vector2 origin = data.DisplayPos;
        for (int n = 0; n < data.CmdListsCount; n++)
        {
            ImDrawListPtr list = data.CmdLists[n];
            var vtx = (ImDrawVert*)list.VtxBuffer.Data;
            var idx = (ushort*)list.IdxBuffer.Data;
            for (int c = 0; c < list.CmdBuffer.Size; c++)
            {
                ImDrawCmdPtr cmd = list.CmdBuffer[c];
                if (cmd.UserCallback != IntPtr.Zero) continue;
                int x0 = Math.Max(0, (int)(cmd.ClipRect.X - origin.X)), y0 = Math.Max(0, (int)(cmd.ClipRect.Y - origin.Y));
                int x1 = Math.Min(Width, (int)(cmd.ClipRect.Z - origin.X)), y1 = Math.Min(Height, (int)(cmd.ClipRect.W - origin.Y));
                if (x1 <= x0 || y1 <= y0) continue;
                for (uint e = 0; e + 2 < cmd.ElemCount; e += 3)
                {
                    ImDrawVert a = vtx[cmd.VtxOffset + idx[cmd.IdxOffset + e]];
                    ImDrawVert b = vtx[cmd.VtxOffset + idx[cmd.IdxOffset + e + 1]];
                    ImDrawVert d = vtx[cmd.VtxOffset + idx[cmd.IdxOffset + e + 2]];
                    a.pos -= origin;
                    b.pos -= origin;
                    d.pos -= origin;
                    Triangle(a, b, d, x0, y0, x1, y1);
                }
            }
        }
    }

    private static float Edge(Vector2 a, Vector2 b, float x, float y) => (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);

    // A pixel exactly on an edge belongs to one of the two triangles that share it (top-left rule),
    // so a translucent rectangle shows no seam along its diagonal.
    private static bool TopLeft(Vector2 a, Vector2 b) => (a.Y == b.Y && b.X > a.X) || b.Y < a.Y;

    private void Triangle(ImDrawVert a, ImDrawVert b, ImDrawVert c, int clipX0, int clipY0, int clipX1, int clipY1)
    {
        float area = Edge(a.pos, b.pos, c.pos.X, c.pos.Y);
        if (area == 0) return;
        if (area < 0)
        {
            (b, c) = (c, b);
            area = -area;
        }
        int minX = Math.Max(clipX0, (int)MathF.Floor(Math.Min(a.pos.X, Math.Min(b.pos.X, c.pos.X))));
        int minY = Math.Max(clipY0, (int)MathF.Floor(Math.Min(a.pos.Y, Math.Min(b.pos.Y, c.pos.Y))));
        int maxX = Math.Min(clipX1, (int)MathF.Ceiling(Math.Max(a.pos.X, Math.Max(b.pos.X, c.pos.X))));
        int maxY = Math.Min(clipY1, (int)MathF.Ceiling(Math.Max(a.pos.Y, Math.Max(b.pos.Y, c.pos.Y))));
        bool tlA = TopLeft(b.pos, c.pos), tlB = TopLeft(c.pos, a.pos), tlC = TopLeft(a.pos, b.pos);

        for (int y = minY; y < maxY; y++)
        {
            float py = y + 0.5f;
            for (int x = minX; x < maxX; x++)
            {
                float px = x + 0.5f;
                float wa = Edge(b.pos, c.pos, px, py), wb = Edge(c.pos, a.pos, px, py), wc = Edge(a.pos, b.pos, px, py);
                if (wa < 0 || wb < 0 || wc < 0) continue;
                if ((wa == 0 && !tlA) || (wb == 0 && !tlB) || (wc == 0 && !tlC)) continue;
                wa /= area;
                wb /= area;
                wc /= area;
                float u = a.uv.X * wa + b.uv.X * wb + c.uv.X * wc;
                float v = a.uv.Y * wa + b.uv.Y * wb + c.uv.Y * wc;
                Sample(u, v, out float tr, out float tg, out float tb, out float ta);
                float sa = (Channel(a.col, 24) * wa + Channel(b.col, 24) * wb + Channel(c.col, 24) * wc) * ta / (255f * 255f);
                if (sa <= 0) continue;
                float sr = (Channel(a.col, 0) * wa + Channel(b.col, 0) * wb + Channel(c.col, 0) * wc) * tr / 255f;
                float sg = (Channel(a.col, 8) * wa + Channel(b.col, 8) * wb + Channel(c.col, 8) * wc) * tg / 255f;
                float sb = (Channel(a.col, 16) * wa + Channel(b.col, 16) * wb + Channel(c.col, 16) * wc) * tb / 255f;
                int i = (y * Width + x) * 3;
                _rgb[i] = sr * sa + _rgb[i] * (1 - sa);
                _rgb[i + 1] = sg * sa + _rgb[i + 1] * (1 - sa);
                _rgb[i + 2] = sb * sa + _rgb[i + 2] * (1 - sa);
            }
        }
    }

    private static float Channel(uint colour, int shift) => (colour >> shift) & 0xFF;

    private void Sample(float u, float v, out float r, out float g, out float b, out float a)
    {
        float x = u * _atlasW - 0.5f, y = v * _atlasH - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        r = g = b = a = 0;
        for (int k = 0; k < 4; k++)
        {
            int sx = Math.Clamp(x0 + (k & 1), 0, _atlasW - 1), sy = Math.Clamp(y0 + (k >> 1), 0, _atlasH - 1);
            float w = ((k & 1) == 0 ? 1 - fx : fx) * ((k >> 1) == 0 ? 1 - fy : fy);
            byte* p = _atlas + (sy * _atlasW + sx) * 4;
            r += p[0] * w;
            g += p[1] * w;
            b += p[2] * w;
            a += p[3] * w;
        }
    }

    public void SavePng(string path)
    {
        var raw = new byte[(Width * 3 + 1) * Height];   // each line starts with filter 0
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width * 3; x++)
                raw[y * (Width * 3 + 1) + 1 + x] = (byte)Math.Clamp(MathF.Round(_rgb[y * Width * 3 + x]), 0, 255);
        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(raw);
        var header = new byte[13];
        BigEndian(header, 0, (uint)Width);
        BigEndian(header, 4, (uint)Height);
        header[8] = 8;   // bits per channel
        header[9] = 2;   // RGB
        using FileStream file = File.Create(path);
        file.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        Chunk(file, "IHDR", header);
        Chunk(file, "IDAT", packed.ToArray());
        Chunk(file, "IEND", Array.Empty<byte>());
    }

    private static void BigEndian(byte[] to, int at, uint value)
    {
        to[at] = (byte)(value >> 24);
        to[at + 1] = (byte)(value >> 16);
        to[at + 2] = (byte)(value >> 8);
        to[at + 3] = (byte)value;
    }

    private static void Chunk(Stream to, string type, byte[] data)
    {
        var body = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) body[i] = (byte)type[i];
        data.CopyTo(body, 4);
        var word = new byte[4];
        BigEndian(word, 0, (uint)data.Length);
        to.Write(word);
        to.Write(body);
        BigEndian(word, 0, Crc(body));
        to.Write(word);
    }

    private static uint Crc(byte[] bytes)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320 & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }
}
