using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Risk
{
    /// <summary>
    /// One faction's risk map (ROADMAP phase 4, scale rule §1.3): a sparse grid of square cells in global x / z, allocated in
    /// 16 × 16 chunks only where a threat stamped something, so memory follows the number of threats, not the map area.
    /// Per cell and band:
    /// <list type="bullet">
    /// <item>air defence as Σ −ln(1 − p) of the stamped threats: additive, so a threat is removed by subtracting its stamp;</item>
    /// <item>the aircraft layer as a probability, rebuilt each cycle into a back buffer and blended with the old one
    /// (EMA memory, BMS <c>AlrAirMemoryPercent</c> 83) — queries never see a half-built layer.</item>
    /// </list>
    /// Risk = union of both. Coordinates are global (floating origin does not apply). Main thread only.
    /// </summary>
    public sealed class RiskGrid
    {
        public const int Bands = RiskBands.Count;
        public const int ChunkSize = 16;
        public const int ChunkCells = ChunkSize * ChunkSize;
        private const int Shift = 4;
        private const int Mask = ChunkSize - 1;

        /// <summary>Air-defence log values below this are zero (float drift after stamp / unstamp).</summary>
        public const float AdEpsilon = 1e-4f;

        /// <summary>Aircraft-layer probabilities below this are zero (EMA tail).</summary>
        public const float AirEpsilon = 0.002f;

        public sealed class Chunk
        {
            public readonly int Cx;
            public readonly int Cz;

            /// <summary>Σ −ln(1 − p) of all air defence per band, index <c>band · 256 + z · 16 + x</c>.</summary>
            public readonly float[] Ad = new float[Bands * ChunkCells];

            /// <summary>0.20.7: Σ −ln(1 − p) of radar-guided SAMs only (subtracted and re-evaluated with RCS^0.25 for stealth aircraft).</summary>
            public readonly float[] RadarAd = new float[Bands * ChunkCells];

            /// <summary>0.20.8: Σ −ln(1 − p) of IR-guided SAMs only (scaled O(1) by aircraft IR signature and flare count).</summary>
            public readonly float[] IrAd = new float[Bands * ChunkCells];

            /// <summary>0.22.5: Σ −ln(1 − det) of known enemy surface radars (Radar Stations, radar SAMs, warships; excludes aircraft).</summary>
            public readonly float[] DetLog = new float[Bands * ChunkCells];

            /// <summary>Aircraft layer (probability) per band.</summary>
            public readonly float[] Air = new float[Bands * ChunkCells];

            /// <summary>Aircraft layer being built (null until something is stamped in this cycle).</summary>
            public float[] AirNext;

            /// <summary>Something is in <see cref="Air"/> / was stamped into <see cref="AirNext"/>: the blend skips the chunk otherwise.</summary>
            internal bool HasAir;
            internal bool HasAirNext;

            /// <summary>0.22.9: airborne-radar detection layer (probability) per band.</summary>
            public readonly float[] AirDet = new float[Bands * ChunkCells];

            /// <summary>0.22.9: airborne-radar detection layer being built (null until something is stamped in this cycle).</summary>
            public float[] AirDetNext;

            internal bool HasAirDet;
            internal bool HasAirDetNext;

            public Chunk(int cx, int cz)
            {
                Cx = cx;
                Cz = cz;
            }
        }

        private readonly Dictionary<long, Chunk> _chunks = new Dictionary<long, Chunk>(64);
        private readonly List<Chunk> _list = new List<Chunk>(64);

        public RiskGrid(float cellSize, double originX = 0, double originZ = 0)
        {
            OriginX = originX;
            OriginZ = originZ;
            Reset(cellSize);
        }

        public double OriginX { get; }

        public double OriginZ { get; }

        public float CellSize { get; private set; }

        public int ChunkCount => _list.Count;

        public int CellCount => _list.Count * ChunkCells;

        public IReadOnlyList<Chunk> Chunks => _list;

        /// <summary>Bumped by every change visible to queries (stamp, unstamp, blend, reset): routes replan when it moves.</summary>
        public int Version { get; private set; }

        /// <summary>Bumped by <see cref="Reset"/>: work spread over frames starts again when it moves.</summary>
        public int Generation { get; private set; }

        /// <summary>True when the faction has at least one known surface radar stamped into <see cref="Chunk.DetLog"/> (gates RadarAd).</summary>
        public bool HasSurfaceRadars { get; set; }

        /// <summary>True when the faction has at least one known airborne radar stamped into <see cref="Chunk.AirDet"/> (gates RadarAd).</summary>
        public bool HasAirRadars { get; set; }

        /// <summary>Drops every cell and sets a new cell size (the caller restamps its threats).</summary>
        public void Reset(float cellSize)
        {
            CellSize = cellSize > 1f ? cellSize : 1f;
            Generation++;
            _chunks.Clear();
            _list.Clear();
            HasSurfaceRadars = false;
            HasAirRadars = false;
            Version++;
        }

        public int CellX(double x) => (int)Math.Floor((x - OriginX) / CellSize);

        public int CellZ(double z) => (int)Math.Floor((z - OriginZ) / CellSize);

        public double CenterX(int cx) => OriginX + (cx + 0.5) * CellSize;

        public double CenterZ(int cz) => OriginZ + (cz + 0.5) * CellSize;

        /// <summary>Adds <paramref name="logValue"/> (−ln(1 − p), negative to remove) to a cell's air-defence value.</summary>
        public void AddAd(int cx, int cz, int band, float logValue, bool radarAd = false, bool irAd = false)
        {
            Chunk c = Get(cx, cz, logValue > 0f);
            if (c == null)
            {
                return;
            }
            int i = Index(cx, cz, band);
            float v = c.Ad[i] + logValue;
            c.Ad[i] = logValue < 0f && v < AdEpsilon ? 0f : v; // only a removal snaps drift to zero; a tiny stamp is kept so it can be removed
            if (radarAd)
            {
                float rv = c.RadarAd[i] + logValue;
                c.RadarAd[i] = logValue < 0f && rv < AdEpsilon ? 0f : rv;
            }
            if (irAd)
            {
                float iv = c.IrAd[i] + logValue;
                c.IrAd[i] = logValue < 0f && iv < AdEpsilon ? 0f : iv;
            }
        }

        /// <summary>Adds <paramref name="logValue"/> (−ln(1 − det), negative to remove) to a cell's surface-radar Detection layer.</summary>
        public void AddDetection(int cx, int cz, int band, float logValue)
        {
            Chunk c = Get(cx, cz, logValue > 0f);
            if (c == null)
            {
                return;
            }
            int i = Index(cx, cz, band);
            float v = c.DetLog[i] + logValue;
            c.DetLog[i] = logValue < 0f && v < AdEpsilon ? 0f : v;
        }

        /// <summary>Unions <paramref name="p"/> into the aircraft layer being built.</summary>
        public void AddAirNext(int cx, int cz, int band, float p)
        {
            if (!(p > 0f))
            {
                return;
            }
            Chunk c = Get(cx, cz, true);
            if (c.AirNext == null)
            {
                c.AirNext = new float[Bands * ChunkCells];
            }
            c.HasAirNext = true;
            int i = Index(cx, cz, band);
            c.AirNext[i] = ThreatModel.Union(c.AirNext[i], p);
        }

        /// <summary>Unions airborne-radar detection <paramref name="det"/> into the airborne detection layer being built.</summary>
        public void AddAirDetNext(int cx, int cz, int band, float det)
        {
            if (!(det > 0f))
            {
                return;
            }
            Chunk c = Get(cx, cz, true);
            if (c.AirDetNext == null)
            {
                c.AirDetNext = new float[Bands * ChunkCells];
            }
            c.HasAirDetNext = true;
            int i = Index(cx, cz, band);
            c.AirDetNext[i] = ThreatModel.Union(c.AirDetNext[i], det);
        }

        /// <summary>
        /// Ends an aircraft cycle with asymmetric EMA: immediate attack when <c>next &gt;= old</c> (live aircraft project full
        /// threat/detection right away) and smooth memory decay <c>next · (1 − m) + old · m</c> when departing.
        /// Returns the number of cells touched.
        /// </summary>
        public int BlendAir(float memory, float airDetMemory = 0.35f)
        {
            float m = memory < 0f ? 0f : memory > 1f ? 1f : memory;
            float dm = airDetMemory < 0f ? 0f : airDetMemory > 1f ? 1f : airDetMemory;
            int touched = 0;
            for (int k = 0; k < _list.Count; k++)
            {
                Chunk c = _list[k];
                if (c.HasAir || c.HasAirNext)
                {
                    touched += Blend(c.Air, c.HasAirNext ? c.AirNext : null, m, out c.HasAir);
                    c.HasAirNext = false;
                }
                if (c.HasAirDet || c.HasAirDetNext)
                {
                    touched += Blend(c.AirDet, c.HasAirDetNext ? c.AirDetNext : null, dm, out c.HasAirDet);
                    c.HasAirDetNext = false;
                }
            }
            Version++;
            return touched;
        }

        private static int Blend(float[] layer, float[] next, float memory, out bool any)
        {
            int touched = 0;
            any = false;
            for (int i = 0; i < layer.Length; i++)
            {
                float n = next != null ? next[i] : 0f;
                float old = layer[i];
                if (n == 0f && old == 0f)
                {
                    continue;
                }
                float v = n >= old ? n : n * (1f - memory) + old * memory;
                if (v < AirEpsilon)
                {
                    v = 0f;
                }
                layer[i] = v;
                any |= v != 0f;
                touched++;
            }
            if (next != null)
            {
                Array.Clear(next, 0, next.Length);
            }
            return touched;
        }

        /// <summary>Marks a completed air-defence change (called by the stamper when a job finishes).</summary>
        public void Touch()
        {
            Version++;
        }

        public float AdLog(int cx, int cz, int band)
        {
            Chunk c = Get(cx, cz, false);
            return c == null ? 0f : c.Ad[Index(cx, cz, band)];
        }

        public float Air(int cx, int cz, int band)
        {
            Chunk c = Get(cx, cz, false);
            return c == null ? 0f : c.Air[Index(cx, cz, band)];
        }

        /// <summary>Combined surface + airborne radar detection probability in <c>[0, 1]</c> for cell (cx, cz) in <paramref name="band"/> (reference aircraft).</summary>
        public float Detection(int cx, int cz, int band)
        {
            Chunk c = Get(cx, cz, false);
            if (c == null)
            {
                return 0f;
            }
            int i = Index(cx, cz, band);
            float dl = c.DetLog[i];
            float surfDet = dl > AdEpsilon ? 1f - (float)Math.Exp(-dl) : 0f;
            float airDet = c.AirDet[i];
            return airDet > 0f ? ThreatModel.Union(surfDet, airDet) : surfDet;
        }

        /// <summary>Radar detection probability at global (x, z) in <paramref name="band"/> (O(1) grid lookup for non-stealth; O(1) early-out for stealth).</summary>
        public float DetectionAt(double x, double z, int band, RiskMask mask = null)
        {
            int cx = CellX(x);
            int cz = CellZ(z);
            float baseDet = Detection(cx, cz, band);
            if (mask == null || !mask.HasDetectionProfile || mask.AircraftRcs >= 0.90f)
            {
                return baseDet;
            }
            // Mathematical invariant: if a 1.0 m² target is undetected here, a stealth target (RCS < 0.90) is also undetected.
            if (baseDet <= 0f)
            {
                return 0f;
            }
            return mask.LiveDetectionAt(CenterX(cx), CenterZ(cz), band); // the cell centre, as Risk does
        }

        /// <summary>Raw air-defence + aircraft Engagement probability at global (x, z) in <paramref name="band"/> (without Detection gating).</summary>
        public float EngagementAt(double x, double z, int band, RiskMask mask = null)
        {
            int cx = CellX(x);
            int cz = CellZ(z);
            Chunk c = Get(cx, cz, false);
            if (c == null)
            {
                return 0f;
            }
            int i = Index(cx, cz, band);
            float ad = c.Ad[i];
            if (mask != null && mask.Active)
            {
                if (mask.HasStealth)
                {
                    float nonRadar = c.Ad[i] - c.RadarAd[i];
                    if (mask.Count > 0)
                    {
                        mask.AdLogInSplit(this, cx, cz, band, out float subAll, out float subRadar);
                        nonRadar -= subAll - subRadar;
                    }
                    if (nonRadar < AdEpsilon) nonRadar = 0f;
                    float stealthResolved = 0f;
                    // Mathematical invariant: c.RadarAd[i] is stamped at RefRcs = 1.0; stealth strictly shrinks radar reach.
                    float stealthRadar = c.RadarAd[i] > AdEpsilon ? mask.StealthRadarAdLogIn(this, cx, cz, band, out stealthResolved) : 0f;
                    ad = nonRadar + stealthRadar + stealthResolved;
                }
                else if (mask.Count > 0)
                {
                    ad = c.Ad[i] - mask.AdLogIn(this, cx, cz, band);
                }
                if (mask.HasIrScale && c.IrAd[i] > AdEpsilon)
                {
                    ad += c.IrAd[i] * (mask.IrScale - 1f);
                }
            }
            float air = mask != null && mask.IgnoreAir ? 0f : c.Air[i];
            if (air > 0f && mask != null && mask.RcsFactor < 0.95f)
            {
                air *= 0.25f + 0.75f * mask.RcsFactor;
            }
            return Combine(ad < AdEpsilon ? 0f : ad, air);
        }

        /// <summary>Kill probability in a cell: Detection-gated air defence ∪ aircraft layer (+ faint ambient Detection cue).</summary>
        public float Risk(int cx, int cz, int band)
        {
            Chunk c = Get(cx, cz, false);
            if (c == null)
            {
                return 0f;
            }
            int i = Index(cx, cz, band);
            float ad = c.Ad[i];
            float det = 0f;
            if (HasSurfaceRadars || HasAirRadars)
            {
                float surfDet = c.DetLog[i] > AdEpsilon ? 1f - (float)Math.Exp(-c.DetLog[i]) : 0f;
                float airDet = c.AirDet[i];
                det = airDet > 0f ? ThreatModel.Union(surfDet, airDet) : surfDet;
                if (c.RadarAd[i] > AdEpsilon)
                {
                    float gate = RadarDetection.MaskedRadarResidual + (1f - RadarDetection.MaskedRadarResidual) * det;
                    float nonRadar = ad - c.RadarAd[i];
                    if (nonRadar < AdEpsilon) nonRadar = 0f;
                    ad = nonRadar + c.RadarAd[i] * gate;
                }
            }
            float combined = Combine(ad < AdEpsilon ? 0f : ad, c.Air[i]);
            if (det > 0f && combined < RadarDetection.AmbientDetectionRisk * det)
            {
                combined = RadarDetection.AmbientDetectionRisk * det;
            }
            return combined;
        }

        public float RiskAt(double x, double z, int band)
        {
            return Risk(CellX(x), CellZ(z), band);
        }

        /// <summary>Kill probability in a cell with <paramref name="mask"/> (suppression, IgnoreAir, stealth RCS, IR scale, or live Detection).</summary>
        public float Risk(int cx, int cz, int band, RiskMask mask)
        {
            if (mask == null || !mask.Active)
            {
                return Risk(cx, cz, band);
            }
            Chunk c = Get(cx, cz, false);
            if (c == null)
            {
                return 0f;
            }
            int i = Index(cx, cz, band);
            float nonRadar = c.Ad[i] - c.RadarAd[i];
            if (nonRadar < AdEpsilon)
            {
                nonRadar = 0f;
            }
            float radarAd;
            float radarResolved = 0f; // IC2: already judged by the radar of the site itself
            if (mask.HasStealth)
            {
                // O(1) early-out: if RefRcs (1.0) has zero radar SAM coverage here, stealth (RcsFactor < 1.0) is guaranteed zero.
                radarAd = c.RadarAd[i] > AdEpsilon ? mask.StealthRadarAdLogIn(this, cx, cz, band, out radarResolved) : 0f;
                if (mask.Count > 0)
                {
                    mask.AdLogInSplit(this, cx, cz, band, out float subAll, out float subRadar);
                    nonRadar -= (subAll - subRadar);
                    if (nonRadar < AdEpsilon) nonRadar = 0f;
                }
            }
            else if (mask.Count > 0)
            {
                mask.AdLogInSplit(this, cx, cz, band, out float subAll, out float subRadar);
                nonRadar -= (subAll - subRadar);
                if (nonRadar < AdEpsilon) nonRadar = 0f;
                radarAd = c.RadarAd[i] - subRadar;
                if (radarAd < AdEpsilon) radarAd = 0f;
            }
            else
            {
                radarAd = c.RadarAd[i];
            }

            float det = 0f;
            bool detActive = HasSurfaceRadars || HasAirRadars || mask.HasDetectionProfile;
            if (detActive)
            {
                float surfDet = c.DetLog[i] > AdEpsilon ? 1f - (float)Math.Exp(-c.DetLog[i]) : 0f;
                float airDet = c.AirDet[i];
                float baseDet = airDet > 0f ? ThreatModel.Union(surfDet, airDet) : surfDet;
                if (mask.HasDetectionProfile && mask.AircraftRcs < 0.90f)
                {
                    // O(1) early-out: if undetected at RefRcs (1.0), guaranteed undetected at stealth RCS < 0.90.
                    det = baseDet > 0f ? mask.LiveDetectionAt(CenterX(cx), CenterZ(cz), band) : 0f;
                }
                else
                {
                    det = baseDet;
                }
                if (radarAd > AdEpsilon)
                {
                    float gate = RadarDetection.MaskedRadarResidual + (1f - RadarDetection.MaskedRadarResidual) * det;
                    radarAd *= gate;
                }
            }

            float ad = nonRadar + radarAd + radarResolved;
            if (mask.HasIrScale && c.IrAd[i] > AdEpsilon)
            {
                // O(1) IR-SAM risk scaling by this aircraft's IR signature and remaining flare count.
                ad += c.IrAd[i] * (mask.IrScale - 1f);
            }
            float air = mask.IgnoreAir ? 0f : c.Air[i];
            if (air > 0f && mask.RcsFactor < 0.95f)
            {
                // Stealth shrinks enemy BVR fighter detection/engagement reach while keeping close visual/IR air threats relevant.
                air *= 0.25f + 0.75f * mask.RcsFactor;
                if (detActive && det < 0.20f && mask.HasStealth)
                {
                    air *= 0.65f;
                }
            }
            float combined = Combine(ad < AdEpsilon ? 0f : ad, air);
            if (det > 0f)
            {
                float ambientDetRisk = mask.HasStealth && mask.StealthDetectionRisk > RadarDetection.AmbientDetectionRisk
                    ? mask.StealthDetectionRisk
                    : RadarDetection.AmbientDetectionRisk;
                if (combined < ambientDetRisk * det)
                {
                    combined = ambientDetRisk * det;
                }
            }
            return combined;
        }

        public float RiskAt(double x, double z, int band, RiskMask mask)
        {
            return Risk(CellX(x), CellZ(z), band, mask);
        }

        public static float Combine(float adLog, float air)
        {
            float ad = adLog > 0f ? 1f - (float)Math.Exp(-adLog) : 0f;
            return air > 0f ? ThreatModel.Union(ad, air) : ad;
        }

        /// <summary>Frees chunks with nothing in them. Returns the number freed.</summary>
        public int Compact()
        {
            int freed = 0;
            for (int k = _list.Count - 1; k >= 0; k--)
            {
                Chunk c = _list[k];
                if (c.HasAir || c.HasAirNext || c.HasAirDet || c.HasAirDetNext || !Empty(c.Ad) || !Empty(c.DetLog))
                {
                    continue;
                }
                int last = _list.Count - 1;
                _list[k] = _list[last];
                _list.RemoveAt(last);
                _chunks.Remove(Key(c.Cx, c.Cz));
                freed++;
            }
            return freed;
        }

        /// <summary>Global cell coordinates of index <paramref name="i"/> (0..255) in chunk <paramref name="c"/>.</summary>
        public static void CellOf(Chunk c, int i, out int cx, out int cz)
        {
            cx = (c.Cx << Shift) + (i & Mask);
            cz = (c.Cz << Shift) + (i >> Shift);
        }

        private static bool Empty(float[] a)
        {
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != 0f)
                {
                    return false;
                }
            }
            return true;
        }

        private static int Index(int cx, int cz, int band)
        {
            return band * ChunkCells + ((cz & Mask) << Shift) + (cx & Mask);
        }

        private static long Key(int chx, int chz) => ((long)chx << 32) | (uint)chz;

        private Chunk Get(int cx, int cz, bool create)
        {
            int chx = cx >> Shift; // arithmetic shift = floor division, also for negative cells
            int chz = cz >> Shift;
            long key = Key(chx, chz);
            if (_chunks.TryGetValue(key, out Chunk c))
            {
                return c;
            }
            if (!create)
            {
                return null;
            }
            c = new Chunk(chx, chz);
            _chunks.Add(key, c);
            _list.Add(c);
            return c;
        }
    }
}
