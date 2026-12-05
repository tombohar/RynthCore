using RynthCore.Engine.Compatibility;

namespace EquipmentTrackerTests;

internal static class Program
{
    private static int _checks, _failed;
    private static string _case = "";

    private const uint Melee = 0x00100000, Shield = 0x00200000, Missile = 0x00400000, Ammo = 0x00800000;
    private const uint Chest = 0x00000200, UpperArms = 0x00000800, Head = 0x00000001;
    private const uint Bow = 0x80000602, Arrows = 0x80000604, Helm = 0x80000700, Hauberk = 0x80000701, Sleeves = 0x80000702;

    private static int Main()
    {
        Run("used-up arrow stacks leave the record when the next stack goes on (the 38 h archer)", UsedUpStacksLeave);
        Run("a wield replaces whatever else the record has in that slot, and only that", WieldReplacesSlot);
        Run("armour over several slots displaces each piece it covers, nothing else", MultiSlotArmour);
        Run("the same item wielded again, or moved to another slot, is one entry", SameItemOnce);
        Run("a wield at 0 and a gone item leave the record; an unknown item changes nothing", WieldZeroAndGone);
        Console.WriteLine($"{_checks} check(s), {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        _case = name;
        int before = _failed;
        try { test(); }
        catch (Exception ex) { Fail($"threw {ex.GetType().Name}: {ex.Message}"); }
        Console.WriteLine($"[{(_failed == before ? "PASS" : "FAIL")}]  {name}");
    }

    private static void Check(bool ok, string what) { _checks++; if (!ok) Fail(what); }
    private static void Fail(string what) { _failed++; Console.WriteLine($"   FAIL {_case}: {what}"); }

    private static Dictionary<uint, uint> Kit() => new()
    {
        [Helm] = Head, [Hauberk] = Chest | UpperArms, [Bow] = Missile,
    };

    private static void UsedUpStacksLeave()
    {
        var rec = Kit();
        // 120 stacks, each shot to nothing with no message the record follows, the next one wielded.
        for (uint i = 0; i < 120; i++)
        {
            WieldedRecord.Wield(rec, 0x80001000 + i, Ammo);
            Check(rec.Count == 4, $"stack {i}: the record holds the kit and one stack (has {rec.Count})");
        }
        var dropped = WieldedRecord.Wield(rec, Arrows, Ammo);
        Check(dropped != null && dropped.Count == 1 && dropped[0] == 0x80001000 + 119, "the next stack drops the last used-up one");
        Check(rec.Count == 4 && rec[Arrows] == Ammo, "the stack on now is in the record");
        Check(rec.ContainsKey(Helm) && rec.ContainsKey(Hauberk) && rec.ContainsKey(Bow), "the rest of the kit stays");
    }

    private static void WieldReplacesSlot()
    {
        var rec = Kit();
        const uint Crossbow = 0x80000603;
        var dropped = WieldedRecord.Wield(rec, Crossbow, Missile);
        Check(dropped != null && dropped.Count == 1 && dropped[0] == Bow, "the bow is no longer on");
        Check(rec.ContainsKey(Crossbow) && !rec.ContainsKey(Bow), "the crossbow is");
        Check(rec.ContainsKey(Helm) && rec.ContainsKey(Hauberk), "the armour stays");
        Check(WieldedRecord.Wield(rec, Arrows, Ammo) == null, "a free slot displaces nothing");
        Check(WieldedRecord.Wield(rec, 0x80000610, Shield) == null && WieldedRecord.Wield(rec, 0x80000611, Melee) == null,
              "the shield and melee slots are separate");
        Check(rec.Count == 6, $"six on (has {rec.Count})");
    }

    private static void MultiSlotArmour()
    {
        var rec = Kit();
        rec.Remove(Hauberk);
        rec[Sleeves] = UpperArms;
        rec[0x80000703] = Chest;
        var dropped = WieldedRecord.Wield(rec, Hauberk, Chest | UpperArms);
        Check(dropped != null && dropped.Count == 2 && dropped.Contains(Sleeves) && dropped.Contains(0x80000703u), "both covered pieces go");
        Check(rec.ContainsKey(Helm) && rec.ContainsKey(Bow) && rec[Hauberk] == (Chest | UpperArms), "the helm and bow stay; the hauberk is on");
    }

    private static void SameItemOnce()
    {
        var rec = Kit();
        Check(WieldedRecord.Wield(rec, Bow, Missile) == null, "the bow again displaces nothing");
        Check(rec.Count == 3 && rec[Bow] == Missile, "still one entry");
        const uint Dagger = 0x80000620;
        WieldedRecord.Wield(rec, Dagger, Melee);
        WieldedRecord.Wield(rec, Dagger, Shield);   // the off hand
        Check(rec[Dagger] == Shield && rec.Count == 4, "moved to the off hand: one entry, the new slot");
    }

    private static void WieldZeroAndGone()
    {
        var rec = Kit();
        Check(WieldedRecord.Wield(rec, Bow, 0) == null && !rec.ContainsKey(Bow), "a wield at 0 takes it off");
        Check(WieldedRecord.Gone(rec, Helm) && !rec.ContainsKey(Helm), "a gone item leaves");
        Check(!WieldedRecord.Gone(rec, 0x80009999), "an item not on: false");
        Check(rec.Count == 1 && rec.ContainsKey(Hauberk), "only the hauberk is left");
    }
}
