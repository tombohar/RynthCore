// ============================================================================
//  RynthCore.Headless - Host/HostContext.Trade.cs
//  Player-to-player trade (plugin API v72) without a client: the trade window's
//  state, kept from the server's trade game events, and the six trade actions,
//  sent as game actions. HostApi.Trade.cs is the thin unmanaged layer over this.
//
//  STATE  The engine's (Compatibility/PlayerTrade.cs), event for event, from
//         WorldState.GameEvent (payload after the event type):
//           0x01FD RegisterTrade        u32 initiator, u32 partner, f64 stamp
//           0x01FE OpenTrade            u32 objectId
//           0x01FF CloseTrade           u32 EndTradeReason
//           0x0200 AddToTrade           u32 item, u32 side (1 you, 2 partner), u32 slot
//           0x0201 RemoveFromTrade      u32 item, u32 side
//           0x0202 AcceptTrade          u32 who accepted
//           0x0203 DeclineTrade         u32 who declined
//           0x0205 ResetTrade           u32 who reset
//           0x0207 TradeFailure         u32 item, u32 WeenieError
//           0x0208 ClearTradeAcceptance (none)
//         plus WeenieError (0x028A) 0x0529 TradeComplete, counted. GetTradeState /
//         GetTradeItems answer exactly as the engine's GetState / GetItems; Watching
//         and ActionsAvailable are always set (every game event reaches us, and the
//         host sends all six actions itself).
//
//  ACTIONS  What the retail client's CM_Trade senders put on the wire:
//           TradeOpen    0x01F6 OpenTradeNegotiations   u32 target
//           TradeAdd     0x01F8 AddToTrade              u32 item, u32 slot
//           TradeAccept  0x01FA AcceptTrade             the client's Trade object
//           TradeDecline 0x01FB DeclineTrade            (none)
//           TradeReset   0x0204 ResetTrade              (none)
//           TradeClose   0x01F7 CloseTradeNegotiations  (none)
//         Refused (0) out of the world, and where the engine refuses: Open with target
//         0, Add with item 0. Like the engine, nothing else is refused (no "is a trade
//         open" check: the retail client sends these whenever asked).
//
//         AcceptTrade: CM_Trade::Event_AcceptTrade writes the opcode, then calls the
//         Trade object's Pack (vtable +0x0C, Trade::Pack 0x005BB130), and
//         ClientTradeSystem::AcceptTrade sets that object's accepted flag first. From
//         the AC client decompile (GhidraTools: Trade::Trade, Trade::Register,
//         Trade::Pack, Trade::Reset, PackableList<ContentProfile>::Pack,
//         ContentProfile::Pack, the ClientTradeSystem::Handle_Trade::Recv_* handlers)
//         and the live bytes of Event_AcceptTrade / ContentProfile::ContentProfile:
//           u32  partner          (Trade+0x24: RegisterTrade's partner field)
//           f64  stamp            (Trade+0x28: RegisterTrade's stamp; -1.0 before one)
//           u32  stage            (Trade+0x30: 2 once registered, else 0)
//           u32  initiatorIsYou   (Trade+0x34: RegisterTrade's initiator is the player)
//           u32  youAccepted      (Trade+0x38: 1, set just before packing)
//           u32  partnerAccepted  (Trade+0x3C)
//           u32  count, then count x { u32 item, u32 0 }   your side
//           u32  count, then count x { u32 item, u32 0 }   the partner's side
//         The handlers keep the two accepted flags apart from the engine's flags:
//         AcceptTrade / DeclineTrade set / clear the sender's own; ResetTrade and
//         CloseTrade clear both (Trade::Reset); AddToTrade and ClearTradeAcceptance
//         leave them. A new character session starts a fresh Trade object. Item order
//         is arrival order (the client inserts at the event's slot, which is the same
//         order for a server that numbers slots as it fills them).
// ============================================================================

using System.Buffers.Binary;
using RynthCore.Headless.Session;
using RynthCore.PluginSdk;

namespace RynthCore.Headless.Host;

public sealed partial class HostContext
{
    // Game actions (opcode after 0xF7B1 + sequence).
    public const uint TradeActOpen = 0x01F6, TradeActClose = 0x01F7, TradeActAdd = 0x01F8,
        TradeActAccept = 0x01FA, TradeActDecline = 0x01FB, TradeActReset = 0x0204;

    /// <summary>WeenieError 0x0529 "Trade Complete!".</summary>
    public const uint TradeCompleteError = 0x0529;

    private const int TradeMaxItemsPerSide = 256;
    private const uint TradeSideSelf = 1, TradeSidePartner = 2;
    private const uint TradeFlagOpen = 1u << 0, TradeFlagYouAccepted = 1u << 1, TradeFlagPartnerAccepted = 1u << 2,
        TradeFlagWatching = 1u << 3, TradeFlagActionsAvailable = 1u << 4;

    private readonly object _tradeLock = new();
    private readonly uint[] _tradeSelfItems = new uint[TradeMaxItemsPerSide];
    private readonly uint[] _tradePartnerItems = new uint[TradeMaxItemsPerSide];
    private int _tradeSelfCount, _tradePartnerCount;
    private bool _tradeOpen, _tradeSelfAccepted, _tradePartnerAccepted;
    private uint _tradeGeneration, _tradeSequence, _tradePartnerId, _tradeInitiatorId, _tradeLastEventType;
    private uint _tradeFailureCount, _tradeFailureItem, _tradeFailureReason;
    private uint _tradeCloseReason, _tradeAcceptedBy, _tradeDeclinedBy, _tradeResetBy;
    private uint _tradeCompletedCount, _tradePartnerAcceptCount;
    private int _tradeLogCount;

    // The retail client's Trade object, as far as AcceptTrade packs it (see the header).
    private const ulong TradeStampUnset = 0xBFF0000000000000UL;   // -1.0, Trade::Trade
    private uint _tradeWirePartner, _tradeWireStage, _tradeWireInitiatorIsYou, _tradeWireYouAccepted, _tradeWirePartnerAccepted;
    private ulong _tradeWireStamp = TradeStampUnset;

    partial void InitTrade()
    {
        World.GameEvent += OnTradeGameEvent;
        Session.StateChanged += s =>
        {
            // ClientTradeSystem::OnEndCharacterSession: a fresh Trade object for the next session.
            if (s == SessionState.InWorld) return;
            lock (_tradeLock) ResetTradeWire();
        };
    }

    private void ResetTradeWire()
    {
        _tradeWirePartner = _tradeWireStage = _tradeWireInitiatorIsYou = _tradeWireYouAccepted = _tradeWirePartnerAccepted = 0;
        _tradeWireStamp = TradeStampUnset;
    }

    /// <summary>True for the game event types the trade state follows.</summary>
    public static bool IsTradeEvent(uint eventType) => eventType >= 0x01FD && eventType <= 0x0208;

    private void OnTradeGameEvent(uint eventType, ReadOnlySpan<byte> body)
    {
        if (eventType == 0x028A)
        {
            if (body.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(body) == TradeCompleteError) OnTradeComplete();
            return;
        }
        if (!IsTradeEvent(eventType)) return;

        // The engine's sizes count the 4-byte event type: size >= 8 is one u32 of payload.
        uint a = body.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(body) : 0;
        uint b = body.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(4)) : 0;
        uint self = World.Player.Id;

        lock (_tradeLock)
        {
            switch (eventType)
            {
                case 0x01FD: // RegisterTrade: initiator, partner, stamp
                    if (body.Length < 8) return;
                    _tradeOpen = true;
                    _tradeGeneration++;
                    _tradeInitiatorId = a;
                    _tradePartnerId = a != 0 && a != self ? a : b;
                    ClearTradeWindow();
                    _tradeCloseReason = 0;
                    // Trade::Register (partner field, stamp, stage 2) when the partner isn't 0;
                    // the initiator flag in any case (Handle_Trade::Recv_RegisterTrade).
                    if (b != 0)
                    {
                        _tradeWirePartner = b;
                        if (body.Length >= 16) _tradeWireStamp = BinaryPrimitives.ReadUInt64LittleEndian(body.Slice(8));
                        _tradeWireStage = 2;
                    }
                    _tradeWireInitiatorIsYou = self != 0 && a == self ? 1u : 0u;
                    break;

                case 0x01FE: // OpenTrade: objectId
                    if (!_tradeOpen)
                    {
                        _tradeOpen = true;
                        _tradeGeneration++;
                        ClearTradeWindow();
                        _tradeCloseReason = 0;
                    }
                    if (_tradePartnerId == 0 && a != 0 && a != self)
                        _tradePartnerId = a;
                    break;

                case 0x01FF: // CloseTrade: EndTradeReason
                    _tradeOpen = false;
                    _tradeCloseReason = a;
                    _tradePartnerId = 0;
                    _tradeInitiatorId = 0;
                    ClearTradeWindow();
                    _tradeWireYouAccepted = _tradeWirePartnerAccepted = 0;   // Trade::Reset
                    break;

                case 0x0200: // AddToTrade: item, side, slot
                    if (body.Length < 8 || a == 0) return;
                    if (b == TradeSidePartner) TradeAddUnique(_tradePartnerItems, ref _tradePartnerCount, a);
                    else TradeAddUnique(_tradeSelfItems, ref _tradeSelfCount, a);
                    // The server clears both acceptances whenever the window changes.
                    _tradeSelfAccepted = _tradePartnerAccepted = false;
                    break;

                case 0x0201: // RemoveFromTrade: item, side
                    if (a == 0) return;
                    if (b != TradeSideSelf) TradeRemove(_tradePartnerItems, ref _tradePartnerCount, a);
                    if (b != TradeSidePartner) TradeRemove(_tradeSelfItems, ref _tradeSelfCount, a);
                    _tradeSelfAccepted = _tradePartnerAccepted = false;
                    break;

                case 0x0202: // AcceptTrade: who
                    _tradeAcceptedBy = a;
                    // Who is "you": the player id when known, else "not the partner".
                    if (self != 0 ? a != self : (a != 0 && a == _tradePartnerId))
                    {
                        _tradePartnerAccepted = true;
                        _tradePartnerAcceptCount++;
                    }
                    else
                    {
                        _tradeSelfAccepted = true;
                    }
                    if (a == 0) _tradeWireYouAccepted = 0;
                    else if (a == self) _tradeWireYouAccepted = 1;
                    else _tradeWirePartnerAccepted = 1;
                    break;

                case 0x0203: // DeclineTrade: who
                    _tradeDeclinedBy = a;
                    _tradeSelfAccepted = _tradePartnerAccepted = false;
                    if (a == self) _tradeWireYouAccepted = 0;
                    else _tradeWirePartnerAccepted = 0;
                    break;

                case 0x0205: // ResetTrade: who
                    _tradeResetBy = a;
                    ClearTradeWindow();
                    _tradeWireYouAccepted = _tradeWirePartnerAccepted = 0;   // Trade::Reset
                    break;

                case 0x0207: // TradeFailure: item, WeenieError
                    _tradeFailureCount++;
                    _tradeFailureItem = a;
                    _tradeFailureReason = b;
                    if (a != 0) TradeRemove(_tradeSelfItems, ref _tradeSelfCount, a);
                    break;

                case 0x0208: // ClearTradeAcceptance
                    _tradeSelfAccepted = _tradePartnerAccepted = false;
                    break;

                default:
                    return;
            }
            _tradeSequence++;
            _tradeLastEventType = eventType;
        }

        TradeLog($"evt=0x{eventType:X4} a=0x{a:X8} b=0x{b:X8} len={body.Length + 4} partner=0x{_tradePartnerId:X8} you={_tradeSelfCount} them={_tradePartnerCount}");
    }

    private void OnTradeComplete()
    {
        lock (_tradeLock)
        {
            _tradeCompletedCount++;
            _tradeSequence++;
        }
        TradeLog("complete (WeenieError 0x0529)");
    }

    private void ClearTradeWindow()
    {
        _tradeSelfCount = 0;
        _tradePartnerCount = 0;
        _tradeSelfAccepted = false;
        _tradePartnerAccepted = false;
    }

    private static void TradeAddUnique(uint[] list, ref int count, uint id)
    {
        for (int i = 0; i < count; i++)
            if (list[i] == id) return;
        if (count < list.Length) list[count++] = id;
    }

    private static void TradeRemove(uint[] list, ref int count, uint id)
    {
        for (int i = 0; i < count; i++)
        {
            if (list[i] != id) continue;
            for (int j = i + 1; j < count; j++) list[j - 1] = list[j];
            count--;
            return;
        }
    }

    private void TradeLog(string message)
    {
        if (_tradeLogCount >= 200) return;
        _tradeLogCount++;
        Log($"[trade] {message}");
    }

    // ── reads ───────────────────────────────────────────────────────────────

    /// <summary>
    /// v72 GetTradeState: copies the state into <paramref name="state"/> (up to state->Size bytes);
    /// returns the bytes written, 0 on a bad argument (null, or a Size under 8). Any thread.
    /// </summary>
    public unsafe int TradeGetState(TradeStateNative* state)
    {
        if (state == null) return 0;
        uint want = state->Size;
        if (want < 8) return 0;

        TradeStateNative s = default;
        lock (_tradeLock)
        {
            uint flags = TradeFlagWatching | TradeFlagActionsAvailable;
            if (_tradeOpen) flags |= TradeFlagOpen;
            if (_tradeSelfAccepted) flags |= TradeFlagYouAccepted;
            if (_tradePartnerAccepted) flags |= TradeFlagPartnerAccepted;
            s.Flags = flags;
            s.Generation = _tradeGeneration;
            s.Sequence = _tradeSequence;
            s.PartnerId = _tradePartnerId;
            s.InitiatorId = _tradeInitiatorId;
            s.SelfItemCount = _tradeSelfCount;
            s.PartnerItemCount = _tradePartnerCount;
            s.LastEventType = _tradeLastEventType;
            s.FailureCount = _tradeFailureCount;
            s.LastFailureItemId = _tradeFailureItem;
            s.LastFailureReason = _tradeFailureReason;
            s.LastCloseReason = _tradeCloseReason;
            s.LastAcceptedBy = _tradeAcceptedBy;
            s.LastDeclinedBy = _tradeDeclinedBy;
            s.LastResetBy = _tradeResetBy;
            s.CompletedCount = _tradeCompletedCount;
            s.PartnerAcceptCount = _tradePartnerAcceptCount;
        }

        uint n = Math.Min(want, (uint)sizeof(TradeStateNative));
        s.Size = n;
        Buffer.MemoryCopy(&s, state, want, n);
        return (int)n;
    }

    /// <summary>
    /// v72 GetTradeItems: copies up to <paramref name="capacity"/> item ids from one side
    /// (1 = yours, 2 = the partner's) and returns that side's total count; -1 for a bad side.
    /// </summary>
    public unsafe int TradeGetItems(int side, uint* buffer, int capacity)
    {
        if (side != (int)TradeSideSelf && side != (int)TradeSidePartner) return -1;
        lock (_tradeLock)
        {
            uint[] list = side == (int)TradeSideSelf ? _tradeSelfItems : _tradePartnerItems;
            int count = side == (int)TradeSideSelf ? _tradeSelfCount : _tradePartnerCount;
            if (buffer != null && capacity > 0)
            {
                int n = Math.Min(capacity, count);
                for (int i = 0; i < n; i++) buffer[i] = list[i];
            }
            return count;
        }
    }

    // ── actions ─────────────────────────────────────────────────────────────

    /// <summary>Ask <paramref name="targetId"/> to trade (0x01F6 OpenTradeNegotiations).</summary>
    public bool TradeOpen(uint targetId)
    {
        if (!ActInWorld || targetId == 0) return false;
        Span<byte> p = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(p, targetId);
        return SendTrade(TradeActOpen, p, $"OpenTradeNegotiations target=0x{targetId:X8}");
    }

    /// <summary>Put one of your items in the trade window (0x01F8 AddToTrade). slot 0 = next free.</summary>
    public bool TradeAdd(uint itemId, uint slot)
    {
        if (!ActInWorld || itemId == 0) return false;
        Span<byte> p = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(p, itemId);
        BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), slot);
        return SendTrade(TradeActAdd, p, $"AddToTrade item=0x{itemId:X8} slot={slot}");
    }

    /// <summary>Accept the trade as it stands (the window's Accept button, 0x01FA AcceptTrade + the Trade object).</summary>
    public bool TradeAccept()
    {
        if (!ActInWorld) return false;
        byte[] payload;
        lock (_tradeLock)
        {
            _tradeWireYouAccepted = 1;   // ClientTradeSystem::AcceptTrade, before Event_AcceptTrade packs it
            payload = PackTradeObject();
        }
        return SendTrade(TradeActAccept, payload, $"AcceptTrade partner=0x{_tradeWirePartner:X8} ({payload.Length} bytes)");
    }

    /// <summary>Withdraw your acceptance (the window's Decline button, 0x01FB DeclineTrade).</summary>
    public bool TradeDecline()
    {
        if (!ActInWorld) return false;
        lock (_tradeLock) _tradeWireYouAccepted = 0;   // ClientTradeSystem::DeclineTrade
        return SendTrade(TradeActDecline, ReadOnlySpan<byte>.Empty, "DeclineTrade");
    }

    /// <summary>Empty both sides of the window (0x0204 ResetTrade).</summary>
    public bool TradeReset()
    {
        if (!ActInWorld) return false;
        return SendTrade(TradeActReset, ReadOnlySpan<byte>.Empty, "ResetTrade");
    }

    /// <summary>End the trade (0x01F7 CloseTradeNegotiations).</summary>
    public bool TradeClose()
    {
        if (!ActInWorld) return false;
        return SendTrade(TradeActClose, ReadOnlySpan<byte>.Empty, "CloseTradeNegotiations");
    }

    private bool SendTrade(uint type, ReadOnlySpan<byte> payload, string what)
    {
        Session.SendGameAction(type, payload);
        TradeLog($"sent {what}");
        return true;
    }

    /// <summary>Trade::Pack of the client's Trade object (see the header). Call under the lock.</summary>
    private byte[] PackTradeObject()
    {
        var b = new byte[28 + 4 + _tradeSelfCount * 8 + 4 + _tradePartnerCount * 8];
        Span<byte> s = b;
        BinaryPrimitives.WriteUInt32LittleEndian(s, _tradeWirePartner);
        BinaryPrimitives.WriteUInt64LittleEndian(s.Slice(4), _tradeWireStamp);
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(12), _tradeWireStage);
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(16), _tradeWireInitiatorIsYou);
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(20), _tradeWireYouAccepted);
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(24), _tradeWirePartnerAccepted);
        int at = 28;
        at = PackTradeList(s, at, _tradeSelfItems, _tradeSelfCount);
        PackTradeList(s, at, _tradePartnerItems, _tradePartnerCount);
        return b;
    }

    // PackableList<ContentProfile>::Pack: the count, then each ContentProfile (item id, container properties 0).
    private static int PackTradeList(Span<byte> s, int at, uint[] list, int count)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(at), (uint)count);
        at += 4;
        for (int i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(at), list[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(s.Slice(at + 4), 0);
            at += 8;
        }
        return at;
    }
}
