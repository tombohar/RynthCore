using System.Globalization;
using System.Text;
using RynthCore.Install;

namespace RynthCore;

/// <summary>
/// The launcher's text logs, with a fixed size cap and per-day roll retention. The active file is
/// <c>{fileStem}.log</c> in RynthCore's Logs folder (<see cref="RynthInstallPaths.CoreLogsDir"/>,
/// <c>C:\Games\RynthCore\Logs</c> by default, next to the engine logs). When the active file reaches
/// <see cref="MaxActiveFileBytes"/> it is moved, with a time-stamped name, into the same folder, then a new
/// active file is created. For each <paramref name="fileStem"/> and each calendar day, at most
/// <see cref="MaxRolledFilesPerLocalDay"/> rolled files are kept (oldest for that day deleted first).
///
/// Up to release 2026.12.18.1 these files lived on the desktop: every launcher start wrote
/// RynthCore-Launcher.log there and made an empty RynthLogs folder (a 2026-12-18 #rynthsuite report).
/// The first write of each launcher run moves whatever this class left on the desktop into the Logs
/// folder and removes the RynthLogs folder once it is empty. Nothing is ever written to the desktop now.
/// </summary>
public static class DesktopRollingLog
{
    // 10 MB active segment, up to 10 rolled segments per local calendar day.
    public const long MaxActiveFileBytes = 10L * 1024 * 1024;
    public const int MaxRolledFilesPerLocalDay = 10;

    /// <summary>Pre-defined stems for the three Rynth products (one file each).</summary>
    public const string StemEngine = "RynthCore";
    public const string StemLauncher = "RynthCore-Launcher";
    public const string StemInjector = "RynthCore-Injector";

    /// <summary>The desktop folder the old builds wrote rolled files into.</summary>
    internal const string OldDesktopArchiveFolder = "RynthLogs";

    private static readonly object Gate = new();
    private static string? _logDir;
    private static bool _oldDesktopFilesMoved;

    /// <summary>Tests only: write here instead of RynthCore's Logs folder, and leave the real desktop alone.</summary>
    internal static string? DirectoryOverride { get; set; }

    /// <summary>
    /// Where the logs go: RynthCore's Logs folder, or <c>%LOCALAPPDATA%\RynthCore\Logs</c> when that
    /// folder can't be created (an install folder without write access). Never the desktop.
    /// </summary>
    public static string LogDirectory => DirectoryOverride ?? (_logDir ??= PickLogDirectory());

    /// <param name="fileStem">File name without extension, e.g. <see cref="StemEngine"/>.</param>
    public static void AppendLine(string fileStem, string line)
    {
        string stem = SanitizeStem(fileStem);
        string text = line ?? string.Empty;
        if (text.Length > 0 && text[^1] is not '\n' and not '\r')
            text += Environment.NewLine;

        lock (Gate)
        {
            try
            {
                string dir = LogDirectory;
                Directory.CreateDirectory(dir);

                if (!_oldDesktopFilesMoved && DirectoryOverride == null)
                {
                    _oldDesktopFilesMoved = true;
                    MoveOldDesktopFiles(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), dir);
                }

                string active = Path.Combine(dir, stem + ".log");
                if (File.Exists(active) && new FileInfo(active).Length + Encoding.UTF8.GetByteCount(text) > MaxActiveFileBytes)
                    RotateToArchive(dir, stem, active);

                using var stream = new FileStream(active, FileMode.Append, FileAccess.Write, FileShare.Read);
                var bytes = Encoding.UTF8.GetBytes(text);
                stream.Write(bytes, 0, bytes.Length);
            }
            catch
            {
                // Intentionally silent: logging must not crash host.
            }
        }
    }

    private static string PickLogDirectory()
    {
        try
        {
            string dir = RynthInstallPaths.CoreLogsDir;
            Directory.CreateDirectory(dir);
            return dir;
        }
        catch
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RynthCore", "Logs");
        }
    }

    /// <summary>
    /// Moves the files older builds left on <paramref name="desktopDir"/> into <paramref name="logDir"/>:
    /// the active <c>{stem}.log</c> of each known stem and the <c>{stem}-roll-*.log</c> files in
    /// <c>RynthLogs</c>; then removes <c>RynthLogs</c> if nothing else is in it. Only names this class
    /// writes are touched, and a file is moved, never deleted. Never throws.
    /// </summary>
    internal static void MoveOldDesktopFiles(string desktopDir, string logDir)
    {
        if (string.IsNullOrWhiteSpace(desktopDir) || !Directory.Exists(desktopDir)) return;
        if (string.Equals(Path.GetFullPath(desktopDir).TrimEnd('\\', '/'), Path.GetFullPath(logDir).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase))
            return;

        foreach (string stem in new[] { StemLauncher, StemInjector, StemEngine })
        {
            string old = Path.Combine(desktopDir, stem + ".log");
            if (!File.Exists(old)) continue;
            // The old file goes in as a dated "-desktop" copy, so it never mixes into today's active log.
            string stamp = SafeWriteTime(old);
            MoveNoOverwrite(old, Path.Combine(logDir, $"{stem}-desktop-{stamp}.log"));
        }

        string oldArchive = Path.Combine(desktopDir, OldDesktopArchiveFolder);
        if (!Directory.Exists(oldArchive)) return;
        try
        {
            foreach (string stem in new[] { StemLauncher, StemInjector, StemEngine })
                foreach (string f in Directory.GetFiles(oldArchive, stem + "-roll-*.log", SearchOption.TopDirectoryOnly))
                    MoveNoOverwrite(f, Path.Combine(logDir, Path.GetFileName(f)));

            if (!Directory.EnumerateFileSystemEntries(oldArchive).Any())
                Directory.Delete(oldArchive, recursive: false);
        }
        catch
        {
            // Left as it was; the next launcher run tries again.
        }
    }

    private static string SafeWriteTime(string path)
    {
        try { return File.GetLastWriteTime(path).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture); }
        catch { return DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture); }
    }

    // Moves source to dest; when dest is taken, picks dest-2, dest-3, ... Leaves the source in place on failure.
    private static void MoveNoOverwrite(string source, string dest)
    {
        try
        {
            string target = dest;
            string stemPart = Path.Combine(Path.GetDirectoryName(dest) ?? "", Path.GetFileNameWithoutExtension(dest));
            string ext = Path.GetExtension(dest);
            for (int n = 2; File.Exists(target) && n < 100; n++)
                target = $"{stemPart}-{n}{ext}";
            if (File.Exists(target)) return;
            File.Move(source, target, overwrite: false);
        }
        catch
        {
            // e.g. the file is open in an editor: leave it, the next run tries again.
        }
    }

    // Moves the current active file aside; trims same-day rolled files for this stem first.
    private static void RotateToArchive(string dir, string stem, string activePath)
    {
        string ymd = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string prefix = stem + "-roll-" + ymd + "-";

        PruneOldestRolledForPrefix(dir, prefix);

        string destName = prefix + DateTime.Now.ToString("HHmmssfff", CultureInfo.InvariantCulture) + ".log";
        string destPath = Path.Combine(dir, destName);
        if (File.Exists(destPath)) File.Delete(destPath);
        try
        {
            File.Move(activePath, destPath, overwrite: false);
        }
        catch
        {
            try
            {
                if (File.Exists(destPath)) File.Delete(destPath);
            }
            catch
            {
                // ignore
            }

            if (File.Exists(activePath)) File.Delete(activePath);
        }
    }

    // Ensures that after a new file with this prefix is created, at most MaxRolledFilesPerLocalDay rolled files for this prefix+day exist.
    private static void PruneOldestRolledForPrefix(string dir, string prefix)
    {
        if (!Directory.Exists(dir)) return;

        var todaysRolled = new DirectoryInfo(dir)
            .GetFiles(prefix + "*.log", SearchOption.TopDirectoryOnly)
            .OrderBy(f => f.CreationTimeUtc)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Delete oldest rolled segments until a new one would not exceed the daily cap.
        while (todaysRolled.Count >= MaxRolledFilesPerLocalDay)
        {
            try
            {
                todaysRolled[0].Delete();
                todaysRolled.RemoveAt(0);
            }
            catch
            {
                break;
            }
        }
    }

    private static string SanitizeStem(string? stem)
    {
        if (string.IsNullOrWhiteSpace(stem)) return "RynthLog";
        var invalid = Path.GetInvalidFileNameChars();
        var b = new StringBuilder(stem.Length);
        foreach (var ch in stem.Trim())
        {
            if (!invalid.Contains(ch) && ch != Path.DirectorySeparatorChar && ch != Path.AltDirectorySeparatorChar)
                b.Append(ch);
        }

        string t = b.ToString();
        return t.Length == 0 ? "RynthLog" : t;
    }
}
