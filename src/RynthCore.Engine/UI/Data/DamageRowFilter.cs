// ============================================================================
//  RynthCore.Engine - UI/Data/DamageRowFilter.cs
//  What the Damage panel's search box and its two filters keep (2026-12-18):
//    - search: every word typed must be found in the monster's name, a wcid, the
//      damage types it is weak to, or the weapon assigned to it / learned best for
//      it ("fire", "drudge skul", "2468", "wand" all find something). One word that
//      is part of a name still finds it, as the old single-phrase search did.
//    - Weak to: the damage types the plugin lists for the row ("Bludgeon 1.0, Pierce 0.86").
//    - Nearby only: the monster being fought, and the ones on the player's landblock.
//  Pure and allocation-free per row: the face builds one DamageFilterRow per row when its
//  list is rebuilt (a new snapshot or a changed filter), never per frame.
//  Idea from Silentkelpie's Damage tab search and filters (2026-12-16), rewritten smaller
//  around the row fields the panel already has.
// ============================================================================

using System;
using System.Globalization;

namespace RynthCore.Engine.UI.Data;

/// <summary>The fields of a Damage row the search and filters look at.</summary>
internal readonly record struct DamageFilterRow(
    string Name, uint Wcid, uint[] Wcids, string Weak, string AssignedWeapon, string BestWeapon, bool Nearby);

internal sealed class DamageRowFilter
{
    /// <summary>The damage types the Weak to chip offers (the names the plugin writes).</summary>
    public static readonly string[] Elements =
        { "Slash", "Pierce", "Bludgeon", "Fire", "Cold", "Acid", "Lightning", "Nether" };

    private string[] _terms = Array.Empty<string>();

    /// <summary>The search text as typed (trimmed).</summary>
    public string Query { get; private set; } = "";

    /// <summary>A damage type from <see cref="Elements"/>, or "" for any.</summary>
    public string WeakTo { get; set; } = "";

    /// <summary>Keep only the fought monster and the nearby ones.</summary>
    public bool NearbyOnly { get; set; }

    /// <summary>Anything narrowing the list (the weapon filter is the face's own).</summary>
    public bool Active => _terms.Length > 0 || WeakTo.Length > 0 || NearbyOnly;

    /// <summary>Sets the search text; false when it changed nothing.</summary>
    public bool SetQuery(string? text)
    {
        string q = (text ?? "").Trim();
        if (q == Query) return false;
        Query = q;
        _terms = q.Length == 0 ? Array.Empty<string>() : q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return true;
    }

    public bool Matches(in DamageFilterRow r)
    {
        if (NearbyOnly && !r.Nearby) return false;
        if (WeakTo.Length > 0 && !IsWeakTo(r.Weak, WeakTo)) return false;
        foreach (string term in _terms)
            if (!TermMatches(r, term)) return false;
        return true;
    }

    private static bool TermMatches(in DamageFilterRow r, string term)
    {
        if (Has(r.Name, term) || Has(r.Weak, term) || Has(r.AssignedWeapon, term) || Has(r.BestWeapon, term)) return true;
        if (HasNumber(r.Wcid, term)) return true;
        foreach (uint w in r.Wcids)
            if (HasNumber(w, term)) return true;
        return false;
    }

    private static bool Has(string? text, string term) =>
        !string.IsNullOrEmpty(text) && text.Contains(term, StringComparison.OrdinalIgnoreCase);

    private static bool HasNumber(uint n, string term) =>
        n != 0 && n.ToString(CultureInfo.InvariantCulture).Contains(term, StringComparison.Ordinal);

    /// <summary>True when <paramref name="weak"/> ("Bludgeon 1.0, Pierce 0.86") lists <paramref name="element"/>.</summary>
    public static bool IsWeakTo(string? weak, string element)
    {
        if (string.IsNullOrEmpty(weak)) return false;
        ReadOnlySpan<char> rest = weak;
        while (!rest.IsEmpty)
        {
            int comma = rest.IndexOf(',');
            ReadOnlySpan<char> part = (comma < 0 ? rest : rest[..comma]).Trim();
            int space = part.IndexOf(' ');
            if ((space < 0 ? part : part[..space]).Equals(element, StringComparison.OrdinalIgnoreCase)) return true;
            if (comma < 0) break;
            rest = rest[(comma + 1)..];
        }
        return false;
    }
}
