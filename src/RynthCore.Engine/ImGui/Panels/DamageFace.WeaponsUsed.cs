// ============================================================================
//  RynthCore.Engine - ImGui/Panels/DamageFace.WeaponsUsed.cs
//  The "weapons used" drawer under a monster row of the Damage list's Full view
//  (2026-12-11, fitted to the PC's Full rows 2026-12-13): a caret before the name opens it; it lists the
//  weapons used against that monster (its kinds added up) with hit % (hits /
//  misses) and seconds per kill, best first, up to WeaponUseMaxLines.
//
//  Data on demand (UI/Data/DamageWeaponUse.cs): the open rows' names go to
//  DamageSource.SetWeaponUseRows, which hands them to RynthAi; only those rows
//  carry "wuse". Open rows are keyed by the row's name (the plugin's one row
//  per name), so they stay open across refreshes, re-sorting and the row's
//  wcid changing to the kind with the most kills. Session only.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.UI.Data;
using static RynthCore.Engine.UI.Data.MonsterColumns;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed partial class DamageFace
{
    private readonly HashSet<string> _weaponUseOpen = new(StringComparer.OrdinalIgnoreCase);
    private const float WeaponUseHeadH = 20, WeaponUseLineH = 18, WeaponUseCaretW = 22, WeaponUseCaretH = 20;
    private const int WeaponUseMaxLines = 8;

    /// <summary>One drawer line's text, built with the row's other strings (once per snapshot).</summary>
    private readonly record struct WeaponUseLine(string Weapon, string Hit, string Counts, string Sec, bool Timed);

    private bool WeaponUseOpen(DamageRow r) => !r.IsDefault && _weaponUseOpen.Contains(r.Name);

    private void ToggleWeaponUse(DamageRow r)
    {
        if (r.IsDefault || r.Name.Length == 0) return;
        if (!_weaponUseOpen.Remove(r.Name)) _weaponUseOpen.Add(r.Name);
        UiSources.Damage.SetWeaponUseRows(_weaponUseOpen);
    }

    /// <summary>The drawer's lines and the message shown instead when there are none.</summary>
    private static void BuildWeaponUse(DamageRow r, DamageView view, RowText t)
    {
        List<DamageWeaponUse>? uses = r.WeaponUses;
        if (uses == null)
        {
            t.WeaponUseNote = view.WeaponUseSupported ? "Loading…" : "Update RynthAi to see the weapons used here.";
            return;
        }
        if (uses.Count == 0)
        {
            t.WeaponUseNote = "No attacks recorded on it yet.";
            return;
        }
        int n = Math.Min(uses.Count, WeaponUseMaxLines);
        t.WeaponUses = new WeaponUseLine[n];
        for (int i = 0; i < n; i++)
        {
            DamageWeaponUse u = uses[i];
            t.WeaponUses[i] = new WeaponUseLine(u.Name, u.HitText, u.CountText, u.SecText, u.Sec > 0);
        }
        if (uses.Count > n)
            t.WeaponUseNote = "+" + (uses.Count - n) + " more: click the name for Monster Detail.";
    }

    /// <summary>Height of the open drawer under the row (0 when closed).</summary>
    private float WeaponUseHeight(DamageRow r, RowText t)
    {
        if (!WeaponUseOpen(r)) return 0;
        int lines = t.WeaponUses.Length + (t.WeaponUseNote.Length > 0 ? 1 : 0);
        return WeaponUseHeadH + Math.Max(1, lines) * WeaponUseLineH + 4;
    }

    /// <summary>The caret at the start of the name cell.</summary>
    private void WeaponUseCaret(DamageRow r, Vector2 at)
    {
        bool open = WeaponUseOpen(r);
        if (IconButton("##wuse", open ? PhosphorIcons.CaretDown : PhosphorIcons.CaretRight, at,
                new Vector2(WeaponUseCaretW - 4, WeaponUseCaretH), open ? Teal : InheritedText, 0, 0))
            ToggleWeaponUse(r);
        SafeImGui.SetItemTooltip(open
            ? "Hide the weapons used."
            : "Weapons used against " + r.Name + ": hit % (hits/misses) and seconds per kill, best first.");
    }

    /// <summary>The open drawer, from <paramref name="top"/> (under the row), the row's width.</summary>
    private void DrawWeaponUse(RowText t, Vector2 rowPos, float top, float height)
    {
        if (height <= 0) return;
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        var min = new Vector2(rowPos.X, top);
        var max = new Vector2(rowPos.X + TableW, top + height);
        dl.AddRectFilled(min, max, DefaultFill);
        dl.AddLine(new Vector2(min.X, max.Y - 1), new Vector2(max.X, max.Y - 1), HeadLine);
        dl.PushClipRect(min, max, true);
        ImFontPtr font = ImGuiFonts.Get(UiFont.Ui11);
        ImGuiNET.ImGui.PushFont(font);
        float fs = font.FontSize;
        float x0 = rowPos.X + ColX[ColMonster] + WeaponUseCaretW;
        float nameW = Math.Max(160, ColD[ColMonster] - WeaponUseCaretW + 40);
        float xHit = x0 + nameW, xCounts = xHit + 56, xSec = xCounts + 96;
        float y = top + 2;
        dl.AddText(font, fs, new Vector2(x0, y), Teal, "Weapons used");
        dl.AddText(font, fs, new Vector2(xHit, y), InheritedText, "Hit %");
        dl.AddText(font, fs, new Vector2(xCounts, y), InheritedText, "Hits/misses");
        dl.AddText(font, fs, new Vector2(xSec, y), InheritedText, "Sec/kill");
        y += WeaponUseHeadH;
        foreach (WeaponUseLine u in t.WeaponUses)
        {
            dl.AddText(font, fs, new Vector2(x0, y), FullText, Fit(u.Weapon, nameW - 8));
            dl.AddText(font, fs, new Vector2(xHit, y), FullText, u.Hit);
            dl.AddText(font, fs, new Vector2(xCounts, y), InheritedText, u.Counts);
            dl.AddText(font, fs, new Vector2(xSec, y), u.Timed ? FullText : InheritedText, u.Sec);
            y += WeaponUseLineH;
        }
        if (t.WeaponUseNote.Length > 0)
            dl.AddText(font, fs, new Vector2(x0, y), InheritedText, t.WeaponUseNote);
        ImGuiNET.ImGui.PopFont();
        dl.PopClipRect();
    }
}
