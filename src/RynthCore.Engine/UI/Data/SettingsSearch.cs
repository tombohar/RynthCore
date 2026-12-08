// ============================================================================
//  RynthCore.Engine - UI/Data/SettingsSearch.cs
//  The Settings window's search box (ImGui/Panels/SettingsFace.cs): which
//  settings match what the player typed. Pure (tools/SettingsLayoutTests).
//
//  Every typed word must match the start of a word of the setting: its label,
//  its section's title, its choices (a combo's items), its button's caption or
//  its box's hint ("vend" finds Vendor). A plural s, -es, -ies, -ing or -ed on a
//  typed word is dropped too ("corpses" finds Corpse, "looting" finds Loot).
//  Settings that need their help text (the tooltip) for a word come after the
//  others. Within each of the two the order is the tabs' own, grouped by tab and
//  section. A tab's name is not part of its settings: tabs whose name matches
//  are offered as links of their own (MatchingTabs), so "combat" doesn't list
//  every row of two tabs.
// ============================================================================
using System;
using System.Collections.Generic;

namespace RynthCore.Engine.UI.Data;

/// <summary>One matching setting: the row and its index in its tab (the ImGui id it is drawn under).</summary>
internal readonly record struct SettingsHit(SettingRow Row, int Index);

/// <summary>
/// Matching settings of one tab and section, in the tab's order. <see cref="Section"/> is null for rows
/// above the tab's first section; <see cref="HelpOnly"/>: they matched only with their help text.
/// </summary>
internal sealed record SettingsHitGroup(int Tab, SettingRow? Section, List<SettingsHit> Hits, bool HelpOnly);

internal static class SettingsSearch
{
    /// <summary>The words of <paramref name="text"/>, lower case, letters and digits only ("Nav point (yd)": nav, point, yd).</summary>
    public static List<string> Words(string? text)
    {
        var words = new List<string>();
        if (string.IsNullOrEmpty(text)) return words;
        int start = -1;
        for (int i = 0; i <= text.Length; i++)
        {
            bool part = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (part)
            {
                if (start < 0) start = i;
            }
            else if (start >= 0)
            {
                words.Add(text.Substring(start, i - start).ToLowerInvariant());
                start = -1;
            }
        }
        return words;
    }

    /// <summary>
    /// Rows a search lists: the ones that hold a value or do something. Headings, notes, spacers and
    /// read-only status lines are left out. The hotkeys editor counts (the window shows a pointer to its tab).
    /// </summary>
    public static bool Searchable(SettingRow row) => row.Kind is SettingKind.Bool or SettingKind.Int or SettingKind.Float
        or SettingKind.Double or SettingKind.Combo or SettingKind.Button or SettingKind.TraceCategories or SettingKind.Text
        or SettingKind.Color or SettingKind.ServerPick or SettingKind.Hotkeys;

    /// <summary>The matching settings of <paramref name="tabs"/>, by tab and section; empty with no words typed.</summary>
    public static List<SettingsHitGroup> Find(string? text, SettingsTab[] tabs)
    {
        var groups = new List<SettingsHitGroup>();
        List<string> words = Words(text);
        if (words.Count == 0) return groups;
        var helpOnly = new List<(int Tab, SettingRow? Section, SettingsHit Hit)>();
        for (int t = 0; t < tabs.Length; t++)
        {
            SettingRow? section = null;
            SettingRow[] rows = tabs[t].Rows;
            for (int i = 0; i < rows.Length; i++)
            {
                SettingRow row = rows[i];
                if (row.Kind == SettingKind.Section) { section = row; continue; }
                if (!Searchable(row)) continue;
                int tier = Tier(row, section, words);
                if (tier == 0) Add(groups, t, section, new SettingsHit(row, i), false);
                else if (tier == 1) helpOnly.Add((t, section, new SettingsHit(row, i)));
            }
        }
        foreach (var (tab, section, hit) in helpOnly) Add(groups, tab, section, hit, true);
        return groups;
    }

    /// <summary>The indexes of the tabs whose name holds every typed word ("spell": Spell Combat).</summary>
    public static List<int> MatchingTabs(string? text, SettingsTab[] tabs)
    {
        var found = new List<int>();
        List<string> words = Words(text);
        if (words.Count == 0) return found;
        for (int t = 0; t < tabs.Length; t++)
        {
            List<string> name = Words(tabs[t].Name);
            bool all = true;
            foreach (string word in words)
                if (!Hits(word, name)) { all = false; break; }
            if (all) found.Add(t);
        }
        return found;
    }

    /// <summary>How many settings the groups hold.</summary>
    public static int Count(List<SettingsHitGroup> groups)
    {
        int n = 0;
        foreach (SettingsHitGroup g in groups) n += g.Hits.Count;
        return n;
    }

    /// <summary>
    /// 0: every word is in the row's own text (label, section, choices, caption, hint); 1: some word needed
    /// the help text; -1: no match.
    /// </summary>
    public static int Tier(SettingRow row, SettingRow? section, List<string> words)
    {
        bool own = true;
        foreach (string word in words)
        {
            if (OwnHit(word, row, section)) continue;
            own = false;
            if (!TextHit(word, row.Tooltip) && !TextHit(word, row.DisabledTip)) return -1;
        }
        return own ? 0 : 1;
    }

    private static bool OwnHit(string word, SettingRow row, SettingRow? section)
    {
        if (TextHit(word, row.Label) || TextHit(word, row.ButtonText) || TextHit(word, row.Hint)) return true;
        if (section != null && TextHit(word, section.Label)) return true;
        if (row.Items != null)
            foreach (string item in row.Items)
                if (TextHit(word, item)) return true;
        return false;
    }

    private static bool TextHit(string word, string? text) => !string.IsNullOrEmpty(text) && Hits(word, Words(text));

    /// <summary>Whether <paramref name="word"/>, or the word without its ending, starts one of <paramref name="words"/>.</summary>
    private static bool Hits(string word, List<string> words)
    {
        string? a = null, b = null;
        if (word.Length > 4 && word.EndsWith("ies", StringComparison.Ordinal)) a = word[..^3] + "y";
        else if (word.Length > 5 && word.EndsWith("ing", StringComparison.Ordinal)) a = word[..^3];
        else if (word.Length > 4 && word.EndsWith("es", StringComparison.Ordinal)) { a = word[..^2]; b = word[..^1]; }
        else if (word.Length > 4 && word.EndsWith("ed", StringComparison.Ordinal)) { a = word[..^2]; b = word[..^1]; }
        else if (word.Length > 3 && word.EndsWith('s')) a = word[..^1];
        foreach (string w in words)
        {
            if (w.StartsWith(word, StringComparison.Ordinal)) return true;
            if (a != null && w.StartsWith(a, StringComparison.Ordinal)) return true;
            if (b != null && w.StartsWith(b, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static void Add(List<SettingsHitGroup> groups, int tab, SettingRow? section, SettingsHit hit, bool helpOnly)
    {
        if (groups.Count > 0)
        {
            SettingsHitGroup last = groups[^1];
            if (last.Tab == tab && ReferenceEquals(last.Section, section) && last.HelpOnly == helpOnly)
            {
                last.Hits.Add(hit);
                return;
            }
        }
        groups.Add(new SettingsHitGroup(tab, section, new List<SettingsHit> { hit }, helpOnly));
    }
}
