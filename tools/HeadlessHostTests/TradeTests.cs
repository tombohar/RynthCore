// ============================================================================
//  TradeTests - player-to-player trade without a client (Host/HostContext.Trade.cs,
//  API v72): the state the trade game events build (RegisterTrade, AddToTrade,
//  RemoveFromTrade, Accept / Decline / Reset / Close, TradeFailure,
//  ClearTradeAcceptance, WeenieError TradeComplete) as GetTradeState / GetTradeItems
//  answer it; each action's game action (opcode + payload, AcceptTrade's packed
//  Trade object included); the engine's refusals (out of the world, id 0).
// ============================================================================

using System.Buffers.Binary;
using System.Reflection;
using RynthCore.Headless.Host;
using RynthCore.Headless.Session;
using RynthCore.PluginSdk;

namespace HeadlessHostTests;

internal static unsafe class TradeTests
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Register() => Suites.Add("trade", Run, order: 70);

    private const uint Partner = 0x50000ABC, ItemA = 0x80001001, ItemB = 0x80001002, ItemP = 0x80002001;
    private const double Stamp = 1234.5;

    private static Fixture F => Fixture.Shared;
    private static RynthCoreApiNative* Api => F.Api;
    private static uint Me => F.Session.World.Player.Id;

    private static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));

    private static byte[] U32s(params uint[] v)
    {
        var b = new byte[v.Length * 4];
        for (int i = 0; i < v.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(i * 4), v[i]);
        return b;
    }

    private static byte[] GameEvent(uint type, byte[] body)
    {
        var b = new byte[16 + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(b, 0xF7B0);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), Me);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), 0x1000);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), type);
        body.CopyTo(b, 16);
        return b;
    }

    private static void Event(uint type, params uint[] v) => F.Receive(GameEvent(type, U32s(v)));

    private static void RegisterTrade(uint initiator, uint partner, double stamp)
    {
        var body = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(body, initiator);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4), partner);
        BinaryPrimitives.WriteDoubleLittleEndian(body.AsSpan(8), stamp);
        F.Receive(GameEvent(0x01FD, body));
    }

    private static TradeStateNative State()
    {
        TradeStateNative s = default;
        s.Size = (uint)sizeof(TradeStateNative);
        int n = ((delegate* unmanaged[Cdecl]<TradeStateNative*, int>)Api->GetTradeStateFn)(&s);
        T.Eq(n, sizeof(TradeStateNative), "GetTradeState writes the whole struct");
        return s;
    }

    private static uint[] Items(int side)
    {
        var get = (delegate* unmanaged[Cdecl]<int, uint*, int, int>)Api->GetTradeItemsFn;
        int count = get(side, null, 0);
        if (count <= 0) return Array.Empty<uint>();
        var buf = new uint[count];
        fixed (uint* p = buf) get(side, p, count);
        return buf;
    }

    /// <summary>Exactly one action of <paramref name="type"/> sent since the mark (and nothing else): its payload.</summary>
    private static byte[] One(int mark, uint type, string what)
    {
        var sent = F.ActionsSince(mark);
        T.Check(sent.Count == 1 && sent[0].Type == type,
            $"{what}: one 0x{type:X4} sent (got {string.Join(", ", sent.Select(s => $"0x{s.Type:X4}"))})");
        return sent.Count > 0 ? sent[^1].Payload : Array.Empty<byte>();
    }

    private static delegate* unmanaged[Cdecl]<uint, int> OpenFn => (delegate* unmanaged[Cdecl]<uint, int>)Api->TradeOpenFn;
    private static delegate* unmanaged[Cdecl]<uint, uint, int> AddFn => (delegate* unmanaged[Cdecl]<uint, uint, int>)Api->TradeAddFn;
    private static delegate* unmanaged[Cdecl]<int> AcceptFn => (delegate* unmanaged[Cdecl]<int>)Api->TradeAcceptFn;
    private static delegate* unmanaged[Cdecl]<int> DeclineFn => (delegate* unmanaged[Cdecl]<int>)Api->TradeDeclineFn;
    private static delegate* unmanaged[Cdecl]<int> ResetFn => (delegate* unmanaged[Cdecl]<int>)Api->TradeResetFn;
    private static delegate* unmanaged[Cdecl]<int> CloseFn => (delegate* unmanaged[Cdecl]<int>)Api->TradeCloseFn;

    private static void Run()
    {
        T.Check(Api->GetTradeStateFn != IntPtr.Zero && Api->GetTradeItemsFn != IntPtr.Zero && Api->TradeOpenFn != IntPtr.Zero
                && Api->TradeAddFn != IntPtr.Zero && Api->TradeAcceptFn != IntPtr.Zero && Api->TradeDeclineFn != IntPtr.Zero
                && Api->TradeResetFn != IntPtr.Zero && Api->TradeCloseFn != IntPtr.Zero, "the eight trade slots are filled");
        T.Eq(sizeof(TradeStateNative), 96, "TradeStateNative is 96 bytes");
        NotInWorld();

        using var _ = F.Context.Enter();
        T.Check(F.Session.State == SessionState.InWorld && Me != 0, "session in world");
        BadArguments();
        Actions();
        Initiator();
        SecondParty();
    }

    // ── reads: bad arguments, the empty state ───────────────────────────────

    private static void BadArguments()
    {
        var get = (delegate* unmanaged[Cdecl]<TradeStateNative*, int>)Api->GetTradeStateFn;
        T.Eq(get(null), 0, "GetTradeState(null): 0");
        TradeStateNative s = default;
        s.Size = 4;
        T.Eq(get(&s), 0, "GetTradeState with Size 4: 0");
        s.Size = 8;
        s.Generation = 0xDEADBEEF;
        T.Eq(get(&s), 8, "GetTradeState with Size 8: 8 bytes");
        T.Check(s.Size == 8 && s.Generation == 0xDEADBEEF, "Size 8: only Size and Flags written");
        s = default;
        s.Size = 500;
        T.Eq(get(&s), 96, "GetTradeState with a bigger Size: 96 (what it has)");
        T.Eq(s.Size, 96u, "Size out: 96");

        TradeStateNative st = State();
        T.Check((st.Flags & 0x18) == 0x18, $"Watching and ActionsAvailable always set (flags 0x{st.Flags:X})");
        T.Check((st.Flags & 1) == 0 && st.PartnerId == 0 && st.SelfItemCount == 0, "no trade open at the start");

        var items = (delegate* unmanaged[Cdecl]<int, uint*, int, int>)Api->GetTradeItemsFn;
        T.Eq(items(0, null, 0), -1, "GetTradeItems side 0: -1");
        T.Eq(items(3, null, 0), -1, "GetTradeItems side 3: -1");
        T.Eq(items(1, null, 0), 0, "GetTradeItems side 1, nothing in the window: 0");
        T.Eq(items(2, null, 0), 0, "GetTradeItems side 2, nothing in the window: 0");
    }

    // ── actions, refusals ───────────────────────────────────────────────────

    private static void Actions()
    {
        int m = F.Mark;
        T.Eq(OpenFn(0), 0, "TradeOpen(0): 0");
        T.Eq(AddFn(0, 0), 0, "TradeAdd(item 0): 0");
        T.Check(F.ActionsSince(m).Count == 0, "nothing sent for the refusals");

        m = F.Mark;
        T.Eq(OpenFn(Partner), 1, "TradeOpen(partner): 1");
        byte[] p = One(m, 0x01F6, "TradeOpen");
        T.Check(p.Length == 4 && U32(p, 0) == Partner, "0x01F6 payload: the target");

        m = F.Mark;
        T.Eq(AddFn(ItemA, 3), 1, "TradeAdd(item, slot 3): 1");
        p = One(m, 0x01F8, "TradeAdd");
        T.Check(p.Length == 8 && U32(p, 0) == ItemA && U32(p, 4) == 3, "0x01F8 payload: item, slot");

        // Like the engine, these don't ask whether a trade is open.
        m = F.Mark;
        T.Eq(DeclineFn(), 1, "TradeDecline: 1");
        T.Check(One(m, 0x01FB, "TradeDecline").Length == 0, "0x01FB has no payload");
        m = F.Mark;
        T.Eq(ResetFn(), 1, "TradeReset: 1");
        T.Check(One(m, 0x0204, "TradeReset").Length == 0, "0x0204 has no payload");
        m = F.Mark;
        T.Eq(CloseFn(), 1, "TradeClose: 1");
        T.Check(One(m, 0x01F7, "TradeClose").Length == 0, "0x01F7 has no payload");

        // AcceptTrade with no trade ever registered: the client's fresh Trade object.
        m = F.Mark;
        T.Eq(AcceptFn(), 1, "TradeAccept with no trade: 1");
        p = One(m, 0x01FA, "TradeAccept (no trade)");
        T.Check(p.Length == 36 && U32(p, 0) == 0 && BinaryPrimitives.ReadDoubleLittleEndian(p.AsSpan(4)) == -1.0
                && U32(p, 12) == 0 && U32(p, 16) == 0 && U32(p, 20) == 1 && U32(p, 24) == 0 && U32(p, 28) == 0 && U32(p, 32) == 0,
            $"fresh Trade object: partner 0, stamp -1.0, stage 0, accepted 1, both lists empty ({Convert.ToHexString(p)})");
        TradeStateNative s = State();
        T.Check((s.Flags & 1) == 0 && s.Sequence == 0, "the actions themselves change no state (the server's events do)");
    }

    // ── a trade this character opened ───────────────────────────────────────

    private static void Initiator()
    {
        TradeStateNative s0 = State();
        RegisterTrade(Me, Partner, Stamp);
        TradeStateNative s = State();
        T.Check((s.Flags & 1) != 0, "RegisterTrade: open");
        T.Eq(s.Generation, s0.Generation + 1, "RegisterTrade: Generation +1");
        T.Eq(s.Sequence, s0.Sequence + 1, "RegisterTrade: Sequence +1");
        T.Eq(s.PartnerId, Partner, "RegisterTrade: the partner");
        T.Eq(s.InitiatorId, Me, "RegisterTrade: the initiator is you");
        T.Eq(s.LastEventType, 0x01FDu, "LastEventType 0x01FD");

        Event(0x0200, ItemA, 1, 0);
        Event(0x0200, ItemB, 1, 1);
        Event(0x0200, ItemA, 1, 2);   // again: once
        Event(0x0200, ItemP, 2, 0);
        s = State();
        T.Eq(s.SelfItemCount, 2, "AddToTrade: two of yours");
        T.Eq(s.PartnerItemCount, 1, "AddToTrade: one of theirs");
        T.Check(Items(1).SequenceEqual(new[] { ItemA, ItemB }), "GetTradeItems(1): yours, in order, once each");
        T.Check(Items(2).SequenceEqual(new[] { ItemP }), "GetTradeItems(2): theirs");
        var get = (delegate* unmanaged[Cdecl]<int, uint*, int, int>)Api->GetTradeItemsFn;
        uint one = 0;
        T.Eq(get(1, &one, 1), 2, "GetTradeItems with room for one: the total (2)");
        T.Eq(one, ItemA, "... and the first item copied");

        // The partner accepts; then you accept: the packed Trade object.
        Event(0x0202, Partner);
        s = State();
        T.Check((s.Flags & 4) != 0 && (s.Flags & 2) == 0, "AcceptTrade(partner): partner accepted, you not");
        T.Eq(s.PartnerAcceptCount, 1u, "PartnerAcceptCount 1");
        T.Eq(s.LastAcceptedBy, Partner, "LastAcceptedBy the partner");

        int m = F.Mark;
        T.Eq(AcceptFn(), 1, "TradeAccept: 1");
        byte[] p = One(m, 0x01FA, "TradeAccept");
        bool layout = p.Length == 28 + 4 + 16 + 4 + 8
            && U32(p, 0) == Partner && BinaryPrimitives.ReadDoubleLittleEndian(p.AsSpan(4)) == Stamp
            && U32(p, 12) == 2 && U32(p, 16) == 1 && U32(p, 20) == 1 && U32(p, 24) == 1
            && U32(p, 28) == 2 && U32(p, 32) == ItemA && U32(p, 36) == 0 && U32(p, 40) == ItemB && U32(p, 44) == 0
            && U32(p, 48) == 1 && U32(p, 52) == ItemP && U32(p, 56) == 0;
        T.Check(layout, $"0x01FA payload: partner, stamp, stage 2, initiator you, accepted, partner accepted, your 2 items, their 1 ({Convert.ToHexString(p)})");

        Event(0x0202, Me);
        s = State();
        T.Check((s.Flags & 6) == 6, "AcceptTrade(you): both accepted");
        T.Eq(s.PartnerAcceptCount, 1u, "your accept doesn't count as the partner's");

        // A change to the window clears both acceptances (the engine's flags).
        Event(0x0200, ItemP + 1, 2, 1);
        s = State();
        T.Check((s.Flags & 6) == 0 && s.PartnerItemCount == 2, "AddToTrade: both acceptances cleared, theirs 2");

        Event(0x0202, Partner);
        Event(0x0203, Partner);
        s = State();
        T.Check((s.Flags & 6) == 0 && s.LastDeclinedBy == Partner, "DeclineTrade(partner): acceptances cleared, LastDeclinedBy");
        T.Eq(s.PartnerAcceptCount, 2u, "PartnerAcceptCount 2");

        // Decline sends 0x01FB, and the next Accept packs the partner's flag cleared by their decline.
        m = F.Mark;
        T.Eq(DeclineFn(), 1, "TradeDecline in a trade: 1");
        T.Check(One(m, 0x01FB, "TradeDecline").Length == 0, "0x01FB, no payload");
        m = F.Mark;
        T.Eq(AcceptFn(), 1, "TradeAccept again: 1");
        p = One(m, 0x01FA, "TradeAccept again");
        T.Check(p.Length >= 28 && U32(p, 20) == 1 && U32(p, 24) == 0, "partner accepted 0 after their DeclineTrade");

        Event(0x0202, Me);
        Event(0x0208);
        s = State();
        T.Check((s.Flags & 6) == 0 && s.LastEventType == 0x0208, "ClearTradeAcceptance: acceptances cleared");

        Event(0x0207, ItemB, 0x0516);
        s = State();
        T.Eq(s.FailureCount, 1u, "TradeFailure: FailureCount 1");
        T.Check(s.LastFailureItemId == ItemB && s.LastFailureReason == 0x0516, "TradeFailure: item and WeenieError");
        T.Check(Items(1).SequenceEqual(new[] { ItemA }), "TradeFailure: the item leaves your side");

        Event(0x0201, ItemP, 2);
        T.Check(Items(2).SequenceEqual(new[] { ItemP + 1 }), "RemoveFromTrade(side 2): their item gone");
        Event(0x0201, ItemA, 1);
        T.Eq(Items(1).Length, 0, "RemoveFromTrade(side 1): your side empty");

        Event(0x0200, ItemA, 1, 0);
        Event(0x0205, Partner);
        s = State();
        T.Check(s.SelfItemCount == 0 && s.PartnerItemCount == 0 && s.LastResetBy == Partner && (s.Flags & 1) != 0,
            "ResetTrade: both sides empty, LastResetBy, still open");

        uint seq = s.Sequence;
        F.Receive(GameEvent(0x028A, U32s(0x0402)));
        s = State();
        T.Check(s.CompletedCount == 0 && s.Sequence == seq, "another WeenieError: nothing");
        F.Receive(GameEvent(0x028A, U32s(0x0529)));
        s = State();
        T.Eq(s.CompletedCount, 1u, "WeenieError 0x0529 TradeComplete: CompletedCount 1");
        T.Eq(s.Sequence, seq + 1, "TradeComplete: Sequence +1");
        T.Eq(s.LastEventType, 0x0205u, "TradeComplete leaves LastEventType");

        Event(0x01FF, 0x51);
        s = State();
        T.Check((s.Flags & 7) == 0 && s.PartnerId == 0 && s.InitiatorId == 0 && s.LastCloseReason == 0x51,
            "CloseTrade: closed, no partner or initiator, the reason");
        T.Check(s.Generation == State().Generation && s.FailureCount == 1 && s.CompletedCount == 1, "counters stay after the close");

        // Short payloads are ignored as the engine ignores them.
        seq = s.Sequence;
        F.Receive(GameEvent(0x01FD, U32s(Me)));
        F.Receive(GameEvent(0x0200, U32s(ItemA)));
        s = State();
        T.Check(s.Sequence == seq && (s.Flags & 1) == 0, "RegisterTrade / AddToTrade too short: ignored");
    }

    // ── a trade the partner opened (the server sends RegisterTrade(initiator, initiator)) ──

    private static void SecondParty()
    {
        TradeStateNative s0 = State();
        RegisterTrade(Partner, Partner, 99.0);
        TradeStateNative s = State();
        T.Check((s.Flags & 1) != 0 && s.PartnerId == Partner && s.InitiatorId == Partner, "RegisterTrade(partner, partner): open with the partner");
        T.Eq(s.Generation, s0.Generation + 1, "second trade: Generation +1");

        Event(0x01FE, Partner);   // OpenTrade on an open trade: nothing new
        T.Eq(State().Generation, s.Generation, "OpenTrade on an open trade: same generation");

        int m = F.Mark;
        T.Eq(AcceptFn(), 1, "TradeAccept: 1");
        byte[] p = One(m, 0x01FA, "TradeAccept (second party)");
        T.Check(p.Length == 36 && U32(p, 0) == Partner && BinaryPrimitives.ReadDoubleLittleEndian(p.AsSpan(4)) == 99.0
                && U32(p, 12) == 2 && U32(p, 16) == 0 && U32(p, 20) == 1 && U32(p, 24) == 0,
            $"0x01FA payload: partner, its stamp, stage 2, initiator not you, accepted, empty lists ({Convert.ToHexString(p)})");

        Event(0x01FF, 1);
        T.Eq(State().LastCloseReason, 1u, "CloseTrade normal: reason 1");

        // OpenTrade on a closed trade opens one (the engine's fallback).
        Event(0x01FE, Partner);
        s = State();
        T.Check((s.Flags & 1) != 0 && s.PartnerId == Partner, "OpenTrade on a closed trade: open, partner from it");
        Event(0x01FF, 1);
    }

    // ── out of the world ────────────────────────────────────────────────────

    private static void NotInWorld()
    {
        FieldInfo? fallback = typeof(HostContext).GetField("_fallback", BindingFlags.NonPublic | BindingFlags.Static);
        object? was = fallback?.GetValue(null);
        try
        {
            long now = 1000;
            var link = new FakeLink();
            var session = new ClientSession(link, new SessionOptions { Account = Fixture.Account, PickFirstCharacter = true }, () => now);
            session.Start("x");
            var ctx = new HostContext(session, Fixture.Account, geometry: null, spells: null);
            using var _ = ctx.Enter();
            T.Check(session.State != SessionState.InWorld, "a session that never logged in");
            int sent = link.Sent.Count;
            T.Eq(OpenFn(Partner), 0, "out of the world: TradeOpen 0");
            T.Eq(AddFn(ItemA, 0), 0, "out of the world: TradeAdd 0");
            T.Eq(AcceptFn(), 0, "out of the world: TradeAccept 0");
            T.Eq(DeclineFn(), 0, "out of the world: TradeDecline 0");
            T.Eq(ResetFn(), 0, "out of the world: TradeReset 0");
            T.Eq(CloseFn(), 0, "out of the world: TradeClose 0");
            T.Eq(link.Sent.Count, sent, "out of the world: nothing sent");
            TradeStateNative s = State();
            T.Check((s.Flags & 0x18) == 0x18 && (s.Flags & 1) == 0, "out of the world: the state still answers");
        }
        finally
        {
            // The new context made itself the fallback; give it back to the shared fixture.
            fallback?.SetValue(null, was);
        }
    }
}
