using System.Globalization;
using System.Numerics;

namespace RynthCore.Headless.Adapter;

/// <summary>
/// Where each of a client's windows sits (RemoteWindows). The client's screen can shrink for a while (Mattekar's Status Only
/// shows the game in a small window): ImGui then pushes every window inside it, and nothing moved them back when the screen
/// grew again. Each window's place is kept as the nearest screen corner and the gap to it ("tr,60,30": 60 px from the right,
/// 30 from the top), put back when the screen changes size (if it fits there) and when the window first opens, and saved, so
/// it also keeps between starts. No ImGui in here; rynth-host's plugin thread only.
/// </summary>
internal sealed class WindowPlaces
{
    /// <summary>One file for every client of this PC (a check puts it elsewhere).</summary>
    public static string PlacesFile { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RynthCore", "rynth-host", "window-places.txt");

    /// <summary>
    /// A window that opened less than this ago, with the mouse not used since, still takes its size (the height its plugin
    /// asks for, the width of its text): its place is worked out again with each new size, or one kept from the right or the
    /// bottom would sit a little further off at every start.
    /// </summary>
    internal const long SettleMs = 3000;
    private const long SaveAfterMs = 2000;

    private sealed class Shown
    {
        public long OpenedAtMs;
        public bool Touched;            // the mouse button was down since it opened
        public bool Squeezed;           // the screen is too small for its place: left alone till it grows, or the player moves it
        public bool Placed;
        public Vector2 PlacedSize, LastPos, LastSize;
    }

    private readonly Dictionary<string, string> _places = Load();
    private readonly Dictionary<string, Shown> _shown = new();
    private readonly HashSet<string> _moved = new();   // the places this client changed since the last save
    private Vector2 _screen;
    private bool _screenChanged;
    private long _dirtyAtMs = -1;

    /// <summary>Before the frame's windows.</summary>
    public void BeginFrame(Vector2 display)
    {
        _screenChanged = Vector2.Abs(display - _screen) is var d && (d.X >= 1f || d.Y >= 1f);
        _screen = display;
    }

    /// <summary>
    /// Before the window draws: true when it has to go to <paramref name="at"/> (it just opened, or the screen changed).
    /// <paramref name="size"/>: what it opens with; its size as last drawn counts once there is one.
    /// </summary>
    public bool Put(string key, Vector2 size, bool mouseDown, long nowMs, out Vector2 at)
    {
        at = default;
        if (!_shown.TryGetValue(key, out Shown? s)) _shown[key] = s = new Shown { OpenedAtMs = nowMs };
        s.Touched |= mouseDown;
        if (s.LastSize.X > 0f) size = s.LastSize;
        bool again = !s.Placed || _screenChanged || Settling(s, nowMs) && Vector2.DistanceSquared(size, s.PlacedSize) > 1f;
        s.Placed = true;
        if (!again || !_places.TryGetValue(key, out string? place)) return false;
        s.PlacedSize = size;
        bool fits = At(place, size, _screen, out at);
        s.Squeezed = !fits;
        return fits;
    }

    /// <summary>
    /// The window as drawn: its place from now on, unless the screen just changed, the window still takes its size, or the
    /// screen is too small for its place (until the player moves it there: then that is its place).
    /// </summary>
    public void Note(string key, Vector2 pos, Vector2 size, bool mouseDown, long nowMs)
    {
        if (!_shown.TryGetValue(key, out Shown? s)) return;
        bool dragged = mouseDown && s.LastSize.X > 0f && Vector2.DistanceSquared(pos, s.LastPos) > 0.25f;
        (s.LastPos, s.LastSize) = (pos, size);
        if (_screenChanged || _screen.X < 50f || _screen.Y < 50f) return;
        if (s.Squeezed && !dragged) return;
        s.Squeezed = false;
        if (Settling(s, nowMs) && _places.ContainsKey(key)) return;
        string now = Of(pos, size, _screen);
        if (_places.TryGetValue(key, out string? old) && old == now) return;
        _places[key] = now;
        _moved.Add(key);
        if (_dirtyAtMs < 0) _dirtyAtMs = nowMs;
    }

    private static bool Settling(Shown s, long nowMs) => !s.Touched && nowMs - s.OpenedAtMs < SettleMs;

    /// <summary>The place of a window: "tl", "tr", "bl" or "br", and the gap to that corner.</summary>
    internal static string Of(Vector2 pos, Vector2 size, Vector2 display)
    {
        bool right = pos.X + size.X / 2f > display.X / 2f, bottom = pos.Y + size.Y / 2f > display.Y / 2f;
        float dx = right ? display.X - (pos.X + size.X) : pos.X, dy = bottom ? display.Y - (pos.Y + size.Y) : pos.Y;
        return string.Format(CultureInfo.InvariantCulture, "{0}{1},{2:0},{3:0}", bottom ? "b" : "t", right ? "r" : "l", dx, dy);
    }

    /// <summary>Where a window of that size sits for the place. False: it doesn't fit the screen there, or the text isn't a place.</summary>
    internal static bool At(string place, Vector2 size, Vector2 display, out Vector2 at)
    {
        at = default;
        string[] p = place.Split(',');
        if (p.Length != 3 || p[0].Length != 2
            || !float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float dx)
            || !float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float dy)) return false;
        at = new Vector2(p[0][1] == 'r' ? display.X - size.X - dx : dx, p[0][0] == 'b' ? display.Y - size.Y - dy : dy);
        return at.X >= -2f && at.Y >= -2f && at.X + size.X <= display.X + 2f && at.Y + size.Y <= display.Y + 2f;
    }

    private static Dictionary<string, string> Load()
    {
        var places = new Dictionary<string, string>();
        try
        {
            if (File.Exists(PlacesFile))
                foreach (string line in File.ReadAllLines(PlacesFile))
                {
                    int eq = line.LastIndexOf('=');
                    if (eq > 0) places[line[..eq]] = line[(eq + 1)..].Trim();
                }
        }
        catch { }   // no places: windows open where they always did
        return places;
    }

    /// <summary>After the frame's windows: saves what moved, two seconds after it began to.</summary>
    public void SaveIfDue(long nowMs)
    {
        if (_dirtyAtMs < 0 || nowMs - _dirtyAtMs < SaveAfterMs) return;
        _dirtyAtMs = -1;
        try
        {
            // the file as it is now with what this client moved: another client's windows keep what it saved
            Dictionary<string, string> all = Load();
            foreach (string key in _moved) all[key] = _places[key];
            Directory.CreateDirectory(Path.GetDirectoryName(PlacesFile)!);
            string tmp = PlacesFile + ".tmp";
            File.WriteAllLines(tmp, all.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value));
            File.Move(tmp, PlacesFile, true);
            _moved.Clear();
        }
        catch { }   // next change tries again
    }
}
