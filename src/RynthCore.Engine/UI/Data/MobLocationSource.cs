// ============================================================================
//  RynthCore.Engine - UI/Data/MobLocationSource.cs
//  Feeds the World Map's Mobs layer and the Atlas's Mob places (2026-12-11).
//
//  Every 2 s while either is open (pump thread): RynthAi's RynthPluginGetMobLocationsPath names
//  this server's mob_locations.json ("" before login and after logout: nothing shown). Only that
//  file is read - never another server's - and only when its length or write time changed: the
//  read and parse (MobLocationData.Parse) run on a worker thread, and the finished snapshot is
//  published on the next poll, so the version moves only when the data did. An older RynthAi
//  without the export: the layer stays empty.
// ============================================================================

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace RynthCore.Engine.UI.Data;

internal sealed unsafe class MobLocationSource : UiSource<MobMapSnapshot>
{
    private readonly object _sync = new();
    private delegate* unmanaged[Cdecl]<IntPtr> _getPath;
    private string _path = "";
    private (long Len, long Ticks) _stamp = (long.MinValue, 0);
    private Task? _loading;
    private MobMapSnapshot? _ready;

    public MobLocationSource() : base("MobLocations", periodMs: 2000) { }

    protected internal override void Poll()
    {
        MobMapSnapshot? done;
        lock (_sync) { done = _ready; _ready = null; }
        if (done != null) Publish(done);

        if (_getPath == null)
            _getPath = (delegate* unmanaged[Cdecl]<IntPtr>)PluginExportBinder.Resolve("RynthAi", "RynthPluginGetMobLocationsPath");
        string path = "";
        if (_getPath != null)
        {
            IntPtr p = _getPath();
            path = p == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(p) ?? "";
        }

        lock (_sync)
        {
            if (path != _path) { _path = path; _stamp = (long.MinValue, 0); _ready = null; }
        }
        if (path.Length == 0)
        {
            if (!ReferenceEquals(Current?.Value, MobMapSnapshot.Empty)) Publish(MobMapSnapshot.Empty);
            return;
        }
        if (_loading is { IsCompleted: false }) return;
        _loading = Task.Run(() => Load(path));
    }

    /// <summary>Worker thread: read and parse the file when it changed since the last read.</summary>
    private void Load(string path)
    {
        (long Len, long Ticks) stamp;
        try
        {
            var fi = new FileInfo(path);
            stamp = fi.Exists ? (fi.Length, fi.LastWriteTimeUtc.Ticks) : (-1, 0);
        }
        catch { return; }
        lock (_sync)
            if (path != _path || stamp == _stamp) return;

        MobMapSnapshot? snap = null;
        if (stamp.Len < 0)
            snap = new MobMapSnapshot { Path = path, Status = "No monster locations for this server yet: turn on Track Monster Locations (Settings > Navigation)." };
        else
        {
            try
            {
                string json;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs))
                    json = sr.ReadToEnd();
                snap = MobLocationData.Parse(json, path, RynthNavStatus.Coord);
            }
            catch (IOException) { return; }   // mid-replace: the next poll tries again
            catch (Exception ex)
            {
                RynthLog.UI($"MobLocations: {path} didn't parse ({ex.GetType().Name}); keeping what was shown.");
            }
        }
        lock (_sync)
        {
            if (path != _path) return;
            _stamp = stamp;   // a file that didn't parse isn't read again until it changes
            if (snap != null) _ready = snap;
        }
        if (snap != null) RequestRefresh();   // published on the next hub step
    }

    protected internal override void Reset()
    {
        _getPath = null;
        lock (_sync) { _path = ""; _stamp = (long.MinValue, 0); _ready = null; }
        ClearSnapshot();
    }
}
