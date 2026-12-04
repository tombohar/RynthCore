using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RynthCore.App;

internal sealed class AcClientLaunchSettingsService
{
    private const string UserPreferencesFileName = "UserPreferences.ini";
    private const string NetSectionName = "Net";
    private const string ComputeUniquePortKey = "ComputeUniquePort";
    private const string IntroVideoFileName = "turbine_logo_ac.avi";
    private const string DisabledIntroVideoSuffix = ".rynthcore-disabled";

    public void Apply(
        string acClientPath,
        bool allowMultipleClients,
        bool skipIntroVideos,
        bool enableDxvk = false,
        Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(acClientPath) || !File.Exists(acClientPath))
            return;

        string gameDirectory = Path.GetDirectoryName(acClientPath) ?? string.Empty;
        UpdateUserPreferences(allowMultipleClients, log);
        UpdateIntroVideoState(gameDirectory, skipIntroVideos, log);
        // Opt-in DXVK: place the verified, pinned d3d9.dll beside acclient (or take Rynth's copy out).
        // Never downloads; a missing / failed-verification cache just logs and leaves the folder alone.
        DxvkPackageService.Default.ApplyToClient(acClientPath, enableDxvk, log);
    }

    /// <summary>
    /// Copies a per-account UserPreferences.ini stash over the live file in
    /// My Documents\Asheron's Call, then re-applies the ComputeUniquePort flag.
    /// If <paramref name="stashPath"/> is empty or missing, no swap is performed
    /// and the live file is left as-is.
    /// Returns what was swapped (null when nothing was), so a client that quits at
    /// startup can be traced back to the stash and the swap undone
    /// (<see cref="UserPrefsSwapRecovery"/>).
    /// </summary>
    public UserPrefsSwap? SwapUserPreferences(string? stashPath, bool allowMultipleClients, Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(stashPath))
            return null;

        if (!File.Exists(stashPath))
        {
            log?.Invoke($"User prefs swap skipped: stash file not found at {stashPath}.");
            return null;
        }

        string documentsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string prefsDirectory = Path.Combine(documentsDirectory, "Asheron's Call");
        string prefsPath = Path.Combine(prefsDirectory, UserPreferencesFileName);

        byte[] stashBytes;
        byte[]? previousLiveBytes;
        try
        {
            Directory.CreateDirectory(prefsDirectory);
            stashBytes = File.ReadAllBytes(stashPath);
            previousLiveBytes = File.Exists(prefsPath) ? File.ReadAllBytes(prefsPath) : null;
            File.Copy(stashPath, prefsPath, overwrite: true);
        }
        catch (Exception ex)
        {
            log?.Invoke($"User prefs swap failed copying {stashPath}: {ex.Message}");
            return null;
        }

        // Re-apply the ComputeUniquePort flag — the stash may have it set to
        // the wrong value (e.g. user set it up before enabling multi-client).
        UpdateUserPreferences(allowMultipleClients, log: null);
        log?.Invoke($"User prefs swap: applied stash {Path.GetFileName(stashPath)}.");
        return new UserPrefsSwap(stashPath, prefsPath, stashBytes, previousLiveBytes);
    }

    private static void UpdateUserPreferences(bool allowMultipleClients, Action<string>? log)
    {
        string documentsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string prefsDirectory = Path.Combine(documentsDirectory, "Asheron's Call");
        string prefsPath = Path.Combine(prefsDirectory, UserPreferencesFileName);

        Directory.CreateDirectory(prefsDirectory);

        List<string> lines = File.Exists(prefsPath)
            ? File.ReadAllLines(prefsPath).ToList()
            : [];

        bool changed = SetIniValue(lines, NetSectionName, ComputeUniquePortKey, allowMultipleClients ? "True" : "False");
        if (!changed)
            return;

        File.WriteAllLines(prefsPath, lines);
        log?.Invoke($"Launch setting applied: ComputeUniquePort={(allowMultipleClients ? "True" : "False")} in UserPreferences.ini.");
    }

    private static void UpdateIntroVideoState(string gameDirectory, bool skipIntroVideos, Action<string>? log)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory) || !Directory.Exists(gameDirectory))
            return;

        string introVideoPath = Path.Combine(gameDirectory, IntroVideoFileName);
        string parkedIntroVideoPath = introVideoPath + DisabledIntroVideoSuffix;

        if (skipIntroVideos)
        {
            if (File.Exists(parkedIntroVideoPath))
                return;

            if (!File.Exists(introVideoPath))
                return;

            File.Move(introVideoPath, parkedIntroVideoPath);
            log?.Invoke("Launch setting applied: intro video parked so AC opens without the turbine logo movie.");
            return;
        }

        if (!File.Exists(parkedIntroVideoPath) || File.Exists(introVideoPath))
            return;

        File.Move(parkedIntroVideoPath, introVideoPath);
        log?.Invoke("Launch setting applied: intro video restored.");
    }

    private static bool SetIniValue(List<string> lines, string sectionName, string key, string value)
    {
        string sectionHeader = $"[{sectionName}]";
        int sectionIndex = lines.FindIndex(line => string.Equals(line.Trim(), sectionHeader, StringComparison.OrdinalIgnoreCase));

        if (sectionIndex < 0)
        {
            if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
                lines.Add(string.Empty);

            lines.Add(sectionHeader);
            lines.Add($"{key}={value}");
            return true;
        }

        int nextSectionIndex = sectionIndex + 1;
        while (nextSectionIndex < lines.Count && !IsSectionHeader(lines[nextSectionIndex]))
            nextSectionIndex++;

        for (int i = sectionIndex + 1; i < nextSectionIndex; i++)
        {
            string line = lines[i].Trim();
            if (!line.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                continue;

            string updatedLine = $"{key}={value}";
            if (string.Equals(lines[i], updatedLine, StringComparison.Ordinal))
                return false;

            lines[i] = updatedLine;
            return true;
        }

        lines.Insert(nextSectionIndex, $"{key}={value}");
        return true;
    }

    private static bool IsSectionHeader(string line)
    {
        string trimmed = line.Trim();
        return trimmed.StartsWith("[", StringComparison.Ordinal) && trimmed.EndsWith("]", StringComparison.Ordinal);
    }
}
