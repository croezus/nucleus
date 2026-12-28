using System;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Speed- and maneuverability-scaled low-altitude (NOE) flight policy (0.22.6).
    /// Targets &lt; 90 m AGL for agile fighters/attackers at cruise/combat speeds while scaling up safely
    /// for heavy/fast/low-G airframes, with explicit exceptions for AWACS/SOJ, glide bombs, and pop-up attacks.
    /// Pure C#, zero Unity dependencies.
    /// </summary>
    public static class LowAltPolicy
    {
        public const float DefaultBaseMeters = 50f;
        public const float DefaultMaxMeters = 220f;
        public const float AbsoluteFloorMeters = 35f;

        public const float NapTopMeters = 44f;
        public const float DefaultNapMinSkill = 3f;
        private const float NapClearance = 10f;
        private const float NapMinSpeed = 120f;
        /// <summary>From this limit on an airframe is a UCAV with a history of pitch oscillation near the ground.</summary>
        private const float NapMaxGLimit = 11f;
        private const float NapMaxRadius = 12f;
        private const float NapGrade = 0.12f;
        private const float NapSeconds = 8f;
        private const float NapSampleMeters = 100f;
        /// <summary>An aircraft already in the nap band leaves it only past these limits × this.</summary>
        private const float NapStay = 1.25f;

        /// <summary>
        /// Height above the ground the aircraft needs to follow terrain at this speed: a clearance plus a share of its pull-out radius
        /// v² / (0.55 · G · g). A slow attacker (A-19 at 170 m/s, 7.5 G: 35 m) needs less than a fast fighter (FS-12 at 280 m/s, 9 G: 67 m).
        /// </summary>
        public static float RoomNeeded(float speed, float gLimit)
        {
            float safeG = Math.Max(2.5f, (gLimit > 1f ? gLimit : 7f) * 0.55f);
            return NapClearance + speed * speed / (safeG * 9.81f) * 0.035f;
        }

        /// <summary>Whether the aircraft and its pilot can fly the nap band (under 45 m) here; <paramref name="grade"/> = <see cref="GradeAhead"/>.</summary>
        public static bool CanFlyNap(float speed, float gLimit, float maxRadius, float skill, float minSkill, float grade, bool flying)
        {
            float stay = flying ? NapStay : 1f;
            return skill >= minSkill
                && gLimit < NapMaxGLimit
                && maxRadius < NapMaxRadius
                && speed * stay >= NapMinSpeed
                && RoomNeeded(speed, gLimit) <= NapTopMeters * (flying ? 1.1f : 1f)
                && grade <= NapGrade * stay;
        }

        /// <summary>Beyond this share of the weapon's range a hidden target is no reason to climb: the ground that hides it also hides the aircraft.</summary>
        private const float PopUpRangeFactor = 1.1f;
        private const float PopUpMinMeters = 4000f;

        /// <summary>Whether a target behind terrain is close enough to climb for a shot at it.</summary>
        public static bool PopUpForHidden(float targetDist, float weaponRange)
        {
            return targetDist <= Math.Max(PopUpMinMeters, weaponRange * PopUpRangeFactor);
        }

        /// <summary>
        /// Whether an air target is still too far for its height to matter: vanilla climbs to the height of its target from any distance,
        /// so a bot after an AWACS 60 km away would leave the low band at once.
        /// </summary>
        public static bool KeepLowForAirTarget(float targetDist, float weaponRange)
        {
            return !PopUpForHidden(targetDist, weaponRange);
        }

        /// <summary>Lowest height on the way home while the game's autopilot flies it: no ground avoidance runs in the landing state then.</summary>
        public const float HomeMinMeters = 90f;
        private const float HomeLowFrom = 12000f;
        private const float HomeGuardedLowFrom = 8000f;
        /// <summary>Closer than this to the pattern the game's autopilot flies again.</summary>
        public const float HomeHandoverMeters = 4000f;
        private const float HomePatternAt = 6000f;

        /// <summary>
        /// Radar altitude on the way home: low while the landing pattern is far, vanilla's own height near it; never above vanilla's.
        /// <paramref name="guarded"/> (TF7): the mod's control and ground override fly it, so it has no floor and climbs later.
        /// </summary>
        public static float HomeHold(float vanillaHold, float lowHold, float distToPattern, bool guarded)
        {
            float low = Math.Min(vanillaHold, guarded ? lowHold : Math.Max(HomeMinMeters, lowHold));
            float near = guarded ? HomeHandoverMeters : HomePatternAt;
            float far = guarded ? HomeGuardedLowFrom : HomeLowFrom;
            float k = Math.Max(0f, Math.Min(1f, (distToPattern - near) / (far - near)));
            return vanillaHold + (low - vanillaHold) * k;
        }

        /// <summary>Radar altitude to hold in the nap band.</summary>
        public static float NapRadarAlt(float speed, float gLimit)
        {
            return Math.Min(NapTopMeters, Math.Max(AbsoluteFloorMeters, RoomNeeded(speed, gLimit)));
        }

        /// <summary>Up to this slope of the ground ahead the lowest height is held, from <see cref="SteepGrade"/> on the full one.</summary>
        private const float GentleGrade = 0.15f;
        private const float SteepGrade = 0.45f;
        /// <summary>How fast <see cref="Smooth"/> lets the height come down, m/s.</summary>
        public const float SinkPerSecond = 5f;

        /// <summary>
        /// Radar altitude to hold over the ground ahead (TF6): from <see cref="RoomNeeded"/> on gentle ground up to
        /// <paramref name="steepAlt"/> (<see cref="TargetRadarAlt"/>) on steep ground. Unlike <see cref="CanFlyNap"/>, which the risk map
        /// uses, it does not promise the nap band: a fast aircraft gets 60 m where a slow one gets 35. Big, slow and unskilled ones keep
        /// <paramref name="steepAlt"/>. Simulated on the game's maps: median height 17-25 % lower, no more ground impacts.
        /// </summary>
        public static float AdaptiveRadarAlt(float steepAlt, float speed, float gLimit, float maxRadius, float skill, float minSkill, float grade)
        {
            if (steepAlt <= 0f || maxRadius >= NapMaxRadius || skill < minSkill || speed < NapMinSpeed)
            {
                return steepAlt;
            }
            float floor = gLimit >= NapMaxGLimit ? NapTopMeters + 1f : AbsoluteFloorMeters;
            float low = Math.Min(steepAlt, Math.Max(floor, RoomNeeded(speed, gLimit)));
            float k = Math.Max(0f, Math.Min(1f, (grade - GentleGrade) / (SteepGrade - GentleGrade)));
            return k >= 1f ? steepAlt : low + (steepAlt - low) * k;
        }

        public const float DefaultAgileMeters = 45f;

        /// <summary>
        /// LT4: the most an agile plane is ordered on a low leg, whatever the slope; <see cref="AdaptiveRadarAlt"/> goes lower on gentle ground.
        /// Big, slow and unskilled ones, and all without a terrain map (infinite <paramref name="grade"/>), keep <paramref name="steepAlt"/>.
        /// </summary>
        public static float AgileTop(float steepAlt, float top, float speed, float gLimit, float maxRadius, float skill, float minSkill, float grade)
        {
            bool agile = gLimit >= LowTurn.LeastGLimit && maxRadius < NapMaxRadius && skill >= minSkill && speed >= NapMinSpeed;
            return agile && !float.IsPositiveInfinity(grade) ? Math.Min(steepAlt, Math.Max(AbsoluteFloorMeters, top)) : steepAlt;
        }

        /// <summary>The height to hold next: up at once, down slowly, so that single slopes do not make the aircraft bob.</summary>
        public static float Smooth(float last, float wanted, float dt)
        {
            return float.IsNaN(last) || wanted >= last ? wanted : Math.Max(wanted, last - SinkPerSecond * dt);
        }

        /// <summary>Steepest rise or drop of the ground over the next seconds of flight along (vx, vz).</summary>
        public static float GradeAhead(TerrainGrid terrain, double x, double z, float vx, float vz)
        {
            float speed = (float)Math.Sqrt(vx * vx + vz * vz);
            if (terrain == null || speed < 1f)
            {
                return float.PositiveInfinity;
            }
            int n = (int)Math.Ceiling(speed * NapSeconds / NapSampleMeters);
            double sx = vx / speed * NapSampleMeters;
            double sz = vz / speed * NapSampleMeters;
            float last = terrain.SampleHeight(x, z);
            float worst = 0f;
            for (int i = 1; i <= n; i++)
            {
                float h = terrain.SampleHeight(x + sx * i, z + sz * i);
                worst = Math.Max(worst, Math.Abs(h - last) / NapSampleMeters);
                last = h;
            }
            return worst;
        }

        /// <summary>
        /// Computes the desired radar altitude (m AGL) for low-altitude flight, or <c>0</c> when low-altitude
        /// clamping must be bypassed (AWACS/SOJ, glide bombs, pop-up attack, or feature disabled).
        /// </summary>
        public static float TargetRadarAlt(
            float speed,
            float gLimit,
            float minAlt,
            float maxRadius,
            bool isHelo,
            bool isAwacsOrSoj,
            bool hasGlideBomb,
            bool popUp,
            bool enabled = true,
            float baseMeters = DefaultBaseMeters,
            float maxMeters = DefaultMaxMeters)
        {
            if (!enabled || isAwacsOrSoj || hasGlideBomb || popUp)
            {
                return 0f;
            }
            if (isHelo)
            {
                float heloFloor = Math.Max(25f, Math.Max(minAlt, maxRadius * 2f));
                return Math.Min(Math.Max(heloFloor, 40f), 65f);
            }
            float spd = speed > 10f ? speed : 140f;
            float safeG = Math.Max(2.5f, (gLimit > 1f ? gLimit : 7f) * 0.55f);
            // Pull-out radius R = v^2 / (safeG * 9.81); scale a fraction of R onto the base AGL.
            // Examples (base=50):
            //   150 m/s @ 8G (safeG 4.4): 50 + 18 = 68 m
            //   210 m/s @ 9G (safeG 4.95): 50 + 32 = 82 m
            //   290 m/s @ 9G (safeG 4.95): 50 + 61 = 111 m
            //   280 m/s @ 4.5G bomber (safeG 2.5): 50 + 112 = 162 m
            float pullMargin = (spd * spd) / (safeG * 9.81f) * 0.035f;
            // M4 / Cold Front 20261219: near-stall or still-accelerating aircraft (< 120 m/s, e.g. post-takeoff UCAVs
            // and turboprops) have minimal energy margin to pull out over ridges; high-G mechanical UCAVs (>= 11 G)
            // also keep a modest extra terrain buffer to avoid repeated GroundAvoid triggers over ridges.
            float lowSpeedMargin = speed > 10f && speed < 120f ? (120f - speed) * 1.4f : 0f;
            float highGUCavMargin = gLimit >= 11f ? 35f : 0f;
            float raw = Math.Max(AbsoluteFloorMeters, baseMeters) + pullMargin + lowSpeedMargin + highGUCavMargin;
            float sizeFloor = maxRadius >= 12f ? maxRadius * 4f + 40f : maxRadius * 2.2f;
            float floor = Math.Max(AbsoluteFloorMeters, Math.Max(minAlt, sizeFloor));
            float ceiling = Math.Max(floor, maxMeters > 0f ? maxMeters : DefaultMaxMeters);
            if (raw < floor) return floor;
            if (raw > ceiling) return ceiling;
            return raw;
        }
    }
}
