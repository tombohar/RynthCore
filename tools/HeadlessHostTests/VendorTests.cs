// ============================================================================
//  VendorTests - vendor trading without a client (Host/HostContext.Vendor.cs, API v67).
//  The captured session walks through Holtburg's shop but never opens it (no ApproachVendor
//  0x0062 in it), so the vendor list is a synthetic ApproachVendor for "Shopkeeper Renald
//  the Elder" (moved beside the player for the test, put back after). Checked: the reads
//  (GetVendorInfo / GetVendorItems) before and after it, OnVendorOpen / OnVendorClose, the
//  engine's refusals (no vendor, wrong vendor, not on the list, amounts, counts, funds, not
//  carried, worn, a type the vendor doesn't buy), the Buy 0x005F / Sell 0x0060 payloads,
//  the busy count, and the trade status after the server's answers: list + UseDone
//  (accepted), UseDone alone (refused), nothing (timed out), the queue, a close with
//  requests waiting, an alternate-currency vendor, switching vendors, walking away.
// ============================================================================

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using RynthCore.Headless.Host;
using RynthCore.Headless.Messages;
using RynthCore.Headless.World;
using RynthCore.PluginSdk;

namespace HeadlessHostTests;

internal static unsafe class VendorTests
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Register() => Suites.Add("vendor", Run, order: 72);

    private static Fixture F => Fixture.Shared;
    private static RynthCoreApiNative* Api => F.Api;
    private static uint Me => F.Session.World.Player.Id;

    // Items on the synthetic list.
    private const uint ManaStone = 0x80F00001, Arrow = 0x80F00002, UsedSword = 0x80F00003, Pack = 0x80F00004;
    private const uint OtherVendor = 0x80F0FFFF;

    private static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));

    private static void Run()
    {
        using var _ = F.Context.Enter();
        HostContext c = F.Context;
        WorldState w = F.Session.World;
        WorldObject? shop = w.Objects.Values.FirstOrDefault(o => o.Name == "Shopkeeper Renald the Elder");
        WorldObject? me = w.PlayerObject;
        T.Check(shop != null && me?.Position != null, "the replay knows Holtburg's shopkeeper and where the player is");
        if (shop == null || me?.Position == null) return;
        T.Check(Api->GetVendorInfoFn != IntPtr.Zero && Api->GetVendorItemsFn != IntPtr.Zero && Api->VendorBuyFn != IntPtr.Zero
                && Api->VendorSellFn != IntPtr.Zero && Api->GetVendorTradeStatusFn != IntPtr.Zero, "the five v67 slots are filled (the SDK's HasVendorTrade)");

        WorldPosition? shopWas = shop.Position;
        bool hadCoins = me.Ints.TryGetValue(20, out int coinsWas);
        try
        {
            shop.Position = me.Position;
            me.Ints[20] = 100_000;
            NoVendor();
            Reads(shop);
            BuyRefusals(shop);
            BuyAnswers(shop);
            Queue(shop);
            Sell(shop);
            AltCurrency(shop);
            BadProfile(shop);
            ItemForms(shop);
            SwitchAndWalkAway(shop);
        }
        finally
        {
            shop.Position = shopWas;
            if (hadCoins) me.Ints[20] = coinsWas; else me.Ints.Remove(20);
            if (c.OpenVendor != null) T.Check(false, "the vendor is closed at the end");
            if (c.BusyCount > 0) c.ForceResetBusy();
            c.Events.Drain();
        }
    }

    // ── API calls ───────────────────────────────────────────────────────────

    private static int Info(out VendorInfoNative info)
    {
        VendorInfoNative i;
        int r = ((delegate* unmanaged[Cdecl]<VendorInfoNative*, int>)Api->GetVendorInfoFn)(&i);
        info = i;
        return r;
    }

    private static int Items(VendorItemNative[] buffer, int maxCount)
    {
        fixed (VendorItemNative* p = buffer)
            return ((delegate* unmanaged[Cdecl]<VendorItemNative*, int, int>)Api->GetVendorItemsFn)(buffer.Length == 0 ? null : p, maxCount);
    }

    private static uint Buy(uint vendor, params (uint Id, int Amount)[] lines)
    {
        var e = lines.Select(l => new VendorTradeEntryNative(l.Id, l.Amount)).ToArray();
        fixed (VendorTradeEntryNative* p = e)
            return ((delegate* unmanaged[Cdecl]<uint, VendorTradeEntryNative*, int, uint>)Api->VendorBuyFn)(vendor, e.Length == 0 ? null : p, e.Length);
    }

    private static uint Sell(uint vendor, params uint[] ids)
    {
        fixed (uint* p = ids)
            return ((delegate* unmanaged[Cdecl]<uint, uint*, int, uint>)Api->VendorSellFn)(vendor, ids.Length == 0 ? null : p, ids.Length);
    }

    private static int Status(out VendorTradeStatusNative st)
    {
        VendorTradeStatusNative s;
        int r = ((delegate* unmanaged[Cdecl]<VendorTradeStatusNative*, int>)Api->GetVendorTradeStatusFn)(&s);
        st = s;
        return r;
    }

    private static string Str(byte* p) => Marshal.PtrToStringAnsi((IntPtr)p) ?? "";

    private static string StatusText()
    {
        Status(out VendorTradeStatusNative st);
        return $"#{st.RequestId} state {st.State} result {st.Result}: {Str(st.Message)}";
    }

    /// <summary>The last request: refused (state 4) with a message containing <paramref name="why"/>.</summary>
    private static void Refused(string why, string what)
    {
        Status(out VendorTradeStatusNative st);
        string msg = Str(st.Message);
        T.Check(st.State == 4 && msg.Contains(why, StringComparison.OrdinalIgnoreCase), $"{what}: refused with \"{why}\" (got {StatusText()})");
    }

    // ── server messages ─────────────────────────────────────────────────────

    private static byte[] GameEvent(uint type, byte[] body)
    {
        var b = new byte[16 + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(b, 0xF7B0);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), Me);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), 0x2000);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), type);
        body.CopyTo(b, 16);
        return b;
    }

    private static void UseDone(uint error = 0)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, error);
        F.Receive(GameEvent(0x01C7, b));
    }

    /// <summary>Little-endian writer for the synthetic ApproachVendor (alignment from the event body's start).</summary>
    private sealed class W
    {
        private readonly List<byte> _b = new();
        public byte[] Bytes => _b.ToArray();
        public W U8(byte v) { _b.Add(v); return this; }
        public W U16(ushort v) { _b.Add((byte)v); _b.Add((byte)(v >> 8)); return this; }
        public W U32(uint v) { for (int i = 0; i < 4; i++) _b.Add((byte)(v >> (8 * i))); return this; }
        public W I32(int v) => U32((uint)v);
        public W F32(float v) => U32(BitConverter.SingleToUInt32Bits(v));
        public W Align() { while ((_b.Count & 3) != 0) _b.Add(0); return this; }
        public W S16(string s)
        {
            byte[] t = Encoding.Latin1.GetBytes(s);
            U16((ushort)t.Length);
            _b.AddRange(t);
            for (int i = (4 - ((2 + t.Length) & 3)) & 3; i > 0; i--) _b.Add(0);
            return this;
        }
        /// <summary>AC packed u32: u16 below 0x8000, else two u16 with the high bit set on the first.</summary>
        public W Packed(uint v) => v < 0x8000 ? U16((ushort)v) : U16((ushort)((v >> 16) | 0x8000)).U16((ushort)v);
    }

    /// <summary>The synthetic list: unlimited mana stones (50), unlimited arrows (2 each, stacks of 250), three of a used
    /// sword (1000, second header, a big wcid), unlimited packs (a container slot).</summary>
    private static byte[] ApproachVendor(uint vendor, uint itemTypes, float buy = 0.6f, float sell = 1.25f,
        uint altWcid = 0, int altCount = 0, string altName = "", int swordsLeft = 3)
    {
        var w = new W().U32(vendor);
        w.U32(itemTypes).I32(0).I32(100_000).U32(1).F32(buy).F32(sell).U32(altWcid).I32(altCount).S16(altName);
        w.U32(4);
        // Mana stone: Value, Burden.
        w.U32(0xFFFFFFFF).U32(ManaStone);
        w.U32(0x8 | 0x200000).S16("Mana Stone").Packed(2434).Packed(0x1234).U32(0x80).U32(0).Align();
        w.I32(50).U16(10).Align();
        // Arrow: PluralName, Value, StackSize, MaxStackSize, Burden.
        w.U32(0xFFFFFFFF).U32(Arrow);
        w.U32(0x1 | 0x8 | 0x1000 | 0x2000 | 0x200000).S16("Arrow").Packed(300).Packed(0x1235).U32(0x100).U32(0).Align();
        w.S16("Arrows").I32(2).U16(1).U16(250).U16(1).Align();
        // Used sword: limited, wcid 40000, a second header with IconUnderlay; Value, Usable, Burden, MaterialType.
        w.U32(0xFF000000u | (uint)swordsLeft).U32(UsedSword);   // high byte 0xFF: a PublicWeenieDesc follows
        w.U32(0x8 | 0x10 | 0x200000 | 0x80000000).S16("Used Sword").Packed(40000).Packed(0x2345).U32(0x1).U32(0x04000000).Align().U32(0x1);
        w.I32(1000).U32(1).U16(200).Packed(0x3456).U32(7).Align();
        // Pack: ItemsCapacity, Value.
        w.U32(0xFFFFFFFF).U32(Pack);
        w.U32(0x2 | 0x8).S16("Pack").Packed(136).Packed(0x2400).U32(0x200).U32(0).Align();
        w.U8(24).I32(100).Align();
        return GameEvent(0x0062, w.Bytes);
    }

    private static void Open(WorldObject shop, uint itemTypes = 0xFFFFFFFF) => F.Receive(ApproachVendor(shop.Id, itemTypes));

    private static List<PluginEvent> Drain() => F.Context.Events.Drain();

    // ── cases ───────────────────────────────────────────────────────────────

    private static void NoVendor()
    {
        T.Eq(Info(out VendorInfoNative info), 0, "GetVendorInfo without a vendor");
        T.Check(info.VendorId == 0 && info.ItemCount == 0, "and the info is zeroed");
        T.Eq(Items(new VendorItemNative[4], 4), -1, "GetVendorItems without a vendor");
        T.Eq(Status(out _), 0, "GetVendorTradeStatus before any request");
        int m = F.Mark;
        T.Eq(Buy(0, (ManaStone, 1)), 0u, "VendorBuy without a vendor");
        Refused("no vendor open", "buy without a vendor");
        T.Eq(Status(out VendorTradeStatusNative st), 1, "a status once a request was made");
        T.Check(st.RequestId != 0 && st.IsBuy == 1 && st.EntryCount == 1, $"the refused request has an id, is a buy of one line ({StatusText()})");
        T.Eq(Sell(0, 0x12345678), 0u, "VendorSell without a vendor");
        Refused("no vendor open", "sell without a vendor");
        T.Check(F.ActionsSince(m).Count == 0, "nothing sent without a vendor");
    }

    private static void Reads(WorldObject shop)
    {
        Drain();
        Open(shop);
        var ev = Drain();
        T.Check(ev.OfType<PluginEvent.VendorOpen>().Count(e => e.Vendor == shop.Id) == 1, "ApproachVendor raises OnVendorOpen");
        T.Eq(Info(out VendorInfoNative info), 1, "GetVendorInfo with the shop open");
        T.Eq(info.VendorId, shop.Id, "vendor id");
        T.Eq(Str(info.Name), "Shopkeeper Renald the Elder", "vendor name (from the world)");
        T.Check(info.Generation != 0, "a generation");
        T.Eq(info.ItemTypes, 0xFFFFFFFFu, "item types");
        T.Check(info.MinValue == 0 && info.MaxValue == 100_000 && info.DealsMagic == 1, "value range and magic");
        T.Check(info.BuyRate == 0.6f && info.SellRate == 1.25f, $"rates (buy {info.BuyRate}, sell {info.SellRate})");
        T.Check(info.AltCurrencyWcid == 0 && info.AltCurrencyServerCount == -1 && info.AltCurrencyHave == -1 && Str(info.AltCurrencyName) == "",
            "a pyreal vendor: no alternate currency");
        T.Eq(info.PlayerCoins, 100_000, "the player's pyreals (CoinValue)");
        T.Eq(info.ItemCount, 4, "four items");
        T.Eq(info.Flags, 1u, "trading available, nothing in flight");
        T.Eq(info.ShopMode, 2, "shop mode 2 (the client's own value: no item was dropped on the vendor)");

        T.Eq(Items(Array.Empty<VendorItemNative>(), 0), 4, "GetVendorItems(null, 0) sizes the buffer");
        var two = new VendorItemNative[2];
        T.Eq(Items(two, 2), 4, "a short buffer still returns the total");
        T.Check(two[0].ObjectId == ManaStone && two[1].ObjectId == Arrow, "and holds the first two");
        var items = new VendorItemNative[8];
        T.Eq(Items(items, 8), 4, "all four");
        VendorItemNative a = items[0], b = items[1], s = items[2], p = items[3];
        T.Check(a.ObjectId == ManaStone && Str(a.Name) == "Mana Stone" && a.Wcid == 2434 && a.IconId == 0x06001234 && a.ItemType == 0x80,
            $"mana stone: id, name, wcid, icon, type ({Str(a.Name)} {a.Wcid} 0x{a.IconId:X8} 0x{a.ItemType:X})");
        T.Check(a.Amount == -1 && a.Value == 50 && a.UnitValue == 50 && a.Burden == 10 && a.Flags == 1, "mana stone: unlimited, value 50, burden 10");
        T.Eq(a.UnitPrice, 63, "mana stone costs ceil(50 x 1.25 - 0.1)");
        T.Check(b.ObjectId == Arrow && Str(b.Name) == "Arrow" && b.StackSize == 1 && b.MaxStackSize == 250 && b.Flags == 3 && b.UnitPrice == 3,
            $"arrow: stackable, unlimited, 3 each ({Str(b.Name)} {b.StackSize}/{b.MaxStackSize} flags {b.Flags} price {b.UnitPrice})");
        T.Check(s.ObjectId == UsedSword && Str(s.Name) == "Used Sword" && s.Wcid == 40000 && s.Amount == 3 && s.Value == 1000 && s.Burden == 200
                && s.Flags == 0 && s.UnitPrice == 1250,
            $"used sword: three left, the second header and a packed wcid read ({Str(s.Name)} wcid {s.Wcid} x{s.Amount} {s.Value} {s.Burden} price {s.UnitPrice})");
        T.Check(p.ObjectId == Pack && Str(p.Name) == "Pack" && p.Flags == 5 && p.Value == 100, $"pack: takes a container slot (flags {p.Flags})");
    }

    private static void BuyRefusals(WorldObject shop)
    {
        int m = F.Mark;
        T.Eq(Buy(0x7000_0001, (ManaStone, 1)), 0u, "another vendor's id");
        Refused("is not the open vendor", "wrong vendor");
        T.Eq(Buy(0, (0x80F0_0099, 1)), 0u, "an item not on the list");
        Refused("is not on this vendor's list", "not listed");
        T.Eq(Buy(0, (ManaStone, 0)), 0u, "amount 0");
        Refused("bad amount 0", "amount 0");
        T.Eq(Buy(0, (ManaStone, 0x800000)), 0u, "an amount past 24 bits");
        Refused("bad amount", "amount too big");
        T.Eq(Buy(0, (UsedSword, 4)), 0u, "four of three swords");
        Refused("vendor only has 3", "more than the vendor has");
        T.Eq(Buy(0, (ManaStone, 1), (ManaStone, 2)), 0u, "the same item twice");
        Refused("listed twice", "listed twice");
        T.Eq(Buy(0), 0u, "no lines");
        Refused("null entry list", "no lines");
        T.Eq(Buy(0, Enumerable.Range(0, 101).Select(i => (ManaStone + (uint)i, 1)).ToArray()), 0u, "101 lines");
        Refused("too many lines", "101 lines");
        Status(out VendorTradeStatusNative st);
        T.Eq(st.EntryCount, 101, "the status counts the lines");
        T.Check(F.ActionsSince(m).Count == 0, "nothing sent for the refusals");

        // Funds are checked when it goes out: the request is accepted (an id), then refused.
        F.Session.World.PlayerObject!.Ints[20] = 10;
        uint id = Buy(0, (ManaStone, 1));
        T.Check(id != 0, "a buy that passes the list checks gets an id");
        Refused("costs 63 pyreals, you have 10", "not enough pyreals");
        T.Eq(st.RequestId + 1, id, "request ids count up");
        F.Session.World.PlayerObject!.Ints[20] = 100_000;
        T.Check(F.ActionsSince(m).Count == 0, "nothing sent without the money");
    }

    private static void BuyAnswers(WorldObject shop)
    {
        HostContext c = F.Context;
        Drain();
        int busy = c.BusyCount;

        // Accepted: the list comes again, then UseDone.
        int m = F.Mark;
        uint id = Buy(0, (ManaStone, 2), (Arrow, 300));
        T.Check(id != 0, $"two mana stones and 300 arrows: an id ({StatusText()})");
        var sent = F.ActionsSince(m);
        T.Check(sent.Count == 1 && sent[0].Type == 0x005F, "one Buy 0x005F sent");
        byte[] pl = sent.Count > 0 ? sent[0].Payload : new byte[0];
        T.Check(pl.Length == 28 && U32(pl, 0) == shop.Id && U32(pl, 4) == 2 && U32(pl, 8) == 2 && U32(pl, 12) == ManaStone
                && U32(pl, 16) == 300 && U32(pl, 20) == Arrow && U32(pl, 24) == 0,
            $"payload: vendor, count, (amount, id) per line, currency 0 ({Convert.ToHexString(pl)})");
        Status(out VendorTradeStatusNative st);
        T.Check(st.RequestId == id && st.State == 2 && st.IsBuy == 1 && st.VendorId == shop.Id && st.EntryCount == 2,
            $"status: sent ({StatusText()})");
        T.Eq(st.Estimate, 2 * 63 + 625 + 125, "estimate: 2 x 63, a stack of 250 arrows (625) and one of 50 (125)");
        Info(out VendorInfoNative info);
        T.Eq(info.Flags, 3u, "in flight");
        T.Eq(c.BusyCount, busy + 1, "the busy count goes up");
        T.Check(Drain().OfType<PluginEvent.BusyIncremented>().Any(), "OnBusyCountIncremented");
        uint gen = info.Generation;
        Open(shop);
        Info(out info);
        T.Eq(info.Generation, gen + 1, "the re-sent list bumps the generation");
        Status(out st);
        T.Eq(st.State, 2, "still waiting for UseDone");
        UseDone();
        Status(out st);
        T.Check(st.RequestId == id && st.State == 3 && st.Result == 1, $"list + UseDone: accepted ({StatusText()})");
        T.Eq(c.BusyCount, busy, "UseDone takes the busy count back");
        Info(out info);
        T.Eq(info.Flags, 1u, "nothing in flight");

        // Refused: UseDone without a list, then 500 ms.
        id = Buy(shop.Id, (UsedSword, 1));
        Status(out st);
        T.Check(id != 0 && st.State == 2 && st.Estimate == 1250, $"a used sword: sent, 1250 ({StatusText()})");
        UseDone(0x2A);
        F.Now += 499;
        Status(out st);
        T.Eq(st.State, 2, "UseDone alone: still waiting for a late list");
        F.Now += 2;
        Status(out st);
        T.Check(st.RequestId == id && st.State == 3 && st.Result == 2, $"no list within 500 ms: answered without a refresh ({StatusText()})");

        // No answer: 10 s.
        id = Buy(0, (ManaStone, 1));
        F.Now += 9_999;
        Status(out st);
        T.Eq(st.State, 2, "9.999 s: still waiting");
        F.Now += 1;
        Status(out st);
        T.Check(st.RequestId == id && st.State == 3 && st.Result == 3, $"10 s: no answer ({StatusText()})");
        UseDone();   // the late UseDone pays the busy count back; nothing is in flight
        Status(out st);
        T.Check(st.RequestId == id && st.Result == 3, "a late UseDone changes nothing");
        T.Eq(c.BusyCount, busy, "busy count back");
    }

    private static void Queue(WorldObject shop)
    {
        HostContext c = F.Context;
        int m = F.Mark;
        uint first = Buy(0, (ManaStone, 1));
        var queued = new List<uint>();
        for (int i = 0; i < 4; i++) queued.Add(Buy(0, (Arrow, 10 + i)));
        Status(out VendorTradeStatusNative st);
        T.Check(first != 0 && queued.All(q => q != 0) && st.RequestId == queued[^1] && st.State == 1, $"one sent, four queued ({StatusText()})");
        T.Eq(F.ActionsSince(m).Count, 1, "only the first goes out");
        T.Eq(Buy(0, (Arrow, 99)), 0u, "a fifth waiting request");
        Refused("4 requests already waiting", "queue full");
        Open(shop);
        UseDone();
        var sent = F.ActionsSince(m);
        T.Check(sent.Count == 2 && sent[1].Type == 0x005F && U32(sent[1].Payload, 8) == 10 && U32(sent[1].Payload, 12) == Arrow,
            "when the first is accepted the next goes out");
        Status(out st);
        T.Check(st.RequestId == queued[0] && st.State == 2, $"status: the next one, sent ({StatusText()})");

        // Walking away closes the vendor: what wasn't sent is refused, the one sent stays in flight.
        Drain();
        WorldPosition here = shop.Position!.Value;
        shop.Position = here with { X = here.X + 30 };
        T.Eq(Info(out _), 0, "walked 30 m off: no vendor");
        T.Check(Drain().OfType<PluginEvent.VendorClose>().Count(e => e.Vendor == shop.Id) == 1, "OnVendorClose");
        Refused("vendor closed before it was sent", "the waiting requests");
        T.Check(c.VendorTradeInFlight, "the one sent is still in flight");
        UseDone();
        F.Now += 500;
        Status(out st);
        T.Check(st.RequestId == queued[0] && st.State == 3 && st.Result == 2, $"it ends when the server answers ({StatusText()})");
        T.Check(!c.VendorTradeInFlight, "nothing in flight");
        T.Eq(F.ActionsSince(m).Count, 2, "nothing more sent");
        shop.Position = here;
    }

    private static void Sell(WorldObject shop)
    {
        WorldState w = F.Session.World;
        var loose = w.Inventory().Where(o => o.WielderId == 0 && !o.IsContainer && o.Value > 0 && o.ItemType != 0).ToList();
        WorldObject? item = loose.FirstOrDefault();
        WorldObject? other = item == null ? null : loose.FirstOrDefault(o => (o.ItemType & item.ItemType) == 0);
        WorldObject? worn = w.Inventory().FirstOrDefault(o => o.WielderId == Me);
        T.Check(item != null && other != null && worn != null, "the replay has two carried items of different types with value, and a worn one");
        if (item == null || other == null || worn == null) return;
        Open(shop, ~other.ItemType);
        Drain();

        int m = F.Mark;
        T.Eq(Sell(0, ManaStone), 0u, "the vendor's own item");
        Refused("belongs to the vendor", "vendor's item");
        T.Eq(Sell(0, shop.Id), 0u, "the vendor itself");
        Refused("belongs to the vendor", "the vendor");
        T.Eq(Sell(0, item.Id, item.Id), 0u, "the same item twice");
        Refused("listed twice", "listed twice");
        T.Eq(Sell(0, 0u), 0u, "id 0");
        Refused("item id 0", "id 0");
        T.Eq(Sell(0), 0u, "no items");
        Refused("null item list", "no items");
        T.Eq(Sell(0x7000_0001, item.Id), 0u, "another vendor's id");
        Refused("is not the open vendor", "wrong vendor");
        // Checked when it goes out: an id, then refused.
        T.Check(Sell(0, 0x80FF_FFFE) != 0, "an unknown item gets an id");
        Refused("not found", "unknown item");
        T.Check(Sell(0, worn.Id) != 0, "a worn item gets an id");
        Refused("is equipped", "worn item");
        T.Check(Sell(0, other.Id) != 0, "an item of a type the vendor doesn't buy gets an id");
        Refused("this vendor does not buy", "type not bought");
        T.Check(F.ActionsSince(m).Count == 0, "nothing sent for the refusals");

        uint id = Sell(0, item.Id);
        var sent = F.ActionsSince(m);
        T.Check(id != 0 && sent.Count == 1 && sent[0].Type == 0x0060, $"one Sell 0x0060 sent ({StatusText()})");
        byte[] pl = sent.Count > 0 ? sent[0].Payload : new byte[0];
        T.Check(pl.Length == 16 && U32(pl, 0) == shop.Id && U32(pl, 4) == 1 && U32(pl, 8) == item.StackSize && U32(pl, 12) == item.Id,
            $"payload: vendor, count, (stack size, id) ({Convert.ToHexString(pl)})");
        Status(out VendorTradeStatusNative st);
        long payout = Math.Max(1L, (long)Math.Floor(0.6f * item.Value + 0.1));
        T.Check(st.RequestId == id && st.State == 2 && st.IsBuy == 0 && st.EntryCount == 1 && st.Estimate == payout,
            $"status: sent, payout {payout} ({StatusText()})");
        Open(shop, ~other.ItemType);
        UseDone();
        Status(out st);
        T.Check(st.RequestId == id && st.State == 3 && st.Result == 1, $"accepted ({StatusText()})");
    }

    private static void AltCurrency(WorldObject shop)
    {
        WorldState w = F.Session.World;
        WorldObject? coin = w.Inventory().FirstOrDefault(o => o.WielderId == 0 && o.WeenieClassId != 0 && !o.IsContainer);
        T.Check(coin != null, "a carried item to stand in for the vendor's currency");
        if (coin == null) return;
        long carried = w.Inventory().Where(o => o.WielderId == 0 && o.WeenieClassId == coin.WeenieClassId).Sum(o => (long)Math.Max(1u, o.StackSize));
        F.Receive(ApproachVendor(shop.Id, 0xFFFFFFFF, altWcid: coin.WeenieClassId, altCount: 1000, altName: "Trade Notes"));
        Info(out VendorInfoNative info);
        T.Check(info.AltCurrencyWcid == coin.WeenieClassId && info.AltCurrencyServerCount == 1000 && Str(info.AltCurrencyName) == "Trade Notes",
            "an alternate-currency vendor: its currency, the count it sent, the name");
        T.Eq((long)info.AltCurrencyHave, carried, "and how many the player carries");

        int m = F.Mark;
        uint id = Buy(0, (ManaStone, 1));
        var sent = F.ActionsSince(m);
        T.Check(id != 0 && sent.Count == 1 && sent[0].Payload.Length == 20 && U32(sent[0].Payload, 16) == coin.WeenieClassId,
            $"the buy names the vendor's currency last ({StatusText()})");
        Open(shop);
        UseDone();
        Status(out VendorTradeStatusNative st);
        T.Check(st.RequestId == id && st.State == 3 && st.Result == 1, $"accepted ({StatusText()})");
    }

    /// <summary>ItemProfile::UnPack's forms: high byte 0xFF a PublicWeenieDesc follows, 0 nothing, 1 a form we can't read (the list stops).
    /// And the currency name's PString with a u32 length (0xFFFF).</summary>
    private static void ItemForms(WorldObject shop)
    {
        var w = new W().U32(shop.Id);
        w.U32(0xFFFFFFFF).I32(0).I32(100_000).U32(0).F32(0.6f).F32(1.25f).U32(273).I32(5);
        w.U16(0xFFFF).U32(5).U8((byte)'C').U8((byte)'o').U8((byte)'i').U8((byte)'n').U8((byte)'s').Align();
        w.U32(4);
        w.U32(0x00000005).U32(0x80F00011);                       // five, no description
        w.U32(0xFF000002).U32(ManaStone);                        // two, with one
        w.U32(0x8).S16("Mana Stone").Packed(2434).Packed(0x1234).U32(0x80).U32(0).Align().I32(50).Align();
        w.U32(0x01000001).U32(0x80F00012).U32(0xDEADBEEF);       // an older form: the list stops here
        w.U32(0xFFFFFFFF).U32(Arrow);
        F.Receive(GameEvent(0x0062, w.Bytes));
        Info(out VendorInfoNative info);
        T.Check(info.VendorId == shop.Id && Str(info.AltCurrencyName) == "Coins" && info.AltCurrencyServerCount == 5,
            $"a currency name with a u32 length ({Str(info.AltCurrencyName)}, {info.AltCurrencyServerCount})");
        var items = new VendorItemNative[8];
        T.Eq(Items(items, 8), 2, "the list stops at the form it can't read");
        VendorItemNative bare = items[0], described = items[1];
        T.Check(bare.ObjectId == 0x80F00011 && bare.Amount == 5 && bare.Wcid == 0 && Str(bare.Name) == "",
            "high byte 0: amount and id, no description");
        T.Check(described.ObjectId == ManaStone && described.Amount == 2 && Str(described.Name) == "Mana Stone" && described.Value == 50,
            "high byte 0xFF: a limited listing with its description");
    }

    private static void BadProfile(WorldObject shop)
    {
        F.Receive(ApproachVendor(shop.Id, 0xFFFFFFFF, buy: float.NaN));
        T.Eq(Info(out VendorInfoNative info), 1, "a vendor whose rates make no sense is still open");
        T.Eq(info.Flags, 0u, "but trading with it is off");
        int m = F.Mark;
        T.Eq(Buy(0, (ManaStone, 1)), 0u, "a buy from it");
        Refused("vendor profile unreadable", "bad profile");
        T.Check(F.ActionsSince(m).Count == 0, "nothing sent");
        F.Receive(ApproachVendor(shop.Id, 0xFFFFFFFF, buy: 0f, sell: 0f));
        Info(out info);
        T.Eq(info.Flags, 1u, "a free vendor (rates 0) trades");
        var items = new VendorItemNative[4];
        Items(items, 4);
        T.Eq(items[0].UnitPrice, 0, "and charges nothing");
    }

    private static void SwitchAndWalkAway(WorldObject shop)
    {
        Open(shop);
        Drain();
        F.Receive(ApproachVendor(OtherVendor, 0xFFFFFFFF));
        var ev = Drain();
        int close = ev.FindIndex(e => e is PluginEvent.VendorClose vc && vc.Vendor == shop.Id);
        int open = ev.FindIndex(e => e is PluginEvent.VendorOpen vo && vo.Vendor == OtherVendor);
        // Delivered opens first, then closes, as the engine's tick dispatches them (PluginManager: DispatchQueuedVendorOpen, then ...Close).
        T.Check(close >= 0 && open >= 0, "another vendor's list: OnVendorClose for the shop and OnVendorOpen for the new one");
        Info(out VendorInfoNative info);
        T.Check(info.VendorId == OtherVendor && Str(info.Name) == "", "the new vendor is the open one (not in the world: no name)");
        T.Eq(Buy(shop.Id, (ManaStone, 1)), 0u, "a buy naming the old vendor");
        Refused("is not the open vendor", "old vendor");

        Open(shop);
        Drain();
        WorldPosition here = shop.Position!.Value;
        shop.Position = here with { X = here.X + 9 };
        T.Eq(Info(out _), 1, "9 m away: still open");
        shop.Position = here with { X = here.X + 11 };
        T.Eq(Info(out _), 0, "11 m away: closed");
        T.Eq(Items(new VendorItemNative[1], 1), -1, "no items once closed");
        T.Check(Drain().OfType<PluginEvent.VendorClose>().Count(e => e.Vendor == shop.Id) == 1, "OnVendorClose once");
        T.Eq(Info(out _), 0, "and it stays closed");
        T.Check(Drain().Count == 0, "no second close");
        shop.Position = here;
        T.Eq(Info(out _), 0, "coming back doesn't reopen it (the server sends the list on a use)");
    }
}
