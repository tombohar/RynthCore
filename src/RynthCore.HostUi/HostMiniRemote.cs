// ============================================================================
//  RynthCore.HostUi - HostMiniRemote.cs
//  The Mini Remote in rynth-host: a window of its own, moved and sized like any
//  panel (the Inventory's Mini Remote button, the bar and /rc miniremote open
//  it), with RynthAi's Mini Remote in it. The plugin draws it through
//  RenderEmbed("miniremote-window"), as it does in the engine's Mini Remote
//  window with RynthAi loaded, and the window fits itself to what the plugin
//  asks for (another tab, bigger boxes); a resize by hand holds until then.
//  Not the engine window's sections rail or its own item grid: without RynthAi
//  it says so. Until 2026-12-22 the title opened the "isn't in RynthHost yet"
//  stand-in, while RynthAi's dashboard showed the remote in its drawer.
// ============================================================================

using System;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.Plugins;

namespace RynthCore.Engine.ImGuiBackend.Panels
{
    internal sealed class HostMiniRemoteFace : IImGuiPanel
    {
        private static ReadOnlySpan<byte> Surface => "miniremote-window\0"u8;

        private Vector2 _lastWant, _requested;
        private bool _off;   // the plugin's embed failed: say so instead of calling it every frame

        /// <summary>Registers the window under the engine's title, before the dashboard's stand-ins.</summary>
        public static void Register() =>
            ImGuiPanelHost.Register(MiniRemoteFace.Title,
                new PanelSpec(new Vector2(184, 150), new Vector2(110, 96), EdgeToEdge: true, GripInBody: true),
                () => new HostMiniRemoteFace());

        public void Draw()
        {
            Vector2 avail = ImGui.GetContentRegionAvail();
            float w = Math.Max(1f, avail.X), haveH = Math.Max(1f, avail.Y);
            int result = PluginManager.EmbedFailed;
            Vector2 want = Vector2.Zero;
            if (!_off)
            {
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                bool open = ImGui.BeginChild("##hmr_rynthai", new Vector2(w, 0), ImGuiChildFlags.AutoResizeY,
                    ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar);
                ImGui.PopStyleVar();
                try
                {
                    if (open)
                    {
                        // The plugin's widgets use the default UI font, as in the engine's window.
                        ImGui.PushFont(ImGuiFonts.Get(UiFont.Ui11));
                        try { result = PluginManager.RenderEmbed("RynthAi", Surface, new Vector2(w, haveH), out want); }
                        finally { ImGui.PopFont(); }
                    }
                    else result = PluginManager.EmbedDrawn;   // clipped this frame: nothing to draw, keep the size
                }
                finally { ImGui.EndChild(); }
                if (result == PluginManager.EmbedFailed) _off = true;
            }

            if (result != PluginManager.EmbedDrawn)
            {
                _lastWant = Vector2.Zero;
                ImGui.PushTextWrapPos(0f);
                ImGui.TextColored(ImGui.ColorConvertU32ToFloat4(RynthTheme.TextMuted), result switch
                {
                    PluginManager.EmbedNotReady => "Waiting for RynthAi...",
                    PluginManager.EmbedNoPlugin => "The Mini Remote is RynthAi's, and RynthAi isn't running.",
                    _ => "RynthAi's Mini Remote failed to draw here (see rynth-host.log).",
                });
                ImGui.PopTextWrapPos();
                return;
            }

            if (want.X > 0 && want.Y > 0 && Vector2.DistanceSquared(want, _lastWant) > 1f)
            {
                _lastWant = want;
                // + the grip's reach, so the plugin's last row isn't under the resize grip.
                Fit(new Vector2(want.X, want.Y + FaceKit.GripOverlap()), w, haveH);
            }
        }

        /// <summary>Sizes the window so its body becomes <paramref name="wantPx"/>; never taller than the screen.</summary>
        private void Fit(Vector2 wantPx, float haveW, float haveH)
        {
            float place = ImGuiPanelHost.PlacementScale();
            float extraW = ImGui.GetWindowWidth() - haveW;    // anything around the body
            float extraH = ImGui.GetWindowHeight() - haveH;
            var size = new Vector2(MathF.Ceiling((wantPx.X + extraW) / place), MathF.Ceiling((wantPx.Y + extraH) / place));
            float screenH = ImGui.GetIO().DisplaySize.Y / place;
            if (screenH > 1) size.Y = MathF.Min(size.Y, screenH - 8);
            if (Vector2.DistanceSquared(size, _requested) < 1f) return;
            _requested = size;
            ImGuiPanelHost.RequestSize(MiniRemoteFace.Title, size);
        }
    }
}
