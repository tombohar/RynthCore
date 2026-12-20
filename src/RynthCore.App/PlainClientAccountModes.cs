using System.Collections.Generic;

namespace RynthCore.App;

/// <summary>
/// Which accounts run in a plain client (<see cref="InjectionMode.PlainClient"/>), kept in
/// <c>plainclient-accounts.json</c> next to appsettings.json and keyed by account profile id, under the
/// same rules as the Headless accounts (HeadlessAccountModes, which explains why): appsettings.json
/// lists a PlainClient account as RynthCore, so every launcher and the injector can still read it, and an
/// entry only counts while appsettings.json still says RynthCore for that account. A file of its own,
/// so a launcher that knows the other modes but not this one never rewrites it.
/// </summary>
internal static class PlainClientAccountModes
{
    public const string FileName = "plainclient-accounts.json";

    /// <summary>What appsettings.json says for a PlainClient account.</summary>
    public const InjectionMode SharedMode = AccountModeSidecar.SharedMode;

    private static readonly AccountModeSidecar Sidecar = new(
        FileName,
        "PlainClientAccountIds",
        "Accounts the RynthCore launcher starts as a plain client (acclient.exe, nothing injected). " +
        "appsettings.json lists them as RynthCore, so launchers without that mode can still read it. " +
        "Delete this file to set them all back to RynthCore.");

    public static string PathIn(string settingsDirectory) => Sidecar.PathIn(settingsDirectory);

    /// <summary>The account ids listed in <paramref name="path"/> (absent or unreadable = none; see <paramref name="error"/>).</summary>
    public static HashSet<string> ReadIds(string path, out string? error) => Sidecar.ReadIds(path, out error);

    /// <summary>True when an account appsettings.json lists with <paramref name="sharedMode"/> is a PlainClient account.</summary>
    public static bool IsPlainClient(IReadOnlySet<string> ids, string? accountId, InjectionMode sharedMode) =>
        AccountModeSidecar.Lists(ids, accountId, sharedMode);

    /// <summary>Records <paramref name="ids"/> as the PlainClient accounts (only when changed; none left = file removed).</summary>
    public static void WriteIds(string path, IEnumerable<string> ids) => Sidecar.WriteIds(path, ids);
}
