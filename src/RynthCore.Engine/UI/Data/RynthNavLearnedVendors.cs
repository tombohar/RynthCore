// ============================================================================
//  RynthCore.Engine - UI/Data/RynthNavLearnedVendors.cs
//  Vendors RynthNav learned on this server (2026-12-21): the ones the Atlas
//  doesn't have, written down when their shop opens (RynthNav CustomVendors.cs),
//  shown in the Go and Atlas tabs with the Atlas's own places. Read from
//  RynthNav's custom-vendors.txt beside the Atlas file, again when it changes,
//  so the list doesn't travel through the status JSON. Read-only here.
//
//  One tab-separated line per vendor: server, name, wcid, cell (hex), x, y, z,
//  "map" | "dungeon", ns, ew, "+" | "-" (forgotten), when. More fields may follow.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace RynthCore.Engine.UI.Data;

internal sealed class RynthNavLearnedVendors
{
    public const string FileName = "custom-vendors.txt";
    private const long CheckMs = 3000;

    private readonly Func<double, double, string> _coord;

    /// <param name="coord">Formats map coordinates (RynthNavStatus.Coord).</param>
    public RynthNavLearnedVendors(Func<double, double, string> coord) => _coord = coord;

    private string _key = "";
    private DateTime _fileUtc;
    private long _nextCheck;
    private NavPlace[] _places = Array.Empty<NavPlace>();

    /// <summary>
    /// This server's learned vendors; the same array until the file or the server changes. Pump thread, while a tab
    /// that lists places is open: the file's time is looked at every 3 s, and it is read only when that moved.
    /// </summary>
    public NavPlace[] For(string atlasPath, string server, long nowMs)
    {
        string key = atlasPath + "|" + server;
        if (key == _key && nowMs < _nextCheck) return _places;
        bool same = key == _key;
        _key = key;
        _nextCheck = nowMs + CheckMs;
        if (atlasPath.Length == 0 || server.Length == 0) return Set(Array.Empty<NavPlace>());
        try
        {
            string path = Path.Combine(Path.GetDirectoryName(atlasPath) ?? "", FileName);
            DateTime t = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
            if (same && t == _fileUtc) return _places;
            _fileUtc = t;
            return Set(t == default ? Array.Empty<NavPlace>() : Parse(File.ReadAllText(path), server, _coord));
        }
        catch (Exception)
        {
            return _places;   // being written: the next look reads it
        }
    }

    private NavPlace[] Set(NavPlace[] places) => _places = places.Length == 0 && _places.Length == 0 ? _places : places;

    public static NavPlace[] Parse(string text, string server, Func<double, double, string> coord)
    {
        var list = new List<NavPlace>();
        var ci = CultureInfo.InvariantCulture;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            string[] f = line.Split('\t');
            if (f.Length < 12 || f[10] == "-" || f[1].Length == 0 || !f[0].Equals(server.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            if (!uint.TryParse(f[3], NumberStyles.HexNumber, ci, out uint cell)
                || !double.TryParse(f[8], NumberStyles.Float, ci, out double ns) || !double.TryParse(f[9], NumberStyles.Float, ci, out double ew)) continue;
            bool onMap = f[7] == "map";
            list.Add(new NavPlace
            {
                Id = 1_000_000 + list.Count, Name = f[1], Type = "Vendor", Desc = "Learned on this server.",
                Cell = cell.ToString("X8", ci), Lb = (cell >> 16).ToString("X4", ci),
                Place = !onMap ? "dungeon" : (cell & 0xFFFF) >= 0x100 ? "building" : "outdoor",
                OnMap = onMap, Ns = ns, Ew = ew, CoordText = onMap ? coord(ns, ew) : "in a dungeon",
            });
        }
        return list.ToArray();
    }

    public static NavPlace[] Join(NavPlace[] places, NavPlace[] learned)
    {
        if (learned.Length == 0) return places;
        var all = new NavPlace[places.Length + learned.Length];
        places.CopyTo(all, 0);
        learned.CopyTo(all, places.Length);
        return all;
    }
}
