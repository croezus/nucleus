using System;
using System.Collections.Generic;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// A set of air-defence threats to leave out of a risk query (ROADMAP phase 5, threat suppression): a SAM whose radar a package
    /// jams or shoots at with anti-radar missiles does not count for that package. The grid stores air defence as Σ −ln(1 − p),
    /// so a threat's share in a cell is removed exactly by subtracting the value its own stamp added there (same cell centre, same
    /// <see cref="ThreatModel.Pk"/>). The grid itself is not changed: other bots still see the threat.
    /// </summary>
    public sealed class RiskMask
    {
        private readonly List<StampJob> _jobs = new List<StampJob>(4);

        public int Count => _jobs.Count;

        /// <summary>Leave the aircraft layer out too (the director judges a strike on air defence; enemy fighters call for an escort).</summary>
        public bool IgnoreAir;

        /// <summary>0.20.7: live stealth radar-range scale <c>(RCS / RefRcs)^0.25</c> in <c>(0, 1]</c>. Values &lt; 0.95 re-evaluate <see cref="RadarSites"/>.</summary>
        public float RcsFactor = 1f;

        /// <summary>0.20.8: O(1) IR-SAM risk scale from aircraft IR signature &amp; remaining flares (1.0 = neutral).</summary>
        public float IrScale = 1f;

        /// <summary>Ambient radar-detection risk floor for stealth routing (defaults to <see cref="RadarDetection.AmbientDetectionRisk"/>).</summary>
        public float StealthDetectionRisk = RadarDetection.AmbientDetectionRisk;

        /// <summary>0.20.7: shared faction list of active <c>SamRadar</c> stamps (not copied per query).</summary>
        public IReadOnlyList<StampJob> RadarSites;

        /// <summary>0.22.5: shared faction list of known enemy surface radars for live per-aircraft Detection queries.</summary>
        public IReadOnlyList<SurfaceRadarSite> SurfaceRadars;
        /// <summary>0.22.9: shared faction list of known enemy airborne radars (AWACS, fighters) for live per-aircraft Detection queries.</summary>
        public IReadOnlyList<SurfaceRadarSite> AirRadars;
        public TerrainGrid Terrain;
        public float[] BandRefAlt;
        public float AircraftRcs = RadarDetection.RefRcs;
        public float AircraftRadius = RadarDetection.RefRadius;
        public bool EarthCurvature = true;

        public bool HasStealth => RcsFactor < 0.95f && RadarSites != null;

        public bool HasIrScale => Math.Abs(IrScale - 1f) > 0.02f;

        public bool HasDetectionProfile =>
            BandRefAlt != null
            && ((SurfaceRadars != null && SurfaceRadars.Count > 0) || (AirRadars != null && AirRadars.Count > 0));

        /// <summary>True when a query with this mask differs from one without it.</summary>
        public bool Active => _jobs.Count > 0 || IgnoreAir || HasStealth || HasIrScale || HasDetectionProfile;

        public IReadOnlyList<StampJob> Jobs => _jobs;

        /// <summary>Live per-aircraft surface + airborne radar detection probability at global (x, z) in <paramref name="band"/>.</summary>
        public float LiveDetectionAt(double x, double z, int band)
        {
            if (BandRefAlt == null)
            {
                return 0f;
            }
            bool hasSurf = SurfaceRadars != null && SurfaceRadars.Count > 0;
            bool hasAir = AirRadars != null && AirRadars.Count > 0;
            if (!hasSurf && !hasAir)
            {
                return 0f;
            }
            float agl = BandRefAlt[band < 0 ? 0 : band >= BandRefAlt.Length ? BandRefAlt.Length - 1 : band];
            float groundY = Terrain != null ? Terrain.SampleHeight(x, z) : 0f;
            float surfDet = hasSurf
                ? RadarDetection.NetworkDetection(SurfaceRadars, x, groundY + agl, z, agl, AircraftRcs, AircraftRadius, Terrain, EarthCurvature)
                : 0f;
            if (surfDet >= 0.999f || !hasAir)
            {
                return surfDet;
            }
            float airDet = RadarDetection.NetworkDetection(AirRadars, x, groundY + agl, z, agl, AircraftRcs, AircraftRadius, Terrain, EarthCurvature);
            return airDet > 0f ? ThreatModel.Union(surfDet, airDet) : surfDet;
        }

        /// <summary>Adds an air-defence stamp (the job that put the threat into the grid). Aircraft-layer and removal jobs are ignored.</summary>
        public void Add(StampJob job)
        {
            if (job == null || job.Air || job.Sign <= 0 || _jobs.Contains(job))
            {
                return;
            }
            _jobs.Add(job);
        }

        public void Clear()
        {
            _jobs.Clear();
            StealthDetectionRisk = RadarDetection.AmbientDetectionRisk;
        }

        /// <summary>
        /// Makes this mask a copy of <paramref name="o"/> for work spread over frames (a bot's own mask is refilled every 0.5 s). The radar
        /// lists stay shared with the faction map.
        /// </summary>
        public void CopyFrom(RiskMask o)
        {
            _jobs.Clear();
            _jobs.AddRange(o._jobs);
            IgnoreAir = o.IgnoreAir;
            RcsFactor = o.RcsFactor;
            IrScale = o.IrScale;
            StealthDetectionRisk = o.StealthDetectionRisk;
            RadarSites = o.RadarSites;
            SurfaceRadars = o.SurfaceRadars;
            AirRadars = o.AirRadars;
            Terrain = o.Terrain;
            BandRefAlt = o.BandRefAlt;
            AircraftRcs = o.AircraftRcs;
            AircraftRadius = o.AircraftRadius;
            EarthCurvature = o.EarthCurvature;
        }

        /// <summary>The −ln(1 − p) the masked threats stamped into cell (cx, cz) of <paramref name="grid"/> in <paramref name="band"/>.</summary>
        public float AdLogIn(RiskGrid grid, int cx, int cz, int band)
        {
            AdLogInSplit(grid, cx, cz, band, out float total, out _);
            return total;
        }

        /// <summary>Same as <see cref="AdLogIn"/>, splitting total suppressed log-risk from radar-SAM-only suppressed log-risk.</summary>
        public void AdLogInSplit(RiskGrid grid, int cx, int cz, int band, out float total, out float radarOnly)
        {
            double x = grid.CenterX(cx);
            double z = grid.CenterZ(cz);
            total = 0f;
            radarOnly = 0f;
            for (int i = 0; i < _jobs.Count; i++)
            {
                StampJob j = _jobs[i];
                double dx = x - j.X;
                double dz = z - j.Z;
                float d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (d >= j.MaxRange)
                {
                    continue; // the stamper skips these cells too
                }
                float p = j.PkAt(d, band, j.BandRange[band], j.PkMax);
                if (p > 0f)
                {
                    if (!j.SkipOwnTerrainLos && j.Terrain != null && j.BandRefAlt != null && d > 250f)
                    {
                        float targetY = j.Terrain.SampleHeight(x, z) + j.BandRefAlt[band];
                        if (!SiteViewshed.CanSee(j.Viewshed, j.Terrain, j.X, j.SiteY + 15f, j.Z, x, targetY, z, j.EarthCurvature))
                        {
                            continue;
                        }
                    }
                    float lv = ThreatModel.LogSurvival(p);
                    total += lv;
                    if (j.RadarAd)
                    {
                        radarOnly += lv;
                    }
                }
            }
        }

        /// <summary>
        /// 0.20.7: evaluates <see cref="RadarSites"/> at cell (cx, cz) for this aircraft's echo, without the suppressed jobs in
        /// <see cref="_jobs"/>. IC2: a site whose own radar is known (<see cref="StampJob.OwnRadar"/>) counts in full where that radar sees
        /// the aircraft, else with <see cref="RadarDetection.MaskedRadarResidual"/>: <paramref name="resolved"/>, not to be scaled by
        /// detection again. The returned part is the sites without a known radar: their missile reach is scaled by <see cref="RcsFactor"/>
        /// (<c>LowSectorRange</c> terrain shadows kept).
        /// </summary>
        public float StealthRadarAdLogIn(RiskGrid grid, int cx, int cz, int band, out float resolved)
        {
            resolved = 0f;
            if (RadarSites == null || RadarSites.Count == 0)
            {
                return 0f;
            }
            double x = grid.CenterX(cx);
            double z = grid.CenterZ(cz);
            float scale = RcsFactor;
            float sum = 0f;
            for (int i = 0; i < RadarSites.Count; i++)
            {
                StampJob j = RadarSites[i];
                if (j == null || (_jobs.Count > 0 && _jobs.Contains(j)))
                {
                    continue;
                }
                bool ownRadar = j.OwnRadar.MaxRange > 0f;
                float br = ownRadar ? j.BandRange[band] : j.BandRange[band] * scale;
                if (br <= 0f)
                {
                    continue;
                }
                double dx = x - j.X;
                double dz = z - j.Z;
                double horizSq = dx * dx + dz * dz;
                float d;
                if (band >= RiskBands.VeryHigh && j.BandRefAlt != null && band < j.BandRefAlt.Length)
                {
                    float groundY = j.Terrain != null ? j.Terrain.SampleHeight(x, z) : 0f;
                    float dy = (groundY + j.BandRefAlt[band]) - (j.SiteY + 15f);
                    if (dy < 0f) dy = 0f;
                    d = (float)Math.Sqrt(horizSq + (double)dy * dy);
                }
                else
                {
                    d = (float)Math.Sqrt(horizSq);
                }
                if (d >= br)
                {
                    continue;
                }
                if (j.Terrain == null && !j.SkipOwnTerrainLos && band <= RiskBands.Low && j.LowSectorRange != null && j.LowSectorRange.Length > 0 && d > 1f)
                {
                    float secRange = j.LowSectorRange[RiskStamper.SectorOf(dx, dz, j.LowSectorRange.Length)];
                    if (secRange < br)
                    {
                        br = secRange;
                    }
                    if (d >= br)
                    {
                        continue;
                    }
                }
                float p = j.PkAt(d, band, br, j.PkMax);
                if (p > 0f)
                {
                    if (!j.SkipOwnTerrainLos && j.Terrain != null && j.BandRefAlt != null && d > 250f)
                    {
                        float targetY = j.Terrain.SampleHeight(x, z) + j.BandRefAlt[band];
                        if (!SiteViewshed.CanSee(j.Viewshed, j.Terrain, j.X, j.SiteY + 15f, j.Z, x, targetY, z, j.EarthCurvature))
                        {
                            continue;
                        }
                    }
                    if (ownRadar)
                    {
                        resolved += ThreatModel.LogSurvival(p) * (SeenBy(in j.OwnRadar, x, z, band) ? 1f : RadarDetection.MaskedRadarResidual);
                    }
                    else
                    {
                        sum += ThreatModel.LogSurvival(p);
                    }
                }
            }
            return sum;
        }

        /// <summary>IC2: does this radar see the aircraft at (x, z) in <paramref name="band"/>: distance, echo, clutter, horizon, terrain.</summary>
        private bool SeenBy(in SurfaceRadarSite radar, double x, double z, int band)
        {
            float agl = BandRefAlt != null ? BandRefAlt[Math.Min(band, BandRefAlt.Length - 1)] : RiskBands.Default.Reference(band);
            float groundY = Terrain != null ? Terrain.SampleHeight(x, z) : 0f;
            return RadarDetection.SiteDetection(in radar, x, groundY + agl, z, agl, AircraftRcs, AircraftRadius, Terrain, EarthCurvature) > 0f;
        }
    }
}
