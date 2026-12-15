using System.Globalization;

namespace RynthCore.Engine.UI.Data;

/// <summary>The casts-to-kill text of a monster's or a spell tier's learned record.</summary>
internal static class CastsPerKill
{
    /// <summary>Two decimals, or a dash when there is no average: nothing killed, or kills that
    /// came without a cast count (RynthAi sends casts 0 for those).</summary>
    public static string Text(double casts, int kills) =>
        kills > 0 && casts > 0 ? casts.ToString("0.00", CultureInfo.InvariantCulture) : "—";
}
