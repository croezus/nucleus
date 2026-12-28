using System;
using System.Collections.Generic;
using Nucleus.Pure.Compat;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// A known enemy surface radar emitter (ground Radar Station, radar-guided SAM site, or warship radar — never aircraft).
    /// Carries Nuclear Option's live <c>RadarParams</c> so each friendly aircraft can evaluate exact altitude-, terrain-,
    /// clutter-, and RCS-dependent radar detection.
    /// </summary>
    public readonly struct SurfaceRadarSite
    {
        public readonly uint Id;
        public readonly double X;
        public readonly float Y;
        public readonly double Z;
        public readonly float MaxRange;
        public readonly float MaxSignal;
        public readonly float MinSignal;
        public readonly float ClutterFactor;
        public readonly string Name;
        /// <summary>Confidence scale in (0, 1] (1.0 for 360° surface/AWACS radar; 0.75 for directional fighter radar).</summary>
        public readonly float DetectionScale;
        /// <summary>What the radar sees over the DEM (null = trace the ray).</summary>
        public readonly SiteViewshed Viewshed;

        public SurfaceRadarSite(
            uint id, double x, float y, double z,
            float maxRange, float maxSignal, float minSignal, float clutterFactor,
            string name = "", float detectionScale = 1f, SiteViewshed viewshed = null)
        {
            Id = id;
            X = x;
            Y = y;
            Z = z;
            MaxRange = maxRange;
            MaxSignal = maxSignal;
            MinSignal = minSignal;
            ClutterFactor = clutterFactor;
            Name = name ?? "";
            DetectionScale = detectionScale > 0f && detectionScale < 1f ? detectionScale : 1f;
            Viewshed = viewshed;
        }
    }

    /// <summary>
    /// Exact Nuclear Option surface-radar detection physics (<c>DetectorManager.RequestRadarCheck</c> +
    /// <c>RadarParams.GetSignalStrength</c>) evaluated over a <see cref="TerrainGrid"/> DEM.
    /// Pure C#, zero allocations, thread-safe.
    /// </summary>
    public static class RadarDetection
    {
        /// <summary>Reference non-stealth aircraft RCS (m²) used when stamping the shared grid's Detection layer.</summary>
        public const float RefRcs = 1.0f;

        /// <summary>Reference aircraft maxRadius (m) used for ground-clutter estimation on the shared Detection layer.</summary>
        public const float RefRadius = 11.0f;

        /// <summary>
        /// Residual multiplier applied to a Radar SAM's engagement risk when the aircraft is inside weapon range
        /// but undetected by all known enemy surface radars (masked behind hills / clutter).
        /// Small enough to never block a terrain-masked attack (&lt;&lt; ALR), while still gently preferring open safe space.
        /// </summary>
        public const float MaskedRadarResidual = 0.06f;

        /// <summary>
        /// Very faint, easily ignorable ambient risk from pure surface-radar Detection outside any SAM engagement envelope
        /// (max 3%, far below every role ALR; acts only as a gentle tiebreaker for stealth / valley routing).
        /// </summary>
        public const float AmbientDetectionRisk = 0.03f;

        /// <summary>
        /// Evaluates detection strength in <c>[0, 1]</c> from one <paramref name="site"/> to a target at global
        /// (<paramref name="tx"/>, <paramref name="ty"/>, <paramref name="tz"/>) flying at <paramref name="targetAgl"/> m AGL.
        /// Returns <c>0</c> if blocked by terrain, below Earth horizon, out of range, or buried in ground clutter.
        /// </summary>
        public static float SiteDetection(
            in SurfaceRadarSite site,
            double tx, float ty, double tz,
            float targetAgl,
            float targetRcs,
            float targetRadius,
            TerrainGrid dem,
            bool earthCurvature = true,
            BalanceProfile profile = null)
        {
            return SiteDetectionRoot(in site, tx, ty, tz, targetAgl, RcsRoot(targetRcs), targetRadius, dem, earthCurvature,
                profile ?? BalanceProfile.Current);
        }

        /// <summary><c>RCS^0.25</c>, the radar-equation factor (computed once per target, not per site).</summary>
        private static float RcsRoot(float rcs)
        {
            return rcs == RefRcs ? 1f : (float)Math.Pow(rcs > 0.001f ? rcs : 0.001f, 0.25);
        }

        private static float SiteDetectionRoot(
            in SurfaceRadarSite site,
            double tx, float ty, double tz,
            float targetAgl,
            float rcsRoot,
            float targetRadius,
            TerrainGrid dem,
            bool earthCurvature,
            BalanceProfile profile)
        {
            if (!(site.MaxRange > 0f))
            {
                return 0f;
            }
            double dx = tx - site.X;
            double dz = tz - site.Z;
            double horizSq = dx * dx + dz * dz;
            // Nuclear Option RadarCheck tests FastMath.InRange(..., maxRange * 2f) to allow high-RCS returns,
            // while low-RCS targets drop below minSignal much sooner.
            double hardCap = site.MaxRange * 1.6;
            if (horizSq > hardCap * hardCap)
            {
                return 0f;
            }

            double horizDist = Math.Sqrt(horizSq);
            float dy = ty - site.Y;
            float dist = (float)Math.Sqrt(horizSq + (double)dy * dy);
            if (dist < 10f)
            {
                return 1f;
            }

            // 1. Earth horizon check (matches DetectorManager.RequestRadarCheck: sqrt(2*R*y1) + sqrt(2*R*y2)).
            double radarHorizon = site.Y > 0f ? Math.Sqrt(2.0 * profile.RadarEarthRadius * site.Y) : 0.0;
            if (earthCurvature)
            {
                double tgtHorizon = ty > 0f ? Math.Sqrt(2.0 * profile.RadarEarthRadius * ty) : 0.0;
                if (radarHorizon + tgtHorizon < horizDist)
                {
                    return 0f;
                }
            }

            // 2. Nuclear Option clutter model (DetectorManager.RequestRadarCheck).
            float agl = targetAgl > 10f ? targetAgl : 10f;
            float clutter = 0f;
            if (radarHorizon > 1.0 && horizDist < radarHorizon && ty < site.Y * (1.0 - horizDist / radarHorizon))
            {
                float denom = dist * agl / Math.Max(1f, site.Y - ty);
                if (denom > 0.1f)
                {
                    clutter += Math.Min(dist, 1000f) / denom;
                }
            }
            float rad = targetRadius > 2f ? targetRadius : RefRadius;
            clutter += (rad * rad * 2f) / (agl * agl);

            // 3. RadarParams.GetSignalStrength (ignoring Doppler bonus for conservative steady-state coverage).
            float sig = (site.MaxRange / dist) * rcsRoot;
            if (site.MaxSignal > 0f && sig > site.MaxSignal)
            {
                sig = site.MaxSignal;
            }
            if (profile.ClutterHides)
            {
                sig -= clutter * site.ClutterFactor;
            }

            float minSig = site.MinSignal > 0f ? site.MinSignal : 0.05f;
            if (sig <= minSig)
            {
                return 0f;
            }

            // 4. DEM terrain LOS + Earth curvature bulge: last, it costs the most.
            if (dem != null && horizDist > 200.0
                && !SiteViewshed.CanSee(site.Viewshed, dem, site.X, site.Y, site.Z, tx, ty, tz, earthCurvature))
            {
                return 0f;
            }

            // Smooth detection confidence in [0.35, 1.0] based on margin above minSignal.
            float marginRatio = (sig - minSig) / Math.Max(minSig * 2.5f, 0.25f);
            float conf = 0.35f + 0.65f * (marginRatio > 1f ? 1f : marginRatio);
            if (conf > 1f) conf = 1f;
            float scale = site.DetectionScale > 0f && site.DetectionScale < 1f ? site.DetectionScale : 1f;
            return conf * scale;
        }

        /// <summary>
        /// Combined detection strength <c>1 - Π(1 - det_i)</c> across all known enemy surface radars
        /// (skipping any radar unit IDs suppressed by a SEAD/EW package).
        /// </summary>
        public static float NetworkDetection(
            IReadOnlyList<SurfaceRadarSite> sites,
            double tx, float ty, double tz,
            float targetAgl,
            float targetRcs,
            float targetRadius,
            TerrainGrid dem,
            bool earthCurvature = true,
            HashSet<uint> suppressedIds = null,
            BalanceProfile profile = null)
        {
            if (sites == null || sites.Count == 0)
            {
                return 0f;
            }
            profile = profile ?? BalanceProfile.Current;
            float undetected = 1f;
            float rcsRoot = RcsRoot(targetRcs);
            for (int i = 0; i < sites.Count; i++)
            {
                SurfaceRadarSite site = sites[i];
                if (suppressedIds != null && suppressedIds.Count > 0 && suppressedIds.Contains(site.Id))
                {
                    continue;
                }
                float d = SiteDetectionRoot(in site, tx, ty, tz, targetAgl, rcsRoot, targetRadius, dem, earthCurvature, profile);
                if (d >= 0.999f)
                {
                    return 1f;
                }
                if (d > 0f)
                {
                    undetected *= (1f - d);
                }
            }
            return 1f - undetected;
        }
    }
}
