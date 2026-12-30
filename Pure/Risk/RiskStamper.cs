using System;
using System.Collections.Generic;
using System.Diagnostics;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// One disc to stamp into a <see cref="RiskGrid"/>: a threat at (X, Z) with its reach per band. An air-defence stamp adds
    /// −ln(1 − p) with <see cref="Sign"/> (+1 stamp, −1 remove, using the same values); an aircraft stamp unions p into the
    /// aircraft layer being built.
    /// </summary>
    public sealed class StampJob
    {
        public double X;
        public double Z;
        public readonly float[] BandRange = new float[RiskBands.Count];
        /// <summary>Optional 0.20.6 terrain-LOS cap per radial sector on the Low band (null = circular).</summary>
        public float[] LowSectorRange;
        /// <summary>Optional DEM terrain grid for exact per-cell 2D radar/optical viewshed stamping.</summary>
        public TerrainGrid Terrain;
        /// <summary>Site elevation (m ASL) for DEM viewshed LOS origin.</summary>
        public float SiteY;
        /// <summary>Reference AGL altitude per band for DEM viewshed LOS target elevation.</summary>
        public float[] BandRefAlt;
        /// <summary>Include Earth curvature (R = 6,371 km) in DEM viewshed checks.</summary>
        public bool EarthCurvature = true;
        /// <summary>Range-falloff exponent for <see cref="ThreatModel.Pk"/> (1.0 = linear, 1.8 = steep SPAAG decay).</summary>
        public float FalloffExp = 1f;
        /// <summary>When true, stamps only into <see cref="RiskGrid.Chunk.DetLog"/> using <see cref="RadarSite"/>.</summary>
        public bool DetectionOnly;
        /// <summary>When true, stamps airborne radar detection into <see cref="RiskGrid.Chunk.AirDetNext"/> using <see cref="RadarSite"/>.</summary>
        public bool AirDetection;
        /// <summary>Confidence scale for radar detection stamps (1.0 for 360° surface/AWACS radar, 0.75 for directional fighter radar).</summary>
        public float DetectionScale = 1f;
        /// <summary>Radar parameters when <see cref="DetectionOnly"/> or <see cref="AirDetection"/> is true.</summary>
        public SurfaceRadarSite RadarSite;
        /// <summary>
        /// IC2: the radar that guides the missiles of this radar SAM (<c>MaxRange</c> 0 = not known). A small echo shortens the reach of this
        /// radar, not that of the missile. Not part of the stamp: only queries for one aircraft read it.
        /// </summary>
        public SurfaceRadarSite OwnRadar;
        /// <summary>When true, engagement stamp does not clip by its own single-site LOS (gated instead by the Detection network).</summary>
        public bool SkipOwnTerrainLos;
        public float PkMax;
        public float FullFraction;
        public bool Air;
        /// <summary>0.20.7: true for radar-guided SAMs (<see cref="ThreatClass.SamRadar"/>), whose reach scales by aircraft RCS^0.25.</summary>
        public bool RadarAd;
        /// <summary>SL1: a missile that coasts most of the way (<see cref="ThreatModel.LongRangeSam"/>): steeper shape in the bands it reaches far in.</summary>
        public bool LongRange;
        /// <summary>0.20.8: true for IR-guided SAMs (<see cref="ThreatClass.SamIr"/>), whose risk scales by aircraft IR signature &amp; flares.</summary>
        public bool IrAd;
        public int Sign = 1;
        /// <summary>What the site sees over <see cref="Terrain"/> (null = trace a ray per cell and band). Shared by <see cref="Inverse"/>, so a stamp is removed exactly.</summary>
        public SiteViewshed Viewshed;

        // Progress (resumable across frames).
        internal bool Started;
        internal int Cx0;
        internal int Cx1;
        internal int Cz1;
        internal int Row;
        internal int Col;

        public float MaxRange
        {
            get
            {
                float r = 0f;
                for (int b = 0; b < BandRange.Length; b++)
                {
                    r = Math.Max(r, BandRange[b]);
                }
                return r;
            }
        }

        /// <summary>
        /// Kill probability at distance <paramref name="d"/> in <paramref name="band"/> with <paramref name="reach"/> (the band's, or less
        /// for a small radar echo). Where a radar SAM reaches far, it follows the energy of the missile; in the low bands the reach ends
        /// earlier for other reasons (altitude cone, clutter), with the missile still fast.
        /// </summary>
        public float PkAt(float d, int band, float reach, float pkMax)
        {
            bool far = LongRange && BandRange[band] >= ThreatModel.LongRangeSam;
            return ThreatModel.Pk(d, reach, pkMax,
                far ? ThreatModel.CoreFractionOf(ThreatClass.SamRadar, FullFraction, BandRange[band]) : FullFraction,
                far ? ThreatModel.FalloffOf(ThreatClass.SamRadar, BandRange[band]) : FalloffExp);
        }

        /// <summary>Cells the disc covers (for budgets and traces).</summary>
        public int CellEstimate(float cellSize)
        {
            float r = MaxRange / cellSize;
            return (int)(Math.PI * r * r) + 1;
        }

        /// <summary>A copy with the opposite sign: removes exactly what this job stamped.</summary>
        public StampJob Inverse() => Clone(-Sign);

        /// <summary>
        /// A copy with the same sign and no progress: stamps the same disc again. A finished job must never be queued twice, the
        /// stamper treats it as done.
        /// </summary>
        public StampJob Copy() => Clone(Sign);

        private StampJob Clone(int sign)
        {
            var j = new StampJob
            {
                X = X,
                Z = Z,
                PkMax = PkMax,
                FullFraction = FullFraction,
                Air = Air,
                RadarAd = RadarAd,
                LongRange = LongRange,
                IrAd = IrAd,
                Sign = sign,
                LowSectorRange = LowSectorRange,
                Terrain = Terrain,
                SiteY = SiteY,
                BandRefAlt = BandRefAlt,
                EarthCurvature = EarthCurvature,
                FalloffExp = FalloffExp,
                DetectionOnly = DetectionOnly,
                AirDetection = AirDetection,
                DetectionScale = DetectionScale,
                RadarSite = RadarSite,
                OwnRadar = OwnRadar,
                SkipOwnTerrainLos = SkipOwnTerrainLos,
                Viewshed = Viewshed,
            };
            Array.Copy(BandRange, j.BandRange, BandRange.Length);
            return j;
        }
    }

    /// <summary>
    /// Runs <see cref="StampJob"/>s with a per-frame cell budget (ROADMAP §1.5: cost follows the number of threats, spread over
    /// frames). A job interrupted by the budget continues on the next call; the grid version moves when a job completes.
    /// </summary>
    public sealed class RiskStamper
    {
        private readonly List<StampJob> _queue = new List<StampJob>(32);
        private int _head;

        /// <summary>Called with each finished job.</summary>
        public Action<StampJob> Finished;

        public int Pending => _queue.Count - _head;

        public void Enqueue(StampJob job)
        {
            _queue.Add(job);
        }

        public void Clear()
        {
            _queue.Clear();
            _head = 0;
        }

        /// <summary>Stamps up to about <paramref name="budget"/> cells, stopping early if <paramref name="deadlineTicks"/> is reached or the next job's
        /// viewshed is still being computed. Returns the cells done.</summary>
        public int Run(RiskGrid grid, int budget, long deadlineTicks = 0)
        {
            int done = 0;
            while (_head < _queue.Count && done < budget)
            {
                if (deadlineTicks > 0 && done > 0 && Stopwatch.GetTimestamp() >= deadlineTicks)
                {
                    break;
                }
                StampJob job = _queue[_head];
                if (job.Viewshed != null && job.Viewshed.Pending)
                {
                    break;
                }
                done += Step(grid, job, budget - done, deadlineTicks, out bool finished);
                if (finished)
                {
                    _queue[_head] = null;
                    _head++;
                    if (!job.Air)
                    {
                        grid.Touch();
                    }
                    Finished?.Invoke(job);
                }
            }
            if (_head == _queue.Count)
            {
                _queue.Clear();
                _head = 0;
            }
            return done;
        }

        /// <summary>Runs every pending job at once (tests, dumps).</summary>
        public int RunAll(RiskGrid grid)
        {
            for (int i = _head; i < _queue.Count; i++)
            {
                _queue[i].Viewshed?.Compute();
            }
            return Run(grid, int.MaxValue);
        }

        private static int Step(RiskGrid grid, StampJob job, int budget, long deadlineTicks, out bool finished)
        {
            float range = job.MaxRange;
            if (!job.Started)
            {
                job.Started = true;
                job.Cx0 = grid.CellX(job.X - range);
                job.Cx1 = grid.CellX(job.X + range);
                job.Col = job.Cx0;
                job.Row = grid.CellZ(job.Z - range);
                job.Cz1 = grid.CellZ(job.Z + range);
            }
            int done = 0;
            TerrainGrid terrain = job.BandRefAlt != null ? job.Terrain : null;
            float siteEyeY = job.Air ? job.SiteY : job.SiteY + 15f;
            while (job.Row <= job.Cz1)
            {
                if (done >= budget || (deadlineTicks > 0 && done > 0 && Stopwatch.GetTimestamp() >= deadlineTicks))
                {
                    break;
                }
                int cz = job.Row;
                double cellZ = grid.CenterZ(cz);
                double dz = cellZ - job.Z;
                // A part of a row at a time: a row of a long-range radar is too much between two looks at the clock.
                int first = job.Col;
                int last = Math.Min(job.Cx1, first + CellsPerCheck - 1);
                for (int cx = first; cx <= last; cx++)
                {
                    double cellX = grid.CenterX(cx);
                    double dx = cellX - job.X;
                    float d = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (d >= range)
                    {
                        continue;
                    }
                    float cellGroundY = terrain != null ? terrain.SampleHeight(cellX, cellZ) : 0f;
                    if (job.DetectionOnly || job.AirDetection)
                    {
                        if (job.BandRefAlt == null)
                        {
                            continue;
                        }
                        int detBands = Math.Min(RiskBands.Count, job.BandRefAlt.Length);
                        for (int b = 0; b < detBands; b++)
                        {
                            float agl = job.BandRefAlt[b];
                            float targetY = cellGroundY + agl;
                            float det = RadarDetection.SiteDetection(
                                in job.RadarSite, cellX, targetY, cellZ,
                                agl, RadarDetection.RefRcs, RadarDetection.RefRadius,
                                terrain, job.EarthCurvature) * job.DetectionScale;
                            if (det > 0f)
                            {
                                if (job.AirDetection)
                                {
                                    grid.AddAirDetNext(cx, cz, b, det);
                                }
                                else
                                {
                                    grid.AddDetection(cx, cz, b, job.Sign * ThreatModel.LogSurvival(det));
                                }
                            }
                        }
                        continue;
                    }

                    bool checkOwnLos = terrain != null && !job.SkipOwnTerrainLos;
                    for (int b = 0; b < RiskBands.Count; b++)
                    {
                        float br = job.BandRange[b];
                        if (!checkOwnLos && !job.SkipOwnTerrainLos && b <= RiskBands.Low && job.LowSectorRange != null && job.LowSectorRange.Length > 0 && d > 1f)
                        {
                            float secRange = job.LowSectorRange[SectorOf(dx, dz, job.LowSectorRange.Length)];
                            if (secRange < br)
                            {
                                br = secRange;
                            }
                        }
                        float pkMax = job.Air && b <= RiskBands.Mask ? job.PkMax * 0.65f : job.PkMax;
                        float p = job.PkAt(d, b, br, pkMax);
                        if (p <= 0f)
                        {
                            continue;
                        }
                        if (checkOwnLos && d > 250f)
                        {
                            float targetY = cellGroundY + job.BandRefAlt[b];
                            if (!SiteViewshed.CanSee(job.Viewshed, terrain, job.X, siteEyeY, job.Z, cellX, targetY, cellZ, job.EarthCurvature))
                            {
                                continue;
                            }
                        }
                        if (job.Air)
                        {
                            grid.AddAirNext(cx, cz, b, p);
                        }
                        else
                        {
                            grid.AddAd(cx, cz, b, job.Sign * ThreatModel.LogSurvival(p), job.RadarAd, job.IrAd);
                        }
                    }
                }
                done += last - first + 1;
                job.Col = last + 1;
                if (job.Col > job.Cx1)
                {
                    job.Col = job.Cx0;
                    job.Row++;
                }
            }
            finished = job.Row > job.Cz1;
            return done;
        }

        private const int CellsPerCheck = 16;

        internal static int SectorOf(double dx, double dz, int count)
        {
            double ang = Math.Atan2(dz, dx); // -pi..pi
            if (ang < 0.0)
            {
                ang += Math.PI * 2.0;
            }
            int idx = (int)(ang / (Math.PI * 2.0) * count);
            return idx >= count ? count - 1 : idx < 0 ? 0 : idx;
        }
    }
}
