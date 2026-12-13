// ============================================================================
//  RynthCore.Headless - Host/HostApi.Vendor.cs
//  The VENDOR area's API slots (v67): GetVendorInfo, GetVendorItems, VendorBuy,
//  VendorSell, GetVendorTradeStatus. Thin unmanaged wrappers over HostContext.Vendor.cs;
//  every one swallows its exceptions and answers as the engine's PluginManager does:
//    GetVendorInfo        1 a vendor is open (filled), 0 not (zeroed)
//    GetVendorItems       the total item count (maxCount 0 sizes a buffer), -1 none open
//    VendorBuy/Sell       the request id, 0 refused (null list or a count outside 1..1000
//                         is refused here, with the reason in the status)
//    GetVendorTradeStatus 1 a request was made this session (filled), 0 not (zeroed)
// ============================================================================

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RynthCore.PluginSdk;

namespace RynthCore.Headless.Host;

internal static unsafe partial class HostApi
{
    static partial void FillVendor(RynthCoreApiNative* api)
    {
        api->GetVendorInfoFn = (IntPtr)(delegate* unmanaged[Cdecl]<VendorInfoNative*, int>)&VndGetInfo;
        api->GetVendorItemsFn = (IntPtr)(delegate* unmanaged[Cdecl]<VendorItemNative*, int, int>)&VndGetItems;
        api->VendorBuyFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, VendorTradeEntryNative*, int, uint>)&VndBuy;
        api->VendorSellFn = (IntPtr)(delegate* unmanaged[Cdecl]<uint, uint*, int, uint>)&VndSell;
        api->GetVendorTradeStatusFn = (IntPtr)(delegate* unmanaged[Cdecl]<VendorTradeStatusNative*, int>)&VndGetStatus;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int VndGetInfo(VendorInfoNative* info)
    {
        try
        {
            if (info == null) return 0;
            *info = default;
            HostContext? c = Ctx;
            VendorList? v = c?.OpenVendor;
            if (c == null || v == null) return 0;
            info->VendorId = v.VendorId;
            info->Generation = v.Generation;
            info->ShopMode = v.ShopMode;
            info->ItemTypes = v.ItemTypes;
            info->MinValue = v.MinValue;
            info->MaxValue = v.MaxValue;
            info->DealsMagic = v.DealsMagic;
            info->BuyRate = v.BuyRate;
            info->SellRate = v.SellRate;
            info->AltCurrencyWcid = v.AltCurrencyWcid;
            info->AltCurrencyServerCount = v.AltCurrencyServerCount;
            info->AltCurrencyHave = v.AltCurrencyWcid != 0 ? c.VendorAltCurrencyHave() : -1;
            info->PlayerCoins = c.VendorPlayerCoins();
            info->ItemCount = v.Items.Length;
            info->Flags = (HostContext.VendorTradeAvailable(v) ? 1u : 0u) | (c.VendorTradeInFlight ? 2u : 0u);
            VndWriteAnsi(info->Name, 64, v.Name);
            VndWriteAnsi(info->AltCurrencyName, 64, v.AltCurrencyName);
            return 1;
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int VndGetItems(VendorItemNative* items, int maxCount)
    {
        try
        {
            VendorList? v = Ctx?.OpenVendor;
            if (v == null) return -1;
            VendorListItem[] src = v.Items;
            if (items != null && maxCount > 0)
            {
                int n = Math.Min(maxCount, src.Length);
                for (int i = 0; i < n; i++)
                {
                    VendorListItem it = src[i];
                    VendorItemNative* d = items + i;
                    *d = default;
                    d->ObjectId = it.ObjectId;
                    d->Wcid = it.Wcid;
                    d->ItemType = it.ItemType;
                    d->IconId = it.IconId;
                    d->Amount = it.Unlimited ? -1 : it.Amount;
                    d->StackSize = it.StackSize;
                    d->MaxStackSize = it.MaxStackSize;
                    d->Value = it.Value;
                    d->UnitValue = it.UnitValue;
                    d->UnitPrice = VendorPrices.UnitPrice(it, v.SellRate);
                    d->Burden = it.Burden;
                    d->Flags = (it.Unlimited ? 1u : 0u) | (it.Stackable ? 2u : 0u) | (it.NeedsContainerSlot ? 4u : 0u);
                    VndWriteAnsi(d->Name, 64, it.Name);
                }
            }
            return src.Length;
        }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static uint VndBuy(uint vendorId, VendorTradeEntryNative* entries, int count)
    {
        try
        {
            HostContext? c = Ctx;
            if (c == null) return 0;
            if (entries == null || count <= 0 || count > 1000)
                return c.VendorRefuseRequest(true, vendorId, count, entries == null ? "null entry list" : $"bad line count {count}");
            var ids = new uint[count];
            var amounts = new int[count];
            for (int i = 0; i < count; i++)
            {
                ids[i] = entries[i].ObjectId;
                amounts[i] = entries[i].Amount;
            }
            return c.VendorBuy(vendorId, ids, amounts);
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static uint VndSell(uint vendorId, uint* itemIds, int count)
    {
        try
        {
            HostContext? c = Ctx;
            if (c == null) return 0;
            if (itemIds == null || count <= 0 || count > 1000)
                return c.VendorRefuseRequest(false, vendorId, count, itemIds == null ? "null item list" : $"bad line count {count}");
            return c.VendorSell(vendorId, new ReadOnlySpan<uint>(itemIds, count));
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int VndGetStatus(VendorTradeStatusNative* status)
    {
        try
        {
            if (status == null) return 0;
            *status = default;
            if (Ctx?.VendorStatus is not { } s) return 0;
            status->RequestId = s.RequestId;
            status->State = s.State;
            status->Result = s.Result;
            status->IsBuy = s.IsBuy ? 1 : 0;
            status->VendorId = s.VendorId;
            status->EntryCount = s.EntryCount;
            status->Estimate = (int)Math.Clamp(s.Estimate, int.MinValue, int.MaxValue);
            VndWriteAnsi(status->Message, 128, s.Message);
            return 1;
        }
        catch { return 0; }
    }

    /// <summary>A NUL-terminated single-byte copy into a fixed buffer (the engine's VendorTrade.VndWriteAnsi).</summary>
    private static void VndWriteAnsi(byte* dest, int capacity, string? text)
    {
        int n = 0;
        if (!string.IsNullOrEmpty(text))
            for (; n < text.Length && n < capacity - 1; n++)
            {
                char ch = text[n];
                dest[n] = ch < 256 ? (byte)ch : (byte)'?';
            }
        for (int i = n; i < capacity; i++) dest[i] = 0;
    }
}
