// =============================================================================
//  RynthCore.Engine - D3D9/GameViewFit.cs
//  Puts AC's 3D view back to the full frame when a character's saved screen
//  layout keeps it smaller (the 800x600 corner after another client went full
//  screen). The rules are in GameViewFitPolicy.
// =============================================================================

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.ImGuiBackend;
using RynthCore.Engine.Plugins;

namespace RynthCore.Engine.D3D9;

/// <summary>
/// Sampled twice a second from EndScene (AC's main thread). When AC's 3D view stays smaller than
/// the back buffer, writes a one-line layout (<c>&lt;SBOX&gt;</c> at the frame's size) to AC's
/// preferences folder and runs AC's own <c>@loadui</c> on it: AC resizes the view the way its
/// layout files always have, every panel keeps its place, and the fitted size is what the
/// character saves from then on. Off with "FitGameViewToWindow": false in engine.json.
/// </summary>
internal static class GameViewFit
{
    // AC's UserPreferences.ini path: a PStringBase<char>, so the global holds the text pointer.
    // @loadui reads <name>.txt from that file's folder (gmGamePlayUI::CreateScreenLayoutPath).
    private const int PrefsPathGlobal = 0x00838188;
    private const long SampleMs = 500;

    private static readonly GameViewFitPolicy.State State = new();
    private static long _nextSampleMs;
    private static bool _loggedFailure;
    private static bool _awaitingResult;   // a fit ran: log the size the view comes back at

    /// <summary>EndScene, after the 3D view's viewport was captured. AC's main thread.</summary>
    public static void Tick(IntPtr pDevice)
    {
        long now = Environment.TickCount64;
        if (now < _nextSampleMs) return;
        _nextSampleMs = now + SampleMs;

        try
        {
            bool inWorld = EngineSettings.FitGameViewToWindow
                && LoginLifecycleHooks.HasObservedLoginComplete
                && UiFlowHooks.InWorldOrUnknown
                && !UiFlowHooks.ClientCleanupStarted;
            bool busy = TeleportStateHooks.IsPortaling || PlayerLifecycleLog.InWorldTransition;

            int viewX = 0, viewY = 0, viewW = 0, viewH = 0, frameW = 0, frameH = 0;
            bool measured = inWorld && !busy
                && DX9Backend.TryGetSceneViewport(out viewX, out viewY, out viewW, out viewH)
                && DX9Backend.TryGetBackBufferSize(pDevice, out frameW, out frameH);
            bool isShort = measured && GameViewFitPolicy.IsShort(viewX, viewY, viewW, viewH, frameW, frameH);

            if (_awaitingResult && measured && !isShort)
            {
                _awaitingResult = false;
                RynthLog.Info($"GameViewFit: AC's 3D view is now {viewW}x{viewH} in the {frameW}x{frameH} frame.");
            }

            // No measurement in the world (no viewport yet): say nothing about full or short.
            if (inWorld && !busy && !measured) return;

            switch (GameViewFitPolicy.Next(State, now, inWorld, busy, isShort, frameW, frameH))
            {
                case GameViewFitPolicy.Step.Fit:
                    Fit(viewW, viewH, frameW, frameH);
                    break;
                case GameViewFitPolicy.Step.PlayersLayout:
                    RynthLog.Info($"GameViewFit: AC's 3D view went to {viewW}x{viewH} in the {frameW}x{frameH} frame after it was full " +
                                  "(or after the player's own @loadui): the player's layout, left alone.");
                    break;
                case GameViewFitPolicy.Step.GiveUp:
                    RynthLog.Warn($"GameViewFit: AC's 3D view is still {viewW}x{viewH} in a {frameW}x{frameH} frame " +
                                  $"after {GameViewFitPolicy.MaxTries} tries; left alone until the next login " +
                                  $"('{GameViewFitPolicy.Command}' tries again by hand).");
                    break;
            }
        }
        catch (Exception ex)
        {
            if (_loggedFailure) return;
            _loggedFailure = true;
            RynthLog.Warn($"GameViewFit: {ex.GetType().Name}: {ex.Message} (logged once)");
        }
    }

    /// <summary>Outgoing chat (AC's main thread): the player's own @loadui makes the next view size theirs.</summary>
    public static void OnOutgoingChat(string? line)
    {
        if (!GameViewFitPolicy.IsPlayerLayoutLoad(line)) return;
        GameViewFitPolicy.PlayerLoadedLayout(State);
        RynthLog.Info("GameViewFit: the player loaded their own screen layout; its 3D view size is left alone.");
    }

    private static void Fit(int viewW, int viewH, int frameW, int frameH)
    {
        string folder = LayoutFolder(out string from);
        string path = Path.Combine(folder, GameViewFitPolicy.LayoutName + ".txt");
        AtomicFile.WriteAllText(path, GameViewFitPolicy.LayoutText(frameW, frameH), Encoding.ASCII);
        bool sent = ChatCallbackHooks.TryDispatchDirect(GameViewFitPolicy.Command);
        _awaitingResult = sent;
        RynthLog.Info($"GameViewFit: AC's 3D view was {viewW}x{viewH} in a {frameW}x{frameH} frame; wrote {path} " +
                      $"({from}) and ran '{GameViewFitPolicy.Command}': {(sent ? "sent" : "NOT sent")} " +
                      $"(try {State.Tries} of {GameViewFitPolicy.MaxTries}).");
    }

    /// <summary>The folder AC's @loadui reads: its UserPreferences.ini's, else Documents\Asheron's Call.</summary>
    private static string LayoutFolder(out string from)
    {
        try
        {
            IntPtr slot = new(PrefsPathGlobal);
            if (MemoryProbe.IsReadable(slot, IntPtr.Size))
            {
                IntPtr text = Marshal.ReadIntPtr(slot);
                if (text != IntPtr.Zero && MemoryProbe.IsReadable(text, 4))
                {
                    string? prefs = Marshal.PtrToStringAnsi(text);
                    if (!string.IsNullOrWhiteSpace(prefs) && prefs.Length < 520)
                    {
                        string? dir = Path.GetDirectoryName(prefs);
                        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                        {
                            from = "AC's preferences folder";
                            return dir;
                        }
                    }
                }
            }
        }
        catch
        {
            // fall through to the usual folder
        }

        from = "Documents";
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Asheron's Call");
    }
}
