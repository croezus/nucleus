using System;
using System.Collections.Generic;
using System.Globalization;
using Nucleus.AI.Director;
using Nucleus.AI.Logistics;
using Nucleus.Core;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Net;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.Net
{
    /// <summary>What the debug window shows of logistics, read from the live state: for the host's own window and for remote clients.</summary>
    internal static class LogisticsSnapshot
    {
        private const int MaxBases = 32;
        private const int MaxNeeds = 48;
        private const int MaxAir = 24;
        private const int MaxGround = 32;

        private static readonly List<LogisticsNeed> NeedScratch = new List<LogisticsNeed>(32);
        private static readonly List<LogisticsDirector.HeloTask> TaskScratch = new List<LogisticsDirector.HeloTask>(16);
        private static readonly List<LogisticsDirector.GroundMissionSnapshot> GroundScratch = new List<LogisticsDirector.GroundMissionSnapshot>(16);
        private static readonly List<DebugCargoBay> BayScratch = new List<DebugCargoBay>(4);

        public static DebugLogisticsSnap Build(string wantedFaction)
        {
            var snap = new DebugLogisticsSnap { On = LogisticsConfig.On };
            IReadOnlyList<FactionDirector.DirectorState> all = FactionDirector.All;
            for (int i = 0; i < all.Count; i++)
            {
                snap.Factions.Add(all[i].Name);
            }
            FactionDirector.DirectorState s = ServerDebugPublisher.PickDirector(wantedFaction);
            if (s == null)
            {
                return snap;
            }
            snap.ActiveFaction = s.Name;
            if (!snap.On || s.Hq == null)
            {
                return snap;
            }
            snap.GroundDeliveries = LogisticsDirector.ActiveGroundCount(s.Hq);
            snap.Surveyed = AirbaseSurvey.TryGetStanceInput(s.Hq, out snap.StanceFrom, out snap.StanceScore);
            snap.Stance = AirbaseSurvey.StanceOf(s.Hq);
            AddBases(snap, s.Hq);

            LogisticsDirector.CopyOpenNeeds(s.Hq, NeedScratch);
            for (int i = 0; i < NeedScratch.Count && i < MaxNeeds; i++)
            {
                snap.Needs.Add(RowOf(NeedScratch[i]));
            }
            snap.Hidden += Math.Max(0, NeedScratch.Count - MaxNeeds);

            LogisticsDirector.CopyAirTasks(s.Hq, TaskScratch);
            for (int i = 0; i < TaskScratch.Count && i < MaxAir; i++)
            {
                LogisticsDirector.HeloTask task = TaskScratch[i];
                BotState bot = task.AircraftId != 0 ? BotRegistry.FindById(task.AircraftId) : null;
                Aircraft aircraft = bot != null ? bot.Aircraft : null;
                LogisticsCatalog.FillCargo(aircraft, BayScratch);
                snap.Air.Add(RowOf(task, bot, aircraft, BayScratch));
            }
            snap.Hidden += Math.Max(0, TaskScratch.Count - MaxAir);
            TaskScratch.Clear();
            AddGround(snap, s.Hq);
            return snap;
        }

        /// <summary>One line for the Director tab.</summary>
        public static string Summary(FactionHQ hq)
        {
            if (!LogisticsConfig.On || hq == null)
            {
                return "off (Director.Logistics.Enabled)";
            }
            LogisticsDirector.CopyAirTasks(hq, TaskScratch);
            LogisticsDirector.CopyOpenNeeds(hq, NeedScratch);
            int barren = 0;
            int gaps = 0;
            int count = 0;
            IReadOnlyCollection<AirbaseSurvey.BaseInfo> bases = AirbaseSurvey.BasesOf(hq);
            if (bases != null)
            {
                count = bases.Count;
                foreach (AirbaseSurvey.BaseInfo b in bases)
                {
                    barren += b.Barren ? 1 : 0;
                    gaps += !b.Barren && b.Missing.Total > 0 ? 1 : 0;
                }
            }
            string text = AirbaseSurvey.StanceOf(hq) + "  |  " + count + " airbases: " + barren + " without air defence, " + gaps + " with gaps  |  "
                + TaskScratch.Count + " by air, " + LogisticsDirector.ActiveGroundCount(hq) + " by road, " + NeedScratch.Count + " open needs";
            TaskScratch.Clear();
            return text;
        }

        /// <summary>Delivery and cargo of one aircraft, into the inspector's snapshot.</summary>
        public static void FillBot(BotState bot, DebugBotDetailSnap snap)
        {
            Aircraft aircraft = bot != null ? bot.Aircraft : null;
            if (aircraft == null)
            {
                return;
            }
            LogisticsCatalog.FillCargo(aircraft, snap.Cargo);
            snap.CargoHomeBound = LogisticsDirector.IsHomeBound(aircraft);
            LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(aircraft);
            snap.Delivery = task != null ? RowOf(task, bot, aircraft, snap.Cargo) : null;
        }

        /// <summary>Only the map draws these: rows over the limit do not count as hidden rows of the tab.</summary>
        private static void AddGround(DebugLogisticsSnap snap, FactionHQ hq)
        {
            LogisticsDirector.FillGroundMissions(hq, GroundScratch);
            for (int i = 0; i < GroundScratch.Count && snap.Ground.Count < MaxGround; i++)
            {
                LogisticsDirector.GroundMissionSnapshot g = GroundScratch[i];
                if (!UnitRegistry.TryGetUnit(new PersistentID { Id = g.VehicleId }, out Unit u) || u == null)
                {
                    continue;
                }
                GlobalPosition p = u.GlobalPosition();
                snap.Ground.Add(new DebugGroundRow
                {
                    VehicleId = g.VehicleId, Kind = g.Kind, PosX = p.x, PosZ = p.z, TargetX = (float)g.TargetPos.X, TargetZ = (float)g.TargetPos.Z,
                });
            }
        }

        private static void AddBases(DebugLogisticsSnap snap, FactionHQ hq)
        {
            IReadOnlyCollection<AirbaseSurvey.BaseInfo> bases = AirbaseSurvey.BasesOf(hq);
            if (bases == null)
            {
                return;
            }
            LogisticsPicture picture = FactionDirector.LogisticsPictureOf(hq);
            double now = Time.timeSinceLevelLoad;
            foreach (AirbaseSurvey.BaseInfo b in bases)
            {
                BaseSituation situation = default;
                snap.Bases.Add(new DebugAirbaseRow
                {
                    Key = b.Key,
                    PosX = (float)b.Center.X,
                    PosZ = (float)b.Center.Z,
                    Importance = b.Importance,
                    RunwayMeters = b.LongestLandingRunway,
                    MainBase = picture != null && picture.MainBase != null && string.Equals(picture.MainBase, b.Key, StringComparison.Ordinal),
                    Falling = picture != null && picture.TryGetBase(b.Key, out situation) && situation.Falling,
                    Barren = b.Barren,
                    Pressure = b.Pressure,
                    Seen = b.Seen,
                    Standing = b.Standing,
                    Near = b.Near,
                    Inbound = b.Inbound,
                    Wanted = b.Wanted,
                    Missing = b.Missing,
                    RadarlessLaunchers = b.RadarlessLaunchers,
                    HasRadar = b.HasRadar,
                    HasAmmo = b.HasAmmo,
                    HasRepair = b.HasRepair,
                    HasArtillery = b.HasArtillery,
                    InboundHelos = b.InboundHelos,
                    InboundPlanes = b.InboundPlanes,
                    GroundOnTheWay = b.GroundOnTheWay,
                    GapSeconds = b.GapSince < 0.0 ? -1f : (float)Math.Max(0.0, now - b.GapSince),
                });
            }
            // Stable between two updates: by urgency class, then by pressure, then by name.
            snap.Bases.Sort((x, y) =>
            {
                int c = y.Barren.CompareTo(x.Barren);
                c = c != 0 ? c : Math.Round(y.Pressure, 1).CompareTo(Math.Round(x.Pressure, 1));
                return c != 0 ? c : string.CompareOrdinal(x.Key, y.Key);
            });
            if (snap.Bases.Count > MaxBases)
            {
                snap.Hidden += snap.Bases.Count - MaxBases;
                snap.Bases.RemoveRange(MaxBases, snap.Bases.Count - MaxBases);
            }
        }

        private static DebugNeedRow RowOf(in LogisticsNeed n)
        {
            string key = LogisticsPlanner.AirbaseKeyOf(n.Kind, n.AnchorKey);
            string detail = n.Upgrade ? "upgrade" : n.Role != AdRole.None ? n.Role.ToString() : "";
            if (key == null)
            {
                detail = PlaceOf(n.Kind, n.AnchorKey, n.TargetUnitId, n.Position);
            }
            return new DebugNeedRow
            {
                Id = n.Id,
                Base = key ?? "",
                PosX = (float)n.Position.X,
                PosZ = (float)n.Position.Z,
                Kind = n.Kind,
                Cargo = n.RequiredCargo,
                Detail = detail,
                BasePriority = n.BasePriority,
                Priority = n.Priority,
                Weight = n.Weight.Describe(),
                Covered = n.CoveredCount,
                Desired = n.DesiredCount,
                Assigned = n.HasActiveAssignment,
                GroundOnly = n.GroundOnly,
            };
        }

        private static DebugDeliveryRow RowOf(LogisticsDirector.HeloTask task, BotState bot, Aircraft aircraft, List<DebugCargoBay> cargo)
        {
            var target = new XZ(task.TargetPos.x, task.TargetPos.z);
            var row = new DebugDeliveryRow
            {
                AircraftId = task.AircraftId,
                Airframe = bot != null ? bot.Type : task.IsPlane ? "Transport plane" : "Transport helicopter",
                NeedId = task.NeedId,
                Kind = task.Kind,
                Destination = LogisticsPlanner.AirbaseKeyOf(task.Kind, task.AnchorKey) ?? PlaceOf(task.Kind, task.AnchorKey, task.TargetUnitId, target),
                Method = task.Troops ? "land and capture"
                    : task.HasStrip ? (task.Strip.Hilltop ? "land on a hilltop and unload" : "land in a field and unload")
                    : task.Land ? "land at " + task.LandBaseKey + " and unload"
                    : task.IsPlane ? "airdrop"
                    : task.DropOnSpawnPad ? "unload on its pad"
                    : task.OverWater ? "drop at sea" : "set down",
                Stage = DeliveryStages.Of(new DeliveryState
                {
                    HasAircraft = task.AircraftId != 0,
                    Delivered = task.Delivered,
                    GoingAround = task.GoingAround,
                    Lands = task.Land,
                    FirstDropAt = task.FirstDropAt,
                    TaxiSince = task.TaxiSince,
                    UnloadSince = task.UnloadSince,
                    CaptureSince = task.CaptureSince,
                }),
                AgeSeconds = (float)Math.Max(0.0, Time.timeSinceLevelLoad - task.AssignedAt),
                MissedPasses = task.MissedPasses,
                LandAborts = task.LandAborts,
                Load = task.LoadLabel ?? "",
                TargetX = task.TargetPos.x,
                TargetZ = task.TargetPos.z,
            };
            if (aircraft != null)
            {
                GlobalPosition p = aircraft.GlobalPosition();
                row.PosX = p.x;
                row.PosZ = p.z;
                row.DistanceMeters = (float)XZ.Distance(new XZ(p.x, p.z), target);
                row.Left = 0;
                row.Full = 0;
                for (int i = 0; i < cargo.Count; i++)
                {
                    row.Left += cargo[i].Left;
                    row.Full += cargo[i].Full;
                }
            }
            return row;
        }

        private static string PlaceOf(LogisticsNeedKind kind, string anchorKey, uint targetUnit, XZ pos)
        {
            if (kind == LogisticsNeedKind.AirbaseCapture && anchorKey != null
                && anchorKey.StartsWith(LogisticsDirector.CapturePrefix, StringComparison.Ordinal))
            {
                return anchorKey.Substring(LogisticsDirector.CapturePrefix.Length);
            }
            if (targetUnit != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = targetUnit }, out Unit u) && u != null)
            {
                return (u.definition != null ? u.definition.unitName : u.name) + " #" + targetUnit;
            }
            return "x " + (pos.X * 0.001).ToString("0.0", CultureInfo.InvariantCulture) + ", z "
                + (pos.Z * 0.001).ToString("0.0", CultureInfo.InvariantCulture) + " km";
        }
    }
}
