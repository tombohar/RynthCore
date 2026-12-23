// ============================================================================
//  RynthCore.Engine - UI/Data/ChatTalkTargets.cs
//  The chat's target menu (retail's "talk focus" menu): who a line typed in
//  RynthChat without a command goes to. The values are the client's own talk
//  focus numbers, read from acclient.exe: the send switch in
//  ClientCommunicationSystem's outgoing chat (0x005821A0), the bits
//  FUN_0056F400 sets for the rooms (HearGeneralChat 8, HearTradeChat 9,
//  HearLFGChat 10, HearRoleplayChat 11, HearSocietyChat 12, IsOlthoi 13) and
//  gmMainChatUI::HandleSelection. The commands are the client's own too (its
//  command table at 0x0057FC00..0x00586340).
//  Pure: tools/ChatTellTests compiles this file.
// ============================================================================

using System;
using System.Numerics;
using RynthCore.Engine.Compatibility;

namespace RynthCore.Engine.UI.Data;

/// <summary>Who plain chat text goes to. The numbers are the client's talk focus values.</summary>
internal enum TalkTarget
{
    /// <summary>The menu's Squelch row: an action, never the current target.</summary>
    Squelch = 0,
    All = 1,
    Selected = 2,
    Fellows = 3,
    Patron = 4,
    Monarch = 5,
    Vassals = 6,
    Allegiance = 7,
    General = 8,
    Trade = 9,
    Lfg = 10,
    Roleplay = 11,
    Society = 12,
    Olthoi = 13,
}

/// <summary>
/// What can be talked to right now: the client's enabled bits (bit n = target n) and its own
/// current focus, when they could be read, and the name /tell would address ("" for none).
/// </summary>
internal sealed record TalkState(bool Known, uint Mask, uint ClientFocus, string SelectedName, bool SelectedIsPlayer)
{
    public static readonly TalkState Unknown = new(false, 0, 0, "", false);
}

internal static class ChatTalkTargets
{
    /// <summary>The menu's two columns, row by row as the client lays them out.</summary>
    public static readonly (TalkTarget Left, TalkTarget Right)[] Rows =
    {
        (TalkTarget.Squelch, TalkTarget.Monarch),
        (TalkTarget.Selected, TalkTarget.Patron),
        (TalkTarget.All, TalkTarget.Vassals),
        (TalkTarget.Fellows, TalkTarget.Allegiance),
        (TalkTarget.General, TalkTarget.Trade),
        (TalkTarget.Lfg, TalkTarget.Roleplay),
        (TalkTarget.Society, TalkTarget.Olthoi),
    };

    /// <summary>The mouse is on the target button (min to max as last drawn; both zero: not drawn yet).</summary>
    public static bool OverButton(Vector2 mouse, Vector2 min, Vector2 max) =>
        max.X > min.X && mouse.X >= min.X && mouse.X < max.X && mouse.Y >= min.Y && mouse.Y < max.Y;

    /// <summary>The menu's text.</summary>
    public static string Label(TalkTarget t) => t switch
    {
        TalkTarget.Squelch => "Squelch (ignore)",
        TalkTarget.Selected => "Tell to Selected",
        TalkTarget.Fellows => "Tell to Fellows",
        TalkTarget.Patron => "Tell to Patron",
        TalkTarget.Monarch => "Tell to Monarch",
        TalkTarget.Vassals => "Tell to Vassals",
        TalkTarget.Allegiance => "Tell to Allegiance",
        TalkTarget.General => "Tell to General Chat",
        TalkTarget.Trade => "Tell to Trade Chat",
        TalkTarget.Lfg => "Tell to LFG Chat",
        TalkTarget.Roleplay => "Tell to Roleplay Chat",
        TalkTarget.Society => "Tell to Society Chat",
        TalkTarget.Olthoi => "Tell to Olthoi Chat",
        _ => "Chat to All",
    };

    /// <summary>The button's text.</summary>
    public static string ShortLabel(TalkTarget t) => t switch
    {
        TalkTarget.Selected => "Selected",
        TalkTarget.Fellows => "Fellows",
        TalkTarget.Patron => "Patron",
        TalkTarget.Monarch => "Monarch",
        TalkTarget.Vassals => "Vassals",
        TalkTarget.Allegiance => "Allegiance",
        TalkTarget.General => "General",
        TalkTarget.Trade => "Trade",
        TalkTarget.Lfg => "LFG",
        TalkTarget.Roleplay => "Roleplay",
        TalkTarget.Society => "Society",
        TalkTarget.Olthoi => "Olthoi",
        _ => "All",
    };

    /// <summary>The client command that sends to a target; "" where there is none (All, Selected, Squelch).</summary>
    public static string Command(TalkTarget t) => t switch
    {
        TalkTarget.Fellows => "/f",
        TalkTarget.Patron => "/patron",
        TalkTarget.Monarch => "/monarch",
        TalkTarget.Vassals => "/vassals",
        TalkTarget.Allegiance => "/a",
        TalkTarget.General => "/general",
        TalkTarget.Trade => "/trade",
        TalkTarget.Lfg => "/lfg",
        TalkTarget.Roleplay => "/roleplay",
        TalkTarget.Society => "/society",
        TalkTarget.Olthoi => "/olthoi",
        _ => "",
    };

    /// <summary>
    /// Whether a row can be picked. All always can. Selected needs someone /tell can address: the
    /// client's own bit 2 is also on for a selected item, so it isn't used. The rest go by the
    /// client's bits, and are off while those can't be read.
    /// </summary>
    public static bool IsEnabled(TalkTarget t, TalkState state) => t switch
    {
        TalkTarget.All => true,
        TalkTarget.Selected => state.SelectedName.Length > 0,
        TalkTarget.Squelch => state.SelectedIsPlayer && state.SelectedName.Length > 0,
        >= TalkTarget.Fellows and <= TalkTarget.Olthoi => state.Known && (state.Mask & (1u << (int)t)) != 0,
        _ => false,
    };

    /// <summary>
    /// The target to keep: <paramref name="current"/>, or All once it can't be used any more. While a
    /// line is half typed it is kept (<paramref name="lineStarted"/>), so words meant for the
    /// fellowship aren't said aloud because it broke up a moment before Enter; Route stops those.
    /// </summary>
    public static TalkTarget Keep(TalkTarget current, TalkState state, bool lineStarted) =>
        lineStarted || IsEnabled(current, state) ? current : TalkTarget.All;

    /// <summary>
    /// True for plain words, which the target applies to. A '/' or '@' line, and AC's emote forms
    /// ("; text", ": text", "*wave*"), go where they always did.
    /// </summary>
    public static bool IsPlainText(string? line)
    {
        string t = (line ?? "").Trim();
        return t.Length > 0 && t[0] is not ('/' or '@') && !ChatLineRoute.IsAcEmoteLine(t);
    }

    /// <summary>
    /// The line to send for what was typed: unchanged for a command, an emote or Chat to All, else
    /// the client's command for the target. False when the target can't be used now: nothing is to
    /// be sent (it must not come out as speech instead).
    /// </summary>
    public static bool TryRoute(string typed, TalkTarget target, TalkState state, out string line)
    {
        line = typed;
        if (target is TalkTarget.All or TalkTarget.Squelch || !IsPlainText(typed)) return true;
        if (!IsEnabled(target, state)) return false;
        string text = typed.Trim();
        line = target == TalkTarget.Selected ? $"/tell {state.SelectedName}, {text}" : $"{Command(target)} {text}";
        return true;
    }

    /// <summary>The log line for the client's values (the menu logs it when they change).</summary>
    public static string Describe(TalkState state)
    {
        if (!state.Known) return "client values unreadable (only Chat to All and Tell to Selected available)";
        var on = new System.Text.StringBuilder();
        for (int i = (int)TalkTarget.Fellows; i <= (int)TalkTarget.Olthoi; i++)
            if ((state.Mask & (1u << i)) != 0) on.Append(on.Length == 0 ? "" : ", ").Append(i).Append('=').Append(ShortLabel((TalkTarget)i));
        return $"mask=0x{state.Mask:X8}, client focus={state.ClientFocus}, enabled: {(on.Length == 0 ? "none" : on.ToString())}";
    }
}
