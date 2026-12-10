// ============================================================================
//  UiRaster - what a client does with a panel frame, in software: fills the
//  triangles with their texture and colour, honours each command's clip rectangle
//  and the vertex offset, blends onto a picture. The checks read pixels from it;
//  RYNTH_ADAPTER_UI_PNG writes the picture so a person can look at it.
// ============================================================================

using System.Buffers.Binary;
using System.IO.Compression;
using RynthLink;

namespace AdapterTests;

internal sealed class UiRaster
{
    public readonly int Width, Height;
    /// <summary>RGBA, 8 bits each, rows from the top.</summary>
    public readonly byte[] Pixels;

    public UiRaster(int width, int height, uint background = 0xFF303030)
    {
        Width = width;
        Height = height;
        Pixels = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            Pixels[i * 4] = (byte)(background >> 16);
            Pixels[i * 4 + 1] = (byte)(background >> 8);
            Pixels[i * 4 + 2] = (byte)background;
            Pixels[i * 4 + 3] = 255;
        }
    }

    public (byte R, byte G, byte B) At(int x, int y) => (Pixels[(y * Width + x) * 4], Pixels[(y * Width + x) * 4 + 1], Pixels[(y * Width + x) * 4 + 2]);

    /// <summary>How many pixels differ from the background picture.</summary>
    public int Drawn(uint background = 0xFF303030)
    {
        byte r = (byte)(background >> 16), g = (byte)(background >> 8), b = (byte)background;
        int n = 0;
        for (int i = 0; i < Width * Height; i++)
            if (Pixels[i * 4] != r || Pixels[i * 4 + 1] != g || Pixels[i * 4 + 2] != b) n++;
        return n;
    }

    public void Draw(UiFrameData frame, IReadOnlyDictionary<ulong, (int Width, int Height, byte[] Rgba)> textures)
    {
        foreach (UiDrawList list in frame.Lists)
        {
            ReadOnlySpan<byte> vertices = list.Vertices.Span, indices = list.Indices.Span;
            foreach (UiCommand cmd in list.Commands)
            {
                textures.TryGetValue(cmd.Texture, out var texture);
                for (uint i = 0; i + 2 < cmd.ElemCount; i += 3)
                {
                    Vertex a = Read(vertices, indices, cmd, i), b = Read(vertices, indices, cmd, i + 1), c = Read(vertices, indices, cmd, i + 2);
                    Triangle(a, b, c, cmd, texture);
                }
            }
        }
    }

    private readonly record struct Vertex(float X, float Y, float U, float V, byte R, byte G, byte B, byte A);

    private static Vertex Read(ReadOnlySpan<byte> vertices, ReadOnlySpan<byte> indices, UiCommand cmd, uint at)
    {
        int index = BinaryPrimitives.ReadUInt16LittleEndian(indices.Slice((int)(cmd.IdxOffset + at) * 2)) + (int)cmd.VtxOffset;
        ReadOnlySpan<byte> v = vertices.Slice(index * UiDrawList.VertexSize, UiDrawList.VertexSize);
        return new Vertex(BinaryPrimitives.ReadSingleLittleEndian(v), BinaryPrimitives.ReadSingleLittleEndian(v.Slice(4)),
            BinaryPrimitives.ReadSingleLittleEndian(v.Slice(8)), BinaryPrimitives.ReadSingleLittleEndian(v.Slice(12)), v[16], v[17], v[18], v[19]);
    }

    private void Triangle(Vertex a, Vertex b, Vertex c, UiCommand cmd, (int Width, int Height, byte[] Rgba) texture)
    {
        int x0 = Math.Max((int)MathF.Floor(Math.Min(a.X, Math.Min(b.X, c.X))), (int)MathF.Ceiling(cmd.ClipX0)), x1 = Math.Min((int)MathF.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))), (int)MathF.Floor(cmd.ClipX1) - 1);
        int y0 = Math.Max((int)MathF.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y))), (int)MathF.Ceiling(cmd.ClipY0)), y1 = Math.Min((int)MathF.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))), (int)MathF.Floor(cmd.ClipY1) - 1);
        x0 = Math.Max(x0, 0); y0 = Math.Max(y0, 0); x1 = Math.Min(x1, Width - 1); y1 = Math.Min(y1, Height - 1);
        float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(area) < 1e-6f) return;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float w0 = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                float w1 = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                float w2 = 1 - w0 - w1;
                if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                float r = a.R * w0 + b.R * w1 + c.R * w2, g = a.G * w0 + b.G * w1 + c.G * w2, bl = a.B * w0 + b.B * w1 + c.B * w2, al = a.A * w0 + b.A * w1 + c.A * w2;
                if (texture.Rgba != null)
                {
                    float u = a.U * w0 + b.U * w1 + c.U * w2, v = a.V * w0 + b.V * w1 + c.V * w2;
                    int tx = Math.Clamp((int)(u * texture.Width), 0, texture.Width - 1), ty = Math.Clamp((int)(v * texture.Height), 0, texture.Height - 1);
                    int t = (ty * texture.Width + tx) * 4;
                    r = r * texture.Rgba[t] / 255f;
                    g = g * texture.Rgba[t + 1] / 255f;
                    bl = bl * texture.Rgba[t + 2] / 255f;
                    al = al * texture.Rgba[t + 3] / 255f;
                }
                float alpha = al / 255f;
                int p = (y * Width + x) * 4;
                Pixels[p] = (byte)(r * alpha + Pixels[p] * (1 - alpha));
                Pixels[p + 1] = (byte)(g * alpha + Pixels[p + 1] * (1 - alpha));
                Pixels[p + 2] = (byte)(bl * alpha + Pixels[p + 2] * (1 - alpha));
            }
    }

    /// <summary>The picture as a PNG file.</summary>
    public void Save(string path)
    {
        using var raw = new MemoryStream();
        for (int y = 0; y < Height; y++)
        {
            raw.WriteByte(0);
            raw.Write(Pixels, y * Width * 4, Width * 4);
        }
        using var png = new MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)Width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)Height);
        header[8] = 8;
        header[9] = 6;
        Chunk(png, "IHDR", header);
        using (var z = new MemoryStream())
        {
            using (var deflate = new ZLibStream(z, CompressionLevel.Fastest, leaveOpen: true)) deflate.Write(raw.GetBuffer(), 0, (int)raw.Length);
            Chunk(png, "IDAT", z.ToArray());
        }
        Chunk(png, "IEND", Array.Empty<byte>());
        File.WriteAllBytes(path, png.ToArray());
    }

    private static uint Crc(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        s.Write(length);
        var body = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(body, 0);
        data.CopyTo(body, 4);
        s.Write(body);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc(body));
        s.Write(crc);
    }
}
