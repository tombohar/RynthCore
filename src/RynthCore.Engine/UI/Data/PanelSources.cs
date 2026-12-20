// ============================================================================
//  RynthCore.Engine - UI/Data/PanelSources.cs
//  Hub sources for the P1 panels (Log, Tracker). Both faces of a panel read
//  the same snapshot; display strings are formatted here, on the pump thread,
//  so drawing allocates nothing.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace RynthCore.Engine.UI.Data;

/// <summary>The engine's recent-log ring with the sequence number of its last line.</summary>
internal sealed record LogSnapshot(string[] Lines, long LastSeq)
{
    /// <summary>Sequence number of Lines[0].</summary>
    public long FirstSeq => LastSeq - Lines.Length + 1;
}

internal sealed class LogSource : UiSource<LogSnapshot>
{
    public LogSource() : base("Log", periodMs: 1000) { }

    protected internal override void Poll()
    {
        if (Current is { } cur && cur.Value.LastSeq == EntryPoint.RecentLogSeq) return;
        string[] lines = EntryPoint.GetRecentLogLines(out long lastSeq);
        Publish(new LogSnapshot(lines, lastSeq));
    }
}
