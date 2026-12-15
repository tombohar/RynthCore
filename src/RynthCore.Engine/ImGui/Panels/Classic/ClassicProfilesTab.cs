// ============================================================================
//  RynthCore.Engine - ImGui/Panels/Classic/ClassicProfilesTab.cs
//  The Classic look's Profiles tab (2026-12-11 rebuild). The layout is the old
//  VTank-style one, as OpenAC MossTank lays it out: one row per kind of file,
//  each a switch (or a label), the file picker, then that file's buttons, and
//  a status line under them. Only the layout was taken (MossTank's markup is
//  GPL: nothing of it was copied); every control is RynthAi's own, in the
//  Rynth colours:
//
//    Settings profile   the picker (every RynthAi setting is saved in it)
//    Navigation         on/off, the route, Route (the Route tab), Nav panel
//    Looting            on/off, the loot profile, Edit (the Loot Editor on it)
//    Meta               on/off, the meta, Meta (the Meta tab)
//    Buffing            on/off, the buff profile, Spells (RynthAi's Spells)
//    status             what the bot is doing, the meta state
//
//  A pick goes through RynthAiCommands.SelectProfile with the dashboard's
//  kinds (0 route, 1 loot, 2 meta, 3 settings, 4 buffs), saved by RynthAi.
//  MossTank's CopyTo, Clear profile and Mine only are left out: RynthAi has no
//  such feature (a new loot profile is made in the Loot Editor). Clearing a
//  route stays on the Nav panel, which can undo it. AC's render thread only.
// ============================================================================

using System;
using System.Numerics;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using RynthCore.Engine.UI.Panels;
using static RynthCore.Engine.ImGuiBackend.Panels.Classic.ClassicKit;

namespace RynthCore.Engine.ImGuiBackend.Panels.Classic;

internal sealed class ClassicProfilesTab : IClassicTab
{
    public string Name => "Profiles";

    private const float RowH = 24, SwitchW = 150, PickW = 180, Gap = 8, BtnW = 64, Btn2W = 96, BtnH = 20;

    public void Shown() { }

    public void Hidden() { }

    public float Draw(ClassicContext ctx, Vector2 o, float w)
    {
        RynthAiSnapshot raw = ctx.Raw;
        RynthAiView? view = ctx.View;
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        float rh = Px(RowH), y = o.Y + Px(2);
        // The picker takes what's left when the window is narrow (text size); never less than 100.
        float buttonsW = Px(BtnW + Gap + Btn2W);
        float pickW = Math.Max(Px(100), Math.Min(Px(PickW), w - Px(SwitchW + Gap) - buttonsW - Px(Gap)));
        float px = o.X + Px(SwitchW + Gap), bx = px + pickW + Px(Gap), b2x = bx + Px(BtnW + Gap);

        // ── Settings profile ──
        TextMid(dl, o.X + Px(3), y, rh, "Settings profile", Text);
        Picker(ctx, "##cp_set", view?.ProfileText ?? raw.SelectedProfile, raw.Profiles, raw.SelectedProfileIdx, 3,
            new Vector2(px, y), pickW, rh, "The settings profile: every RynthAi setting (ranges, switches, the Advanced tab) is saved in it.");
        y += rh;

        // ── Navigation ──
        Switch("##cp_navon", "Navigation", raw.NavigationEnabled, 2, new Vector2(o.X, y), rh);
        Picker(ctx, "##cp_nav", view?.NavText ?? "None", raw.NavProfiles, raw.SelectedNavIdx, 0,
            new Vector2(px, y), pickW, rh, "The nav route RynthAi walks (Route tab).");
        float by = y + (rh - Px(BtnH)) * 0.5f;
        if (Button("##cp_routetab", "Route", new Vector2(bx, by), Px(BtnW), ButtonColor.Blue, true, BtnH))
            ctx.OpenTab?.Invoke(7);
        SafeImGui.SetItemTooltip("The Route tab: the route's points and the Add buttons.");
        if (Button("##cp_navpanel", "Nav panel", new Vector2(b2x, by), Px(Btn2W), ButtonColor.Blue, true, BtnH))
            PanelRouter.Toggle("Nav");
        SafeImGui.SetItemTooltip("The Nav panel: Save as, clearing a route (with undo), follow, patrol and hunt.");
        y += rh;

        // ── Looting ──
        Switch("##cp_looton", "Looting", raw.LootingEnabled, 3, new Vector2(o.X, y), rh);
        int lootIdx = LootProfilePick.Index(raw.LootProfiles, raw.CurrentLootPath, raw.SelectedLootIdx);
        Picker(ctx, "##cp_loot", view?.LootText ?? "None", raw.LootProfiles, lootIdx, 1,
            new Vector2(px, y), pickW, rh, "The loot profile RynthAi loots with.");
        by = y + (rh - Px(BtnH)) * 0.5f;
        bool hasLoot = !string.IsNullOrEmpty(raw.CurrentLootPath);
        if (Button("##cp_lootedit", "Edit", new Vector2(bx, by), Px(BtnW), ButtonColor.Blue, hasLoot, BtnH))
            LootEditorFace.ToggleFor(raw.CurrentLootPath);
        SafeImGui.SetItemTooltip(hasLoot ? "The Loot Editor on this loot profile (its New button makes a new profile)." : "Pick a loot profile first.");
        y += rh;

        // ── Meta ──
        Switch("##cp_metaon", "Meta", raw.MetaEnabled, 4, new Vector2(o.X, y), rh);
        Picker(ctx, "##cp_meta", view?.MetaText ?? "None", raw.MetaProfiles, raw.SelectedMetaIdx, 2,
            new Vector2(px, y), pickW, rh, "The meta RynthAi runs (Meta tab).");
        by = y + (rh - Px(BtnH)) * 0.5f;
        if (Button("##cp_metatab", "Meta", new Vector2(bx, by), Px(BtnW), ButtonColor.Blue, true, BtnH))
            ctx.OpenTab?.Invoke(8);
        SafeImGui.SetItemTooltip("The Meta tab: the rules, the current state, Save As.");
        y += rh;

        // ── Buffing ──
        Switch("##cp_buffon", "Buffing", raw.BuffingEnabled, 1, new Vector2(o.X, y), rh);
        Picker(ctx, "##cp_buff", view?.BuffText ?? "Built-in", raw.BuffProfiles, raw.SelectedBuffIdx, 4,
            new Vector2(px, y), pickW, rh, "The buff profile: which spells RynthAi keeps on you (Buffs tab).");
        by = y + (rh - Px(BtnH)) * 0.5f;
        if (Button("##cp_spells", "Spells", new Vector2(bx, by), Px(BtnW), ButtonColor.Blue, true, BtnH))
            RynthAiCommands.ApplyRemoteCommand("spells", "toggle");
        SafeImGui.SetItemTooltip("RynthAi Spells: browse the spell list and build buff profiles.");
        y += rh + Px(4);

        // ── Status ──
        float sh = Px(16);
        string doing = view?.BotActivityText ?? "Idle";
        string state = view?.MetaStateText ?? "Default";
        TextMid(dl, o.X + Px(3), y, sh, "Doing", Dim, 10);
        float dx = o.X + Px(3) + Measure("Doing", 10).X + Px(6);
        TextClip(dl, dx, y, sh, px - Px(8), doing, raw.MacroRunning ? Gold : Dim, 10);
        TextMid(dl, px, y, sh, "Meta state", Dim, 10);
        TextClip(dl, px + Measure("Meta state", 10).X + Px(6), y, sh, o.X + w, state, Text, 10);
        y += sh;
        return y - o.Y;
    }

    /// <summary>A subsystem's on/off light with its name (RynthAi's dashboard toggles: 1 buff, 2 nav, 3 loot, 4 meta).</summary>
    private static void Switch(string id, string label, bool on, int subsystem, Vector2 pos, float rh)
    {
        float gh = Px(18);
        if (Gem(id, label, new Vector2(pos.X, pos.Y + (rh - gh) * 0.5f), Px(SwitchW), on))
            RynthAiCommands.SetSubsystemEnabled(subsystem, !on);
        SafeImGui.SetItemTooltip(on ? label + " on. Click to turn it off." : label + " off. Click to turn it on.");
    }

    private static void Picker(ClassicContext ctx, string id, string shown, string[] items, int selected, int kind,
        Vector2 pos, float w, float rh, string tip)
    {
        var ddPos = new Vector2(pos.X, pos.Y + (rh - Px(19)) * 0.5f);
        if (Dropdown(id, string.IsNullOrEmpty(shown) ? "None" : shown, ddPos, w, false) && items.Length > 0)
            ctx.Popup.Open(ddPos + new Vector2(0, Px(19)), Math.Max(w, Px(200)), items, Math.Clamp(selected, 0, items.Length - 1),
                i => RynthAiCommands.SelectProfile(kind, i));
        SafeImGui.SetItemTooltip(items.Length == 0 ? tip + "\nNothing to pick yet." : tip);
    }
}
