// ============================================================================
//  RynthCore.Headless - Session/GameSession.cs
//  What the plugin host needs from a game session, whoever owns the server
//  connection:
//    ClientSession          our own headless client;
//    Adapter/RemoteSession  somebody else's client, over the adapter protocol.
//
//  Here: the world model, the player's actions (each encoded once and handed to
//  SendAction, which the subclass numbers or passes on) and the chat lines the
//  server's messages carry. Movement is abstract: a headless client walks itself,
//  a connected client is asked to press its keys.
// ============================================================================

using RynthCore.Headless.Messages;
using RynthCore.Headless.Net;
using RynthCore.Headless.World;
using RynthCore.PluginSdk.Net;

namespace RynthCore.Headless.Session;

public abstract class GameSession
{
    private readonly Func<long> _clock;

    protected GameSession(Func<long> nowMs)
    {
        _clock = nowMs;
        World = new WorldState(nowMs);
    }

    public SessionState State { get; private set; } = SessionState.Idle;
    public WorldState World { get; }
    public string WorldName { get; protected set; } = "";

    /// <summary>The session clock (ms), for the host's timers.</summary>
    public long NowMs => _clock();

    /// <summary>When <see cref="State"/> last changed, on the session clock.</summary>
    protected long StateSinceMs { get; private set; }

    /// <summary>The server's clock now (0 before the first sync).</summary>
    public abstract double ServerTimeNow { get; }

    /// <summary>Ground speed in m/s, from the run rate the server echoes.</summary>
    public float MoveSpeed => MotionCommand.RunSpeed * (World.PlayerRunRate ?? 1f);

    public event Action<SessionState>? StateChanged;
    public event Action<ChatLine>? Chat;
    /// <summary>Every whole server message (opcode first), before the session handles it.</summary>
    public event Action<uint, ReadOnlyMemory<byte>>? RawMessage;
    /// <summary>A game action (its type) a connected client sent by itself, not through this session.</summary>
    public event Action<uint>? OwnAction;
    /// <summary>
    /// A game action this session asked a connected client to send that the client did not start
    /// (action type, ActionStatus 1 busy / 2 refused / 3 failed to send, the client's AC error code or 0).
    /// </summary>
    public event Action<uint, int, uint>? ActionFailed;

    // ── movement ────────────────────────────────────────────────────────────

    /// <summary>Whether this session can walk and turn the character (a connected client may not offer it).</summary>
    public virtual bool CanMove => true;
    public virtual bool CanJump => true;

    public abstract void SetAutoRun(bool on);
    public abstract bool SetDriveMotion(uint motion, bool on, bool run = true);
    public abstract void StopCompletely();
    public abstract void FaceHeading(float headingDegrees);
    public abstract void Jump(float extent, float vx, float vy, float vz);

    // ── actions ─────────────────────────────────────────────────────────────

    /// <summary>Sends a game action (type + payload; the sequence number is the sender's).</summary>
    protected abstract void SendAction(uint type, ReadOnlySpan<byte> payload);

    /// <summary>A game action built elsewhere (an adapter relay, the trade and vendor calls), numbered like our own.</summary>
    public void SendGameAction(uint type, ReadOnlySpan<byte> payload) => SendAction(type, payload);

    public void Use(uint obj) => SendAction(ActionType.Use, GameActions.Use(obj));
    public void UseOn(uint source, uint target) => SendAction(ActionType.UseWithTarget, GameActions.UseWithTarget(source, target));
    public void Identify(uint obj) => SendAction(ActionType.IdentifyObject, GameActions.Identify(obj));
    public void QueryHealth(uint obj) => SendAction(ActionType.QueryHealth, GameActions.QueryHealth(obj));
    public void SetCombatMode(uint mode) => SendAction(ActionType.ChangeCombatMode, GameActions.ChangeCombatMode(mode));

    /// <summary>Casts on a target (the player's own id for self spells), or untargeted when target is 0.</summary>
    public void Cast(uint spell, uint target)
    {
        if (target == 0) SendAction(ActionType.CastUntargeted, GameActions.CastUntargeted(spell));
        else SendAction(ActionType.CastTargeted, GameActions.CastTargeted(target, spell));
    }

    public void MeleeAttack(uint target, uint height = AttackHeight.Medium, float power = 0.5f)
        => SendAction(ActionType.MeleeAttack, GameActions.MeleeAttack(target, height, power));
    public void MissileAttack(uint target, uint height = AttackHeight.Medium, float accuracy = 0.5f)
        => SendAction(ActionType.MissileAttack, GameActions.MissileAttack(target, height, accuracy));
    public void CancelAttack() => SendAction(ActionType.CancelAttack, ReadOnlySpan<byte>.Empty);

    public void MoveItem(uint item, uint container, int placement)
        => SendAction(ActionType.PutItemInContainer, GameActions.PutItemInContainer(item, container, placement));
    public void Wield(uint item, uint equipMask) => SendAction(ActionType.GetAndWieldItem, GameActions.GetAndWield(item, equipMask));
    public void Drop(uint item) => SendAction(ActionType.DropItem, GameActions.Drop(item));
    public void Salvage(uint tool, IReadOnlyList<uint> items) => SendAction(ActionType.Salvage, GameActions.Salvage(tool, items));
    public void Give(uint target, uint item, int amount = 1) => SendAction(ActionType.GiveObjectRequest, GameActions.Give(target, item, amount));
    public void Merge(uint from, uint to, int amount) => SendAction(ActionType.StackableMerge, GameActions.Merge(from, to, amount));
    public void Split(uint stack, uint container, int placement, int amount)
        => SendAction(ActionType.StackableSplitToContainer, GameActions.SplitToContainer(stack, container, placement, amount));
    public void StopViewing(uint container) => SendAction(ActionType.NoLongerViewingContents, GameActions.NoLongerViewing(container));
    /// <summary>The fellowship now, and each member as its vitals change from now on (what AC's Fellowship panel asks for).</summary>
    public void RequestFellowshipUpdates() => SendAction(ActionType.FellowshipUpdateRequest, GameActions.FellowshipUpdateRequest(true));
    public void RecallLifestone() => SendAction(ActionType.TeleToLifestone, ReadOnlySpan<byte>.Empty);
    public void ConfirmationResponse(uint type, uint context, bool accept)
        => SendAction(ActionType.ConfirmationResponse, GameActions.ConfirmationResponse(type, context, accept));

    /// <summary>Local chat (or an @command).</summary>
    public void Say(string text)
    {
        if (State != SessionState.InWorld) throw new InvalidOperationException("not in world");
        SendAction(GameActionType.Talk, LoginMessages.TalkPayload(text));
    }

    /// <summary>/tell: game action 0x005D (message, then the target's name).</summary>
    public void Tell(string target, string message)
        => SendAction(0x005D, new WireWriter(16 + message.Length + target.Length).String16L(message).String16L(target).ToArray());

    /// <summary>A tell to an object by its id: game action 0x0032 (message, then the id). An NPC hears it.</summary>
    public void TellById(uint target, string message)
        => SendAction(0x0032, new WireWriter(16 + message.Length).String16L(message).U32(target).ToArray());

    /// <summary>/emote: game action 0x01DF.</summary>
    public void Emote(string text) => SendAction(0x01DF, new WireWriter(8 + text.Length).String16L(text).ToArray());

    /// <summary>/me (soul emote): game action 0x01E1.</summary>
    public void SoulEmote(string text) => SendAction(0x01E1, new WireWriter(8 + text.Length).String16L(text).ToArray());

    // ── what the player sees (a connected client has a screen; we don't) ────

    internal virtual void ShowSelection(uint objectId) { }
    internal virtual void ShowChat(string text, int chatType) { }

    /// <summary>True when a player reads what ShowChat shows, so no line may be dropped.</summary>
    internal virtual bool HasChatWindow => false;

    // ── for subclasses ──────────────────────────────────────────────────────

    protected void SetState(SessionState s)
    {
        if (State == s) return;
        State = s;
        StateSinceMs = NowMs;
        StateChanged?.Invoke(s);
    }

    protected void RaiseRawMessage(uint opcode, ReadOnlyMemory<byte> message) => RawMessage?.Invoke(opcode, message);

    protected void RaiseOwnAction(uint type) => OwnAction?.Invoke(type);

    protected void RaiseActionFailed(uint type, int status, uint code) => ActionFailed?.Invoke(type, status, code);

    /// <summary>Raises <see cref="Chat"/> for a server message that carries a chat line.</summary>
    protected void ReadChat(ServerMessage msg)
    {
        ReadOnlySpan<byte> b = msg.Body;
        switch (msg.Opcode)
        {
            case Opcode.HearSpeech:
                if (HearSpeech.TryParse(b, out HearSpeech hs))
                    Chat?.Invoke(new ChatLine(hs.ChatType, hs.SenderName, hs.SenderId, hs.Text));
                break;

            case Opcode.HearRangedSpeech:
                if (HearRangedSpeech.TryParse(b, out HearRangedSpeech hr))
                    Chat?.Invoke(new ChatLine(hr.ChatType, hr.SenderName, hr.SenderId, hr.Text));
                break;

            case Opcode.HearEmote:
            case Opcode.HearSoulEmote:
                if (HearEmote.TryParse(b, msg.Opcode == Opcode.HearSoulEmote, out HearEmote he))
                    Chat?.Invoke(new ChatLine(0x0C, he.SenderName, he.SenderId, he.Text));
                break;

            case Opcode.ServerMessage:
                if (LoginMessages.TryParseServerMessage(b, out string text, out uint type))
                    Chat?.Invoke(new ChatLine(type, "", 0, text));
                break;

            case Opcode.GameEvent:
                ReadOnlySpan<byte> e = msg.EventBody;
                if (msg.EventType == GameEventType.HearDirectSpeech)
                {
                    if (HearDirectSpeech.TryParse(e, out HearDirectSpeech t))
                        Chat?.Invoke(new ChatLine(t.ChatType, t.SenderName, t.SenderId, t.Text));
                }
                else if (msg.EventType == GameEventType.ChannelBroadcast)
                {
                    if (ChannelBroadcast.TryParse(e, out ChannelBroadcast c))
                        Chat?.Invoke(new ChatLine(0x08, c.SenderName, 0, c.Text));
                }
                break;
        }
    }
}
