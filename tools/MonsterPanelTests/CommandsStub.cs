// RynthAi's side of the panels' rule commands (UI\Data\DamageCommands.Rules.cs), faked: what it
// answers when asked for the rules, and what was written to it.

namespace RynthCore.Engine.UI.Data;

internal static partial class DamageCommands
{
    /// <summary>RynthAi's rules as it would answer now; a write replaces them.</summary>
    public static string? Rules;
    public static int Writes;
    /// <summary>The default weapon sent through its own export; null = none.</summary>
    public static uint? DefaultWeaponSent;

    private static void Run(string label, Action action, bool rules = false) => action();

    private static string? FetchRulesJson() => Rules;

    private static void WriteRulesJson(string json)
    {
        Rules = json;
        Writes++;
    }

    public static void SetDefaultWeapon(uint weaponId) => DefaultWeaponSent = weaponId;
}
