# RynthAi dashboard: the Classic look becomes the classic tabbed layout

Branch `feature/classic-vtank-layout`, from the live PC engine `5917ea4e`. Engine only; RynthAi
is unchanged. The Modern dashboard (RynthAi's own window) is untouched.

Tom 2026-12-05: replace the Classic look with something closer to the classic bot window "for
anyone who doesn't have the desire to learn the new". From his screenshot of that window's
main page: "I'm ok with using Rynth colors and fonts. I just want the layout the same."

Our own code and drawing; only the layout follows the familiar one. Nothing was taken from the
other program's files.

## What

- **The window is a wide, short strip** with a row of text tabs on top. Modern, minimize and
  close sit at the right end of the tab row; the space between drags the window, and
  right-clicking it opens the size menu. The old gold title bar and frame are gone.
- **Rynth's colours and fonts.** `ClassicKit` draws everything flat from `RynthTheme`: round
  toggle lights in the accent colour, flat buttons, drop-downs and number boxes, text tabs.
  The client's retail pictures (`RetailSprites`) are no longer used, except for the spell
  icons on the Buffs tab.
- **Tabs**, in the familiar order: Options, Profiles, Vitals, Monsters, Items, Consumables,
  Buffs, Route, Meta. **Advanced Options** (a light on Options) adds Loot and Advanced (the old
  Tuning: every setting).
  - **Options**: eight rows in six columns. Ranges, with each label over its box. Force Buff and
    Cancel Force Buff, then the five systems. Autostack, Autocram and the two Dispels, then
    Auto Fellow Mgmt and M. Charges When Off. The Boost/Loot/Idle switches, then Don't Shoot at
    Walls (RynthAi's Enable Raycasting). The pet settings. Advanced Options and Run Macro.
    Column widths come from the labels, so nothing is cut off, and the window is sized to them.
    RynthAi has no **Fastcast Buffs** or **Fallback Debuffs if Blocked**: they keep their places,
    dark and not clickable, with a tooltip saying so.
  - **Profiles**: the settings, buff, loot, route and meta pickers, plus what the bot is doing.
  - **Vitals**: the recharge meters (drag a trigger), and the potion and kit switches and numbers.
  - **Items** / **Consumables**: the old Gear tab split in two (weapons and shields; consumables
    and mana tapping).
  - Monsters, Buffs, Route, Meta, Loot and Advanced are the old tabs in the new style.
- The old Main tab asked for an "Auto Cram" row the schema doesn't have, so Autocram never
  showed. It is now "Enable Autocram", greyed out while RynthSort's auto-sort is on.
- **Saved state** (`rynthai_avalonia.cache`): line 15 now holds the open tab's key ("options").
  An old number maps from the old eight tabs. Line 16 is advanced|basic. RynthAi only reads
  line 14.
- `/rc dashboard tab <options|profiles|vitals|monsters|items|consumables|buffs|route|meta|loot|advanced>`;
  loot and advanced also turn Advanced Options on.

## Tested

- Engine builds (`-p:EngineHost=coreclr`). ChatCommandReplyTests: 789/789.
- Offline pictures of every tab and the minimized strip, from a software-raster rig adapted from
  `tools/MonsterPanelShots` (no game client, no screen). The player's dashboard file is not
  read or written.
- Not yet tried in game.

## 2026-12-06: one size for every tab, zoom, Modern keeps its size

Tom, after trying it: resizing messed up the spacing; going back to Modern lost Modern's size; the
classic window doesn't change size when you flip tabs; the whole window should be larger with
similar spacing.

- **One size for every tab.** The window is as wide as before (the Options columns or the tab row,
  at least 600 layout px) and a fixed 232 px body high for every tab. Options spreads its eight rows
  over that height, each switch centred in its row. The list tabs (Monsters, Items, Consumables,
  Buffs, Route, Meta, Loot, Advanced) give their list the rows that fit (`ClassicKit.ListRows`), so
  nothing is cut off and flipping tabs never resizes the window. To fit: Buffs and Loot put their
  on/off switch on the profile row, Loot's Save/Reload sit at the right end of the rule tools, and
  the Buffs and Route buttons are slimmer.
- **Zoom instead of stretch.** Dragging the corner zooms the whole window, text and spacing
  together; the size it is let go at is kept (line 17 of `rynthai_avalonia.cache`, percent).
  Ctrl+wheel over it and the right-click size menu step it by 10% (60% to 300%), and no longer
  change the dashboard's text size, which Modern shares. It starts at 120%. Text is drawn from the
  nearest bigger font bake (`ImGuiFonts.Sharp`), so it stays sharp when zoomed; column widths are
  measured once at the normal size, so the layout doesn't shift as it zooms.
- **Modern keeps its size.** The two looks share one window. Modern's size as last drawn is saved
  when Classic takes the window (line 18, `WxH`) and put back when Modern returns, also after a
  reload or restart. Before, it was taken on the first Classic frame, which is the Classic window's
  size whenever the dashboard was shown again with Classic on.
- `ImGuiPanelHost.IsResizing(title)`: whether the player is dragging a panel's corner.

Tested: engine builds; ChatCommandReplyTests 789/789; offline pictures of every tab at 100%,
120% and 160%. The corner drag and the Modern size round trip need the game; not tried there yet.

## 2026-12-06 afternoon: one default size, dragging adds room, text size on its own

Tom on the zoom version: "That's even worse. I think the idea is to have it set up as one size,
and then when you make it bigger it just opens up empty space and is mainly used in the meta tab",
"Font sizing could be a different setting", "The spacing of everything was better before".

- **The default size is the Options tab's**, with its spacing from before (eight 18 px rows, the
  gaps spread only to the default width). It is the same for every tab and the smallest the window
  goes.
- **Dragging the corner only adds room.** The window keeps the size it is let go at (line 17,
  `WxH` in layout px; the morning's zoom number there is ignored). Options stays as it is, and
  lists (Meta, Monsters, Loot, Route, Buffs, Items, Advanced) take the rows that fit. A tab taller
  than the window scrolls. The body is a child window; the wheel scrolls a list under the mouse,
  else the body. The right-click menu has "Back to the normal size".
- **Text size is its own setting** (line 19, percent, 100% to start, 70-250%): Ctrl+wheel over the
  window and the right-click menu. Everything scales with the text, and the dragged room keeps its
  proportion. It isn't the dashboard's text size, which Modern shares.
- Modern keeps its own size, as in the morning's change.

Tested: engine builds; offline pictures of every tab at the default size and of Meta dragged to
760x420. Not tried in game.

## 2026-12-10: resizing through the panel host, Modern's width, every tab fits

Tom: "it still does not resize properly". The afternoon change above had never gone to the PC (the
PC still had the zoom version). Driven offline through the engine's own panel host
(`ImGuiPanelHost.DrawAll`, simulated corner drags), it showed what the face-only pictures could not:

- **The grip strip.** The open tab's child reached the window's edge, past the host body's padding, so
  the host saw its body scroll by a few px and put the resize grip's 18 px strip under it. That cut the
  last row off (Enable Meta, Run Macro) at the default size, added a scrollbar, and left a dead band
  after every drag. The child now ends inside the host's padding, and the default height has room for it.
- **Modern came back as wide as Classic.** Switching back asked for Modern's saved size, then Modern's
  fit to its content asked again in the same frame with the window's (Classic) width, and won. The fit
  now keeps the width asked for.
- **Every tab fits the default size.** Buffs, Route, Meta and Loot ran 8-26 px past it (a list kept at
  least 3 rows) and scrolled. Lists now go down to 2 rows, and the default is 10 px taller than the
  Options tab (`ClassicDashboard.ListRoom`); Options keeps its spacing.
- The minimized strip keeps room under the mana meter for the grip, and the "Text size 120%" note
  shows its "%" (it was used as a format string).

Tested offline through the host: default 588x198; corner drag +250/+180 is kept (838x378) and survives
tab flips; dragging smaller stops at the default; Ctrl+wheel 120% scales the dragged room; Modern
comes back at 296 px every time and Classic at its own size; minimize/expand; "Back to the normal
size". Every tab pictured at the default size with no scrollbar. ChatCommandReplyTests 799,
PanelSnapTests 95, PanelWindowTests 8, PanelLayoutTests 585 pass. Not yet tried in game.

## 2026-12-11: Meta tab rebuilt, Meta Rule window

The Meta tab takes the old VTank-style layout as OpenAC MossTank lays it out
(layout only: MossTank's panel markup is GPL and none of it was copied; no
MossTank behaviour was brought over). Every control is RynthAi's own meta
command, in the Classic look's Rynth colours:

- One wide list of the meta's rules (by state, RynthAi's order within each):
  delete (click twice), move up / down within the state, the rule's on/off
  light, then State, Condition and Action. Clicking a rule opens it in the
  Meta Rule window.
- Under the list: Current State (switches the meta's state now), New Rule,
  and Save As (an .af in MetaFiles, the Meta panel's Save As), with the save
  status between them.
- Meta on/off is on the Options tab and the meta file on the Profiles tab.

The Meta Rule window (new, `ClassicMetaRuleFace`): state (typed or picked),
condition and action pickers with their values under them (Set / Call Meta
State pick a state, Embedded Nav Route a route), Apply / Add, Remove (click
twice), up / down, Cancel, and a Meta panel button. All / Any / Not
conditions and All actions show their parts; the Meta panel edits those.

Changes are the Meta panel's commands (add_rule, update_rule, delete_rule,
move_up / move_down, set_rule_enabled, set_state, save_file), with the same
backup before the first change of a session (now one plan shared with the
Meta panel, `MetaBackupPlan.Shared`) and the same wait for RynthAi's answer.

## 2026-12-11 (later): Vitals and Monsters on the same layout

Same rules as the Meta tab: only the old VTank-style layout, as OpenAC
MossTank lays it out, was taken (its markup is GPL; nothing was copied).
Every control is one of RynthAi's own, in the Rynth colours.

Vitals (`ClassicVitalsTab`): labelled 0-100 sliders at the left (Heal at,
Restam at, Restam to, Get mana at; Top-off HP / stam / mana), each showing
its vital's current level as a tick; at the right Use Potions, Use Kits In
Magic Mode, Peace Mode For Kits and the emergency and kit numbers. The
helper rows MossTank has (heal / restam / infuse others, help fellows)
are left out: RynthAi has no such feature.

Monsters (`ClassicMonstersTab`): one wide list of monster rules with a tick
column per debuff and spell shape (F B G I Y V, A R S, WC FC Cp DC Cs) and
Name, P, Dmg type, Ex. Vuln, Weapon, Offhand, PetDmg after them. A tick
flips it; a click on P, Dmg type, Ex. Vuln, Weapon, Offhand or PetDmg picks
a value; Name selects the row. Under it: a name box with Add (a name rule),
Add Sel (the selected monster), Remove (asks first) and More (the Damage
panel, for Bolt / Blast / Wall, kite, attack power and match expressions).
All changes go through DamageCommands, as the Damage panel's do. No move
up / down: RynthAi's monster rules have no order to change.

The Meta Rule window, aligned with MossTank's rule editor: a 630 x 174
window with no captions row; state, condition and action fields of fixed
widths across the top (they grow with the Classic text size, not with the
window); the condition's and the action's value boxes under them, at
MossTank's places; a status row with the hints and "rule N of M"; Apply,
Remove, up, down and Cancel at MossTank's widths. Its third value box and
the N / N2 steppers are left out (RynthAi has nothing for them); the Meta
panel button stays at the right.

## 2026-12-11 (evening): Consumables, Buffs and Route on the same layout

The same rules as Vitals and Monsters: only MossTank's layout was taken (its markup is GPL, nothing of
it was copied), and every control is RynthAi's own, in the Rynth colours.

- **Consumables** has its own class now (ClassicConsumablesTab); the Items tab keeps the weapons. The
  list is at the left: a click selects a row, and Add, Clean and Remove sit under it. Two framed boxes
  sit beside the list: Mana Tapping (tap stones, tap below, stones to keep) and Using Them (buff items,
  field rations, lockpicks on doors, ammo crafting). MossTank's Comps HUD, Add All Peas and excluded
  scarabs are left out, because RynthAi has none of them.
- **Buffs**: Buffing and the profile go across the top of the left column. The spells on you now are on
  the left, with Rebuff all / Cancel. On the right, the protections and banes RynthAi lets you skip
  (unticked = skipped, the Settings panel's Buffing ticks), and Left out lists what RynthAi leaves out.
  MossTank's extra-spell list and family blacklist are left out: buff profiles and these ticks do those jobs.
- **Route**: the waypoint list on the left, with route type, where Add puts a point, next / previous /
  nearest point, Remove and Save under it. Under those, the status line and the Path / Trail / Record
  switches. On the right: the route file and Nav, then Add, Open Vendor, Add Portal, Add NPC, Add Recall
  (and which), Add Pause (and the seconds), Add Chat (and the text), Follow the selected player.
  MossTank's client pathing and follow-around-corners are left out, because RynthAi has no such setting.

## 2026-12-11 (night): Profiles on the same layout

- **Profiles** is one row per kind of file, as in that layout: the switch (Navigation, Looting, Meta,
  Buffing; the Settings profile has a label), the file picker, then that file's buttons: Route (the Route
  tab) and Nav panel, Edit (the Loot Editor on this loot profile), Meta (the Meta tab), Spells (RynthAi
  Spells). What the bot is doing and the meta state sit under them. MossTank's CopyTo, Clear profile and
  Mine only are left out, because RynthAi has none of them. Clearing a route stays on the Nav panel,
  where it can be undone.

## 2026-12-11 (night): the Meta Rule window comes to the front

The condition side of the Meta Rule window couldn't be changed in game. Clicking a rule's row on the Meta
tab brings the dashboard to the front. The Meta Rule window was already open, so it stayed behind the
dashboard, and where the two overlapped (the state, the condition picker and the condition's value box),
clicks went to the dashboard. The window now comes to the front every time a row or New Rule opens a rule
in it (ImGuiPanelHost.BringToFront).

## 2026-12-11 (night): the Meta Rule window works as MossTank's does

Behaviour only, in our own code (MossTank's files are GPL; nothing was copied).

- **New Rule** adds a rule to the meta at once and opens it. With a rule open in the Meta Rule window, a
  copy of it (with any changes not yet applied) goes right under the original (RynthAi's duplicate_rule).
  With no rule open, a new Always rule in the current state goes at the end.
- **Remove** is one click. The window then moves on to the next rule, or to the one before if it was the
  last, and closes when no rule is left.
- **Up / down** move a rule one place in the whole list, across states (RynthAi's new move_rule). The Meta
  tab now lists rules in the meta's own order, not grouped by state, and its row arrows do the same.
  Only the order within a state changes what runs.
- **N / N2**: the condition's numbers have their own boxes, with - and + under the value box: Pack Slots,
  Seconds in State, Burden, the vitals, No Monsters Within Dist (Distance), Item Count (Count), Monster
  Name Count Within Dist (Count, Distance), Monster Priority Count Within Dist (Count, Distance), Buff
  Time Remaining (Seconds) and No Kills Within Minutes (minutes, with decimals). The text box keeps the
  name, regex or spell id. Changing the condition carries the numbers over. A value that doesn't read as
  numbers (an expression, say) stays one typed value in the box.
- While a change is on its way to RynthAi the buttons wait, and the window finds its rule again once
  RynthAi answers.

## 2026-12-12: the Meta tab opens the Meta panel's rule editor

The Classic Meta Rule window is retired. The Meta tab now opens the Meta panel's own rule editor, in a
window of its own called Edit Meta Rule (MetaFace.RuleWindow.cs: a second MetaFace that shows only the
editor). The rest of the Classic look is unchanged.

- **A row click** opens the window on that rule, in front of the dashboard. A click on another row moves
  the window to that rule.
- **New Rule** opens the window on a new rule in the current state. As in the Meta panel, the rule is added
  once its condition and action are filled in, or when the window closes. Discard drops it.
- **In the window:** State, Name, and Conditions and Actions side by side, with All / Any / Not groups
  and steps for All actions. Changes save on their own (0.75 s after the last one, and at once on Close or
  when the window shuts). Delete rule asks first.
- **Back is Close.** The window shuts when the editor ends: on Close, Delete rule, Discard, or another
  meta being loaded (the tab's status line says why).
- **The Meta tab's controls stay.** The row arrows still move rules, and the tab's highlight follows the
  open rule. Deleting the open rule from the tab shuts the window without saving.

## 2026-12-12: Advanced Options opens Settings, a pop-out button, background opacity

- **Advanced Options** (Options tab) opens RynthAi's Settings panel, in front, and is lit while Settings is
  open; clicking it again closes Settings. The Loot and Advanced tabs, which it used to show and hide, now
  always show.
- **Pop out**: a button left of the Modern button moves the Classic window out of the game into a window of
  its own, and back (the Modern look's chip does the same). The Classic look already fitted its body to a
  pop-out; it had no button for it.
- **Background opacity**: the tab row's right-click menu has Background opacity, - / + in 10% steps (10% to
  100%), and Reset. Only backgrounds follow it: the window, list areas and striped rows. Text, buttons, boxes
  and highlights stay solid. It is the Classic window's own setting, saved with its text size; until it is
  set, and after Reset, the window follows RynthAi's Background Opacity as before. For this the host no
  longer paints its own nearly solid fill under the Classic look (IImGuiPanel.WindowBackground, new: a face
  can give its window's background).

## 2026-12-12: Buffs tab: Extra Buff Spells and Blacklisted Families

- The Buffs tab's left list has three views on its title row: **On you now** (as before), **Extra Buff
  Spells** and **Blacklisted Families**, MossTank's two Buffs lists. They share one place rather than sitting
  side by side because the window is 588 px wide by default; the protections and banes stay on the right.
- **Add...** turns the list into a picker: a search box over every buff family in the client's spell table
  (PortalSpellTable now keeps one entry per category of beneficial enchantments, named after its self-cast
  spell without the level). A click adds the family and the picker stays open; **Done** closes it. A row
  click selects it and **Remove** takes it off.
- RynthAi does the work (its pc/buff-lists-1212): Extra Buff Spells are cast on top of the built-in list or
  the buff profile, each at the best level of its family the character knows; a blacklisted family is never
  cast or waited on, whatever list or profile names it. The lists are RynthAi settings (ExtraBuffSpellIds,
  BlacklistedBuffFamilies) saved with the character's profile; an older RynthAi doesn't send them, and the
  tab says it needs a newer one.
