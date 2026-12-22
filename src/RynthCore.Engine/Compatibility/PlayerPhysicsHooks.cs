using System;
using System.Runtime.InteropServices;

namespace RynthCore.Engine.Compatibility;

internal static class PlayerPhysicsHooks
{
    private const int PhysicsPositionOffset = 0x48;
    private const int PositionObjCellIdOffset = 0x04;
    private const int PositionQwOffset = 0x08;
    private const int PositionQxOffset = 0x0C;
    private const int PositionQyOffset = 0x10;
    private const int PositionQzOffset = 0x14;
    private const int PositionOriginXOffset = 0x3C;
    private const int PositionOriginYOffset = 0x40;
    private const int PositionOriginZOffset = 0x44;
    private const int ReferencePhysicsGetHeading = 0x00512010;
    private const int ReferencePhysicsSetHeading = 0x00514C60;

    // CPhysicsObj::m_pMovementManager lives at +0xC4 (same offset UB's Jumper uses).
    // The CMotionInterp pointer is the first field of MovementManager.
    private const int MovementManagerOffset = 0xC4;

    // CMotionInterp +0x80 = head of the sequenced/one-shot motion node list
    // (singly-linked, head=+0x80 / tail=+0x84; nodes popped+heap-freed as each
    // motion completes — confirmed via offline RE of acclient.exe: ctor 0x529810
    // zeroes it, pop sites 0x528AD0/0x528B40, stop-all 0x528A50). A spell-cast
    // wind-up/release gesture is queued here while it animates and the list
    // empties when it finishes. Locomotion enqueues here too (DoInterpretedMotion
    // 0x528F70, StopInterpretedMotion 0x529080 and StopCompletely 0x528A50 each add
    // an entry), so a non-empty list means "motions still to finish", not only a
    // gesture. The gates read ONLY the head pointer value and never dereference it,
    // so they are safe against AC freeing nodes; TryReadAnimQueue walks the list,
    // on the main thread, each node probed.
    private const int CMotionPendingMotionsHeadOffset = 0x80;

    // CMotionInterp::get_max_speed — Chorizite RVA 0x001278C0, our client is +0x1000
    // from Chorizite (confirmed via set_heading/get_heading/CommenceJump addresses).
    private const int ReferenceGetMaxSpeed = 0x005288C0;

    // Fields in CMotionInterp holding the "current motion command" for each
    // channel. Writing these right before DoJump tells the physics simulation
    // to launch the jump with that velocity baked in.
    private const int CMotionForwardIdOffset = 76;   // 0x4C
    private const int CMotionForwardSpeedOffset = 80; // 0x50
    private const int CMotionStrafeIdOffset = 84;    // 0x54
    private const int CMotionStrafeSpeedOffset = 88; // 0x58
    private const int CMotionTurnOffset = 92;        // 0x5C

    // Raw motion-command IDs the physics simulation reads from CMotionInterp.
    // Sourced from UB's UBHelper.Jumper — these are *not* the SetMotion IDs.
    private const int MotionIdForward = 0x44000007;
    private const int MotionIdBackward = 0x45000005;
    private const int MotionIdIdle = 0x41000003;
    private const int MotionIdSidestep = 0x6500000F;

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate float PhysicsGetHeadingDelegate(IntPtr physicsObjPtr);

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate void PhysicsSetHeadingDelegate(IntPtr physicsObjPtr, float headingDegrees, int sendEvent);

    [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
    private delegate double GetMaxSpeedDelegate(IntPtr cmotionInterpPtr);

    private static string _statusMessage = "Not probed yet.";
    private static PhysicsGetHeadingDelegate? _getHeading;
    private static PhysicsSetHeadingDelegate? _setHeading;
    private static GetMaxSpeedDelegate? _getMaxSpeed;

    public static bool IsInitialized { get; private set; }
    public static bool HasGetHeading => _getHeading != null;
    public static bool HasSetHeading => _setHeading != null;
    public static string StatusMessage => _statusMessage;

    public static bool Probe()
    {
        bool ready = SmartBoxLocator.Probe();
        IsInitialized = ready;
        _statusMessage = ready ? "Ready." : SmartBoxLocator.StatusMessage;

        if (ready)
        {
            BindPhysicsDelegates();
            RynthLog.Verbose($"Compat: player physics ready - smartbox candidates={SmartBoxLocator.CandidateCount}");
        }

        return ready;
    }

    // ── Player pose snapshot (2026-09-30 main-thread audit) ─────────────────────
    // The plugin pump (RynthAi nav / radar / Jumper / meta, RynthLua), Nav3DRenderer's
    // Clear/CommitFrame and UI threads read the player's pose and heading many times
    // a second. Read live off-thread that walked the SmartBox player (unprobed vtable
    // read), read cell and origin as separate loads (a landblock crossing could pair
    // the new cell with the old x/y, ~192 m off for a tick) and called AC's
    // CPhysicsObj::get_heading off-thread. The main thread now publishes one
    // consistent copy per frame (MainThreadSnapshots.Tick) under a seqlock: the
    // writer never waits and never allocates; readers retry a few times and fail
    // closed. Main-thread callers (GameMatrixCapture, MonsterHud, PlateDebuffs,
    // PlayerLifecycleLog) keep the live read.
    private static int _poseSeq;            // odd while the main thread is writing
    private static bool _poseValid;
    private static bool _poseHeadingValid;
    private static uint _poseCell;
    private static float _poseX, _poseY, _poseZ, _poseQw, _poseQx, _poseQy, _poseQz, _poseHeading;
    private static long _lastPosePublishTs;
    private static long _nextHeadingBindAttemptMs;
    private static readonly long PosePublishMinTicks = System.Diagnostics.Stopwatch.Frequency / 250; // <= 250 Hz

    /// <summary>
    /// Main thread only (MainThreadSnapshots.Tick). Reads the live pose and heading
    /// once and publishes them together. An unreadable player (portal, logout,
    /// char-select) publishes "invalid", so off-thread readers fail closed as the
    /// live read did.
    /// </summary>
    internal static void PublishPoseSnapshot(bool smartBoxReady)
    {
        if (!MainThreadGuard.IsOnMainThread())
            return;
        long ts = System.Diagnostics.Stopwatch.GetTimestamp();
        if (ts - _lastPosePublishTs < PosePublishMinTicks)
            return; // UseTime and EndScene both call in; once per few ms is plenty
        _lastPosePublishTs = ts;

        uint cell = 0;
        float x = 0, y = 0, z = 0, qw = 1f, qx = 0, qy = 0, qz = 0;
        // Not located: publish "no pose" without TryGetPlayer (which would re-run
        // the SmartBox probe's pattern scan on every call).
        bool ok = smartBoxReady &&
                  TryGetPlayerPoseLive(out cell, out x, out y, out z, out qw, out qx, out qy, out qz);
        float heading = 0f;
        bool headingOk = false;
        if (ok)
        {
            // Bind the heading thunk at most every 5 s while it is missing: the bind
            // runs a SmartBox probe + pattern resolve, far too heavy for every frame.
            if (_getHeading == null)
            {
                long now = Environment.TickCount64;
                if (now >= _nextHeadingBindAttemptMs)
                {
                    _nextHeadingBindAttemptMs = now + 5000;
                    EnsurePhysicsDelegates();
                }
            }
            if (_getHeading != null)
                headingOk = TryGetPlayerHeadingLive(out heading);
        }

        System.Threading.Interlocked.Increment(ref _poseSeq); // odd: writing
        _poseValid = ok;
        _poseHeadingValid = headingOk;
        _poseCell = cell;
        _poseX = x; _poseY = y; _poseZ = z;
        _poseQw = qw; _poseQx = qx; _poseQy = qy; _poseQz = qz;
        _poseHeading = heading;
        System.Threading.Interlocked.Increment(ref _poseSeq); // even: published
    }

    // Seqlock read. False when nothing valid is published, or (vanishingly rarely)
    // when the writer kept the lock for every retry.
    private static bool TryReadPoseSnapshot(out uint cell, out float x, out float y, out float z,
                                            out float qw, out float qx, out float qy, out float qz,
                                            out bool headingValid, out float heading)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            int s1 = System.Threading.Volatile.Read(ref _poseSeq);
            if ((s1 & 1) != 0)
            {
                System.Threading.Thread.SpinWait(8);
                continue;
            }
            bool valid = _poseValid;
            headingValid = _poseHeadingValid;
            cell = _poseCell;
            x = _poseX; y = _poseY; z = _poseZ;
            qw = _poseQw; qx = _poseQx; qy = _poseQy; qz = _poseQz;
            heading = _poseHeading;
            System.Threading.Interlocked.MemoryBarrier();
            if (System.Threading.Volatile.Read(ref _poseSeq) != s1)
                continue;
            if (!valid)
                break;
            return true;
        }
        cell = 0; x = y = z = 0; qw = 1f; qx = qy = qz = 0;
        headingValid = false; heading = 0;
        return false;
    }

    /// <summary>
    /// The per-frame main-thread pose copy (cell, cell-local origin, yaw quaternion
    /// qw/qz and GetPlayerHeading's value, 0 = East, counter-clockwise: see HeadingMath),
    /// read from any thread without calling into AC. headingValid is false while AC's
    /// get_heading isn't bound. False when nothing valid is published. Against a map
    /// bearing use <see cref="TryGetPlayerCompassSnapshot"/>.
    /// </summary>
    public static bool TryGetPlayerPoseSnapshot(out uint objCellId, out float x, out float y, out float z,
                                                out float qw, out float qz, out bool headingValid, out float heading)
        => TryReadPoseSnapshot(out objCellId, out x, out y, out z, out qw, out _, out _, out qz, out headingValid, out heading);

    /// <summary>Your compass heading (0 = North, clockwise) from the pose snapshot's quaternion; any thread, no AC call.</summary>
    public static bool TryGetPlayerCompassSnapshot(out float heading)
    {
        heading = 0;
        if (!TryReadPoseSnapshot(out _, out _, out _, out _, out float qw, out _, out _, out float qz, out _, out _))
            return false;
        heading = HeadingMath.CompassFromYaw(qw, qz);
        return true;
    }

    public static bool TryGetPlayerPose(
        out uint objCellId,
        out float x,
        out float y,
        out float z,
        out float qw,
        out float qx,
        out float qy,
        out float qz)
    {
        // Off AC's main thread: the per-frame main-thread copy (one consistent
        // cell/origin/quaternion set, at most a frame old).
        if (!MainThreadGuard.IsOnMainThread())
            return TryReadPoseSnapshot(out objCellId, out x, out y, out z, out qw, out qx, out qy, out qz, out _, out _);

        return TryGetPlayerPoseLive(out objCellId, out x, out y, out z, out qw, out qx, out qy, out qz);
    }

    // Live pose read. Page-probes every field. Called on the main thread (the
    // snapshot publisher and main-thread callers of TryGetPlayerPose).
    private static bool TryGetPlayerPoseLive(
        out uint objCellId,
        out float x,
        out float y,
        out float z,
        out float qw,
        out float qx,
        out float qy,
        out float qz)
    {
        objCellId = 0;
        x = y = z = 0;
        qw = 1f;
        qx = qy = qz = 0;

        if (!SmartBoxLocator.TryGetPlayer(out IntPtr player, out _, out string failure))
        {
            _statusMessage = failure;
            return false;
        }

        try
        {
            // Deep-audit finding #3/#14/#15 pattern (2026-06-18): this is called
            // off-thread (plugin/UI, e.g. RynthVision's InspectTerrain from the
            // Avalonia UI thread) as well as from the main-thread render path, so
            // a torn/freed player pointer must fail closed instead of risking an
            // uncatchable NativeAOT AV. Probe every dereference with
            // IsReadablePointer before reading it; try/catch alone is not enough.
            IntPtr pos = player + PhysicsPositionOffset;

            if (!ClientObjectHooks.IsReadablePointer(pos + PositionObjCellIdOffset) ||
                !ClientObjectHooks.IsReadablePointer(pos + PositionQwOffset) ||
                !ClientObjectHooks.IsReadablePointer(pos + PositionQxOffset) ||
                !ClientObjectHooks.IsReadablePointer(pos + PositionQyOffset) ||
                !ClientObjectHooks.IsReadablePointer(pos + PositionQzOffset) ||
                !ClientObjectHooks.IsReadablePointer(pos + PositionOriginXOffset) ||
                !ClientObjectHooks.IsReadablePointer(pos + PositionOriginYOffset) ||
                !ClientObjectHooks.IsReadablePointer(pos + PositionOriginZOffset))
            {
                _statusMessage = "Player position struct not readable.";
                return false;
            }

            objCellId = unchecked((uint)Marshal.ReadInt32(pos + PositionObjCellIdOffset));
            qw = ReadFloat(pos + PositionQwOffset);
            qx = ReadFloat(pos + PositionQxOffset);
            qy = ReadFloat(pos + PositionQyOffset);
            qz = ReadFloat(pos + PositionQzOffset);
            x = ReadFloat(pos + PositionOriginXOffset);
            y = ReadFloat(pos + PositionOriginYOffset);
            z = ReadFloat(pos + PositionOriginZOffset);

            IsInitialized = true;
            _statusMessage = "Ready.";
            return true;
        }
        catch (Exception ex)
        {
            _statusMessage = ex.Message;
            return false;
        }
    }

    public static bool TryGetPlayerHeading(out float headingDegrees)
    {
        // Off AC's main thread (host GetPlayerHeadingFn on the pump: Jumper, radar,
        // dungeon map, AutoVendor): the heading the main thread read with AC's own
        // get_heading this frame. Never calls into AC from here.
        if (!MainThreadGuard.IsOnMainThread())
        {
            if (TryReadPoseSnapshot(out _, out _, out _, out _, out _, out _, out _, out _, out bool hv, out float h) && hv)
            {
                headingDegrees = h;
                return true;
            }
            headingDegrees = 0;
            return false;
        }

        return TryGetPlayerHeadingLive(out headingDegrees);
    }

    // Main thread only: AC's CPhysicsObj::get_heading on the SmartBox player.
    private static bool TryGetPlayerHeadingLive(out float headingDegrees)
    {
        headingDegrees = 0;

        if (!MainThreadGuard.IsOnMainThread())
            return false;

        if (!EnsurePhysicsDelegates())
            return false;

        if (!SmartBoxLocator.TryGetPlayer(out IntPtr player, out _, out string failure))
        {
            _statusMessage = failure;
            return false;
        }

        try
        {
            headingDegrees = NormalizeDecalHeading(_getHeading!(player));
            IsInitialized = true;
            _statusMessage = "Ready.";
            return true;
        }
        catch (Exception ex)
        {
            _statusMessage = ex.Message;
            return false;
        }
    }

    public static bool SetPlayerHeading(float headingDegrees)
    {
        // CPhysicsObj::set_heading (with sendEvent) writes the live physics object
        // and can send a movement event: main thread only. No callers today; an
        // off-thread caller gets false (use TurnToHeading, which marshals).
        if (!MainThreadGuard.IsOnMainThread())
            return false;

        if (!EnsurePhysicsDelegates() || _setHeading == null)
            return false;

        if (!SmartBoxLocator.TryGetPlayer(out IntPtr player, out _, out string failure))
        {
            _statusMessage = failure;
            return false;
        }

        try
        {
            _setHeading(player, NormalizePhysicsHeading(headingDegrees), 1);
            IsInitialized = true;
            _statusMessage = "Ready.";
            return true;
        }
        catch (Exception ex)
        {
            _statusMessage = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Sets the player heading by directly writing the orientation quaternion
    /// in the player's CPhysicsObj position struct. This is an instant snap —
    /// equivalent to old Decal <c>Actions.Heading = value</c>.
    ///
    /// Uses the same SmartBox memory offsets we read from in TryGetPlayerPose,
    /// so it's reliable whenever pose reads work. Does not depend on any
    /// hardcoded function VAs.
    /// </summary>
    private static int _setHeadingCalls;
    private static bool ShouldLogHeading(int n) => n <= 3 || (n & 0xF) == 0;

    public static bool SetPlayerHeadingDirect(float decalHeadingDeg)
    {
        // Plugins reach this from the pump thread on every nav tick
        // (Host.TurnToHeading -> ClientActionHooks.TurnToHeading). Two raw stores
        // into the live quaternion there raced AC's physics integration (torn,
        // non-unit orientation), and the SmartBox player walk ran off-thread too.
        // Park the heading in the coalesced slot instead; AcMainThreadQueue.Drain
        // calls back in here on the main thread (and falls back to the
        // CommandInterpreter turn there when there is no player, as before).
        if (AcMainThreadQueue.MustQueue(teardown: false))
            return AcMainThreadQueue.EnqueueDirectHeading(decalHeadingDeg);

        int n = System.Threading.Interlocked.Increment(ref _setHeadingCalls);
        if (!SmartBoxLocator.TryGetPlayer(out IntPtr player, out _, out string failure))
        {
            _statusMessage = failure;
            if (ShouldLogHeading(n))
                RynthLog.Compat($"Move: SetPlayerHeadingDirect({decalHeadingDeg:0.0}) #{n} — no player: {failure}");
            return false;
        }

        try
        {
            // Convert Decal heading (0°=N, clockwise) to physics yaw (0°=N, counter-clockwise)
            double physYawDeg = -decalHeadingDeg;
            double physYawRad = physYawDeg * (Math.PI / 180.0);

            // Yaw-only quaternion: q = (cos(yaw/2), 0, 0, sin(yaw/2))
            float newQw = (float)Math.Cos(physYawRad * 0.5);
            float newQz = (float)Math.Sin(physYawRad * 0.5);

            IntPtr pos = player + PhysicsPositionOffset;
            // Probe both stores (they can straddle a page) so a player pointer that
            // went stale between the SmartBox lookup and here fails closed rather
            // than taking an uncatchable NativeAOT write AV.
            if (!ClientObjectHooks.IsWritablePointer(pos + PositionQwOffset) ||
                !ClientObjectHooks.IsWritablePointer(pos + PositionQzOffset))
            {
                _statusMessage = "Player position struct not writable.";
                if (ShouldLogHeading(n))
                    RynthLog.Compat($"Move: SetPlayerHeadingDirect({decalHeadingDeg:0.0}) #{n} — position not writable (player=0x{player.ToInt32():X8})");
                return false;
            }
            WriteFloat(pos + PositionQwOffset, newQw);
            WriteFloat(pos + PositionQzOffset, newQz);

            IsInitialized = true;
            _statusMessage = "Ready.";
            if (ShouldLogHeading(n))
                RynthLog.Compat($"Move: SetPlayerHeadingDirect({decalHeadingDeg:0.0}) #{n} -> qw={newQw:0.000} qz={newQz:0.000} (player=0x{player.ToInt32():X8})");
            return true;
        }
        catch (Exception ex)
        {
            _statusMessage = ex.Message;
            if (ShouldLogHeading(n))
                RynthLog.Compat($"Move: SetPlayerHeadingDirect({decalHeadingDeg:0.0}) #{n} threw {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    public static bool HasLaunchJumpWithMotion => SmartBoxLocator.IsPointerInModule(new(ReferenceGetMaxSpeed));

    /// <summary>
    /// Writes motion-vector fields directly into CMotionInterp, calls DoJump(1),
    /// then clears them back out. Mirrors UB's UBHelper.Jumper algorithm, minus
    /// the power-bar hook (the plugin drives timing with a ms delay).
    ///
    /// This is the only reliable way to jump *with forward/back/strafe momentum*
    /// in AC — SetMotion routes through the command interpreter, which doesn't
    /// bake velocity into the physics simulation in time for DoJump.
    /// </summary>
    public static bool LaunchJumpWithMotion(bool shift, bool holdW, bool holdX, bool holdZ, bool holdC)
    {
        // Deep-audit finding #2 (2026-06-18): this Marshal.WriteInt32's
        // directly into CMotionInterp's forward/strafe/turn fields with NO
        // thread gate at all — worse than the CommandInterpreterHooks jump
        // trio (which at least goes through a thiscall try/catch), since a
        // raw write racing AC's own motion-graph tick is a guaranteed torn
        // write, not just an AV risk. Reachable off-thread via Jumper.cs's
        // ReleaseJump on the Decal-coexistence pump thread.
        if (AcMainThreadQueue.MustQueue(teardown: false))
            return AcMainThreadQueue.EnqueueLaunchJumpWithMotion(shift, holdW, holdX, holdZ, holdC);

        if (!TryGetCMotionInterp(out IntPtr cmi))
        {
            RynthLog.Compat("LaunchJumpWithMotion: CMotionInterp unavailable");
            return false;
        }

        if (!TryGetMaxSpeed(cmi, out double maxSpeed))
        {
            RynthLog.Compat("LaunchJumpWithMotion: get_max_speed failed");
            return false;
        }

        double num = maxSpeed / 4.0;

        IntPtr pForwardId = cmi + CMotionForwardIdOffset;
        IntPtr pForwardSpeed = cmi + CMotionForwardSpeedOffset;
        IntPtr pStrafeId = cmi + CMotionStrafeIdOffset;
        IntPtr pStrafeSpeed = cmi + CMotionStrafeSpeedOffset;
        IntPtr pTurn = cmi + CMotionTurnOffset;

        try
        {
            // Forward/back channel
            if (holdW || holdX)
            {
                if (holdW)
                {
                    Marshal.WriteInt32(pForwardId, MotionIdForward);
                    WriteFloat(pForwardSpeed, shift ? 1f : (float)num);
                }
                else
                {
                    Marshal.WriteInt32(pForwardId, MotionIdBackward);
                    WriteFloat(pForwardSpeed, shift ? -1f : (float)(-0.65 * num));
                }
            }
            else
            {
                Marshal.WriteInt32(pForwardId, MotionIdIdle);
            }

            // Strafe channel
            if (holdZ || holdC)
            {
                Marshal.WriteInt32(pStrafeId, MotionIdSidestep);
                double s = num * 1.248;
                if (shift) s *= 0.5;
                if (s > 3.0) s = 3.0;
                WriteFloat(pStrafeSpeed, holdC ? (float)s : (float)(-s));
            }
            else
            {
                Marshal.WriteInt32(pStrafeId, 0);
            }

            Marshal.WriteInt32(pTurn, 0);

            bool jumped = CommandInterpreterHooks.DoJump(true);

            // Clear immediately so the character doesn't keep walking on landing.
            if (holdZ || holdC) Marshal.WriteInt32(pStrafeId, 0);
            if (holdW || holdX) Marshal.WriteInt32(pForwardId, MotionIdIdle);

            return jumped;
        }
        catch (Exception ex)
        {
            RynthLog.Compat($"LaunchJumpWithMotion: write failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>The player's CPhysicsObj, through its CMotionInterp. Main thread only.</summary>
    public static bool TryGetPlayerPhysicsObj(out IntPtr physicsObj)
    {
        physicsObj = IntPtr.Zero;
        if (!MainThreadGuard.IsOnMainThread())
            return false;
        if (!TryGetCMotionInterp(out IntPtr cmi) || cmi == IntPtr.Zero || !MemoryProbe.IsReadable(cmi + CMotionInterpPhysicsObjOffset, 4))
            return false;
        IntPtr phys = Marshal.ReadIntPtr(cmi + CMotionInterpPhysicsObjOffset);
        if (phys == IntPtr.Zero || !MemoryProbe.IsReadable(phys + CPhysicsObjPartArrayOffset, 4))
            return false;
        physicsObj = phys;
        return true;
    }

    /// <summary>
    /// The first pending motion of CMotionInterp (0: none), for AcMainThreadQueue's gesture defer
    /// (GestureDeferRule): the same pointer there for seconds is a motion that isn't playing.
    /// Main thread only; the pointer value is read, never followed.
    /// </summary>
    public static bool TryGetPendingMotionHead(out IntPtr head)
    {
        head = IntPtr.Zero;
        if (!MainThreadGuard.IsOnMainThread())
            return false;
        if (!TryGetCMotionInterp(out IntPtr cmi) || cmi == IntPtr.Zero)
            return false;
        try
        {
            head = Marshal.ReadIntPtr(cmi + CMotionPendingMotionsHeadOffset);
            return true;
        }
        catch
        {
            head = IntPtr.Zero;
            return false;
        }
    }

    // The swing backlog (2026-12-20, the 12-17 mini-jump reports R-20261217-232733-5ad9 and
    // R-20261218-011508-8d24): the pending lists stayed full for ~30 s after the last swing arrived.
    // Offsets from acclient's own types: CMotionInterp.physics_obj +0x08, MotionNode {next +0,
    // motion +8}; CPhysicsObj.part_array +0x10; CPartArray.sequence +0x08 (CSequence.curr_anim +0x38,
    // so +0x40), CPartArray.motion_table_manager +0x50; MotionTableManager.animation_counter +0x20,
    // pending_animations head +0x24, AnimNode {next +0, motion +8}; AnimSequenceNode.framerate +0x10.
    private const int CMotionInterpPhysicsObjOffset = 0x08;
    private const int CPhysicsObjPartArrayOffset = 0x10;
    private const int CPartArrayCurrAnimOffset = 0x40;
    private const int CPartArrayMotionTableManagerOffset = 0x50;
    private const int MotionTableManagerCounterOffset = 0x20;
    private const int MotionTableManagerPendingHeadOffset = 0x24;
    private const int AnimSequenceNodeFramerateOffset = 0x10;
    private const int ListNodeMotionOffset = 0x08;
    private const int CMotionInterpStandingLongJumpOffset = 0x70;   // the jump charge: blocks walk/run/sidestep while set
    private const int AnimNodeNumAnimsOffset = 0x0C;
    private const uint ActionMotionBit = 0x10000000;                // swings, casts, kits: queued one after another, never merged
    // R-20261211-215744-dd10 had 127 swings in 33 s, and each server swing adds at least two entries (its stance and itself).
    public const int AnimQueueWalkCap = 600;

    /// <summary>One look at the player's animation queues, for the flight recorder's 1 s line.</summary>
    public struct AnimQueueSample
    {
        public int Motions;        // CMotionInterp pending motions; AnimQueueWalkCap + 1 = more than the cap
        public uint HeadMotion;    // the first one's motion id, 0 when none
        public int Anims;          // MotionTableManager pending animations
        public uint HeadAnim;
        public int Counter;        // MotionTableManager.animation_counter
        public float Framerate;    // the animation playing now (CSequence.curr_anim); NaN when none
        public int MotionActions;  // of Motions, how many are actions (0x1xxxxxxx: swings, casts)
        public int AnimActions;    // the same for Anims
        public uint AnimGroups;    // animations still to finish, all of Anims together (AnimNode.num_anims)
        public uint Forward;       // CMotionInterp's interpreted forward command
        public int JumpCharge;     // CMotionInterp.standing_longjump
    }

    /// <summary>
    /// Counts the pending motions and animations and reads the playing animation's frame rate.
    /// Main thread only, so AC isn't changing the lists under us; every node is probed before it is
    /// read and each walk stops at AnimQueueWalkCap. False when anything along the way can't be read.
    /// </summary>
    public static bool TryReadAnimQueue(out AnimQueueSample q)
    {
        q = new AnimQueueSample { Framerate = float.NaN };
        if (!MainThreadGuard.IsOnMainThread())
            return false;
        if (!TryGetCMotionInterp(out IntPtr cmi) || cmi == IntPtr.Zero || !MemoryProbe.IsReadable(cmi, 0x88))
            return false;
        try
        {
            // A page is asked about once per look, however many entries sit on it.
            using var walk = MemoryProbe.BeginWalk();
            q.Forward = unchecked((uint)Marshal.ReadInt32(cmi + CMotionForwardIdOffset));
            q.JumpCharge = Marshal.ReadInt32(cmi + CMotionInterpStandingLongJumpOffset);
            if (!CountList(Marshal.ReadIntPtr(cmi + CMotionPendingMotionsHeadOffset), out q.Motions, out q.HeadMotion, out q.MotionActions, out _))
                return false;
            IntPtr phys = Marshal.ReadIntPtr(cmi + CMotionInterpPhysicsObjOffset);
            if (phys == IntPtr.Zero || !MemoryProbe.IsReadable(phys + CPhysicsObjPartArrayOffset, 4))
                return false;
            IntPtr parts = Marshal.ReadIntPtr(phys + CPhysicsObjPartArrayOffset);
            if (parts == IntPtr.Zero || !MemoryProbe.IsReadable(parts, CPartArrayMotionTableManagerOffset + 4))
                return false;
            IntPtr curr = Marshal.ReadIntPtr(parts + CPartArrayCurrAnimOffset);
            if (curr != IntPtr.Zero && MemoryProbe.IsReadable(curr + AnimSequenceNodeFramerateOffset, 4))
                q.Framerate = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(curr + AnimSequenceNodeFramerateOffset));
            IntPtr mtm = Marshal.ReadIntPtr(parts + CPartArrayMotionTableManagerOffset);
            if (mtm == IntPtr.Zero || !MemoryProbe.IsReadable(mtm, MotionTableManagerPendingHeadOffset + 4))
                return false;
            q.Counter = Marshal.ReadInt32(mtm + MotionTableManagerCounterOffset);
            return CountList(Marshal.ReadIntPtr(mtm + MotionTableManagerPendingHeadOffset), out q.Anims, out q.HeadAnim, out q.AnimActions, out q.AnimGroups);
        }
        catch
        {
            return false;
        }
    }

    // A list whose nodes hold next at +0 and a motion id at +8 (MotionNode, AnimNode). The sum of
    // the words at +0xC is num_anims for AnimNode (MotionNode keeps its jump error there: ignored).
    private static bool CountList(IntPtr node, out int count, out uint head, out int actions, out uint groups)
    {
        count = 0;
        head = 0;
        actions = 0;
        groups = 0;
        while (node != IntPtr.Zero)
        {
            if (count > AnimQueueWalkCap) return true;   // more than the cap: counted as cap + 1
            if (!MemoryProbe.IsReadable(node, AnimNodeNumAnimsOffset + 4)) return false;
            uint motion = unchecked((uint)Marshal.ReadInt32(node + ListNodeMotionOffset));
            if (count == 0) head = motion;
            if ((motion & 0xF0000000) == ActionMotionBit) actions++;
            groups += unchecked((uint)Marshal.ReadInt32(node + AnimNodeNumAnimsOffset));
            count++;
            node = Marshal.ReadIntPtr(node);
        }
        return true;
    }

    /// <summary>
    /// AC's local cast gate. True when CMotionInterp has a sequenced/one-shot
    /// motion queued — i.e. a spell-cast (or other action) gesture is currently
    /// animating. Empty queue = idle/ready. Returns the read success (false when
    /// the player/CMotionInterp isn't reachable yet — pre-login / between
    /// worlds); callers should treat "couldn't read" as "no opinion" and fall
    /// back to their own throttle. Reads only the list-head pointer value and
    /// never walks it, so it cannot fault on nodes AC frees concurrently.
    /// </summary>
    public static bool TryGetCastGestureInProgress(out bool inProgress)
    {
        inProgress = false;

        // Main thread only: the SmartBox player -> MovementManager -> CMotionInterp
        // hops are unprobed reads through objects AC frees at logout / char switch.
        // Every caller (queue drain, busy watchdog, CastGate.Sample) is on the main
        // thread; an off-thread caller gets "couldn't read" (no opinion) instead.
        if (!MainThreadGuard.IsOnMainThread())
            return false;

        if (!TryGetCMotionInterp(out IntPtr cmi) || cmi == IntPtr.Zero)
            return false;

        try
        {
            IntPtr head = Marshal.ReadIntPtr(cmi + CMotionPendingMotionsHeadOffset);
            inProgress = head != IntPtr.Zero;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetCMotionInterp(out IntPtr cmotionInterp)
    {
        cmotionInterp = IntPtr.Zero;

        if (!SmartBoxLocator.TryGetPlayer(out IntPtr player, out _, out string failure))
        {
            _statusMessage = failure;
            return false;
        }

        try
        {
            IntPtr movementManager = Marshal.ReadIntPtr(player + MovementManagerOffset);
            if (movementManager == IntPtr.Zero) return false;
            cmotionInterp = Marshal.ReadIntPtr(movementManager);
            return cmotionInterp != IntPtr.Zero;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetMaxSpeed(IntPtr cmotionInterp, out double maxSpeed)
    {
        maxSpeed = 0;

        if (_getMaxSpeed == null)
        {
            _getMaxSpeed = ResolveBind<GetMaxSpeedDelegate>("PlayerPhysics.GetMaxSpeed", PatGetMaxSpeed, ReferenceGetMaxSpeed);
            if (_getMaxSpeed == null)
                return false;
        }

        try
        {
            maxSpeed = _getMaxSpeed(cmotionInterp);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void WriteFloat(IntPtr address, float value)
    {
        Marshal.WriteInt32(address, BitConverter.SingleToInt32Bits(value));
    }

    private static float ReadFloat(IntPtr address)
    {
        int bits = Marshal.ReadInt32(address);
        return BitConverter.Int32BitsToSingle(bits);
    }

    // AC's get_heading is already a compass value (0 = North, clockwise); 90 - it is
    // 0 = East, counter-clockwise, which GetPlayerHeading has always returned and the
    // radar and world map draw with. Kept as it is for them; a bearing wants
    // HeadingMath.CompassFromYaw (measured 2026-10-20, see HeadingMath).
    private static float NormalizeDecalHeading(float physicsHeading)
    {
        return NormalizeDegrees(90f - physicsHeading);
    }

    private static float NormalizePhysicsHeading(float decalHeading)
    {
        return NormalizeDegrees(90f - decalHeading);
    }

    private static float NormalizeDegrees(float heading)
    {
        while (heading < 0f)
            heading += 360f;

        while (heading >= 360f)
            heading -= 360f;

        return heading;
    }

    /// <summary>
    /// Computes live NS/EW coordinates from the player's physics pose
    /// (objCellId + local x,y) using the classic in-game coordinate basis.
    /// This keeps steering and overlays on the same source of truth and
    /// avoids stale cached coordinate reads while running.
    /// </summary>
    public static bool TryGetLiveCoords(out double northSouth, out double eastWest)
    {
        northSouth = 0;
        eastWest = 0;

        if (!TryGetPlayerPose(out uint objCellId, out float x, out float y, out _, out _, out _, out _, out _))
            return false;

        int lbX = (int)((objCellId >> 24) & 0xFF);
        int lbY = (int)((objCellId >> 16) & 0xFF);

        // Match the classic radar/coordinates basis exactly:
        //   EW = ((Landcell >> 24) * 8 + X / 24 - 1019.5) / 10
        //   NS = (((Landcell >> 16) & 0xFF) * 8 + Y / 24 - 1019.5) / 10
        eastWest = (lbX * 8.0 + x / 24.0 - 1019.5) / 10.0;
        northSouth = (lbY * 8.0 + y / 24.0 - 1019.5) / 10.0;
        return true;
    }

    private static bool EnsurePhysicsDelegates()
    {
        if (_getHeading != null && _setHeading != null)
            return true;

        if (!SmartBoxLocator.Probe())
        {
            _statusMessage = SmartBoxLocator.StatusMessage;
            return false;
        }

        return BindPhysicsDelegates();
    }

    // ── Pattern-resolved binding (1a hardening, 2026-06-05) ──────────────
    // *Va consts above are FALLBACKs; these signatures (verified unique + landing at the VA
    // offline via tools/pe_pattern.py) are the source of truth. GetHeading is a tail-call
    // thunk (add ecx,0x50; jmp impl) — 4 bytes suffice for uniqueness. null = wildcard.
    private static readonly byte?[] PatGetHeading = [ 0x83, 0xC1, 0x50, 0xE9 ];
    private static readonly byte?[] PatSetHeading = [ 0x83, 0xEC, 0x40, 0x56, 0x8B, 0xF1, 0x8D, 0x46 ];
    private static readonly byte?[] PatGetMaxSpeed = [ 0x51, 0x56, 0x8B, 0xF1, 0x8B, 0x4E, 0x04, 0x85, 0xC9, 0xC7 ];

    private static T? ResolveBind<T>(string name, byte?[] pattern, int fallbackVa) where T : Delegate
    {
        if (!AcClientModule.TryReadTextSection(out AcClientTextSection text))
            return null;
        HookResolver.ResolveResult r = HookResolver.Resolve(text, name, pattern, fallbackVa);
        return r.Success ? Marshal.GetDelegateForFunctionPointer<T>(r.Address) : null;
    }

    private static bool BindPhysicsDelegates()
    {
        if (_getHeading != null && _setHeading != null)
            return true;

        _getHeading = ResolveBind<PhysicsGetHeadingDelegate>("PlayerPhysics.GetHeading", PatGetHeading, ReferencePhysicsGetHeading);
        _setHeading = ResolveBind<PhysicsSetHeadingDelegate>("PlayerPhysics.SetHeading", PatSetHeading, ReferencePhysicsSetHeading);
        if (_getHeading == null || _setHeading == null)
        {
            _getHeading = null;
            _setHeading = null;
            _statusMessage = "Physics heading addresses failed to resolve.";
            RynthLog.Compat($"Compat: player physics heading bind failed - {_statusMessage}");
            return false;
        }

        RynthLog.Verbose("Compat: player heading hooks ready (pattern-resolved).");
        return true;
    }
}
