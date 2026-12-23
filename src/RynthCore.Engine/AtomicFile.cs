// ============================================================================
//  RynthCore.Engine - AtomicFile.cs
//  Settings writers save through here.
//
//  File.WriteAllText truncates the file first, then writes. A crash, a kill or
//  a second client saving the same file in that window left a half-written or
//  empty settings file, and the next load fell back to defaults (panels lost
//  their place, themes reset). Here the text goes to a temp file next to the
//  target (unique per process, since every client's engine can save), then is
//  swapped in with File.Replace (or a move when there is no file yet). A reader
//  or another client holding the file for a moment gets a few short retries.
//  The temp file never stays behind. Throws on failure, like File.Write*.
//
//  Same pattern as Plugins/EngineSettingsFile.WriteAtomic; this one is kept
//  free of other engine types so test projects can link it alone.
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace RynthCore.Engine;

internal static class AtomicFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Like File.WriteAllText (UTF-8, no BOM), but the old file stays whole until the new one is complete.</summary>
    public static void WriteAllText(string path, string? text, Encoding? encoding = null)
        => WriteAllBytes(path, (encoding ?? Utf8NoBom).GetBytes(text ?? string.Empty));

    /// <summary>Like File.WriteAllLines: each line followed by a newline.</summary>
    public static void WriteAllLines(string path, IEnumerable<string> lines, Encoding? encoding = null)
    {
        var sb = new StringBuilder();
        foreach (string line in lines)
            sb.Append(line).Append(Environment.NewLine);
        WriteAllText(path, sb.ToString(), encoding);
    }

    /// <summary>Like File.WriteAllBytes, written to a temp file and swapped in.</summary>
    public static void WriteAllBytes(string path, byte[] bytes)
    {
        string tmp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tmp, bytes);
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    if (File.Exists(path))
                        File.Replace(tmp, path, destinationBackupFileName: null);
                    else
                        File.Move(tmp, path, overwrite: true);
                    return;
                }
                catch (IOException) when (attempt < 4)
                {
                    Thread.Sleep(25 * attempt);
                }
                catch (UnauthorizedAccessException) when (attempt < 4)
                {
                    Thread.Sleep(25 * attempt);
                }
            }
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }
}
