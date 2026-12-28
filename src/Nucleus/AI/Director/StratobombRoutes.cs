using System;
using System.Collections.Generic;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Ways to the dive point that no radar known to the faction sees (tracker #106): for the director before the launch and for the
    /// bomber in flight. The search itself is <see cref="StratobombRoute"/>.
    /// </summary>
    internal static class StratobombRoutes
    {
        /// <summary>Way in which an aircraft in the air may leave a zone that has just appeared, m (about 10 s of flight).</summary>
        private const float AirGraceMeters = 4000f;
        private const double CacheSeconds = 30.0;
        /// <summary>New searches a frame for <see cref="TryFromAirbase"/>: one without a result takes about 0.5 ms.</summary>
        private const int SearchesPerFrame = 3;
        private const int CacheLimit = 512;
        private const float OnGroundMeters = 30f;

        private struct Cached
        {
            public double Until;
            public StratobombPlan Plan;
        }

        private static readonly Dictionary<(FactionHQ, Airbase, AircraftDefinition, int, int), Cached> Cache =
            new Dictionary<(FactionHQ, Airbase, AircraftDefinition, int, int), Cached>();
        private static readonly List<SurfaceRadarSite> Awacs = new List<SurfaceRadarSite>(8);
        private static readonly List<SurfaceRadarSite> Fighters = new List<SurfaceRadarSite>(16);

        private static int _searchFrame = -1;
        private static int _searches;

        public static bool On => DirectorConfig.StratobombAvoidDetection == null || DirectorConfig.StratobombAvoidDetection.Value;

        public static void Reset()
        {
            Cache.Clear();
            Awacs.Clear();
            Fighters.Clear();
        }

        /// <summary>The way of a <paramref name="def"/> from an airbase; kept for some seconds, several requests and launch ticks ask for it.</summary>
        public static StratobombPlan FromAirbase(FactionHQ hq, Airbase ab, XZ basePos, AircraftDefinition def, XZ target)
        {
            double now = Time.timeSinceLevelLoad;
            var key = Key(hq, ab, def, target);
            if (Cache.TryGetValue(key, out Cached c) && now < c.Until)
            {
                return c.Plan;
            }
            if (Cache.Count >= CacheLimit)
            {
                Cache.Clear();
            }
            StratobombStart s = Start(def, basePos, GroundAt(basePos) + 50f, target, GroundAt(target));
            s.ClimbDir = StratobombLogic.ChooseClimbBearing(basePos, target, default, false);
            s.Grounded = true;
            StratobombPlan plan = StratobombRoute.Find(in s, Radars(hq));
            Cache[key] = new Cached { Until = now + CacheSeconds, Plan = plan };
            return plan;
        }

        /// <summary><see cref="FromAirbase"/> within the searches of this frame; false = not known yet, ask again.</summary>
        public static bool TryFromAirbase(FactionHQ hq, Airbase ab, XZ basePos, AircraftDefinition def, XZ target, out StratobombPlan plan)
        {
            if (!Cache.TryGetValue(Key(hq, ab, def, target), out Cached c) || Time.timeSinceLevelLoad >= c.Until)
            {
                if (_searchFrame != Time.frameCount)
                {
                    _searchFrame = Time.frameCount;
                    _searches = 0;
                }
                if (_searches >= SearchesPerFrame)
                {
                    plan = default;
                    return false;
                }
                _searches++;
            }
            plan = FromAirbase(hq, ab, basePos, def, target);
            return true;
        }

        private static (FactionHQ, Airbase, AircraftDefinition, int, int) Key(FactionHQ hq, Airbase ab, AircraftDefinition def, XZ target)
            => (hq, ab, def, (int)Math.Round(target.X / 1000.0), (int)Math.Round(target.Z / 1000.0));

        /// <summary>The way of an aircraft that is not on a run yet.</summary>
        public static StratobombPlan FromAircraft(FactionHQ hq, Aircraft a, XZ target)
        {
            StratobombStart s = StartOf(a, target, GroundAt(target));
            s.ClimbDir = StratobombLogic.ChooseClimbBearing(s.Pos, target, default, false);
            return StratobombRoute.Find(in s, Radars(hq));
        }

        /// <summary>Position, altitude and heading of an aircraft; the caller adds the state of its run.</summary>
        public static StratobombStart StartOf(Aircraft a, XZ target, float targetAlt)
        {
            GlobalPosition p = a.GlobalPosition();
            StratobombStart s = Start(a.definition, new XZ(p.x, p.z), p.y, target, targetAlt);
            s.Grounded = a.radarAlt < OnGroundMeters;
            s.Grace = s.Grounded ? 0f : AirGraceMeters;
            Vector3 v = a.rb != null ? a.rb.linearVelocity : Vector3.zero;
            v.y = 0f;
            s.Heading = v.sqrMagnitude > 2500f ? new Vec3(v.x, 0f, v.z) : default;
            return s;
        }

        /// <summary>The radars known to the faction now. The lists are shared: use the result at once.</summary>
        public static StratobombRadars Radars(FactionHQ hq)
        {
            Awacs.Clear();
            Fighters.Clear();
            RiskMap.FactionMap fm = RiskConfig.On ? RiskMap.MapOf(hq) : null;
            if (fm != null)
            {
                for (int i = 0; i < fm.AirRadars.Count; i++)
                {
                    SurfaceRadarSite site = fm.AirRadars[i];
                    (site.DetectionScale >= 1f ? Awacs : Fighters).Add(site);
                }
            }
            return new StratobombRadars { Surface = fm?.SurfaceRadars, Awacs = Awacs, Fighters = Fighters, Dem = Terrain.TerrainMap.Grid };
        }

        /// <summary><paramref name="decision"/>: none, launch, start, replan, seen, seen_close, abort; <paramref name="from"/>: the airbase or "air".</summary>
        public static void Trace(string decision, string from, int requestId, uint targetId, float dist, in StratobombPlan plan, BotState bot)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.StratoRoute);
            e.A = decision;
            e.B = from;
            e.C = plan.RadarName;
            e.I0 = requestId;
            e.I1 = targetId;
            e.I2 = plan.RadarId;
            e.F0 = dist;
            e.F1 = plan.Length;
            if (plan.HasVia)
            {
                e.F2 = (float)plan.Via.X;
                e.F3 = (float)plan.Via.Z;
            }
            if (plan.RadarId != 0)
            {
                e.F4 = (float)plan.SeenAt.X;
                e.F5 = (float)plan.SeenAt.Z;
                e.F6 = plan.SeenAlt;
            }
            TraceLog.Emit(ref e, bot);
        }

        private static StratobombStart Start(AircraftDefinition def, XZ pos, float alt, XZ target, float targetAlt)
        {
            StratobombTuning t = BrainConfig.StratobombTuning;
            float rcs = AirframeCatalog.CleanRcsOf(def);
            return new StratobombStart
            {
                Pos = pos,
                Alt = alt,
                Target = target,
                TargetAlt = targetAlt,
                CruiseAlt = StratobombLogic.TargetCruiseAlt(AI.Brain.EngineBook.Get(def).FlameoutAltitude, t.CruiseMarginMeters),
                DiveAngleDeg = t.DiveAngleDeg,
                Rcs = rcs > 0f ? rcs : StratobombLogic.DefaultMaxCleanRcs,
            };
        }

        private static float GroundAt(XZ p) => Terrain.TerrainMap.Grid != null ? Terrain.TerrainMap.Grid.SampleHeight(p.X, p.Z) : 0f;
    }
}
