using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Per-bot persistent state of <see cref="BfmStick"/> (first-order stick smoothing and turn-direction latch).</summary>
    public struct BfmStickState
    {
        public float PrevPitch;
        public float PrevRoll;
        public float PrevYaw;
        /// <summary>Latched roll sign (-1 left, +1 right, 0 unlatched) to prevent dead-6 / inverted roll reversals.</summary>
        public float RollCommit;
        /// <summary>V42: near the ground, the nose goes down to a point below (else the turn to it comes first).</summary>
        public bool UprightPush;
        /// <summary>V50: rolled over behind a crest, pulling down at him.</summary>
        public bool Over;
        /// <summary>V58: what the stick needs beyond the computed one to turn the nose at the wanted rate.</summary>
        public float FollowTrim;
        public bool Initialized;

        public void Reset()
        {
            PrevPitch = 0f;
            PrevRoll = 0f;
            PrevYaw = 0f;
            RollCommit = 0f;
            UprightPush = false;
            Over = false;
            FollowTrim = 0f;
            Initialized = false;
        }
    }

    /// <summary>Inputs to one step of <see cref="BfmStick"/> (aircraft body frame: +x right, +y up, +z forward).</summary>
    public struct BfmStickInput
    {
        /// <summary>Unit (or non-zero) direction to the track point in body axes (+x right, +y up, +z forward).</summary>
        public Vec3 BodyDir;

        /// <summary>World up vector in body axes (used for wings-level reference when unloading).</summary>
        public Vec3 BodyUp;

        /// <summary>Local angular velocity in body axes, rad/s (Unity left-handed: +x nose down, +y yaw right, -z roll right).</summary>
        public Vec3 LocalAngVel;

        public float Speed;
        /// <summary>Smoothed airspeed rate ds/dt, m/s² (negative when bleeding speed in a hard turn).</summary>
        public float VtDot;
        public float CornerSpeed;
        public float GLimit;
        public float Skill;
        /// <summary>Manoeuvre effort: 0.5–1 normal, &gt; 1.5 emergency break / snapshot (bypasses corner-speed easing).</summary>
        public float Effort;
        /// <summary>True when the manoeuvre asks for a ~0 G unload and acceleration.</summary>
        public bool Unload;
        /// <summary>Flat turn (BMS <c>AutoTrack</c>, 0.16.2): a target behind the 3/9 line is chased in a level max-rate turn
        /// instead of a lift-vector roll-and-pull into the vertical.</summary>
        public bool FlatTurn;
        /// <summary>
        /// V2: add the pull that keeps up with a moving track point (<see cref="TrackRateUp"/>). Without it the pull is proportional to the
        /// error, so the nose settles behind the point by about rate / max rate × <c>PitchSatDeg</c> (14° at 12°/s) and guns never bear.
        /// </summary>
        public bool LeadRate;
        /// <summary>Inertial angular rate of the direction to the track point about the body pitch axis, deg/s (positive = moving nose-up).</summary>
        public float TrackRateUp;
        /// <summary>V42: the same rate about the vertical, rad/s (positive = moving right).</summary>
        public float TrackYawRate;
        /// <summary>V23: angle of attack, deg (positive = nose above the flight path), and the most this pull may use (0 = no limit).</summary>
        public float Alpha;
        public float AlphaCap;
        /// <summary>V42: too low to roll inverted: bank within <see cref="BfmStick.UprightBankDeg"/>, a point below the nose is pushed at.</summary>
        public bool Upright;
        /// <summary>V46: with <see cref="Upright"/>, the bank allowed in a turn to a point below, deg (<see cref="GroundAvoid.DownBankDeg"/>); 0 = none past <see cref="BfmStick.UprightBankDeg"/>.</summary>
        public float DownBankDeg;
        /// <summary>V58: gun attack on a target that brakes or hangs: fly the nose with the point (<see cref="BfmStick.FollowDeg"/>); its rate to the right in body axes, deg/s.</summary>
        public bool Follow;
        public float TrackRateRight;
        /// <summary>V20: a jink pulls on through the roll to its plane (<see cref="BfmStick.ThroughRollShare"/>), not towards the ground.</summary>
        public bool ThroughRoll;
        public float Dt;
    }

    /// <summary>
    /// Smoothed inertial rotation rate of a direction (V2), for <see cref="BfmStickInput.TrackRateUp"/>: ω = d × ḋ in world axes, rad/s
    /// (Unity's <c>angularVelocity</c> convention, so it can be turned into body axes and compared with the aircraft's own rate).
    /// </summary>
    public struct DirectionRate
    {
        /// <summary>Smoothing time constant, s.</summary>
        public const float Tau = 0.2f;

        /// <summary>Larger rates come from a jump of the point, not from a target, rad/s (60°/s).</summary>
        public const float MaxRate = 1.05f;

        public Vec3 Omega;
        private Vec3 _prev;
        private uint _key;
        private bool _has;

        public void Reset()
        {
            Omega = Vec3.Zero;
            _has = false;
        }

        /// <summary>One step with the world direction to the point; <paramref name="key"/> (the target id) restarts the filter when it changes.</summary>
        public Vec3 Step(Vec3 worldDir, uint key, float dt)
        {
            Vec3 d = worldDir.Normalized;
            if (d.SqrLength < 0.5f || !d.IsFinite || !(dt > 0f) || dt > 0.5f)
            {
                Reset();
                return Omega;
            }
            if (!_has || key != _key)
            {
                Reset();
                _has = true;
                _key = key;
                _prev = d;
                return Omega;
            }
            Vec3 raw = Vec3.Cross(_prev, d) / dt;
            _prev = d;
            float mag = raw.Length;
            if (mag > MaxRate)
            {
                raw = raw * (MaxRate / mag);
            }
            Omega += (raw - Omega) * Math.Min(1f, dt / Tau);
            return Omega;
        }
    }

    /// <summary>
    /// Falcon 4 / FreeFalcon <c>AutoTrack</c> + <c>SetPstick</c> / <c>SetRstick</c> / <c>SetYpedal</c> (<c>digi/mnvers.cpp</c>),
    /// adapted to Nuclear Option's body axes and stick signs (<c>pitch &lt; 0</c> pulls nose up, <c>roll &gt; 0</c> rolls right,
    /// <c>yaw &gt; 0</c> yaws right).
    /// </summary>
    public static class BfmStick
    {
        private const float RadToDeg = 180f / (float)Math.PI;

        /// <summary>Target within this angle of the nose uses fine pitch/yaw tracking without big rolls.</summary>
        private const float FineAtaDeg = 5f;

        /// <summary>Target slightly below the nose (within this ATA and &gt; 145° roll error) pushes negative G instead of rolling inverted.</summary>
        private const float PushAtaDeg = 10f;
        private const float PushRollDeg = 145f;

        /// <summary>Full pull when lift vector is within this many degrees of the target.</summary>
        private const float PullRollKneeDeg = 50f;

        /// <summary>V20: least share of the pull in the roll of a jink; the alignment alone left a third at 150°, 1-2 G for a second.</summary>
        public const float ThroughRollShare = 0.6f;

        /// <summary>Roll stick per degree of roll error, and rate damping.</summary>
        private const float RollGain = 1f / 34f;
        private const float RollDamp = 0.22f;

        /// <summary>Pitch error that saturates full pull stick, degrees (Falcon: 30°).</summary>
        private const float PitchSatDeg = 28f;
        private const float PitchDamp = 0.14f;

        /// <summary>Fine-tracking gains inside <see cref="FineAtaDeg"/>.</summary>
        private const float FinePitchGain = 0.055f;
        private const float FineYawGain = 0.12f;
        private const float FineRollGain = 0.03f;

        /// <summary>Flat turn: applies with the target more than this far off the nose and own pitch within <see cref="FlatPitchSin"/>.</summary>
        private const float FlatAtaDeg = 90f;
        private static readonly float FlatPitchSin = (float)Math.Sin(45.0 * Math.PI / 180.0);

        /// <summary>Flat turn load as a fraction of the G limit (BMS <c>AutoTrack</c>: 0.85 × max G, bank acos(1 / G)).</summary>
        private const float FlatGFraction = 0.85f;

        /// <summary>Reference FixedUpdate step for first-order smoothing (50 Hz).</summary>
        private const float RefDt = 0.02f;

        /// <summary>
        /// Computes direct stick outputs (<c>pitch</c>, <c>roll</c>, <c>yaw</c> in [-1, 1]) in the game's signs.
        /// Credit: FreeFalcon <c>DigitalBrain::AutoTrack</c> / <c>SetPstick</c> / <c>MachHold</c> corner-speed easing.
        /// </summary>
        public static void Step(in BfmStickInput inp, ref BfmStickState state, out float pitch, out float roll, out float yaw)
        {
            Vec3 d = inp.BodyDir;
            float lenSq = d.SqrLength;
            if (lenSq < 1e-8f)
            {
                pitch = 0f;
                roll = 0f;
                yaw = 0f;
                return;
            }
            float invLen = 1f / (float)Math.Sqrt(lenSq);
            float rx = d.X * invLen;
            float ry = d.Y * invLen;
            float rz = d.Z * invLen;

            float offAxis = (float)Math.Sqrt(rx * rx + ry * ry);
            float ataDeg = (float)Math.Atan2(offAxis, rz) * RadToDeg;
            float drollDeg = (float)Math.Atan2(rx, ry) * RadToDeg; // 0 = target above (+y), +90 = right (+x), -90 = left (-x)
            float elDeg = (float)Math.Atan2(ry, (float)Math.Sqrt(rz * rz + rx * rx)) * RadToDeg;
            float azDeg = (float)Math.Atan2(rx, Math.Max(0.01f, rz)) * RadToDeg;

            // Unity left-handed body angular velocity: rolling right is -z, pulling up is -x, yawing right is +y.
            float rollRateRight = -inp.LocalAngVel.Z;
            float pitchRateUp = -inp.LocalAngVel.X;

            float pullCmd;
            float rollCmd;
            float yawCmd;

            if (!inp.Follow || ataDeg >= FollowDeg)
            {
                state.FollowTrim = 0f;
            }
            if (inp.Unload)
            {
                state.RollCommit = 0f;
                // Unload (~0 G): align gently towards horizon / track bearing without pulling drag.
                float bankToTarget = ataDeg > 15f ? drollDeg : (float)Math.Atan2(inp.BodyUp.X, inp.BodyUp.Y) * RadToDeg;
                rollCmd = Clamp(bankToTarget * (RollGain * 0.6f) - rollRateRight * RollDamp, -0.7f, 0.7f);
                // Mild nose-down trim (~0.08 push) keeps load factor near 0-0.5 G so airspeed builds rapidly.
                float elUnload = Clamp(elDeg * 0.015f, -0.15f, 0.15f);
                pullCmd = elUnload - 0.08f;
                yawCmd = 0f;
            }
            else if (inp.Follow && ataDeg < FollowDeg)
            {
                state.RollCommit = 0f;
                FlyFollow(in inp, ref state, elDeg, azDeg, rollRateRight, pitchRateUp, out pullCmd, out rollCmd, out yawCmd);
            }
            else if (inp.Upright)
            {
                state.RollCommit = 0f;
                FlyUpright(in inp, ref state, rx, ry, rz, azDeg, rollRateRight, pitchRateUp, out pullCmd, out rollCmd, out yawCmd);
            }
            else if (ataDeg < FineAtaDeg)
            {
                state.RollCommit = 0f;
                // Fine nose tracking without erratic roll reversals: level wings gently toward horizon with mild bank into azimuth.
                pullCmd = Clamp(elDeg * FinePitchGain - pitchRateUp * PitchDamp, -0.6f, 0.9f);
                yawCmd = Clamp(azDeg * FineYawGain - inp.LocalAngVel.Y * 0.15f, -0.8f, 0.8f);
                float levelErrDeg = (float)Math.Atan2(inp.BodyUp.X, inp.BodyUp.Y) * RadToDeg;
                float desiredBankErr = levelErrDeg + Clamp(azDeg * 2.0f, -20f, 20f);
                rollCmd = Clamp(desiredBankErr * (RollGain * 0.6f) + azDeg * FineRollGain - rollRateRight * RollDamp, -0.35f, 0.35f);
            }
            else if (ataDeg < PushAtaDeg && Math.Abs(drollDeg) > PushRollDeg)
            {
                state.RollCommit = 0f;
                // Target slightly below the nose: roll the short way and push negative G rather than rolling 180° (Falcon mnvers.cpp:257).
                float pushRollErr = drollDeg > 0f ? drollDeg - 180f : drollDeg + 180f;
                rollCmd = Clamp(pushRollErr * RollGain - rollRateRight * RollDamp, -1f, 1f);
                float pushMag = Clamp(ataDeg / PitchSatDeg, 0.15f, 0.55f);
                pullCmd = -pushMag - pitchRateUp * PitchDamp;
                yawCmd = 0f;
            }
            else
            {
                // Anti-reversal roll latch ONLY across the ±180° inverted discontinuity (never across 0°!).
                if (Math.Abs(drollDeg) > 125f)
                {
                    if (state.RollCommit == 0f)
                    {
                        state.RollCommit = drollDeg >= 0f ? 1f : -1f;
                    }
                    if (drollDeg * state.RollCommit < 0f)
                    {
                        drollDeg = state.RollCommit * Math.Abs(drollDeg);
                    }
                }
                else if (Math.Abs(drollDeg) < 95f)
                {
                    state.RollCommit = 0f;
                }

                float rawPull;
                if (FlatTurnApplies(in inp, ataDeg))
                {
                    FlatTurn(in inp, ref state, rx, ry, rz, rollRateRight, out rollCmd, out rawPull);
                }
                else
                {
                    // Near-nose horizon blend: for small off-nose angles (5..15 deg) near the horizon, avoid ±90 deg roll whips
                    // from tiny vertical jitter by blending smoothly with a gentle banked turn relative to wings-level.
                    float effectiveRollErr = drollDeg;
                    if (ataDeg < 15f && Math.Abs(elDeg) < 5f)
                    {
                        float levelErrDeg = (float)Math.Atan2(inp.BodyUp.X, inp.BodyUp.Y) * RadToDeg;
                        float gentleBankErr = levelErrDeg + Clamp(azDeg * 2.5f, -45f, 45f);
                        float blend = Clamp((ataDeg - FineAtaDeg) / (15f - FineAtaDeg), 0f, 1f);
                        effectiveRollErr = gentleBankErr + (drollDeg - gentleBankErr) * (blend * blend);
                    }
                    // Standard lift-vector roll-and-pull (Falcon AutoTrack).
                    rollCmd = Clamp(effectiveRollErr * RollGain - rollRateRight * RollDamp, -1f, 1f);
                    float absRoll = Math.Abs(effectiveRollErr);
                    float alignScale = absRoll > PullRollKneeDeg ? PullRollKneeDeg / absRoll : 1f;
                    if (inp.ThroughRoll)
                    {
                        alignScale = Math.Max(alignScale, ThroughRollShare);
                    }
                    float pull = ataDeg / PitchSatDeg;
                    if (inp.LeadRate)
                    {
                        pull += inp.TrackRateUp / MaxPitchRateDeg(inp.Speed, inp.CornerSpeed, inp.GLimit);
                    }
                    rawPull = Clamp(pull, 0f, 1f) * alignScale;
                }

                // Apply effort scaling (effort >= 1 allows full stick; lower effort eases turn).
                float effortCap = inp.Effort > 0f ? Clamp(inp.Effort, 0.25f, 1f) : 0.7f;
                pullCmd = rawPull * effortCap;

                // Corner-speed energy discipline (Falcon MachHold mnvers.cpp:603-645):
                // Only ease pull when genuinely below corner speed (never cap max-G turns while at/above corner).
                if (inp.Effort <= 1.5f && inp.CornerSpeed > 1f && inp.Speed < inp.CornerSpeed && pullCmd > 0.2f)
                {
                    float cornerDelta = inp.CornerSpeed - inp.Speed - 2f * inp.VtDot;
                    float maxDelta = PilotSkill.CornerDeficit.At(inp.Skill) * inp.CornerSpeed;
                    if (cornerDelta > maxDelta)
                    {
                        // V18: 0.45 / floor 0.4 (were 0.75 / 0.55): at 0.8 of corner the old pull held the speed there for a minute.
                        float ease = 1f - (cornerDelta - maxDelta) / (0.45f * inp.CornerSpeed);
                        pullCmd *= Clamp(ease, 0.4f, 1f);
                    }
                }
                else if (inp.Effort > 1.5f && inp.CornerSpeed > 1f && inp.Speed < 0.60f * inp.CornerSpeed && pullCmd > 0.2f)
                {
                    // Universal near-stall protection even during high-effort defensive breaks (e.g. Q-4D Hammerhead
                    // pulling 100% stick at 65-85 m/s into 27 deg AoA stall/CFIT).
                    float speedFrac = inp.Speed / (0.60f * inp.CornerSpeed);
                    float maxStallPull = 0.45f + 0.35f * Clamp(speedFrac, 0f, 1f);
                    if (pullCmd > maxStallPull)
                    {
                        pullCmd = maxStallPull;
                    }
                }

                // Only damp pitch rate when approaching the target (< PitchSatDeg); saturated turns command full stick (FBW is rate-damped).
                if (ataDeg < PitchSatDeg)
                {
                    // With the lead rate only the rate beyond the point's own is damped, else the damping works against the lead.
                    float excessRate = inp.LeadRate ? pitchRateUp - inp.TrackRateUp / RadToDeg : pitchRateUp;
                    pullCmd = Clamp(pullCmd - excessRate * (PitchDamp * 0.5f), -0.6f, 1f);
                }
                else
                {
                    pullCmd = Clamp(pullCmd, -0.6f, 1f);
                }
                // Low-speed authority floor: keep rudder coordinated slightly when rolling hard at low speed.
                yawCmd = inp.Speed < 0.7f * inp.CornerSpeed ? Clamp(rollCmd * 0.15f, -0.25f, 0.25f) : 0f;
            }

            if (inp.AlphaCap > 0f && pullCmd > 0f)
            {
                pullCmd = Math.Min(pullCmd, Clamp((inp.AlphaCap + AlphaFade - inp.Alpha) / (2f * AlphaFade), 0f, 1f)); // V23
            }

            // Convert pull (+ = nose up) to game pitch sign (- = nose up).
            float pitchCmd = Clamp(-pullCmd, -1f, 1f);
            rollCmd = Clamp(rollCmd, -1f, 1f);
            yawCmd = Clamp(yawCmd, -1f, 1f);

            // First-order smoothing (Falcon: 0.2 old + 0.8 new at 50 Hz, scaled for dt).
            if (!state.Initialized || inp.Dt <= 0f || inp.Dt > 0.5f)
            {
                state.PrevPitch = pitchCmd;
                state.PrevRoll = rollCmd;
                state.PrevYaw = yawCmd;
                state.Initialized = true;
            }
            else
            {
                float alpha = Clamp(0.8f * (inp.Dt / RefDt), 0.15f, 1f);
                state.PrevPitch += (pitchCmd - state.PrevPitch) * alpha;
                state.PrevRoll += (rollCmd - state.PrevRoll) * alpha;
                state.PrevYaw += (yawCmd - state.PrevYaw) * alpha;
            }

            pitch = Clamp(state.PrevPitch, -1f, 1f);
            roll = Clamp(state.PrevRoll, -1f, 1f);
            yaw = Clamp(state.PrevYaw, -1f, 1f);
        }

        /// <summary>V58: the follow stick takes over inside this angle, deg; seconds in which it closes the error.</summary>
        public const float FollowDeg = 15f;
        private const float FollowGain = 2f, FollowSteady = 3f, FollowPush = 1.5f, FollowTop = 110f, FollowRate = 1f, FollowInt = 2f, FollowTrimMax = 0.4f;

        /// <summary>
        /// V58: the nose moves as fast as the point does, plus the error; the lift vector goes the shorter way onto that motion, by a pull or by a
        /// push. Before (195559 simulated from t 103): 3 s straight at a falling player, bank 50-60 deg, the gun 4-6 deg over the aim point.
        /// </summary>
        private static void FlyFollow(in BfmStickInput inp, ref BfmStickState state, float up, float right, float rollRateRight, float pitchRateUp, out float pull, out float roll, out float yaw)
        {
            float wu = inp.TrackRateUp + FollowGain * up;
            float wr = inp.TrackRateRight + FollowGain * right;
            float size = (float)Math.Sqrt(wu * wu + wr * wr);
            float bank = (float)Math.Atan2(-inp.BodyUp.X, inp.BodyUp.Y) * RadToDeg;
            float byPull = (float)Math.Atan2(wr, wu) * RadToDeg;
            float byPush = byPull > 0f ? byPull - 180f : byPull + 180f;
            float pushMost = (FollowPush + Math.Max(0f, (float)Math.Cos(bank / RadToDeg))) * 9.81f / Math.Max(60f, inp.Speed) * RadToDeg;
            // Near the ground no more bank than the height allows, as in FlyUpright.
            float top = !inp.Upright || inp.DownBankDeg > OverFrom ? 180f : Math.Max(UprightBankDeg, inp.DownBankDeg);
            bool push = size < pushMost && (Math.Abs(byPull) > 90f || Math.Abs(Wrap(bank + byPull)) > Math.Min(top, FollowTop));
            float turn = push ? byPush : byPull;
            float goal = Wrap(bank + turn);
            if (Math.Abs(goal) > top || (top < 180f && Math.Abs(bank + turn) > 180f))
            {
                turn = Clamp(goal, -top, top) - bank; // not over the back without the height for it
            }
            roll = Clamp(turn * Clamp(size / FollowSteady, 0f, 1f) * RollGain - rollRateRight * RollDamp, -1f, 1f);
            float full = MaxPitchRateDeg(inp.Speed, inp.CornerSpeed, inp.GLimit);
            float align = Math.Max(0f, (float)Math.Cos(Math.Min(90f, Math.Abs(turn)) / RadToDeg));
            float want = Math.Max(-pushMost, push || wu > 0f ? wu : wu * align);
            // How the airframe answers is not known: the rate it really has corrects the stick.
            float miss = (want - pitchRateUp * RadToDeg) / full;
            float dt = inp.Dt > 0f && inp.Dt < 0.5f ? inp.Dt : RefDt;
            state.FollowTrim = Clamp(state.FollowTrim + FollowInt * miss * dt, -FollowTrimMax, FollowTrimMax);
            pull = Clamp(want / full + FollowRate * miss + state.FollowTrim, -1f, 1f);
            yaw = Clamp(right * FineYawGain, -0.8f, 0.8f);
        }

        private static float Wrap(float deg) => deg > 180f ? deg - 360f : deg < -180f ? deg + 360f : deg;

        /// <summary>V42: largest bank near the ground, deg, and the push (share of a full pull) at a point below the nose, about -1.5 G.</summary>
        public const float UprightBankDeg = 85f;
        private const float UprightPush = 0.28f;
        /// <summary>V50: bank over a crest with room behind it, deg; from <see cref="OverFrom"/> allowed, and with less than this load asked for, G, flown.</summary>
        public const float OverBankDeg = 170f;
        private const float OverFrom = 140f, OverLoad = -4f, OverDone = -1.5f, OverSide = 4f;
        /// <summary>V47: bank per degree of aim error to the side in a steep fine turn, and its limit, deg.</summary>
        private const float FineBankGain = 6f, FineBankMax = 30f;

        /// <summary>V42: side load, G, under which the nose is pushed down at a point below, and over which the turn comes first again.</summary>
        private const float PushSideEnter = 0.8f, PushSideExit = 2.5f, PushTurnDen = 0.5f;

        /// <summary>
        /// V42: a banked turn relative to the horizon instead of the lift vector on the point. 160002 of 2026-12-25: 45 s behind a player at 20-120 m,
        /// inverted in 60 of 211 samples, each time turned back by the ground override; the nose was never within 5 deg of him.
        /// </summary>
        private static void FlyUpright(in BfmStickInput inp, ref BfmStickState state, float rx, float ry, float rz, float azDeg, float rollRateRight, float pitchRateUp,
            out float pull, out float roll, out float yaw)
        {
            float bankNow = UprightLoad(in inp, rx, ry, rz, out float loadSide, out float loadUp, out float downLoad, out float bank);
            // A point below and to the side: first the turn, then the push. Both at once cancel: the bank stood at 57 deg for 20 s, nose level.
            bool below = loadUp < 0f;
            float limit = 90f;
            // V50: an option, not a habit: with room behind a crest, him well below and little turn to fly. A push has 1.5 G at most; a point a little
            // below is pushed at, one to the side is turned to.
            bool over = below && inp.DownBankDeg > OverFrom && (state.Over ? downLoad < OverDone : downLoad < OverLoad && Math.Abs(loadSide) < OverSide);
            state.Over = over;
            state.UprightPush = below && !over && Math.Abs(loadSide) < (state.UprightPush ? PushSideExit : PushSideEnter);
            if (below && !state.UprightPush)
            {
                // V46: with height to spare the lift vector points below the horizon, so the turn also comes down. At 85 deg it never did behind a
                // player who kept turning (190339 t 60-87: nose level, 330 m above him).
                float top = Math.Max(UprightBankDeg, inp.DownBankDeg);
                bank = Clamp((float)Math.Atan2(loadSide, top > UprightBankDeg ? Math.Min(PushTurnDen, downLoad) : PushTurnDen) * RadToDeg, -top, top);
                if (over && bank * bankNow < 0f)
                {
                    // The short way: on through inverted, or on to the side it rolls to already.
                    bank = Math.Abs(bankNow) > 90f ? bank + (bankNow > 0f ? 360f : -360f) : Math.Abs(bankNow) > 20f ? -bank : bank;
                }
                loadUp = Math.Abs(bankNow) > 90f ? downLoad : 1f; // not while the lift vector points up: it would push the turn away
                limit = top;
            }
            else if (below)
            {
                bank = 0f;
                loadSide = 0f;
            }
            roll = UprightRoll(bank, bankNow, rollRateRight);
            // Only what the lift vector does now for that load; a level turn needs 1 G of it for the weight.
            double b = Clamp(bankNow, -limit, limit) / RadToDeg;
            float load = loadSide * (float)Math.Sin(b) + (loadUp - 1f) * (float)Math.Cos(b);
            float lead = inp.LeadRate ? inp.TrackRateUp / MaxPitchRateDeg(inp.Speed, inp.CornerSpeed, inp.GLimit) : 0f;
            float excess = pitchRateUp - (inp.LeadRate ? inp.TrackRateUp / RadToDeg : 0f);
            pull = Clamp(load / Math.Max(3f, inp.GLimit) + lead - excess * (PitchDamp * 0.5f), -UprightPush, inp.Effort > 0f ? Clamp(inp.Effort, 0.25f, 1f) : 0.7f);
            yaw = Math.Abs(azDeg) < 15f ? Clamp(azDeg * 0.05f, -0.5f, 0.5f) : 0f;
        }

        /// <summary>
        /// V42: the load that brings the nose on, in G: sideways (with what his own turn needs) and up. A point far to the side is turned to first,
        /// one below then comes with the steep bank; a push is for a point below and ahead. Returns our bank, deg (right wing down = positive).
        /// </summary>
        private static float UprightLoad(in BfmStickInput inp, float rx, float ry, float rz, out float side, out float up, out float down, out float bank)
        {
            float len = (float)Math.Sqrt(inp.BodyUp.X * inp.BodyUp.X + inp.BodyUp.Y * inp.BodyUp.Y);
            float ux = len > 0.05f ? inp.BodyUp.X / len : 0f;
            float uy = len > 0.05f ? inp.BodyUp.Y / len : 1f;
            float above = rx * ux + ry * uy;
            float right = rx * uy - ry * ux;
            float flat = (float)Math.Sqrt(rz * rz + right * right);
            float upDeg = (float)Math.Atan2(above, flat) * RadToDeg;
            float sideDeg = (float)Math.Atan2(right, rz) * RadToDeg * flat; // straight below him or above there is no side
            float g = Math.Max(3f, inp.GLimit);
            float perDeg = g / PitchSatDeg;
            float turn = inp.LeadRate ? inp.TrackYawRate * inp.Speed / 9.81f : 0f;
            side = Clamp(sideDeg * perDeg + turn, -g, g);
            up = Clamp(1f + upDeg * perDeg, 1f - UprightPush * g, g);
            down = Clamp(1f + upDeg * perDeg, -g, g);
            bank = Clamp((float)Math.Atan2(side, Math.Max(1f, up)) * RadToDeg, -UprightBankDeg, UprightBankDeg);
            return (float)Math.Atan2(-ux, uy) * RadToDeg;
        }

        private static float UprightRoll(float bank, float bankNow, float rollRateRight) =>
            Clamp((bank - bankNow) * RollGain - rollRateRight * RollDamp, -1f, 1f);

        /// <summary>
        /// V42: the roll of the upright turn for the fine gun stick. The roll of <see cref="FineTrack"/> follows the side error, which near the
        /// ground swung the bank from +80 to -66 deg.
        /// </summary>
        public static float UprightRoll(in BfmStickInput inp)
        {
            Vec3 d = inp.BodyDir.Normalized;
            float bankNow = UprightLoad(in inp, d.X, d.Y, d.Z, out _, out _, out _, out float bank);
            // V47: in a steep turn an error to the side of the gun is one of height: a little more or less bank, else only the rudder works on it.
            float steep = (float)Math.Sin(bankNow / RadToDeg);
            float side = Clamp((float)Math.Atan2(d.X, Math.Max(0.1f, d.Z)) * RadToDeg * FineBankGain, -FineBankMax, FineBankMax) * steep * steep;
            float top = Math.Max(UprightBankDeg, inp.DownBankDeg);
            bank = Clamp(bank + side, -top, top);
            return UprightRoll(bank, bankNow, -inp.LocalAngVel.Z);
        }

        /// <summary>V23: AoA of the sustained turn, of a break and of the last pull to a shot, as shares of the fly-by-wire's limit.</summary>
        public const float AlphaSustained = 0.65f;
        public const float AlphaHard = 0.75f;
        public const float AlphaShot = 1.1f;

        /// <summary>V23: the pull fades from full to none over ± this around the cap, deg (at the cap: about the rate of a steady turn).</summary>
        public const float AlphaFade = 5f;

        /// <summary>
        /// V23: how much angle of attack a dogfight pull may use. Beyond the best-turn angle the wing gives no more turn, only drag: a KR-67 at
        /// 160–200 m/s turns 20.3°/s at 15° with no loss of speed, 17.8°/s at 30° with 9 m/s lost every second. A weak pilot overpulls.
        /// </summary>
        public static float AlphaCapFor(float fbwLimit, float effort, bool killPull, float speedRatio, float skill)
        {
            if (fbwLimit <= 1f)
            {
                return 0f;
            }
            float share = killPull && speedRatio > 0.8f ? AlphaShot : (effort > 1.5f ? AlphaHard : AlphaSustained);
            return fbwLimit * share * (1f + 0.5f * PilotSkill.CornerDeficit.At(skill));
        }

        /// <summary>Pitch rate a full pull gives, deg/s: G limit (falling with the square of the speed below corner) over the speed.</summary>
        public static float MaxPitchRateDeg(float speed, float cornerSpeed, float gLimit)
        {
            float v = Math.Max(60f, speed);
            float g = gLimit > 1.5f ? gLimit : 9f;
            if (cornerSpeed > 1f && v < cornerSpeed)
            {
                g *= (v / cornerSpeed) * (v / cornerSpeed);
            }
            return Clamp(g * 9.81f / v * RadToDeg, 5f, 40f);
        }

        /// <summary>True when the flat turn takes over: enabled, target behind the 3/9 line, own pitch within ±45° and upright (bank &lt; 90°).</summary>
        public static bool FlatTurnApplies(in BfmStickInput inp, float ataDeg)
        {
            if (!inp.FlatTurn || ataDeg <= FlatAtaDeg)
            {
                return false;
            }
            Vec3 up = inp.BodyUp;
            float len = (float)Math.Sqrt(up.SqrLength);
            if (len < 1e-4f)
            {
                return false;
            }
            return Math.Abs(up.Z / len) < FlatPitchSin && up.Y > 0f;
        }

        /// <summary>
        /// Level turn toward the target's horizontal side: bank acos(1 / (0.85 G)), corrected by own pitch to hold the nose on the
        /// horizon, and a 0.85 pull scaled down while the bank is still far off (BMS <c>AutoTrack</c> for skill ≤ 1).
        /// </summary>
        private static void FlatTurn(in BfmStickInput inp, ref BfmStickState state, float rx, float ry, float rz, float rollRateRight,
            out float rollCmd, out float rawPull)
        {
            Vec3 up = inp.BodyUp;
            float len = (float)Math.Sqrt(up.SqrLength);
            float ux = up.X / len;
            float uy = up.Y / len;
            float uz = up.Z / len;

            // Horizontal lateral of the target: body right projected on the horizon, dotted with the target direction.
            float upDotD = ux * rx + uy * ry + uz * rz;
            float lateral = rx - ux * upDotD;
            float side;
            if (Math.Abs(lateral) > 0.1f || state.RollCommit == 0f)
            {
                side = Math.Abs(lateral) > 1e-3f ? Math.Sign(lateral) : (ux <= 0f ? 1f : -1f);
                state.RollCommit = side; // latch at dead six so the turn does not reverse
            }
            else
            {
                side = state.RollCommit;
            }

            float g = Math.Max(1.2f, FlatGFraction * (inp.GLimit > 0f ? inp.GLimit : 9f));
            float bankMag = (float)Math.Acos(1f / g) * RadToDeg;
            float pitchDeg = (float)Math.Asin(Clamp(uz, -1f, 1f)) * RadToDeg;
            // Nose rising: more bank; nose falling: less bank.
            bankMag = Clamp(bankMag + Clamp(pitchDeg * 1.5f, -20f, 15f), 30f, 95f);

            float bankNow = (float)Math.Atan2(-ux, uy) * RadToDeg; // + = right wing down
            float bankErr = side * bankMag - bankNow;
            rollCmd = Clamp(bankErr * RollGain - rollRateRight * RollDamp, -1f, 1f);
            float absErr = Math.Abs(bankErr);
            float alignScale = absErr > PullRollKneeDeg ? PullRollKneeDeg / absErr : 1f;
            rawPull = FlatGFraction * alignScale;
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
