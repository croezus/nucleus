using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Nucleus.AI.Brain;
using Nucleus.AI.Terrain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;
using UnityEngine;

namespace Nucleus.AI.Risk
{
    /// <summary>
    /// ROADMAP phase 4: a risk map (ALR) per faction, server only.
    /// <list type="bullet">
    /// <item>Every <c>RebuildSeconds</c> each faction reads the enemy units it knows (the faction's vanilla tracking database,
    /// position = the vanilla <c>TrackingInfo.lastKnownPosition</c>).</item>
    /// <item>Air defence (<see cref="AirDefenceTypes"/>) is stamped incrementally: a site is restamped only when it appears,
    /// moves by half a cell or disappears.</item>
    /// <item>Known enemy aircraft with A-A weapons are stamped into a back buffer each cycle and blended with EMA memory; a track older
    /// than <c>AirTrackMaxAgeSeconds</c> is not stamped (<see cref="AirTrackPolicy"/>), so its zone fades.</item>
    /// <item>Stamping runs with a per-step cell budget (<c>CellsPerFrame</c>).</item>
    /// </list>
    /// Queries: <see cref="GridOf"/>, <see cref="RiskAt"/>; routes: <see cref="RiskRoutes"/>.
    /// </summary>
    internal static class RiskMap
    {
        internal sealed class AdThreat
        {
            public uint Id;
            public string Type;
            public string Faction;
            public double X;
            public double Z;
            public float SiteY;
            public bool Seen;
            public bool Synthetic;
            /// <summary>Known launchers of a <see cref="SamBattery"/>, 0 for other air defence.</summary>
            public int Launchers;
            /// <summary>A radar truck whose launchers are not known, only assumed.</summary>
            public bool Assumed;
            public bool Jammed;
            public double JammedUntil = double.NegativeInfinity;
            public readonly List<StampJob> Stamps = new List<StampJob>(2);
            /// <summary>The station class of each entry of <see cref="Stamps"/> (stations with no reach are not stamped, so not by station index).</summary>
            public readonly List<ThreatClass> StampClasses = new List<ThreatClass>(2);
            public AdStation[] Stations;
            /// <summary>What the site sees (null without a DEM); kept through jamming restamps.</summary>
            public SiteViewshed Viewshed;
        }

        internal sealed class RadarThreat
        {
            public uint Id;
            public SurfaceRadarSite Site;
            public bool Seen;
            public bool Jammed;
            public double JammedUntil = double.NegativeInfinity;
            public StampJob Stamp;
        }

        internal sealed class FactionMap
        {
            public FactionHQ Hq;
            public string Name;
            public RiskGrid Grid;
            public float CellSize;
            /// <summary>The configured cell size this map was built for (the actual one may have doubled for the cell budget).</summary>
            public float ConfigCell;
            public readonly RiskStamper AdStamper = new RiskStamper();
            public readonly RiskStamper AirStamper = new RiskStamper();
            public readonly Dictionary<uint, AdThreat> Ad = new Dictionary<uint, AdThreat>(32);
            /// <summary>0.20.7: active radar-guided SAM stamps for live per-aircraft RCS stealth queries.</summary>
            public readonly List<StampJob> RadarStamps = new List<StampJob>(16);
            /// <summary>0.22.5: known enemy surface radars (ground Radar Stations, radar SAMs, naval ships; excludes aircraft).</summary>
            public readonly Dictionary<uint, RadarThreat> SurfaceRadarMap = new Dictionary<uint, RadarThreat>(32);
            /// <summary>0.22.5: flat list of known enemy surface radars shared with per-bot <see cref="RiskMask"/> queries.</summary>
            public readonly List<SurfaceRadarSite> SurfaceRadars = new List<SurfaceRadarSite>(32);
            /// <summary>0.22.9: published list of known enemy airborne radars (AWACS, fighters) shared with per-bot <see cref="RiskMask"/> queries.</summary>
            public readonly List<SurfaceRadarSite> AirRadars = new List<SurfaceRadarSite>(16);
            /// <summary>0.22.9: back-buffer of airborne radars collected during the current cycle, published on BlendAir.</summary>
            public readonly List<SurfaceRadarSite> AirRadarsNext = new List<SurfaceRadarSite>(16);
            /// <summary>Reference AGL altitudes per band (shared with <see cref="RiskMask"/>).</summary>
            public readonly float[] BandRefAlt = RiskBands.Default.RefArray();
            /// <summary>0.22.9: situational baseline hazards scouted clear of enemy AD by friendly units.</summary>
            public readonly ScoutedClearTracker ScoutClear = new ScoutedClearTracker();
            /// <summary>Where the radar trucks without a known launcher stand (<see cref="ScoutClear"/> holds for that place).</summary>
            public readonly Dictionary<uint, XZ> LoneRadars = new Dictionary<uint, XZ>(8);
            /// <summary>Ids of the situational hazards; kept across rebuilds.</summary>
            public readonly HazardIds HazardIds = new HazardIds();
            public double NextCollect;
            public double NextJamSync;
            public bool AirBuilding;
            public int AircraftThreats;
            /// <summary>Known enemy aircraft left out of this cycle (weapons or radar) because their track is too old.</summary>
            public int StaleAircraft;
            public int Cycle;
            public int CycleFrames;
            public int CycleAdCells;
            public int CycleAirCells;
            public long CycleTicks;
            public long CycleMaxStepTicks;
            public float LastMaxStepMs;
            public double CycleWorkerMs;
            public bool CycleChangedAd;
            public float LastMs;
            public int LastFrames;
            public bool SyntheticAdded;
            /// <summary>Collection time of the last finished cycle (every stamp queued then is applied): the phase 5 director checks a request only once this is past its creation.</summary>
            public double BuiltAt = double.NegativeInfinity;
            public double CollectedAt = double.NegativeInfinity;
        }

        private static readonly List<FactionMap> Maps = new List<FactionMap>(4);
        private static readonly ViewshedWorker Viewsheds = new ViewshedWorker();
        private static int _budgetFrame = -1;
        private static long _frameTicks;
        private static int _firstMap;
        private static bool _viewshedFailed;
        private static readonly List<uint> Gone = new List<uint>(16);
        private static readonly Dictionary<long, ClusterBucket> GroundClusters = new Dictionary<long, ClusterBucket>(32);
        private static readonly List<BatteryUnit> BatteryUnits = new List<BatteryUnit>(16);
        private static readonly Dictionary<uint, BatteryPart> BatteryParts = new Dictionary<uint, BatteryPart>(16);
        private static readonly List<SamBattery> Batteries = new List<SamBattery>(8);
        private static bool _wasOn;
        private static double _nextDump;
        private static int _dumps;

        private struct BatteryPart
        {
            public Unit Unit;
            public GlobalPosition Pos;
        }

        private struct ClusterBucket
        {
            public int Count;
            public double SumX;
            public double SumZ;
        }

        public static IReadOnlyList<FactionMap> All => Maps;

        // ------------------------------------------------------------------ queries

        /// <summary>The faction's grid, or null (no map yet, map off).</summary>
        public static RiskGrid GridOf(FactionHQ hq)
        {
            FactionMap fm = Find(hq);
            return fm?.Grid;
        }

        public static FactionMap MapOf(FactionHQ hq) => Find(hq);

        public static float RiskAt(FactionHQ hq, GlobalPosition p, int band)
        {
            RiskGrid g = GridOf(hq);
            return g == null ? 0f : g.RiskAt(p.x, p.z, band);
        }

        /// <summary>
        /// Phase 5 threat suppression: adds to <paramref name="mask"/> the radar-guided SAM stamps (<see cref="ThreatClass.SamRadar"/>;
        /// IR SAMs and guns cannot be jammed or hit by an anti-radar missile) of every air-defence threat known to <paramref name="hq"/>
        /// whose reach comes within <paramref name="radius"/> of (<paramref name="x"/>, <paramref name="z"/>). Returns how many threats
        /// were added; <paramref name="mainId"/> / <paramref name="mainRange"/> are the longest-reaching of them (the one SEAD must outrange).
        /// <paramref name="onlyId"/> != 0 limits it to that threat.
        /// </summary>
        public static int AddSuppressible(FactionHQ hq, double x, double z, float radius, RiskMask mask, out uint mainId, out float mainRange, uint onlyId = 0)
        {
            mainId = 0;
            mainRange = 0f;
            FactionMap fm = Find(hq);
            if (fm == null)
            {
                return 0;
            }
            int n = 0;
            foreach (AdThreat t in fm.Ad.Values)
            {
                if (t.Synthetic || (onlyId != 0 && t.Id != onlyId))
                {
                    continue;
                }
                double dx = t.X - x;
                double dz = t.Z - z;
                double d = Math.Sqrt(dx * dx + dz * dz);
                bool added = false;
                float reach = 0f;
                for (int i = 0; i < t.Stamps.Count; i++)
                {
                    if (t.StampClasses[i] != ThreatClass.SamRadar || d - t.Stamps[i].MaxRange > radius)
                    {
                        continue;
                    }
                    mask?.Add(t.Stamps[i]);
                    added = true;
                    reach = Math.Max(reach, t.Stamps[i].MaxRange);
                }
                if (!added)
                {
                    continue;
                }
                n++;
                if (reach > mainRange)
                {
                    mainRange = reach;
                    mainId = t.Id;
                }
            }
            return n;
        }

        /// <summary>The known air-defence threat <paramref name="id"/> of <paramref name="hq"/>'s map, or null.</summary>
        public static AdThreat ThreatOf(FactionHQ hq, uint id)
        {
            FactionMap fm = Find(hq);
            return fm != null && fm.Ad.TryGetValue(id, out AdThreat t) ? t : null;
        }

        // ------------------------------------------------------------------ per FixedUpdate

        public static void Tick()
        {
            if (!RiskConfig.On || !Session.Started || !Net.NetRole.IsServer)
            {
                if (_wasOn)
                {
                    _wasOn = false;
                    Reset();
                    ModLog.Info(Subsystem.RiskMap, "Risk map off: grids cleared, routes back to vanilla.");
                }
                return;
            }
            _wasOn = true;
            long perf = Perf.Begin(Subsystem.RiskMap);
            try
            {
                double now = Time.timeSinceLevelLoad;
                SyncFactions(now);
                int budget = Math.Max(1, RiskConfig.CellsPerFrame.Value / Math.Max(1, Maps.Count));
                if (Time.frameCount != _budgetFrame)
                {
                    // One time budget per rendered frame for all factions: a slow frame runs several physics steps.
                    _budgetFrame = Time.frameCount;
                    _frameTicks = FrameBudgetTicks(RiskConfig.MaxMsPerFrame.Value);
                    _firstMap++;
                    RiskRoutes.TickPlans();
                }
                if (Viewsheds.Failed > 0 && !_viewshedFailed)
                {
                    _viewshedFailed = true;
                    ModLog.Warn(Subsystem.RiskMap, "A radar viewshed could not be computed: its line of sight is traced on the game thread.");
                }
                for (int i = 0; i < Maps.Count; i++)
                {
                    FactionMap fm = Maps[(i + _firstMap) % Maps.Count];
                    if (Math.Abs(fm.ConfigCell - RiskConfig.CellSize.Value) > 0.5f)
                    {
                        fm.ConfigCell = RiskConfig.CellSize.Value;
                        Rebuild(fm, fm.ConfigCell, now, "config");
                    }
                    if (now >= fm.NextCollect && !fm.AirBuilding)
                    {
                        Collect(fm, now);
                    }
                    if (now >= fm.NextJamSync)
                    {
                        fm.NextJamSync = now + 1.0;
                        SyncJammed(fm, now);
                    }
                    if (_frameTicks > 0)
                    {
                        long run = Stopwatch.GetTimestamp();
                        Run(fm, budget, run + _frameTicks);
                        _frameTicks -= Stopwatch.GetTimestamp() - run;
                    }
                }
            }
            finally
            {
                Perf.End(Subsystem.RiskMap, perf);
            }
            if (RiskConfig.DumpEverySeconds.Value > 0f && Time.timeSinceLevelLoad >= _nextDump)
            {
                // Dev dump: copying a large grid costs tens of ms in one frame; charged to Diagnostics, not to the map.
                _nextDump = Time.timeSinceLevelLoad + RiskConfig.DumpEverySeconds.Value;
                long dumpPerf = Perf.Begin(Subsystem.Diagnostics);
                try
                {
                    DumpAll("periodic");
                }
                finally
                {
                    Perf.End(Subsystem.Diagnostics, dumpPerf);
                }
            }
        }

        /// <summary>A per-frame time budget in stopwatch ticks; time acceleration packs more game time into a frame and gets as much more.</summary>
        internal static long FrameBudgetTicks(float ms) => (long)(ms * Math.Max(1f, Time.timeScale) * Stopwatch.Frequency / 1000.0);

        public static void Reset()
        {
            Maps.Clear();
            Viewsheds.Stop();
            RiskRoutes.ResetPlans();
            Gone.Clear();
            BatteryUnits.Clear();
            BatteryParts.Clear();
            Batteries.Clear();
            AirDefenceTypes.Reset();
            _nextDump = 0;
            _dumps = 0;
        }

        /// <summary>Called by <see cref="TerrainMap"/> once the DEM finishes loading or baking so SAM viewsheds restamp immediately.</summary>
        public static void OnTerrainReady()
        {
            if (!RiskConfig.On || Maps.Count == 0)
            {
                return;
            }
            Viewsheds.Clear(); // the old terrain
            double now = Time.timeSinceLevelLoad;
            for (int i = 0; i < Maps.Count; i++)
            {
                Rebuild(Maps[i], Maps[i].CellSize, now, "terrain_dem");
            }
        }

        /// <summary>CE4: other radar rules (<see cref="Pure.Compat.BalanceProfile"/>): stamps made with the old ones cannot be taken off again.</summary>
        public static void OnProfileChanged()
        {
            if (!RiskConfig.On || Maps.Count == 0)
            {
                return;
            }
            Viewsheds.Clear();
            double now = Time.timeSinceLevelLoad;
            for (int i = 0; i < Maps.Count; i++)
            {
                Rebuild(Maps[i], Maps[i].CellSize, now, "balance_profile");
            }
        }

        /// <summary>Hotkey / periodic: writes every faction's grid to a JSON file (formatted off the game thread).</summary>
        public static void DumpAll(string reason)
        {
            for (int i = 0; i < Maps.Count; i++)
            {
                RiskDump.Write(Maps[i], ++_dumps, reason);
            }
        }

        // ------------------------------------------------------------------ internals

        private static FactionMap Find(FactionHQ hq)
        {
            if (hq == null)
            {
                return null;
            }
            for (int i = 0; i < Maps.Count; i++)
            {
                if (ReferenceEquals(Maps[i].Hq, hq))
                {
                    return Maps[i];
                }
            }
            return null;
        }

        private static void SyncFactions(double now)
        {
            for (int i = Maps.Count - 1; i >= 0; i--)
            {
                if (Maps[i].Hq == null)
                {
                    Maps.RemoveAt(i); // the HQ object is gone (Unity null)
                }
            }
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
            {
                if (hq == null || Find(hq) != null)
                {
                    continue;
                }
                var fm = new FactionMap
                {
                    Hq = hq,
                    Name = hq.faction != null ? hq.faction.factionName : "none",
                    CellSize = RiskConfig.CellSize.Value,
                    ConfigCell = RiskConfig.CellSize.Value,
                    NextCollect = now + 1.0 + Maps.Count * 0.5 * RiskConfig.RebuildSeconds.Value / 2.0, // stagger factions
                };
                fm.Grid = new RiskGrid(fm.CellSize);
                fm.AirStamper.Finished = OnAirStamped;
                Maps.Add(fm);
                ModLog.Info(Subsystem.RiskMap, "Risk map for " + fm.Name + " started: cell " + F(fm.CellSize, "0") + " m, knowledge "
                    + RiskConfig.Knowledge.Value + ", bands AGL < " + F(RiskConfig.NapTop.Value, "0") + " / < " + F(RiskConfig.LowTop.Value, "0") + " / < " + F(RiskConfig.MaskTop.Value, "0")
                    + " / < " + F(RiskConfig.GeneralTop.Value, "0") + " m.");
            }
        }

        private static SiteViewshed Shed(FactionMap fm, TerrainGrid terrain, double x, float eyeY, double z, float range, bool earthCurvature)
        {
            return terrain != null && range > 250f ? Viewsheds.Request(terrain, fm.Grid, x, eyeY, z, range, earthCurvature) : null;
        }

        /// <summary>An aircraft's weapon viewshed serves one stamp; the ones of its radar stay with the published radar list.</summary>
        private static void OnAirStamped(StampJob job)
        {
            if (!job.AirDetection)
            {
                Viewsheds.Recycle(job.Viewshed);
            }
        }

        /// <summary>Drops every cell and restamps from scratch with a new cell size (config change, cell budget).</summary>
        private static void Rebuild(FactionMap fm, float cellSize, double now, string why)
        {
            ModLog.Info(Subsystem.RiskMap, "Risk map for " + fm.Name + ": cell " + F(fm.CellSize, "0") + " -> " + F(cellSize, "0") + " m (" + why + "), rebuilding.");
            fm.CellSize = cellSize;
            fm.Grid.Reset(cellSize);
            fm.AdStamper.Clear();
            fm.AirStamper.Clear();
            fm.AirBuilding = false;
            fm.Ad.Clear(); // every site is stamped again on the next collect
            fm.RadarStamps.Clear();
            fm.SurfaceRadarMap.Clear();
            fm.SurfaceRadars.Clear();
            fm.AirRadars.Clear();
            fm.AirRadarsNext.Clear();
            fm.ScoutClear.Clear();
            fm.LoneRadars.Clear();
            fm.SyntheticAdded = false;
            fm.NextCollect = now;
        }

        /// <summary>One cycle: read the known threats, queue air-defence changes and the aircraft layer.</summary>
        private static void Collect(FactionMap fm, double now)
        {
            fm.NextCollect = now + RiskConfig.RebuildSeconds.Value;
            fm.Cycle++;
            fm.CycleFrames = 0;
            fm.CollectedAt = now;
            fm.CycleAdCells = 0;
            fm.CycleAirCells = 0;
            fm.CycleTicks = 0;
            fm.CycleWorkerMs = Viewsheds.BusyMs;
            fm.CycleMaxStepTicks = 0;
            fm.CycleChangedAd = false;
            fm.AircraftThreats = 0;
            fm.StaleAircraft = 0;
            fm.AirRadarsNext.Clear();

            if (fm.Grid.CellCount > RiskConfig.MaxCells.Value)
            {
                Rebuild(fm, fm.CellSize * 2f, now, "cell budget " + fm.Grid.CellCount + " > " + RiskConfig.MaxCells.Value);
            }

            foreach (AdThreat t in fm.Ad.Values)
            {
                t.Seen = t.Synthetic;
            }
            foreach (RadarThreat rt in fm.SurfaceRadarMap.Values)
            {
                rt.Seen = false;
            }

            RiskBands bands = RiskConfig.Bands;
            for (int b = 0; b < RiskBands.Count; b++)
            {
                fm.BandRefAlt[b] = bands.Reference(b);
            }
            GroundClusters.Clear();
            BatteryUnits.Clear();
            BatteryParts.Clear();
            if (RiskConfig.Knowledge.Value == RiskKnowledge.Omniscient)
            {
                List<Unit> units = UnitRegistry.allUnits;
                for (int i = 0; i < units.Count; i++)
                {
                    Unit unit = units[i];
                    if (unit == null || unit.disabled || unit.NetworkHQ == null || unit.NetworkHQ == fm.Hq || unit is Missile)
                    {
                        continue;
                    }
                    GlobalPosition gp = unit.GlobalPosition();
                    Consider(fm, unit, gp, 0f, in bands);
                    if (!(unit is Aircraft))
                    {
                        AddGroundCluster(gp);
                    }
                }
            }
            else
            {
                // Shared faction-wide datalink (FactionHQ.trackingDatabase): every radar, aircraft, ship, and ground unit feeds here.
                foreach (KeyValuePair<PersistentID, TrackingInfo> pair in fm.Hq.trackingDatabase)
                {
                    TrackingInfo info = pair.Value;
                    if (info == null || !info.TryGetUnit(out Unit unit) || unit == null || unit.disabled || unit.NetworkHQ == null
                        || unit.NetworkHQ == fm.Hq || unit is Missile)
                    {
                        continue;
                    }
                    Consider(fm, unit, info.lastKnownPosition, (float)now - info.lastSpottedTime, in bands);
                    if (!(unit is Aircraft))
                    {
                        AddGroundCluster(info.lastKnownPosition);
                    }
                }
            }
            StampBatteries(fm, now, in bands);
            StampSituationalHazards(fm, now, in bands);

            if (RiskConfig.SyntheticThreats.Value > 0 && !fm.SyntheticAdded)
            {
                AddSynthetic(fm, in bands);
            }

            Gone.Clear();
            foreach (AdThreat t in fm.Ad.Values)
            {
                if (!t.Seen)
                {
                    Gone.Add(t.Id);
                }
            }
            for (int i = 0; i < Gone.Count; i++)
            {
                AdThreat t = fm.Ad[Gone[i]];
                Unstamp(fm, t);
                fm.Ad.Remove(t.Id);
                TraceThreat(fm, t, "remove", 0f);
            }

            // Reconcile surface radars (Detection layer).
            Gone.Clear();
            foreach (RadarThreat rt in fm.SurfaceRadarMap.Values)
            {
                if (!rt.Seen)
                {
                    Gone.Add(rt.Id);
                }
            }
            for (int i = 0; i < Gone.Count; i++)
            {
                RadarThreat rt = fm.SurfaceRadarMap[Gone[i]];
                if (rt.Stamp != null && !rt.Jammed)
                {
                    fm.AdStamper.Enqueue(rt.Stamp.Inverse());
                }
                fm.SurfaceRadarMap.Remove(rt.Id);
                fm.CycleChangedAd = true;
            }
            fm.SurfaceRadars.Clear();
            foreach (RadarThreat rt in fm.SurfaceRadarMap.Values)
            {
                if (!rt.Jammed)
                {
                    fm.SurfaceRadars.Add(rt.Site);
                }
            }
            fm.Grid.HasSurfaceRadars = fm.SurfaceRadars.Count > 0;
            LinkOwnRadars(fm);

            fm.AirBuilding = true; // blended when the air jobs are done (also with no aircraft: memory decays)
        }

        /// <summary>
        /// IC2: gives every radar SAM stamp the radar that guides its missiles (the same unit; for a battery its radar truck). After each
        /// collect and jamming restamp: a radar may become known, move or go after the stamp was made.
        /// </summary>
        private static void LinkOwnRadars(FactionMap fm)
        {
            foreach (AdThreat t in fm.Ad.Values)
            {
                SurfaceRadarSite own = fm.SurfaceRadarMap.TryGetValue(t.Id, out RadarThreat rt) ? rt.Site : default;
                for (int i = 0; i < t.Stamps.Count; i++)
                {
                    if (t.Stamps[i].RadarAd)
                    {
                        t.Stamps[i].OwnRadar = own;
                    }
                }
            }
        }

        private static void AddGroundCluster(GlobalPosition pos)
        {
            int cx = (int)Math.Floor(pos.x / 4000.0);
            int cz = (int)Math.Floor(pos.z / 4000.0);
            long key = ((long)cx << 32) ^ (uint)cz;
            GroundClusters.TryGetValue(key, out ClusterBucket b);
            b.Count++;
            b.SumX += pos.x;
            b.SumZ += pos.z;
            GroundClusters[key] = b;
        }

        /// <summary>
        /// 0.22.1 / 0.22.9: stamps terrain-occluded baseline situational hazard around active enemy airbases (Pk 0.30, 12-16 km)
        /// and dense enemy ground clusters (>= 4 known units, Pk 0.25, 6 km). Once a friendly aircraft visually/RWR-scouts the area
        /// and detects no enemy air defences, the baseline hazard is suppressed (<see cref="ScoutedClearTracker"/>) until AD is detected.
        /// </summary>
        private static void StampSituationalHazards(FactionMap fm, double now, in RiskBands bands)
        {
            bool scoutClear = RiskConfig.Knowledge.Value == RiskKnowledge.Picture
                && (RiskConfig.ScoutClearEnabled == null || RiskConfig.ScoutClearEnabled.Value);
            float scoutRange = RiskConfig.ScoutClearRangeMeters != null ? RiskConfig.ScoutClearRangeMeters.Value : 10000f;
            float scoutTtl = RiskConfig.ScoutClearTtlSeconds != null ? RiskConfig.ScoutClearTtlSeconds.Value : 0f;
            if (scoutClear)
            {
                fm.ScoutClear.Prune(now);
            }
            TerrainGrid terrain = TerrainMap.Grid;
            bool earthCurvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;

            foreach (KeyValuePair<string, Airbase> entry in FactionRegistry.airbaseLookup)
            {
                Airbase ab = entry.Value;
                if (ab == null || ab.disabled || ab.center == null || ab.CurrentHQ == null || ab.CurrentHQ == fm.Hq)
                {
                    continue;
                }
                GlobalPosition p = ab.center.GlobalPosition();
                uint id = fm.HazardIds.Airbase(entry.Key);
                if (scoutClear && UpdateScoutClear(fm, id, p.x, p.y, p.z, 6000.0, scoutRange, scoutTtl, now, terrain, earthCurvature))
                {
                    continue;
                }
                UpsertHazard(fm, id, "EnemyAirbase", p.x, p.y, p.z, 0.30f, 12000f, 16000f, 8000f, in bands);
            }
            foreach (KeyValuePair<long, ClusterBucket> kv in GroundClusters)
            {
                ClusterBucket b = kv.Value;
                if (b.Count < 4)
                {
                    continue;
                }
                double cx = b.SumX / b.Count;
                double cz = b.SumZ / b.Count;
                float cy = terrain != null ? terrain.SampleHeight(cx, cz) : 0f;
                uint cid = HazardIds.Cluster((int)(kv.Key >> 32), unchecked((int)kv.Key));
                if (scoutClear && UpdateScoutClear(fm, cid, cx, cy, cz, 4500.0, scoutRange, scoutTtl, now, terrain, earthCurvature))
                {
                    continue;
                }
                UpsertHazard(fm, cid, "EnemyCluster", cx, cy, cz, 0.25f, 6000f, 6000f, 0f, in bands);
            }
        }

        private static bool UpdateScoutClear(FactionMap fm, uint hazardId, double x, float y, double z,
            double adCheckRadius, float scoutRange, float scoutTtl, double now, TerrainGrid terrain, bool earthCurvature)
        {
            double adRadSq = adCheckRadius * adCheckRadius;
            foreach (AdThreat ad in fm.Ad.Values)
            {
                if (ad.Synthetic || ad.Assumed || !ad.Seen || HazardIds.IsHazard(ad.Id))
                {
                    continue;
                }
                double dx = ad.X - x;
                double dz = ad.Z - z;
                if (dx * dx + dz * dz <= adRadSq)
                {
                    fm.ScoutClear.Invalidate(hazardId);
                    return false;
                }
            }
            return ScoutArea(fm, hazardId, x, y, z, scoutRange, scoutTtl, now, terrain, earthCurvature);
        }

        /// <summary>A friendly aircraft sees the place now, undisturbed by missiles, or has seen it before.</summary>
        private static bool ScoutArea(FactionMap fm, uint hazardId, double x, float y, double z,
            float scoutRange, float scoutTtl, double now, TerrainGrid terrain, bool earthCurvature)
        {
            List<Aircraft> allAc = UnitRegistry.allAircraft;
            for (int i = 0; i < allAc.Count; i++)
            {
                Aircraft ac = allAc[i];
                if (ac == null || ac.disabled || ac.NetworkHQ != fm.Hq)
                {
                    continue;
                }
                GlobalPosition ap = ac.GlobalPosition();
                if (!ScoutedClearTracker.CanObserveArea(ap.x, ap.y, ap.z, x, y, z, scoutRange, terrain, earthCurvature))
                {
                    continue;
                }
                BotState bot = BotRegistry.Get(ac);
                if (bot != null && bot.Tactics.Threats.Count > 0)
                {
                    continue; // under active missile threat while scouting — do not declare clear
                }
                fm.ScoutClear.MarkClear(hazardId, now, scoutTtl);
                return true;
            }
            return fm.ScoutClear.IsCleared(hazardId, now);
        }

        private static void UpsertHazard(FactionMap fm, uint id, string type, double x, float siteY, double z,
            float pk, float rTerrain, float rGeneral, float rVeryHigh, in RiskBands bands)
        {
            if (fm.Ad.TryGetValue(id, out AdThreat existing))
            {
                existing.Seen = true;
                double dx = x - existing.X;
                double dz = z - existing.Z;
                if (dx * dx + dz * dz <= fm.CellSize * fm.CellSize)
                {
                    return;
                }
                Unstamp(fm, existing);
            }
            TerrainGrid terrain = TerrainMap.Grid;
            float[] bandRefAlt = terrain != null ? bands.RefArray() : null;
            bool earthCurvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
            float effSiteY = terrain != null ? Math.Max(siteY, terrain.SampleHeight(x, z)) : siteY;
            var job = new StampJob
            {
                X = x,
                Z = z,
                PkMax = pk,
                FullFraction = 0.5f,
                Terrain = terrain,
                SiteY = effSiteY,
                BandRefAlt = bandRefAlt,
                EarthCurvature = earthCurvature,
            };
            job.BandRange[RiskBands.Nap] = rTerrain;
            job.BandRange[RiskBands.Low] = rTerrain;
            job.BandRange[RiskBands.Mask] = rTerrain;
            job.BandRange[RiskBands.General] = rGeneral;
            job.BandRange[RiskBands.VeryHigh] = rVeryHigh;
            job.Viewshed = Shed(fm, terrain, x, effSiteY + 15f, z, job.MaxRange, earthCurvature);
            var t = new AdThreat
            {
                Id = id,
                Type = type,
                X = x,
                Z = z,
                SiteY = effSiteY,
                Seen = true,
            };
            t.Stamps.Add(job);
            t.StampClasses.Add(ThreatClass.Gun);
            fm.Ad[id] = t;
            fm.AdStamper.Enqueue(job);
            fm.CycleChangedAd = true;
        }

        /// <summary>TU1: a gun turret on an aircraft counts like an anti-aircraft gun, on top of <paramref name="aircraftJob"/>, in the low bands it reaches.</summary>
        private static void StampTurret(FactionMap fm, Aircraft aircraft, StampJob aircraftJob, in RiskBands bands)
        {
            if (!BrainConfig.TurretDefence.Value)
            {
                return;
            }
            AirLoadout load = AirLoadouts.Get(aircraft, Time.timeSinceLevelLoad);
            if (load.TurretStation == null || load.TurretStation.Ammo <= 0)
            {
                return;
            }
            var job = new StampJob
            {
                X = aircraftJob.X,
                Z = aircraftJob.Z,
                PkMax = RiskConfig.PkGun.Value,
                FullFraction = ThreatModel.CoreFractionOf(ThreatClass.Gun, RiskConfig.FullFraction.Value),
                FalloffExp = ThreatModel.FalloffOf(ThreatClass.Gun),
                Air = true,
                Terrain = aircraftJob.Terrain,
                SiteY = aircraftJob.SiteY,
                BandRefAlt = aircraftJob.BandRefAlt,
                EarthCurvature = aircraftJob.EarthCurvature,
                Viewshed = aircraftJob.Viewshed, // wider than the reach of the gun
            };
            for (int b = 0; b < RiskBands.Count; b++)
            {
                job.BandRange[b] = TurretThreat.BandRange(load.TurretGun.Range, bands.Reference(b));
            }
            fm.AirStamper.Enqueue(job);
        }

        private static void Consider(FactionMap fm, Unit unit, GlobalPosition pos, float trackAge, in RiskBands bands)
        {
            if (unit is Aircraft aircraft)
            {
                TerrainGrid terrain = TerrainMap.Grid;
                bool earthCurvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
                float[] bandRefAlt = terrain != null ? bands.RefArray() : null;

                float maxAge = RiskConfig.AirTrackMaxAge.Value;
                bool stale = false;
                float reach = AirDefenceTypes.AircraftReach(aircraft);
                if (reach > 0f && !AirTrackPolicy.IsCurrent(trackAge, maxAge))
                {
                    stale = true;
                }
                else if (reach > 0f)
                {
                    float effY = terrain != null ? Math.Max(pos.y, terrain.SampleHeight(pos.x, pos.z) + 15f) : pos.y;
                    var job = new StampJob
                    {
                        X = pos.x,
                        Z = pos.z,
                        PkMax = RiskConfig.PkAircraft.Value,
                        FullFraction = RiskConfig.FullFraction.Value,
                        Air = true,
                        Terrain = terrain,
                        SiteY = effY,
                        BandRefAlt = bandRefAlt,
                        EarthCurvature = earthCurvature,
                    };
                    float extra = RiskConfig.AirExtraRange.Value;
                    for (int b = 0; b < RiskBands.Count; b++)
                    {
                        job.BandRange[b] = ThreatModel.AircraftBandRange(reach, extra, b);
                    }
                    job.Viewshed = Shed(fm, terrain, job.X, effY, job.Z, job.MaxRange, earthCurvature);
                    fm.AirStamper.Enqueue(job);
                    fm.AircraftThreats++;
                    StampTurret(fm, aircraft, job, in bands);
                }

                if ((RiskConfig.AirborneRadars == null || RiskConfig.AirborneRadars.Value)
                    && AirDefenceTypes.TryReadAirRadar(aircraft, pos, out SurfaceRadarSite airRadar))
                {
                    bool allRound = airRadar.DetectionScale >= 1f;
                    if (!AirTrackPolicy.IsCurrent(trackAge, AirTrackPolicy.RadarMaxAge(allRound, maxAge, RiskConfig.AwacsTrackMaxAge.Value)))
                    {
                        fm.StaleAircraft++;
                        return;
                    }
                    float effRadarY = terrain != null ? Math.Max(airRadar.Y, terrain.SampleHeight(airRadar.X, airRadar.Z) + 15f) : airRadar.Y;
                    float stampRange = Math.Min(airRadar.MaxRange * 1.4f, 120000f);
                    var resolved = new SurfaceRadarSite(
                        airRadar.Id, airRadar.X, effRadarY, airRadar.Z,
                        airRadar.MaxRange, airRadar.MaxSignal, airRadar.MinSignal, airRadar.ClutterFactor,
                        airRadar.Name, airRadar.DetectionScale,
                        Shed(fm, terrain, airRadar.X, effRadarY, airRadar.Z, stampRange, earthCurvature));
                    fm.AirRadarsNext.Add(resolved);
                    var detJob = new StampJob
                    {
                        X = resolved.X,
                        Z = resolved.Z,
                        Air = true,
                        AirDetection = true,
                        RadarSite = resolved,
                        Terrain = terrain,
                        SiteY = resolved.Y,
                        BandRefAlt = bands.RefArray(),
                        EarthCurvature = earthCurvature,
                        Viewshed = resolved.Viewshed,
                    };
                    for (int b = 0; b < RiskBands.Count; b++)
                    {
                        detJob.BandRange[b] = stampRange;
                    }
                    fm.AirStamper.Enqueue(detJob);
                }
                if (stale)
                {
                    fm.StaleAircraft++;
                }
                return;
            }
            if (AddBatteryUnit(fm, unit, pos))
            {
                return;
            }
            if (AirDefenceTypes.TryReadSurfaceRadar(unit, pos, out SurfaceRadarSite radarSite))
            {
                UpsertSurfaceRadar(fm, in radarSite);
            }
            AdStation[] stations = AirDefenceTypes.Of(unit);
            if (stations.Length == 0)
            {
                return;
            }
            UpsertAd(fm, unit, pos, stations, 0, false, in bands);
        }

        /// <summary>Stamps the known air-defence unit, or its new position. <paramref name="launchers"/> / <paramref name="assumed"/>: of a <see cref="SamBattery"/>.</summary>
        private static void UpsertAd(FactionMap fm, Unit unit, GlobalPosition pos, AdStation[] stations, int launchers, bool assumed, in RiskBands bands)
        {
            uint id = unit.persistentID.Id;
            if (fm.Ad.TryGetValue(id, out AdThreat t))
            {
                t.Seen = true;
                bool found = t.Launchers != launchers;
                t.Launchers = launchers;
                t.Assumed = assumed;
                double dx = pos.x - t.X;
                double dz = pos.z - t.Z;
                double moved = Math.Sqrt(dx * dx + dz * dz);
                if (moved <= fm.CellSize * 0.5 && SameReach(t.Stations, stations))
                {
                    if (found)
                    {
                        TraceThreat(fm, t, "launchers", 0f);
                    }
                    return;
                }
                Unstamp(fm, t);
                Stamp(fm, t, pos.x, pos.z, pos.y, stations, in bands);
                TraceThreat(fm, t, "move", (float)moved);
                return;
            }
            t = new AdThreat
            {
                Id = id,
                Type = unit.definition != null ? unit.definition.unitName : unit.name,
                Faction = unit.NetworkHQ != null && unit.NetworkHQ.faction != null ? unit.NetworkHQ.faction.factionName : "none",
                Seen = true,
                Launchers = launchers,
                Assumed = assumed,
            };
            fm.Ad.Add(id, t);
            Stamp(fm, t, pos.x, pos.z, pos.y, stations, in bands);
            TraceThreat(fm, t, "add", 0f);
        }

        /// <summary>The same weapons: a site changes between the assumed launcher and the known one without a new stamp.</summary>
        private static bool SameReach(AdStation[] a, AdStation[] b)
        {
            if (ReferenceEquals(a, b))
            {
                return true;
            }
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i].Class != b[i].Class || a[i].Range != b[i].Range || a[i].MinAltitude != b[i].MinAltitude
                    || a[i].MaxAltitude != b[i].MaxAltitude)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Remembers a radar truck or a launcher without a radar for <see cref="StampBatteries"/>. False = another kind of unit.</summary>
        private static bool AddBatteryUnit(FactionMap fm, Unit unit, GlobalPosition pos)
        {
            bool truck = false;
            if (AirDefenceTypes.IsRadarTruck(unit) && AirDefenceTypes.TryReadSurfaceRadar(unit, pos, out SurfaceRadarSite radar))
            {
                UpsertSurfaceRadar(fm, in radar);
                truck = true;
            }
            else if (!AirDefenceTypes.IsRadarlessLauncher(unit))
            {
                return false;
            }
            uint id = unit.persistentID.Id;
            BatteryUnits.Add(new BatteryUnit(id, pos.x, pos.z, truck));
            BatteryParts[id] = new BatteryPart { Unit = unit, Pos = pos };
            return true;
        }

        /// <summary>
        /// SL1: a StratoLance site is one threat, not one per launcher. It stands on its radar truck, whose radar guides the launchers
        /// within 300 m: the truck carries the radar coverage and the reach of the launchers' missile. A truck with no known launcher is
        /// assumed to have some until a friendly aircraft has looked at the place.
        /// </summary>
        private static void StampBatteries(FactionMap fm, double now, in RiskBands bands)
        {
            SamBattery.Group(BatteryUnits, Batteries);
            for (int i = 0; i < Batteries.Count; i++)
            {
                SamBattery site = Batteries[i];
                BatteryPart anchor = BatteryParts[site.Anchor.Id];
                // Without a known truck this is the radar the launcher is linked to, or none.
                if (!site.Anchor.IsRadar && AirDefenceTypes.TryReadSurfaceRadar(anchor.Unit, anchor.Pos, out SurfaceRadarSite radar))
                {
                    UpsertSurfaceRadar(fm, in radar);
                }
                if (!site.HasZone(site.Assumed && ScoutedEmpty(fm, site, anchor.Pos, now)))
                {
                    continue;
                }
                if (!site.Assumed)
                {
                    fm.ScoutClear.Invalidate(site.Anchor.Id);
                }
                AdStation[] stations = site.Assumed
                    ? AirDefenceTypes.ExternalRadarStations()
                    : AirDefenceTypes.Of(BatteryParts[site.FirstLauncher].Unit);
                if (stations.Length > 0)
                {
                    UpsertAd(fm, anchor.Unit, anchor.Pos, stations, site.Launchers, site.Assumed, in bands);
                }
            }
            BatteryUnits.Clear();
            BatteryParts.Clear();
            Batteries.Clear();
        }

        /// <summary>The own side has looked at a lone radar truck and found no launcher. Counts for the place, not for the truck's next one.</summary>
        private static bool ScoutedEmpty(FactionMap fm, SamBattery site, GlobalPosition pos, double now)
        {
            if (RiskConfig.Knowledge.Value == RiskKnowledge.Omniscient)
            {
                return true; // every launcher is known
            }
            if (RiskConfig.ScoutClearEnabled != null && !RiskConfig.ScoutClearEnabled.Value)
            {
                return false;
            }
            uint id = site.Anchor.Id;
            if (fm.LoneRadars.TryGetValue(id, out XZ at) && XZ.Distance(at, new XZ(pos.x, pos.z)) > SamBattery.LinkRadius)
            {
                fm.ScoutClear.Invalidate(id);
                fm.LoneRadars.Remove(id);
            }
            if (!fm.LoneRadars.ContainsKey(id))
            {
                fm.LoneRadars[id] = new XZ(pos.x, pos.z);
            }
            float range = RiskConfig.ScoutClearRangeMeters != null ? RiskConfig.ScoutClearRangeMeters.Value : 10000f;
            float ttl = RiskConfig.ScoutClearTtlSeconds != null ? RiskConfig.ScoutClearTtlSeconds.Value : 0f;
            bool earthCurvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
            return ScoutArea(fm, id, pos.x, pos.y, pos.z, range, ttl, now, TerrainMap.Grid, earthCurvature);
        }

        private const int LosSectors = 36;
        private const int LosSteps = 5;

        private static void Stamp(FactionMap fm, AdThreat t, double x, double z, float siteY, AdStation[] stations, in RiskBands bands)
        {
            t.X = x;
            t.Z = z;
            t.SiteY = siteY;
            t.Stations = stations;
            t.Stamps.Clear();
            t.StampClasses.Clear();

            TerrainGrid terrain = TerrainMap.Grid;
            float[] bandRefAlt = terrain != null ? bands.RefArray() : null;
            bool earthCurvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
            float effSiteY = terrain != null ? Math.Max(siteY, terrain.SampleHeight(x, z)) : siteY;
            float jammedFactor = RiskConfig.JammedRiskFactor != null ? RiskConfig.JammedRiskFactor.Value : 0.10f;

            float maxLow = 0f;
            for (int i = 0; i < stations.Length; i++)
            {
                AdStation st = stations[i];
                float lowR = ThreatModel.BandRange(st.Range, st.MinAltitude, st.MaxAltitude, bands.Reference(RiskBands.Low), st.Class);
                if (lowR > maxLow)
                {
                    maxLow = lowR;
                }
            }
            float[] lowSectors = terrain == null && maxLow > 2500f ? ComputeLowTerrainSectors(x, siteY, z, maxLow, bands.LowRef) : null;

            for (int i = 0; i < stations.Length; i++)
            {
                AdStation st = stations[i];
                bool isRadarSam = st.Class == ThreatClass.SamRadar;
                float pkMax = RiskConfig.PkOf(st.Class);
                if (isRadarSam && t.Jammed)
                {
                    pkMax *= jammedFactor;
                }
                if (pkMax <= 0.001f)
                {
                    continue;
                }
                var job = new StampJob
                {
                    X = x,
                    Z = z,
                    PkMax = pkMax,
                    FullFraction = ThreatModel.CoreFractionOf(st.Class, RiskConfig.FullFraction.Value),
                    FalloffExp = ThreatModel.FalloffOf(st.Class),
                    RadarAd = isRadarSam,
                    LongRange = isRadarSam && st.Range >= ThreatModel.LongRangeSam,
                    IrAd = st.Class == ThreatClass.SamIr,
                    LowSectorRange = isRadarSam ? null : lowSectors,
                    Terrain = terrain,
                    SiteY = effSiteY,
                    BandRefAlt = bandRefAlt,
                    EarthCurvature = earthCurvature,
                    // 0.22.9: apply DEM terrain LOS occlusion to radar SAM engagement stamps when RadarSamOwnTerrainLos is enabled.
                    SkipOwnTerrainLos = isRadarSam && !(RiskConfig.RadarSamOwnTerrainLos == null || RiskConfig.RadarSamOwnTerrainLos.Value),
                };
                for (int b = 0; b < RiskBands.Count; b++)
                {
                    job.BandRange[b] = ThreatModel.BandRange(st.Range, st.MinAltitude, st.MaxAltitude, bands.Reference(b), st.Class);
                }
                if (job.MaxRange <= 0f || job.PkMax <= 0f)
                {
                    continue;
                }
                t.Stamps.Add(job);
                t.StampClasses.Add(st.Class);
                if (job.RadarAd)
                {
                    fm.RadarStamps.Add(job);
                }
                fm.AdStamper.Enqueue(job);
            }
            // One viewshed for all stations of the site.
            float reach = 0f;
            for (int i = 0; i < t.Stamps.Count; i++)
            {
                reach = Math.Max(reach, t.Stamps[i].MaxRange);
            }
            t.Viewshed = Shed(fm, terrain, x, effSiteY + 15f, z, reach, earthCurvature);
            for (int i = 0; i < t.Stamps.Count; i++)
            {
                t.Stamps[i].Viewshed = t.Viewshed;
            }
            fm.CycleChangedAd = true;
        }

        /// <summary>
        /// 1 Hz check of live <see cref="Radar.IsJammed"/> across tracked enemy SAMs and surface radars.
        /// Reduces jammed radar SAM engagement risk by <see cref="RiskConfig.JammedRiskFactor"/> and suppresses jammed
        /// surface-radar detection stamps immediately, then notifies <see cref="AI.Director.FactionDirector"/> so blocked
        /// strikes unlock and launch.
        /// </summary>
        private static void SyncJammed(FactionMap fm, double now)
        {
            float jammedFactor = RiskConfig.JammedRiskFactor != null ? RiskConfig.JammedRiskFactor.Value : 0.10f;
            float grace = RiskConfig.JammedGraceSeconds != null ? RiskConfig.JammedGraceSeconds.Value : 3.0f;
            RiskBands bands = RiskConfig.Bands;
            bool restamped = false;

            foreach (AdThreat t in fm.Ad.Values)
            {
                if (t.Synthetic || t.Stations == null || !HasRadarSamStation(t.Stations))
                {
                    continue;
                }
                UnitRegistry.TryGetUnit(new PersistentID { Id = t.Id }, out Unit u);
                bool liveJammed = IsUnitRadarJammed(u);
                if (liveJammed)
                {
                    t.JammedUntil = now + grace;
                }
                bool effJammed = liveJammed || now < t.JammedUntil;
                if (effJammed == t.Jammed)
                {
                    continue;
                }
                t.Jammed = effJammed;
                RestampRadarSamStations(fm, t, effJammed ? jammedFactor : 1f, in bands);
                restamped = true;
                TraceThreat(fm, t, effJammed ? "jammed" : "unjammed", effJammed ? jammedFactor : 1f);
                if (effJammed)
                {
                    AI.Director.FactionDirector.OnThreatJammed(fm.Hq, t.Id, t.X, t.Z);
                }
            }

            if (restamped)
            {
                LinkOwnRadars(fm);
            }

            bool radarListDirty = false;
            foreach (RadarThreat rt in fm.SurfaceRadarMap.Values)
            {
                UnitRegistry.TryGetUnit(new PersistentID { Id = rt.Id }, out Unit u);
                bool liveJammed = IsUnitRadarJammed(u);
                if (liveJammed)
                {
                    rt.JammedUntil = now + grace;
                }
                bool effJammed = liveJammed || now < rt.JammedUntil;
                if (effJammed == rt.Jammed)
                {
                    continue;
                }
                rt.Jammed = effJammed;
                if (rt.Stamp != null)
                {
                    if (effJammed)
                    {
                        fm.AdStamper.Enqueue(rt.Stamp.Inverse());
                    }
                    else
                    {
                        rt.Stamp = rt.Stamp.Copy(); // the old job is finished: queued again it would stamp nothing
                        fm.AdStamper.Enqueue(rt.Stamp);
                    }
                }
                fm.CycleChangedAd = true;
                radarListDirty = true;
            }
            if (radarListDirty)
            {
                fm.SurfaceRadars.Clear();
                foreach (RadarThreat rt in fm.SurfaceRadarMap.Values)
                {
                    if (!rt.Jammed)
                    {
                        fm.SurfaceRadars.Add(rt.Site);
                    }
                }
                fm.Grid.HasSurfaceRadars = fm.SurfaceRadars.Count > 0;
            }
        }

        private static bool IsUnitRadarJammed(Unit u)
        {
            return u != null && !u.disabled && u.radar is Radar r && r.IsJammed();
        }

        private static bool HasRadarSamStation(AdStation[] stations)
        {
            for (int i = 0; i < stations.Length; i++)
            {
                if (stations[i].Class == ThreatClass.SamRadar)
                {
                    return true;
                }
            }
            return false;
        }

        private static void RestampRadarSamStations(FactionMap fm, AdThreat t, float pkScale, in RiskBands bands)
        {
            for (int i = t.Stamps.Count - 1; i >= 0; i--)
            {
                if (t.StampClasses[i] != ThreatClass.SamRadar)
                {
                    continue;
                }
                StampJob old = t.Stamps[i];
                fm.RadarStamps.Remove(old);
                fm.AdStamper.Enqueue(old.Inverse());
                t.Stamps.RemoveAt(i);
                t.StampClasses.RemoveAt(i);
            }

            if (pkScale > 0.001f && t.Stations != null)
            {
                TerrainGrid terrain = TerrainMap.Grid;
                float[] bandRefAlt = terrain != null ? bands.RefArray() : null;
                bool earthCurvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
                float effSiteY = terrain != null ? Math.Max(t.SiteY, terrain.SampleHeight(t.X, t.Z)) : t.SiteY;

                for (int i = 0; i < t.Stations.Length; i++)
                {
                    AdStation st = t.Stations[i];
                    if (st.Class != ThreatClass.SamRadar)
                    {
                        continue;
                    }
                    float pkMax = RiskConfig.PkOf(st.Class) * pkScale;
                    if (pkMax <= 0.001f)
                    {
                        continue;
                    }
                    var job = new StampJob
                    {
                        X = t.X,
                        Z = t.Z,
                        PkMax = pkMax,
                        FullFraction = ThreatModel.CoreFractionOf(st.Class, RiskConfig.FullFraction.Value),
                        FalloffExp = ThreatModel.FalloffOf(st.Class),
                        RadarAd = true,
                        LongRange = st.Range >= ThreatModel.LongRangeSam,
                        IrAd = false,
                        Terrain = terrain,
                        SiteY = effSiteY,
                        BandRefAlt = bandRefAlt,
                        Viewshed = t.Viewshed,
                        EarthCurvature = earthCurvature,
                        SkipOwnTerrainLos = !(RiskConfig.RadarSamOwnTerrainLos == null || RiskConfig.RadarSamOwnTerrainLos.Value),
                    };
                    for (int b = 0; b < RiskBands.Count; b++)
                    {
                        job.BandRange[b] = ThreatModel.BandRange(st.Range, st.MinAltitude, st.MaxAltitude, bands.Reference(b), st.Class);
                    }
                    if (job.MaxRange <= 0f)
                    {
                        continue;
                    }
                    t.Stamps.Add(job);
                    t.StampClasses.Add(st.Class);
                    fm.RadarStamps.Add(job);
                    fm.AdStamper.Enqueue(job);
                }
            }
            fm.CycleChangedAd = true;
        }

        /// <summary>
        /// 0.20.6: casts 36 radial rays once per SAM site to carve real mountain / ridge terrain shadows into the Low band.
        /// </summary>
        private static float[] ComputeLowTerrainSectors(double gx, float gy, double gz, float maxRange, float refAlt)
        {
            var sectors = new float[LosSectors];
            Vector3 origin = new GlobalPosition((float)gx, gy + 15f, (float)gz).ToLocalPosition();
            for (int s = 0; s < LosSectors; s++)
            {
                float ang = (s + 0.5f) * (Mathf.PI * 2f / LosSectors);
                float cos = Mathf.Cos(ang);
                float sin = Mathf.Sin(ang);
                float clearDist = maxRange;
                for (int step = 1; step <= LosSteps; step++)
                {
                    float dist = maxRange * step / LosSteps;
                    float sx = (float)(gx + cos * dist);
                    float sz = (float)(gz + sin * dist);
                    // Sample target ground elevation so fallback LOS rays stay at refAlt AGL over elevated plateaus
                    // instead of going underground when terrain rises above the SAM site's elevation.
                    Vector3 seaSample = new GlobalPosition(sx, 0f, sz).ToLocalPosition();
                    float groundLocalY = seaSample.y;
                    if (Physics.Raycast(new Vector3(seaSample.x, seaSample.y + 6000f, seaSample.z), Vector3.down, out RaycastHit groundHit, 6000f, PhysicsLayers.StaticsMask))
                    {
                        groundLocalY = Mathf.Max(seaSample.y, groundHit.point.y);
                    }
                    Vector3 sample = new Vector3(seaSample.x, groundLocalY + refAlt, seaSample.z);
                    if (Physics.Linecast(origin, sample, out RaycastHit hit, PhysicsLayers.StaticsMask))
                    {
                        float hitDist = Vector3.Distance(origin, hit.point);
                        clearDist = Mathf.Max(1500f, hitDist);
                        break;
                    }
                }
                sectors[s] = clearDist;
            }
            return sectors;
        }

        private static void UpsertSurfaceRadar(FactionMap fm, in SurfaceRadarSite site)
        {
            TerrainGrid terrain = TerrainMap.Grid;
            float effY = terrain != null ? Math.Max(site.Y, terrain.SampleHeight(site.X, site.Z) + 12f) : site.Y;
            if (fm.SurfaceRadarMap.TryGetValue(site.Id, out RadarThreat existing))
            {
                existing.Seen = true;
                double dx = site.X - existing.Site.X;
                double dz = site.Z - existing.Site.Z;
                if (dx * dx + dz * dz <= fm.CellSize * fm.CellSize * 0.25 && Math.Abs(site.MaxRange - existing.Site.MaxRange) < 50f)
                {
                    return;
                }
                if (existing.Stamp != null && !existing.Jammed)
                {
                    fm.AdStamper.Enqueue(existing.Stamp.Inverse());
                }
            }
            else
            {
                existing = new RadarThreat { Id = site.Id };
                fm.SurfaceRadarMap[site.Id] = existing;
            }

            existing.Seen = true;
            float stampRange = Math.Min(site.MaxRange * 1.4f, 120000f);
            bool earthCurvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
            var resolved = new SurfaceRadarSite(
                site.Id, site.X, effY, site.Z,
                site.MaxRange, site.MaxSignal, site.MinSignal, site.ClutterFactor, site.Name,
                viewshed: Shed(fm, terrain, site.X, effY, site.Z, stampRange, earthCurvature));
            existing.Site = resolved;
            var job = new StampJob
            {
                X = resolved.X,
                Z = resolved.Z,
                DetectionOnly = true,
                RadarSite = resolved,
                Terrain = terrain,
                SiteY = resolved.Y,
                BandRefAlt = (float[])fm.BandRefAlt.Clone(),
                EarthCurvature = earthCurvature,
                Viewshed = resolved.Viewshed,
            };
            for (int b = 0; b < RiskBands.Count; b++)
            {
                job.BandRange[b] = stampRange;
            }
            existing.Stamp = job;
            if (!existing.Jammed)
            {
                fm.AdStamper.Enqueue(job);
                fm.CycleChangedAd = true;
            }
        }

        private static void Unstamp(FactionMap fm, AdThreat t)
        {
            for (int i = 0; i < t.Stamps.Count; i++)
            {
                if (t.Stamps[i].RadarAd)
                {
                    fm.RadarStamps.Remove(t.Stamps[i]);
                }
                fm.AdStamper.Enqueue(t.Stamps[i].Inverse());
            }
            t.Stamps.Clear();
            t.StampClasses.Clear();
            fm.CycleChangedAd = true;
        }

        private static void Run(FactionMap fm, int budget, long deadline)
        {
            if (fm.AdStamper.Pending == 0 && fm.AirStamper.Pending == 0 && !fm.AirBuilding)
            {
                return;
            }
            long start = Stopwatch.GetTimestamp();
            int done = fm.AdStamper.Run(fm.Grid, budget, deadline);
            fm.CycleAdCells += done;
            if (done < budget && Stopwatch.GetTimestamp() < deadline)
            {
                int air = fm.AirStamper.Run(fm.Grid, budget - done, deadline);
                fm.CycleAirCells += air;
            }
            if (fm.AirBuilding && fm.AirStamper.Pending == 0 && fm.AdStamper.Pending == 0)
            {
                float airDetMem = RiskConfig.AirDetectionMemory != null ? RiskConfig.AirDetectionMemory.Value : 0.35f;
                fm.Grid.BlendAir(RiskConfig.AirMemory.Value, airDetMem);
                for (int i = 0; i < fm.AirRadars.Count; i++)
                {
                    Viewsheds.Recycle(fm.AirRadars[i].Viewshed);
                }
                fm.AirRadars.Clear();
                fm.AirRadars.AddRange(fm.AirRadarsNext);
                fm.Grid.HasAirRadars = fm.AirRadars.Count > 0;
                fm.Grid.Compact();
                fm.AirBuilding = false;
                fm.BuiltAt = fm.CollectedAt;
                Step(fm, start);
                fm.LastMs = (float)(fm.CycleTicks * 1000.0 / Stopwatch.Frequency);
                fm.LastMaxStepMs = (float)(fm.CycleMaxStepTicks * 1000.0 / Stopwatch.Frequency);
                fm.LastFrames = fm.CycleFrames;
                TraceRebuild(fm);
                return;
            }
            Step(fm, start);
        }

        /// <summary>Accounts one budgeted step (one FixedUpdate) of the current cycle.</summary>
        private static void Step(FactionMap fm, long start)
        {
            long ticks = Stopwatch.GetTimestamp() - start;
            fm.CycleTicks += ticks;
            fm.CycleFrames++;
            if (ticks > fm.CycleMaxStepTicks)
            {
                fm.CycleMaxStepTicks = ticks;
            }
        }

        /// <summary>Dev: fake SAM sites spread over a square (the map, or a larger one) for the large-map profile.</summary>
        private static void AddSynthetic(FactionMap fm, in RiskBands bands)
        {
            fm.SyntheticAdded = true;
            int n = RiskConfig.SyntheticThreats.Value;
            float side = RiskConfig.SyntheticAreaKm.Value > 0f ? RiskConfig.SyntheticAreaKm.Value * 1000f : Math.Max(MapInfo.SizeX, MapInfo.SizeZ);
            var rnd = new System.Random(Session.Seed ^ fm.Name.GetHashCode());
            var stations = new[] { new AdStation(ThreatClass.SamRadar, 25000f, 0f, 0f, "synthetic") };
            for (int i = 0; i < n; i++)
            {
                var t = new AdThreat { Id = 0xF0000000u + (uint)i, Type = "synthetic", Faction = "synthetic", Seen = true, Synthetic = true };
                fm.Ad[t.Id] = t;
                Stamp(fm, t, (rnd.NextDouble() - 0.5) * side, (rnd.NextDouble() - 0.5) * side, 0f, stations, in bands);
            }
            ModLog.Info(Subsystem.RiskMap, "Risk map for " + fm.Name + ": " + n + " synthetic SAM sites over " + F(side / 1000f, "0") + " km.");
        }

        private static void TraceThreat(FactionMap fm, AdThreat t, string action, float moved)
        {
            if (t.Synthetic)
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RiskThreat);
            e.UnitId = t.Id;
            e.UnitType = t.Type;
            e.Faction = t.Faction;
            e.A = fm.Name;
            float range = 0f;
            float pk = 0f;
            int mask = 0;
            string cls = "-";
            if (t.Stations != null && t.Stations.Length > 0)
            {
                AdStation best = AirDefenceTypes.Best(t.Stations);
                cls = ThreatClasses.Name(best.Class);
                range = best.Range;
                pk = RiskConfig.PkOf(best.Class);
            }
            for (int i = 0; i < t.Stamps.Count; i++)
            {
                for (int b = 0; b < RiskBands.Count; b++)
                {
                    if (t.Stamps[i].BandRange[b] > 0f)
                    {
                        mask |= 1 << b;
                    }
                }
            }
            e.I0 = mask;
            e.I1 = t.Stations != null ? t.Stations.Length : 0;
            e.F0 = range;
            e.F1 = pk;
            e.F2 = (float)t.X;
            e.F3 = (float)t.Z;
            e.F4 = moved;
            e.F5 = t.Launchers;
            e.F6 = t.Assumed ? 1f : 0f;
            e.B = action + ":" + cls;
            TraceLog.Emit(ref e, null);
        }

        private static void TraceRebuild(FactionMap fm)
        {
            if (!fm.CycleChangedAd && fm.AircraftThreats == 0 && fm.StaleAircraft == 0 && fm.Cycle % 4 != 1)
            {
                return; // a quiet map: one event every fourth cycle
            }
            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RiskRebuild);
            e.A = fm.Name;
            e.B = fm.CycleChangedAd ? "ad+air" : "air";
            e.I0 = fm.Ad.Count;
            e.I1 = fm.AircraftThreats;
            e.F0 = fm.Grid.CellCount;
            e.F1 = fm.Grid.ChunkCount;
            e.F2 = fm.LastFrames;
            e.F3 = fm.LastMs;
            e.F4 = fm.CycleAdCells;
            e.F5 = fm.CycleAirCells;
            e.F6 = fm.CellSize;
            e.F7 = fm.LastMaxStepMs;
            e.F8 = (float)(Viewsheds.BusyMs - fm.CycleWorkerMs);
            e.F9 = fm.StaleAircraft;
            TraceLog.Emit(ref e, null);
        }

        /// <summary>Overlay line: the map of the selected bot's faction and the risk where it is.</summary>
        public static void Describe(StringBuilder sb, BotState bot)
        {
            sb.Append("RiskMap: ").Append(RiskConfig.On ? "on" : "off");
            Aircraft aircraft = bot.Aircraft;
            FactionMap fm = aircraft != null ? Find(aircraft.NetworkHQ) : null;
            if (!RiskConfig.On || fm == null)
            {
                sb.Append('\n');
                return;
            }
            RiskBands bands = RiskConfig.Bands;
            int band = bands.Of(aircraft.radarAlt);
            GlobalPosition p = aircraft.GlobalPosition();
            RiskMask botMask = RiskRoutes.MaskOf(bot);
            float hereRisk = fm.Grid.RiskAt(p.x, p.z, band, botMask);
            sb.Append(", AD ").Append(fm.Ad.Count).Append(", air ").Append(fm.AircraftThreats)
              .Append(", cells ").Append(fm.Grid.CellCount).Append(" @").Append(F(fm.CellSize, "0")).Append(" m")
              .Append(", rebuild ").Append(fm.LastFrames).Append(" steps ").Append(F(fm.LastMs, "0.00")).Append(" ms")
              .Append("\n  here: ").Append(RiskBands.Name(band)).Append(" AGL band, risk ").Append(F(hereRisk * 100f, "0")).Append(" %");
            if (botMask != null && botMask.HasStealth)
            {
                sb.Append("   RCS ").Append(F(aircraft.RCS, "0.00")).Append(" (x").Append(F(botMask.RcsFactor, "0.00")).Append(')');
            }
            if (botMask != null && botMask.HasIrScale)
            {
                sb.Append("   IR x").Append(F(botMask.IrScale, "0.00"));
            }
            if (RiskConfig.OverlayOn && Components.RiskMapOverlay.ActiveFaction != null)
            {
                sb.Append("   map: ").Append(Components.RiskMapOverlay.ActiveFaction).Append('[').Append(RiskBands.Name(Components.RiskMapOverlay.ActiveBand)).Append(']');
            }
            RiskRoutes.Describe(sb, bot);
            sb.Append('\n');
        }

        private static string F(float v, string format) => v.ToString(format, CultureInfo.InvariantCulture);
    }
}
