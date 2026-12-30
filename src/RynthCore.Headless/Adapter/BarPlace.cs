using System.Numerics;

namespace RynthCore.Headless.Adapter;

/// <summary>
/// Where the "Rynth" button bar sits, kept with the windows' places (WindowPlaces) so it is where the player left it at the
/// next login. What is kept is the grip, the bar's left end: the bar gets wider as plugins load and narrower when it is
/// folded, and neither moves it. A bar that would reach over the edge of the screen is pushed back on it; that isn't saved.
/// No ImGui in here; rynth-host's plugin thread only.
/// </summary>
internal sealed class BarPlace
{
    private const string Key = "bar";   // no plugin window has it: theirs name the plugin and the surface
    private static readonly Vector2 Grip = new(20f, 20f);

    private readonly WindowPlaces _places;
    private Vector2 _pos, _size;
    private bool _placed = true, _told;   // put where it is by us, not the player / in this frame
    private Vector2? _home;

    public BarPlace(WindowPlaces places) => _places = places;

    /// <summary>
    /// "/rynth bar": back to <paramref name="at"/> from the next frame on, and that is its place now. A client's own windows
    /// can lie over the bar's grip, and then the player can't drag it out.
    /// </summary>
    public void Bring(Vector2 at) => _home = at;

    /// <summary>Before the bar draws: where it has to go, or null to stay where it is.</summary>
    public Vector2? Next(Vector2 display, bool mouseDown, long nowMs)
    {
        _told = false;
        bool move = _places.Put(Key, Grip, mouseDown, nowMs, out Vector2 at);
        if (_home is { } home)
        {
            _home = null;
            (_placed, _told) = (false, true);
            return Vector2.Max(Vector2.Zero, Vector2.Min(home, display - _size));
        }
        if (move) _placed = _told = true;
        else at = _pos;
        if (_size.X <= 0f || display.X < 50f || display.Y < 50f) return move ? at : null;
        Vector2 fit = Vector2.Max(Vector2.Zero, Vector2.Min(at, display - _size));
        if (Vector2.DistanceSquared(fit, at) <= 0.25f) return move ? at : null;
        _placed = _told = true;
        return fit;
    }

    /// <summary>The bar as drawn. Only a drag changes the place it has: put on a smaller screen, it goes back when that grows.</summary>
    public void Drawn(Vector2 pos, Vector2 size, bool mouseDown, long nowMs)
    {
        if (mouseDown && !_told && _size.X > 0f && Vector2.DistanceSquared(pos, _pos) > 0.25f) _placed = false;
        (_pos, _size) = (pos, size);
        if (!_placed) _places.Note(Key, pos, Grip, mouseDown, nowMs);
    }
}
