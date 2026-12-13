// ============================================================================
//  RynthCore.Headless - Host/HostContext.Vendor.cs
//  The VENDOR area (plugin API v67): the open vendor, buying from it, selling to it.
//  HostApi.Vendor.cs is the thin unmanaged layer over this. Semantics, refusals and
//  return values are the engine's (Compatibility/VendorTrade.cs); what the engine reads
//  from acclient's memory and sends through the client's own functions is read from the
//  server's messages and sent as game actions here.
//
//  OPEN   GameEvent ApproachVendor (0x0062) is the vendor list (the engine snapshots the
//         same data in gmVendorUI::OpenVendor). Every one bumps Generation and raises
//         OnVendorOpen (a re-send after a trade too, as in the engine); one for another
//         vendor first raises OnVendorClose for the old one.
//  CLOSE  The server sends no close for a vendor; the retail client closes its window
//         itself. Here: a teleport, the vendor leaving the world, the player leaving the
//         world, or the player more than VendorWalkAwayMeters from the vendor (checked on
//         every game event and every vendor call). Requests not sent yet are refused
//         ("vendor closed before it was sent"); one already sent stays in flight (the
//         server still answers it), as in the engine.
//  TRADE  VendorBuy / VendorSell check the request against the open vendor (bad ids,
//         amounts, counts: refused, 0 returned) and queue it (request id returned). The
//         queue is worked at once when nothing is in flight: the engine's main-thread
//         checks (funds, pack slots, burden; for a sale: carried, not worn, a type the
//         vendor buys, has value, empty if a pack, the payout's coin slots) run, then
//         the action goes out (0x005F / 0x0060) and the busy count goes up (retail's
//         SendShopEvent increments it; the server's UseDone takes it back off). One
//         transaction is in flight at a time, at most VendorMaxPending wait. It ends when
//         the UseDone comes with the vendor list re-sent (1 accepted), UseDone without a
//         list for VendorLateListMs (2 refused, the reason is in chat), or nothing for
//         VendorInFlightTimeoutMs (3 no answer; 1 if the list did come). Times are checked
//         when a game event arrives and on every vendor call (there is no vendor tick).
//
//  WIRE   From the AC client decompile (GhidraTools; addresses in the retail acclient.exe):
//    ApproachVendor body (ClientUISystem::Handle_VendorInfo 0x00566AB0): u32 vendor;
//         VendorProfile (VendorProfile::UnPack 0x005D2D20): u32 item types, i32 min value,
//         i32 max value, u32 deals magic, f32 buy rate, f32 sell rate, u32 currency wcid
//         (0 pyreals), i32 currency amount, then the currency name as a PString
//         (AC1Legacy::PStringBase<char>::UnPack 0x004FD460: u16 length, 0xFFFF = a u32
//         length follows, the characters, zero padding to 4); PackableList<ItemProfile>
//         (0x004C1D10): u32 count, then per item (ItemProfile::UnPack 0x005D2910) a u32
//         whose low 24 bits are the amount (sign-extended from bit 23: -1 = unlimited) and
//         whose high byte says what follows the u32 object id: 0xFF a PublicWeenieDesc (the
//         CreateObject weenie header), 0x01 an older description this host can't read (the
//         list stops there), anything else nothing. Nothing follows the list: the ShopMode
//         the client hands gmVendorUI::OpenVendor is its own, 3 when this is the vendor an
//         item was dropped on (ClientUISystem::AttemptSellToVendor 0x00564DB0), else 2;
//         nothing is dropped on a vendor here, so it is always 2.
//    Buy 0x005F (CM_Vendor::Event_Buy 0x006AB050, not in the decompile; read from the
//         retail bytes, same shape as the decompiled CM_Combat events): u32 vendor, the list
//         (PackableList::Pack 0x0055F420: u32 count, then each ItemProfile::Pack 0x005D2890:
//         u32 amount in the low 24 bits with the high byte 0 for "no PublicWeenieDesc", u32
//         object id), then u32 the alternate currency (VendorProfile's currency wcid, 0 for
//         pyreals, as gmVendorUI::SendShopEvent 0x004C0EA0 passes it).
//    Sell 0x0060 (CM_Vendor::Event_Sell 0x006AAF60, likewise): u32 vendor, then the list
//         (u32 count, per item u32 stack size + u32 object id). Nothing after it.
//
//  Prices are the engine's (VendorRatePolicy, mirrored here: the engine file isn't linked
//  into this project): the player pays max(1, ceil(value * SellRate - 0.1)) per created
//  stack (promissory notes at 1.15), the vendor pays max(1, floor(value * BuyRate + 0.1))
//  per item (notes at 1.0); a rate of exactly 0 (a free vendor) prices at 0.
//
//  Every clock here is the session's (Session.NowMs).
// ============================================================================

using RynthCore.Headless.Messages;
using RynthCore.Headless.Net;
using RynthCore.Headless.Session;
using RynthCore.Headless.World;
using RynthCore.PluginSdk.Net;

namespace RynthCore.Headless.Host;

/// <summary>One item on the vendor's list: its ItemProfile and PublicWeenieDesc.</summary>
public sealed class VendorListItem
{
    public uint ObjectId, Wcid, ItemType, IconId, Bitfield;
    /// <summary>How many the vendor has; negative = unlimited.</summary>
    public int Amount;
    public int StackSize, MaxStackSize, Value, Burden, ItemsCapacity, ContainersCapacity;
    public string Name = "";

    public bool Unlimited => Amount < 0;
    public bool Stackable => MaxStackSize > 0;
    /// <summary>Packs and foci take a container slot (BF_REQUIRES_PACKSLOT 0x800000).</summary>
    public bool NeedsContainerSlot => (Bitfield & 0x800000u) != 0 || ItemsCapacity > 0 || ContainersCapacity > 0;
    public int UnitValue => StackSize > 1 ? Value / StackSize : Value;
    public int UnitBurden => StackSize > 1 ? Burden / StackSize : Burden;
}

/// <summary>The open vendor, as its last ApproachVendor described it. Immutable once published.</summary>
public sealed class VendorList
{
    public uint VendorId, Generation, ItemTypes, AltCurrencyWcid;
    public int ShopMode, MinValue, MaxValue, DealsMagic;
    public float BuyRate, SellRate;
    public int AltCurrencyServerCount = -1;
    public string AltCurrencyName = "", Name = "";
    /// <summary>The profile was read and its rates are sane (the engine's ProfileRead).</summary>
    public bool ProfileRead;
    public bool ItemsComplete;
    public VendorListItem[] Items = Array.Empty<VendorListItem>();

    public VendorListItem? Find(uint id)
    {
        foreach (VendorListItem it in Items)
            if (it.ObjectId == id) return it;
        return null;
    }
}

/// <summary>The most recent vendor request's state (GetVendorTradeStatus).</summary>
public readonly record struct VendorRequestStatus(uint RequestId, int State, int Result, bool IsBuy, uint VendorId, int EntryCount, long Estimate, string Message);

/// <summary>The vendor messages' bytes (see the WIRE notes at the top of HostContext.Vendor.cs).</summary>
public static class VendorWire
{
    public const uint ApproachVendor = 0x0062, Buy = 0x005F, Sell = 0x0060;

    /// <summary>Reads an ApproachVendor body (after the event type). False only without a vendor id; a list
    /// that stops early keeps what was read (ItemsComplete false), a bad profile leaves ProfileRead false.</summary>
    public static bool TryParseApproachVendor(ReadOnlySpan<byte> body, out VendorList list)
    {
        list = new VendorList();
        var r = new NetReader(body);
        if (!r.U32(out list.VendorId) || list.VendorId == 0) return false;

        if (!r.U32(out list.ItemTypes) || !r.I32(out list.MinValue) || !r.I32(out list.MaxValue) || !r.I32(out list.DealsMagic)
            || !r.F32(out list.BuyRate) || !r.F32(out list.SellRate) || !r.U32(out list.AltCurrencyWcid)
            || !r.I32(out int tradeNum) || !ReadPString(ref r, out list.AltCurrencyName))
        {
            list.BuyRate = list.SellRate = 0;
            return true;
        }
        list.AltCurrencyServerCount = list.AltCurrencyWcid != 0 ? tradeNum : -1;
        list.ProfileRead = VendorPrices.LooksSane(list.BuyRate) && VendorPrices.LooksSane(list.SellRate);

        if (!r.ListCount(out int n, 8)) return true;
        var items = new List<VendorListItem>(Math.Min(n, 1024));
        bool complete = true;
        for (int i = 0; i < n; i++)
        {
            if (i >= 1024 || !r.U32(out uint packed) || !r.U32(out uint iid))
            {
                complete = false;
                break;
            }
            // ItemProfile::UnPack: the high byte says what follows; 0xFF a PublicWeenieDesc, 1 an
            // older form we can't read (stop: we don't know its length), anything else nothing.
            uint form = packed >> 24;
            VendorListItem it;
            if (form == 0xFF)
            {
                if (!ReadPwd(ref r, out it)) { complete = false; break; }
            }
            else if (form == 0x01) { complete = false; break; }
            else it = new VendorListItem();
            it.Amount = (int)(packed << 8) >> 8;   // 24-bit amount, sign-extended from bit 23
            it.ObjectId = iid;
            if (iid != 0) items.Add(it);
        }
        list.Items = items.ToArray();
        list.ItemsComplete = complete;
        list.ShopMode = ShopModeOpen;
        return true;
    }

    /// <summary>The ShopMode the client passes gmVendorUI::OpenVendor when no item was dropped on the vendor (3 when one was).</summary>
    public const int ShopModeOpen = 2;

    /// <summary>AC1Legacy::PStringBase&lt;char&gt;::UnPack: u16 length (0xFFFF: a u32 length follows), the characters, zero padding to 4.</summary>
    private static bool ReadPString(ref NetReader r, out string s)
    {
        s = "";
        if (!r.U16(out ushort len16)) return false;
        uint len = len16;
        if (len16 == 0xFFFF && !r.U32(out len)) return false;
        if (len > (uint)r.Remaining) return false;
        var bytes = new byte[len];
        for (int i = 0; i < bytes.Length; i++)
            if (!r.U8(out bytes[i])) return false;
        int nul = Array.IndexOf(bytes, (byte)0);
        s = System.Text.Encoding.Latin1.GetString(bytes, 0, nul >= 0 ? nul : bytes.Length);
        return ObjectCreate.Align(ref r);
    }

    // WeenieHeaderFlags / WeenieHeaderFlag2, as Messages/ObjectCreate.cs reads them.
    private const uint WPluralName = 0x1, WItemsCapacity = 0x2, WContainersCapacity = 0x4, WValue = 0x8, WUsable = 0x10,
        WUseRadius = 0x20, WMonarch = 0x40, WUiEffects = 0x80, WAmmoType = 0x100, WCombatUse = 0x200, WStructure = 0x400,
        WMaxStructure = 0x800, WStackSize = 0x1000, WMaxStackSize = 0x2000, WContainer = 0x4000, WWielder = 0x8000,
        WValidLocations = 0x10000, WCurrentlyWielded = 0x20000, WPriority = 0x40000, WTargetType = 0x80000,
        WRadarColor = 0x100000, WBurden = 0x200000, WSpell = 0x400000, WRadarBehavior = 0x800000,
        WWorkmanship = 0x1000000, WHouseOwner = 0x2000000, WHouseRestrictions = 0x4000000, WScript = 0x8000000,
        WHookType = 0x10000000, WHookItemTypes = 0x20000000, WIconOverlay = 0x40000000, WMaterialType = 0x80000000;
    private const uint W2IconUnderlay = 0x1, W2Cooldown = 0x2, W2CooldownDuration = 0x4, W2PetOwner = 0x8;
    private const uint IncludesSecondHeader = 0x04000000;

    /// <summary>A PublicWeenieDesc (the CreateObject weenie header, ObjectCreate.ReadWeenieHeader's order), keeping what a listing needs.</summary>
    private static bool ReadPwd(ref NetReader r, out VendorListItem it)
    {
        it = new VendorListItem();
        if (!r.U32(out uint f) || !r.String16L(out it.Name)) return false;
        if (!ObjectCreate.PackedU32(ref r, out it.Wcid) || !ObjectCreate.PackedU32(ref r, out it.IconId)) return false;
        if (it.IconId != 0) it.IconId |= 0x06000000;
        if (!r.U32(out it.ItemType) || !r.U32(out it.Bitfield) || !ObjectCreate.Align(ref r)) return false;
        uint f2 = 0;
        if ((it.Bitfield & IncludesSecondHeader) != 0 && !r.U32(out f2)) return false;

        byte u8; ushort u16;
        if ((f & WPluralName) != 0 && !r.String16L(out _)) return false;
        if ((f & WItemsCapacity) != 0) { if (!r.U8(out u8)) return false; it.ItemsCapacity = u8; }
        if ((f & WContainersCapacity) != 0) { if (!r.U8(out u8)) return false; it.ContainersCapacity = u8; }
        if ((f & WAmmoType) != 0 && !r.Skip(2)) return false;
        if ((f & WValue) != 0 && !r.I32(out it.Value)) return false;
        if ((f & WUsable) != 0 && !r.Skip(4)) return false;
        if ((f & WUseRadius) != 0 && !r.Skip(4)) return false;
        if ((f & WTargetType) != 0 && !r.Skip(4)) return false;
        if ((f & WUiEffects) != 0 && !r.Skip(4)) return false;
        if ((f & WCombatUse) != 0 && !r.Skip(1)) return false;
        if ((f & WStructure) != 0 && !r.Skip(2)) return false;
        if ((f & WMaxStructure) != 0 && !r.Skip(2)) return false;
        if ((f & WStackSize) != 0) { if (!r.U16(out u16)) return false; it.StackSize = u16; }
        if ((f & WMaxStackSize) != 0) { if (!r.U16(out u16)) return false; it.MaxStackSize = u16; }
        if ((f & WContainer) != 0 && !r.Skip(4)) return false;
        if ((f & WWielder) != 0 && !r.Skip(4)) return false;
        if ((f & WValidLocations) != 0 && !r.Skip(4)) return false;
        if ((f & WCurrentlyWielded) != 0 && !r.Skip(4)) return false;
        if ((f & WPriority) != 0 && !r.Skip(4)) return false;
        if ((f & WRadarColor) != 0 && !r.Skip(1)) return false;
        if ((f & WRadarBehavior) != 0 && !r.Skip(1)) return false;
        if ((f & WScript) != 0 && !r.Skip(2)) return false;
        if ((f & WWorkmanship) != 0 && !r.Skip(4)) return false;
        if ((f & WBurden) != 0) { if (!r.U16(out u16)) return false; it.Burden = u16; }
        if ((f & WSpell) != 0 && !r.Skip(2)) return false;
        if ((f & WHouseOwner) != 0 && !r.Skip(4)) return false;
        if ((f & WHouseRestrictions) != 0 && (!r.Skip(12) || !r.TableCount(out int hn, 8) || !r.Skip(hn * 8))) return false;
        if ((f & WHookItemTypes) != 0 && !r.Skip(4)) return false;
        if ((f & WMonarch) != 0 && !r.Skip(4)) return false;
        if ((f & WHookType) != 0 && !r.Skip(2)) return false;
        if ((f & WIconOverlay) != 0 && !ObjectCreate.PackedU32(ref r, out _)) return false;
        if ((f2 & W2IconUnderlay) != 0 && !ObjectCreate.PackedU32(ref r, out _)) return false;
        if ((f & WMaterialType) != 0 && !r.Skip(4)) return false;
        if ((f2 & W2Cooldown) != 0 && !r.Skip(4)) return false;
        if ((f2 & W2CooldownDuration) != 0 && !r.Skip(8)) return false;
        if ((f2 & W2PetOwner) != 0 && !r.Skip(4)) return false;
        return ObjectCreate.Align(ref r);
    }

    /// <summary>Buy 0x005F: vendor, count, (amount, object id) per line, alternate currency.</summary>
    public static byte[] BuyPayload(uint vendor, IReadOnlyList<uint> ids, IReadOnlyList<int> amounts, uint altCurrency)
    {
        var w = new WireWriter(12 + 8 * ids.Count).U32(vendor).U32((uint)ids.Count);
        for (int i = 0; i < ids.Count; i++) w.U32((uint)amounts[i] & 0xFFFFFF).U32(ids[i]);
        return w.U32(altCurrency).ToArray();
    }

    /// <summary>Sell 0x0060: vendor, count, (stack size, object id) per item.</summary>
    public static byte[] SellPayload(uint vendor, IReadOnlyList<uint> ids, IReadOnlyList<int> amounts)
    {
        var w = new WireWriter(8 + 8 * ids.Count).U32(vendor).U32((uint)ids.Count);
        for (int i = 0; i < ids.Count; i++) w.U32((uint)amounts[i] & 0xFFFFFF).U32(ids[i]);
        return w.ToArray();
    }
}

/// <summary>The engine's VendorRatePolicy prices (Compatibility/VendorRatePolicy.cs), which this project doesn't link.</summary>
public static class VendorPrices
{
    public const float MaxRate = 1000f;
    public const uint ItemTypePromissoryNote = 0x00040000;

    public static bool LooksSane(float rate) => float.IsFinite(rate) && rate >= 0f && rate < MaxRate;

    public static long PlayerPaysForStack(float sellRate, uint itemType, long stackValue)
    {
        if (sellRate == 0f) return 0;
        float rate = itemType == ItemTypePromissoryNote ? 1.15f : sellRate;
        float product = rate * stackValue;
        return Math.Max(1L, (long)Math.Ceiling(product - 0.1));
    }

    public static long VendorPaysForStack(float buyRate, uint itemType, long value)
    {
        if (buyRate == 0f) return 0;
        float rate = itemType == ItemTypePromissoryNote ? 1.0f : buyRate;
        float product = rate * value;
        return Math.Max(1L, (long)Math.Floor(product + 0.1));
    }

    /// <summary>What one unit costs the player (VendorTrade.UnitPrice).</summary>
    public static int UnitPrice(VendorListItem item, float sellRate)
        => (int)Math.Min(int.MaxValue, PlayerPaysForStack(sellRate, item.ItemType, Math.Max(0, item.UnitValue)));

    /// <summary>Cost / slots / burden of buying <paramref name="amount"/> (VendorTrade.EstimateBuy).</summary>
    public static void EstimateBuy(VendorListItem item, int amount, float sellRate, out long cost, out long slots, out bool containerSlot, out long burden)
    {
        long unitValue = Math.Max(0, item.UnitValue);
        long unitBurden = Math.Max(0, item.UnitBurden);
        containerSlot = item.NeedsContainerSlot;
        if (item.Stackable)
        {
            long max = item.MaxStackSize;
            long full = amount / max, rem = amount % max;
            cost = full * PlayerPaysForStack(sellRate, item.ItemType, unitValue * max)
                   + (rem > 0 ? PlayerPaysForStack(sellRate, item.ItemType, unitValue * rem) : 0);
            slots = full + (rem > 0 ? 1 : 0);
        }
        else
        {
            cost = amount * PlayerPaysForStack(sellRate, item.ItemType, unitValue);
            slots = amount;
        }
        burden = amount * unitBurden;
        if (!item.Unlimited)
        {
            cost = Math.Max(cost, PlayerPaysForStack(sellRate, item.ItemType, Math.Max(0, item.Value)));
            slots = Math.Max(slots, 1);
            burden = Math.Max(burden, Math.Max(0, item.Burden));
        }
    }
}

public sealed partial class HostContext
{
    public const int VendorMaxLines = 100;            // the engine's MaxTradeEntries
    public const int VendorMaxAmount = 0x7FFFFF;      // ItemProfile packs 24 bits; stay positive
    public const int VendorMaxPending = 4;
    public const long VendorInFlightTimeoutMs = 10_000;
    public const long VendorLateListMs = 500;
    /// <summary>Further than this from the vendor and its window is taken as closed (the retail client closes it when you walk off).</summary>
    public const float VendorWalkAwayMeters = 10f;
    public const uint VendorPyrealWcid = 273;
    private const int VendorPyrealMaxStack = 25000;

    private sealed class VendorTxn
    {
        public uint Seq, VendorId;
        public bool IsBuy;
        public uint[] Ids = Array.Empty<uint>();
        public int[] Amounts = Array.Empty<int>();
    }

    private VendorList? _vndList;
    private uint _vndCurrent;                  // the vendor plugins were told is open (the engine's _currentVendorId)
    private uint _vndGeneration;
    private readonly Queue<VendorTxn> _vndPending = new();
    private VendorTxn? _vndInFlight;
    private long _vndInFlightSince, _vndUseDoneSeenAt = -1;
    private bool _vndRefreshed;
    private uint _vndSeq;
    private bool _vndPumping;

    private uint _vndStSeq, _vndStVendor;
    private int _vndStState, _vndStResult, _vndStCount;
    private bool _vndStIsBuy;
    private long _vndStEstimate;
    private string _vndStMessage = "";

    partial void InitVendor()
    {
        World.GameEvent += OnVendorGameEvent;
        World.UseDone += OnVendorUseDone;
        World.ObjectDeleted += id => { if (id != 0 && _vndList != null && id == _vndList.VendorId) CloseVendor("the vendor left the world"); };
        World.PlayerTeleported += () => CloseVendor("teleported");
        Session.ActionFailed += OnVendorActionFailed;
        Session.StateChanged += s => { if (s != SessionState.InWorld) CloseVendor("left the world"); };
    }

    // ── reads ───────────────────────────────────────────────────────────────

    /// <summary>The open vendor, or null (after the walk-away and timeout checks).</summary>
    public VendorList? OpenVendor
    {
        get
        {
            VendorTick();
            return _vndList;
        }
    }

    /// <summary>The engine's TradeAvailable: the vendor's profile was read (here nothing else can fail).</summary>
    public static bool VendorTradeAvailable(VendorList v) => v.ProfileRead;

    /// <summary>A buy or sell is queued or waiting for the server.</summary>
    public bool VendorTradeInFlight => _vndInFlight != null || _vndPending.Count > 0;

    /// <summary>The player's pyreals (CoinValue); -1 unknown.</summary>
    public int VendorPlayerCoins()
    {
        WorldObject? me = World.PlayerObject;
        if (me != null && me.TryGetInt(20u /* COIN_VALUE */, out int coins)) return coins;
        if (!World.Player.DescriptionReceived || me == null) return -1;
        long sum = 0;
        foreach (WorldObject o in World.Inventory())
            if (o.WielderId == 0 && o.WeenieClassId == VendorPyrealWcid) sum += Math.Max(0, o.Value);
        return (int)Math.Min(int.MaxValue, sum);
    }

    /// <summary>The open vendor's own currency the player carries (-1 for a pyreal vendor or none open).</summary>
    public int VendorAltCurrencyHave()
    {
        VendorList? v = _vndList;
        return v == null || v.AltCurrencyWcid == 0 ? -1 : VendorCountCarried(v.AltCurrencyWcid);
    }

    /// <summary>The engine's AltFunds: the larger of what the player carries and what the vendor list says.</summary>
    public static int VendorAltFunds(int counted, VendorList v) => Math.Max(counted, v.AltCurrencyServerCount);

    /// <summary>The last request's state, or null if none was made.</summary>
    public VendorRequestStatus? VendorStatus
    {
        get
        {
            VendorTick();
            if (_vndStSeq == 0 && _vndStState == 0) return null;
            return new VendorRequestStatus(_vndStSeq, _vndStState, _vndStResult, _vndStIsBuy, _vndStVendor, _vndStCount, _vndStEstimate, _vndStMessage);
        }
    }

    // ── requests ────────────────────────────────────────────────────────────

    /// <summary>VendorBuy: the request id once queued, 0 refused (the status says why).</summary>
    public uint VendorBuy(uint vendorId, ReadOnlySpan<uint> ids, ReadOnlySpan<int> amounts)
    {
        VendorTick();
        var t = new VendorTxn { Seq = NextVendorSeq(), IsBuy = true };
        if (ids.Length != amounts.Length)
            return VendorRefuseNew(t, vendorId, ids.Length, "ids/amounts length mismatch");
        VendorList? v = _vndList;
        string? err = VendorPreCheck(v, vendorId, ids.Length, out uint vid);
        if (err != null)
            return VendorRefuseNew(t, vendorId, ids.Length, err);

        long estimate = 0;
        for (int i = 0; i < ids.Length; i++)
        {
            uint id = ids[i];
            int amount = amounts[i];
            for (int j = 0; j < i; j++)
                if (ids[j] == id)
                    return VendorRefuseNew(t, vid, ids.Length, $"0x{id:X8} listed twice");
            VendorListItem? item = v!.Find(id);
            if (item == null)
                return VendorRefuseNew(t, vid, ids.Length, $"0x{id:X8} is not on this vendor's list");
            if (amount < 1 || amount > VendorMaxAmount)
                return VendorRefuseNew(t, vid, ids.Length, $"bad amount {amount} for 0x{id:X8}");
            if (!item.Unlimited && amount > item.Amount)
                return VendorRefuseNew(t, vid, ids.Length, $"vendor only has {item.Amount} of 0x{id:X8}, asked for {amount}");
            VendorPrices.EstimateBuy(item, amount, v.SellRate, out long cost, out _, out _, out _);
            estimate += cost;
        }
        t.VendorId = vid;
        t.Ids = ids.ToArray();
        t.Amounts = amounts.ToArray();
        return VendorEnqueue(t, estimate);
    }

    /// <summary>VendorSell of whole stacks: the request id once queued, 0 refused.</summary>
    public uint VendorSell(uint vendorId, ReadOnlySpan<uint> ids)
    {
        VendorTick();
        var t = new VendorTxn { Seq = NextVendorSeq(), IsBuy = false };
        VendorList? v = _vndList;
        string? err = VendorPreCheck(v, vendorId, ids.Length, out uint vid);
        if (err != null)
            return VendorRefuseNew(t, vendorId, ids.Length, err);
        for (int i = 0; i < ids.Length; i++)
        {
            uint id = ids[i];
            if (id == 0)
                return VendorRefuseNew(t, vid, ids.Length, "item id 0");
            if (id == vid || v!.Find(id) != null)
                return VendorRefuseNew(t, vid, ids.Length, $"0x{id:X8} belongs to the vendor");
            for (int j = 0; j < i; j++)
                if (ids[j] == id)
                    return VendorRefuseNew(t, vid, ids.Length, $"0x{id:X8} listed twice");
        }
        t.VendorId = vid;
        t.Ids = ids.ToArray();
        t.Amounts = new int[ids.Length];   // the stack sizes, filled when it goes out
        return VendorEnqueue(t, 0);
    }

    /// <summary>A refusal for a call whose arguments never made a request (null list, bad count). Returns 0.</summary>
    public uint VendorRefuseRequest(bool isBuy, uint vendorId, int count, string reason)
    {
        var t = new VendorTxn { Seq = NextVendorSeq(), IsBuy = isBuy };
        return VendorRefuseNew(t, vendorId, Math.Clamp(count, 0, VendorMaxLines), reason);
    }

    private static string? VendorPreCheck(VendorList? v, uint vendorId, int count, out uint vid)
    {
        vid = vendorId;
        if (v == null) return "no vendor open";
        vid = v.VendorId;
        if (vendorId != 0 && vendorId != v.VendorId)
            return $"vendor 0x{vendorId:X8} is not the open vendor (0x{v.VendorId:X8})";
        if (!v.ProfileRead) return "vendor profile unreadable";
        if (count < 1) return "nothing to trade";
        if (count > VendorMaxLines) return $"too many lines ({count} > {VendorMaxLines}); split into batches";
        return null;
    }

    private uint VendorEnqueue(VendorTxn t, long estimate)
    {
        if (_vndPending.Count >= VendorMaxPending)
            return VendorRefuseNew(t, t.VendorId, t.Ids.Length, $"{VendorMaxPending} requests already waiting");
        _vndPending.Enqueue(t);
        SetVendorStatus(t, 1, 0, "queued", estimate);
        Log($"[vendor] #{t.Seq} {(t.IsBuy ? "buy" : "sell")} queued - {t.Ids.Length} line(s) for vendor 0x{t.VendorId:X8}" + (t.IsBuy ? $", est. cost {estimate}" : ""));
        uint seq = t.Seq;
        VendorPump();
        return seq;
    }

    private uint NextVendorSeq()
    {
        if (++_vndSeq == 0) _vndSeq = 1;
        return _vndSeq;
    }

    private uint VendorRefuseNew(VendorTxn t, uint vendorId, int count, string reason)
    {
        t.VendorId = vendorId;
        t.Ids = new uint[Math.Max(0, count)];
        VendorRefuse(t, reason);
        return 0;
    }

    private void VendorRefuse(VendorTxn t, string reason)
    {
        SetVendorStatus(t, 4, 0, reason);
        Log($"[vendor] #{t.Seq} {(t.IsBuy ? "buy" : "sell")} refused - {reason}");
    }

    private void SetVendorStatus(VendorTxn t, int state, int result, string message, long estimate = long.MinValue)
    {
        // The most recently updated request (RequestId says which), as the engine keeps it.
        if (t.Seq != _vndStSeq && estimate == long.MinValue) _vndStEstimate = 0;
        _vndStSeq = t.Seq;
        _vndStState = state;
        _vndStResult = result;
        _vndStIsBuy = t.IsBuy;
        _vndStVendor = t.VendorId;
        _vndStCount = t.Ids.Length;
        if (estimate != long.MinValue) _vndStEstimate = estimate;
        _vndStMessage = message;
    }

    // ── sending (the engine's main-thread Execute) ──────────────────────────

    private void VendorPump()
    {
        if (_vndPumping) return;
        _vndPumping = true;
        try
        {
            while (_vndInFlight == null && _vndPending.Count > 0)
                VendorExecute(_vndPending.Dequeue());
        }
        finally { _vndPumping = false; }
    }

    private void VendorExecute(VendorTxn t)
    {
        try
        {
            VendorList? v = _vndList;
            string? err = VendorPreCheck(v, t.VendorId, t.Ids.Length, out _);
            if (err != null) { VendorRefuse(t, err); return; }
            if (!ActInWorld) { VendorRefuse(t, "player id unavailable"); return; }

            long estimate;
            err = t.IsBuy ? VendorValidateBuy(t, v!, out estimate) : VendorValidateSell(t, v!, out estimate);
            if (err != null) { VendorRefuse(t, err); return; }

            byte[] payload = t.IsBuy
                ? VendorWire.BuyPayload(t.VendorId, t.Ids, t.Amounts, v!.AltCurrencyWcid)
                : VendorWire.SellPayload(t.VendorId, t.Ids, t.Amounts);
            _vndInFlight = t;
            _vndInFlightSince = ActNow;
            _vndUseDoneSeenAt = -1;
            _vndRefreshed = false;
            Session.SendGameAction(t.IsBuy ? VendorWire.Buy : VendorWire.Sell, payload);
            BusyUp();
            SetVendorStatus(t, 2, 0, "sent, waiting for the server", estimate);
            Log($"[vendor] #{t.Seq} {(t.IsBuy ? "buy" : "sell")} SENT to 0x{t.VendorId:X8}: {t.Ids.Length} line(s), {(t.IsBuy ? "cost" : "payout")} ~{estimate}");
        }
        catch (Exception ex)
        {
            if (_vndInFlight == t) _vndInFlight = null;
            VendorRefuse(t, $"internal error {ex.GetType().Name}: {ex.Message}");
        }
    }

    private string? VendorValidateBuy(VendorTxn t, VendorList v, out long totalCost)
    {
        totalCost = 0;
        long needItemSlots = 0, needContainerSlots = 0, needBurden = 0;
        for (int i = 0; i < t.Ids.Length; i++)
        {
            VendorListItem? item = v.Find(t.Ids[i]);
            if (item == null)
                return $"0x{t.Ids[i]:X8} is no longer on the vendor's list";
            int amount = t.Amounts[i];
            if (amount < 1 || amount > VendorMaxAmount || (!item.Unlimited && amount > item.Amount))
                return $"bad amount {amount} for 0x{t.Ids[i]:X8} (vendor has {(item.Unlimited ? "unlimited" : item.Amount.ToString())})";
            VendorPrices.EstimateBuy(item, amount, v.SellRate, out long cost, out long slots, out bool containerSlot, out long burden);
            totalCost += cost;
            if (containerSlot) needContainerSlots += slots; else needItemSlots += slots;
            needBurden += burden;
        }
        if (totalCost > int.MaxValue)
            return "total cost overflows";

        // Funds: fail closed when they can't be read.
        if (v.AltCurrencyWcid == 0)
        {
            int coins = VendorPlayerCoins();
            if (coins < 0) return "could not read your pyreals";
            if (totalCost > coins) return $"costs {totalCost} pyreals, you have {coins}";
        }
        else
        {
            int have = VendorAltFunds(VendorCountCarried(v.AltCurrencyWcid), v);
            if (have < 0) return $"could not count your {VendorCurrency(v)}";
            if (totalCost > have) return $"costs {totalCost} {VendorCurrency(v)}, you have {have}";
        }

        // Pack space and burden: refused only when known not to fit (the server checks them too).
        if (VendorFreeSlots(out int freeItems, out int freeContainers))
        {
            if (needItemSlots > freeItems) return $"needs {needItemSlots} free pack slots, you have {freeItems}";
            if (needContainerSlots > freeContainers) return $"needs {needContainerSlots} free container slots, you have {freeContainers}";
        }
        if (needBurden > 0 && VendorAvailableBurden(out long available) && needBurden > available)
            return $"adds {needBurden} burden, you can carry {available} more";
        return null;
    }

    private string? VendorValidateSell(VendorTxn t, VendorList v, out long payout)
    {
        payout = 0;
        uint me = World.Player.Id;
        for (int i = 0; i < t.Ids.Length; i++)
        {
            uint id = t.Ids[i];
            WorldObject? o = World.Get(id);
            if (o == null) return $"0x{id:X8} not found";
            if (o.WielderId != 0) return $"0x{id:X8} is equipped - unequip it first";
            bool owned = o.ContainerId == me;
            if (!owned && o.ContainerId != 0 && World.Get(o.ContainerId) is { } pack)
                owned = pack.ContainerId == me && pack.WielderId == 0;
            if (!owned) return $"0x{id:X8} is not in your packs";

            uint type = o.ItemType;
            if (type == 0) return $"could not read the type of 0x{id:X8}";
            if ((v.ItemTypes & type) == 0) return $"this vendor does not buy {VendorDescribe(o)} (type 0x{type:X8})";
            if (o.Value < 1) return $"{VendorDescribe(o)} has no value";
            if (VendorItemsCapacity(o) > 0 && World.Contents(id).Any()) return $"{VendorDescribe(o)} is not empty";

            int stack = o.StackSize > 0 ? (int)Math.Min(o.StackSize, int.MaxValue) : 1;
            if (stack > VendorMaxAmount) return $"stack of 0x{id:X8} too large ({stack})";
            t.Amounts[i] = stack;
            payout += VendorPrices.VendorPaysForStack(v.BuyRate, type, o.Value);
        }
        if (payout > int.MaxValue) return "payout overflows";

        // The server puts the pyreals in the packs before it takes the sold items out.
        long coinStacks = (payout + VendorPyrealMaxStack - 1) / VendorPyrealMaxStack;
        if (coinStacks > 0 && VendorFreeSlots(out int freeItems, out _) && coinStacks > freeItems)
            return $"the {payout} pyreal payout needs {coinStacks} free pack slot(s), you have {freeItems}";
        return null;
    }

    private static string VendorDescribe(WorldObject o) => o.Name.Length > 0 ? $"{o.Name} (0x{o.Id:X8})" : $"0x{o.Id:X8}";

    private static string VendorCurrency(VendorList v) =>
        v.AltCurrencyWcid == 0 ? "pyreals" : (v.AltCurrencyName.Length > 0 ? v.AltCurrencyName : $"wcid {v.AltCurrencyWcid}");

    private static int VendorItemsCapacity(WorldObject o) =>
        o.TryGetInt(6u, out int cap) && cap > 0 ? cap : o.Desc.ItemsCapacity ?? 0;

    private static bool VendorTakesContainerSlot(WorldObject o) =>
        (o.Desc.DescriptionFlags & 0x800000u) != 0 || VendorItemsCapacity(o) > 0 || (o.Desc.ContainersCapacity ?? 0) > 0;

    /// <summary>Free item slots (main pack + side packs) and container slots, as the engine counts them. False if unknown.</summary>
    private bool VendorFreeSlots(out int freeItems, out int freeContainers)
    {
        freeItems = freeContainers = 0;
        WorldObject? me = World.PlayerObject;
        if (me == null || !World.Player.DescriptionReceived) return false;
        int mainCap = me.TryGetInt(6u, out int c6) && c6 > 0 ? c6 : 102;
        int containerCap = me.TryGetInt(7u, out int c7) && c7 > 0 ? c7 : 7;
        var direct = World.Contents(me.Id).Where(o => o.WielderId == 0).ToList();
        var packs = direct.Where(VendorTakesContainerSlot).ToList();
        freeItems = Math.Max(0, mainCap - (direct.Count - packs.Count));
        freeContainers = Math.Max(0, containerCap - packs.Count);
        foreach (WorldObject pack in packs)
        {
            int cap = VendorItemsCapacity(pack);
            if (cap > 0) freeItems += Math.Max(0, cap - World.Contents(pack.Id).Count());
        }
        return true;
    }

    /// <summary>Burden limit 3 x capacity (capacity 150 x Str + 30 x Str per carrying aug), minus what is carried.</summary>
    private bool VendorAvailableBurden(out long available)
    {
        available = 0;
        WorldObject? me = World.PlayerObject;
        if (me == null || !me.TryGetInt(5u /* ENCUMB_VAL */, out int carried)) return false;
        long capacity;
        if (me.TryGetInt(96u /* ENCUMB_CAPACITY */, out int cap) && cap > 0)
            capacity = cap;
        else
        {
            uint str = World.Player.BaseAttribute(1);
            if (str == 0) return false;
            int augs = me.TryGetInt(230u, out int a) && a > 0 ? a : 0;
            capacity = 150L * str + 30L * augs * str;
        }
        available = capacity * 3 - carried;
        return true;
    }

    /// <summary>How many of a weenie class the player carries in the packs (stack sizes summed).</summary>
    private int VendorCountCarried(uint wcid)
    {
        if (wcid == 0 || World.Player.Id == 0) return -1;
        long total = 0;
        foreach (WorldObject o in World.Inventory())
            if (o.WielderId == 0 && o.WeenieClassId == wcid) total += Math.Max(1u, o.StackSize);
        return (int)Math.Min(int.MaxValue, total);
    }

    // ── the server's side ───────────────────────────────────────────────────

    private void OnVendorGameEvent(uint eventType, ReadOnlySpan<byte> body)
    {
        if (eventType == VendorWire.ApproachVendor)
        {
            if (VendorWire.TryParseApproachVendor(body, out VendorList list)) OnVendorOpened(list);
            else Log("[vendor] an ApproachVendor without a vendor id: ignored");
        }
        VendorTick();
    }

    private void OnVendorOpened(VendorList list)
    {
        uint vid = list.VendorId;
        WorldObject? vendor = World.Get(vid);
        if (vendor != null) list.Name = vendor.Name;
        foreach (VendorListItem it in list.Items)
            if (it.Name.Length == 0 && World.Get(it.ObjectId) is { } wo) it.Name = wo.Name;
        if (!list.ItemsComplete) Log($"[vendor] vendor 0x{vid:X8} item list read stopped early ({list.Items.Length} read)");
        if (!list.ProfileRead) Log($"[vendor] vendor 0x{vid:X8} profile unreadable (buy={list.BuyRate} sell={list.SellRate}); trading with it is off");

        list.Generation = unchecked(++_vndGeneration);
        _vndList = list;
        Log($"[vendor] vendor 0x{vid:X8} '{list.Name}' open gen={list.Generation} items={list.Items.Length} buy={list.BuyRate:0.###} sell={list.SellRate:0.###} " +
            $"types=0x{list.ItemTypes:X8} currency={(list.AltCurrencyWcid == 0 ? "pyreals" : $"{list.AltCurrencyName} (wcid {list.AltCurrencyWcid})")}");

        // Switching straight to another vendor never closes the first; tell plugins.
        uint prev = _vndCurrent;
        _vndCurrent = vid;
        if (prev != 0 && prev != vid) Events.Enqueue(new PluginEvent.VendorClose(prev));
        Events.Enqueue(new PluginEvent.VendorOpen(vid));

        if (_vndInFlight != null && _vndInFlight.VendorId == vid)
        {
            _vndRefreshed = true;
            if (_vndUseDoneSeenAt >= 0) CompleteVendorInFlight(1, "server accepted (vendor list re-sent)");
        }
    }

    private void OnVendorUseDone(uint error)
    {
        if (_vndInFlight == null) return;
        if (_vndRefreshed) { CompleteVendorInFlight(1, "server accepted (vendor list re-sent)"); return; }
        // The server sends the fresh list before UseDone; give a late list (or a UseDone that
        // was some other action's) a moment before calling it a refusal.
        if (_vndUseDoneSeenAt < 0) _vndUseDoneSeenAt = ActNow;
    }

    // A connected client would not send our buy or sell: it never went out, nothing will answer it.
    private void OnVendorActionFailed(uint type, int status, uint code)
    {
        if (type is not (VendorWire.Buy or VendorWire.Sell) || _vndInFlight is not { } t || t.IsBuy != (type == VendorWire.Buy)) return;
        _vndInFlight = null;
        _vndRefreshed = false;
        if (_actBusy > 0)
        {
            _actBusy--;
            _actBusyChangedMs = ActNow;
            Events.Enqueue(new PluginEvent.BusyDecremented());
        }
        VendorRefuse(t, $"the client did not send it (status {status}, code 0x{code:X})");
        VendorPump();
    }

    private void CompleteVendorInFlight(int result, string message)
    {
        VendorTxn? t = _vndInFlight;
        _vndInFlight = null;
        _vndRefreshed = false;
        _vndUseDoneSeenAt = -1;
        if (t == null) return;
        SetVendorStatus(t, 3, result, message);
        Log($"[vendor] #{t.Seq} {(t.IsBuy ? "buy" : "sell")} done - {message}");
        VendorPump();
    }

    /// <summary>The walk-away check and the in-flight timers (the engine's main-thread tick).</summary>
    private void VendorTick()
    {
        if (_vndList is { } v && VendorWalkedAway(v.VendorId)) CloseVendor("walked away");
        if (_vndInFlight != null)
        {
            long now = ActNow;
            if (_vndUseDoneSeenAt >= 0 && now - _vndUseDoneSeenAt >= VendorLateListMs)
                CompleteVendorInFlight(2, "server answered without re-sending the list (refused - see chat)");
            else if (now - _vndInFlightSince >= VendorInFlightTimeoutMs)
                CompleteVendorInFlight(_vndRefreshed ? 1 : 3, _vndRefreshed ? "server accepted (no UseDone seen)" : "no answer from the server within 10 s");
        }
        VendorPump();
    }

    private bool VendorWalkedAway(uint vendor)
    {
        WorldPosition? me = World.PlayerObject?.Position, at = World.Get(vendor)?.Position;
        return me is { } a && at is { } b && global::RynthCore.Headless.World.Geometry.Distance(a, b) > VendorWalkAwayMeters;
    }

    /// <summary>The vendor is gone: forget it, refuse what wasn't sent, raise OnVendorClose once.</summary>
    private void CloseVendor(string reason)
    {
        VendorList? v = _vndList;
        _vndList = null;
        while (_vndPending.Count > 0) VendorRefuse(_vndPending.Dequeue(), "vendor closed before it was sent");
        // One already sent stays in flight: the server still answers it.
        if (v != null) Log($"[vendor] vendor 0x{v.VendorId:X8} closed ({reason})");
        uint vid = _vndCurrent;
        _vndCurrent = 0;
        if (vid != 0) Events.Enqueue(new PluginEvent.VendorClose(vid));
    }
}
