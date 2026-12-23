// ============================================================================
//  RynthCore.HostUi - HostIcons.cs
//  Icons for rynth-host: the pictures script windows draw (Image / ImageButton ops) and plugins ask
//  for with GetIconTexture (v90), decoded from the client's client_portal.dat with the engine's own
//  decoder (UI/ScriptWindows/AcIconDecoder.cs, AcIconPlates.cs, linked in). The engine makes D3D
//  textures on a worker; here a texture is only an id in the draw data and its RGBA, which RemoteUi
//  sends to each client the first time a frame uses it (UI_TEXTURE). Ids are never reused, so a
//  client never draws an evicted picture by mistake.
//
//  Kinds (as GetIconTexture's): 0 an icon id (0x06..., or below with 0x06000000 added), 1 an object
//  (its icon on the plate its type and effects ask for, with underlay and overlay), 2 a spell's icon,
//  3 a retail UI picture at its own size, 4 a retail font's glyph sheet (white + alpha).
//
//  Threads: rynth-host draws every client's frame on one thread; a lock keeps it safe anyway.
//  Decoding is synchronous, at most MaxDecodesPerFrame a frame (the rest draw a placeholder until
//  a later frame), and a picture that couldn't be made is tried again after RetryMs.
//
//  Plugin pictures (CreateTexture, plugin API v104): a plugin's own RGBA (RynthAi's ACMAPS map tiles), kept
//  here like an icon but pinned (never evicted) until ReleaseTexture. A released id is listed for RemoteUi,
//  which tells each client it was sent to that it can drop it (UI_TEXTURE op 0).
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using RynthCore.Engine.UI.ScriptWindows;

namespace RynthCore.HostUi;

internal static class HostIcons
{
    /// <summary>The first id an icon gets (the font atlas is 1).</summary>
    public const ulong FirstId = 0x10000;
    public const int MaxTextures = 512, MaxDecodesPerFrame = 16;
    /// <summary>The most a plugin picture may hold: one UI_TEXTURE (RemoteUi.MaxTextureBytes) with its 13-byte head.</summary>
    public const long MaxPictureBytes = 16 * 1024 * 1024 - 13;
    private const long RetryMs = 5000;
    private const int UiPictureMaxSide = 1024;

    private readonly record struct Key(int Kind, uint Icon, uint Under, uint Over, uint Effects, uint ItemType);

    private sealed class Picture
    {
        public ulong Id;
        public AcIconImage? Image;
        public long LastUsed, FailedAt = -1;
        /// <summary>A plugin's picture (AddPicture): never evicted, gone only by RemovePicture.</summary>
        public bool Pinned;
    }

    private static readonly object Sync = new();
    private static readonly Dictionary<Key, Picture> ByKey = new();
    private static readonly Dictionary<ulong, Picture> ById = new();
    private static ulong _next = FirstId;
    private static int _decodes;
    private static AcDatFile? _dat;
    private static string? _datPath;
    private static long _datTriedAt = -1;
    private static readonly List<ulong> ReleasedIds = new();

    /// <summary>Pictures made so far (diagnostics).</summary>
    public static int Count { get { lock (Sync) return ById.Count; } }

    /// <summary>Start of a frame: the decode budget starts again.</summary>
    public static void NewFrame()
    {
        lock (Sync) _decodes = 0;
    }

    /// <summary>
    /// The texture id for a picture (GetIconTexture's kinds), or false while it is made or when it can't be
    /// (no dat, unknown object or spell, a bad file): the caller draws a placeholder.
    /// </summary>
    public static bool TryGet(int kind, uint id, out IntPtr texture)
    {
        texture = IntPtr.Zero;
        if (id == 0) return false;
        Key key;
        switch (kind)
        {
            case 0:
                key = new Key(0, AcIconDecoder.NormalizeIconId(id), 0, 0, 0, 0);
                break;
            case 1:
                if (HostBridge.ObjectIcon(id) is not { } o || o.Icon == 0) return false;
                key = new Key(1, AcIconDecoder.NormalizeIconId(o.Icon), o.Underlay, o.Overlay, o.Effects, o.ItemType);
                break;
            case 2:
                uint spellIcon = HostBridge.SpellIcon(id);
                if (spellIcon == 0) return false;
                key = new Key(0, AcIconDecoder.NormalizeIconId(spellIcon), 0, 0, 0, 0);
                break;
            case 3:
            case 4:
                key = new Key(kind, id, 0, 0, 0, 0);
                break;
            default:
                return false;
        }
        return TryKey(key, out texture);
    }

    /// <summary>An item's picture from its icon layers (the engine's ScriptIcons.TryGetItem: the Inventory panel's cells).</summary>
    public static bool TryGetItem(uint icon, uint underlay, uint overlay, uint effects, uint itemType, out IntPtr texture)
    {
        texture = IntPtr.Zero;
        if (icon == 0) return false;
        return TryKey(new Key(1, AcIconDecoder.NormalizeIconId(icon), underlay, overlay, effects, itemType), out texture);
    }

    private static bool TryKey(Key key, out IntPtr texture)
    {
        texture = IntPtr.Zero;
        lock (Sync)
        {
            long now = Environment.TickCount64;
            if (ByKey.TryGetValue(key, out Picture? p))
            {
                p.LastUsed = now;
                if (p.Image != null)
                {
                    texture = (IntPtr)(long)p.Id;
                    return true;
                }
                if (now - p.FailedAt < RetryMs) return false;
            }
            if (_decodes >= MaxDecodesPerFrame) return false;
            _decodes++;
            p ??= new Picture();
            ByKey[key] = p;
            p.LastUsed = now;
            AcIconImage? image = Decode(key);
            if (image == null)
            {
                p.FailedAt = now;
                return false;
            }
            p.Image = image;
            p.Id = _next++;
            ById[p.Id] = p;
            if (ById.Count > MaxTextures) Evict();
            texture = (IntPtr)(long)p.Id;
            return true;
        }
    }

    /// <summary>A plugin's picture (CreateTexture, v104): its RGBA kept under a new id until RemovePicture; Zero if too big.</summary>
    public static IntPtr AddPicture(int width, int height, byte[] rgba)
    {
        if (width <= 0 || height <= 0 || width > ushort.MaxValue || height > ushort.MaxValue
            || rgba.Length != width * height * 4 || rgba.Length > MaxPictureBytes) return IntPtr.Zero;
        lock (Sync)
        {
            var p = new Picture
            {
                Id = _next++, Pinned = true, LastUsed = Environment.TickCount64,
                Image = new AcIconImage { Width = width, Height = height, Pixels = rgba },
            };
            ById[p.Id] = p;
            return (IntPtr)(long)p.Id;
        }
    }

    /// <summary>Lets a plugin's picture go (ReleaseTexture); the clients sent it are told by RemoteUi.</summary>
    public static void RemovePicture(IntPtr texture)
    {
        ulong id = (ulong)(long)texture;
        lock (Sync)
        {
            if (!ById.TryGetValue(id, out Picture? p) || !p.Pinned) return;
            ById.Remove(id);
            ReleasedIds.Add(id);
        }
    }

    /// <summary>Plugin pictures let go from index <paramref name="from"/> on, into <paramref name="into"/>; returns where the list ends now.</summary>
    public static int CopyReleased(int from, List<ulong> into)
    {
        lock (Sync)
        {
            for (int i = Math.Max(0, from); i < ReleasedIds.Count; i++) into.Add(ReleasedIds[i]);
            return ReleasedIds.Count;
        }
    }

    /// <summary>The RGBA of a texture id this cache made (RemoteUi sends it to a client); false for any other id.</summary>
    public static bool TryRgba(ulong id, out int width, out int height, out byte[] rgba)
    {
        lock (Sync)
        {
            if (ById.TryGetValue(id, out Picture? p) && p.Image is { } img)
            {
                (width, height, rgba) = (img.Width, img.Height, img.Pixels);
                return true;
            }
        }
        (width, height, rgba) = (0, 0, Array.Empty<byte>());
        return false;
    }

    private static AcIconImage? Decode(Key k)
    {
        AcDatFile? dat = Dat();
        if (dat == null) return null;
        try
        {
            switch (k.Kind)
            {
                case 1:
                    uint under = AcIconPlates.For(dat, k.Under, k.Effects, k.ItemType);
                    return AcIconDecoder.Compose(dat, k.Icon, under, k.Over, AcIconPlates.RimFor(dat, k.Effects));
                case 3:
                    return AcIconDecoder.IsTextureId(k.Icon) ? AcIconDecoder.Decode(dat, k.Icon, UiPictureMaxSide) : null;
                case 4:
                    return AcIconDecoder.DecodeFontSheet(dat, k.Icon);
                default:
                    return AcIconDecoder.Compose(dat, k.Icon, 0, 0);
            }
        }
        catch (Exception ex)
        {
            HostBridge.Log($"HostIcons: 0x{k.Icon:X8} could not be decoded: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>The client's portal dat, opened once (again when the path changes; tried again a minute after a failure).</summary>
    private static AcDatFile? Dat()
    {
        string? path = HostBridge.PortalDat();
        if (path == null) return null;
        // The engine's spell table (spell names in the Inventory's tooltips) looks beside the program, where this isn't.
        Engine.ImGuiBackend.Hud.PortalSpellTable.DatPath = path;
        if (_dat != null && string.Equals(path, _datPath, StringComparison.OrdinalIgnoreCase)) return _dat;
        long now = Environment.TickCount64;
        if (string.Equals(path, _datPath, StringComparison.OrdinalIgnoreCase) && _datTriedAt >= 0 && now - _datTriedAt < 60_000) return null;
        _dat?.Dispose();
        _dat = null;
        _datPath = path;
        _datTriedAt = now;
        if (!File.Exists(path)) return null;
        _dat = AcDatFile.Open(path, out string why);
        HostBridge.Log(_dat != null ? $"HostIcons: icons from {path}" : $"HostIcons: can't read {path}: {why}");
        return _dat;
    }

    /// <summary>Drops the least recently used pictures down to three quarters of the cap.</summary>
    private static void Evict()
    {
        var order = new List<(long LastUsed, ulong Id)>(ById.Count);
        foreach (var (id, p) in ById)
            if (!p.Pinned) order.Add((p.LastUsed, id));   // a plugin's picture stays until it lets it go
        order.Sort();
        int drop = order.Count - MaxTextures * 3 / 4;
        for (int i = 0; i < drop; i++)
        {
            Picture p = ById[order[i].Id];
            ById.Remove(order[i].Id);
            foreach (var (key, value) in ByKey)
                if (ReferenceEquals(value, p)) { ByKey.Remove(key); break; }
        }
    }
}
