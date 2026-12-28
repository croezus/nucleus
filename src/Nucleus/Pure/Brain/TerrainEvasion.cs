using System;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Brain
{
    /// <summary>Result of a DEM-based missile terrain-masking search.</summary>
    public struct TerrainCoverResult
    {
        public bool Found;
        /// <summary>True when the aircraft's current position is already shadowed from the threat by terrain.</summary>
        public bool AlreadyMasked;
        public double X;
        public float Y;
        public double Z;
        public float Distance;
        public float TimeToCover;
        public bool AlsoMaskedMissile;
    }

    /// <summary>Everything a cover search reads, so it can run on another thread (<see cref="CoverWorker"/>).</summary>
    public struct CoverQuery
    {
        public TerrainGrid Dem;
        public double OwnX;
        public float OwnY;
        public double OwnZ;
        public float OwnFwdX;
        public float OwnFwdZ;
        public float OwnSpeed;
        public float ClearanceAgl;
        /// <summary>What has to lose sight of the aircraft: the missile, or the radar that guides it.</summary>
        public double ThreatX;
        public float ThreatY;
        public double ThreatZ;
        public bool HasSeparateMissile;
        public double MslX;
        public float MslY;
        public double MslZ;
        public float Tti;
        public bool HadPrevMask;
        public double PrevMaskX;
        public double PrevMaskZ;
        public bool EarthCurvature;
        public bool PreferBeamSide;
        /// <summary>With <see cref="PreferBeamSide"/>: the side being beamed (+1 right / -1 left of the threat's bearing, 0 = either).</summary>
        public float BeamSide;
        public float MaxCoverDist;
        public float MaxTtiFraction;
        /// <summary>The search counts on at least this speed, m/s; 0 = 120, for planes. A helicopter gives its own.</summary>
        public float MinSpeed;
        /// <summary>Cover out of reach in time does not count at all, and there is a ring at 250 m (helicopters).</summary>
        public bool OnlyReachable;
    }

    /// <summary>
    /// Pure reachability-aware terrain masking search for missile evasion (zero Unity dependencies).
    /// Evaluates whether the aircraft is already behind terrain or can duck behind a nearby ridge before missile impact
    /// (<c>timeToCover &lt; tti</c>).
    /// </summary>
    public static class TerrainEvasion
    {
        private static readonly float[] AnglesDeg =
        {
            -45f, 45f, -60f, 60f, -75f, 75f, -90f, 90f,
            -105f, 105f, -120f, 120f, -135f, 135f, -150f, 150f,
        };

        private const float AlsoMissileBonus = 18f;
        private const float DeepShadowBonus = 14f;

        private static readonly float[] Distances = { 500f, 1000f, 1800f, 3000f, 4500f, 6000f };
        private static readonly float[] NearDistances = { 250f, 500f, 1000f, 1800f, 3000f };

        /// <summary>True when terrain blocks direct LOS from <paramref name="threat"/> to <paramref name="own"/>.</summary>
        public static bool IsMasked(
            TerrainGrid dem,
            double ownX, float ownY, double ownZ,
            double threatX, float threatY, double threatZ,
            bool earthCurvature = true)
        {
            if (dem == null)
            {
                return false;
            }
            return !dem.HasLineOfSight(threatX, threatY, threatZ, ownX, ownY, ownZ, earthCurvature, 5f);
        }

        /// <summary>
        /// Height a guiding radar looks from: its antenna (<paramref name="scanY"/>), as <c>SARHSeeker</c> does; NaN = unknown, then the top
        /// of the unit. The origin of a ship lies at sea level, where its horizon is 0 and any low point far away looks hidden (tracker #87).
        /// </summary>
        public static float RadarEyeY(float unitY, float unitHeight, float scanY)
            => float.IsNaN(scanY) ? unitY + (unitHeight > 2f ? unitHeight : 12f) : scanY;

        /// <summary>A lock that lives on this long in the "shadow" proves that there is none (the seekers look every 0.2–0.5 s).</summary>
        public const float DisproveSeconds = 1f;

        /// <summary>
        /// True when the terrain does not hide the aircraft after all: ARH and SARH seekers drop a target without line of sight at once. A
        /// passive ARH missile proves nothing, the datalink guides it behind a ridge too.
        /// </summary>
        public static bool CoverDisproved(bool radarSeeker, bool activeLock, float maskedSeconds)
            => radarSeeker && activeLock && maskedSeconds > DisproveSeconds;

        /// <summary>
        /// Searches a 16-bearing x 6-distance fan (500 m .. 6 km) for the best terrain-masked cover point,
        /// strongly preferring ridges reachable before the missile (<see cref="CoverQuery.Tti"/>) at the own speed. One ray per candidate
        /// gives both the shadow and its depth; a candidate that cannot beat the best one is not traced.
        /// </summary>
        public static TerrainCoverResult FindBestCover(in CoverQuery q)
        {
            var res = new TerrainCoverResult();
            TerrainGrid dem = q.Dem;
            if (dem == null)
            {
                return res;
            }

            res.AlreadyMasked = IsMasked(dem, q.OwnX, q.OwnY, q.OwnZ, q.ThreatX, q.ThreatY, q.ThreatZ, q.EarthCurvature);

            double toThreatX = q.ThreatX - q.OwnX;
            double toThreatZ = q.ThreatZ - q.OwnZ;
            double toThreatLen = Math.Sqrt(toThreatX * toThreatX + toThreatZ * toThreatZ);
            if (toThreatLen < 10.0)
            {
                return res;
            }
            double tdx = toThreatX / toThreatLen;
            double tdz = toThreatZ / toThreatLen;

            float tti = q.Tti;
            float spd = Math.Max(q.OwnSpeed, q.MinSpeed > 0f ? q.MinSpeed : 120f);
            float[] distances = q.OnlyReachable ? NearDistances : Distances;
            float maxReachableDist = tti > 0f && !float.IsInfinity(tti)
                ? Math.Min(q.MaxCoverDist, spd * tti * (q.MaxTtiFraction + 0.15f))
                : q.MaxCoverDist;

            double prevDirX = 0.0, prevDirZ = 0.0;
            bool hasPrevDir = false;
            if (q.HadPrevMask)
            {
                double pdx = q.PrevMaskX - q.OwnX;
                double pdz = q.PrevMaskZ - q.OwnZ;
                double plen = Math.Sqrt(pdx * pdx + pdz * pdz);
                if (plen > 1.0)
                {
                    prevDirX = pdx / plen;
                    prevDirZ = pdz / plen;
                    hasPrevDir = true;
                }
            }

            float bestScore = float.NegativeInfinity;

            for (int d = 0; d < distances.Length; d++)
            {
                float dist = distances[d];
                if (dist > q.MaxCoverDist)
                {
                    break;
                }
                if (dist > maxReachableDist && res.Found)
                {
                    break; // already have a reachable cover point; skip unreachable distant rings
                }

                for (int a = 0; a < AnglesDeg.Length; a++)
                {
                    // When actively notching a radar missile, never fly toward the missile (±45°/±60°) to chase a ridge.
                    // Beam and cover are flown together: only cover along the beam counts, on the side being beamed (positive angles = left).
                    if (q.PreferBeamSide && (Math.Abs(AnglesDeg[a]) < 70f
                        || (q.BeamSide != 0f && (Math.Abs(AnglesDeg[a]) > 110f || AnglesDeg[a] * q.BeamSide > 0f))))
                    {
                        continue;
                    }
                    double rad = AnglesDeg[a] * (Math.PI / 180.0);
                    double cos = Math.Cos(rad);
                    double sin = Math.Sin(rad);
                    double dirX = tdx * cos - tdz * sin;
                    double dirZ = tdx * sin + tdz * cos;

                    float turnCos = (float)(q.OwnFwdX * dirX + q.OwnFwdZ * dirZ);
                    float turnTime = Math.Max(0f, (1f - turnCos) * 2.5f);
                    float timeToCover = dist / spd + turnTime;
                    bool reachable = float.IsInfinity(tti) || tti <= 0f || timeToCover <= tti * q.MaxTtiFraction;
                    if ((q.PreferBeamSide || q.OnlyReachable) && !reachable)
                    {
                        continue; // never abandon a Doppler notch for an unreachable ridge
                    }

                    float score = 100f
                        + (reachable ? 45f : -35f)
                        + turnCos * 24f
                        - dist * 0.010f;
                    float hysteresis = hasPrevDir && prevDirX * dirX + prevDirZ * dirZ > 0.3 ? 12f : 0f; // anti-flip-flop
                    if (score + AlsoMissileBonus + DeepShadowBonus + hysteresis <= bestScore)
                    {
                        continue; // not even with every bonus
                    }

                    double cx = q.OwnX + dirX * dist;
                    double cz = q.OwnZ + dirZ * dist;
                    float cy = dem.SampleHeight(cx, cz) + q.ClearanceAgl;

                    // Must be genuinely shadowed from the guiding threat (missile or SARH launcher).
                    float visibleFrom = dem.MinVisibleHeight(q.ThreatX, q.ThreatY, q.ThreatZ, cx, cz, q.EarthCurvature, 5f);
                    if (cy >= visibleFrom)
                    {
                        continue;
                    }

                    bool alsoMsl = !q.HasSeparateMissile
                        || !dem.HasLineOfSight(q.MslX, q.MslY, q.MslZ, cx, cy, cz, q.EarthCurvature, 5f);
                    // Deeper shadow: still masked even +120 m higher -> much safer leeward valley.
                    bool deepShadow = cy + 120f < visibleFrom;

                    score = score + (alsoMsl ? AlsoMissileBonus : 0f) + (deepShadow ? DeepShadowBonus : 0f) + hysteresis;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        res.Found = true;
                        res.X = cx;
                        res.Y = cy;
                        res.Z = cz;
                        res.Distance = dist;
                        res.TimeToCover = timeToCover;
                        res.AlsoMaskedMissile = alsoMsl;
                    }
                }
            }

            return res;
        }
    }
}
