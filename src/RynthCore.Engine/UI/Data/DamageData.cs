// ============================================================================
//  RynthCore.Engine - UI/Data/DamageData.cs
//  RynthAi's learned per-monster combat data (the Damage panel) and the
//  name-keyed monster rules (Monsters panel, Damage drawer), for both faces.
//
//  Every getter here frees its previous return buffer on the next call, so
//  the hub is the only caller: DamageSource (damage rows, selectable weapons,
//  pet choices) and MonsterRulesSource (rules). Before this, the Avalonia
//  Monsters and Damage panels both polled RynthPluginGetMonstersJson from the
//  UI thread. Setters run on the pump too (DamageCommands), so they no longer
//  race the plugin tick.
//
//  Difficulty tiers (2026-10-03; generic since 2026-10-21): on a server whose
//  plugin reports tiers (the same monsters scaled by a percent a tier), RynthAi
//  keeps a monster's HP, kills, casts to kill, seconds per kill and hit rate per
//  tier. The rows describe the tier RynthAi is showing;
//  RynthPluginGetAwakenedTierJson (the export's old name) says which and whether
//  to show tiers at all, and the panel's picker sets it
//  (RynthPluginSetDamageViewTier). An older RynthAi without the export shows
//  nothing of it.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.Plugins;
using RynthCore.Engine.UI.Panels;

namespace RynthCore.Engine.UI.Data;

internal sealed class DamageView
{
    public List<DamageRow> Rows = new();
    /// <summary>Weapons with learned rows (the filter list), in first-seen order.</summary>
    public List<(uint Id, string Name)> LearnedWeapons = new();
    /// <summary>Configured weapons (ItemRules) plus learned ones, by name: names are looked up here.</summary>
    public List<(uint Id, string Name)> WeaponChoices = new();
    /// <summary>What the weapon pickers and the off hand pickers offer (CombatItems.Choices).</summary>
    public List<(uint Id, string Name)> MainHandChoices = new(), OffHandChoices = new();
    /// <summary>("" = Auto, "E:&lt;element&gt;", "I:&lt;essence id&gt;", label).</summary>
    public List<(string Key, string Name)> PetChoices = new();
    public bool Bound;
    /// <summary>The difficulty tier the rows describe; Show false = say nothing of tiers.</summary>
    public DifficultyTierView Tier = DifficultyTierView.Hidden;
    /// <summary>RynthAi sends weapons used for expanded rows (RynthPluginSetDamageWeaponUseRows is there).</summary>
    public bool WeaponUseSupported;
}

/// <summary>RynthPluginGetAwakenedTierJson: RynthAi shows tiers only when the server plugin reports them.</summary>
internal sealed class DifficultyTierView
{
    public static readonly DifficultyTierView Hidden = new();

    public bool Show;
    /// <summary>The tier where the player stands; the tier the rows describe; whether that follows Current.</summary>
    public int Current, View;
    public bool Following = true;
    public double Percent = 5;
    /// <summary>Tiers with something learned, plus 0 and the current one, ascending.</summary>
    public List<int> Tiers = new();

    public static DifficultyTierView Parse(string? json)
    {
        if (string.IsNullOrEmpty(json)) return Hidden;
        try
        {
            using var doc = JsonDocument.Parse(json);
            JsonElement r = doc.RootElement;
            if (!r.TryGetProperty("show", out var sh) || sh.ValueKind != JsonValueKind.True) return Hidden;
            var t = new DifficultyTierView { Show = true };
            if (r.TryGetProperty("current", out var c)) t.Current = c.GetInt32();
            if (r.TryGetProperty("view", out var v)) t.View = v.GetInt32();
            if (r.TryGetProperty("following", out var f)) t.Following = f.ValueKind == JsonValueKind.True;
            if (r.TryGetProperty("percent", out var pc)) t.Percent = pc.GetDouble();
            if (r.TryGetProperty("tiers", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (JsonElement e in arr.EnumerateArray()) t.Tiers.Add(e.GetInt32());
            return t;
        }
        catch { return Hidden; }
    }
}

/// <summary>The monster rules (RynthPluginGetMonstersJson). Parsed is shared: copy before changing (ParseCopy).</summary>
internal sealed class MonsterRulesSnapshot
{
    public MonsterRulesSnapshot(string json, MonstersPanel.Payload parsed)
    {
        Json = json;
        Parsed = parsed;
        foreach (MonstersPanel.Rule r in parsed.Rules)
            if (!r.Name.Equals("Default", StringComparison.OrdinalIgnoreCase) && !MonsterInherit.IsPickRule(r))
                _custom.Add(r.Name);
    }

    public string Json { get; }
    public MonstersPanel.Payload Parsed { get; }
    private readonly HashSet<string> _custom = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>An exact-name rule exists for <paramref name="name"/>, other than one that only
    /// holds picks.</summary>
    public bool HasCustomRule(string name) => _custom.Contains(name);

    public MonstersPanel.Rule? FindRule(string name)
    {
        foreach (MonstersPanel.Rule r in Parsed.Rules)
            if (!r.Name.Equals("Default", StringComparison.OrdinalIgnoreCase) && r.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return r;
        return null;
    }

    public MonstersPanel.Rule DefaultRule()
    {
        foreach (MonstersPanel.Rule r in Parsed.Rules)
            if (r.Name.Equals("Default", StringComparison.OrdinalIgnoreCase))
                return r;
        return MonsterRuleLogic.NewDefault();
    }

    /// <summary>A private, editable copy of the payload.</summary>
    public MonstersPanel.Payload ParseCopy() =>
        JsonSerializer.Deserialize(Json, MonstersPanelJsonContext.Default.Payload) ?? new MonstersPanel.Payload();
}

/// <summary>Damage rows + weapons (500 ms) and pet choices (2 s) while a Damage face is open.</summary>
internal sealed unsafe class DamageSource : UiSource<DamageView>
{
    private delegate* unmanaged[Cdecl]<IntPtr> _getRows, _getWeapons, _getPets, _getTier;
    private string? _rowsJson, _weaponsJson, _petsJson, _tierJson;
    private DifficultyTierView _tier = DifficultyTierView.Hidden;
    private List<DamageRow> _rows = new();
    private List<CombatItem> _items = new();
    private List<(string Key, string Name)> _pets = new();
    private long _nextPetTicks;
    // The expanded rows whose weapons used RynthAi writes (DamageWeaponUse.cs): wanted (any thread)
    // and last sent (pump thread; null = send again, e.g. after a plugin reload).
    private delegate* unmanaged[Cdecl]<IntPtr, void> _setWeaponUseRows;
    private volatile string _weaponUseWant = "[]";
    private string? _weaponUseSent;

    public DamageSource() : base("Damage", periodMs: 500) { }

    /// <summary>
    /// The rows (by name) whose weapons used the list should carry: the panel's expanded rows. The
    /// next poll hands them to RynthAi before reading the rows, so the drawer fills on that poll. Any thread.
    /// </summary>
    public void SetWeaponUseRows(IEnumerable<string> names)
    {
        string json = DamageWeaponUse.ExpandedJson(names);
        if (json == _weaponUseWant) return;
        _weaponUseWant = json;
        RequestRefresh();
    }

    protected internal override void Poll()
    {
        if (_getRows == null)
        {
            _getRows = (delegate* unmanaged[Cdecl]<IntPtr>)PluginExportBinder.Resolve("RynthAi", "RynthPluginGetMonsterDamageJson");
            _getWeapons = (delegate* unmanaged[Cdecl]<IntPtr>)PluginExportBinder.Resolve("RynthAi", "RynthPluginGetCombatWeaponsJson");
            _getPets = (delegate* unmanaged[Cdecl]<IntPtr>)PluginExportBinder.Resolve("RynthAi", "RynthPluginGetPetChoicesJson");
            _getTier = (delegate* unmanaged[Cdecl]<IntPtr>)PluginExportBinder.Resolve("RynthAi", "RynthPluginGetAwakenedTierJson");
            _setWeaponUseRows = (delegate* unmanaged[Cdecl]<IntPtr, void>)PluginExportBinder.Resolve("RynthAi", "RynthPluginSetDamageWeaponUseRows");
            if (_getRows == null)
            {
                if (Current == null) Publish(new DamageView { Bound = false });
                return;
            }
        }

        bool changed = Current == null || !Current.Value.Bound;
        string want = _weaponUseWant;
        if (_setWeaponUseRows != null && want != _weaponUseSent)
        {
            IntPtr a = Marshal.StringToHGlobalAnsi(want);
            try { _setWeaponUseRows(a); }
            finally { Marshal.FreeHGlobal(a); }
            _weaponUseSent = want;
        }
        string? json = Read(_getRows);
        if (json != null && json != _rowsJson) { _rowsJson = json; _rows = DamageRows.Parse(json); changed = true; }

        if (_getWeapons != null && (json = Read(_getWeapons)) != null && json != _weaponsJson)
        {
            _weaponsJson = json;
            _items = CombatItems.Parse(json);
            changed = true;
        }

        // The difficulty tier: RynthAi's {"show":false} where the server plugin reports none.
        string? tierJson = _getTier != null ? Read(_getTier) : null;
        if (tierJson != _tierJson)
        {
            _tierJson = tierJson;
            _tier = DifficultyTierView.Parse(tierJson);
            changed = true;
        }

        long now = Stopwatch.GetTimestamp();
        if (_getPets != null && now >= _nextPetTicks)
        {
            _nextPetTicks = now + Stopwatch.Frequency * 2;
            if ((json = Read(_getPets)) != null && json != _petsJson)
            {
                _petsJson = json;
                _pets = ParsePets(json);
                changed = true;
            }
        }

        if (changed) Publish(BuildView());
    }

    /// <summary>Re-read the pet choices on the next poll too (after a pet change).</summary>
    public void RefreshPetsSoon() => _nextPetTicks = 0;

    protected internal override void Reset()
    {
        _getRows = _getWeapons = _getPets = _getTier = null;
        _setWeaponUseRows = null;
        _weaponUseSent = null;
        _rowsJson = _weaponsJson = _petsJson = _tierJson = null;
        _tier = DifficultyTierView.Hidden;
        ClearSnapshot();
    }

    private static string? Read(delegate* unmanaged[Cdecl]<IntPtr> fn)
    {
        IntPtr p = fn();
        return p == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(p);
    }

    private DamageView BuildView()
    {
        var view = new DamageView { Rows = _rows, Bound = true, Tier = _tier, WeaponUseSupported = _setWeaponUseRows != null };
        var seen = new HashSet<uint>();
        foreach (DamageRow r in _rows)
            if (r.Wid != 0 && seen.Add(r.Wid)) view.LearnedWeapons.Add((r.Wid, r.Weapon));

        CombatChoices choices = CombatItems.Choices(_items, view.LearnedWeapons);
        view.WeaponChoices = choices.All;
        view.MainHandChoices = choices.MainHand;
        view.OffHandChoices = choices.OffHand;

        view.PetChoices = _pets.Count > 0 ? _pets : new List<(string, string)> { ("", "Auto (update RynthAi for pet choices)") };
        return view;
    }

    private static List<(string, string)> ParsePets(string json)
    {
        var list = new List<(string, string)>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (JsonElement e in doc.RootElement.EnumerateArray())
                list.Add((e.GetProperty("key").GetString() ?? "", e.GetProperty("name").GetString() ?? ""));
        }
        catch { }
        return list;
    }

    /// <summary>Tier display: 0 = none ("—"); negative = ring spell ("R&lt;level&gt;"); positive = spell level.</summary>
    public static string FormatTier(int t) =>
        t == 0 ? "—" : t < 0 ? "R" + (-t).ToString(CultureInfo.InvariantCulture) : t.ToString(CultureInfo.InvariantCulture);
}

/// <summary>One monster's breakdown (RynthPluginGetMonsterDetailJson), for the Monster Detail panel.</summary>
internal sealed class MonsterDetail
{
    public uint Wcid; public string Name = ""; public int Hp; public string HpSrc = "";
    public double SecKill = -1, HitRate = -1;
    public string WeakSrc = "";
    /// <summary>The line over the weaknesses: what they are, where they came from and, for learned
    /// ones, what they rest on.</summary>
    public string WeakLine = "";
    public List<(string Element, double Mult)> Weak = new();   // Mult -1 = order only
    public List<DetailCast> Casts = new();
    public List<(string Weapon, int Hits, int Misses, double Sec, int SecN)> Weapons = new();
    public List<(string Element, int Kills, double Sec)> Summons = new();
    public List<(string Element, int Hits, double Avg, double Max)> Taken = new();
    public bool Bound;
}

internal sealed class DetailCast
{
    public string Weapon = "", Elem = ""; public int Tier, Hits, CritN, NonCritN, Kills;
    public double Avg, Crit, NonCrit, Casts;
}

/// <summary>The selected monster's detail (1 s) while the Monster Detail panel is open.</summary>
internal sealed unsafe class MonsterDetailSource : UiSource<MonsterDetail>
{
    private delegate* unmanaged[Cdecl]<uint, IntPtr> _get;
    private string? _lastJson;
    private uint _lastWcid;

    public MonsterDetailSource() : base("MonsterDetail", periodMs: 1000) { }

    /// <summary>The monster to show (any thread); the next poll reads it.</summary>
    public static volatile uint SelectedWcid;

    protected internal override void Poll()
    {
        uint wcid = SelectedWcid;
        if (_get == null)
        {
            _get = (delegate* unmanaged[Cdecl]<uint, IntPtr>)PluginExportBinder.Resolve("RynthAi", "RynthPluginGetMonsterDetailJson");
            if (_get == null)
            {
                if (Current == null) Publish(new MonsterDetail { Bound = false });
                return;
            }
        }
        if (wcid == 0) return;
        IntPtr p = _get(wcid);
        string? json = p == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(p);
        if (json == null || (json == _lastJson && wcid == _lastWcid)) return;
        _lastJson = json;
        _lastWcid = wcid;
        Publish(Parse(json, wcid));
    }

    protected internal override void Reset()
    {
        _get = null;
        _lastJson = null;
        ClearSnapshot();
    }

    private static MonsterDetail Parse(string json, uint wcid)
    {
        var d = new MonsterDetail { Wcid = wcid, Bound = true };
        try
        {
            using var doc = JsonDocument.Parse(json);
            JsonElement r = doc.RootElement;
            if (!r.TryGetProperty("wcid", out _)) return d;
            d.Name = r.GetProperty("name").GetString() ?? "";
            d.Hp = r.GetProperty("hp").GetInt32();
            d.HpSrc = r.GetProperty("hpSrc").GetString() ?? "";
            d.SecKill = r.GetProperty("secKill").GetDouble();
            d.HitRate = r.GetProperty("hitRate").GetDouble();
            d.WeakSrc = r.GetProperty("weakSrc").GetString() ?? "";
            d.WeakLine = "Damage it takes from each element (1.0 = full, 0.5 = half), from " + d.WeakSrc
                + MonsterFullView.WeakSamples(d.WeakSrc, MonsterFullView.SamplesSent(r)) + ".";
            foreach (JsonElement e in r.GetProperty("weak").EnumerateArray())
                d.Weak.Add((e.GetProperty("e").GetString() ?? "", e.GetProperty("m").GetDouble()));
            foreach (JsonElement e in r.GetProperty("casts").EnumerateArray())
                d.Casts.Add(new DetailCast
                {
                    Weapon = e.GetProperty("weapon").GetString() ?? "", Elem = e.GetProperty("elem").GetString() ?? "",
                    Tier = e.GetProperty("tier").GetInt32(), Hits = e.GetProperty("hits").GetInt32(),
                    Avg = e.GetProperty("avg").GetDouble(), Crit = e.GetProperty("crit").GetDouble(),
                    CritN = e.GetProperty("critN").GetInt32(), NonCrit = e.GetProperty("noncrit").GetDouble(),
                    NonCritN = e.GetProperty("noncritN").GetInt32(), Casts = e.GetProperty("casts").GetDouble(),
                    Kills = e.GetProperty("kills").GetInt32(),
                });
            foreach (JsonElement e in r.GetProperty("weapons").EnumerateArray())
                d.Weapons.Add((e.GetProperty("weapon").GetString() ?? "", e.GetProperty("hits").GetInt32(),
                    e.GetProperty("misses").GetInt32(), e.GetProperty("sec").GetDouble(), e.GetProperty("secN").GetInt32()));
            foreach (JsonElement e in r.GetProperty("summons").EnumerateArray())
                d.Summons.Add((e.GetProperty("elem").GetString() ?? "", e.GetProperty("kills").GetInt32(), e.GetProperty("sec").GetDouble()));
            foreach (JsonElement e in r.GetProperty("taken").EnumerateArray())
                d.Taken.Add((e.GetProperty("elem").GetString() ?? "", e.GetProperty("hits").GetInt32(),
                    e.GetProperty("avg").GetDouble(), e.GetProperty("max").GetDouble()));
        }
        catch { }
        return d;
    }
}

/// <summary>The monster Monster Detail asks RynthAi's decision about.</summary>
internal sealed record MonsterQuestion(uint Wcid, string Name);

/// <summary>
/// What RynthAi will do against the monster Monster Detail shows (RynthPluginGetMonsterDecisionJson).
/// RynthAi works an answer out on its tick only while it is being asked and drops it after a few
/// seconds, so it is asked twice a second while the panel is open, and at once when the panel is
/// opened on a monster and after a change made in the panels.
/// </summary>
internal sealed unsafe class MonsterDecisionSource : UiSource<MonsterDecision>
{
    private delegate* unmanaged[Cdecl]<uint, IntPtr, IntPtr> _get;
    private MonsterQuestion? _asked;
    private IntPtr _name;   // _asked's name as the export takes it
    private string? _lastJson;

    public MonsterDecisionSource() : base("MonsterDecision", periodMs: 500) { }

    /// <summary>What to ask (any thread); null asks nothing.</summary>
    public static volatile MonsterQuestion? Selected;

    protected internal override void Poll()
    {
        MonsterQuestion? q = Selected;
        if (q == null) return;
        if (_get == null)
        {
            _get = (delegate* unmanaged[Cdecl]<uint, IntPtr, IntPtr>)PluginExportBinder.Resolve("RynthAi", "RynthPluginGetMonsterDecisionJson");
            if (_get == null)
            {
                if (Current == null) Publish(MonsterDecision.Unavailable(q.Wcid));
                return;
            }
        }
        if (!ReferenceEquals(q, _asked))
        {
            FreeName();
            _name = Marshal.StringToHGlobalAnsi(q.Name);
            _asked = q;
            _lastJson = null;
        }
        IntPtr p = _get(q.Wcid, _name);
        string? json = p == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(p);
        if (json == null || json == _lastJson) return;
        _lastJson = json;
        Publish(MonsterDecision.Read(json, q.Wcid, q.Name));
    }

    private void FreeName()
    {
        if (_name != IntPtr.Zero) Marshal.FreeHGlobal(_name);
        _name = IntPtr.Zero;
        _asked = null;
    }

    protected internal override void Reset()
    {
        _get = null;
        _lastJson = null;
        FreeName();
        ClearSnapshot();
    }
}

/// <summary>RynthPluginGetMonstersJson while a Monsters or Damage face is open (1 s, and after each write).</summary>
internal sealed unsafe class MonsterRulesSource : UiSource<MonsterRulesSnapshot>
{
    private delegate* unmanaged[Cdecl]<IntPtr> _get;
    private string? _lastJson;

    public MonsterRulesSource() : base("MonsterRules", periodMs: 1000) { }

    protected internal override void Poll()
    {
        string? json = FetchJson();
        if (string.IsNullOrEmpty(json) || json == _lastJson) return;
        MonstersPanel.Payload? parsed;
        try { parsed = JsonSerializer.Deserialize(json, MonstersPanelJsonContext.Default.Payload); }
        catch { return; }
        if (parsed == null) return;
        _lastJson = json;
        Publish(new MonsterRulesSnapshot(json, parsed));
    }

    /// <summary>The plugin's current rules JSON. Pump thread only (hub commands use it to edit the latest rules).</summary>
    internal string? FetchJson()
    {
        if (_get == null)
            _get = (delegate* unmanaged[Cdecl]<IntPtr>)PluginExportBinder.Resolve("RynthAi", "RynthPluginGetMonstersJson");
        if (_get == null) return null;
        IntPtr p = _get();
        return p == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(p);
    }

    protected internal override void Reset()
    {
        _get = null;
        _lastJson = null;
        ClearSnapshot();
    }
}

/// <summary>The Damage and Monsters panels' mutating exports, on the pump thread. Any thread may call these.</summary>
internal static unsafe partial class DamageCommands
{
    private static delegate* unmanaged[Cdecl]<uint, int, void> _setHp;
    private static delegate* unmanaged[Cdecl]<IntPtr, int> _deleteRow;
    private static delegate* unmanaged[Cdecl]<uint, uint, void> _setWeapon, _setOffhand;
    private static delegate* unmanaged[Cdecl]<uint, void> _setDefaultWeapon;
    private static delegate* unmanaged[Cdecl]<IntPtr, void> _setMonsters;
    private static delegate* unmanaged[Cdecl]<void> _clearStats;
    private static delegate* unmanaged[Cdecl]<uint, IntPtr, void> _setPet;
    private static delegate* unmanaged[Cdecl]<int, void> _setViewTier;

    static DamageCommands()
    {
        PluginManager.PluginsUnloaded += () =>
        {
            _setHp = null; _deleteRow = null; _setWeapon = null; _setOffhand = null; _setDefaultWeapon = null;
            _setMonsters = null; _clearStats = null; _setPet = null; _setViewTier = null;
        };
    }

    private static IntPtr Export(string name) => PluginExportBinder.Resolve("RynthAi", name);

    private static void Run(string label, Action action, bool rules = false)
    {
        UiDataHub.Post("Damage " + label, () =>
        {
            action();
            UiSources.Damage.RequestRefreshAfterPluginTick();
            UiSources.MonsterDecision.RequestRefreshAfterPluginTick();
            if (rules) UiSources.MonsterRules.RequestRefreshAfterPluginTick();
        });
    }

    /// <summary>Manual max HP; 0 returns the monster to auto.</summary>
    public static void SetHp(uint wcid, int hp) => Run("hp", () =>
    {
        if (_setHp == null) _setHp = (delegate* unmanaged[Cdecl]<uint, int, void>)Export("RynthPluginSetMonsterHp");
        if (_setHp != null) _setHp(wcid, hp);
    });

    public static void DeleteRow(string key) => Run("delete row", () =>
    {
        if (_deleteRow == null) _deleteRow = (delegate* unmanaged[Cdecl]<IntPtr, int>)Export("RynthPluginDeleteMonsterRow");
        if (_deleteRow == null || key.Length == 0) return;
        IntPtr k = Marshal.StringToHGlobalAnsi(key);
        try { _deleteRow(k); }
        finally { Marshal.FreeHGlobal(k); }
    }, rules: true);

    // The four picks below go into the rules where RynthAi keeps them there, as does a row's
    // removal above, so the rules are read again after each: after the plugin's next tick, where
    // it makes the edit.

    /// <summary>Per-monster weapon (0 = Auto, the learned best).</summary>
    public static void SetWeapon(uint wcid, uint weaponId) => Run("weapon", () =>
    {
        if (_setWeapon == null) _setWeapon = (delegate* unmanaged[Cdecl]<uint, uint, void>)Export("RynthPluginSetMonsterWeapon");
        if (_setWeapon != null) _setWeapon(wcid, weaponId);
    }, rules: true);

    /// <summary>Per-monster offhand item (0 = none: the monster's rule, else the DEFAULT line, decides).</summary>
    public static void SetOffhand(uint wcid, uint offhandId) => Run("offhand", () =>
    {
        if (_setOffhand == null) _setOffhand = (delegate* unmanaged[Cdecl]<uint, uint, void>)Export("RynthPluginSetMonsterOffhand");
        if (_setOffhand != null) _setOffhand(wcid, offhandId);
    }, rules: true);

    /// <summary>The Default line's weapon: every monster set to Default uses it (0 = learned best).</summary>
    public static void SetDefaultWeapon(uint weaponId) => Run("default weapon", () =>
    {
        if (_setDefaultWeapon == null) _setDefaultWeapon = (delegate* unmanaged[Cdecl]<uint, void>)Export("RynthPluginSetDefaultWeapon");
        if (_setDefaultWeapon != null) _setDefaultWeapon(weaponId);
    }, rules: true);

    /// <summary>Pet for this monster: "" = Auto, "E:&lt;element&gt;", "I:&lt;essence id&gt;".</summary>
    public static void SetPet(uint wcid, string choice) => Run("pet", () =>
    {
        if (_setPet == null) _setPet = (delegate* unmanaged[Cdecl]<uint, IntPtr, void>)Export("RynthPluginSetMonsterPet");
        if (_setPet == null) return;
        IntPtr a = Marshal.StringToHGlobalAnsi(choice);
        try { _setPet(wcid, a); }
        finally { Marshal.FreeHGlobal(a); }
        UiSources.Damage.RefreshPetsSoon();
    }, rules: true);

    /// <summary>The difficulty tier the panel shows: -1 follows the one where the player stands.</summary>
    public static void SetViewTier(int tier) => Run("view tier", () =>
    {
        if (_setViewTier == null) _setViewTier = (delegate* unmanaged[Cdecl]<int, void>)Export("RynthPluginSetDamageViewTier");
        if (_setViewTier != null) _setViewTier(tier);
        UiSources.MonsterDetail.RequestRefresh();
    });

    /// <summary>Removes one monster from the Damage tab: its learned data and its settings.</summary>
    public static void RemoveMonster(uint wcid) => DeleteRow(wcid.ToString(CultureInfo.InvariantCulture));

    /// <summary>Clears all learned damage statistics (names and manual settings are kept).</summary>
    public static void ClearStats() => Run("clear stats", () =>
    {
        if (_clearStats == null) _clearStats = (delegate* unmanaged[Cdecl]<void>)Export("RynthPluginClearMonsterStats");
        if (_clearStats != null) _clearStats();
    });

    /// <summary>Writes the whole rules array, already serialized (the Monsters panel's save).</summary>
    public static void SetRulesJson(string json) => Run("rules", () => WriteRulesJson(json), rules: true);

    // The writes of the rules are in DamageCommands.Rules.cs; these two reach RynthAi for them.

    private static string? FetchRulesJson() => UiSources.MonsterRules.FetchJson();

    private static void WriteRulesJson(string json)
    {
        if (_setMonsters == null) _setMonsters = (delegate* unmanaged[Cdecl]<IntPtr, void>)Export("RynthPluginSetMonstersJson");
        if (_setMonsters == null) return;
        IntPtr ansi = Marshal.StringToHGlobalAnsi(json);
        try { _setMonsters(ansi); }
        finally { Marshal.FreeHGlobal(ansi); }
    }

    /// <summary>The weapon picked for a monster as the reset question names it; "" = none.</summary>
    public static string PickedWeapon(DamageRow r) =>
        r.AssignedWid == 0 ? "" : r.AssignedWeapon.Length > 0 ? r.AssignedWeapon : "Weapon " + r.AssignedWid;

    /// <summary>
    /// What the question before <see cref="ResetRule"/> alone says (MonsterRuleLogic.ResetText):
    /// a weapon picked for the monster stays. <paramref name="view"/>: the damage view, for that
    /// pick and the monsters listed; null = not known. Built by the click that asks.
    /// </summary>
    public static string RuleDropText(IReadOnlyList<MonstersPanel.Rule> rules, string name, DamageView? view)
    {
        string kept = "";
        var monsters = new List<string>();
        if (view != null)
            foreach (DamageRow r in view.Rows)
            {
                if (r.IsDefault) continue;
                monsters.Add(r.Name);
                if (kept.Length == 0 && r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) kept = PickedWeapon(r);
            }
        return MonsterRuleLogic.ResetText(rules, name, "", monsters, kept);
    }

    // ── Drawer vocabulary (shared by both faces) ─────────────────────────

    /// <summary>The Damage panel's one-letter debuff marks, in DebuffDefs then VoidDebuffDefs order.</summary>
    public static readonly (string Field, char Letter)[] DebuffLetters =
    {
        ("Imperil", 'I'), ("Vuln", 'V'), ("Fester", 'F'), ("Yield", 'Y'), ("Broadside", 'B'), ("GravityWell", 'G'),
        // Void: C Corrosion, R coRRuption, D Destructive Curse, W Weakening Curse, H Festering Curse (less healing).
        ("Corrosion", 'C'), ("Corruption", 'R'), ("DestructiveCurse", 'D'), ("WeakeningCurse", 'W'), ("FesteringCurse", 'H'),
    };

    /// <summary>"IVF" for the debuffs a rule has on; X = an extra vuln, + = typed-in ones.</summary>
    public static string DebuffMarks(MonstersPanel.Rule r)
    {
        var sb = new System.Text.StringBuilder(8);
        foreach (var (field, letter) in DebuffLetters) if (r.GetToggle(field)) sb.Append(letter);
        if (!string.IsNullOrEmpty(r.ExVuln) && !r.ExVuln.Equals("None", StringComparison.OrdinalIgnoreCase)) sb.Append('X');
        if (!string.IsNullOrWhiteSpace(r.CustomDebuffs)) sb.Append('+');
        return sb.ToString();
    }

    /// <summary>Rule.ExVuln choices. No Nether: there is no Nether vulnerability spell (a rule
    /// saved with it still loads and shows).</summary>
    public static readonly string[] ExVulnTypes =
        { "None", "Slash", "Pierce", "Bludgeon", "Fire", "Cold", "Lightning", "Acid" };

    /// <summary>Rule.DamageType choices (Auto = from the monster's weaknesses).</summary>
    public static readonly string[] DamageTypes =
        { "Auto", "Slash", "Pierce", "Bludgeon", "Fire", "Cold", "Lightning", "Acid", "Nether" };

    /// <summary>Rule.PreferredDamage choices: the kind of damage to fight with when the character uses more than one.</summary>
    public static readonly string[] PreferredDamages = { "Auto", "Melee", "Missile", "War Magic", "Void Magic" };

    /// <summary>Rule.OffhandId as RynthAi reads it: 0 = follow the DEFAULT line, 1-4 a mode, anything else an item id.</summary>
    public static readonly string[] OffhandModeNames = { "Default", "Auto", "Shield", "Dual wield", "None" };

    /// <summary>Rule.AttackPower choices, spelled as RynthAi reads them (AttackPowerModes).</summary>
    public static readonly string[] AttackPowerModes =
        { "Default", "High", "Reckless", "Variable", "Reckless + Variable" };

    /// <summary>Rule.Kite choices, spelled as RynthAi reads them (KiteModes).</summary>
    public static readonly string[] KiteModes =
        { "Default", "Off", "PullAway" };

    /// <summary>Rule.PetDamage choices; "PAuto" is shown as Auto.</summary>
    public static readonly string[] PetDamageTypes =
        { "PAuto", "Slash", "Pierce", "Bludgeon", "Fire", "Cold", "Lightning", "Acid", "Nether" };

    /// <summary>Flips a debuff/shape toggle; a monster is never left with no spell shape (combat would refuse to cast).</summary>
    public static void FlipToggle(MonstersPanel.Rule rule, string field)
    {
        bool on = !rule.GetToggle(field);
        rule.SetToggle(field, on);
        bool shape = field is "UseArc" or "UseBolt" or "UseRing" or "UseStreak" or "UseBlast" or "UseWall";
        if (shape && !on && !HasAnyShape(rule))
            rule.UseBolt = true;
    }

    /// <summary>At least one spell shape is on (RynthAi refuses to attack with magic otherwise).</summary>
    public static bool HasAnyShape(MonstersPanel.Rule r) => r.UseArc || r.UseBolt || r.UseRing || r.UseStreak || r.UseBlast || r.UseWall;

    /// <summary>The shape RynthAi casts when no ring is due (RynthAi CombatManager.PickBaseShape): Arc, Streak, Blast, then Bolt.</summary>
    public static string BaseShapeName(MonstersPanel.Rule r)
    {
        if (r.UseArc) return "Arc";
        if (r.UseStreak) return "Streak";
        if (r.UseBlast) return "Blast";
        if (r.UseBolt || r.UseRing || r.UseWall) return "Bolt";
        return "";
    }
}
