// ============================================================================
//  RynthCore.Engine - UI/Data/LootItemsEntries.cs
//  The Loot & Items window's list (ImGui/Panels/LootItemsFace.cs): its entries,
//  the words /rc lootitems takes, and the Settings rows its settings entries
//  show. Settings keeps every one of those rows too (it has everything).
//  No ImGui.
// ============================================================================

using System;
using System.Collections.Generic;

namespace RynthCore.Engine.UI.Data;

/// <summary>The list's entries, in the order shown (the saved number is this value).</summary>
internal enum LootItemsEntry { Rules, Looting, Why, Inventory, ItemSettings, Sorting, AllCharacters, Selling }

internal sealed record LootItemsEntryInfo(string Word, string Label, string Tooltip);

internal static class LootItemsEntries
{
    public static readonly LootItemsEntryInfo[] All =
    {
        new("rules", "Loot rules", "What the looter takes (the Loot Editor)."),
        new("looting", "Looting settings", "Loot mode, chests, your own corpse and the loot timers (Settings > Looting)."),
        new("why", "Why this item", "Why the looter takes or leaves the item you have selected."),
        new("inventory", "Inventory", "Your packs (the Inventory window)."),
        new("items", "Item settings", "Packs, Aetheria, giving and item info (Settings > Inventory)."),
        new("sorting", "Sorting", "Which side pack holds what (RynthSort)."),
        new("all", "All characters", "Every character's saved packs and storage (Global Inventory)."),
        new("selling", "Selling & salvage", "AutoVendor and salvage settings."),
    };

    public static int Clamp(int index) => index >= 0 && index < All.Length ? index : 0;

    /// <summary>The entry a /rc lootitems word names ("why", "Selling"); false for anything else.</summary>
    public static bool TryParse(string word, out LootItemsEntry entry)
    {
        for (int i = 0; i < All.Length; i++)
            if (All[i].Word.Equals(word, StringComparison.OrdinalIgnoreCase))
            {
                entry = (LootItemsEntry)i;
                return true;
            }
        entry = default;
        return false;
    }

    private static readonly (string Heading, string Tab, string Section)[] Selling =
    {
        ("Selling at vendors", "Vendoring", "AutoVendor"),
        ("Opening a vendor (/ub vendor open)", "Vendoring", "/ub vendor open"),
        ("Salvage", "Inventory", "Salvage"),
        ("Salvage timers (ms)", "Inventory", "Salvage Timers (ms) - First / Fast"),
    };

    private static (string Heading, SettingRow[] Rows)[]? _sellingGroups;

    /// <summary>The Selling &amp; salvage entry's rows: the Settings panel's own, so a change here is that change.</summary>
    public static (string Heading, SettingRow[] Rows)[] SellingGroups()
    {
        if (_sellingGroups != null) return _sellingGroups;
        var groups = new List<(string, SettingRow[])>();
        foreach (var (heading, tab, section) in Selling)
        {
            SettingRow[] rows = QuickSettings.SectionRows(tab, section);
            if (rows.Length > 0) groups.Add((heading, rows));
        }
        return _sellingGroups = groups.ToArray();
    }

    private static readonly SettingRow[]?[] _rows = new SettingRow[]?[All.Length];

    /// <summary>
    /// What a settings entry draws, headings and gaps included, as the Settings panel draws them; empty
    /// for the other entries. Looting settings is the whole Looting tab, Item settings the Inventory tab
    /// without the salvage sections, and those are in Selling &amp; salvage with the Vendoring ones.
    /// </summary>
    public static SettingRow[] Rows(LootItemsEntry entry)
    {
        int i = Clamp((int)entry);
        if (_rows[i] != null) return _rows[i]!;
        var list = new List<SettingRow>();
        switch ((LootItemsEntry)i)
        {
            case LootItemsEntry.Looting:
                list.AddRange(TabRows("Looting"));
                break;
            case LootItemsEntry.ItemSettings:
                bool inSelling = false;
                foreach (SettingRow row in TabRows("Inventory"))
                {
                    if (row.Kind == SettingKind.Section) inSelling = IsSelling("Inventory", row.Label);
                    if (!inSelling) list.Add(row);
                }
                break;
            case LootItemsEntry.Selling:
                foreach (var (heading, tab, section) in Selling)
                {
                    bool inside = false;
                    foreach (SettingRow row in TabRows(tab))
                    {
                        if (row.Kind == SettingKind.Section)
                        {
                            inside = row.Label.Equals(section, StringComparison.OrdinalIgnoreCase);
                            if (!inside) continue;
                            if (list.Count > 0) list.Add(new SettingRow(SettingKind.Spacer, ""));
                            list.Add(row with { Label = heading });
                        }
                        else if (inside && row.Kind != SettingKind.Spacer) list.Add(row);
                    }
                }
                break;
        }
        return _rows[i] = list.ToArray();
    }

    private static SettingRow[] TabRows(string tab)
    {
        foreach (SettingsTab t in SettingsSchema.Tabs)
            if (t.Name.Equals(tab, StringComparison.OrdinalIgnoreCase)) return t.Rows;
        return Array.Empty<SettingRow>();
    }

    private static bool IsSelling(string tab, string section)
    {
        foreach (var s in Selling)
            if (s.Tab == tab && s.Section.Equals(section, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
