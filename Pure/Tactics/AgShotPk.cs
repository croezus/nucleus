using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Tactics
{
    /// <summary>Inputs for estimating air-to-ground munition penetration &amp; hit certainty (<see cref="AgShotPk"/>).</summary>
    public struct AgShotPkInput
    {
        public float Range;
        public float MaxRange;
        public float MunitionSpeed;
        /// <summary>Munition radar cross-section in flight (0 = unknown; &lt;= 0.012 = stealth).</summary>
        public float MunitionRcs;
        /// <summary>Mass of one round, kg (0 = unknown).</summary>
        public float MunitionMass;
        public bool HasMotor;
        public bool GlideBomb;
        public bool IsGravityBomb;
        public bool IsSubmunition;
        public bool IsArad;
        public bool OverHorizon;
        /// <summary>A ballistic missile: ordinary air defence does not reach it, <see cref="BallisticDefence"/> decides.</summary>
        public bool Ballistic;
        /// <summary>A long-range SAM covers the target, or an enemy aircraft with a strong laser is near it (<see cref="AgShotPk.IsBallisticDefence"/>).</summary>
        public bool BallisticDefence;
        public bool Nuclear;
        public bool IsGun;
        public int SalvoRounds;

        public bool TargetMobile;
        public bool TargetHardened;
        public bool TargetIsAd;

        /// <summary>Known enemy AD units covering the target OR lying along the munition flight corridor.</summary>
        public int RadarSamCovering;
        public int IrSamCovering;
        public int PointDefCovering;
        public int LaserAdCovering;
        public bool SuppressedBySead;
        /// <summary>Friendly missiles already in flight at this target (saturation helps penetrate CIWS/SAMs).</summary>
        public int ActiveMissilesOnTarget;
    }

    public struct AgShotPkResult
    {
        /// <summary>Estimated overall hit certainty in [0.02, 0.98].</summary>
        public float Pk;
        /// <summary>Estimated probability of surviving enemy AD interception in [0.05, 1.0].</summary>
        public float SurviveAd;
        /// <summary>True when enemy air defence is the primary reason Pk is degraded (&lt; 0.55).</summary>
        public bool AdBlocked;
    }

    /// <summary>
    /// Air-to-ground munition hit certainty (Pk) and corridor AD geometry evaluator.
    /// Models interception risk from radar SAMs, IR SAMs, SPAAG/CIWS, and high-energy lasers along the flight path and around
    /// the target, accounting for munition stealth RCS, supersonic speed, unpowered glide bombs (IR-invisible), submunitions,
    /// and salvo saturation. Pure C#, zero Unity dependencies.
    /// </summary>
    public static class AgShotPk
    {
        /// <summary>
        /// Horizontal distance from point <paramref name="p"/> to the segment <paramref name="a"/> → <paramref name="b"/>,
        /// plus the normalized projection parameter <paramref name="t"/> in [0, 1].
        /// Used to detect air defence sitting in front of (or next to) a building/HVT along the weapon flight corridor.
        /// </summary>
        public static float PointToSegmentDistanceXZ(XZ p, XZ a, XZ b, out float t)
        {
            double abx = b.X - a.X;
            double abz = b.Z - a.Z;
            double lenSq = abx * abx + abz * abz;
            if (lenSq < 1.0)
            {
                t = 0f;
                return (float)XZ.Distance(p, a);
            }
            double proj = ((p.X - a.X) * abx + (p.Z - a.Z) * abz) / lenSq;
            if (proj < 0.0) proj = 0.0;
            else if (proj > 1.0) proj = 1.0;
            t = (float)proj;
            double cx = a.X + abx * proj;
            double cz = a.Z + abz * proj;
            double dx = p.X - cx;
            double dz = p.Z - cz;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        /// True when an enemy AD unit at <paramref name="adPos"/> with intercept radius <paramref name="adInterceptRange"/>
        /// sits near <paramref name="targetPos"/> (within <paramref name="proximityRadius"/>) OR along the corridor from
        /// <paramref name="shooterPos"/> to <paramref name="targetPos"/>.
        /// </summary>
        public static bool CoversCorridorOrTarget(XZ adPos, float adInterceptRange, XZ shooterPos, XZ targetPos,
            float proximityRadius = 5000f)
        {
            if (XZ.Distance(adPos, targetPos) <= Math.Max(proximityRadius, adInterceptRange))
            {
                return true;
            }
            float segDist = PointToSegmentDistanceXZ(adPos, shooterPos, targetPos, out float t);
            return t >= 0.05f && segDist <= Math.Max(1500f, adInterceptRange * 0.85f);
        }

        /// <summary>Radar SAMs from this range on (Stratolance: 50 km) engage ballistic missiles.</summary>
        public const float BallisticDefenceSamRange = 40000f;

        /// <summary>An enemy aircraft with a strong laser (Mercator) this near to the target defends it against ballistic missiles, m.</summary>
        public const float BallisticDefenceLaserRadius = 60000f;

        /// <summary>A radar SAM of this range at this distance from the target can stop a ballistic missile falling on it.</summary>
        public static bool IsBallisticDefence(float samRange, double distanceToTarget)
            => samRange >= BallisticDefenceSamRange && distanceToTarget <= samRange;

        /// <summary>Survival of one of <paramref name="salvo"/> ballistic missiles. The defended value is an estimate, not measured.</summary>
        private static float BallisticSurvival(bool defended, int salvo)
            => defended ? 1f - 0.65f / (1f + 0.34f * Math.Min(Math.Max(1, salvo) - 1, 12)) : 0.97f;

        /// <summary>Glide bombs below this mass, kg (PAB-80LR: 125) seldom get past anti-aircraft guns.</summary>
        public const float LightGlideBombMass = Director.WeaponFacts.HeavyBombMass;

        /// <summary>The losses to guns were measured for missiles up to this range, m (AGM-48, AGM-68, ATP-1).</summary>
        private const float TacticalMissileMaxRange = 20000f;

        public static bool IsLightGlideBomb(bool glideBomb, bool isSubmunition, float mass)
            => glideBomb && !isSubmunition && mass > 0f && mass < LightGlideBombMass;

        /// <summary>
        /// A light glide bomb at a target that anti-aircraft guns cover (<paramref name="gunsAtTarget"/> counts the target itself when it
        /// is one): they shoot it down slow and close, so another weapon or another target comes first (tracker #147).
        /// </summary>
        public static bool GlideBombWasted(bool glideBomb, bool isSubmunition, float mass, int gunsAtTarget)
            => gunsAtTarget > 0 && IsLightGlideBomb(glideBomb, isSubmunition, mass);

        /// <summary>
        /// The gun itself is no target for a light glide bomb (BL2, tracker #171: 1 of 38 hit), neither as the bot's choice nor as one more
        /// target of its volley. Ships are not meant: their guns are weighed by <see cref="GlideBombWasted"/>.
        /// </summary>
        public static bool GlideBombRefused(bool lightGlideBomb, bool targetIsGun, bool targetIsShip)
            => lightGlideBomb && targetIsGun && !targetIsShip;

        public static AgShotPkResult Evaluate(in AgShotPkInput inp)
        {
            if (inp.MaxRange <= 0f || inp.Range <= 0f)
            {
                return new AgShotPkResult { Pk = 0.50f, SurviveAd = 1f, AdBlocked = false };
            }

            if (inp.Ballistic)
            {
                // It keeps correcting its fall, so the range costs no accuracy; a moving target is met less exactly.
                float hit = (inp.TargetMobile ? 0.85f : 0.95f) * (inp.Range > inp.MaxRange * 1.02f ? 0.35f : 1f);
                float arrive = BallisticSurvival(inp.BallisticDefence, Math.Max(1, inp.SalvoRounds) + Math.Max(0, inp.ActiveMissilesOnTarget));
                return new AgShotPkResult
                {
                    Pk = Clamp(hit * arrive, 0.02f, 0.98f),
                    SurviveAd = arrive,
                    AdBlocked = !inp.TargetIsAd && arrive < 0.55f,
                };
            }

            // 1. Base kinematic / accuracy hit chance (before AD interception).
            float rangeFrac = Clamp(inp.Range / inp.MaxRange, 0f, 1.25f);
            float pHit = inp.IsGun
                ? Lerp(0.88f, 0.45f, Clamp((rangeFrac - 0.25f) / 0.75f, 0f, 1f))
                : Lerp(0.95f, 0.65f, Clamp((rangeFrac - 0.35f) / 0.65f, 0f, 1f));

            if (inp.IsGravityBomb && inp.TargetMobile)
            {
                pHit *= 0.62f;
            }
            if (inp.Range > inp.MaxRange * 1.02f)
            {
                pHit *= 0.35f;
            }

            // 2. Probability of surviving covering / corridor air defences.
            // Smooth 4th-root radar physics for munition RCS (ref conventional AGM/cruise ~0.08 m² -> 1.0; PAB-80LR 0.001 -> ~0.33; AShM-300 0.005 -> ~0.50).
            float munRcsFactor = inp.MunitionRcs > 0f
                ? ThreatModel.RcsRangeFactor(inp.MunitionRcs, 0.08f, 0.25f)
                : 1f;
            float munRcsNorm = Clamp((munRcsFactor - 0.25f) / 0.75f, 0f, 1f);
            bool supersonic = inp.MunitionSpeed >= 420f;
            bool slow = inp.MunitionSpeed > 0f && inp.MunitionSpeed < 340f;

            // Salvo / saturation dilution: multiple simultaneous rounds or missiles already in flight split AD fire.
            int effectiveSalvo = Math.Max(1, inp.SalvoRounds) + Math.Max(0, inp.ActiveMissilesOnTarget);
            if (inp.IsSubmunition)
            {
                effectiveSalvo += 4;
            }
            float satMitigation = 1f / (1f + 0.34f * Math.Min(effectiveSalvo - 1, 12));

            // Longer flight exposure gives SAMs/CIWS more intercept cycles.
            float exposure = Lerp(0.75f, 1.25f, Clamp(rangeFrac, 0f, 1f));
            if (supersonic)
            {
                exposure *= 0.60f;
            }
            else if (slow)
            {
                exposure *= 1.18f;
            }

            float survive = 1f;

            // Radar SAM interception (ARAD homes on radar; smooth 4th-root stealth RCS, SEAD suppression, and 0.35 ProxyFuse speed error reduce intercept chance).
            bool veryFast = inp.MunitionSpeed >= 650f;
            if (inp.RadarSamCovering > 0 && !inp.IsGun)
            {
                float perSam = inp.IsArad ? 0.20f : 0.42f;
                if (inp.MunitionRcs > 0f)
                {
                    perSam *= Lerp(0.24f, 1.0f, munRcsNorm);
                }
                if (veryFast) perSam *= 0.72f;
                if (inp.SuppressedBySead) perSam *= 0.35f;
                perSam = Clamp(perSam * exposure * satMitigation, 0.04f, 0.85f);
                int n = Math.Min(inp.RadarSamCovering, 4);
                survive *= (float)Math.Pow(1f - perSam, n);
            }

            // IR SAM interception (only affects powered missiles with hot motors; unpowered glide/gravity bombs & shells are immune).
            if (inp.IrSamCovering > 0 && inp.HasMotor && !inp.IsGun && !inp.GlideBomb && !inp.IsGravityBomb)
            {
                // Fast munitions take an IR SAM several shots to bring down (tracker #108).
                float speedFactor = veryFast ? 0.45f : supersonic ? 0.65f : 1f;
                float perIr = Clamp(0.22f * exposure * satMitigation * speedFactor, 0.02f, 0.55f);
                int n = Math.Min(inp.IrSamCovering, 3);
                survive *= (float)Math.Pow(1f - perIr, n);
            }

            // Point-defence SPAAG / CRAM / CIWS interception (radar-cued CRAM/CIWS detect stealth munitions later).
            if (inp.PointDefCovering > 0)
            {
                float perPd;
                bool slowGlide = inp.GlideBomb && !inp.IsSubmunition && inp.MunitionMass > 0f;
                bool tacticalMissile = inp.HasMotor && inp.MaxRange <= TacticalMissileMaxRange && !inp.OverHorizon && !inp.IsArad
                    && !inp.IsSubmunition && !inp.IsGun && !supersonic;
                if (slowGlide || tacticalMissile)
                {
                    // Measured per attack of 1-3 rounds (tracker #147): a small radar cross-section does not hide a bomb from guns, a longer
                    // flight costs a missile its energy for the final jinks. Only rounds beyond the third saturate the gun.
                    perPd = !slowGlide ? Lerp(0.35f, 0.70f, (inp.Range - 5000f) / 4000f)
                        : IsLightGlideBomb(inp.GlideBomb, inp.IsSubmunition, inp.MunitionMass) ? 0.76f : 0.45f;
                    perPd = Clamp(perPd / (1f + 0.34f * Math.Max(0, Math.Min(effectiveSalvo - 3, 12))), 0.05f, 0.80f);
                }
                else
                {
                    perPd = inp.IsSubmunition ? 0.14f : (supersonic ? 0.18f : 0.36f);
                    if (inp.IsGun) perPd *= 0.70f;
                    if (inp.MunitionRcs > 0f && inp.MunitionRcs < 0.04f)
                    {
                        perPd *= Lerp(0.62f, 1.0f, munRcsNorm);
                    }
                    perPd = Clamp(perPd * satMitigation, 0.05f, 0.75f);
                }
                int n = Math.Min(inp.PointDefCovering, 3);
                survive *= (float)Math.Pow(1f - perPd, n);
            }

            // High-energy Laser CIWS (shreds single slow munitions & shells unless saturated or supersonic).
            if (inp.LaserAdCovering > 0)
            {
                float perLaser = inp.IsSubmunition ? 0.22f : (supersonic ? 0.25f : 0.62f);
                perLaser = Clamp(perLaser * satMitigation, 0.08f, 0.88f);
                int n = Math.Min(inp.LaserAdCovering, 3);
                survive *= (float)Math.Pow(1f - perLaser, n);
            }

            survive = Clamp(survive, 0.05f, 1f);
            float pk = Clamp(pHit * survive, 0.02f, 0.98f);
            bool adBlocked = !inp.TargetIsAd && survive < 0.55f;

            return new AgShotPkResult
            {
                Pk = pk,
                SurviveAd = survive,
                AdBlocked = adBlocked,
            };
        }

        /// <summary>
        /// True when a small/individual standoff salvo (&lt;= 2 effective rounds including active allied missiles in flight)
        /// faces covering AD strong enough that it is highly likely to be intercepted (&lt; 28% survival).
        /// </summary>
        public static bool IsSmallSalvoBlocked(in AgShotPkResult res, int effectiveSalvo)
        {
            return effectiveSalvo <= 2 && res.SurviveAd < 0.28f;
        }

        /// <summary>
        /// Pure spatial tether for a <c>Strike</c> aircraft in <c>Push</c> phase: allows the assigned target, surface units
        /// in the same target cluster (<c>&lt;= 4 * targetRadius</c>), and enemy air-defence units covering the approach
        /// corridor to the assigned target. Rejects unrelated distant surface targets (e.g. after missile evasion).
        /// </summary>
        public static bool AllowStrikeSurfaceTarget(
            uint assignedTargetId,
            XZ assignedPos,
            float targetRadius,
            XZ selfPos,
            uint candidateId,
            XZ candidatePos,
            bool candidateIsAd,
            float candidateAdRange)
        {
            if (assignedTargetId == 0 || candidateId == assignedTargetId)
            {
                return true;
            }
            double maxSpread = Math.Max(500.0, targetRadius) * 4.0;
            if (XZ.Distance(candidatePos, assignedPos) <= maxSpread)
            {
                return true;
            }
            if (candidateIsAd)
            {
                float coverRange = Math.Max(5000f, candidateAdRange);
                if (CoversCorridorOrTarget(candidatePos, coverRange, selfPos, assignedPos, 5000f))
                {
                    return true;
                }
            }
            return false;
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp(t, 0f, 1f);
    }
}
