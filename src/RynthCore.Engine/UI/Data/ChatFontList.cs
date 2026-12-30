// ============================================================================
//  RynthCore.Engine - UI/Data/ChatFontList.cs
//  The fonts the chat window can be drawn in (chat settings > Font).
//
//  The chat's font is one TrueType file, baked into the ImGui atlas at the six
//  chat sizes in place of Consolas (ImGuiFonts). The list is every usable .ttf
//  in Windows' Fonts folder and the user's own (per-user installs): TrueType
//  outlines, with a Unicode cmap that has the letters and digits (so symbol
//  fonts like Wingdings and Marlett are left out; a font ImGui can't open would
//  fail the whole atlas). Collections (.ttc) and CFF fonts (.otf) are not listed.
//  Listing reads only each file's small tables (names, character map, metrics).
//
//  The setting ("fontFile" in rynthchat_settings.json) is the file's name, not a
//  path; "" is Consolas, the default. A file that is missing or unusable on this
//  PC draws as Consolas.
//
//  Pure (BCL only, no engine state): tools/ChatFontTests compiles this file.
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RynthCore.Engine.UI.Data;

internal static class ChatFontList
{
    /// <summary>One font the chat can use: the name shown and the file's name ("" = Consolas).</summary>
    internal readonly record struct Entry(string Label, string File);

    public const string DefaultLabel = "Consolas (default)";

    /// <summary>No font file is read past this size (the biggest Windows .ttf fonts are about 25 MB).</summary>
    private const long MaxFileBytes = 40L * 1024 * 1024;

    // A font must draw these to be offered: the chat is text.
    private static readonly ushort[] Needed = Sample();

    private static ushort[] Sample()
    {
        var list = new List<ushort>();
        for (char c = 'A'; c <= 'Z'; c++) list.Add(c);
        for (char c = 'a'; c <= 'z'; c++) list.Add(c);
        for (char c = '0'; c <= '9'; c++) list.Add(c);
        foreach (char c in ".,:;!?'\"()[]+-/") list.Add(c);
        return list.ToArray();
    }

    /// <summary>The folders fonts are installed in: Windows' and the user's own.</summary>
    public static string[] Folders()
    {
        var dirs = new List<string>();
        string system = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        if (!string.IsNullOrEmpty(system)) dirs.Add(system);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(local)) dirs.Add(Path.Combine(local, "Microsoft", "Windows", "Fonts"));
        return dirs.ToArray();
    }

    /// <summary>True when <paramref name="file"/> is a bare .ttf file name: no folder, no drive, no "..".</summary>
    public static bool IsFileName(string? file)
    {
        if (string.IsNullOrWhiteSpace(file) || file.Length > 200) return false;
        if (file.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0) return false;
        if (file.Contains("..", StringComparison.Ordinal)) return false;
        return file.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The setting as stored: a usable file name, else "" (Consolas).</summary>
    public static string Normalize(string? file) => IsFileName(file) ? file!.Trim() : "";

    /// <summary>The font file's bytes, from the first of <paramref name="folders"/> that has a usable one; null if none.</summary>
    public static byte[]? Read(string? file, string[] folders)
    {
        if (!IsFileName(file)) return null;
        foreach (string dir in folders)
        {
            try
            {
                string path = Path.Combine(dir, file!);
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > MaxFileBytes) continue;
                byte[] bytes = File.ReadAllBytes(path);
                if (Usable(bytes)) return bytes;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
            }
        }
        return null;
    }

    /// <summary>Every usable font in <paramref name="folders"/>, by name. Reads each file: call off the render thread.</summary>
    public static List<Entry> Scan(string[] folders)
    {
        var found = new List<Entry>();
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in folders)
        {
            string[] files;
            try { files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.ttf") : Array.Empty<string>(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (string path in files)
            {
                string file = Path.GetFileName(path);
                if (!IsFileName(file) || !seenFiles.Add(file)) continue;
                try
                {
                    // Only the small tables are read here: whole files (up to 25 MB each, a few hundred
                    // of them) would churn the game's 32-bit address space for a list of names.
                    Tables? tables;
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                        tables = Tables.FromStream(stream);
                    if (tables == null || !Usable(tables)) continue;
                    string label = FullName(tables) ?? Path.GetFileNameWithoutExtension(file);
                    if (!seenLabels.Add(label)) label = label + " (" + file + ")";
                    found.Add(new Entry(label, file));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                }
            }
        }
        found.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
        return found;
    }

    // ── The font file ────────────────────────────────────────────────────

    private static int U16(byte[] b, int at) => b[at] << 8 | b[at + 1];
    private static long U32(byte[] b, int at) => (long)b[at] << 24 | (long)b[at + 1] << 16 | (long)b[at + 2] << 8 | b[at + 3];

    /// <summary>A font file's table directory, with the small tables the checks read.</summary>
    internal sealed class Tables
    {
        /// <summary>The sfnt version: 0x00010000 or "true" for TrueType outlines.</summary>
        public long Version;
        /// <summary>Every table in the file that lies inside it.</summary>
        public readonly HashSet<string> Present = new(StringComparer.Ordinal);
        /// <summary>The contents of cmap, name, head and hhea (those present and small enough).</summary>
        public readonly Dictionary<string, byte[]> Data = new(StringComparer.Ordinal);

        private static readonly string[] Wanted = { "cmap", "name", "head", "hhea" };
        // The biggest cmap in Windows' fonts is under 1 MB; a bigger table is not read (the font is then not offered).
        private const int MaxTableBytes = 4 * 1024 * 1024;
        private const int MaxTables = 256;

        public static Tables? FromBytes(byte[]? ttf) => ttf == null ? null : FromStream(new MemoryStream(ttf, writable: false));

        /// <summary>Null when the file is not an sfnt font or can't be read.</summary>
        public static Tables? FromStream(Stream stream)
        {
            try
            {
                long fileLength = stream.Length;
                var header = new byte[12];
                if (fileLength < 12 || !Fill(stream, 0, header)) return null;
                var t = new Tables { Version = U32(header, 0) };
                int count = U16(header, 4);
                if (count == 0 || count > MaxTables) return null;
                var dir = new byte[count * 16];
                if (!Fill(stream, 12, dir)) return null;
                for (int i = 0; i < count; i++)
                {
                    int rec = i * 16;
                    string tag = Encoding.Latin1.GetString(dir, rec, 4);
                    long off = U32(dir, rec + 8), len = U32(dir, rec + 12);
                    if (off < 12 || len <= 0 || off + len > fileLength) continue;
                    t.Present.Add(tag);
                    if (len > MaxTableBytes || Array.IndexOf(Wanted, tag) < 0) continue;
                    var data = new byte[len];
                    if (Fill(stream, off, data)) t.Data[tag] = data;
                }
                return t;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or ObjectDisposedException)
            {
                return null;
            }
        }

        private static bool Fill(Stream stream, long at, byte[] into)
        {
            stream.Position = at;
            int done = 0;
            while (done < into.Length)
            {
                int n = stream.Read(into, done, into.Length - done);
                if (n <= 0) return false;
                done += n;
            }
            return true;
        }
    }

    /// <summary>
    /// True when the chat can be drawn in this font: one TrueType font (not a collection, not CFF)
    /// with the tables the rasterizer needs and a glyph for every letter, digit and common mark.
    /// </summary>
    public static bool Usable(byte[]? ttf) => Usable(Tables.FromBytes(ttf));

    internal static bool Usable(Tables? t)
    {
        if (t == null) return false;
        try
        {
            if (t.Version != 0x00010000 && t.Version != 0x74727565) return false;   // 1.0 or "true"
            foreach (string tag in new[] { "cmap", "glyf", "head", "hhea", "hmtx", "loca", "maxp" })
                if (!t.Present.Contains(tag)) return false;
            if (!t.Data.TryGetValue("head", out byte[]? head) || head.Length < 54 || U16(head, 18) < 16) return false;   // units per em
            if (!t.Data.TryGetValue("hhea", out byte[]? hhea) || hhea.Length < 36) return false;
            int ascent = (short)U16(hhea, 4), descent = (short)U16(hhea, 6);
            if (ascent - descent <= 0) return false;
            return t.Data.TryGetValue("cmap", out byte[]? cmap) && HasAll(cmap, Needed);
        }
        catch (IndexOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>True when the cmap table's Unicode subtable (format 4) has a glyph for every code point.</summary>
    private static bool HasAll(byte[] cmap, ushort[] codepoints)
    {
        int subtables = U16(cmap, 2);
        for (int s = 0; s < subtables; s++)
        {
            int rec = 4 + s * 8;
            int platform = U16(cmap, rec), encoding = U16(cmap, rec + 2);
            // Unicode only: a symbol font's (3,0) table maps private code points, not letters.
            bool unicode = platform == 0 || (platform == 3 && (encoding == 1 || encoding == 10));
            if (!unicode) continue;
            long subAt = U32(cmap, rec + 4);
            if (subAt + 16 > cmap.Length) continue;
            int sub = (int)subAt;
            if (U16(cmap, sub) != 4) continue;
            int segX2 = U16(cmap, sub + 6), ends = sub + 14, starts = ends + segX2 + 2;
            int deltas = starts + segX2, offsets = deltas + segX2;
            foreach (ushort cp in codepoints)
            {
                int glyph = 0;
                for (int k = 0; k < segX2 / 2; k++)
                {
                    int end = U16(cmap, ends + k * 2), start = U16(cmap, starts + k * 2);
                    if (cp > end) continue;
                    if (cp < start) break;
                    int delta = (short)U16(cmap, deltas + k * 2), ro = U16(cmap, offsets + k * 2);
                    if (ro == 0) glyph = (cp + delta) & 0xFFFF;
                    else
                    {
                        glyph = U16(cmap, offsets + k * 2 + ro + 2 * (cp - start));
                        if (glyph != 0) glyph = (glyph + delta) & 0xFFFF;
                    }
                    break;
                }
                if (glyph == 0) return false;
            }
            return true;
        }
        return false;
    }

    /// <summary>The font's full name ("Segoe UI Semibold"), from its name table; null when it has none readable.</summary>
    public static string? FullName(byte[]? ttf) => FullName(Tables.FromBytes(ttf));

    internal static string? FullName(Tables? t)
    {
        if (t == null || !t.Data.TryGetValue("name", out byte[]? name) || name.Length < 6) return null;
        try
        {
            int count = U16(name, 2), strings = U16(name, 4);
            string? best = null;
            int bestRank = int.MaxValue;
            for (int i = 0; i < count; i++)
            {
                int rec = 6 + i * 12;
                if (rec + 12 > name.Length) break;
                int platform = U16(name, rec), encoding = U16(name, rec + 2), language = U16(name, rec + 4), id = U16(name, rec + 6);
                int len = U16(name, rec + 8), at = strings + U16(name, rec + 10);
                if (id != 4 || len <= 0 || at + len > name.Length) continue;
                int rank;
                Encoding text;
                if (platform == 3 && (encoding == 1 || encoding == 10)) { rank = language == 0x409 ? 0 : 2; text = Encoding.BigEndianUnicode; }
                else if (platform == 0) { rank = 1; text = Encoding.BigEndianUnicode; }
                else if (platform == 1 && encoding == 0) { rank = 3; text = Encoding.Latin1; }
                else continue;
                if (rank >= bestRank) continue;
                string value = Clean(text.GetString(name, at, len));
                if (value.Length == 0) continue;
                best = value; bestRank = rank;
            }
            return best;
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>A name as one line of plain text the panel fonts can draw, at most 60 characters.</summary>
    private static string Clean(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            if (c >= 0x20 && c < 0x7F && c != '#') sb.Append(c);
        string s = sb.ToString().Trim();
        return s.Length > 60 ? s.Substring(0, 60) : s;
    }
}
