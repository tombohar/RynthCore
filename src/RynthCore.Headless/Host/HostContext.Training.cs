// ============================================================================
//  RynthCore.Headless - Host/HostContext.Training.cs
//  Spending experience the way the retail character window's "+" does: the plugin
//  API's v79 slots (HostApi.Training.cs) and the engine's Skills panel drawn by
//  rynth-host (RynthCore.HostUi, through HostUiLink) both come here, as they both go
//  to the engine's PlayerTraining in the game client.
//
//  The numbers (ReadProgress): the engine's PlayerProgress snapshot, filled from the
//  world model instead of AC's memory: per skill the class (1 untrained, 2 trained,
//  3 specialized), ranks, XP spent and innate level from the skill table, and the base
//  and buffed levels from the character sheet; per attribute and vital the ranks,
//  innate and XP spent, base and buffed (a vital's maximum); level (PropertyInt 25),
//  skill credits (24), total and unassigned XP (PropertyInt64 1, 2), luminance (6, 7),
//  vitae. The XP arithmetic and the checks are the engine's own (TrainingCosts, linked
//  into RynthCore.HostUi) over the portal XpTable (Dat/SkillTable.cs).
//
//  The sends (SendTraining): the client's CM_Train game actions, as the engine's
//  PlayerTraining documents them: 0x0045 RaiseAttribute (attribute 1..6, XP), 0x0044
//  RaiseVital (the vital's maximum 1 / 3 / 5, XP), 0x0046 RaiseSkill (skill, XP) and
//  0x0047 TrainSkill (skill, credits), each two u32. The server raises as many ranks as
//  the XP covers, and trains only an untrained skill for exactly the SkillTable's
//  trained cost.
//
//  As the engine's TrainingApi: in the world only; one raise at a time (Busy until the
//  unassigned XP or the credits move, or 5 s); the cost is worked out again from the
//  numbers now and refused when it isn't what the caller confirmed. Differences, each
//  because there is no acclient here: the numbers are read when asked (never stale),
//  the sends are always available, and a raise goes out at once (there is no AC main
//  thread to queue for, and no portal-space hold: the server takes it either way).
// ============================================================================

using RynthCore.Engine.Compatibility;
using RynthCore.Engine.ImGuiBackend.Panels;
using RynthCore.Headless.Dat;
using RynthCore.Headless.Messages;
using RynthCore.Headless.Net;
using RynthCore.Headless.World;
using RynthCore.PluginSdk;
using CharacterSheet = RynthCore.Headless.Host.Player.CharacterSheet;

namespace RynthCore.Headless.Host;

public sealed partial class HostContext
{
    public const uint TrainAttribute = 1, TrainVital = 2, TrainSkillKind = 3, TrainWithCredits = 4;
    public const uint ActionRaiseVital = 0x0044, ActionRaiseAttribute = 0x0045, ActionRaiseSkill = 0x0046, ActionTrainSkill = 0x0047;
    /// <summary>The engine's TrainingApi.StaleAfterMs (numbers here are read when asked, so never older).</summary>
    public const int TrainingStaleAfterMs = 3000;
    private const long TrainingBusyMs = 5000;

    private readonly object _trainGate = new();
    private long _trainBusyUntilMs;
    private long _trainBusyUnassigned;
    private int _trainBusyCredits;
    private readonly PlayerProgress _trainWork = new();
    private PlayerProgress? _trainSnapshot;
    private int _trainVersion;
    private long _trainReadMs;

    // The tables the panel and the API price against, made once per SkillTable.
    private static SkillTable? _tablesFrom;
    private static SkillDatTables? _tables;
    private static readonly object TablesGate = new();

    /// <summary>The player is in the world and described (the engine's TrainingApi.InWorld).</summary>
    internal bool TrainingInWorld => Session.State == global::RynthCore.Headless.Session.SessionState.InWorld && PlayerKnown;

    /// <summary>The sends exist on every session (a connected client is asked to send them).</summary>
    internal static bool TrainingBound => true;

    /// <summary>
    /// The portal SkillTable (the dat's skills only, as the engine's SkillDat) and XpTable, in the engine's
    /// shape; null when the dat isn't there or has no XpTable.
    /// </summary>
    internal SkillDatTables? TrainingTables
    {
        get
        {
            SkillTable? from = SkillFormulas;
            if (from?.Xp == null) return null;
            lock (TablesGate)
            {
                if (ReferenceEquals(from, _tablesFrom)) return _tables;
                var t = new SkillDatTables { Xp = from.Xp };
                t.AttributeXp = from.Xp.AttributeXp;
                t.VitalXp = from.Xp.VitalXp;
                t.TrainedXp = from.Xp.TrainedXp;
                t.SpecializedXp = from.Xp.SpecializedXp;
                t.LevelXp = from.Xp.LevelXp;
                foreach (SkillBaseInfo s in from.Skills.Values)
                {
                    if (!s.FromDat || s.Name.Length == 0) continue;
                    t.Skills[s.Id] = new SkillDatEntry
                    {
                        Id = s.Id, Name = s.Name, Description = s.Description, Icon = s.Icon,
                        TrainedCost = s.TrainedCost, SpecializedCost = s.SpecializedCost, Category = s.Category,
                        MinLevel = s.MinLevel, Attr1 = s.Formula.Attr1, Attr2 = s.Formula.Attr2, Divisor = s.Formula.Divisor,
                    };
                }
                _tablesFrom = from;
                _tables = t;
                return t;
            }
        }
    }

    // ── the numbers ─────────────────────────────────────────────────────────

    private int PlayerInt(uint key)
    {
        if (World.PlayerObject is { } me && me.Ints.TryGetValue(key, out int v)) return v;
        return World.Player.Description is { } d && d.Ints.TryGetValue(key, out int dv) ? dv : 0;
    }

    private long PlayerInt64(uint key)
    {
        if (World.PlayerObject is { } me && me.Int64s.TryGetValue(key, out long v)) return v;
        return World.Player.Description is { } d && d.Int64s.TryGetValue(key, out long dv) ? dv : 0;
    }

    /// <summary>
    /// The player's numbers into <paramref name="dst"/> (cleared first; buffs aren't read here: ReadStatBuffs).
    /// False when not in the world. The engine's ClientObjectHooks.ReadPlayerProgressLive, from the world model.
    /// </summary>
    internal bool ReadProgress(PlayerProgress dst)
    {
        dst.Clear();
        if (!TrainingInWorld) return false;
        PlayerState p = World.Player;
        CharacterSheet sheet = Sheet();
        dst.PlayerId = p.Id;

        foreach (SkillInfo si in p.Skills.Values)
        {
            uint id = si.Id;
            if (id < 1 || id > PlayerProgress.MaxSkill) continue;
            dst.SkillInTable[id] = true;
            dst.SkillClass[id] = si.Training;
            dst.SkillXpSpent[id] = si.Xp;
            dst.SkillRanks[id] = si.Ranks;
            dst.SkillInit[id] = si.Init;
            dst.SkillLevelKnown[id] = true;
            dst.SkillBuffed[id] = sheet.SkillBuffed(si);
            dst.SkillBase[id] = sheet.SkillBase(si);
        }
        dst.SkillTableRead = p.Skills.Count > 0;

        foreach (var (a, ai) in p.Attributes)
        {
            if (a < 1 || a > 6) continue;
            dst.AttrRanks[a] = ai.Ranks;
            dst.AttrInit[a] = ai.Init;
            dst.AttrXpSpent[a] = ai.Xp;
            dst.AttrBuffed[a] = sheet.AttributeBuffed(a);
            dst.AttrBase[a] = sheet.AttributeBase(a);
        }
        foreach (var (v, vi) in p.Vitals)
        {
            if (v < 1 || v > 3) continue;
            dst.VitalRanks[v] = vi.Ranks;
            dst.VitalInit[v] = vi.Init;
            dst.VitalXpSpent[v] = vi.Xp;
            dst.VitalBuffed[v] = sheet.VitalBuffedMax(v);
            dst.VitalBase[v] = sheet.VitalBaseMax(v);
        }
        dst.AttributeCacheRead = p.Attributes.Count > 0 || p.Vitals.Count > 0;

        dst.Level = PlayerInt(25);              // PropertyInt.Level
        dst.SkillCredits = PlayerInt(24);       // AvailableSkillCredits
        dst.TotalXp = PlayerInt64(1);           // TotalExperience
        dst.UnassignedXp = PlayerInt64(2);      // AvailableExperience
        dst.Luminance = PlayerInt64(6);         // AvailableLuminance
        dst.MaxLuminance = PlayerInt64(7);      // MaximumLuminance
        dst.Vitae = sheet.Vitae;
        return true;
    }

    /// <summary>
    /// The player's enchantments as the engine's EnchantmentHooks.CopyPlayerStatMods gives them (spell, expiry in
    /// server seconds or double.MaxValue, StatMod type, key and value, spell category); the count, -1 when unknown.
    /// </summary>
    internal int ReadStatBuffs(uint[] spells, double[] expiries, uint[] types, uint[] keys, float[] values, uint[] categories)
    {
        if (!TrainingInWorld) return -1;
        int max = Math.Min(Math.Min(Math.Min(spells.Length, expiries.Length), Math.Min(types.Length, keys.Length)),
            Math.Min(values.Length, categories.Length));
        int n = 0;
        foreach (Enchantment e in World.Player.Enchantments)
        {
            if (n >= max) break;
            spells[n] = e.SpellId;
            expiries[n] = EnchantmentExpiry(e);
            types[n] = e.StatModType;
            keys[n] = e.StatModKey;
            values[n] = e.StatModValue;
            categories[n] = e.Category;
            n++;
        }
        return n;
    }

    /// <summary>The numbers now, as one snapshot whose Version changes whenever any of them does; null out of the world.</summary>
    internal PlayerProgress? TrainingNumbers()
    {
        if (!ReadProgress(_trainWork))
        {
            _trainSnapshot = null;
            return null;
        }
        if (_trainSnapshot == null || !_trainSnapshot.SameAs(_trainWork))
        {
            var s = new PlayerProgress();
            s.CopyFrom(_trainWork);
            s.Version = ++_trainVersion;
            _trainSnapshot = s;
        }
        _trainReadMs = NowMs;
        return _trainSnapshot;
    }

    // ── the sends ───────────────────────────────────────────────────────────

    /// <summary>
    /// Sends one raise (kind 1 attribute 1..6, 2 vital maximum 1 / 3 / 5, 3 skill: <paramref name="amount"/> XP)
    /// or a train (4: <paramref name="amount"/> credits). False when the target is invalid, the amount 0 or not in
    /// the world. The engine's PlayerTraining.Raise; what the panel and the API's Raise / TrainSkill both send with.
    /// </summary>
    internal bool SendTraining(uint kind, uint stype, uint amount)
    {
        bool valid = kind switch
        {
            TrainAttribute => stype >= 1 && stype <= 6,
            TrainVital => stype is 1 or 3 or 5,
            TrainSkillKind or TrainWithCredits => stype >= 1 && stype <= PlayerProgress.MaxSkill,
            _ => false,
        };
        if (!valid || amount == 0) return false;
        if (!TrainingInWorld)
        {
            Log($"[training] {kind} {stype} not sent - not in the world");
            return false;
        }
        uint action = kind switch
        {
            TrainAttribute => ActionRaiseAttribute,
            TrainVital => ActionRaiseVital,
            TrainWithCredits => ActionTrainSkill,
            _ => ActionRaiseSkill,
        };
        Session.SendGameAction(action, new WireWriter(8).U32(stype).U32(amount).ToArray());
        Log(kind == TrainWithCredits
            ? $"[training] train skill {stype} with {amount} credits"
            : $"[training] raise {(kind == TrainAttribute ? "attribute" : kind == TrainVital ? "vital" : "skill")} {stype} with {amount:N0} XP");
        return true;
    }

    // ── the API (v79), as the engine's Compatibility/TrainingApi.cs ─────────

    private bool TrainingBusy(PlayerProgress? s, long now)
    {
        lock (_trainGate)
        {
            if (now >= _trainBusyUntilMs) return false;
            // The server answered: the unassigned XP or the credits moved.
            if (s != null && (s.UnassignedXp != _trainBusyUnassigned || s.SkillCredits != _trainBusyCredits))
            {
                _trainBusyUntilMs = 0;
                return false;
            }
            return true;
        }
    }

    private void MarkTrainingBusy(PlayerProgress s)
    {
        lock (_trainGate)
        {
            _trainBusyUntilMs = NowMs + TrainingBusyMs;
            _trainBusyUnassigned = s.UnassignedXp;
            _trainBusyCredits = s.SkillCredits;
        }
    }

    /// <summary>v79 GetTrainingInfo: the number of entries there are (entries may be null to ask; at most maxEntries are written).</summary>
    internal unsafe int TrainingInfo(TrainingInfoNative* info, TrainingEntryNative* entries, int maxEntries)
    {
        bool inWorld = TrainingInWorld;
        PlayerProgress? s = inWorld ? TrainingNumbers() : null;
        SkillDatTables? dat = TrainingTables;
        long now = NowMs;

        int count = 0;
        if (s != null && dat != null)
        {
            count = 6 + 3;
            for (uint id = 1; id <= PlayerProgress.MaxSkill; id++)
                if (dat.Skills.ContainsKey(id)) count++;
        }

        if (info != null && info->Size >= 8)
        {
            TrainingInfoNative o = default;
            uint flags = 0;
            if (inWorld) flags |= TrainingInfoFlags.InWorld;
            if (TrainingBound) flags |= TrainingInfoFlags.RaiseBound | TrainingInfoFlags.TrainBound;
            if (s != null) flags |= TrainingInfoFlags.HaveNumbers;
            if (dat != null) flags |= TrainingInfoFlags.HaveTables;
            if (TrainingBusy(s, now)) flags |= TrainingInfoFlags.Busy;
            o.Flags = flags;
            o.SnapshotVersion = s != null ? (uint)s.Version : 0;
            o.AgeMs = s != null ? (uint)Math.Clamp(now - _trainReadMs, 0, uint.MaxValue - 1) : uint.MaxValue;
            o.UnassignedXp = s?.UnassignedXp ?? -1;
            o.TotalXp = s?.TotalXp ?? -1;
            o.Level = s?.Level ?? 0;
            o.SkillCredits = s?.SkillCredits ?? -1;
            o.EntryCount = count;
            o.StaleAfterMs = TrainingStaleAfterMs;
            uint n = Math.Min(info->Size, (uint)sizeof(TrainingInfoNative));
            Buffer.MemoryCopy(&o, info, n, n);
            info->Size = n;
        }

        if (entries == null || maxEntries <= 0 || s == null || dat == null)
            return count;

        int w = 0;
        for (uint a = 1; a <= 6 && w < maxEntries; a++)
            entries[w++] = TrainingEntry(TrainAttribute, a, 0, s.AttrRanks[a], s.AttrXpSpent[a], s.AttrInit[a],
                (int)s.AttrBase[a], (int)s.AttrBuffed[a], dat.Xp.AttributeXp, s.UnassignedXp);
        for (uint v = 1; v <= 3 && w < maxEntries; v++)
            entries[w++] = TrainingEntry(TrainVital, v * 2 - 1, 0, s.VitalRanks[v], s.VitalXpSpent[v], s.VitalInit[v],
                (int)s.VitalBase[v], (int)s.VitalBuffed[v], dat.Xp.VitalXp, s.UnassignedXp);
        for (uint id = 1; id <= PlayerProgress.MaxSkill && w < maxEntries; id++)
        {
            if (!dat.Skills.TryGetValue(id, out SkillDatEntry? e)) continue;
            uint cls = s.SkillClass[id];
            TrainingEntryNative x = TrainingEntry(TrainSkillKind, id, cls, s.SkillRanks[id], s.SkillXpSpent[id], s.SkillInit[id],
                s.SkillBase[id], s.SkillBuffed[id], TrainingCosts.TableFor(dat.Xp, TrainSkillKind, cls), s.UnassignedXp);
            if (e.UsableUntrained) x.Flags |= TrainingEntryFlags.UsableUntrained;
            if (cls < 2)
            {
                x.TrainCredits = Math.Max(0, e.TrainedCost);
                if (x.TrainCredits > 0) x.Flags |= TrainingEntryFlags.Trainable;
            }
            entries[w++] = x;
        }
        return count;
    }

    private static TrainingEntryNative TrainingEntry(uint kind, uint stype, uint cls, uint ranks, uint spent, uint init,
                                                     int baseValue, int buffed, uint[]? table, long unassigned)
    {
        var x = new TrainingEntryNative
        {
            Kind = (TrainingKind)kind, Stype = stype, Class = cls, Ranks = ranks, XpSpent = spent, Innate = init,
            Base = baseValue, Buffed = buffed, CostOne = -1, CostTen = -1,
        };
        if (table != null && table.Length > 0)
        {
            x.RanksLeft = TrainingCosts.RanksLeft(table, ranks);
            if (x.RanksLeft == 0) x.Flags |= TrainingEntryFlags.AtTop;
            else x.Flags |= TrainingEntryFlags.Raisable;
            x.CostOne = TrainingCosts.CostOf(table, ranks, spent, 1);
            x.CostTen = TrainingCosts.CostOf(table, ranks, spent, 10);
            x.Affordable = TrainingCosts.Affordable(table, ranks, spent, Math.Max(0, unassigned));
        }
        return x;
    }

    /// <summary>The numbers to act on, or why not.</summary>
    private RaiseStatus TrainingReady(out PlayerProgress? s, out SkillDatTables? dat)
    {
        s = null;
        dat = TrainingTables;
        if (!TrainingInWorld) return RaiseStatus.NotInWorld;
        s = TrainingNumbers();
        if (s == null || dat == null || !s.AttributeCacheRead || !s.SkillTableRead) return RaiseStatus.NotReady;
        if (TrainingBusy(s, NowMs)) return RaiseStatus.Busy;
        return RaiseStatus.Sent;
    }

    /// <summary>
    /// v79 Raise: <paramref name="ranks"/> ranks of one attribute (1..6), vital (1 health, 3 stamina, 5 mana) or
    /// trained / specialized skill, for exactly <paramref name="expectedXp"/> (0 = don't compare).
    /// </summary>
    internal RaiseStatus Raise(uint kind, uint stype, uint ranks, long expectedXp, out long xpSent)
    {
        xpSent = 0;
        bool target = kind switch
        {
            TrainAttribute => stype >= 1 && stype <= 6,
            TrainVital => stype is 1 or 3 or 5,
            TrainSkillKind => stype >= 1 && stype <= PlayerProgress.MaxSkill,
            _ => false,
        };
        if (ranks < 1 || ranks > TrainingCosts.MaxRanksPerRaise || expectedXp < 0 || !target)
            return RaiseStatus.BadArguments;
        if (!TrainingBound) return RaiseStatus.Unavailable;

        RaiseStatus ready = TrainingReady(out PlayerProgress? s, out SkillDatTables? dat);
        if (ready != RaiseStatus.Sent) return ready;

        uint[]? table;
        uint have, spent;
        switch (kind)
        {
            case TrainAttribute:
                table = dat!.Xp.AttributeXp; have = s!.AttrRanks[stype]; spent = s.AttrXpSpent[stype];
                break;
            case TrainVital:
                uint v = (stype + 1) / 2;
                table = dat!.Xp.VitalXp; have = s!.VitalRanks[v]; spent = s.VitalXpSpent[v];
                break;
            default:
                table = TrainingCosts.TableFor(dat!.Xp, TrainSkillKind, s!.SkillClass[stype]); have = s.SkillRanks[stype]; spent = s.SkillXpSpent[stype];
                break;
        }

        RaiseStatus check = TrainingCosts.CheckRaise(table, have, spent, s.UnassignedXp, (int)ranks, expectedXp, out long cost);
        if (check != RaiseStatus.Sent) return check;
        if (!SendTraining(kind, stype, (uint)cost)) return RaiseStatus.SendFailed;
        MarkTrainingBusy(s);
        xpSent = cost;
        return RaiseStatus.Sent;
    }

    /// <summary>v79 TrainSkill: untrained -> trained for exactly the SkillTable's credit price.</summary>
    internal RaiseStatus TrainSkill(uint stype, int expectedCredits)
    {
        if (stype < 1 || stype > PlayerProgress.MaxSkill || expectedCredits < 0) return RaiseStatus.BadArguments;
        if (!TrainingBound) return RaiseStatus.Unavailable;

        RaiseStatus ready = TrainingReady(out PlayerProgress? s, out SkillDatTables? dat);
        if (ready != RaiseStatus.Sent) return ready;
        if (!dat!.Skills.TryGetValue(stype, out SkillDatEntry? e)) return RaiseStatus.NotRaisable;

        RaiseStatus check = TrainingCosts.CheckTrain(s!.SkillClass[stype], e.TrainedCost, s.SkillCredits, expectedCredits);
        if (check != RaiseStatus.Sent) return check;
        if (!SendTraining(TrainWithCredits, stype, (uint)e.TrainedCost)) return RaiseStatus.SendFailed;
        MarkTrainingBusy(s);
        return RaiseStatus.Sent;
    }
}
