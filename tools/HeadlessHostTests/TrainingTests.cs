// ============================================================================
//  TrainingTests - the v79 slots (GetTrainingInfo, Raise, TrainSkill) through the API
//  table: the numbers against the world model and the portal XpTable, the game actions
//  sent (0x0045 / 0x0044 / 0x0046 / 0x0047, each two u32), and the engine TrainingApi's
//  refusals (bad arguments, a changed cost, not enough XP or credits, one at a time).
//  The XP and credits a raise needs are put on the player for the test and taken back,
//  and so are ranks below the top (the captured character has everything at the top).
// ============================================================================

using System.Buffers.Binary;
using RynthCore.Engine.Compatibility;
using RynthCore.Headless.Dat;
using RynthCore.Headless.World;
using RynthCore.PluginSdk;

namespace HeadlessHostTests;

internal static unsafe class TrainingTests
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Register() => Suites.Add("training", Run, order: 35);

    private static Fixture F => Fixture.Shared;

    private static int Info(out TrainingInfoNative info, TrainingEntryNative[] entries)
    {
        TrainingInfoNative raw = default;
        raw.Size = (uint)sizeof(TrainingInfoNative);
        int n;
        fixed (TrainingEntryNative* p = entries)
            n = ((delegate* unmanaged[Cdecl]<TrainingInfoNative*, TrainingEntryNative*, int, int>)F.Api->GetTrainingInfoFn)(&raw, p, entries.Length);
        info = raw;
        return n;
    }

    private static int Raise(uint kind, uint stype, uint ranks, long expected, out long sent)
    {
        long s = 0;
        int r = ((delegate* unmanaged[Cdecl]<uint, uint, uint, long, long*, int>)F.Api->RaiseFn)(kind, stype, ranks, expected, &s);
        sent = s;
        return r;
    }

    private static int Train(uint stype, int credits) =>
        ((delegate* unmanaged[Cdecl]<uint, int, int>)F.Api->TrainSkillFn)(stype, credits);

    private static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));

    private static void Run()
    {
        Fixture f = F;
        using var _ = f.Context.Enter();
        T.Check(f.Api->GetTrainingInfoFn != 0 && f.Api->RaiseFn != 0 && f.Api->TrainSkillFn != 0, "the v79 slots are filled");
        SkillTable? table = SkillTable.Shared;
        if (table?.Xp == null)
        {
            T.Info("skipped: no portal dat XpTable on this machine");
            return;
        }
        WorldObject me = f.Session.World.PlayerObject!;
        PlayerState p = f.Session.World.Player;
        me.Int64s.TryGetValue(2, out long unassignedBefore);
        me.Ints.TryGetValue(24, out int creditsBefore);
        bool hadXp = me.Int64s.ContainsKey(2), hadCredits = me.Ints.ContainsKey(24);
        var focusBefore = p.Attributes[5];
        var manaBefore = p.Vitals[3];
        var skillBefore = p.Skills.Values.Where(s => s.Training >= 2).OrderBy(s => s.Id).First();
        try
        {
            Numbers(f, p, table);
            // Focus, mana and the first trained skill at rank 10, so each has ranks left to buy.
            p.Attributes[5] = focusBefore with { Ranks = 10, Xp = table.Xp!.AttributeXp[10] };
            p.Vitals[3] = manaBefore with { Ranks = 10, Xp = table.Xp.VitalXp[10] };
            uint[] st = skillBefore.Training >= 3 ? table.Xp.SpecializedXp : table.Xp.TrainedXp;
            p.Skills[skillBefore.Id] = skillBefore with { Ranks = 10, Xp = st[10] };
            Raises(f, me, table, skillBefore.Id);
            Training(f, me, table, p);
        }
        finally
        {
            if (hadXp) me.Int64s[2] = unassignedBefore; else me.Int64s.Remove(2);
            if (hadCredits) me.Ints[24] = creditsBefore; else me.Ints.Remove(24);
            p.Attributes[5] = focusBefore;
            p.Vitals[3] = manaBefore;
            p.Skills[skillBefore.Id] = skillBefore;
        }
    }

    private static void Numbers(Fixture f, PlayerState p, SkillTable table)
    {
        int datSkills = table.Skills.Values.Count(s => s.FromDat && s.Id >= 1 && s.Id <= 54 && s.Name.Length > 0);
        var entries = new TrainingEntryNative[128];
        int n = Info(out TrainingInfoNative info, entries);
        T.Eq(n, 9 + datSkills, "entries: six attributes, three vitals and the dat's skills");
        T.Check(info.InWorld && info.RaiseBound && info.TrainBound && info.HaveNumbers && (info.Flags & TrainingInfoFlags.HaveTables) != 0,
            $"flags: in the world, raise and train bound, numbers and tables (0x{info.Flags:X})");
        T.Check(!info.Busy, "nothing in flight");
        T.Eq(info.Size, (uint)sizeof(TrainingInfoNative), "the whole header was written");
        T.Eq(info.EntryCount, n, "EntryCount");
        T.Eq(info.StaleAfterMs, 3000, "StaleAfterMs (the engine's)");
        T.Check(info.AgeMs < 1000, $"numbers read when asked ({info.AgeMs} ms)");
        WorldObject me = f.Session.World.PlayerObject!;
        T.Eq(info.Level, me.Ints.TryGetValue(25, out int lv) ? lv : 0, "level");
        T.Eq(info.SkillCredits, me.Ints.TryGetValue(24, out int cr) ? cr : 0, "skill credits");
        T.Eq(info.UnassignedXp, me.Int64s.TryGetValue(2, out long ux) ? ux : 0, "unassigned XP");
        T.Eq(info.TotalXp, me.Int64s.TryGetValue(1, out long tx) ? tx : 0, "total XP");
        T.Info($"level {info.Level}, {info.SkillCredits} credits, {info.UnassignedXp:N0} unassigned / {info.TotalXp:N0} total XP, version {info.SnapshotVersion}");

        uint version = info.SnapshotVersion;
        Info(out TrainingInfoNative again, entries);
        T.Eq(again.SnapshotVersion, version, "the version holds while nothing changes");

        TrainingEntryNative str = entries[0];
        AttributeInfoCheck(p, str);
        TrainingEntryNative health = entries[6];
        T.Check(health.Kind == TrainingKind.Vital && health.Stype == 1, "the first vital is health, by its maximum (1)");
        T.Eq(entries[7].Stype, 3u, "stamina by its maximum (3)");
        T.Eq(entries[8].Stype, 5u, "mana by its maximum (5)");
        T.Eq(health.Ranks, p.Vitals[1].Ranks, "health ranks");
        T.Eq(health.CostOne, TrainingCosts.CostOf(table.Xp!.VitalXp, health.Ranks, health.XpSpent, 1), "health +1 from the vital table");

        int skills = 0, trained = 0;
        for (int i = 9; i < n; i++)
        {
            TrainingEntryNative e = entries[i];
            T.Check(e.Kind == TrainingKind.Skill, $"entry {i} is a skill");
            if (!p.Skills.TryGetValue(e.Stype, out var si)) continue;
            skills++;
            T.Eq(e.Class, si.Training, $"skill {e.Stype} class");
            T.Eq(e.Ranks, (uint)si.Ranks, $"skill {e.Stype} ranks");
            T.Eq(e.XpSpent, si.Xp, $"skill {e.Stype} XP spent");
            if (si.Training >= 2)
            {
                trained++;
                uint[] t = si.Training >= 3 ? table.Xp!.SpecializedXp : table.Xp!.TrainedXp;
                T.Eq(e.CostOne, TrainingCosts.CostOf(t, si.Ranks, si.Xp, 1), $"skill {e.Stype} +1 from the {(si.Training >= 3 ? "specialized" : "trained")} table");
                T.Check((e.Flags & (TrainingEntryFlags.Raisable | TrainingEntryFlags.AtTop)) != 0, $"skill {e.Stype} raisable or at the top");
            }
            else
            {
                T.Eq(e.CostOne, -1L, $"untrained skill {e.Stype} isn't raised with XP");
                SkillBaseInfo b = table.Get(e.Stype)!;
                T.Eq(e.TrainCredits, Math.Max(0, b.TrainedCost), $"untrained skill {e.Stype}: its train price");
            }
        }
        T.Check(skills > 20 && trained > 3, $"the character's skills are listed ({skills}, {trained} trained or specialized)");
    }

    private static void AttributeInfoCheck(PlayerState p, TrainingEntryNative str)
    {
        T.Check(str.Kind == TrainingKind.Attribute && str.Stype == 1, "the first entry is Strength");
        T.Eq(str.Ranks, p.Attributes[1].Ranks, "Strength ranks");
        T.Eq(str.XpSpent, p.Attributes[1].Xp, "Strength XP spent");
        T.Eq(str.Innate, p.Attributes[1].Init, "Strength innate");
        T.Eq(str.Base, (int)(p.Attributes[1].Init + p.Attributes[1].Ranks), "Strength base");
    }

    private static void Raises(Fixture f, WorldObject me, SkillTable table, uint skillId)
    {
        var entries = new TrainingEntryNative[128];
        Info(out _, entries);
        TrainingEntryNative focus = entries[4];
        T.Check(focus.Stype == 5 && focus.Ranks == 10 && focus.CostOne == table.Xp!.AttributeXp[11] - table.Xp.AttributeXp[10],
            $"Focus at rank 10: +1 costs the table's step ({focus.CostOne} XP)");
        me.Int64s[2] = 0;
        int mark = f.Mark;
        T.Eq(Raise(1, 5, 1, focus.CostOne, out _), (int)RaiseStatus.NotEnough, "no unassigned XP: NotEnough");
        me.Int64s[2] = 10_000_000_000L;
        Info(out TrainingInfoNative info, entries);
        focus = entries[4];
        T.Eq(Raise(0, 5, 1, focus.CostOne, out _), (int)RaiseStatus.BadArguments, "kind 0: BadArguments");
        T.Eq(Raise(2, 2, 1, 0, out _), (int)RaiseStatus.BadArguments, "vital 2 (not a maximum): BadArguments");
        T.Eq(Raise(1, 5, 0, 0, out _), (int)RaiseStatus.BadArguments, "0 ranks: BadArguments");
        T.Eq(Raise(1, 5, 101, 0, out _), (int)RaiseStatus.BadArguments, "101 ranks: BadArguments");
        T.Eq(Raise(1, 5, 1, focus.CostOne + 1, out _), (int)RaiseStatus.CostChanged, "a cost that isn't today's: CostChanged");
        T.Eq(f.ActionsSince(mark).Count, 0, "none of those sent anything");

        T.Eq(Raise(1, 5, 1, focus.CostOne, out long sent), (int)RaiseStatus.Sent, "Focus +1 for its cost: Sent");
        T.Eq(sent, focus.CostOne, "xpSent is the cost");
        var acts = f.ActionsSince(mark);
        T.Check(acts.Count == 1 && acts[0].Type == 0x0045 && acts[0].Payload.Length == 8
            && U32(acts[0].Payload, 0) == 5 && U32(acts[0].Payload, 4) == (uint)focus.CostOne,
            "RaiseAttribute 0x0045 (Focus, the XP) went out");
        Info(out info, entries);
        T.Check(info.Busy, "Busy until the server answers");
        T.Eq(Raise(1, 5, 1, 0, out _), (int)RaiseStatus.Busy, "a second raise meanwhile: Busy");

        // The server's answer: the unassigned XP moves.
        me.Int64s[2] = 10_000_000_000L - focus.CostOne;
        Info(out info, entries);
        T.Check(!info.Busy, "not Busy once the XP moved");
        TrainingEntryNative mana = entries[8];
        long ten = mana.CostTen;
        mark = f.Mark;
        if (ten > 0)
        {
            T.Eq(Raise(2, 5, 10, ten, out sent), (int)RaiseStatus.Sent, "mana +10 for its cost: Sent");
            acts = f.ActionsSince(mark);
            T.Check(acts.Count == 1 && acts[0].Type == 0x0044 && U32(acts[0].Payload, 0) == 5 && U32(acts[0].Payload, 4) == (uint)ten,
                "RaiseVital 0x0044 (the mana maximum 5, the XP for ten) went out");
            me.Int64s[2] -= ten;
        }

        // A trained skill.
        Info(out info, entries);
        TrainingEntryNative skill = entries.Take(info.EntryCount).FirstOrDefault(e => e.Kind == TrainingKind.Skill && e.Stype == skillId);
        T.Check(skill.Stype != 0 && skill.CostOne > 0 && skill.Affordable > 0, $"skill {skillId} at rank 10 can be raised ({skill.CostOne} XP)");
        mark = f.Mark;
        T.Eq(Raise(3, skill.Stype, 1, skill.CostOne, out _), (int)RaiseStatus.Sent, $"skill {skill.Stype} +1: Sent");
        acts = f.ActionsSince(mark);
        T.Check(acts.Count == 1 && acts[0].Type == 0x0046 && U32(acts[0].Payload, 0) == skill.Stype && U32(acts[0].Payload, 4) == (uint)skill.CostOne,
            "RaiseSkill 0x0046 (the skill, the XP) went out");
        me.Int64s[2] -= skill.CostOne;
        TrainingEntryNative untrained = entries.Take(info.EntryCount).FirstOrDefault(e => e.Kind == TrainingKind.Skill && e.Class == 1);
        if (untrained.Stype != 0)
            T.Eq(Raise(3, untrained.Stype, 1, 0, out _), (int)RaiseStatus.NotRaisable, $"untrained skill {untrained.Stype}: NotRaisable");
    }

    private static void Training(Fixture f, WorldObject me, SkillTable table, PlayerState p)
    {
        var entries = new TrainingEntryNative[128];
        Info(out TrainingInfoNative info, entries);
        TrainingEntryNative pick = entries.Take(info.EntryCount)
            .FirstOrDefault(e => e.Kind == TrainingKind.Skill && (e.Flags & TrainingEntryFlags.Trainable) != 0);
        if (pick.Stype == 0)
        {
            T.Info("no trainable untrained skill on this character: train not checked");
            return;
        }
        int price = pick.TrainCredits;
        me.Ints[24] = price - 1;
        int mark = f.Mark;
        T.Eq(Train(pick.Stype, price), (int)RaiseStatus.NotEnough, $"skill {pick.Stype}: {price - 1} credits for a {price} price: NotEnough");
        me.Ints[24] = price;
        T.Eq(Train(pick.Stype, price + 1), (int)RaiseStatus.CostChanged, "a price that isn't the dat's: CostChanged");
        T.Eq(Train(0, price), (int)RaiseStatus.BadArguments, "skill 0: BadArguments");
        uint trainedSkill = p.Skills.Values.First(s => s.Training >= 2).Id;
        T.Eq(Train(trainedSkill, 0), (int)RaiseStatus.NotRaisable, $"an already trained skill ({trainedSkill}): NotRaisable");
        T.Eq(f.ActionsSince(mark).Count, 0, "none of those sent anything");
        T.Eq(Train(pick.Stype, price), (int)RaiseStatus.Sent, $"skill {pick.Stype} ({table.Get(pick.Stype)?.Name}) trained for {price} credits: Sent");
        var acts = f.ActionsSince(mark);
        T.Check(acts.Count == 1 && acts[0].Type == 0x0047 && U32(acts[0].Payload, 0) == pick.Stype && U32(acts[0].Payload, 4) == (uint)price,
            "TrainSkill 0x0047 (the skill, the credits) went out");
        T.Eq(Train(pick.Stype, price), (int)RaiseStatus.Busy, "again before the server answers: Busy");
        me.Ints[24] = 0;   // the answer: the credits went
    }
}
