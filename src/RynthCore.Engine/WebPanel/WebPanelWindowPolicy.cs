using System;
namespace RynthCore.Engine.WebPanel;

internal readonly record struct PanelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>Panel placement as fractions (0..1) of the game client rect.</summary>
internal readonly record struct PanelFractions(double X, double Y, double W, double H);

/// <summary>Pure visibility and layout rules for the web panel window. No Win32.</summary>
internal static class WebPanelWindowPolicy
{
    public const int DefaultPercent = 88, MinPercent = 30, MaxPercent = 100, MinWidthPx = 480, MinHeightPx = 320;

    /// <summary>
    /// false when closed, the game is gone, iconic or invisible; otherwise true. The foreground window does
    /// not count: the panel stays over the game while the player clicks the game or another program, and the
    /// z-order (directly above the game) keeps it under any window brought over the game.
    /// </summary>
    public static bool Visible(bool open, bool gameAlive, bool gameIconic, bool gameVisible)
        => open && gameAlive && !gameIconic && gameVisible;

    /// <summary>
    /// Whether the panel may open over the game. Not over exclusive full screen: the panel takes the
    /// foreground, Windows minimises the game, and the panel (shown only over a shown game) hides with it,
    /// so the player is left on the desktop with nothing (report R-20261205-041513-c60e).
    /// </summary>
    public static bool CanShowOverGame(bool gameExclusiveFullscreen) => !gameExclusiveFullscreen;

    /// <summary>The failures a FallbackToBrowser open may send to the system browser (before any navigation).</summary>
    public static bool BrowserFallbackFor(Plugins.WebPanelCode code)
        => code is Plugins.WebPanelCode.RuntimeMissing or Plugins.WebPanelCode.CreateFailed or Plugins.WebPanelCode.FullScreen;

    /// <summary>The chat line after a failure that fell back to the browser (<paramref name="opened"/>: it opened).</summary>
    public static string FallbackChat(Plugins.WebPanelCode code, bool opened)
    {
        if (code == Plugins.WebPanelCode.FullScreen)
            return opened
                ? "[RynthCore] Asheron's Call is in full screen, where the in-game browser can't show, so the page opened in your web browser. "
                  + "To keep pages inside the game, play windowed: turn full screen off in AC's options, then Settings > Game Client > Borderless Windowed fills the screen."
                : "[RynthCore] Asheron's Call is in full screen, where the in-game browser can't show, and your web browser did not open. "
                  + "Play windowed (turn full screen off in AC's options) to use it.";
        string why = code == Plugins.WebPanelCode.RuntimeMissing ? "WebView2 runtime not installed" : "it failed to start";
        return opened
            ? "[RynthCore] The in-game browser could not start (" + why + "); opened the page in your web browser."
            : "[RynthCore] The in-game browser could not start (" + why + "), and your web browser did not open.";
    }

    /// <summary>The chat line when a full screen open has no browser fallback to take.</summary>
    public const string FullScreenNoFallbackChat =
        "[RynthCore] Asheron's Call is in full screen, where the in-game browser can't show. Play windowed (turn full screen off in AC's options) to use it.";

    /// <summary>Centered fractions for a size in percent of the client; 0 means the default (88).</summary>
    public static PanelFractions Default(int widthPercent, int heightPercent)
    {
        double w = Pct(widthPercent) / 100.0;
        double h = Pct(heightPercent) / 100.0;
        return new PanelFractions((1 - w) / 2, (1 - h) / 2, w, h);
    }

    private static int Pct(int p) => p == 0 ? DefaultPercent : Math.Clamp(p, MinPercent, MaxPercent);

    /// <summary>Screen rect for the fractions: at least 480x320 (or the whole client if smaller), never outside the client.</summary>
    public static PanelRect Place(PanelRect gameClientScreen, PanelFractions f)
    {
        int cw = Math.Max(0, gameClientScreen.Width);
        int ch = Math.Max(0, gameClientScreen.Height);
        int w = Math.Clamp((int)Math.Round(Clamp01(f.W) * cw), Math.Min(MinWidthPx, cw), cw);
        int h = Math.Clamp((int)Math.Round(Clamp01(f.H) * ch), Math.Min(MinHeightPx, ch), ch);
        int x = Math.Clamp((int)Math.Round(Clamp01(f.X) * cw), 0, cw - w);
        int y = Math.Clamp((int)Math.Round(Clamp01(f.Y) * ch), 0, ch - h);
        int left = gameClientScreen.Left + x;
        int top = gameClientScreen.Top + y;
        return new PanelRect(left, top, left + w, top + h);
    }

    /// <summary>Fractions of the client for a panel rect the user dragged or resized, clamped to 0..1.</summary>
    public static PanelFractions FromUserRect(PanelRect gameClientScreen, PanelRect panelScreen)
    {
        int cw = gameClientScreen.Width, ch = gameClientScreen.Height;
        if (cw <= 0 || ch <= 0) return Default(0, 0);
        double w = Clamp01((double)panelScreen.Width / cw);
        double h = Clamp01((double)panelScreen.Height / ch);
        double x = Math.Clamp((double)(panelScreen.Left - gameClientScreen.Left) / cw, 0, 1 - w);
        double y = Math.Clamp((double)(panelScreen.Top - gameClientScreen.Top) / ch, 0, 1 - h);
        return new PanelFractions(x, y, w, h);
    }

    private static double Clamp01(double v) => double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 1);
}
