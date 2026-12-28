using System;
using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// Per-sortie accumulator updated on samples, mode changes, and lifecycle events (zero per-tick allocations).
    /// Finalized into a <see cref="TraceKind.SortieSummary"/> event and included in <c>*_audit.md</c>.
    /// </summary>
    public sealed class SortieScorecard
    {
        public uint UnitId;
        public string UnitType = "";
        public string Faction = "";
        public float Skill;
        public bool IsPlane;
        public bool IsSupportAirframe;
        public string LoadoutRole = "";
        public string WeaponsManifest = "";
        public MissionType SpawnRole;

        public double SpawnTime;
        public double AirborneTime = double.NaN;
        public double EndTime = double.NaN;
        public double LastSampleTime = double.NaN;

        public int AgInit;
        public int AaInit;
        public int AgLast;
        public int AaLast;

        public float AirborneSeconds;
        public float OffMissionSeconds;
        public float RedZoneSeconds;
        public float MinAirborneSpeed = float.PositiveInfinity;
        public float MaxPitch = float.NegativeInfinity;
        public float MaxLocalRisk;
        public int ModeSwitches;
        /// <summary>Trace events of the ground avoidance, on and off: two per override.</summary>
        public int GroundAvoidCount;
        /// <summary>Overrides by <c>GroundAvoidTrigger</c> (altitude, terrain, emergency).</summary>
        public readonly int[] GroundAvoidBy = new int[4];
        public int LowSamples;
        public double LowHoldSum;
        public double LowAglSum;
        /// <summary>Samples of low flight at up to 45 m, and those under 304 m (tops of the nap and the low band).</summary>
        public int LowNapSamples;
        public int LowBandSamples;
        /// <summary>Slope of the ground ahead, at most 1 per sample.</summary>
        public double LowGradeSum;
        /// <summary>The same samples by part of the flight, index = <see cref="LowLegKind"/>.</summary>
        public readonly LowLegStats[] LowLeg = new LowLegStats[(int)LowLegKind.Count];
        /// <summary>Seconds the height of a far air target was refused, and seconds on the way home (TF6).</summary>
        public float AirTargetLowSeconds;
        public float HomeSeconds;
        public int AnomalyCount;
        public uint AnomalyMask;

        public string Outcome = "active";
        public string DeathCause = "";
        public uint KillerId;
        public string LastRoles = "";
        public bool Finalized;

        private readonly List<string> _rolesSeen = new List<string>(4);
        private MissionType _lastTrackedRole;

        public void RecordRole(MissionType role)
        {
            if (role == MissionType.None || role == _lastTrackedRole)
            {
                return;
            }
            _lastTrackedRole = role;
            string name = role.ToString().ToLowerInvariant();
            if (!_rolesSeen.Contains(name))
            {
                _rolesSeen.Add(name);
                LastRoles = string.Join(",", _rolesSeen);
            }
        }

        /// <summary>One terrain waypoint (twice a second): the height ordered and the height flown.</summary>
        public void OnLowFlight(float hold, float agl, float grade, LowLegKind kind)
        {
            LowSamples++;
            LowHoldSum += hold;
            LowAglSum += agl;
            LowNapSamples += agl <= 45f ? 1 : 0;
            LowBandSamples += agl < 304f ? 1 : 0;
            LowGradeSum += Math.Min(1f, grade);
            ref LowLegStats part = ref LowLeg[(int)kind];
            part.Samples++;
            part.HoldSum += hold;
            part.AglSum += agl;
            part.GradeSum += Math.Min(1f, grade);
        }

        public void OnSample(in RecorderSample s, bool inCombatState)
        {
            double dt = double.IsNaN(LastSampleTime) ? 0.0 : Math.Max(0.0, Math.Min(2.0, s.Time - LastSampleTime));
            LastSampleTime = s.Time;

            AgLast = s.AgAmmo;
            AaLast = s.AaAmmo;
            if (s.DirRole != 0)
            {
                RecordRole((MissionType)s.DirRole);
            }

            bool airborne = s.RadarAlt > 20f || s.Speed > 35f;
            if (!airborne)
            {
                return;
            }
            if (double.IsNaN(AirborneTime))
            {
                AirborneTime = s.Time;
            }
            AirborneSeconds += (float)dt;
            if (s.Speed < MinAirborneSpeed)
            {
                MinAirborneSpeed = s.Speed;
            }
            if (s.Pitch > MaxPitch)
            {
                MaxPitch = s.Pitch;
            }
            if (!float.IsNaN(s.LocalRisk))
            {
                if (s.LocalRisk > MaxLocalRisk)
                {
                    MaxLocalRisk = s.LocalRisk;
                }
                if (!float.IsNaN(s.Alr) && s.Alr > 0.01f && s.LocalRisk > s.Alr * 1.25f)
                {
                    RedZoneSeconds += (float)dt;
                }
            }

            if (inCombatState)
            {
                var role = (MissionType)s.DirRole;
                bool isAgRole = role == MissionType.Strike || role == MissionType.Sead;
                bool inA2a = s.BrainMode == (int)BrainMode.Bvr
                    || s.BrainMode == (int)BrainMode.Wvr
                    || s.BrainMode == (int)BrainMode.Merge
                    || s.BrainMode == (int)BrainMode.Guns;
                if (isAgRole && inA2a && s.TargetId != 0 && s.TargetId != s.DirTargetId)
                {
                    OffMissionSeconds += (float)dt;
                }
            }
        }

        public float AgUsedFraction()
        {
            if (AgInit <= 0)
            {
                return 1f;
            }
            int used = Math.Max(0, AgInit - AgLast);
            return (float)used / AgInit;
        }
    }
}
