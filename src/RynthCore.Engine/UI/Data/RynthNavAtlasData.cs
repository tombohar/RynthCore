// ============================================================================
//  RynthCore.Engine - UI/Data/RynthNavAtlasData.cs
//  The Go and Atlas tabs' data: RynthNav's location database (NavData\locations.json,
//  made by tools\navdata\gen_locations.py from the world database), read here
//  read-only so thousands of places don't travel through the status JSON
//  (RynthNav itself owns favorites, recent, the arrow and routing). The file's
//  path comes from RynthNav's status, so both read the same file.
//
//    RynthNavAtlas         the loaded places and the dungeon names (RynthNavAtlas.cs).
//    RynthNavAtlasSource   the rows the face shows for its query (search by name
//                          and type, typed coordinates as the first row, Nearby,
//                          Favorites, Recent; Saved = favorites then recent, the Go
//                          tab's list while its box is empty), worked out on
//                          the pump thread twice a second and only when the query,
//                          the data or your position (by 3 yd) changed.
//
//  Map coordinates are the /loc numbers (north and east positive); distances are
//  in yards (world units, 240 per degree).
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using RynthCore.Engine.Compatibility;

namespace RynthCore.Engine.UI.Data;

/// <summary>Saved: favorites, then recent places (the Go tab's list while its box is empty).</summary>
internal enum AtlasMode { Search, Nearby, Favorites, Recent, Saved }

internal sealed record AtlasQuery(string Text, string Type, AtlasMode Mode);

internal sealed class AtlasRow
{
    public required string Name, Type, Coord;
    public string Dist = "";
    /// <summary>"Town · 1.2k yd NE": the type and distance, for the Go tab's short list.</summary>
    public string Meta = "";
    public double Distance = double.PositiveInfinity;
    public bool OnMap, Favorite;
    public double Ns, Ew;
    /// <summary>The Atlas entry, when the row is one (a favorite or recent may not be).</summary>
    public NavPlace? Place;
}

internal sealed class AtlasView
{
    public static readonly AtlasView Empty = new(Array.Empty<AtlasRow>(), "");
    public AtlasView(AtlasRow[] rows, string summary) { Rows = rows; Summary = summary; }
    public AtlasRow[] Rows { get; }
    public string Summary { get; }
}

/// <summary>The Go or Atlas tab's rows for <see cref="Query"/> (pump thread, 500 ms, while either tab is open).</summary>
internal sealed class RynthNavAtlasSource : UiSource<AtlasView>
{
    private const int MaxRows = 300;

    /// <summary>What the Go or Atlas tab asks for (the one showing). Set by the face (AC's thread), read here.</summary>
    public static volatile AtlasQuery Query = new("", "All", AtlasMode.Search);

    private AtlasQuery? _seenQuery;
    private long _seenAtlas = -1, _seenStatus = -1, _seenMobs = -1;
    private readonly RynthNavLearnedVendors _learned = new(RynthNavStatus.Coord);
    private NavPlace[]? _seenLearned;
    private double _seenNs = double.NaN, _seenEw = double.NaN;

    public RynthNavAtlasSource() : base("RynthNavAtlas", periodMs: 500) { }

    protected internal override void Poll()
    {
        UiSnapshot<RynthNavStatus>? stSnap = UiSources.RynthNav.Current;
        RynthNavStatus? st = stSnap?.Value;
        if (st != null && st.AtlasPath.Length > 0) RynthNavAtlas.EnsureLoaded(st.AtlasPath);

        AtlasQuery q = Query;
        bool hasPos = RynthNavAtlas.TryPlayerPos(out double pns, out double pew, out bool onMap, out _);
        hasPos &= onMap;
        long atlasV = RynthNavAtlas.Version, statusV = stSnap?.Version ?? -1;
        UiSnapshot<MobMapSnapshot>? mobSnap = UiSources.MobLocations.Current;
        long mobsV = mobSnap?.Version ?? -1;
        NavPlace[] learned = _learned.For(st?.AtlasPath ?? "", st?.CustomServer ?? "", Environment.TickCount64);
        bool moved = hasPos != !double.IsNaN(_seenNs)
            || (hasPos && RynthNavAtlas.Distance(pns, pew, _seenNs, _seenEw) > 3);
        // The status moves with favorites (the stars) and recent, so it counts for every mode.
        if (q == _seenQuery && atlasV == _seenAtlas && !moved && statusV == _seenStatus && mobsV == _seenMobs
            && ReferenceEquals(learned, _seenLearned) && Current != null)
            return;
        _seenQuery = q; _seenAtlas = atlasV; _seenStatus = statusV; _seenMobs = mobsV; _seenLearned = learned;
        _seenNs = hasPos ? pns : double.NaN; _seenEw = hasPos ? pew : double.NaN;

        var favorites = st?.Favorites ?? Array.Empty<RynthNavPlace>();
        NavPlace[] places = WithMobs(RynthNavLearnedVendors.Join(RynthNavAtlas.Places, learned), mobSnap?.Value, q);
        var rows = new List<AtlasRow>();
        string summary;
        switch (q.Mode)
        {
            case AtlasMode.Saved:
            {
                // Favorites first, then recent places that aren't favorites (each place once).
                foreach (RynthNavPlace s in favorites) rows.Add(SavedRow(places, s));
                foreach (RynthNavPlace s in st?.Recent ?? Array.Empty<RynthNavPlace>())
                {
                    bool fav = false;
                    foreach (RynthNavPlace f in favorites)
                        if (SamePlace(f.Name, f.Ns, f.Ew, s.Name, s.Ns, s.Ew)) { fav = true; break; }
                    if (!fav) rows.Add(SavedRow(places, s));
                }
                summary = st == null ? "RynthNav isn't answering."
                    : rows.Count == 0 ? "Type a place, or coordinates like 42.1N, 33.6E. Favorites and recent places show here."
                    : $"{favorites.Length} favorite{(favorites.Length == 1 ? "" : "s")}, {rows.Count - favorites.Length} recent";
                break;
            }
            case AtlasMode.Favorites:
            case AtlasMode.Recent:
            {
                RynthNavPlace[] saved = q.Mode == AtlasMode.Favorites ? favorites : st?.Recent ?? Array.Empty<RynthNavPlace>();
                foreach (RynthNavPlace s in saved)
                {
                    if (!TypeMatches(q.Type, s.Type) || RynthNavAtlas.MatchScore(s.Name, q.Text.Trim()) == 0) continue;
                    rows.Add(SavedRow(places, s));
                }
                summary = st == null ? "RynthNav isn't answering."
                    : rows.Count == 0 ? (q.Mode == AtlasMode.Favorites ? "No favorites yet: the star on a place adds it." : "Nothing yet: places you point the arrow at show here.")
                    : $"{rows.Count} {(q.Mode == AtlasMode.Favorites ? "favorite" : "recent place")}{(rows.Count == 1 ? "" : "s")}";
                break;
            }
            case AtlasMode.Nearby:
            {
                if (!hasPos) { summary = places.Length == 0 ? RynthNavAtlas.Status : "Nearby needs you on the map (not in a dungeon)."; break; }
                var hits = new List<(NavPlace P, double D)>();
                string text = q.Text.Trim();
                foreach (NavPlace p in places)
                {
                    if (!p.OnMap || !TypeMatches(q.Type, p.Type) || RynthNavAtlas.MatchScore(p.Name, text) == 0) continue;
                    hits.Add((p, RynthNavAtlas.Distance(pns, pew, p.Ns, p.Ew)));
                }
                hits.Sort((a, b) => a.D.CompareTo(b.D));
                for (int i = 0; i < hits.Count && rows.Count < MaxRows; i++) rows.Add(Row(hits[i].P));
                summary = places.Length == 0 ? RynthNavAtlas.Status : $"{hits.Count} on the map, nearest first";
                break;
            }
            default:
            {
                string text = q.Text.Trim();
                var hits = new List<(NavPlace P, int S)>();
                foreach (NavPlace p in places)
                {
                    if (!TypeMatches(q.Type, p.Type)) continue;
                    int sc = RynthNavAtlas.MatchScore(p.Name, text);
                    if (sc > 0) hits.Add((p, sc));
                }
                hits.Sort((a, b) =>
                {
                    int c = b.S.CompareTo(a.S);
                    if (c != 0) return c;
                    c = RynthNavAtlas.TypeRank(a.P.Type).CompareTo(RynthNavAtlas.TypeRank(b.P.Type));
                    if (c != 0) return c;
                    c = b.P.OnMap.CompareTo(a.P.OnMap);
                    return c != 0 ? c : string.Compare(a.P.Name, b.P.Name, StringComparison.OrdinalIgnoreCase);
                });
                for (int i = 0; i < hits.Count && rows.Count < MaxRows; i++) rows.Add(Row(hits[i].P));
                summary = places.Length == 0 ? RynthNavAtlas.Status
                    : hits.Count > rows.Count ? $"{hits.Count} matches, the first {rows.Count} shown" : $"{hits.Count} of {places.Length} places";
                break;
            }
        }

        // Coordinates typed ("42.1N, 33.6E", a name after them is kept): the first row.
        if (q.Mode == AtlasMode.Search && CoordRow(q.Text) is AtlasRow coordRow)
        {
            rows.Insert(0, coordRow);
            if (rows.Count == 1) summary = "Coordinates: " + coordRow.Coord;
        }

        foreach (AtlasRow r in rows)
        {
            if (hasPos && r.OnMap)
            {
                r.Distance = RynthNavAtlas.Distance(pns, pew, r.Ns, r.Ew);
                r.Dist = RynthNavStatus.Yards(r.Distance) + " " + RynthNavAtlas.CompassPoint(RynthNavAtlas.Bearing(pns, pew, r.Ns, r.Ew));
            }
            r.Meta = r.Dist.Length > 0 ? r.Type + "  ·  " + r.Dist : r.OnMap ? r.Type : r.Type + "  ·  in a dungeon";
            foreach (RynthNavPlace f in favorites)
                if (SamePlace(f.Name, f.Ns, f.Ew, r.Name, r.Ns, r.Ew)) { r.Favorite = true; break; }
        }
        Publish(new AtlasView(rows.ToArray(), summary));
    }

    private static AtlasRow SavedRow(NavPlace[] places, RynthNavPlace s) => new()
    {
        Name = s.Name, Type = s.Type.Length > 0 ? s.Type : "Place", Coord = s.CoordText, OnMap = true, Ns = s.Ns, Ew = s.Ew,
        Place = Find(places, s.Name, s.Ns, s.Ew),
    };

    private static bool SamePlace(string n1, double ns1, double ew1, string n2, double ns2, double ew2) =>
        n1.Equals(n2, StringComparison.OrdinalIgnoreCase) && Math.Abs(ns1 - ns2) < 0.05 && Math.Abs(ew1 - ew2) < 0.05;

    /// <summary>A row for typed coordinates (the whole text, or coordinates then a name), else null.</summary>
    internal static AtlasRow? CoordRow(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        var found = ChatCoords.Find(text);
        if (found.Count == 0 || found[0].Start != 0) return null;
        ChatCoord c = found[0];
        string name = text.Substring(c.Length).Trim().TrimStart(',', ';').Trim();
        return new AtlasRow
        {
            Name = name.Length > 0 ? name : c.Text, Type = "Coordinates", Coord = c.Text, OnMap = true, Ns = c.Ns, Ew = c.Ew,
        };
    }

    private static AtlasRow Row(NavPlace p) => new()
    {
        Name = p.Name, Type = p.Type, Coord = p.CoordText, OnMap = p.OnMap, Ns = p.Ns, Ew = p.Ew, Place = p,
    };

    /// <summary>
    /// The learned hunt areas (RynthAi's monster location tracker, MobLocationSource) join the places for
    /// the Mob filter, and for All once a name is typed: a bare All or Nearby list stays the map's places.
    /// </summary>
    private static NavPlace[] WithMobs(NavPlace[] places, MobMapSnapshot? mobs, AtlasQuery q)
    {
        if (mobs == null || mobs.Places.Length == 0) return places;
        bool mobFilter = q.Type.Equals(MobLocationData.AtlasType, StringComparison.OrdinalIgnoreCase);
        if (!mobFilter && !((q.Type is "" or "All") && q.Text.Trim().Length > 0 && (q.Mode is AtlasMode.Search or AtlasMode.Nearby)))
            return places;
        var all = new NavPlace[places.Length + mobs.Places.Length];
        places.CopyTo(all, 0);
        mobs.Places.CopyTo(all, places.Length);
        return all;
    }

    private static bool TypeMatches(string filter, string type) =>
        filter.Length == 0 || filter == "All" || filter.Equals(type, StringComparison.OrdinalIgnoreCase);

    private static NavPlace? Find(NavPlace[] places, string name, double ns, double ew)
    {
        foreach (NavPlace p in places)
            if (p.OnMap && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && Math.Abs(p.Ns - ns) < 0.05 && Math.Abs(p.Ew - ew) < 0.05)
                return p;
        return null;
    }

    protected internal override void Reset()
    {
        _seenQuery = null;
        _seenMobs = -1;
        ClearSnapshot();
    }
}
