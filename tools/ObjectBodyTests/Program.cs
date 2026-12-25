using RynthCore.Engine.Compatibility;

// A little memory: words by address. Reading one that wasn't put there is a crash in the client, so it throws here.
var memory = new Dictionary<uint, uint>();
int failed = 0, checks = 0;
const uint Object = 0x10000000, Parts = 0x20000000, Setup = 0x90000000, Module = 0x30000000;   // the setup above 2 GB, as AC's heap can be

bool CanRead(uint address, int length)
{
    for (uint a = address; a < address + (uint)length; a += 4) if (!memory.ContainsKey(a)) return false;
    return true;
}
uint Read(uint address) => memory.TryGetValue(address, out uint v) ? v : throw new InvalidOperationException($"read of 0x{address:X8}, never checked");
uint F(float f) => BitConverter.SingleToUInt32Bits(f);
void Block(uint at, int from, int to) { for (int o = from; o <= to; o += 4) memory[at + (uint)o] = 0xCDCDCDCD; }
void Check(bool ok, string what) { checks++; if (!ok) { failed++; Console.WriteLine("  FAIL " + what); } }

// A Drudge as the client has one: setup 0x02000001 1.835 m high, 0.4 m round, drawn at 1.5 times the size.
void Whole()
{
    memory.Clear();
    Block(Object, 0, 0xA8); memory[Object + 0x10] = Parts;
    Block(Parts, 0, 0x6C); memory[Parts + 0x54] = Setup; memory[Parts + 0x60] = F(2f); memory[Parts + 0x64] = F(3f); memory[Parts + 0x68] = F(1.5f);
    Block(Setup, 0, 0x6C); memory[Setup + 0x28] = 0x02000001; memory[Setup + 0x60] = F(1.835f); memory[Setup + 0x64] = F(0.4f);
}
bool Try(out ObjectBody.Size s) => ObjectBody.TryRead(Object, CanRead, Read, out s);

Whole();
Check(Try(out var size) && size.SetupId == 0x02000001, "its model");
Check(Math.Abs(size.Height - 1.835f * 1.5f) < 1e-4, $"its height is the setup's times scale z ({size.Height})");
Check(Math.Abs(size.Radius - 0.4f * 1.5f) < 1e-4, $"and its radius too ({size.Radius})");

memory[Setup + 0x28] = 0;
Check(Try(out size) && size is { SetupId: 0, Height: > 2.7f }, "a setup the client made around a single part: no id, a size");
memory[Setup + 0x28] = 0xCDCDCDCD;
Check(!Try(out size) && size == default, "leftovers where the setup was: nothing");

foreach (var (what, height) in new[] { ("not a number", float.NaN), ("endless", float.PositiveInfinity), ("negative", -1f), ("a kilometre", 1000f) })
{
    Whole(); memory[Setup + 0x60] = F(height);
    Check(!Try(out _), "a height that is " + what + ": nothing");
}
Whole(); memory[Object + 0x10] = 0; Check(!Try(out _), "no parts yet: nothing");
Whole(); memory[Parts + 0x54] = 0; Check(!Try(out _), "no setup yet: nothing");
Check(!ObjectBody.TryRead(0, CanRead, Read, out _), "no object: nothing");
// Each block gone in turn: it must be found unreadable before it is read (Read throws otherwise).
foreach (uint gone in new[] { Object, Parts, Setup })
{
    Whole();
    foreach (uint a in memory.Keys.Where(k => k >= gone && k < gone + 0x100).ToList()) memory.Remove(a);
    Check(!Try(out _), $"the block at 0x{gone:X8} freed: nothing, and not read");
}

memory.Clear(); Block(Module, 0x8C, 0x90); memory[Module + 0x8C] = 0x50C4A54A; memory[Module + 0x90] = 0x00010000;
Check(ObjectBody.TryReadOptions(Module, CanRead, Read, out uint one, out uint two) && one == 0x50C4A54A && two == 0x00010000, "the two option words (Use Fast Missiles on)");
memory.Remove(Module + 0x90);
Check(!ObjectBody.TryReadOptions(Module, CanRead, Read, out _, out _) && !ObjectBody.TryReadOptions(0, CanRead, Read, out _, out _), "no module: nothing");

Console.WriteLine(failed == 0 ? $"PASS: {checks} checks" : $"FAIL: {failed} of {checks}");
return failed == 0 ? 0 : 1;
