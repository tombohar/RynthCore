using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace RynthCore.App;

/// <summary>
/// The launcher side of <see cref="InjectionMode.Mattekar"/>, without the UI. Project Mattekar's front
/// door (%LOCALAPPDATA%\Mattekar\Mattekar.exe, or \Mattekar-beta\ for the beta channel) takes the
/// retail launcher's login arguments and hands them to its host, which logs in itself (Mattekar's
/// docs: re/wire/native-launcher-login.md):
///   ACE:  -a account -v password -h host:port
///   GDLE: -h host -p port -a account:password
///   and   -user character: entered once from the first character list (a case-insensitive match;
///         an admin's "+" may be left off); absent or not on the account leaves character select.
/// Mattekar reads its command line by the Windows (C runtime) rules, unlike acclient
/// (AcClientCommandLine), so the arguments go as a list (ProcessStartInfo.ArgumentList escapes them)
/// and a password reaches it exactly as saved, quote marks included. -rodat and the Extra Launch
/// Arguments are acclient's: not passed. Nothing is injected: Rynth reaches Mattekar through
/// RynthHost, which the launcher starts first (--ensure), when Mattekar's "Load RynthCore plugins" is on.
/// </summary>
internal static class MattekarLaunch
{
    public const string FrontDoorName = "Mattekar.exe";

    /// <summary>Install folders under %LOCALAPPDATA%, in the order they are tried: the release channel, then the beta.</summary>
    public static readonly string[] InstallFolders = { "Mattekar", "Mattekar-beta" };

    /// <summary>The front door, or null when Mattekar isn't installed for this Windows user.</summary>
    public static string? FindFrontDoor(string localAppData, Func<string, bool> exists)
    {
        if (string.IsNullOrWhiteSpace(localAppData)) return null;
        foreach (string folder in InstallFolders)
        {
            string path = Path.Combine(localAppData, folder, FrontDoorName);
            if (exists(path)) return path;
        }
        return null;
    }

    /// <summary>The front door on this PC, or null.</summary>
    public static string? FindFrontDoor() =>
        FindFrontDoor(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), File.Exists);

    public const string NotInstalledMessage =
        "Project Mattekar isn't installed for this Windows user (no Mattekar.exe in %LOCALAPPDATA%\\Mattekar or %LOCALAPPDATA%\\Mattekar-beta).";

    /// <summary>
    /// The front door's arguments for <paramref name="account"/> on <paramref name="server"/>, one value each.
    /// They carry <paramref name="password"/>: hand them to the process, never log or keep them (log
    /// <see cref="Masked"/>). <paramref name="character"/> blank = no -user (Mattekar stops at character select).
    /// </summary>
    public static List<string> Arguments(LaunchServerProfile server, LaunchAccountProfile account, string password, string? character)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(account);
        var args = server.Emulator switch
        {
            AcEmulatorKind.Ace => new List<string> { "-a", account.AccountName, "-v", password, "-h", server.ConnectionString },
            AcEmulatorKind.Gdle => new List<string>
            {
                "-h", server.Host, "-p", server.Port.ToString(CultureInfo.InvariantCulture), "-a", $"{account.AccountName}:{password}",
            },
            _ => throw new InvalidOperationException($"Unsupported emulator type '{server.Emulator}'."),
        };
        if (!string.IsNullOrWhiteSpace(character))
        {
            args.Add("-user");
            args.Add(character.Trim());
        }
        return args;
    }

    /// <summary>The same arguments for display and logs: the password shows as the mask, values with a space in quotes.</summary>
    public static string Masked(LaunchServerProfile server, LaunchAccountProfile account, string? character)
    {
        var parts = new List<string>();
        foreach (string a in Arguments(server, account, AcLaunchArgumentBuilder.PasswordMask, character))
            parts.Add(a.Contains(' ') ? "\"" + a + "\"" : a);
        return string.Join(" ", parts);
    }

    /// <summary>
    /// Why <paramref name="account"/> can't start in Mattekar now (null = it can): the server and account
    /// fields the login needs. The saved password is checked when the launch decrypts it.
    /// </summary>
    public static string? Problem(LaunchServerProfile server, LaunchAccountProfile account)
    {
        if (string.IsNullOrWhiteSpace(server.Host) || server.Port <= 0)
            return $"the server profile {server.DisplayName} needs a host and a port.";
        if (string.IsNullOrWhiteSpace(account.AccountName))
            return "the account needs an account name.";
        if (AcLaunchArgumentBuilder.AccountNameProblem(account.AccountName, server.Emulator) is string nameProblem)
            return nameProblem;
        if (AcLaunchArgumentBuilder.NeedsPassword(account))
            return AcLaunchArgumentBuilder.MissingPasswordMessage(account.AccountName);
        return null;
    }

    /// <summary>RynthHost as the installer puts it, beside the launcher ({app}\RynthHost\rynth-host.exe), or null.</summary>
    public static string? RynthHostPath(string launcherFolder, Func<string, bool> exists)
    {
        if (string.IsNullOrWhiteSpace(launcherFolder)) return null;
        string path = Path.Combine(launcherFolder, "RynthHost", "rynth-host.exe");
        return exists(path) ? path : null;
    }
}
