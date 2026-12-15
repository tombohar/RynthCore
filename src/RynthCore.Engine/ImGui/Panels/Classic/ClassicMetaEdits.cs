// ============================================================================
//  RynthCore.Engine - ImGui/Panels/Classic/ClassicMetaEdits.cs
//  How the Classic look's Meta tab changes the meta (its rules are edited in the
//  Edit Meta Rule window, MetaFace.RuleWindow.cs) with the Meta panel's own
//  commands (MetaCommands: add_rule, update_rule, delete_rule, duplicate_rule, move_rule, set_rule_enabled, set_state, save_file),
//  sent the Meta panel's way: the file is backed up before the first change of
//  a session (MetaBackupPlan.Shared, the plan the Meta panel uses too), and the
//  status line waits for RynthAi's answer (MetaSaveWatch). AC thread only.
// ============================================================================

using System;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.ImGuiBackend.Panels.Classic;

internal static class ClassicMetaEdits
{
    private static readonly MetaSaveWatch Watch = new();
    private static string _notice = string.Empty;

    private static long NowMs => Environment.TickCount64;

    /// <summary>The Meta tab opened: a new editing session (the next change backs the file up again).</summary>
    public static void NewSession()
    {
        MetaBackupPlan.Shared.NewSession();
        Watch.Reset();
        _notice = string.Empty;
    }

    /// <summary>Sends a change to the loaded meta; <paramref name="notice"/> is what the status line says once it's saved.</summary>
    public static void Send(MetaPayload d, MetaCmd cmd, string notice)
    {
        if (MetaBackupPlan.Shared.Before(d.CurrentMetaPath) is { } b) MetaCommands.Backup(b.File, b.Backup);
        MetaCommands.Send(cmd);
        Watch.Sent(NowMs, d.SaveResult?.Seq ?? 0, MetaCommands.Undelivered);
        _notice = notice;
    }

    /// <summary>A change was sent and RynthAi hasn't answered yet: the rules shown are the old ones.</summary>
    public static bool Busy(MetaPayload d) => Watch.State(NowMs, d.SaveResult, MetaCommands.Undelivered) == MetaSaveState.Saving;

    /// <summary>A note for the status line that isn't a save ("Pick a rule first", a refused name).</summary>
    public static void Note(string text) => _notice = text;

    /// <summary>The status line: saving, why a change wasn't saved, or the last change's note.</summary>
    public static (string Text, uint Color, string Tip) Status(MetaPayload? d)
    {
        if (d == null) return ("Waiting for RynthAi…", ClassicKit.Dim, "RynthAi hasn't sent the meta yet.");
        MetaSaveState state = Watch.State(NowMs, d.SaveResult, MetaCommands.Undelivered);
        string saved = d.SaveResult?.Text ?? string.Empty;
        return state switch
        {
            MetaSaveState.Saving => ("Saving…", ClassicKit.Dim, "RynthAi is writing the change to the meta file."),
            MetaSaveState.Failed => (saved.Length > 0 ? saved : "Not saved", ClassicKit.Red, "RynthAi didn't apply or couldn't write the change."),
            MetaSaveState.NotSent => ("Not saved: RynthAi didn't get the change", ClassicKit.Red,
                "The change never reached RynthAi (it isn't loaded, or is too old). Reload RynthAi and make the change again."),
            MetaSaveState.Unconfirmed => ("Not confirmed yet", ClassicKit.Amber,
                "RynthAi hasn't confirmed the last change. If this stays, check the rule after reopening the meta."),
            _ => (_notice, ClassicKit.Text, saved.Length > 0 ? saved : "Every change saves to the meta file on its own."),
        };
    }
}
