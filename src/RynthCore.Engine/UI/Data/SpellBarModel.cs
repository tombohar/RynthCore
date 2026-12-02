// ============================================================================
//  RynthCore.Engine - UI/Data/SpellBarModel.cs
//
//  The pure part of the Rynth spell bar (ImGui/Panels/SpellBarFace) and of
//  reading AC's spell favourites (Compatibility/AcSpellFavorites): no AC
//  memory, no ImGui, so tools\SpellBarTests compiles it in.
//
//  AC's favourites (Ghidra + disassembly of the 4,841,472-byte client):
//    PlayerModule (CPlayerSystem + 0x34, as AcShortcuts) holds 8 lists, one
//    per spell bar tab: PlayerModule::GetFavoriteSpellsList(tab) (0x005D39F0)
//    is "this + 8 + tab * 0x10", and AddSpellFavorite / RemoveSpellFavorite
//    (0x005D5460 / 0x005D5A60) refuse a tab outside 0..7. A list is a
//    PackableList<uint>: +0 vtable, +4 the first node, +8 the last, +0xC the
//    count; a node (0xC bytes, PackableList::InsertPos 0x005D5320) is +0 the
//    spell id, +4 the next node, +8 the previous one. AC's bar shows a tab's
//    spells in list order (SpellCastSubMenu::UpdateFromPlayerModule 0x004C7160
//    walks head -> next). The login PlayerDescription fills the same lists
//    (RynthCore.Headless/Messages/PlayerDescription.cs reads the wire form).
//
//  AC's open tab: gmSpellcastingUI + 0x5FC is its tab group, whose + 0x6D8
//  is the open tab's element id (gmSpellcastingUI::GetOpenSubMenuIndex
//  0x004C6500): 0x100000AA..0x100000B0 are tabs 1..7, 0x100005C3 tab 8.
// ============================================================================

using System;
using System.Collections.Generic;

namespace RynthCore.Engine.UI.Data;

internal static class SpellBarModel
{
    /// <summary>AC's spell bar has 8 tabs (PlayerModule's favourites lists).</summary>
    public const int TabCount = 8;

    /// <summary>The most spells read from one tab (a broken list can't run on).</summary>
    public const int MaxSpellsPerTab = 128;

    private static readonly string[] Labels = { "1", "2", "3", "4", "5", "6", "7", "8" };

    /// <summary>A tab's label in the strip ("1".."8"), as AC numbers its tabs.</summary>
    public static string TabLabel(int tab) => tab >= 0 && tab < TabCount ? Labels[tab] : "?";

    /// <summary>A saved tab (0-based) made safe: anything outside 0..7 is the first tab.</summary>
    public static int ClampTab(int tab) => tab >= 0 && tab < TabCount ? tab : 0;

    /// <summary>A saved tab as text ("3"), or the first tab when it isn't one.</summary>
    public static int ParseTab(string? saved) =>
        int.TryParse(saved, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int t)
            ? ClampTab(t) : 0;

    /// <summary>
    /// AC's open tab (0-based) from the tab group's open element id
    /// (gmSpellcastingUI::GetOpenSubMenuIndex); -1 when the id isn't one of the tabs.
    /// </summary>
    public static int AcTabFromElementId(uint id)
    {
        if (id == 0x100005C3) return 7;
        if (id >= 0x100000AA && id <= 0x100000B0) return (int)(id - 0x100000AA);
        return -1;
    }

    /// <summary>
    /// The tab button id AC opens a tab by (UIElement_Panel::OpenTab on the tab group, as its own
    /// first / next / last tab keys do: gmSpellcastingUI::RecvNotice_FirstSpellTab opens 0x100000A3,
    /// RecvNotice_LastSpellTab 0x100005C2, GetNextTabID steps 0x100000A3..0x100000A9 then 0x100005C2).
    /// 0 for a tab outside 0..7.
    /// </summary>
    public static uint TabButtonId(int tab) =>
        tab >= 0 && tab <= 6 ? 0x100000A3u + (uint)tab : tab == 7 ? 0x100005C2u : 0u;

    /// <summary>One list node as read: whether it could be read, its spell id and the next node's address (0 = last).</summary>
    public readonly record struct Node(bool Ok, uint Spell, uint Next);

    /// <summary>
    /// A favourites list, head to tail: <paramref name="read"/> reads one node at an address. Stops at the
    /// last node, an unreadable one, a node seen before (a loop), the list's own count when it is sane
    /// (0..<see cref="MaxSpellsPerTab"/>; any other count is ignored) or <see cref="MaxSpellsPerTab"/> spells.
    /// Spell id 0 is skipped (never a spell).
    /// </summary>
    public static uint[] ReadList(uint head, int count, Func<uint, Node> read)
    {
        if (head == 0) return Array.Empty<uint>();
        int limit = count >= 0 && count <= MaxSpellsPerTab ? count : MaxSpellsPerTab;
        if (limit == 0) return Array.Empty<uint>();
        var spells = new List<uint>(Math.Min(limit, 16));
        var seen = new HashSet<uint>();
        uint at = head;
        while (at != 0 && spells.Count < limit && seen.Add(at))
        {
            Node n = read(at);
            if (!n.Ok) break;
            if (n.Spell != 0) spells.Add(n.Spell);
            at = n.Next;
        }
        return spells.ToArray();
    }

    /// <summary>Eight empty tabs.</summary>
    public static uint[][] EmptyTabs()
    {
        var t = new uint[TabCount][];
        for (int i = 0; i < TabCount; i++) t[i] = Array.Empty<uint>();
        return t;
    }

    /// <summary>Whether two reads of the tabs hold the same spells in the same order.</summary>
    public static bool Same(uint[][]? a, uint[][]? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
        {
            uint[] x = a[i] ?? Array.Empty<uint>(), y = b[i] ?? Array.Empty<uint>();
            if (x.Length != y.Length) return false;
            for (int k = 0; k < x.Length; k++)
                if (x[k] != y[k]) return false;
        }
        return true;
    }

    /// <summary>How many spells all the tabs hold.</summary>
    public static int Total(uint[][]? tabs)
    {
        if (tabs == null) return 0;
        int n = 0;
        foreach (uint[]? t in tabs) n += t?.Length ?? 0;
        return n;
    }

    /// <summary>The spells on <paramref name="tab"/>, or none (a tab that isn't there, nothing read).</summary>
    public static uint[] Spells(uint[][]? tabs, int tab) =>
        tabs != null && tab >= 0 && tab < tabs.Length && tabs[tab] != null ? tabs[tab] : Array.Empty<uint>();

    /// <summary>How many icons fit across <paramref name="width"/> (at least one).</summary>
    public static int Columns(float width, float cell, float gap)
    {
        if (cell <= 0) return 1;
        int n = (int)Math.Floor((width + gap) / (cell + gap));
        return Math.Max(1, n);
    }

    /// <summary>Rows <paramref name="count"/> icons take at <paramref name="columns"/> a row (0 for none).</summary>
    public static int Rows(int count, int columns) => count <= 0 ? 0 : (count + Math.Max(1, columns) - 1) / Math.Max(1, columns);

    /// <summary>"Tab 2 of AC's spell bar: 5 spells." and its kin, for /rc spellbar status.</summary>
    public static string DescribeTabs(uint[][]? tabs)
    {
        if (tabs == null) return "nothing read yet";
        var parts = new List<string>(TabCount);
        for (int i = 0; i < Math.Min(TabCount, tabs.Length); i++)
            parts.Add($"{TabLabel(i)}: {tabs[i]?.Length ?? 0}");
        return $"{Total(tabs)} spell(s) on AC's spell bar (tab: spells - {string.Join(", ", parts)})";
    }
}
