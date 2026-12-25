// An identified item's tooltip lines (InventoryModel.BuildItemTooltip) from made-up appraisals: only what the item has.

using RynthCore.Engine.Compatibility;
using RynthCore.HostUi;

namespace AdapterTests;

internal static class ItemTooltips
{
    public static void Run()
    {
        IHostInventory? before = HostBridge.Inventory;
        try
        {
            var inv = new Appraised();
            HostBridge.Inventory = inv;
            string Tip() => string.Join(" | ", InventoryModel.BuildItemTooltip(0x80000001, null, appraised: true, identifying: false).Lines);

            T.Eq(Tip(), "", "an item with none of these numbers adds no line");

            // A sword: 55 max damage at 0.345 variance, +20% attack, +18% melee defense, two wield requirements, 3 tinks.
            inv.Ints = new() { [44] = 55, [49] = 40, [158] = 2, [159] = 44, [160] = 375, [270] = 7, [271] = 1, [272] = 150, [171] = 3 };
            inv.Floats = new() { [22] = 0.345, [63] = 1.0, [62] = 1.2, [29] = 1.18, [149] = 1.0, [150] = 1.05 };
            T.Eq(Tip(), "Damage 36-55 \u00b7 Speed 40 | Attack +20% \u00b7 Melee D +18% \u00b7 Magic D +5% | "
                + "Wield: Heavy Weapons 375 base \u00b7 Level 150 | Tinkered 3 times", "a sword");

            // A bow has a modifier and elemental damage, no damage of its own; a caster an elemental percentage and mana conversion.
            inv.Ints = new() { [204] = 24 };
            inv.Floats = new() { [63] = 2.1 };
            T.Eq(Tip(), "Damage x2.1 \u00b7 Elemental +24", "a bow");
            inv.Ints = new();
            inv.Floats = new() { [152] = 1.12, [144] = 0.1 };
            T.Eq(Tip(), "Elemental +12% | Mana Conv +10%", "a caster");

            // Armor with ratings; a cloak's weave; an essence.
            inv.Floats = new();
            inv.Ints = new() { [28] = 500, [370] = 4, [371] = 4, [373] = 14, [374] = 19, [375] = 1 };
            T.Eq(Tip(), "Armor 500 | D4 \u00b7 DR4 \u00b7 CR14 \u00b7 CD19 \u00b7 CDR1", "armor with ratings");
            inv.Ints = new() { [265] = 81 };
            T.Eq(Tip(), "Weave of War Magic", "a cloak's weave");
            inv.Ints = new() { [370] = 10, [366] = 54, [367] = 370 };
            T.Eq(Tip(), "D10 | Needs Summoning 370", "a pet essence");
        }
        finally { HostBridge.Inventory = before; }
    }

    private sealed class Appraised : IHostInventory
    {
        public Dictionary<uint, int> Ints = new();
        public Dictionary<uint, double> Floats = new();

        public uint PlayerId => 0x50000001;
        public int CollectOwned(uint container, Span<uint> dest) => 0;
        public bool TryReadItem(uint id, out ClientObjectHooks.ItemPwdFields fields) { fields = default; return false; }
        public bool TryGetInt(uint id, uint stype, out int value) => Ints.TryGetValue(stype, out value);
        public bool TryGetBool(uint id, uint stype, out bool value) { value = false; return false; }
        public bool TryGetFloat(uint id, uint stype, out double value) => Floats.TryGetValue(stype, out value);
        public bool TryGetString(uint id, uint stype, out string value) { value = ""; return false; }
        public bool TryGetItemType(uint id, out uint type) { type = 0; return false; }
        public bool TryGetAttribute(uint id, uint stype, int raw, out uint value) { value = 0; return false; }
        public bool HasAppraisalData(uint id) => true;
        public int SpellIds(uint id, uint[] output, int max) => 0;
        public bool RequestId(uint id) => false;
        public bool Use(uint id) => false;
        public bool Move(uint id, uint container, int slot, int amount) => false;
        public bool PutInContainer(uint id, uint container, int placement) => false;
        public bool Split(uint id, uint container, int slot, int amount) => false;
        public bool Wield(uint id, uint equipMask) => false;
        public bool Drop(uint id) => false;
        public bool Give(uint id, uint target, int amount) => false;
        public bool OwnedContainerFull(uint container) => false;
        public bool Select(uint id) => false;
        public uint GroundContainer => 0;
        public int UseDoneSeq => 0;
        public (int Seq, uint Error) LastUseDone => default;
        public (int Seq, uint Error, uint EventType, uint ObjectId) LastWeenieError => default;
    }
}
