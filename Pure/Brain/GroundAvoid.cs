using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Inputs to <see cref="GroundAvoid"/>.</summary>
    public struct GroundAvoidInput
    {
        public float RadarAlt;
        public float MinAlt;
        public float Speed;
        /// <summary>Vertical velocity component (world Y), m/s (negative = descending).</summary>
        public float VelY;
        /// <summary>Smoothed vertical acceleration (d VelY / dt), m/s² (negative = the descent is steepening).</summary>
        public float AccelY;
        /// <summary>World up vector in aircraft body axes (+x right, +y up, +z forward).</summary>
        public Vec3 BodyUp;
        /// <summary>Local roll angular velocity (+z left, -z right), rad/s.</summary>
        public float RollRateRight;
        public float GLimit;
        /// <summary>Distance to terrain / water hit along the velocity vector, m; +∞ (or ≤ 0) when the probe hit nothing.</summary>
        public float ObstacleDist;
        /// <summary>How squarely the flight path meets the hit surface: dot(−v̂, normal) clamped to 0.25–1.</summary>
        public float ObstacleFacing;
        /// <summary>Height the terrain follower holds, m; 0 = nobody follows terrain and the fixed floors apply.</summary>
        public float FollowHold;
        /// <summary>With <see cref="FollowHold"/>: <see cref="TerrainFollow.RecoveryClearance"/>, m.</summary>
        public float FollowClearance;
        /// <summary>V39: a shallow gun pass at a low target (<see cref="GroundAvoid.LowPassFloor"/>).</summary>
        public bool LowPass;
        /// <summary>V50: with <see cref="LowPass"/>, <see cref="LowRoom.Clearance"/> of a pull-out begun now, m; used when <see cref="MapKnown"/>.</summary>
        public float MapClear;
        public bool MapKnown;
    }

    /// <summary>Which rule fired the override.</summary>
    public enum GroundAvoidTrigger : byte
    {
        None,
        /// <summary>Predicted radar altitude below the pull-out altitude.</summary>
        Altitude,
        /// <summary>Terrain or water ahead along the velocity vector closer than the pull-out distance.</summary>
        Terrain,
        /// <summary>Below the floor and not climbing.</summary>
        Emergency,
    }

    /// <summary>What <see cref="GroundAvoid.Check"/> found: whether to recover, and the numbers behind it (for the trace).</summary>
    public struct GroundAvoidCheck
    {
        public bool Fire;
        /// <summary>Recovery altitude needed at the predicted state, m above terrain.</summary>
        public float Needed;
        /// <summary>Radar altitude predicted after the reaction time, m.</summary>
        public float AltPred;
        /// <summary>Vertical velocity predicted after the reaction time, m/s.</summary>
        public float VelYPred;
        /// <summary>Roll error from wings level, deg (+ = lift vector right of world up).</summary>
        public float BankDeg;
        /// <summary>Reaction time used for the prediction: roll to upright plus G onset, s.</summary>
        public float React;
        /// <summary>Distance needed to pull clear of the obstacle ahead, m (0 when the probe hit nothing).</summary>
        public float NeededObstacle;
        public GroundAvoidTrigger Trigger;
    }

    /// <summary>
    /// Falcon 4 / FreeFalcon <c>GroundCheck</c> / <c>PullUp</c> (<c>digi/ground.cpp</c>) as a final direct-stick safety override.
    /// Predicts the state after the time it takes to roll upright and load up (the descent keeps steepening in a nose-low turn), computes
    /// the turn-radius recovery altitude for that state, and when the predicted altitude is below it, overrides the stick to roll wings
    /// level towards the sky and pull until the climb is restored.
    /// 0.16.2: the prediction and the realistic G replace a check on the current sink alone (run 20261122_120952: 31 of 44 deaths were
    /// ground impacts, the override fired ~0.5–1 s late in nose-low 6 G turns at 300–600 m and dropped the pull to 0 while rolling).
    /// </summary>
    public static class GroundAvoid
    {
        private const float RadToDeg = 180f / (float)Math.PI;

        /// <summary>Roll rate assumed for rolling the lift vector upright, deg/s.</summary>
        public const float RollRateDeg = 120f;
        /// <summary>Time for the load factor to build once upright, s.</summary>
        public const float GOnset = 0.5f;
        /// <summary>V50: roll rate of the reaction where the map shows the ground, deg/s (fighters of the recordings: 200).</summary>
        public const float MapRollRateDeg = 180f;
        /// <summary>Margin of descent at the predicted sink, s.</summary>
        public const float SinkMargin = 1f;
        /// <summary>Above this roll error no pull (it would pull towards the ground); full pull below <see cref="FullPullBankDeg"/>.</summary>
        public const float NoPullBankDeg = 100f;
        public const float FullPullBankDeg = 60f;

        /// <summary>Load factor a recovery can count on: half the G limit, 3–5 G (KR-67 / FS-12 reached ~5 G in the run's pull-outs).</summary>
        public static float EffectiveG(float gLimit) => Clamp(0.5f * gLimit, 3f, 5f);

        /// <summary>While terrain is followed: below this share of the hold and not climbing is an emergency.</summary>
        public const float FollowEmergency = 0.45f;
        /// <summary>While terrain is followed: a recovery started now must clear the ground by this share of the hold.</summary>
        public const float FollowClearShare = 0.35f;

        /// <summary>Minimum recovery altitude above terrain for a dive state, m.</summary>
        public static float RecoveryAltitude(float minAlt, float speed, float velY, float gLimit)
        {
            float floor = Math.Max(120f, minAlt + 80f);
            if (velY >= -1f || speed < 10f)
            {
                return floor;
            }
            float sink = -velY;
            float sinDive = Math.Min(1f, sink / speed);
            float cosDive = (float)Math.Sqrt(Math.Max(0f, 1f - sinDive * sinDive));
            float turnRadius = speed * speed / (EffectiveG(gLimit) * 9.81f);
            // Altitude lost during a pull-out arc from dive angle to level, plus a margin of descent.
            float pullOutLoss = turnRadius * (1f - cosDive) + sink * SinkMargin;
            return floor + pullOutLoss;
        }

        /// <summary>V39: as above; <paramref name="lowPass"/> = a shallow gun pass at a low target.</summary>
        public static float RecoveryAltitude(float minAlt, float speed, float velY, float gLimit, bool lowPass)
        {
            float sink = Math.Max(0f, -velY);
            if (!lowPass || sink > LowPassDive * Math.Max(speed, 10f))
            {
                return RecoveryAltitude(minAlt, speed, velY, gLimit);
            }
            float sin = sink / Math.Max(speed, 10f);
            float radius = speed * speed / (EffectiveG(gLimit) * 9.81f);
            return LowPassFloor + radius * (1f - (float)Math.Sqrt(1f - sin * sin)) + 0.5f * sink;
        }

        /// <summary>V39: the gun pass may go on: just before <see cref="Check"/> would take the stick in a wings-level dive.</summary>
        public static bool RoomForLowPass(float radarAlt, float minAlt, float speed, float velY, float gLimit) =>
            radarAlt + Math.Min(0f, velY) * (GOnset + 0.3f) > RecoveryAltitude(minAlt, speed, velY, gLimit, true);

        /// <summary>V39: clearance after a gun pass at a low target, m, and the steepest dive (sine) it holds for. With the 142 m of the other
        /// modes a KR-67 had to look up from a player at 20–75 m from 1.2 km on (152315, t 73–82).</summary>
        public const float LowPassFloor = 55f;
        public const float LowPassDive = 0.5f;

        /// <summary>V28: lowest flight of a chase, m above the aircraft's minimum: just over the height below which the guns do not aim down.</summary>
        public const float ChaseFloor = 220f;

        /// <summary>V28: descent allowed for in <see cref="MaxDiveAngle"/>, s: more than the reaction at 90° of bank plus <see cref="SinkMargin"/>.</summary>
        public const float DiveMargin = 2.5f;

        /// <summary>V28: a point further off the nose than this gets the old deck step by step, all of it from the second value on, deg.</summary>
        public const float TurnDeckFrom = 60f;
        public const float TurnDeckFull = 90f;

        /// <summary>V28: the steepest dive (0–90 deg) from which the pull-out still fits into <paramref name="height"/> metres.</summary>
        public static float MaxDiveAngle(float height, float speed, float gLimit)
        {
            if (height <= 0f || speed < 10f)
            {
                return 0f;
            }
            double radius = speed * speed / (EffectiveG(gLimit) * 9.81f);
            double margin = speed * DiveMargin;
            if (height >= radius + margin)
            {
                return 90f;
            }
            // radius × (1 − cos a) + margin × sin a = height
            double cos = (radius - height) / Math.Sqrt(radius * radius + margin * margin);
            return Clamp((float)(Math.Acos(cos) - Math.Atan2(margin, radius)) * RadToDeg, 0f, 90f);
        }

        /// <summary>Hard deck of a turn, m above terrain (0.16.2): grows with the pull-out radius at the current speed.</summary>
        public static float TurnDeck(float minAlt, float speed, float gLimit) =>
            minAlt + Math.Max(150f, 0.8f * speed * speed / (EffectiveG(gLimit) * 9.81f));

        /// <summary>
        /// V28: how low a point <paramref name="distance"/> m away (horizontally) may lie, m relative to us. The deck of 0.16.2 was used for
        /// every point: 1430 m at 275 m/s, so a KR-67 flew level at 1400 m above a player who ran at 40 m (2026-12-25, 142153 t 56–88).
        /// </summary>
        public static float LowestAim(float radarAlt, float minAlt, float speed, float gLimit, float distance, float offNose, float chaseFloor = ChaseFloor)
        {
            float turn = TurnDeck(minAlt, speed, gLimit) - radarAlt;
            float share = Clamp((offNose - TurnDeckFrom) / (TurnDeckFull - TurnDeckFrom), 0f, 1f);
            if (share >= 1f)
            {
                return turn;
            }
            float floor = minAlt + chaseFloor - radarAlt;
            float dive = Math.Min(89f, MaxDiveAngle(-floor, speed, gLimit));
            float chase = Math.Max(floor, -Math.Max(0f, distance) * (float)Math.Tan(dive / RadToDeg));
            return chase + (turn - chase) * share;
        }

        /// <summary>
        /// V30: there is height for a hard manoeuvre now: the pull-out from the present descent fits, with the reaction at 90° of bank.
        /// Replaces fixed heights of 600–1500 m, under which most dogfights are flown.
        /// </summary>
        public static bool RoomToPull(float radarAlt, float minAlt, float speed, float velY, float gLimit) =>
            radarAlt > RecoveryAltitude(minAlt, speed, velY, gLimit) + Math.Max(0f, -velY) * (DiveMargin - SinkMargin);

        /// <summary>V30: seconds of a downward pull <see cref="RoomToPullDown"/> looks ahead; asked again every frame.</summary>
        public const float DownPullSeconds = 1f;

        /// <summary>V30: the pull-out still fits after another second of pulling down.</summary>
        public static bool RoomToPullDown(float radarAlt, float minAlt, float speed, float velY, float gLimit) =>
            RoomToPull(radarAlt, minAlt, speed, Math.Max(-speed, velY - Math.Max(gLimit, 1f) * 9.81f * DownPullSeconds), gLimit);

        /// <summary>V42: no height to pull down inverted: the stick stays upright, with a margin before it is let go.</summary>
        public static bool Upright(bool before, float radarAlt, float minAlt, float speed, float velY, float gLimit) =>
            !RoomToPullDown(before ? 0.8f * radarAlt : radarAlt, minAlt, speed, velY, gLimit);

        /// <summary>
        /// V44: sine of the steepest descent (negative = climb) of a gun pass at this height that neither rule of <see cref="Check"/> interrupts over
        /// level ground. The aim is held there instead of breaking the attack off.
        /// </summary>
        public static float LowPassSink(float radarAlt, float speed, float gLimit)
        {
            if (radarAlt <= LowPassFloor)
            {
                return -Math.Min(0.15f, (LowPassFloor - radarAlt) * 0.004f + 0.02f);
            }
            speed = Math.Max(speed, 10f);
            float lo = 0f;
            float hi = Math.Min(LowPassDive, radarAlt / LowPassLook(speed, gLimit));
            for (int i = 0; i < 10; i++)
            {
                float mid = 0.5f * (lo + hi);
                if (RoomForLowPass(radarAlt, 0f, speed, -mid * speed, gLimit))
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }
            return lo;
        }

        /// <summary>V46: largest bank of a turn downwards near the ground, deg: 9 G at 108 deg sink with 3.8 G.</summary>
        public const float MaxDownBankDeg = 108f;
        /// <summary>V46: sine of descent still to spare for the whole of <see cref="MaxDownBankDeg"/>.</summary>
        private const float DownBankRoom = 0.12f;

        /// <summary>
        /// V46: how far past the vertical the lift vector may point in a turn to a low target: as long as the descent stays under what
        /// <see cref="LowPassSink"/> lets the ground override accept half a second from now.
        /// </summary>
        public static float DownBankDeg(float radarAlt, float speed, float velY, float gLimit)
        {
            float sink = -velY / Math.Max(speed, 10f);
            float room = LowPassSink(radarAlt + Math.Min(0f, velY) * GOnset, speed, gLimit) - sink;
            return BfmStick.UprightBankDeg + (MaxDownBankDeg - BfmStick.UprightBankDeg) * Clamp(room / DownBankRoom, 0f, 1f);
        }

        /// <summary>V44: the aim is raised for ground ahead inside this many <see cref="LowPassLook"/>; sine of the climb per missing look, and its limit.</summary>
        private const float RidgeNear = 1.7f, RidgeMax = 0.75f, RidgeSlope = 2.5f;

        /// <summary>V44: distance to ground met at a glancing angle, little banked, at which <see cref="Check"/> takes the stick, m.</summary>
        private static float LowPassLook(float speed, float gLimit) =>
            speed * (GOnset + SinkMargin + 0.3f) + 0.25f * speed * speed / (EffectiveG(gLimit) * 9.81f);

        /// <summary>V44: the aim point, raised as far as <see cref="LowPassSink"/> asks; the direction to him stays. <paramref name="floor"/> = height to end at, <paramref name="obstacle"/> = distance to the ground along the flight path, m.</summary>
        public static Vec3 LowPassAim(Vec3 self, Vec3 point, float radarAlt, float speed, float gLimit, float floor = LowPassFloor,
            float obstacle = float.PositiveInfinity, float mapSink = float.NaN)
        {
            float sin = float.IsNaN(mapSink) ? LowPassSink(radarAlt - (floor - LowPassFloor), speed, gLimit) : mapSink;
            // Rising ground ahead: up early and gently, before the override pulls the nose off him.
            float near = obstacle > 0f ? obstacle / LowPassLook(speed, gLimit) : 2f;
            if (near < RidgeNear && float.IsNaN(mapSink))
            {
                sin = Math.Min(sin, near > 1f ? Math.Max(0f, sin) * (near - 1f) / (RidgeNear - 1f) : -Math.Min(RidgeMax, RidgeSlope * (1f - near)));
            }
            point.Y = Math.Max(point.Y, self.Y - (point - self).Flat.Length * sin / (float)Math.Sqrt(1f - sin * sin));
            return point;
        }

        /// <summary>V43: lowest pursuit behind a low target, m over the ground: a little over his height, so the shot is nearly level.</summary>
        public static float FollowFloor(float hisRadarAlt, float minAlt) => Clamp(hisRadarAlt + 30f, 80f, minAlt + ChaseFloor);

        /// <summary>Predicts the state after the reaction time and compares it with the recovery altitude.</summary>
        public static GroundAvoidCheck Check(in GroundAvoidInput inp)
        {
            var r = new GroundAvoidCheck();
            r.BankDeg = (float)Math.Atan2(inp.BodyUp.X, inp.BodyUp.Y) * RadToDeg;
            r.React = Math.Abs(r.BankDeg) / RollRateDeg + GOnset;
            float ay = Math.Min(0f, inp.AccelY);
            float t = r.React;
            r.AltPred = inp.RadarAlt + inp.VelY * t + 0.5f * ay * t * t;
            r.VelYPred = inp.VelY + ay * t;
            // Speed grows a little in the dive; the vertical part cannot exceed it.
            float speed = Math.Max(inp.Speed, Math.Abs(r.VelYPred));
            r.Needed = RecoveryAltitude(inp.MinAlt, speed, r.VelYPred, inp.GLimit, inp.LowPass);
            bool follow = inp.FollowHold > 0f;
            bool emergencyLow = inp.RadarAlt < (follow ? inp.FollowHold * FollowEmergency : inp.LowPass ? 0.8f * LowPassFloor : Math.Max(90f, inp.MinAlt)) && inp.VelY < 2f;
            bool descending = inp.VelY < -1f || r.VelYPred < -1f;
            if (follow)
            {
                r.AltPred = inp.FollowClearance;
                r.Needed = inp.FollowHold * FollowClearShare;
                descending = true;
            }
            bool map = inp.LowPass && inp.MapKnown && !follow;
            if (map)
            {
                r.AltPred = inp.MapClear;
                r.Needed = LowRoom.Clear;
                descending = true;
                emergencyLow = inp.RadarAlt < LowRoom.Clear && inp.VelY < 2f;
            }
            if (emergencyLow)
            {
                r.Trigger = GroundAvoidTrigger.Emergency;
            }
            else if (descending && r.AltPred < r.Needed)
            {
                r.Trigger = GroundAvoidTrigger.Altitude;
            }
            if (inp.ObstacleDist > 0f && !float.IsInfinity(inp.ObstacleDist) && !float.IsNaN(inp.ObstacleDist))
            {
                // 0.16.2: terrain ahead (the vanilla TerrainWarningSystem look-ahead, which the direct-stick paths bypass). Pulling clear of a
                // surface met head-on takes the reaction distance plus one pull-out radius; a glancing slope needs less.
                float facing = Clamp(inp.ObstacleFacing, 0.25f, 1f);
                float radius = inp.Speed * inp.Speed / (EffectiveG(inp.GLimit) * 9.81f);
                // V50: the map has the ground; the probe is left for what is not in it.
                r.NeededObstacle = map ? inp.Speed * (Math.Abs(r.BankDeg) / MapRollRateDeg + GOnset) + 0.5f * radius * facing
                    : inp.Speed * (r.React + SinkMargin) + radius * facing;
                if (r.Trigger == GroundAvoidTrigger.None && inp.ObstacleDist < r.NeededObstacle)
                {
                    r.Trigger = GroundAvoidTrigger.Terrain;
                }
            }
            r.Fire = r.Trigger != GroundAvoidTrigger.None;
            return r;
        }

        /// <summary>
        /// Checks terrain safety and overrides <paramref name="pitch"/>, <paramref name="roll"/>, <paramref name="yaw"/>,
        /// <paramref name="throttle"/> when recovery is required. Returns true if the override fired.
        /// </summary>
        public static bool Apply(in GroundAvoidInput inp, ref float pitch, ref float roll, ref float yaw, ref float throttle)
        {
            return Apply(in inp, ref pitch, ref roll, ref yaw, ref throttle, out _);
        }

        public static bool Apply(in GroundAvoidInput inp, ref float pitch, ref float roll, ref float yaw, ref float throttle, out GroundAvoidCheck check)
        {
            check = Check(in inp);
            if (!check.Fire)
            {
                return false;
            }

            // Roll shortest way to put lift vector (+y) onto world up.
            float bankErrDeg = check.BankDeg;
            roll = Clamp(bankErrDeg / 35f - inp.RollRateRight * 0.18f, -1f, 1f);

            // Pull while rolling as long as the lift vector is not below the horizon; inverted, hold unloaded until right side up.
            float absBank = Math.Abs(bankErrDeg);
            float pullScale = Clamp((NoPullBankDeg - absBank) / (NoPullBankDeg - FullPullBankDeg), 0f, 1f);
            float urgency = check.Trigger == GroundAvoidTrigger.Terrain
                ? 1f // a surface ahead: full pull, the FBW keeps it inside the limits
                : Clamp((check.Needed - check.AltPred) / 150f + 0.5f, 0.6f, 1f);
            pitch = -urgency * pullScale; // negative = pull up
            yaw = 0f;
            throttle = Math.Max(throttle, 0.9f);
            return true;
        }

        /// <summary>Inputs for AutoAim / Delegate predictive ground avoidance recovery.</summary>
        public struct AutoAimInput
        {
            public GroundAvoidInput Base;
            public float NosePitchDeg;
            /// <summary>Positive when pitching nose up (<c>-localAngVel.x</c>), rad/s.</summary>
            public float PitchRateUp;
            /// <summary>Aircraft max pitch rate (rad/s; fallback 0.9 if unknown).</summary>
            public float MaxPitchRate;
            public bool GroundAvoidOn;
            /// <summary>LT5: climb angle the terrain ahead asks for, deg (0 = not followed): a steep slope is climbed as steeply as it is.</summary>
            public float PathDeg;
        }

        /// <summary>From this climb angle of the terrain path on the recovery pitches up to the path, not to its fixed 12-16 deg.</summary>
        private const float SlopePathDeg = 10f;
        private const float MaxSlopePathDeg = 35f;
        private const float SlopeAoaDeg = 3f;

        /// <summary>Result of <see cref="ComputeAutoAimRecovery"/>.</summary>
        public struct AutoAimResult
        {
            public bool Override;
            public float Pitch;
            public float Roll;
            public float Yaw;
            public float Throttle;
            public GroundAvoidCheck Check;
        }

        /// <summary>
        /// Predictive ground avoidance for <c>AutoAim</c> and <c>Delegate</c> paths.
        /// Fixes two bugs found in 21.12 Cold Front traces:
        /// (1) <c>holdRecovery</c> previously kept holding while <c>!check.Fire</c> at safe altitude (&gt; 300 m AGL) and fed
        /// stale previous-frame <c>controls.pitch</c> into <c>gaPull</c>, decaying pitch to near-zero while locking wings level.
        /// (2) Double <c>gScale * rateScale</c> (0.28 on 12-G Hammerhead, 0.37 on 10-G Revoker) choked pull-up authority to 2-3 G
        /// even during emergency &lt; 150 m AGL pull-outs, causing CFITs.
        /// </summary>
        public static AutoAimResult ComputeAutoAimRecovery(in AutoAimInput inp)
        {
            var res = new AutoAimResult();
            GroundAvoidCheck check = Check(in inp.Base);
            res.Check = check;

            bool follow = inp.Base.FollowHold > 0f;
            float hardFloor = follow ? inp.Base.FollowHold * FollowEmergency : Math.Max(45f, inp.Base.MinAlt);
            bool urgentTerrain = check.Trigger == GroundAvoidTrigger.Terrain
                && inp.Base.ObstacleDist > 0f
                && inp.Base.ObstacleDist < Math.Max(250f, inp.Base.Speed * 3.5f);
            bool urgent = urgentTerrain
                || (check.Trigger == GroundAvoidTrigger.Altitude
                    && (follow || inp.Base.VelY < -14f || check.AltPred < Math.Max(50f, inp.Base.MinAlt)))
                || check.Trigger == GroundAvoidTrigger.Emergency
                || (inp.Base.RadarAlt < hardFloor && inp.Base.VelY < -3f);

            // Release holdRecovery as soon as terrain/altitude check clears with safe AGL margin (> hardFloor + 80 m)
            // so DefeatMode / AutoAim immediately regains bank authority instead of staying frozen wings-level.
            bool stillNearFloor = inp.Base.RadarAlt < hardFloor + (follow ? 0.2f * inp.Base.FollowHold : 80f) && inp.Base.VelY < 2f;
            // LT5: at 16 deg of pitch an aircraft flies into a slope steeper than that. Zero while the ground asks for less.
            float slopePitch = inp.PathDeg > SlopePathDeg ? Math.Min(inp.PathDeg, MaxSlopePathDeg) + SlopeAoaDeg : 0f;
            bool holdRecovery = inp.GroundAvoidOn && inp.NosePitchDeg < Math.Max(16f, slopePitch)
                && (urgentTerrain || check.Fire || stillNearFloor);

            if ((!urgent && !holdRecovery) || (inp.NosePitchDeg >= Math.Max(18f, slopePitch + 2f) && inp.Base.VelY >= 4f && !urgentTerrain))
            {
                res.Override = false;
                return res;
            }

            float pitchOut = 0f;
            float rollOut = 0f;
            float yawOut = 0f;
            float throttle = 1f;
            bool appliedFire = Apply(in inp.Base, ref pitchOut, ref rollOut, ref yawOut, ref throttle, out GroundAvoidCheck applied);
            res.Check = applied;

            float absBank = Math.Abs(applied.BankDeg);
            float pullScale = Clamp((NoPullBankDeg - absBank) / (NoPullBankDeg - FullPullBankDeg), 0f, 1f);
            if (!appliedFire)
            {
                // Hold-recovery while !check.Fire: actively roll wings upright (never leave stale controls.roll).
                rollOut = Clamp(applied.BankDeg / 35f - inp.Base.RollRateRight * 0.18f, -1f, 1f);
                yawOut = 0f;
            }

            float maxPitchRate = inp.MaxPitchRate > 0.2f ? inp.MaxPitchRate : 0.9f;
            float gScale = Clamp(5f / Math.Max(5f, inp.Base.GLimit), 0.35f, 1f);
            float rateScale = Clamp(0.75f / Math.Max(0.75f, maxPitchRate), 0.55f, 1f);
            float mildScale = gScale * rateScale;

            // Emergency low-altitude or terrain-ahead pull-outs must not be choked to 2-3 G on 10-12 G aircraft,
            // but mild NOE descents (e.g. -14 m/s at 125 m AGL) must stay in damped mildScale so 12 G UCAVs
            // (Q-4D Hammerhead) do not whip to +40 deg pitch and trigger a -11 G AutoAim push-down tumble.
            bool emergencyLow = urgentTerrain
                || check.Trigger == GroundAvoidTrigger.Emergency
                || inp.Base.RadarAlt < hardFloor + 35f
                || check.AltPred < hardFloor + 15f
                || (inp.Base.RadarAlt < hardFloor + 90f && inp.Base.VelY < -25f);
            bool emergencyPull = emergencyLow && (inp.Base.VelY < 0f || urgentTerrain);

            float targetPitchDeg = emergencyPull ? 16f : (urgentTerrain ? 15f : 12f);
            targetPitchDeg = Math.Max(targetPitchDeg, slopePitch);
            float dampGain = emergencyPull ? 0.35f : 0.55f;
            float pdPull = Clamp((targetPitchDeg - inp.NosePitchDeg) * 0.06f - inp.PitchRateUp * dampGain, -0.15f, 1f);

            float finalPull;
            if (appliedFire)
            {
                float rawPull = Math.Max(0f, -pitchOut);
                if (emergencyPull)
                {
                    float emergencyGScale = Clamp(7f / Math.Max(7f, inp.Base.GLimit), 0.50f, 1f);
                    float emergencyScale = Clamp(1f - Math.Max(0f, inp.Base.RadarAlt - hardFloor) / 140f, 0.75f, 1f) * emergencyGScale;
                    float effScale = Math.Max(mildScale, emergencyScale);
                    float gaPull = rawPull * effScale;
                    // Once nose is safely above +8 deg, always cap by pdPull so high-G UCAVs never overshoot past +20 deg.
                    finalPull = inp.NosePitchDeg > 8f ? Math.Min(gaPull, pdPull) : Math.Max(gaPull, pdPull * pullScale);
                }
                else
                {
                    float gaPull = rawPull * mildScale;
                    finalPull = gaPull > 0f ? Math.Min(gaPull, pdPull) : pdPull * pullScale;
                }
            }
            else
            {
                // Hold-recovery when GroundAvoid.Apply did not fire: use pdPull scaled by upright pullScale
                // (never feed stale previous-frame controls.pitch into gaPull).
                finalPull = pdPull * pullScale;
            }

            if (slopePitch > 0f)
            {
                finalPull = Math.Max(finalPull, pdPull * pullScale);
            }

            res.Override = true;
            res.Pitch = Clamp(-finalPull, -1f, 1f);
            res.Roll = Clamp(rollOut, -1f, 1f);
            res.Yaw = Clamp(yawOut, -1f, 1f);
            res.Throttle = throttle;
            return res;
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}
