using System;
using System.Collections.Generic;
using Nucleus.AI.Director;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Logistics
{
    /// <summary>
    /// What stands at every own land airbase, what is on its way there and what is missing, by role; the pressure on each airbase and the
    /// faction's logistics stance. Refreshed in steps by the tick of <see cref="LogisticsDirector"/>.
    /// </summary>
    internal static class AirbaseSurvey
    {
        internal sealed class BaseInfo
        {
            public string Key;
            public XZ Center;
            public BaseImportance Importance;
            public float LongestLandingRunway;
            public float Pressure;
            /// <summary>What was seen around it at the last survey; <see cref="Pressure"/> decays from older, higher values.</summary>
            public PressureInput Seen;
            /// <summary>Working air defence that stands there now.</summary>
            public AdCounts Standing;
            /// <summary>Within the radius, but still driving to its spot. Part of <see cref="Inbound"/>; for display only.</summary>
            public AdCounts Near;
            /// <summary>All air defence on its way there, by air and by road.</summary>
            public AdCounts Inbound;
            /// <summary>Where air defence and radars stand there now; kept between ticks, unlike the director's scratch lists.</summary>
            public readonly List<XZ> AdSpots = new List<XZ>(8);
            /// <summary>Launchers there that wait for a radar.</summary>
            public int RadarlessLaunchers;
            /// <summary>A Stratolance battery with its radar stands there or is on its way.</summary>
            public bool HasBattery;
            /// <summary>A radar stands there; <see cref="RadarPos"/> is its position.</summary>
            public bool HasRadar;
            public XZ RadarPos;
            public bool HasAmmo;
            public bool HasRepair;
            public bool HasArtillery;
            /// <summary>Distance to the nearest known enemy ground unit, m; infinite when none is known.</summary>
            public float NearestTarget;
            public AdCounts Wanted;
            /// <summary>Still missing after everything on its way has arrived.</summary>
            public AdCounts Missing;
            /// <summary>No working air defence there, and none that arrives soon.</summary>
            public bool Barren;
            /// <summary>A vehicle drives there from further away: enough ground help, but a barren airbase cannot wait for it.</summary>
            public bool GroundOnTheWay;
            public int InboundHelos;
            public int InboundPlanes;
            public double GapSince = -1.0;
            public double SeenAt;
            internal int LastStanding = -1;
            internal double PressureAt;
            internal string LastTrace;

            public int InboundAir => InboundHelos + InboundPlanes;
        }

        private sealed class Survey
        {
            public readonly Dictionary<string, BaseInfo> Bases = new Dictionary<string, BaseInfo>(16);
            public readonly StanceTracker Stance = new StanceTracker();
            public StanceInput Input;
            public float Score;
        }

        private struct Threat
        {
            public XZ Pos;
            public byte Kind; // 0 ground, 1 aircraft, 2 missile
        }

        private const float ArtilleryMeters = 3000f;
        private const float GroundThreatMeters = 8000f;
        private const float AircraftThreatMeters = 15000f;
        private const float MissileThreatMeters = 10000f;
        private const float FreshSeconds = 90f;
        private const float TargetSeconds = 600f;
        /// <summary>A vehicle closer than this reaches a barren airbase before a helicopter would.</summary>
        private const float SoonMeters = 4000f;

        private static readonly Dictionary<FactionHQ, Survey> Surveys = new Dictionary<FactionHQ, Survey>();
        private static readonly List<Threat> Threats = new List<Threat>(128);
        /// <summary>Last known places of enemy ground units, also older ones: artillery targets.</summary>
        private static readonly List<XZ> GroundTargets = new List<XZ>(64);
        private static readonly List<AdUnit> LocalUnits = new List<AdUnit>(32);
        private static readonly List<string> GoneScratch = new List<string>(8);

        public static void Reset()
        {
            Surveys.Clear();
            Threats.Clear();
            GroundTargets.Clear();
            LocalUnits.Clear();
            GoneScratch.Clear();
        }

        public static LogisticsStance StanceOf(FactionHQ hq)
        {
            return hq != null && Surveys.TryGetValue(hq, out Survey s) ? s.Stance.Current : LogisticsStance.Balanced;
        }

        /// <summary>What the stance was last decided from. False before the first survey.</summary>
        public static bool TryGetStanceInput(FactionHQ hq, out StanceInput input, out float score)
        {
            input = default;
            score = 0f;
            if (hq == null || !Surveys.TryGetValue(hq, out Survey s))
            {
                return false;
            }
            input = s.Input;
            score = s.Score;
            return true;
        }

        public static BaseInfo Get(FactionHQ hq, string key)
        {
            return hq != null && key != null && Surveys.TryGetValue(hq, out Survey s) && s.Bases.TryGetValue(key, out BaseInfo info) ? info : null;
        }

        /// <summary>All surveyed airbases of a faction, or null before the first survey.</summary>
        public static IReadOnlyCollection<BaseInfo> BasesOf(FactionHQ hq)
        {
            return hq != null && Surveys.TryGetValue(hq, out Survey s) ? s.Bases.Values : null;
        }

        /// <summary>Longest runway of an airbase that accepts landings, m; 0 when it has none.</summary>
        public static float LongestLandingRunway(Airbase ab)
        {
            float best = 0f;
            if (ab != null && ab.runways != null)
            {
                for (int i = 0; i < ab.runways.Length; i++)
                {
                    Airbase.Runway r = ab.runways[i];
                    if (r != null && r.Landing && r.Length > best && r.IsLevel())
                    {
                        best = r.Length;
                    }
                }
            }
            return best;
        }

        /// <summary>First step: what the faction knows about the enemy right now.</summary>
        public static void CollectThreats(FactionHQ hq)
        {
            Threats.Clear();
            GroundTargets.Clear();
            if (hq.trackingDatabase == null)
            {
                return;
            }
            float now = Time.timeSinceLevelLoad;
            foreach (var kv in hq.trackingDatabase)
            {
                TrackingInfo ti = kv.Value;
                if (ti == null || now - ti.lastSpottedTime > TargetSeconds || !ti.TryGetUnit(out Unit u) || u == null || u.disabled
                    || u.NetworkHQ == hq)
                {
                    continue;
                }
                GlobalPosition gp = ti.lastKnownPosition;
                if (u is GroundVehicle)
                {
                    GroundTargets.Add(new XZ(gp.x, gp.z));
                }
                if (now - ti.lastSpottedTime > FreshSeconds)
                {
                    continue;
                }
                byte kind;
                if (u is Aircraft)
                {
                    kind = 1;
                }
                else if (u is Missile)
                {
                    kind = 2;
                }
                else if (u is GroundVehicle || u is Ship)
                {
                    kind = 0;
                }
                else
                {
                    continue;
                }
                Threats.Add(new Threat { Pos = new XZ(gp.x, gp.z), Kind = kind });
            }
        }

        /// <summary>One airbase: what stands there, what comes and what is missing.</summary>
        public static BaseInfo Assess(FactionHQ hq, Airbase ab, string key, XZ center, List<AdUnit> adUnits, List<XZ> rearmers,
            List<XZ> repairers, List<XZ> artillery, double now, in LogisticsTuning tuning)
        {
            if (!Surveys.TryGetValue(hq, out Survey survey))
            {
                survey = new Survey();
                Surveys[hq] = survey;
            }
            if (!survey.Bases.TryGetValue(key, out BaseInfo info))
            {
                info = new BaseInfo { Key = key, PressureAt = now };
                survey.Bases[key] = info;
            }
            float radius = tuning.AirbaseAdRadiusMeters;
            info.Center = center;
            info.SeenAt = now;
            info.LongestLandingRunway = LongestLandingRunway(ab);
            info.Importance = AirbaseAssessment.ImportanceOf(info.LongestLandingRunway, ab.hangars != null ? ab.hangars.Count : 0);

            LocalUnits.Clear();
            for (int i = 0; i < adUnits.Count; i++)
            {
                if (XZ.Distance(center, adUnits[i].Position) <= radius + tuning.RadarLinkRadiusMeters)
                {
                    LocalUnits.Add(adUnits[i]);
                }
            }
            info.AdSpots.Clear();
            AdCounts standing = default;
            int radarless = 0;
            bool battery = false;
            bool radar = false;
            for (int i = 0; i < LocalUnits.Count; i++)
            {
                AdUnit u = LocalUnits[i];
                if (XZ.Distance(center, u.Position) > radius)
                {
                    continue;
                }
                info.AdSpots.Add(u.Position);
                if ((u.Roles & AdRole.Radar) != 0)
                {
                    radar = true;
                    info.RadarPos = u.Position;
                }
                if (!AirbaseAssessment.IsOperational(in u, LocalUnits, tuning.RadarLinkRadiusMeters))
                {
                    radarless++;
                    continue;
                }
                battery |= u.NeedsRadar;
                standing.Add(u.Roles);
            }

            LogisticsDirector.InboundTo(hq, key, center, radius, SoonMeters, out LogisticsDirector.InboundLoad inbound);
            info.Standing = standing;
            info.Near = inbound.Near;
            info.Inbound = inbound.All;
            info.RadarlessLaunchers = radarless;
            info.HasBattery = battery || inbound.Battery;
            info.HasRadar = radar;
            info.HasAmmo = AnyWithin(center, rearmers, radius) || inbound.Cargo.Carries(CargoKind.LandSupply);
            info.HasRepair = AnyWithin(center, repairers, radius) || inbound.Cargo.Carries(CargoKind.Repair);
            info.HasArtillery = AnyWithin(center, artillery, ArtilleryMeters) || inbound.Cargo.Carries(CargoKind.Artillery);
            info.NearestTarget = float.PositiveInfinity;
            for (int i = 0; i < GroundTargets.Count; i++)
            {
                info.NearestTarget = Math.Min(info.NearestTarget, (float)XZ.Distance(center, GroundTargets[i]));
            }
            info.InboundHelos = inbound.Helos;
            info.InboundPlanes = inbound.Planes;

            info.Pressure = AirbaseAssessment.UpdatePressure(info.Pressure, RawPressure(ab, center, standing.Vehicles, info), now - info.PressureAt);
            info.PressureAt = now;
            info.LastStanding = standing.Vehicles;

            info.Wanted = AirbaseAssessment.Wanted(info.Importance, info.Pressure, tuning.TargetAirbaseAdCount);
            info.Barren = info.Wanted.Total > 0 && (standing + inbound.Soon).Vehicles == 0;
            info.GroundOnTheWay = inbound.GroundVehicles > 0;
            AdCounts have = standing + inbound.All;
            // A launcher without a radar asks for the radar (StratolanceRadar need), not for another launcher.
            have.Long += radarless;
            have.Vehicles += radarless;
            info.Missing = AirbaseAssessment.Missing(in info.Wanted, in have);
            bool gap = info.Barren || info.Missing.Total > 0;
            info.GapSince = !gap ? -1.0 : info.GapSince < 0.0 ? now : info.GapSince;
            return info;
        }

        private static float RawPressure(Airbase ab, XZ center, int standing, BaseInfo info)
        {
            var p = new PressureInput();
            for (int i = 0; i < Threats.Count; i++)
            {
                Threat t = Threats[i];
                double d = XZ.Distance(center, t.Pos);
                if (t.Kind == 0)
                {
                    p.EnemyGround += d <= GroundThreatMeters ? 1 : 0;
                }
                else if (t.Kind == 1)
                {
                    p.EnemyAircraft += d <= AircraftThreatMeters ? 1 : 0;
                }
                else
                {
                    p.EnemyMissiles += d <= MissileThreatMeters ? 1 : 0;
                }
            }
            if (ab.buildings != null)
            {
                for (int i = 0; i < ab.buildings.Count; i++)
                {
                    Building b = ab.buildings[i];
                    p.DamagedBuildings += b != null && b.needsRepair ? 1 : 0;
                }
            }
            // A vehicle can also drive away: a loss only counts while something hostile is about.
            if (info.LastStanding > standing && p.EnemyGround + p.EnemyAircraft + p.EnemyMissiles > 0)
            {
                p.LostAd = info.LastStanding - standing;
            }
            info.Seen = p;
            return AirbaseAssessment.RawPressure(in p);
        }

        /// <summary>Last step: forgets airbases that are gone, updates the stance and traces what changed.</summary>
        public static void Finish(FactionHQ hq, double now, bool captureTarget)
        {
            if (!Surveys.TryGetValue(hq, out Survey survey))
            {
                return;
            }
            GoneScratch.Clear();
            var input = new StanceInput { CaptureTarget = captureTarget };
            int barren = 0;
            foreach (var kv in survey.Bases)
            {
                BaseInfo b = kv.Value;
                if (b.SeenAt < now)
                {
                    GoneScratch.Add(kv.Key);
                    continue;
                }
                input.MaxPressure = Math.Max(input.MaxPressure, b.Pressure);
                input.AveragePressure += b.Pressure;
                barren += b.Barren ? 1 : 0;
            }
            for (int i = 0; i < GoneScratch.Count; i++)
            {
                survey.Bases.Remove(GoneScratch[i]);
            }
            int count = survey.Bases.Count;
            if (count > 0)
            {
                input.AveragePressure /= count;
                input.BarrenShare = barren / (float)count;
            }
            input.Budget = BudgetOf(hq);
            LogisticsStance before = survey.Stance.Current;
            survey.Input = input;
            survey.Score = AirbaseAssessment.StanceScore(in input);
            LogisticsStance stance = survey.Stance.Update(survey.Score, now);
            if (stance != before)
            {
                Trace(hq, "stance", stance.ToString(), default, input.MaxPressure, count);
            }
            foreach (var kv in survey.Bases)
            {
                BaseInfo b = kv.Value;
                string text = Describe(b);
                if (!string.Equals(text, b.LastTrace, StringComparison.Ordinal))
                {
                    b.LastTrace = text;
                    Trace(hq, "base_assess", text, b.Center, b.Pressure, b.Missing.Total);
                }
            }
        }

        /// <summary>Text for the trace: have / want of intercept, mid and long range.</summary>
        private static string Describe(BaseInfo b)
        {
            return b.Key + ":" + b.Importance + " have=" + b.Standing.Intercept + "/" + b.Standing.Mid + "/" + b.Standing.Long
                + " want=" + b.Wanted.Intercept + "/" + b.Wanted.Mid + "/" + b.Wanted.Long
                + " miss=" + b.Missing.Intercept + "/" + b.Missing.Mid + "/" + b.Missing.Long
                + " ammo=" + (b.HasAmmo ? 1 : 0) + " repair=" + (b.HasRepair ? 1 : 0) + " inbound=" + b.InboundAir + (b.Barren ? " barren" : "");
        }

        private static float BudgetOf(FactionHQ hq)
        {
            EconomyContext eco = DirectorEconomy.GetCachedContext(hq);
            if (!eco.Enabled)
            {
                return 0.3f;
            }
            switch (eco.Posture)
            {
                case BudgetPosture.Flush: return 1f;
                case BudgetPosture.Balanced: return 0.3f;
                case BudgetPosture.Frugal: return -0.4f;
                default: return -1f;
            }
        }

        private static bool AnyWithin(XZ pos, List<XZ> list, float radius)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (XZ.Distance(pos, list[i]) <= radius)
                {
                    return true;
                }
            }
            return false;
        }

        private static void Trace(FactionHQ hq, string action, string detail, XZ pos, float pressure, int count)
        {
            var e = TraceEvent.Of(Subsystem.Logistics, TraceKind.Logistics);
            e.Faction = hq.faction != null ? hq.faction.factionName : "none";
            e.A = action;
            e.B = detail;
            e.F0 = (float)pos.X;
            e.F1 = (float)pos.Z;
            e.F3 = pressure;
            e.F4 = count;
            TraceLog.Emit(ref e, null);
        }
    }
}
