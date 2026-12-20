// ============================================================================
//  SalvagePanelTests - the salvage panel without a client (Host/HostContext.Salvage.cs):
//  the engine's answers (0 before the panel was ever opened, 1 after), a use of a carried
//  UST opening it (RynthAi's and RynthLua's way), the items it takes and keeps out, and the
//  Salvage button sending one 0x027D (the panel's tool, the items) and emptying the panel.
// ============================================================================

using System.Buffers.Binary;
using RynthCore.Headless.Host;
using RynthCore.Headless.World;
using RynthCore.PluginSdk;

namespace HeadlessHostTests;

internal static unsafe class SalvagePanelTests
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Register() => Suites.Add("salvage panel", Run, order: 74);

    private static Fixture F => Fixture.Shared;
    private static RynthCoreApiNative* Api => F.Api;
    private static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));

    private static void Run()
    {
        using var _ = F.Context.Enter();
        HostContext c = F.Context;
        WorldState w = F.Session.World;

        T.Check(Api->SalvagePanelOpenFn != IntPtr.Zero && Api->SalvagePanelAddItemFn != IntPtr.Zero && Api->SalvagePanelExecuteFn != IntPtr.Zero,
            "the three panel slots are filled (the SDK's HasSalvagePanel)");
        var open = (delegate* unmanaged[Cdecl]<uint, int>)Api->SalvagePanelOpenFn;
        var add = (delegate* unmanaged[Cdecl]<uint, int>)Api->SalvagePanelAddItemFn;
        var execute = (delegate* unmanaged[Cdecl]<int>)Api->SalvagePanelExecuteFn;
        var use = (delegate* unmanaged[Cdecl]<uint, int>)Api->UseObjectFn;
        var resetBusy = (delegate* unmanaged[Cdecl]<void>)Api->ForceResetBusyCountFn;

        // A UST stand-in (no wield slots, so a use goes out as a Use) and two items to salvage.
        var carried = w.Inventory().Where(o => !o.IsContainer && o.WielderId == 0 && (o.Desc.ValidLocations ?? 0) == 0).Take(3).ToArray();
        T.Check(carried.Length == 3, "three carried items to stand in for the UST and the salvage");
        if (carried.Length < 3) return;
        WorldObject ust = carried[0], a = carried[1], b = carried[2];

        // Never opened: the engine has no panel yet (the gmSalvageUI instance isn't captured).
        T.Check(!c.SalvagePanelIsOpen, "the panel starts closed");
        int m = F.Mark;
        T.Eq(add(a.Id), 0, "AddItem before the panel was ever opened: 0");
        T.Eq(execute(), 0, "Execute before the panel was ever opened: 0");
        T.Eq(open(0), 0, "Open with tool 0: 0");
        T.Check(F.ActionsSince(m).Count == 0 && !c.SalvagePanelIsOpen, "nothing sent, still closed");

        // Using a carried UST opens it with that tool (RynthAi: UseObject(UST), then add).
        uint wasWcid = ust.Desc.WeenieClassId;
        try
        {
            ust.Desc.WeenieClassId = HostContext.UstWcid;
            m = F.Mark;
            T.Eq(use(ust.Id), 1, "UseObject on the UST");
            var acts = F.ActionsSince(m);
            T.Check(acts.Count == 1 && acts[0].Type == 0x0036 && U32(acts[0].Payload, 0) == ust.Id, "the use goes out as a Use of the UST");
            T.Check(c.SalvagePanelIsOpen && c.SalvagePanelTool == ust.Id, "the panel is open with the UST as its tool");
        }
        finally
        {
            ust.Desc.WeenieClassId = wasWcid;
            resetBusy();   // nobody answers that use here
        }
        T.Eq(open(ust.Id), 1, "Open with the tool: 1");
        T.Eq(c.SalvagePanelTool, ust.Id, "the panel's tool");

        // Salvage with nothing in the panel: the button does nothing (still 1).
        m = F.Mark;
        T.Eq(execute(), 1, "Execute with nothing added: 1");
        T.Check(F.ActionsSince(m).Count == 0, "nothing sent for an empty panel");

        // What the panel takes: carried items, once each; never the tool, a stranger or 0.
        T.Eq(add(0), 0, "AddItem 0: 0");
        T.Eq(add(a.Id), 1, "AddItem a carried item");
        T.Eq(add(b.Id), 1, "AddItem a second carried item");
        T.Eq(add(a.Id), 1, "AddItem the same item again: 1, as the engine answers");
        T.Eq(add(0x80FFFFFE), 1, "AddItem an item not carried: 1, as the engine answers");
        T.Eq(add(ust.Id), 1, "AddItem the tool: 1, as the engine answers");
        T.Check(c.SalvagePanelItems.SequenceEqual(new[] { a.Id, b.Id }), "the panel holds the two carried items once each, in order");

        m = F.Mark;
        T.Eq(execute(), 1, "Execute: 1");
        var sent = F.ActionsSince(m);
        T.Check(sent.Count == 1 && sent[0].Type == 0x027D && U32(sent[0].Payload, 0) == ust.Id && U32(sent[0].Payload, 4) == 2
                && U32(sent[0].Payload, 8) == a.Id && U32(sent[0].Payload, 12) == b.Id && sent[0].Payload.Length == 16,
            "one 0x027D: the tool, count 2, the items");
        T.Check(c.SalvagePanelItems.Count == 0, "the panel is empty afterwards");
        m = F.Mark;
        T.Eq(execute(), 1, "Execute again: 1");
        T.Check(F.ActionsSince(m).Count == 0, "nothing sent the second time");

        // An item that left the pack between add and Salvage is left out.
        uint bWasIn = b.ContainerId;
        try
        {
            T.Eq(add(a.Id), 1, "AddItem a");
            T.Eq(add(b.Id), 1, "AddItem b");
            b.ContainerId = 0x80004D5B;   // a corpse: no longer carried
            m = F.Mark;
            T.Eq(execute(), 1, "Execute with one item gone from the pack: 1");
            sent = F.ActionsSince(m);
            T.Check(sent.Count == 1 && sent[0].Type == 0x027D && U32(sent[0].Payload, 4) == 1 && U32(sent[0].Payload, 8) == a.Id,
                "the 0x027D carries only the item still carried");
        }
        finally { b.ContainerId = bWasIn; }
        T.Check(c.SalvagePanelItems.Count == 0, "the panel is empty at the end");
    }
}
