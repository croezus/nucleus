using System;
using Nucleus.Pure.Brain;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// Pure, allocation-free math and burst-accumulation helpers for human player telemetry.
    /// Zero Unity / game-assembly references so every calculation is unit-tested in <c>Nucleus.Tests</c>.
    /// </summary>
    public static class PlayerTelemetry
    {
        public const float WvrWindowMeters = 12000f;
        public const float BvrWindowMeters = 80000f;
        public const float BvrSampleIntervalSeconds = 2.0f;
        public const float GunBurstPauseSeconds = 0.25f;
        public const float CmBurstPauseSeconds = 0.40f;

        public const string PhaseDefend = "defend";
        public const string PhaseWvr = "wvr";
        public const string PhaseBvr = "bvr";
        public const string PhaseCruise = "cruise";

        private const string FlagsFa = "FA";
        private const string FlagsFaOff = "FA_OFF";
        private const string FlagsFaBrk = "FA+BRK";
        private const string FlagsFaOffBrk = "FA_OFF+BRK";

        private const float RadToDeg = 57.2957795f;

        /// <summary>Angle of attack (deg) from body-frame velocity components (y = up, z = forward). Positive = nose above velocity.</summary>
        public static float AlphaDeg(float localVelY, float localVelZ)
        {
            if (localVelZ * localVelZ + localVelY * localVelY < 1f)
            {
                return 0f;
            }
            return (float)(Math.Atan2(-localVelY, localVelZ) * RadToDeg);
        }

        /// <summary>Velocity-vector turn rate (deg/s) between two consecutive velocity vectors over <paramref name="dt"/> seconds.</summary>
        public static float TurnRateDegPerSec(Vec3 prevVel, Vec3 curVel, float dt)
        {
            if (dt <= 1e-4f)
            {
                return 0f;
            }
            float p2 = prevVel.SqrLength;
            float c2 = curVel.SqrLength;
            if (p2 < 1f || c2 < 1f)
            {
                return 0f;
            }
            float cos = Vec3.Dot(prevVel, curVel) / (float)Math.Sqrt(p2 * c2);
            if (cos > 1f) cos = 1f;
            else if (cos < -1f) cos = -1f;
            return (float)(Math.Acos(cos) * RadToDeg) / dt;
        }

        /// <summary>Classifies the player's current tactical phase from nearest enemy aircraft distance and missile warning state.</summary>
        public static string ClassifyPhase(float nearestEnemyRange, bool hasMissileWarning)
        {
            if (hasMissileWarning)
            {
                return PhaseDefend;
            }
            if (!float.IsNaN(nearestEnemyRange) && nearestEnemyRange <= WvrWindowMeters)
            {
                return PhaseWvr;
            }
            if (!float.IsNaN(nearestEnemyRange) && nearestEnemyRange <= BvrWindowMeters)
            {
                return PhaseBvr;
            }
            return PhaseCruise;
        }

        /// <summary>Sampling interval (seconds) for <c>player_fight</c>, or NaN when outside any combat window.</summary>
        public static float SampleInterval(string phase, float wvrHz)
        {
            if (phase == PhaseDefend || phase == PhaseWvr)
            {
                float hz = wvrHz < 0.5f ? 0.5f : (wvrHz > 10f ? 10f : wvrHz);
                return 1f / hz;
            }
            if (phase == PhaseBvr)
            {
                return BvrSampleIntervalSeconds;
            }
            return float.NaN;
        }

        /// <summary>Compact cached flags string for Flight Assist + Airbrake state (zero allocation).</summary>
        public static string FlagsLabel(bool flightAssistOn, float brake)
        {
            bool brk = brake > 0.1f;
            if (flightAssistOn)
            {
                return brk ? FlagsFaBrk : FlagsFa;
            }
            return brk ? FlagsFaOffBrk : FlagsFaOff;
        }

        /// <summary>
        /// Beam error (deg) between the player's velocity vector and the perpendicular to the missile line-of-sight:
        /// 0° = perfect 90° beam, 90° = nose-hot or pure tail chase.
        /// </summary>
        public static float BeamErrorDeg(Vec3 ownVel, Vec3 toMissile)
        {
            float v2 = ownVel.SqrLength;
            float m2 = toMissile.SqrLength;
            if (v2 < 1f || m2 < 1f)
            {
                return float.NaN;
            }
            float cos = Vec3.Dot(ownVel, toMissile) / (float)Math.Sqrt(v2 * m2);
            if (cos > 1f) cos = 1f;
            else if (cos < -1f) cos = -1f;
            float angle = (float)(Math.Acos(cos) * RadToDeg);
            return Math.Abs(90f - angle);
        }
    }

    /// <summary>Completed gun burst summary emitted as <c>player_guns</c>.</summary>
    public struct GunBurstSummary
    {
        public string Weapon;
        public uint TargetId;
        public int Rounds;
        public float Duration;
        public float StartRange;
        public float MinRange;
        public float StartAta;
        public float MinAta;
        public float Closure;
        public float OwnSpeed;
        public float TargetSpeed;
        public float G;
        public float Aoa;
    }

    /// <summary>Accumulates consecutive gun firing frames into a single burst summary on trigger release.</summary>
    public struct GunBurstTracker
    {
        public bool Active;
        public string Weapon;
        public uint TargetId;
        public int Rounds;
        public float StartTime;
        public float LastFireTime;
        public float StartRange;
        public float MinRange;
        public float StartAta;
        public float MinAta;
        public float Closure;
        public float OwnSpeed;
        public float TargetSpeed;
        public float MaxG;
        public float MaxAoa;

        /// <summary>
        /// Records rounds fired on this frame. If a previous burst was active on a different weapon or target,
        /// flushes it into <paramref name="flushed"/> and returns true.
        /// </summary>
        public bool RecordShot(float now, string weapon, uint targetId, int roundsDelta,
            float range, float ata, float closure, float ownSpeed, float targetSpeed, float g, float aoa,
            out GunBurstSummary flushed)
        {
            flushed = default;
            if (roundsDelta <= 0)
            {
                return false;
            }
            bool emitted = false;
            if (Active && (TargetId != targetId || Weapon != weapon))
            {
                emitted = Flush(out flushed);
            }
            if (!Active)
            {
                Active = true;
                Weapon = weapon;
                TargetId = targetId;
                Rounds = roundsDelta;
                StartTime = now;
                LastFireTime = now;
                StartRange = range;
                MinRange = range;
                StartAta = ata;
                MinAta = ata;
                Closure = closure;
                OwnSpeed = ownSpeed;
                TargetSpeed = targetSpeed;
                MaxG = Math.Abs(g);
                MaxAoa = Math.Abs(aoa);
                return emitted;
            }
            Rounds += roundsDelta;
            LastFireTime = now;
            if (!float.IsNaN(range) && (float.IsNaN(MinRange) || range < MinRange)) MinRange = range;
            if (!float.IsNaN(ata) && (float.IsNaN(MinAta) || ata < MinAta)) MinAta = ata;
            Closure = closure;
            OwnSpeed = ownSpeed;
            TargetSpeed = targetSpeed;
            float ag = Math.Abs(g);
            if (ag > MaxG) MaxG = ag;
            float aa = Math.Abs(aoa);
            if (aa > MaxAoa) MaxAoa = aa;
            return emitted;
        }

        /// <summary>Flushes the active burst if firing has paused for at least <see cref="PlayerTelemetry.GunBurstPauseSeconds"/>.</summary>
        public bool TryFlushIdle(float now, out GunBurstSummary flushed)
        {
            if (Active && now - LastFireTime >= PlayerTelemetry.GunBurstPauseSeconds)
            {
                return Flush(out flushed);
            }
            flushed = default;
            return false;
        }

        public bool Flush(out GunBurstSummary flushed)
        {
            if (!Active || Rounds <= 0)
            {
                Active = false;
                flushed = default;
                return false;
            }
            flushed = new GunBurstSummary
            {
                Weapon = Weapon,
                TargetId = TargetId,
                Rounds = Rounds,
                Duration = Math.Max(0.02f, LastFireTime - StartTime),
                StartRange = StartRange,
                MinRange = MinRange,
                StartAta = StartAta,
                MinAta = MinAta,
                Closure = Closure,
                OwnSpeed = OwnSpeed,
                TargetSpeed = TargetSpeed,
                G = MaxG,
                Aoa = MaxAoa,
            };
            Active = false;
            Rounds = 0;
            return true;
        }
    }

    /// <summary>Completed countermeasure burst summary emitted as <c>player_cm</c>.</summary>
    public struct CmBurstSummary
    {
        public string Station;
        public string Seeker;
        public uint MissileId;
        public int Used;
        public float Duration;
        public float MissileDist;
        public float MissileTti;
        public float BeamErr;
        public float MinThrottle;
        public float MaxG;
        public float Speed;
        public float Alt;
    }

    /// <summary>Accumulates flare dumps or ECM jamming pulses into a single summary when the player releases countermeasures.</summary>
    public struct CmBurstTracker
    {
        public bool Active;
        public string Station;
        public string Seeker;
        public uint MissileId;
        public int Used;
        public float StartTime;
        public float LastActiveTime;
        public float MissileDist;
        public float MissileTti;
        public float BeamErr;
        public float MinThrottle;
        public float MaxG;
        public float Speed;
        public float Alt;

        public bool Record(float now, string station, string seeker, uint missileId, int ammoDelta,
            float mslDist, float mslTti, float beamErr, float throttle, float g, float speed, float alt,
            out CmBurstSummary flushed)
        {
            flushed = default;
            bool emitted = false;
            if (Active && Station != station)
            {
                emitted = Flush(out flushed);
            }
            if (!Active)
            {
                Active = true;
                Station = station;
                Seeker = seeker;
                MissileId = missileId;
                Used = ammoDelta > 0 ? ammoDelta : 0;
                StartTime = now;
                LastActiveTime = now;
                MissileDist = mslDist;
                MissileTti = mslTti;
                BeamErr = beamErr;
                MinThrottle = throttle;
                MaxG = Math.Abs(g);
                Speed = speed;
                Alt = alt;
                return emitted;
            }
            if (ammoDelta > 0)
            {
                Used += ammoDelta;
            }
            LastActiveTime = now;
            if (MissileId == 0 && missileId != 0)
            {
                MissileId = missileId;
                Seeker = seeker;
                MissileDist = mslDist;
                MissileTti = mslTti;
                BeamErr = beamErr;
            }
            if (throttle < MinThrottle) MinThrottle = throttle;
            float ag = Math.Abs(g);
            if (ag > MaxG) MaxG = ag;
            Speed = speed;
            Alt = alt;
            return emitted;
        }

        public bool TryFlushIdle(float now, out CmBurstSummary flushed)
        {
            if (Active && now - LastActiveTime >= PlayerTelemetry.CmBurstPauseSeconds)
            {
                return Flush(out flushed);
            }
            flushed = default;
            return false;
        }

        public bool Flush(out CmBurstSummary flushed)
        {
            if (!Active)
            {
                flushed = default;
                return false;
            }
            flushed = new CmBurstSummary
            {
                Station = Station,
                Seeker = Seeker,
                MissileId = MissileId,
                Used = Used,
                Duration = Math.Max(0.02f, LastActiveTime - StartTime),
                MissileDist = MissileDist,
                MissileTti = MissileTti,
                BeamErr = BeamErr,
                MinThrottle = MinThrottle,
                MaxG = MaxG,
                Speed = Speed,
                Alt = Alt,
            };
            Active = false;
            Used = 0;
            return true;
        }
    }

    /// <summary>Tracks turn angle, speed delta, and peak AoA while a player flies with Flight Assist OFF.</summary>
    public struct PlayerAssistStats
    {
        public bool Off;
        public float SwitchAt;
        public float OffSpeed;
        public float TurnDeg;
        public float MaxAoa;
        public Vec3 PrevVel;
        public bool HasPrevVel;

        public void Reset(bool isOff, float now, float speed)
        {
            Off = isOff;
            SwitchAt = now;
            OffSpeed = speed;
            TurnDeg = 0f;
            MaxAoa = 0f;
            PrevVel = default;
            HasPrevVel = false;
        }

        public void Step(Vec3 vel, float aoaDeg)
        {
            if (!Off)
            {
                return;
            }
            if (HasPrevVel && vel.SqrLength > 1f && PrevVel.SqrLength > 1f)
            {
                float cos = Vec3.Dot(PrevVel, vel) / (float)Math.Sqrt(PrevVel.SqrLength * vel.SqrLength);
                if (cos > 1f) cos = 1f;
                else if (cos < -1f) cos = -1f;
                TurnDeg += (float)(Math.Acos(cos) * 57.2957795);
            }
            PrevVel = vel;
            HasPrevVel = true;
            float a = Math.Abs(aoaDeg);
            if (a > MaxAoa)
            {
                MaxAoa = a;
            }
        }

        public void OnToggle(bool nowOff, float now, float speed,
            out float held, out float turnRate, out float dSpeed, out float maxAoa)
        {
            held = now - SwitchAt;
            if (held < 0f || float.IsInfinity(held) || float.IsNaN(held))
            {
                held = 0f;
            }
            bool wasOff = Off && !nowOff && held > 0.05f;
            turnRate = wasOff ? TurnDeg / held : 0f;
            dSpeed = wasOff ? speed - OffSpeed : 0f;
            maxAoa = wasOff ? MaxAoa : 0f;
            Reset(nowOff, now, speed);
        }
    }
}
