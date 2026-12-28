using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Inputs of one flight-assist decision.</summary>
    public struct AssistInput
    {
        /// <summary>The manoeuvre asks for more pitch rate than the fly-by-wire allows (a hard pull in a fight).</summary>
        public bool Requested;

        /// <summary>Dynamic pressure relative to corner speed at sea level (IL <c>FlyByWire</c> num2: the limits stay above 1.2).</summary>
        public float QRatio;

        /// <summary>Speed relative to the aircraft's corner speed.</summary>
        public float SpeedRatio;
        public float RadarAlt;
        public float MinAltitude;
        public float BloodPressure;

        public bool CurrentlyOff;
        /// <summary>True during a close kill pull or TVC 1-circle fight where a lower speed floor (0.30 × corner) is allowed.</summary>
        public bool AllowPostStall;
        public float Now;
        public float LastSwitchAt;
    }

    /// <summary>Tuning of <see cref="AssistPolicy"/> (config <c>Brain.FlightAssist</c>).</summary>
    public struct AssistTuning
    {
        /// <summary>Off only while the dynamic pressure is below this (IL: above 1.2 the fly-by-wire limits apply anyway).</summary>
        public float MaxQRatio;

        /// <summary>Back on below this fraction of corner speed: the energy floor.</summary>
        public float EnergyFloor;

        /// <summary>Off only from above this fraction of corner speed (hysteresis over the floor).</summary>
        public float EnterSpeed;

        /// <summary>Back on below this blood pressure (the player's blackout starts at 0.6), off again only above <see cref="GlocResume"/>.</summary>
        public float GlocFloor;
        public float GlocResume;

        /// <summary>Assist stays on at least this long before the next off, s (one snapshot, then fly the fight with the limits).</summary>
        public float MinDwell;

        /// <summary>Longest assist-off period, s: a snapshot, not a sustained turn (measured 0.14.0: assist off turns no faster
        /// over a sustained pull, it only bleeds speed).</summary>
        public float MaxOff;

        /// <summary>Shortest assist-off period, s, unless safety ends it (the fly-by-wire blends over ~1 s).</summary>
        public float MinOff;

        public static AssistTuning Default => new AssistTuning
        {
            MaxQRatio = 1.2f,
            EnergyFloor = 0.68f,
            EnterSpeed = 0.78f,
            GlocFloor = 0.62f,
            GlocResume = 0.8f,
            MinDwell = 2.0f,
            MaxOff = 3.0f,
            MinOff = 0.3f,
        };
    }

    /// <summary>
    /// When a bot flies with flight assist off (0.14.0, community request): only in a fight that
    /// asks for a hard pull, only below corner speed (where the G limit and the 25° alpha limiter bind), and back on at the energy floor, near
    /// the ground or when its G-LOC budget runs low. Safety turns it on at once; the rest respects the dwell.
    /// </summary>
    public static class AssistPolicy
    {
        public const float PostStallEnergyFloor = 0.52f;

        private static float EffectiveFloor(in AssistInput i, in AssistTuning t) =>
            i.AllowPostStall ? Math.Min(t.EnergyFloor, PostStallEnergyFloor) : t.EnergyFloor;

        public static bool WantOff(in AssistInput i, in AssistTuning t)
        {
            float floor = EffectiveFloor(in i, in t);
            float enter = i.AllowPostStall ? Math.Min(t.EnterSpeed, PostStallEnergyFloor + 0.08f) : Math.Max(floor, t.EnterSpeed);
            return i.Requested && i.QRatio < t.MaxQRatio && i.RadarAlt > i.MinAltitude
                && i.SpeedRatio > (i.CurrentlyOff ? floor : Math.Max(floor, enter))
                && i.BloodPressure > (i.CurrentlyOff ? t.GlocFloor : t.GlocResume);
        }

        /// <summary>True when safety demands assist on now (no dwell).</summary>
        public static bool MustBeOn(in AssistInput i, in AssistTuning t)
        {
            float floor = EffectiveFloor(in i, in t);
            return (i.CurrentlyOff && i.Now - i.LastSwitchAt >= t.MaxOff) || i.SpeedRatio <= floor || i.RadarAlt <= i.MinAltitude || i.BloodPressure <= t.GlocFloor;
        }

        /// <summary>The assist state to fly: true = off.</summary>
        public static bool Decide(in AssistInput i, in AssistTuning t)
        {
            if (i.CurrentlyOff && MustBeOn(in i, in t))
            {
                return false;
            }
            bool want = WantOff(in i, in t);
            if (want == i.CurrentlyOff)
            {
                return i.CurrentlyOff;
            }
            return i.Now - i.LastSwitchAt >= (i.CurrentlyOff ? t.MinOff : t.MinDwell) ? want : i.CurrentlyOff;
        }

        /// <summary>
        /// V9: assist off to bring the nose on a close target, not to turn with him. In a sustained turn it gains no rate and only bleeds
        /// speed: 252 → 172 m/s in 7 s at up to 33° AoA against a player who kept 265–295 m/s (2026-12-25).
        /// </summary>
        public static bool NoseSnap(float range, float ata, float maxRange, float minAta, float maxAta) =>
            range <= maxRange && ata > minAta && ata <= maxAta;

        /// <summary>V23: longest assist-off snap in a dogfight, s, and the speed it needs (× corner).</summary>
        public const float DogfightMaxOff = 1.5f;
        public const float DogfightEnterSpeed = 0.88f;
        public const float DogfightFloor = 0.78f;

        /// <summary>V23: a snap of 3 s cost 23–30 m/s and ended at 38–46° AoA (2026-12-25, 140110 and 140524): shorter, and only with speed.</summary>
        public static AssistTuning InDogfight(AssistTuning t)
        {
            t.MaxOff = Math.Min(t.MaxOff, DogfightMaxOff);
            t.EnterSpeed = Math.Max(t.EnterSpeed, DogfightEnterSpeed);
            t.EnergyFloor = Math.Max(t.EnergyFloor, DogfightFloor);
            return t;
        }

        /// <summary>Dynamic pressure relative to corner speed at sea level, as the fly-by-wire computes it.</summary>
        public static float QRatio(float speed, float airDensity, float corner)
        {
            if (corner <= 1f)
            {
                return 2f;
            }
            return speed * speed * airDensity / (corner * corner * 1.225f);
        }
    }

    /// <summary>
    /// The bot's own limiter while flight assist is off (0.14.0). With assist off the game turns the stick into a raw pitch-rate
    /// demand up to <c>maxPitchAngularVel</c> (1 rad/s): an autopilot that pulls full stick then stalls the wing, bleeds speed and gains
    /// no g (first smoke run: 2-5 g, the ace sat at 80 m/s and lost both gun fights). A good pilot pulls to the best-turn angle of
    /// attack, a little past the fly-by-wire's 25°, not beyond. So: the rate demand is capped at the G-limit rate without the
    /// fly-by-wire's below-corner scaling, and the stick is eased off above <c>alphaMax</c>.
    /// </summary>
    public static class AssistLimiter
    {
        /// <summary>The stick to feed the fly-by-wire with assist off.</summary>
        /// <param name="pitch">Raw stick (−1..1), the game's sign.</param>
        /// <param name="alphaDeg">Angle of attack as the fly-by-wire measures it (<c>atan2(localVel.y, localVel.z)</c>), degrees, signed.</param>
        public static float Stick(float pitch, float alphaDeg, float speed, float corner, float gLimit, float maxPitchRate, float alphaMax)
        {
            if (maxPitchRate <= 0f)
            {
                return pitch;
            }
            // Allow 1.45x steady-state G-rate headroom so pitch rate has d(alpha)/dt authority to snap the nose to high AoA
            // (actual AoA is governed by alphaMax below and sustained G by GlocModel).
            float rateCap = 1.45f * gLimit * 9.81f / Math.Max(speed, 0.5f * Math.Max(corner, 1f));
            float stickCap = Math.Min(1f, rateCap / maxPitchRate);
            if (pitch > stickCap)
            {
                pitch = stickCap;
            }
            else if (pitch < -stickCap)
            {
                pitch = -stickCap;
            }
            float margin = alphaMax - Math.Abs(alphaDeg);
            if (margin < 3f && Math.Sign(alphaDeg) == Math.Sign(pitch))
            {
                // Smoothly ease pull to neutral (0) over the last 3° into alphaMax; never reverse into a negative-G push.
                float scale = margin <= 0f ? 0f : margin / 3f;
                pitch *= scale;
            }
            return pitch;
        }

        /// <summary>
        /// Dynamic AoA ceiling for assist-off flight: standard airframes pull past FBW alpha; pitch-TVC airframes (Vortex, Ifrit)
        /// retain pitch authority deeper into post-stall; <paramref name="wantKillPull"/> opens controlled post-stall for an imminent kill shot.
        /// </summary>
        public static float AlphaCeiling(float fbwAlphaLimit, float baseMargin, bool hasPitchTvc, bool wantHighAoa, float speed, float corner, bool wantKillPull = false)
        {
            float margin = baseMargin;
            if (wantHighAoa)
            {
                margin = Math.Max(margin, 8f);
                if (hasPitchTvc && corner > 1f && speed < 0.85f * corner)
                {
                    margin = Math.Max(margin, 16f);
                }
            }
            if (wantKillPull)
            {
                margin = Math.Max(margin, 14f);
                if (hasPitchTvc && corner > 1f && speed < 0.90f * corner)
                {
                    margin = Math.Max(margin, 24f);
                }
            }
            if (corner > 1f)
            {
                // V14: with little speed the extra angle ends in a departure (KR-67: 37° → 89° in 2 s at 85 m/s, 0.43 of corner).
                float left = (speed / corner - SlowAlphaEnd) / (SlowAlphaStart - SlowAlphaEnd);
                margin *= left < 0f ? 0f : (left > 1f ? 1f : left);
            }
            return fbwAlphaLimit + margin;
        }

        /// <summary>V14: the margin over the fly-by-wire's limiter fades out between these shares of corner speed.</summary>
        public const float SlowAlphaStart = 0.6f;
        public const float SlowAlphaEnd = 0.4f;

        /// <summary>V14: above this AoA the aircraft has departed, and it is flying again below <see cref="RecoveredAlpha"/>, deg.</summary>
        public const float DepartedAlpha = 45f;
        public const float RecoveredAlpha = 30f;

        /// <summary>V14: out of controlled flight (with hysteresis). <paramref name="limit"/> = the AoA that starts the recovery, deg.</summary>
        public static bool Departed(bool recovering, float alphaDeg, float limit) =>
            Math.Abs(alphaDeg) > (recovering ? RecoveredAlpha : Math.Max(DepartedAlpha, limit));

        /// <summary>V14: the nose comes back at most this fast, rad/s, at <see cref="RecoveryGain"/> per second of the angle left.</summary>
        public const float RecoveryRate = 0.4f;
        public const float RecoveryGain = 1f;

        /// <summary>V14: the fly-by-wire moves its output at most 2 per second, so the stick answers to the angle this many seconds ahead.</summary>
        public const float RecoveryLead = 0.4f;

        /// <summary>
        /// V14: the stick that brings the nose back to the flight path, whatever the pilot asked for. Alpha and pitch have the same sign in
        /// the game (a nose above the path is negative, and so is a pull), so the recovery is the opposite of the alpha. It asks for a pitch rate
        /// that fades with the angle: a full push came too late off again and threw 12 G Hammerheads from +56° to −90° (2026-12-26 160252, 164603).
        /// </summary>
        /// <param name="pitchRate">Local angular velocity around x, rad/s, + = nose down.</param>
        /// <param name="qRatio">Dynamic pressure relative to corner speed (<see cref="AssistPolicy.QRatio"/>).</param>
        public static float Recovery(float alphaDeg, float pitchRate, float speed, float corner, float gLimit, float qRatio)
        {
            const float rad = (float)(Math.PI / 180.0);
            float ahead = alphaDeg * rad + pitchRate * RecoveryLead;
            float want = Math.Max(-RecoveryRate, Math.Min(RecoveryRate, -RecoveryGain * ahead));
            // The rate the fly-by-wire gives for a full stick (IL FlyByWire.Filter, flight assist on).
            float full = gLimit * 9.81f / Math.Max(Math.Max(speed, 0.75f * corner), 1f) * Math.Max(0.3f, Math.Min(1f, qRatio));
            return full <= 0f ? 0f : Math.Max(-1f, Math.Min(1f, want / full));
        }

        /// <summary>
        /// Yaw damping against sideslip (beta) at high AoA (&gt; 22°) to prevent flat-spin departures when assist is off.
        /// <paramref name="betaDeg"/> = <c>atan2(localVel.x, localVel.z) * Rad2Deg</c> (+ = velocity from right, yaw right to align).
        /// </summary>
        public static float DepartureYaw(float currentYaw, float alphaDeg, float betaDeg)
        {
            if (Math.Abs(alphaDeg) < 22f || Math.Abs(betaDeg) < 2f)
            {
                return currentYaw;
            }
            float corr = betaDeg * 0.05f;
            float res = currentYaw + corr;
            return res < -1f ? -1f : (res > 1f ? 1f : res);
        }
    }
}
