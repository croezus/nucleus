using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// High-level mission role inferred from a friendly human player's live airframe, loadout, cargo, and flight vector.
    /// Used read-only by the server-side AI Director to complement players by filling neglected support/defence roles.
    /// </summary>
    public enum PlayerMissionRole : byte
    {
        Unknown = 0,
        Awacs,
        Ew,
        Logistics,
        DefenceAir,
        OffenceAir,
        Sead,
        Strike,
    }

    /// <summary>Read-only snapshot of one live friendly human player aircraft.</summary>
    public struct PlayerObservation
    {
        public uint UnitId;
        public AircraftSubClass SubClass;
        public XZ Pos;
        public float VelX;
        public float VelZ;
        public float SpeedMps;
        public bool HasAg;
        public bool HasArm;
        public bool HasAa;
        public bool HasJammer;
        public bool HasRadome;
        public bool HasCargo;
        public PlayerMissionRole Role;
    }

    /// <summary>Per-faction aggregate counts of inferred human player roles.</summary>
    public struct PlayerPresenceSummary
    {
        public int TotalPlayers;
        public int AwacsCount;
        public int EwCount;
        public int LogisticsCount;
        public int DefenceAirCount;
        public int OffenceAirCount;
        public int SeadCount;
        public int StrikeCount;

        public int OffenceTotal => StrikeCount + SeadCount + OffenceAirCount;
        public int SupportTotal => AwacsCount + EwCount + LogisticsCount;

        public static PlayerPresenceSummary Summarize(IReadOnlyList<PlayerObservation> observations)
        {
            var s = default(PlayerPresenceSummary);
            if (observations == null)
            {
                return s;
            }
            for (int i = 0; i < observations.Count; i++)
            {
                s.TotalPlayers++;
                switch (observations[i].Role)
                {
                    case PlayerMissionRole.Awacs: s.AwacsCount++; break;
                    case PlayerMissionRole.Ew: s.EwCount++; break;
                    case PlayerMissionRole.Logistics: s.LogisticsCount++; break;
                    case PlayerMissionRole.DefenceAir: s.DefenceAirCount++; break;
                    case PlayerMissionRole.OffenceAir: s.OffenceAirCount++; break;
                    case PlayerMissionRole.Sead: s.SeadCount++; break;
                    case PlayerMissionRole.Strike: s.StrikeCount++; break;
                }
            }
            return s;
        }
    }

    /// <summary>Live tuning parameters for complementary AI Director behavior around human players.</summary>
    public struct PlayerComplementTuning
    {
        public bool Enabled;
        public float Strength;
        public bool SuppressDuplicateAwacs;
        public bool SuppressDuplicateEw;
        public bool PlayerStrikeEwSupport;
        public bool DeconflictStrikeTargets;
        public bool DeconflictLogisticsNeeds;
        public float MaxPoolShiftToDefence;

        public static PlayerComplementTuning Default => new PlayerComplementTuning
        {
            Enabled = true,
            Strength = 1.0f,
            SuppressDuplicateAwacs = true,
            SuppressDuplicateEw = true,
            PlayerStrikeEwSupport = true,
            DeconflictStrikeTargets = true,
            DeconflictLogisticsNeeds = true,
            MaxPoolShiftToDefence = 0.15f,
        };
    }

    /// <summary>
    /// Pure deterministic policy that classifies friendly player missions and computes complementary
    /// priority multipliers, role-pool shifts, and target/logistics de-confliction geometry.
    /// Returns neutral values when no human players are active on the faction.
    /// </summary>
    public static class PlayerComplementPolicy
    {
        public const float FighterDefenceRadiusMeters = 45000f;
        public const float StrikeDeconflictRadiusMeters = 35000f;
        public const float LogisticsDeconflictRadiusMeters = 25000f;
        public const float PlayerStrikeEwSupportRadiusMeters = 55000f;
        public const float MinHeadingSpeedMps = 25f;
        public const float MinHeadingCosAngle = 0.70f;
        public const float StrikeDeconflictMultiplier = 0.55f;
        public const float LogisticsDeconflictMultiplier = 0.40f;

        /// <summary>
        /// Infers a player's current mission role from their operational sub-class, position, and horizontal velocity
        /// relative to friendly defended assets and the enemy frontline.
        /// </summary>
        public static PlayerMissionRole ClassifyRole(
            AircraftSubClass subClass,
            XZ pos,
            float vx,
            float vz,
            float speedMps,
            bool hasFriendlyDefend,
            XZ nearestFriendlyDefend,
            bool hasEnemyFront,
            XZ nearestEnemyFront)
        {
            switch (subClass)
            {
                case AircraftSubClass.Awacs:
                case AircraftSubClass.AwacsLaser:
                    return PlayerMissionRole.Awacs;
                case AircraftSubClass.EwSoj:
                    return PlayerMissionRole.Ew;
                case AircraftSubClass.HeloLogi:
                case AircraftSubClass.TransportLogi:
                case AircraftSubClass.TransportLogiLaser:
                    return PlayerMissionRole.Logistics;
                case AircraftSubClass.Sead:
                    return PlayerMissionRole.Sead;
                case AircraftSubClass.Bomber:
                case AircraftSubClass.Attacker:
                case AircraftSubClass.HeloGunship:
                case AircraftSubClass.HeloCombat:
                case AircraftSubClass.Multirole:
                    return PlayerMissionRole.Strike;
                case AircraftSubClass.Fighter:
                    return ClassifyFighter(pos, vx, vz, speedMps, hasFriendlyDefend, nearestFriendlyDefend, hasEnemyFront, nearestEnemyFront);
                default:
                    return PlayerMissionRole.Unknown;
            }
        }

        private static PlayerMissionRole ClassifyFighter(
            XZ pos,
            float vx,
            float vz,
            float speedMps,
            bool hasFriendlyDefend,
            XZ nearestFriendlyDefend,
            bool hasEnemyFront,
            XZ nearestEnemyFront)
        {
            if (!hasFriendlyDefend)
            {
                return PlayerMissionRole.OffenceAir;
            }
            double defDist = XZ.Distance(pos, nearestFriendlyDefend);
            double enemyDist = hasEnemyFront ? XZ.Distance(pos, nearestEnemyFront) : double.PositiveInfinity;
            if (defDist <= FighterDefenceRadiusMeters && (!hasEnemyFront || defDist <= enemyDist * 1.15))
            {
                if (hasEnemyFront && defDist > 20000.0
                    && IsHeadingToward(pos, vx, vz, nearestEnemyFront, 120000f, 0.80f))
                {
                    return PlayerMissionRole.OffenceAir;
                }
                return PlayerMissionRole.DefenceAir;
            }
            if (speedMps >= MinHeadingSpeedMps && IsHeadingToward(pos, vx, vz, nearestFriendlyDefend, 75000f, 0.75f))
            {
                return PlayerMissionRole.DefenceAir;
            }
            return PlayerMissionRole.OffenceAir;
        }

        /// <summary>
        /// True when an aircraft at <paramref name="fromPos"/> moving at (<paramref name="vx"/>, <paramref name="vz"/>)
        /// is airborne/moving above <see cref="MinHeadingSpeedMps"/>, within <paramref name="maxDistMeters"/> of
        /// <paramref name="targetPos"/>, and pointed within the cone defined by <paramref name="minCosAngle"/>.
        /// </summary>
        public static bool IsHeadingToward(
            XZ fromPos,
            float vx,
            float vz,
            XZ targetPos,
            float maxDistMeters,
            float minCosAngle = MinHeadingCosAngle)
        {
            float speedSq = vx * vx + vz * vz;
            if (speedSq < MinHeadingSpeedMps * MinHeadingSpeedMps)
            {
                return false;
            }
            double dx = targetPos.X - fromPos.X;
            double dz = targetPos.Z - fromPos.Z;
            double distSq = dx * dx + dz * dz;
            if (distSq < 1.0 || distSq > (double)maxDistMeters * maxDistMeters)
            {
                return false;
            }
            double invDist = 1.0 / Math.Sqrt(distSq);
            double invSpeed = 1.0 / Math.Sqrt(speedSq);
            double cos = (dx * vx + dz * vz) * invDist * invSpeed;
            return cos >= minCosAngle;
        }

        /// <summary>
        /// Priority multiplier applied to Director requests so AI prioritizes support/defence roles neglected by players
        /// and avoids crowding out support with redundant offensive sorties. Returns 1.0 when disabled or no players exist.
        /// </summary>
        public static float PriorityMultiplier(
            MissionType role,
            in PlayerPresenceSummary p,
            in PlayerComplementTuning t,
            bool isStanding = false)
        {
            if (!t.Enabled || p.TotalPlayers <= 0 || t.Strength <= 0f)
            {
                return 1.0f;
            }

            switch (role)
            {
                case MissionType.Awacs:
                    if (p.AwacsCount > 0)
                    {
                        return t.SuppressDuplicateAwacs ? 0f : ScaleMultiplier(0.50f, t.Strength);
                    }
                    return ScaleMultiplier(1.35f, t.Strength);

                case MissionType.Soj:
                    if (p.EwCount > 0)
                    {
                        return ScaleMultiplier(0.50f, t.Strength);
                    }
                    return ScaleMultiplier(p.OffenceTotal > 0 ? 1.45f : 1.20f, t.Strength);

                case MissionType.Cap:
                case MissionType.Intercept:
                    if (p.DefenceAirCount == 0 && p.OffenceTotal > 0)
                    {
                        return ScaleMultiplier(isStanding ? 1.15f : 1.25f, t.Strength);
                    }
                    if (p.DefenceAirCount > 0)
                    {
                        float raw = Math.Max(0.65f, 1.0f - 0.12f * p.DefenceAirCount);
                        return ScaleMultiplier(raw, t.Strength);
                    }
                    return 1.0f;

                case MissionType.Strike:
                case MissionType.Sead:
                    bool gapInSupportOrDefence = p.AwacsCount == 0 || p.EwCount == 0 || p.DefenceAirCount == 0;
                    if (p.OffenceTotal > 0 && gapInSupportOrDefence)
                    {
                        return ScaleMultiplier(isStanding ? 0.65f : 0.80f, t.Strength);
                    }
                    return 1.0f;

                default:
                    return 1.0f;
            }
        }

        /// <summary>
        /// Fraction of AI pool budget shifted from Offence toward Defence/Flex when human players are focused on offence.
        /// </summary>
        public static float PoolDefenceShift(in PlayerPresenceSummary p, in PlayerComplementTuning t)
        {
            if (!t.Enabled || p.TotalPlayers <= 0 || t.Strength <= 0f || t.MaxPoolShiftToDefence <= 0f)
            {
                return 0f;
            }
            int netOffence = p.OffenceTotal - p.DefenceAirCount;
            if (netOffence <= 0)
            {
                return 0f;
            }
            float frac = Math.Min(1f, netOffence / 2f);
            float shift = t.MaxPoolShiftToDefence * frac * Math.Min(1.5f, t.Strength);
            return Math.Max(0f, Math.Min(0.25f, shift));
        }

        /// <summary>
        /// Lowers the minimum AI limit required for AWACS by 1 (down to 2) when human players are active without a player AWACS.
        /// </summary>
        public static int EffectiveAwacsMinLimit(int configMinLimit, in PlayerPresenceSummary p, in PlayerComplementTuning t)
        {
            if (t.Enabled && t.Strength > 0f && p.TotalPlayers > 0 && p.AwacsCount == 0)
            {
                return Math.Max(2, configMinLimit - 1);
            }
            return configMinLimit;
        }

        /// <summary>True when AI should skip spawning a new AWACS because a live human player is already flying AWACS.</summary>
        public static bool ShouldSuppressNewAwacs(in PlayerPresenceSummary p, in PlayerComplementTuning t)
        {
            return t.Enabled && t.SuppressDuplicateAwacs && p.AwacsCount > 0;
        }

        /// <summary>True when AI should allow a dedicated EW/SOJ even on small limits to support attacking players.</summary>
        public static bool ShouldAllowEwOnSmallLimit(in PlayerPresenceSummary p, in PlayerComplementTuning t)
        {
            return t.Enabled && t.Strength > 0f && p.OffenceTotal > 0 && p.EwCount == 0;
        }

        /// <summary>True when AI should skip spawning a duplicate EW/SOJ on small limits because a player is already flying EW.</summary>
        public static bool ShouldSuppressDuplicateEw(float limit, in PlayerPresenceSummary p, in PlayerComplementTuning t)
        {
            return t.Enabled && t.SuppressDuplicateEw && p.EwCount > 0 && limit <= 6f;
        }

        /// <summary>True when human players are present and none are flying logistics, warranting priority for AI logistics.</summary>
        public static bool ShouldPrioritizeLogistics(in PlayerPresenceSummary p, in PlayerComplementTuning t)
        {
            return t.Enabled && t.Strength > 0f && p.TotalPlayers > 0 && p.LogisticsCount == 0;
        }

        private static float ScaleMultiplier(float rawMult, float strength)
        {
            if (rawMult <= 0f)
            {
                return 0f;
            }
            float s = Math.Max(0f, Math.Min(2f, strength));
            float scaled = 1f + (rawMult - 1f) * s;
            return Math.Max(0.25f, Math.Min(2.0f, scaled));
        }
    }
}
