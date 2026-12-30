using System.Text;
using RynthCore.Engine.UI.Data;

if (args.Length >= 2 && args[0] == "list")
{
    foreach (ChatFontList.Entry e in ChatFontList.Scan(args[1..]))
        Console.WriteLine(e.File + "\t" + e.Label);
    return 0;
}

int pass = 0, fail = 0;
void Check(bool ok, string what)
{
    if (ok) pass++;
    else { fail++; Console.WriteLine("FAIL: " + what); }
}

// ── A small TrueType file made here: the tables the checks read ─────────
static byte[] Be16(int v) => new[] { (byte)(v >> 8), (byte)v };
static byte[] Be32(long v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
static byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

// cmap with one format-4 subtable mapping [first..last] to glyphs 1.., under (platform, encoding).
static byte[] Cmap(int platform, int encoding, int first, int last)
{
    byte[] sub = Cat(Be16(4), Be16(32), Be16(0), Be16(4), Be16(4), Be16(1), Be16(0),
        Be16(last), Be16(0xFFFF), Be16(0), Be16(first), Be16(0xFFFF),
        Be16((1 - first) & 0xFFFF), Be16(1), Be16(0), Be16(0));
    return Cat(Be16(0), Be16(1), Be16(platform), Be16(encoding), Be32(12), sub);
}

static byte[] Name(string full, bool windows = true)
{
    byte[] text = windows ? Encoding.BigEndianUnicode.GetBytes(full) : Encoding.Latin1.GetBytes(full);
    return Cat(Be16(0), Be16(1), Be16(18),
        Be16(windows ? 3 : 1), Be16(windows ? 1 : 0), Be16(windows ? 0x409 : 0), Be16(4), Be16(text.Length), Be16(0), text);
}

static byte[] Head(int unitsPerEm = 2048) { var b = new byte[54]; b[18] = (byte)(unitsPerEm >> 8); b[19] = (byte)unitsPerEm; return b; }
static byte[] Hhea(int ascent = 1900, int descent = -500) { var b = new byte[36]; Be16(ascent).CopyTo(b, 4); Be16(descent & 0xFFFF).CopyTo(b, 6); return b; }

static byte[] Font(long version, params (string Tag, byte[] Data)[] tables)
{
    int at = 12 + tables.Length * 16;
    var dir = new List<byte>();
    var body = new List<byte>();
    foreach ((string tag, byte[] data) in tables)
    {
        dir.AddRange(Encoding.Latin1.GetBytes(tag)); dir.AddRange(Be32(0)); dir.AddRange(Be32(at + body.Count)); dir.AddRange(Be32(data.Length));
        body.AddRange(data);
        while (body.Count % 4 != 0) body.Add(0);
    }
    return Cat(Be32(version), Be16(tables.Length), Be16(0), Be16(0), Be16(0), dir.ToArray(), body.ToArray());
}

static (string, byte[])[] Good(byte[]? cmap = null, byte[]? name = null, byte[]? head = null, byte[]? hhea = null) => new[]
{
    ("cmap", cmap ?? Cmap(3, 1, 0x20, 0x7E)), ("glyf", new byte[8]), ("head", head ?? Head()), ("hhea", hhea ?? Hhea()),
    ("hmtx", new byte[8]), ("loca", new byte[8]), ("maxp", new byte[8]), ("name", name ?? Name("Test Sans Bold")),
};
static (string, byte[])[] Without(string tag) => Good().Where(t => t.Item1 != tag).ToArray();

byte[] good = Font(0x00010000, Good());
Check(ChatFontList.Usable(good), "a plain TrueType font is usable");
Check(ChatFontList.FullName(good) == "Test Sans Bold", "its full name is read");
Check(ChatFontList.Usable(Font(0x74727565, Good())), "an Apple 'true' font is usable");
Check(!ChatFontList.Usable(Font(0x4F54544F, Good())), "a CFF (OTTO) font is not");
Check(!ChatFontList.Usable(Font(0x74746366, Good())), "a collection (ttcf) is not");
foreach (string tag in new[] { "cmap", "glyf", "head", "hhea", "hmtx", "loca", "maxp" })
    Check(!ChatFontList.Usable(Font(0x00010000, Without(tag))), "a font with no " + tag + " table is not usable");
Check(ChatFontList.Usable(Font(0x00010000, Without("name"))), "a font with no name table is still usable");
Check(ChatFontList.FullName(Font(0x00010000, Without("name"))) == null, "and has no name");
Check(!ChatFontList.Usable(Font(0x00010000, Good(cmap: Cmap(3, 0, 0xF020, 0xF07E)))), "a symbol font (3,0 cmap in the private area) is not usable");
Check(!ChatFontList.Usable(Font(0x00010000, Good(cmap: Cmap(3, 0, 0x20, 0x7E)))), "a symbol-encoded cmap is not used even if it covers the letters");
Check(!ChatFontList.Usable(Font(0x00010000, Good(cmap: Cmap(3, 1, 0x41, 0x5A)))), "a font with capitals only is not usable");
Check(ChatFontList.Usable(Font(0x00010000, Good(cmap: Cmap(0, 3, 0x20, 0x7E)))), "a Unicode-platform cmap counts");
Check(!ChatFontList.Usable(Font(0x00010000, Good(head: Head(0)))), "0 units per em is not usable");
Check(!ChatFontList.Usable(Font(0x00010000, Good(hhea: Hhea(0, 0)))), "no line height is not usable");
Check(!ChatFontList.Usable(Font(0x00010000, Good(head: new byte[20]))), "a short head table is not usable");
Check(ChatFontList.FullName(Font(0x00010000, Good(name: Name("Mac Name", windows: false)))) == "Mac Name", "a Mac-only name is read");
Check(ChatFontList.FullName(Font(0x00010000, Good(name: Name("Odd##Name\n\tHere")))) == "OddNameHere", "a name is cleaned to plain text");
Check(ChatFontList.FullName(Font(0x00010000, Good(name: Name(new string('x', 200)))))?.Length == 60, "a long name is cut to 60");

// Damaged files never throw and are never usable.
Check(!ChatFontList.Usable((byte[]?)null) && !ChatFontList.Usable(Array.Empty<byte>()) && !ChatFontList.Usable(new byte[11]), "null, empty and tiny files");
var rng = new Random(12345);
int threw = 0, odd = 0;
for (int i = 0; i < 20000; i++)
{
    byte[] b = (byte[])good.Clone();
    if (i % 4 == 0) Array.Resize(ref b, rng.Next(0, good.Length));
    int flips = 1 + rng.Next(6);
    for (int f = 0; f < flips && b.Length > 0; f++) b[rng.Next(b.Length)] = (byte)rng.Next(256);
    try { ChatFontList.Usable(b); ChatFontList.FullName(b); }
    catch (Exception ex) { if (threw++ == 0) Console.WriteLine("  threw: " + ex); }
    odd++;
}
Check(threw == 0, $"20000 damaged copies: none throws ({threw} did)");
for (int i = 0; i < 2000; i++)
{
    var b = new byte[rng.Next(0, 4096)];
    rng.NextBytes(b);
    try { if (ChatFontList.Usable(b)) Check(false, "random bytes were called usable"); ChatFontList.FullName(b); }
    catch (Exception ex) { Check(false, "random bytes threw " + ex.GetType().Name); break; }
}
pass++;

// The setting is a bare .ttf file name.
foreach (string ok in new[] { "arial.ttf", "Comic Sans.TTF", "segoeui.ttf" })
    Check(ChatFontList.IsFileName(ok) && ChatFontList.Normalize(ok) == ok, ok + " is a file name");
foreach (string? bad in new[] { null, "", " ", "arial", "arial.otf", "msgothic.ttc", "..\\x.ttf", "a/b.ttf", "a\\b.ttf", "C:x.ttf", "x..ttf", "a|b.ttf", new string('a', 300) + ".ttf" })
    Check(!ChatFontList.IsFileName(bad) && ChatFontList.Normalize(bad) == "", (bad ?? "null") + " is refused");

// Scan and Read on real folders.
string root = Path.Combine(Path.GetTempPath(), "ChatFontTests-" + Guid.NewGuid().ToString("N"));
string a = Path.Combine(root, "system"), u = Path.Combine(root, "user");
Directory.CreateDirectory(a); Directory.CreateDirectory(u);
try
{
    File.WriteAllBytes(Path.Combine(a, "zeta.ttf"), Font(0x00010000, Good(name: Name("Zeta"))));
    File.WriteAllBytes(Path.Combine(a, "alpha.ttf"), Font(0x00010000, Good(name: Name("alpha Mono"))));
    File.WriteAllBytes(Path.Combine(a, "twin.ttf"), Font(0x00010000, Good(name: Name("Zeta"))));
    File.WriteAllBytes(Path.Combine(a, "noname.ttf"), Font(0x00010000, Without("name")));
    File.WriteAllBytes(Path.Combine(a, "symbols.ttf"), Font(0x00010000, Good(cmap: Cmap(3, 0, 0xF020, 0xF07E))));
    File.WriteAllBytes(Path.Combine(a, "junk.ttf"), new byte[] { 1, 2, 3 });
    File.WriteAllBytes(Path.Combine(a, "empty.ttf"), Array.Empty<byte>());
    File.WriteAllBytes(Path.Combine(a, "cff.otf"), good);
    File.WriteAllBytes(Path.Combine(u, "mine.ttf"), Font(0x00010000, Good(name: Name("My Own Font"))));
    File.WriteAllBytes(Path.Combine(u, "zeta.ttf"), Font(0x00010000, Good(name: Name("Shadowed"))));
    string[] folders = { a, u, Path.Combine(root, "not-there") };
    List<ChatFontList.Entry> list = ChatFontList.Scan(folders);
    string got = string.Join(" | ", list.Select(e => e.Label + "=" + e.File));
    // twin.ttf and zeta.ttf share a name: whichever the folder lists second carries its file name.
    Check(list.Count == 5 && list[0].Label == "alpha Mono" && list[1].Label == "My Own Font" && list[2].Label == "noname",
        "the list is sorted by name, user fonts included, a nameless font by its file: " + got);
    Check(list.Count(e => e.Label == "Zeta") == 1 && list.Count(e => e.Label.StartsWith("Zeta (")) == 1, "two fonts with one name are told apart: " + got);
    Check(!list.Any(e => e.Label == "Shadowed"), "a file name already seen in an earlier folder is listed once");
    Check(!list.Any(e => e.File is "symbols.ttf" or "junk.ttf" or "empty.ttf" or "cff.otf"), "unusable files are left out");
    Check(ChatFontList.Read("mine.ttf", folders) is { Length: > 0 }, "Read finds a font in the second folder");
    Check(ChatFontList.Read("MINE.TTF", folders) != null || !OperatingSystem.IsWindows(), "Read ignores case on Windows");
    Check(ChatFontList.Read("symbols.ttf", folders) == null && ChatFontList.Read("junk.ttf", folders) == null, "Read refuses unusable files");
    Check(ChatFontList.Read("gone.ttf", folders) == null && ChatFontList.Read("..\\system\\zeta.ttf", folders) == null && ChatFontList.Read("", folders) == null,
        "Read refuses missing files and paths");
    Check(ChatFontList.Scan(Array.Empty<string>()).Count == 0, "no folders: an empty list");
}
finally
{
    try { Directory.Delete(root, true); } catch { }
}

Console.WriteLine(fail == 0 ? $"PASS ({pass} checks)" : $"FAILED: {fail} of {pass + fail}");
return fail == 0 ? 0 : 1;
