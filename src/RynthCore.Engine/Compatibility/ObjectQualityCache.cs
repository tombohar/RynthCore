using System;
using System.Collections.Generic;

namespace RynthCore.Engine.Compatibility;

internal readonly record struct CreatureVitals(
    uint Health, uint MaxHealth,
    uint Stamina, uint MaxStamina,
    uint Mana, uint MaxMana);

/// <summary>
/// Lightweight cache for creature vitals keyed by CWeenieObject pointer.
/// Populated from IdentifyObject (0xC9) CreatureProfile responses so that
/// QueryHealthResponse can resolve absolute health values, and plugins can
/// query target stamina/mana.
/// </summary>
internal static class ObjectQualityCache
{
    // NOTE: a former _maxHealthByPtr (keyed by reusable CWeenieObject heap
    // pointers, populated per stat-update from an UnmanagedCallersOnly detour)
    // was removed 2026-06-11: it was write-only — zero readers — pure
    // allocation churn in a detour plus an unbounded pointer-keyed dictionary.
    private static readonly Dictionary<uint, CreatureVitals> _vitalsByObjectId = new();
    private static readonly object _lock = new();

    // Bound the cache: ids accumulate for the whole session otherwise. The
    // cache is advisory (resolvers fall back to ratio-only); a rare wholesale
    // clear is cheaper and safer than LRU bookkeeping inside detour paths.
    private const int MaxEntries = 4096;

    public static void SetCreatureVitals(uint objectId, CreatureVitals vitals)
    {
        if (objectId == 0)
            return;
        lock (_lock)
        {
            if (_vitalsByObjectId.Count >= MaxEntries && !_vitalsByObjectId.ContainsKey(objectId))
                _vitalsByObjectId.Clear();
            _vitalsByObjectId[objectId] = vitals;
        }
    }

    /// <summary>Drop all cached vitals at logout — object ids don't survive the session.</summary>
    public static void ClearSession()
    {
        lock (_lock)
        {
            _vitalsByObjectId.Clear();
            _attributesByObjectId.Clear();
        }
    }

    public static bool TryGetCreatureVitals(uint objectId, out CreatureVitals vitals)
    {
        if (objectId == 0)
        {
            vitals = default;
            return false;
        }
        lock (_lock)
            return _vitalsByObjectId.TryGetValue(objectId, out vitals);
    }

    // ── A creature's attributes from its last successful assess (API v100) ──
    // CreatureAppraisalProfile +0x04..+0x18 (InqAttribute 0x005B6E30: 1 Strength, 2 Endurance,
    // 3 Quickness, 4 Coordination, 5 Focus, 6 Self), and its enchantment bits (+0x34: low 9 bits
    // an attribute or vital is enchanted, bits 16..24 enchanted upward). A failed roll sends none,
    // and keeps the last success's.
    private static readonly Dictionary<uint, CreatureAttributes> _attributesByObjectId = new();

    public static void SetCreatureAttributes(uint objectId, CreatureAttributes attributes)
    {
        if (objectId == 0)
            return;
        lock (_lock)
        {
            if (_attributesByObjectId.Count >= MaxEntries && !_attributesByObjectId.ContainsKey(objectId))
                _attributesByObjectId.Clear();
            _attributesByObjectId[objectId] = attributes;
        }
    }

    public static bool TryGetCreatureAttributes(uint objectId, out CreatureAttributes attributes)
    {
        attributes = default;
        if (objectId == 0)
            return false;
        lock (_lock)
            return _attributesByObjectId.TryGetValue(objectId, out attributes);
    }
}

/// <summary>A creature's six attributes from an assess (AC's ids 1-6 in order) and its enchantment bits.</summary>
internal readonly record struct CreatureAttributes(
    uint Strength, uint Endurance, uint Quickness, uint Coordination, uint Focus, uint Self,
    uint EnchantmentBits);
