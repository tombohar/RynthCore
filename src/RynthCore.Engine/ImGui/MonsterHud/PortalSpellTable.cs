// ============================================================================
//  RynthCore.Engine - ImGui/MonsterHud/PortalSpellTable.cs
//  The client's spell table (portal dat file 0x0E00000E), read once in the
//  background so the nameplates can turn "You cast <spell> on <monster>" into
//  a spell id, category, power and duration.
//
//  Layout (ACE.DatLoader SpellTable / SpellBase): file id u32, then a
//  PackedHashTable (u16 count, u16 buckets) of u32 spell id + SpellBase:
//    name, desc: u16 length + nibble-swapped bytes, each padded to 4
//    school, icon, category, bitfield, baseMana u32; rangeConst, rangeMod f32;
//    power u32; economyMod f32; formulaVersion u32; componentLoss f32;
//    metaSpellType u32, metaSpellId u32;
//    Enchantment (1) / FellowEnchantment (12): duration f64, degradeMod f32,
//      degradeLimit f32;  PortalSummon (7): portalLifetime f64;
//    8 x u32 components, casterEffect, targetEffect, fizzleEffect u32,
//    recoveryInterval f64, recoveryAmount f32, displayOrder,
//    nonComponentTargetType, manaMod u32.
//  Bitfield 0x4 = Beneficial, 0x10000 = DamageOverTime (ACE SpellFlags).
//
//  Only debuffs are kept (non-beneficial enchantments, ~1,500 of ~6,300),
//  plus every spell's icon id (script windows draw spell icons) and name
//  (the Inventory panel's item tooltips and the Skills panel's buff lists),
//  and one entry per buff family (the categories of beneficial enchantments:
//  the Classic Buffs tab's Extra Buff Spells and Blacklisted Buff Families,
//  2026-12-12).
//  The dat reader is a minimal port of the on-demand reader in
//  RynthSuite/Shared/RynthCore.TerrainData/DatDatabase.cs (header at 0x140,
//  B-tree search by id, block chain whose first dword is the next block).
//
//  Threads: the load runs on UiBackgroundWriter (never AC's thread); readers
//  take a published immutable snapshot. Engine-owned statics only.
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RynthCore.Engine.UI;

namespace RynthCore.Engine.ImGuiBackend.Hud;

/// <summary>One debuff spell from the client's spell table.</summary>
internal sealed class DebuffSpell
{
    public uint Id;
    public string Name = "";
    public uint Category;
    public uint Power;
    public uint Flags;
    public double Duration;     // seconds, before caster augmentations
    public bool IsDot => (Flags & 0x10000) != 0;
}

/// <summary>
/// One buff family from the client's spell table: a category of beneficial enchantments (ACE's
/// SpellCategory, RynthAi's spell family). Named after its self-cast spell without the level.
/// </summary>
internal sealed class BuffFamily
{
    public uint Family;
    /// <summary>"Strength Self", "Blade Bane", "Alchemy Mastery Self".</summary>
    public string Name = "";
    /// <summary>The family's weakest self-cast spell (else its weakest spell): what an Extra Buff Spell stores.</summary>
    public uint SpellId;
    public uint Icon;
}

internal static class PortalSpellTable
{
    private const uint SpellTableFileId = 0x0E00000E;
    private const uint FlagBeneficial = 0x4, FlagSelfTargeted = 0x8;
    private const uint MetaEnchantment = 1, MetaPortalSummon = 7, MetaFellowEnchantment = 12;

    private sealed class Table
    {
        public readonly Dictionary<uint, DebuffSpell> ById = new();
        public readonly Dictionary<string, DebuffSpell> ByName = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Every spell's icon (0x06 texture id), for script windows' spell icons.</summary>
        public readonly Dictionary<uint, uint> IconById = new();
        /// <summary>Every spell's name, for item tooltips (Inventory panel) and buff lists (Skills panel).</summary>
        public readonly Dictionary<uint, string> NameById = new();
        /// <summary>Beneficial enchantments' family (category), by spell id.</summary>
        public readonly Dictionary<uint, uint> BuffFamilyOfSpell = new();
        public readonly Dictionary<uint, BuffFamily> BuffFamilyById = new();
        /// <summary>Every buff family, sorted by name.</summary>
        public BuffFamily[] BuffFamilies = Array.Empty<BuffFamily>();
    }

    private static readonly object Sync = new();
    private static volatile Table? _table;
    private static bool _queued;
    private static volatile string _status = "not loaded";

    private static string? _datPath;

    /// <summary>
    /// A portal dat somewhere other than beside the program: RynthHost isn't in the client's folder, so it hands over the
    /// one it reads icons from (HostIcons), and the Inventory's tooltips name spells instead of "spell 79". A new path
    /// after a failed read lets the next EnsureLoadQueued try again.
    /// </summary>
    public static string? DatPath
    {
        get => _datPath;
        set
        {
            if (string.Equals(value, _datPath, StringComparison.OrdinalIgnoreCase)) return;
            _datPath = value;
            if (_table == null) lock (Sync) _queued = false;
        }
    }

    /// <summary>True once the table is readable.</summary>
    public static bool Ready => _table != null;

    public static int Count => _table?.ById.Count ?? 0;

    /// <summary>"1,512 debuffs from client_portal.dat" or why not. Any thread.</summary>
    public static string Status => _status;

    /// <summary>Queues the one-time read off the calling thread. Cheap after the first call.</summary>
    public static void EnsureLoadQueued()
    {
        if (_table != null) return;
        lock (Sync)
        {
            if (_queued) return;
            _queued = true;
        }
        _status = "loading";
        UiBackgroundWriter.Enqueue("portal spell table", LoadNow);
    }

    public static bool TryGetById(uint id, out DebuffSpell spell)
    {
        Table? t = _table;
        if (t != null && t.ById.TryGetValue(id, out DebuffSpell? s)) { spell = s; return true; }
        spell = null!;
        return false;
    }

    /// <summary>Any spell's icon (0x06 texture id) once the table is loaded. Any thread.</summary>
    public static bool TryGetIcon(uint spellId, out uint icon)
    {
        Table? t = _table;
        if (t != null && t.IconById.TryGetValue(spellId, out icon)) return true;
        icon = 0;
        return false;
    }

    /// <summary>Any spell's name once the table is loaded. Any thread.</summary>
    public static bool TryGetName(uint spellId, out string name)
    {
        Table? t = _table;
        if (t != null && t.NameById.TryGetValue(spellId, out string? n)) { name = n; return true; }
        name = string.Empty;
        return false;
    }

    /// <summary>Every buff family, sorted by name; empty until the table is loaded. Any thread.</summary>
    public static IReadOnlyList<BuffFamily> BuffFamilies => _table?.BuffFamilies ?? Array.Empty<BuffFamily>();

    /// <summary>A buff family by its id (category). Any thread.</summary>
    public static bool TryGetBuffFamily(uint family, out BuffFamily buffFamily)
    {
        Table? t = _table;
        if (t != null && t.BuffFamilyById.TryGetValue(family, out BuffFamily? f)) { buffFamily = f; return true; }
        buffFamily = null!;
        return false;
    }

    /// <summary>A beneficial enchantment's family (category); 0 for any other spell or before the load. Any thread.</summary>
    public static uint BuffFamilyOf(uint spellId)
    {
        Table? t = _table;
        return t != null && t.BuffFamilyOfSpell.TryGetValue(spellId, out uint f) ? f : 0;
    }

    /// <summary>A spell name without its level: "Strength Self VI" -> "Strength Self", "Incantation of Blade Bane" -> "Blade Bane".</summary>
    public static string StripLevel(string name)
    {
        string n = (name ?? "").Trim();
        if (n.StartsWith("Incantation of ", StringComparison.OrdinalIgnoreCase)) n = n.Substring("Incantation of ".Length);
        if (n.StartsWith("Aura of ", StringComparison.OrdinalIgnoreCase)) n = n.Substring("Aura of ".Length);
        if (n.EndsWith(" Incantation", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - " Incantation".Length);
        foreach (string s in LevelSuffixes)
            if (n.EndsWith(s, StringComparison.Ordinal)) { n = n.Substring(0, n.Length - s.Length); break; }
        return n.Trim();
    }

    private static readonly string[] LevelSuffixes = { " VIII", " VII", " VI", " IV", " V", " III", " II", " I" };

    /// <summary>
    /// A debuff by its exact name. Several spells can share a name (monster
    /// versions of "Poison", "Slowness"...): the strongest non-self one wins.
    /// </summary>
    public static bool TryGetByName(string name, out DebuffSpell spell)
    {
        Table? t = _table;
        if (t != null && t.ByName.TryGetValue(name, out DebuffSpell? s)) { spell = s; return true; }
        spell = null!;
        return false;
    }

    // ── Load (background) ────────────────────────────────────────────────

    private static void LoadNow()
    {
        try
        {
            string? path = FindPortalDat();
            if (path == null) { _status = "client_portal.dat not found next to acclient.exe"; return; }
            byte[]? raw = DatReader.ReadFile(path, SpellTableFileId, out string why);
            if (raw == null) { _status = $"{Path.GetFileName(path)}: {why}"; return; }
            Table t = Parse(raw, out int total);
            _table = t;
            _status = $"{t.ById.Count:N0} debuffs of {total:N0} spells from {Path.GetFileName(path)}";
            RynthLog.UI($"Nameplates: spell table - {_status}");
        }
        catch (Exception ex)
        {
            _status = $"spell table read failed: {ex.GetType().Name}: {ex.Message}";
            RynthLog.UI($"Nameplates: {_status}");
        }
    }

    private static string? FindPortalDat()
    {
        string? given = _datPath;
        if (!string.IsNullOrEmpty(given) && File.Exists(given)) return given;
        var dirs = new List<string>(2);
        try
        {
            string? exe = Environment.ProcessPath;
            string? dir = string.IsNullOrEmpty(exe) ? null : Path.GetDirectoryName(exe);
            if (!string.IsNullOrEmpty(dir)) dirs.Add(dir);
        }
        catch { }
        try { dirs.Add(Environment.CurrentDirectory); } catch { }
        foreach (string dir in dirs)
            foreach (string name in new[] { "client_portal.dat", "portal.dat" })
            {
                string full = Path.Combine(dir, name);
                if (File.Exists(full)) return full;
            }
        return null;
    }

    private static Table Parse(byte[] raw, out int total)
    {
        var t = new Table();
        // Each buff family's representative: a self-cast spell over any other, then the weakest.
        var reps = new Dictionary<uint, (uint Id, string Name, uint Icon, bool Self, uint Power)>();
        var r = new SpanReader(raw);
        r.U32();                         // file id
        total = r.U16();
        r.U16();                         // bucket count
        for (int i = 0; i < total && r.Ok; i++)
        {
            uint id = r.U32();
            string name = r.ObfuscatedString();
            r.ObfuscatedString();        // description
            r.U32();                     // school
            uint icon = r.U32();
            uint category = r.U32();
            uint flags = r.U32();
            r.U32();                     // base mana
            r.Skip(8);                   // range constant, range mod
            uint power = r.U32();
            r.Skip(12);                  // economy mod, formula version, component loss
            uint meta = r.U32();
            r.U32();                     // meta spell id
            double duration = 0;
            if (meta == MetaEnchantment || meta == MetaFellowEnchantment)
            {
                duration = r.F64();
                r.Skip(8);               // degrade modifier, degrade limit
            }
            else if (meta == MetaPortalSummon)
            {
                r.Skip(8);
            }
            r.Skip(8 * 4 + 12 + 8 + 4 + 12);   // components, effects, recovery, display order, target type, mana mod
            if (!r.Ok) break;

            if (icon != 0) t.IconById[id] = icon;
            if (name.Length > 0) t.NameById[id] = name;
            if (meta == MetaEnchantment && (flags & FlagBeneficial) != 0 && name.Length > 0 && category != 0)
            {
                t.BuffFamilyOfSpell[id] = category;
                bool self = (flags & FlagSelfTargeted) != 0;
                if (!reps.TryGetValue(category, out var rep) || (self && !rep.Self) || (self == rep.Self && power < rep.Power))
                    reps[category] = (id, name, icon, self, power);
            }
            if (meta != MetaEnchantment || (flags & FlagBeneficial) != 0 || name.Length == 0) continue;
            var s = new DebuffSpell { Id = id, Name = name, Category = category, Power = power, Flags = flags, Duration = duration };
            t.ById[id] = s;
            if (!t.ByName.TryGetValue(name, out DebuffSpell? prev) || Better(s, prev))
                t.ByName[name] = s;
        }
        var families = new List<BuffFamily>(reps.Count);
        foreach (var (category, rep) in reps)
        {
            var f = new BuffFamily { Family = category, Name = StripLevel(rep.Name), SpellId = rep.Id, Icon = rep.Icon };
            if (f.Name.Length == 0) f.Name = rep.Name;
            t.BuffFamilyById[category] = f;
            families.Add(f);
        }
        families.Sort((a, b) =>
        {
            int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : a.Family.CompareTo(b.Family);
        });
        t.BuffFamilies = families.ToArray();
        return t;
    }

    /// <summary>Name collisions: prefer a spell cast on others (not SelfTargeted 0x8), then the stronger.</summary>
    private static bool Better(DebuffSpell a, DebuffSpell b)
    {
        bool aSelf = (a.Flags & 0x8) != 0, bSelf = (b.Flags & 0x8) != 0;
        if (aSelf != bSelf) return !aSelf;
        return a.Power > b.Power;
    }

    /// <summary>Bounds-checked little-endian reader; Ok turns false on overrun.</summary>
    private ref struct SpanReader
    {
        private readonly ReadOnlySpan<byte> _b;
        private int _p;
        public bool Ok;

        public SpanReader(byte[] b) { _b = b; _p = 0; Ok = true; }

        private bool Has(int n)
        {
            if (Ok && _p + n <= _b.Length) return true;
            Ok = false;
            return false;
        }

        public uint U32() { if (!Has(4)) return 0; uint v = BitConverter.ToUInt32(_b.Slice(_p, 4)); _p += 4; return v; }
        public ushort U16() { if (!Has(2)) return 0; ushort v = BitConverter.ToUInt16(_b.Slice(_p, 2)); _p += 2; return v; }
        public double F64() { if (!Has(8)) return 0; double v = BitConverter.ToDouble(_b.Slice(_p, 8)); _p += 8; return v; }
        public void Skip(int n) { if (Has(n)) _p += n; }

        /// <summary>u16 length + bytes with nibbles swapped, then aligned to 4 (from the file start, as ACE does).</summary>
        public string ObfuscatedString()
        {
            int n = U16();
            if (!Has(n)) return "";
            Span<char> chars = n <= 256 ? stackalloc char[n] : new char[n];
            for (int i = 0; i < n; i++)
            {
                byte x = _b[_p + i];
                chars[i] = (char)(byte)((x >> 4) | (x << 4));   // Latin-1: byte == code point
            }
            _p += n;
            _p = (_p + 3) & ~3;
            return new string(chars);
        }
    }

    /// <summary>Just enough of the dat format to read one file by id.</summary>
    private static class DatReader
    {
        private const int HeaderOffset = 0x140;
        private const int Branches = 62, MaxEntries = 61, EntrySize = 24;
        private const int NodeSize = 4 * Branches + 4 + EntrySize * MaxEntries;   // 1716
        private const int MaxDepth = 16;

        public static byte[]? ReadFile(string path, uint fileId, out string why)
        {
            // Read-only, and share everything: AC holds its own handles on the dats.
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);
            Span<byte> hdr = stackalloc byte[36];
            fs.Seek(HeaderOffset, SeekOrigin.Begin);
            if (!ReadFully(fs, hdr)) { why = "short header"; return null; }
            uint blockSize = BitConverter.ToUInt32(hdr.Slice(4, 4));
            uint root = BitConverter.ToUInt32(hdr.Slice(32, 4));
            if (blockSize <= 4 || blockSize > 65536 || root == 0 || root >= fs.Length) { why = "bad header"; return null; }

            uint offset = root;
            for (int depth = 0; depth < MaxDepth && offset != 0; depth++)
            {
                byte[]? node = ReadChain(fs, blockSize, offset, NodeSize);
                if (node == null) { why = "unreadable B-tree node"; return null; }
                uint count = BitConverter.ToUInt32(node, 4 * Branches);
                if (count > MaxEntries) { why = "corrupt B-tree node"; return null; }
                int i = 0;
                while (i < count && BitConverter.ToUInt32(node, 4 * Branches + 4 + i * EntrySize + 4) < fileId) i++;
                if (i < count && BitConverter.ToUInt32(node, 4 * Branches + 4 + i * EntrySize + 4) == fileId)
                {
                    int e = 4 * Branches + 4 + i * EntrySize;
                    uint fileOffset = BitConverter.ToUInt32(node, e + 8);
                    uint fileSize = BitConverter.ToUInt32(node, e + 12);
                    if (fileSize == 0 || fileSize > 64 * 1024 * 1024) { why = "implausible file size"; return null; }
                    byte[]? data = ReadChain(fs, blockSize, fileOffset, (int)fileSize);
                    why = data == null ? "unreadable file blocks" : "";
                    return data;
                }
                bool leaf = BitConverter.ToUInt32(node, 0) == 0;
                if (leaf || i >= Branches) break;
                offset = BitConverter.ToUInt32(node, i * 4);
            }
            why = $"file 0x{fileId:X8} not in the dat";
            return null;
        }

        /// <summary>A block chain: each block starts with the next block's offset (0 = last).</summary>
        private static byte[]? ReadChain(FileStream fs, uint blockSize, uint offset, int size)
        {
            if ((long)offset + 4 > fs.Length) return null;
            var buffer = new byte[size];
            Span<byte> next = stackalloc byte[4];
            fs.Seek(offset, SeekOrigin.Begin);
            if (!ReadFully(fs, next)) return null;
            uint nextAddr = BitConverter.ToUInt32(next);
            int done = 0;
            int guard = 0;
            while (done < size)
            {
                int take = Math.Min((int)blockSize - 4, size - done);
                if (!ReadFully(fs, buffer.AsSpan(done, take))) return null;
                done += take;
                if (done >= size) break;
                if (nextAddr == 0 || nextAddr >= fs.Length || ++guard > 1_000_000) return null;
                fs.Seek(nextAddr, SeekOrigin.Begin);
                if (!ReadFully(fs, next)) return null;
                nextAddr = BitConverter.ToUInt32(next);
            }
            return buffer;
        }

        private static bool ReadFully(FileStream fs, Span<byte> dest)
        {
            while (dest.Length > 0)
            {
                int n = fs.Read(dest);
                if (n <= 0) return false;
                dest = dest.Slice(n);
            }
            return true;
        }
    }
}
