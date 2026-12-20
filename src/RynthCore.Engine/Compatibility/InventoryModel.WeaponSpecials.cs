// ============================================================================
//  RynthCore.Engine - Compatibility/InventoryModel.WeaponSpecials.cs
//  The item tooltip's imbue and slayer lines, read from the weapon's appraisal
//  (the words: UI/Data/WeaponSpecialsText.cs). From RynthCore PR 6.
// ============================================================================

using System.Collections.Generic;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.Compatibility;

internal static partial class InventoryModel
{
    // A weapon's imbues (ImbuedEffect, then ImbuedEffect2..5), its slayer creature and damage
    // bonus (rarely sent), and the long description.
    private const uint StypeImbuedEffect = 179, StypeSlayerCreature = 166, StypeSlayerBonus = 138, StypeLongDesc = 16;
    private static readonly uint[] ImbueStypes = { StypeImbuedEffect, 303, 304, 305, 306 };

    static partial void AddWeaponSpecials(uint id, List<string> lines)
    {
        int mask = 0;
        foreach (uint stype in ImbueStypes)
            if (ClientObjectHooks.TryGetObjectIntProperty(id, stype, out int v)) mask |= v;
        if (mask != 0)
        {
            string desc = ClientObjectHooks.TryGetObjectStringProperty(id, StypeLongDesc, out string d) ? d ?? string.Empty : string.Empty;
            if (WeaponSpecialsText.ImbueLine(mask, desc) is { } imbues)
                lines.Add(imbues);
        }

        if (ClientObjectHooks.TryGetObjectIntProperty(id, StypeSlayerCreature, out int slayer) && slayer > 0)
        {
            double bonus = ClientObjectHooks.TryGetObjectDoubleProperty(id, StypeSlayerBonus, out double b) ? b : 0;
            lines.Add(WeaponSpecialsText.SlayerLine(MobLocationData.TypeName(slayer), bonus));
        }
    }
}
