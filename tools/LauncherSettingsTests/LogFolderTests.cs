using RynthCore;

namespace LauncherSettingsTests;

/// <summary>
/// The launcher log (src\RynthCore.DesktopLog\DesktopRollingLog.cs) lives in RynthCore's Logs folder,
/// not on the desktop, and the files older builds left on the desktop are moved there once
/// (a 2026-12-18 #rynthsuite report). Temp folders only: the real desktop is never touched.
/// </summary>
internal static partial class Program
{
    private static void RunLogFolderScenarios(string root)
    {
        Scenario("launcher log: written to its log folder, nothing on the desktop", root, () =>
        {
            string logs = Path.Combine(_dir, "Logs");
            DesktopRollingLog.DirectoryOverride = logs;
            try
            {
                DesktopRollingLog.AppendLine(DesktopRollingLog.StemLauncher, "hello");
                string active = Path.Combine(logs, "RynthCore-Launcher.log");
                Check(File.Exists(active) && File.ReadAllText(active).Contains("hello"), "the line lands in Logs\\RynthCore-Launcher.log");
                Check(!Directory.Exists(Path.Combine(logs, DesktopRollingLog.OldDesktopArchiveFolder)), "no RynthLogs folder is made");
                Check(Directory.GetFileSystemEntries(logs).Length == 1, "only the one log file is made");
            }
            finally { DesktopRollingLog.DirectoryOverride = null; }
        });

        Scenario("launcher log: the real folder is RynthCore's Logs folder", root, () =>
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string dir = DesktopRollingLog.LogDirectory;
            Check(!string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), Path.GetFullPath(desktop).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase),
                "the log folder is not the desktop: " + dir);
            Check(dir.EndsWith(@"\Logs", StringComparison.OrdinalIgnoreCase), "the log folder is a Logs folder: " + dir);
        });

        Scenario("launcher log: files left on the desktop are moved, the empty RynthLogs goes", root, () =>
        {
            string desk = Path.Combine(_dir, "Desktop");
            string logs = Path.Combine(_dir, "Logs");
            Directory.CreateDirectory(desk);
            Directory.CreateDirectory(logs);
            File.WriteAllText(Path.Combine(desk, "RynthCore-Launcher.log"), "old launcher lines");
            File.WriteAllText(Path.Combine(desk, "notes.txt"), "the player's own file");
            Directory.CreateDirectory(Path.Combine(desk, "RynthLogs"));
            File.WriteAllText(Path.Combine(logs, "RynthCore-Launcher.log"), "today");

            DesktopRollingLog.MoveOldDesktopFiles(desk, logs);

            Check(!File.Exists(Path.Combine(desk, "RynthCore-Launcher.log")), "the desktop RynthCore-Launcher.log is gone from the desktop");
            string[] moved = Directory.GetFiles(logs, "RynthCore-Launcher-desktop-*.log");
            Check(moved.Length == 1 && File.ReadAllText(moved[0]) == "old launcher lines", "it is in Logs as a -desktop- copy, contents kept");
            Check(File.ReadAllText(Path.Combine(logs, "RynthCore-Launcher.log")) == "today", "the active log is not overwritten");
            Check(!Directory.Exists(Path.Combine(desk, "RynthLogs")), "the empty RynthLogs folder is removed");
            Check(File.Exists(Path.Combine(desk, "notes.txt")), "a file that isn't ours stays on the desktop");
        });

        Scenario("launcher log: rolled files in RynthLogs are moved; a folder with other files stays", root, () =>
        {
            string desk = Path.Combine(_dir, "Desktop");
            string logs = Path.Combine(_dir, "Logs");
            string old = Path.Combine(desk, "RynthLogs");
            Directory.CreateDirectory(old);
            Directory.CreateDirectory(logs);
            File.WriteAllText(Path.Combine(old, "RynthCore-Launcher-roll-20261201-120000000.log"), "rolled");
            File.WriteAllText(Path.Combine(old, "mine.txt"), "the player's own file");

            DesktopRollingLog.MoveOldDesktopFiles(desk, logs);

            Check(File.Exists(Path.Combine(logs, "RynthCore-Launcher-roll-20261201-120000000.log")), "the rolled file is moved to Logs");
            Check(Directory.Exists(old) && File.Exists(Path.Combine(old, "mine.txt")), "RynthLogs stays while it holds a file that isn't ours");

            File.WriteAllText(Path.Combine(desk, "RynthCore-Launcher.log"), "a");
            DesktopRollingLog.MoveOldDesktopFiles(desk, logs);
            File.WriteAllText(Path.Combine(desk, "RynthCore-Launcher.log"), "b");
            File.SetLastWriteTime(Path.Combine(desk, "RynthCore-Launcher.log"),
                File.GetLastWriteTime(Directory.GetFiles(logs, "RynthCore-Launcher-desktop-*.log")[0]));
            DesktopRollingLog.MoveOldDesktopFiles(desk, logs);
            Check(Directory.GetFiles(logs, "RynthCore-Launcher-desktop-*.log").Length == 2, "a second desktop copy with the same time gets its own name");
        });

        Scenario("launcher log: a missing desktop is fine", root, () =>
        {
            DesktopRollingLog.MoveOldDesktopFiles(Path.Combine(_dir, "no-such-desktop"), Path.Combine(_dir, "Logs"));
            Check(true, "no throw");
        });
    }
}
