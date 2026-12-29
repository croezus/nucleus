using System;
using System.Collections.Generic;
using Nucleus.AI.Director;
using Nucleus.AI.Risk;
using Nucleus.AI.Terrain;
using Nucleus.Core;
using Nucleus.Pure.Director;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;

namespace Nucleus.AI.Logistics
{
    /// <summary>New air-defence positions away from airbases (JL4): a C-75 lands there with rockets and leaves launcher, radar and close defence.</summary>
    internal static partial class LogisticsDirector
    {
        private const string OutpostPrefix = "outpost_";
        private const double OutpostPickSeconds = 10.0;
        private const double OutpostLossSeconds = 900.0;
        /// <summary>A plane that never took off (TX5) says nothing about the place.</summary>
        private const double OutpostRetrySeconds = 60.0;
        /// <summary>Vehicles that still come down the ramp or drive are not a lost position.</summary>
        private const double OutpostGraceSeconds = 180.0;
        private const int OutpostCellsPerTick = 40;
        private const float OutpostMeters = 1000f;
        private const float OutpostSideMeters = 110f;
        private const int OutpostRefusedMax = 24;

        private sealed class Outposts
        {
            public readonly List<(XZ at, double since)> Live = new List<(XZ, double)>(4);
            public readonly List<XZ> Refused = new List<XZ>(OutpostRefusedMax);
            public double NextPick;
            public OutpostPlanner Planner;
            /// <summary>The place that is searched for a strip or waits for its plane.</summary>
            public bool HasPlace;
            public XZ Place;
            /// <summary>The enemy airbase it looks at.</summary>
            public XZ Enemy;
            public bool Seen;
            public int NeedId;
            public string Key;
            public bool Sent;
            public bool Airborne;
        }

        private static readonly Dictionary<FactionHQ, Outposts> OutpostsOf = new Dictionary<FactionHQ, Outposts>(2);
        private static readonly OutpostPicture OutpostScratch = new OutpostPicture();

        private static void CollectOutpostNeed(FactionHQ hq, FactionState state, double now)
        {
            if (!LogisticsConfig.AdOutposts.Value || !LogisticsConfig.FieldLandingOn || !LandingOn || !TerrainMap.IsReady)
            {
                return;
            }
            if (!OutpostsOf.TryGetValue(hq, out Outposts o))
            {
                OutpostsOf[hq] = o = new Outposts { NextPick = now + 60.0 };
            }
            for (int i = o.Live.Count - 1; i >= 0; i--)
            {
                (XZ at, double since) = o.Live[i];
                if (now - since > OutpostGraceSeconds && !AnyWithin(at, FriendlyAds, OutpostMeters))
                {
                    o.Live.RemoveAt(i);
                    Refuse(o, at);
                    o.NextPick = now + OutpostLossSeconds;
                    TraceLogistics(hq, "outpost_lost", "position", 0, 0, at, (float)(now - since), 0f, o.Live.Count);
                }
            }
            if (o.Sent)
            {
                HeloTask task = OutpostTask(o.Key);
                if (task == null)
                {
                    TraceLogistics(hq, "outpost_lost", o.Airborne ? "plane" : "not_airborne", o.NeedId, 0, o.Place, 0f, 0f, o.Live.Count);
                    if (o.Airborne)
                    {
                        Refuse(o, o.Place);
                    }
                    o.Sent = o.HasPlace = false;
                    o.NextPick = now + (o.Airborne ? OutpostLossSeconds : OutpostRetrySeconds);
                    return;
                }
                o.Airborne |= UnitRegistry.TryGetUnit(new PersistentID { Id = task.AircraftId }, out Unit u) && u != null && u.radarAlt > 30f;
                AddOutpostNeed(o, state, now);
                return;
            }
            o.Sent = o.HasPlace && OutpostTask(o.Key) != null;
            if (!o.Sent && (o.Live.Count >= LogisticsConfig.MaxAdOutposts.Value || AirbaseSurvey.StanceOf(hq) == LogisticsStance.Defensive || !CanPayOutpost(hq)))
            {
                o.HasPlace = false;
                return;
            }
            if (!o.HasPlace)
            {
                PickOutpost(hq, o, now);
                return;
            }
            if (!o.Sent)
            {
                if (!FieldStrips.TryGet(hq, o.Place, wantHeight: true, out StolSite strip, out bool pending))
                {
                    if (!pending)
                    {
                        Refuse(o, o.Place);
                        o.HasPlace = false;
                    }
                    return;
                }
                o.Place = FieldStrips.MiddleOf(in strip);
                if (!o.Seen)
                {
                    o.Seen = true;
                    float view = OutpostPlanner.View(TerrainMap.GroundAt, o.Place, o.Enemy);
                    TraceLogistics(hq, "outpost_site", (strip.Hilltop ? "hilltop" : "field") + ":view_" + view.ToString("0.00"), o.NeedId, 0, o.Place, 0f, 0f, o.Live.Count);
                    if (view < OutpostPlanner.MinView)
                    {
                        Refuse(o, o.Place);
                        o.HasPlace = false;
                        return;
                    }
                }
            }
            AddOutpostNeed(o, state, now);
        }

        private static void PickOutpost(FactionHQ hq, Outposts o, double now)
        {
            if (o.Planner == null)
            {
                if (now < o.NextPick)
                {
                    return;
                }
                o.NextPick = now + OutpostPickSeconds;
                o.Planner = new OutpostPlanner(ReadOutpostPicture(hq, o));
            }
            o.Planner.Step(OutpostCellsPerTick);
            if (!o.Planner.Done)
            {
                return;
            }
            OutpostPlanner found = o.Planner;
            o.Planner = null;
            if (!found.Found)
            {
                o.NextPick = now + OutpostLossSeconds;
                return;
            }
            o.HasPlace = true;
            o.Sent = o.Airborne = o.Seen = false;
            o.Place = found.Spot;
            o.Enemy = found.Enemy;
            o.NeedId = _nextNeedId++;
            o.Key = OutpostPrefix + o.NeedId;
            TraceLogistics(hq, "outpost_pick", "view_" + found.SpotView.ToString("0.00"), o.NeedId, 0, o.Place, 0f, 0f, o.Live.Count);
        }

        private static OutpostPicture ReadOutpostPicture(FactionHQ hq, Outposts o)
        {
            OutpostPicture p = OutpostScratch;
            p.OwnBases.Clear();
            p.EnemyBases.Clear();
            p.EnemyGround.Clear();
            p.AirDefence.Clear();
            p.Refused.Clear();
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab != null && ab.center != null && !ab.disabled && !ab.AttachedAirbase && ab.CurrentHQ != null)
                {
                    (ab.CurrentHQ == hq ? p.OwnBases : p.EnemyBases).Add(AirbasePos(ab));
                }
            }
            foreach (KeyValuePair<PersistentID, TrackingInfo> kv in hq.trackingDatabase)
            {
                if (kv.Value != null && kv.Value.TryGetUnit(out Unit u) && u != null && !u.disabled && u is GroundVehicle)
                {
                    GlobalPosition at = kv.Value.GetPosition();
                    p.EnemyGround.Add(new XZ(at.x, at.z));
                }
            }
            p.AirDefence.AddRange(FriendlyAds);
            p.Refused.AddRange(o.Refused);
            for (int i = 0; i < o.Live.Count; i++)
            {
                p.Refused.Add(o.Live[i].at);
            }
            p.Ground = TerrainMap.GroundAt;
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(hq) : null;
            float alr = TransportAlr(plane: true);
            p.Dangerous = grid == null ? (Func<XZ, bool>)null : at => grid.RiskAt(at.X, at.Z, RiskBands.Low) > alr;
            return p;
        }

        private static void AddOutpostNeed(Outposts o, FactionState state, double now)
        {
            state.NextNeeds.Add(new LogisticsNeed
            {
                Id = o.NeedId,
                Kind = LogisticsNeedKind.AdOutpost,
                RequiredCargo = CargoKind.AirDefence,
                RequiredGround = GroundRole.Other,
                Position = o.Place,
                Priority = LogisticsPlanner.ComputePriority(LogisticsNeedKind.AdOutpost, 1),
                DesiredCount = 1,
                AnchorKey = o.Key,
                CreatedAt = now,
                HoldOnDrop = true,
            });
        }

        private static bool CanPayOutpost(FactionHQ hq)
        {
            BudgetPosture posture = DirectorEconomy.GetCachedContext(hq).Posture;
            return !EconomyConfig.Enabled || (posture != BudgetPosture.Austerity && posture != BudgetPosture.Frugal);
        }

        private static void Refuse(Outposts o, XZ at)
        {
            if (o.Refused.Count >= OutpostRefusedMax)
            {
                o.Refused.RemoveAt(0);
            }
            o.Refused.Add(at);
        }

        private static HeloTask OutpostTask(string key)
        {
            for (int i = 0; i < ActiveHelos.Count; i++)
            {
                if (string.Equals(ActiveHelos[i].AnchorKey, key, StringComparison.Ordinal))
                {
                    return ActiveHelos[i];
                }
            }
            return null;
        }

        private static void OnOutpostUnloaded(HeloTask task, XZ at)
        {
            if (OutpostsOf.TryGetValue(task.Hq, out Outposts o) && string.Equals(o.Key, task.AnchorKey, StringComparison.Ordinal))
            {
                double now = UnityEngine.Time.timeSinceLevelLoad;
                o.Live.Add((at, now));
                o.Sent = o.HasPlace = false;
                o.NextPick = now + OutpostRetrySeconds;
                TraceLogistics(task.Hq, "outpost_up", task.Strip.Hilltop ? "hilltop" : "field", task.NeedId, task.AircraftId, at, 0f, 0f, task.DroppedCount);
            }
        }

        /// <summary>A lost vehicle of an outpost is not replaced one by one: the position counts as a whole.</summary>
        private static bool IsAtOutpost(FactionHQ hq, XZ at)
        {
            if (OutpostsOf.TryGetValue(hq, out Outposts o))
            {
                for (int i = 0; i < o.Live.Count + o.Refused.Count; i++)
                {
                    if (XZ.Distance(i < o.Live.Count ? o.Live[i].at : o.Refused[i - o.Live.Count], at) < OutpostMeters)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Spots of an outpost: on a hilltop behind the plane, where the way off is short of ground; in a field beside its take-off run.
        /// </summary>
        private static GlobalPosition OutpostSlot(HeloTask task)
        {
            int i = task.SlotsUsed++;
            StolSite s = task.Strip;
            StolSites.Direction(s.Heading, out double dx, out double dz);
            double along = s.Hilltop ? 8.0 + 22.0 * (i / 2) : s.Length * 0.5 + 45.0 * (i / 2);
            double side = (s.Hilltop ? 13.0 : OutpostSideMeters) * (i % 2 == 0 ? 1.0 : -1.0);
            return new GlobalPosition((float)(s.X + dx * along + dz * side), s.Y, (float)(s.Z + dz * along - dx * side));
        }
    }
}
