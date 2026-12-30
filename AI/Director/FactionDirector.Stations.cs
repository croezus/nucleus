using System;
using System.Collections.Generic;
using Nucleus.AI.Risk;
using Nucleus.AI.Terrain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>Where a stand-off jammer holds, which radars it can take, and when the AWACS on station needs a relief.</summary>
    internal static partial class FactionDirector
    {
        private const string SupportAwacsRelief = "support:awacs2";
        private const string SupportAwacsReliefB = "support:awacs2:b";
        /// <summary>The widest orbit <see cref="DirectorSteer.OrbitRadius"/> gives.</summary>
        private const float SojOrbitRadius = 6000f;

        private static RiskGrid _stationGrid;
        private static int _stationBand;
        private static readonly Func<XZ, float> StationRisk = p => _stationGrid.RiskAt(p.X, p.Z, _stationBand);

        private static TerrainGrid _sightGrid;
        private static XZ _sightTarget;
        private static float _sightHeight;
        private static float _sightAltitude;
        private static readonly Func<XZ, bool> StationSees =
            p => _sightGrid.HasLineOfSight(_sightTarget.X, _sightHeight, _sightTarget.Z, p.X, _sightAltitude, p.Z);

        /// <summary>JS1: the view of a jammer's target over the terrain from the altitude of the orbit; null = no terrain map or switched off.</summary>
        private static Func<XZ, bool> SightOf(DirectorState s, Unit unit, XZ target, float altitude)
        {
            TerrainGrid dem = TerrainMap.Grid;
            if (dem == null || DirectorConfig.JamStationTerrain == null || !DirectorConfig.JamStationTerrain.Value)
            {
                return null;
            }
            _sightGrid = dem;
            _sightTarget = target;
            _sightAltitude = altitude;
            // An aircraft where the faction knows it; a radar on the ground above the cell of the map, its mast included.
            _sightHeight = unit is Aircraft && s.Hq.trackingDatabase.TryGetValue(unit.persistentID, out TrackingInfo info) && info != null
                ? info.GetPosition().y
                : Mathf.Max(0f, dem.SampleHeight(target.X, target.Z)) + RadarMastMeters;
            return StationSees;
        }

        private const float RadarMastMeters = 15f;

        /// <summary>
        /// An orbit from which a pod blinds the radar without entering a hot zone. False = none on the own side: this radar is left alone.
        /// <paramref name="r"/> (may be null) remembers the station, so that it stays put while it is good.
        /// </summary>
        private static bool TrySojStation(DirectorState s, MissionRequest r, uint targetId, XZ targetPos, out XZ station)
        {
            station = targetPos;
            if (targetId == 0 || !UnitRegistry.TryGetUnit(new PersistentID { Id = targetId }, out Unit unit) || unit == null || unit.disabled)
            {
                return false;
            }
            float altitude = DirectorConfig.AwacsAltitude != null ? DirectorConfig.AwacsAltitude.Value : 7620f;
            float standoff = JamStation.Standoff(JammerBook.EffectiveRange(unit), altitude, SojOrbitRadius);
            XZ home = NearestAirbase(s.Hq, targetPos);
            _stationGrid = RiskConfig.On ? RiskMap.GridOf(s.Hq) : null;
            _stationBand = RiskConfig.Bands.Of(altitude);
            bool keep = r != null && r.JamHoldFor == targetId;
            float alr = DirectorConfig.AlrOf(MissionType.Soj);
            Func<XZ, float> risk = _stationGrid != null ? StationRisk : NoRisk;
            XZ previous = keep ? r.JamHold : default;
            Func<XZ, bool> sees = SightOf(s, unit, targetPos, altitude);
            bool found = unit is Aircraft
                ? JamStation.TryFindMoving(targetPos, home, standoff, SojOrbitRadius, alr, risk, MapInfo.SizeX, MapInfo.SizeZ, keep, previous, out station, sees)
                : JamStation.TryFind(targetPos, home, standoff, SojOrbitRadius, alr, risk, MapInfo.SizeX, MapInfo.SizeZ, keep, previous, out station, sees);
            _stationGrid = null;
            _sightGrid = null;
            if (r != null)
            {
                r.JamHoldFor = found ? targetId : 0u;
                r.JamHold = station;
            }
            return found;
        }

        /// <summary>Where the faction knows a jammer's target to be, ground radar or aircraft. False = destroyed or not known.</summary>
        private static bool TryJamTargetPos(DirectorState s, uint id, out XZ pos)
        {
            pos = default;
            if (id == 0 || !UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit unit) || unit == null || unit.disabled)
            {
                return false;
            }
            if (KnownGround.TryGetValue(id, out Known known))
            {
                pos = known.Pos;
                return true;
            }
            return TryTrackedPos(s, id, out pos);
        }

        private static bool TryTrackedPos(DirectorState s, uint id, out XZ pos)
        {
            pos = default;
            if (!s.Hq.trackingDatabase.TryGetValue(new PersistentID { Id = id }, out TrackingInfo info) || info == null)
            {
                return false;
            }
            GlobalPosition p = info.GetPosition();
            pos = new XZ(p.x, p.z);
            return true;
        }

        private const double SojStationTraceSeconds = 10.0;
        private static readonly Dictionary<uint, double> LastSojTrace = new Dictionary<uint, double>();

        /// <summary>How far a jammer is from the radar it was sent to, and whether it jams it (every 10 s).</summary>
        private static void TraceSojStation(DirectorState s, Package pkg, uint botId, uint targetId, bool known, XZ target, XZ station, double now)
        {
            if (LastSojTrace.TryGetValue(botId, out double at) && now - at < SojStationTraceSeconds)
            {
                return;
            }
            BotState bot = BotRegistry.FindById(botId);
            if (bot == null || bot.Aircraft == null || bot.DeathReported)
            {
                return;
            }
            LastSojTrace[botId] = now;
            UnitRegistry.TryGetUnit(new PersistentID { Id = targetId }, out Unit unit);
            Brain.AuxState aux = bot.Brain.Aux;
            bool jams = false;
            for (int i = 0; aux.JamActive && i < aux.JamCount && i < aux.JamIds.Length; i++)
            {
                jams |= aux.JamIds[i] == targetId;
            }
            GlobalPosition p = bot.Aircraft.GlobalPosition();
            var self = new XZ(p.x, p.z);
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.SojStation);
            e.Faction = s.Name;
            e.A = unit is Aircraft ? "aircraft" : "ground";
            e.B = known ? "known" : "lost";
            e.I0 = targetId;
            e.I1 = pkg.Id;
            e.I2 = jams ? 1 : 0;
            e.F0 = known ? (float)XZ.Distance(self, target) : float.NaN;
            e.F1 = unit != null ? JammerBook.EffectiveRange(unit) : float.NaN;
            e.F2 = (float)XZ.Distance(self, station);
            e.F3 = known ? (float)XZ.Distance(station, target) : float.NaN;
            e.F4 = p.y;
            Func<XZ, bool> sees = known && unit != null ? SightOf(s, unit, target, DirectorConfig.AwacsAltitude.Value) : null;
            if (sees != null)
            {
                e.F5 = JamStation.InSight(station, SojOrbitRadius, sees);
                _sightGrid = null;
            }
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>Known position of the air defence that covers the request's target.</summary>
        private static XZ ThreatPos(DirectorState s, MissionRequest r)
        {
            return TryTrackedPos(s, r.ThreatId, out XZ pos) ? pos : r.TargetPos;
        }

        private static readonly Func<XZ, float> NoRisk = p => 0f;

        /// <summary>Where a jammer waits when its radar can no longer be reached safely: behind the own airbase nearest to it.</summary>
        private static XZ SojRetreat(DirectorState s, XZ targetPos)
        {
            XZ home = NearestAirbase(s.Hq, targetPos);
            return SafeAwacsOrbit(s.Hq, home, FarthestAirbase(s.Hq, targetPos, home));
        }

        /// <summary>
        /// The oldest package other than that of <paramref name="exceptRequestId"/> whose stand-off jammer is sent to this radar, or null.
        /// One jammer per radar: a second one adds nothing.
        /// </summary>
        private static Package JammerOn(DirectorState s, uint radarId, int exceptRequestId)
        {
            if (radarId == 0)
            {
                return null;
            }
            for (int i = 0; i < s.Packages.Count; i++) // in order of creation
            {
                Package pkg = s.Packages[i];
                if (pkg.Request.Id == exceptRequestId)
                {
                    continue;
                }
                for (int k = 0; k < pkg.Members.Count; k++)
                {
                    Member m = pkg.Members[k];
                    if (m.Role != MissionType.Soj || m.A.TargetId != radarId)
                    {
                        continue;
                    }
                    BotState bot = BotRegistry.FindById(m.BotId);
                    if (bot != null && !bot.DeathReported && ReferenceEquals(bot.Assignment, m.A))
                    {
                        return pkg;
                    }
                }
            }
            return null;
        }

        /// <summary>A radar left to a jammer on another task.</summary>
        internal struct StationCover
        {
            public uint BotId;
            /// <summary>When the jammer last reached the radar and somebody asked for it.</summary>
            public double GoodAt;
        }

        private static readonly List<uint> CoverScratch = new List<uint>(8);

        /// <summary>
        /// The aircraft of another request that jams this radar from its own station, an AWACS with pods or a stand-off jammer, or 0. It is
        /// booked for the radar while somebody asks. <see cref="JammerOn"/> knows only the jammer sent to this very radar.
        /// </summary>
        private static uint ClaimCover(DirectorState s, uint radarId, int exceptRequestId, double now)
        {
            if (radarId == 0 || !DirectorConfig.JamCoverByStations.Value || !TryJamTargetPos(s, radarId, out XZ radar))
            {
                return 0;
            }
            ForgetCovers(s, now);
            float standoff = CoverStandoff(radarId);
            if (s.JamCovers.TryGetValue(radarId, out StationCover c))
            {
                if (TryCoverOrbit(s, c.BotId, exceptRequestId, out XZ at))
                {
                    if (JamCover.Reaches(at, radar, standoff, was: true))
                    {
                        c.GoodAt = now;
                        s.JamCovers[radarId] = c;
                    }
                    return c.BotId; // out of reach: ForgetCovers ends it after a while
                }
                if (TryCoverOrbit(s, c.BotId, 0, out _))
                {
                    return 0; // the asking request's own jammer
                }
                EndCover(s, radarId, c, "lost");
            }
            uint bot = CoverFor(s, radar, standoff, exceptRequestId, needRoom: true);
            if (bot != 0)
            {
                s.JamCovers[radarId] = new StationCover { BotId = bot, GoodAt = now };
                TraceCover(s, "on", radarId, bot, exceptRequestId);
            }
            return bot;
        }

        /// <summary>A jammer of another request reaches this radar from its station; nothing is booked.</summary>
        /// <param name="needRoom">Only one that can take another radar.</param>
        private static bool Covered(DirectorState s, uint radarId, XZ radar, int exceptRequestId, bool needRoom)
        {
            if (!DirectorConfig.JamCoverByStations.Value)
            {
                return false;
            }
            return (s.JamCovers.TryGetValue(radarId, out StationCover c) && TryCoverOrbit(s, c.BotId, exceptRequestId, out _))
                || CoverFor(s, radar, CoverStandoff(radarId), exceptRequestId, needRoom) != 0;
        }

        private static float CoverStandoff(uint radarId)
        {
            return UnitRegistry.TryGetUnit(new PersistentID { Id = radarId }, out Unit unit) && unit != null
                ? JamStation.Standoff(JammerBook.EffectiveRange(unit), DirectorConfig.AwacsAltitude.Value, SojOrbitRadius) : 0f;
        }

        /// <summary>The nearest jammer whose orbit reaches the radar.</summary>
        private static uint CoverFor(DirectorState s, XZ radar, float standoff, int exceptRequestId, bool needRoom)
        {
            uint best = 0;
            double bestDist = double.MaxValue;
            for (int i = 0; i < s.Packages.Count; i++)
            {
                Package pkg = s.Packages[i];
                for (int k = 0; k < pkg.Members.Count && pkg.Request.Id != exceptRequestId; k++)
                {
                    Member m = pkg.Members[k];
                    if (!TryOrbitOf(pkg, m, out XZ orbit) || !JamCover.Reaches(orbit, radar, standoff, was: false))
                    {
                        continue;
                    }
                    double d = XZ.Distance(orbit, radar);
                    if (d < bestDist && (!needRoom || JamCover.HasRoom(RadarsHeld(s, m), DirectorConfig.JamRadarsPerAircraft.Value)))
                    {
                        bestDist = d;
                        best = m.BotId;
                    }
                }
            }
            return best;
        }

        private static int RadarsHeld(DirectorState s, Member m)
        {
            int n = m.Role == MissionType.Soj ? 1 : 0;
            foreach (KeyValuePair<uint, StationCover> pair in s.JamCovers)
            {
                n += pair.Value.BotId == m.BotId ? 1 : 0;
            }
            return n;
        }

        private static bool TryCoverOrbit(DirectorState s, uint botId, int exceptRequestId, out XZ orbit)
        {
            orbit = default;
            for (int i = 0; i < s.Packages.Count; i++)
            {
                Package pkg = s.Packages[i];
                for (int k = 0; k < pkg.Members.Count && pkg.Request.Id != exceptRequestId; k++)
                {
                    if (pkg.Members[k].BotId == botId && TryOrbitOf(pkg, pkg.Members[k], out orbit))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// The orbit of an AWACS or stand-off jammer with pods that stays there and is not far from it. False also for one that waits at a
        /// rendezvous, goes home, or carries weapons against ground targets.
        /// </summary>
        private static bool TryOrbitOf(Package pkg, Member m, out XZ orbit)
        {
            orbit = default;
            MissionRequest r = pkg.Request;
            if (m.Role == MissionType.Awacs)
            {
                orbit = r.TargetPos;
            }
            else if (m.Role == MissionType.Soj && r.JamHoldFor != 0 && r.JamHoldFor == m.A.TargetId)
            {
                orbit = r.JamHold;
            }
            else
            {
                return false;
            }
            BotState bot = BotRegistry.FindById(m.BotId);
            if (bot == null || bot.DeathReported || bot.Aircraft == null || bot.Aircraft.disabled || !ReferenceEquals(bot.Assignment, m.A)
                || LeavesStation(bot))
            {
                return false;
            }
            Capability cap = CapabilityReader.Of(bot.Aircraft);
            return cap.Jammer && cap.AgStores == 0 && cap.ArmStores == 0
                && JamCover.Arrives(XZ.Distance(BotPos(m.BotId, orbit), orbit), bot.Aircraft.speed);
        }

        private static void ForgetCovers(DirectorState s, double now)
        {
            CoverScratch.Clear();
            foreach (KeyValuePair<uint, StationCover> pair in s.JamCovers)
            {
                if (!JamCover.Holds(now, pair.Value.GoodAt))
                {
                    CoverScratch.Add(pair.Key);
                }
            }
            for (int i = 0; i < CoverScratch.Count; i++)
            {
                EndCover(s, CoverScratch[i], s.JamCovers[CoverScratch[i]], "end");
            }
        }

        private static void EndCover(DirectorState s, uint radarId, StationCover c, string why)
        {
            s.JamCovers.Remove(radarId);
            TraceCover(s, why, radarId, c.BotId, 0);
        }

        /// <summary>"on" = booked, "end" = out of reach or no longer asked for, "lost" = the jammer is gone or goes home.</summary>
        private static void TraceCover(DirectorState s, string state, uint radarId, uint botId, int requestId)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.JamCover);
            e.Faction = s.Name;
            e.A = state;
            e.I0 = radarId;
            e.I1 = requestId;
            e.F0 = TryJamTargetPos(s, radarId, out XZ radar) && TryCoverOrbit(s, botId, 0, out XZ orbit) ? (float)XZ.Distance(orbit, radar) : float.NaN;
            TraceLog.Emit(ref e, BotRegistry.FindById(botId));
        }

        /// <summary>
        /// The most urgent open jam request that has a safe station and no jammer of another package
        /// (<paramref name="forRequest"/>: the request that asks, may be null).
        /// </summary>
        private static bool TryGetSafeJamRequest(DirectorState s, MissionRequest forRequest, double now, out JamRequest best, out XZ station)
        {
            best = default;
            station = default;
            JamRequestBoard board = JamCoordinator.BoardOf(s.Hq, create: false);
            if (board == null)
            {
                return false;
            }
            bool any = false;
            IReadOnlyList<JamRequest> items = board.Items;
            for (int i = 0; i < items.Count; i++)
            {
                JamRequest jr = items[i];
                if (now >= jr.ExpiresAt || jr.IsServiced(now) || (any && jr.Priority <= best.Priority)
                    || JammerOn(s, jr.TargetId, forRequest != null ? forRequest.Id : 0) != null
                    || Covered(s, jr.TargetId, jr.Pos, forRequest != null ? forRequest.Id : 0, needRoom: true)
                    || !TrySojStation(s, null, jr.TargetId, jr.Pos, out XZ at))
                {
                    continue;
                }
                any = true;
                best = jr;
                station = at;
            }
            return any;
        }

        /// <summary>One AWACS station: its place, its two request slots that take turns, and the aircraft that flies it.</summary>
        internal sealed class AwacsPost
        {
            public readonly string[] TaskIds;
            public AwacsStation Station;
            /// <summary>The request slot (0 / 1) that must be filled now.</summary>
            public int Slot;
            /// <summary>The last aircraft on this station: diverted against a Piledriver, it still belongs here.</summary>
            public uint LastBotId;
            /// <summary>Since when nobody flies it, NaN = manned or not wanted.</summary>
            public double EmptySince = double.NaN;
            public double NextWaitTraceAt;
            /// <summary>The place last written to the trace.</summary>
            public AwacsStation Traced;

            // Jammed (AwacsJamEscape): who, when last, and where the orbit is meanwhile.
            public uint JammerId;
            public double JammedAt = double.NegativeInfinity;
            public bool JamMoved;
            public XZ JamOrbit;
            public string JamState;
            public double NextJamTraceAt;

            public readonly AwacsStandoffState Standoff = new AwacsStandoffState();
            public string StandoffState;

            public AwacsPost(string taskId, string reliefTaskId)
            {
                TaskIds = new[] { taskId, reliefTaskId };
            }
        }

        private static readonly List<StationBase> OwnBases = new List<StationBase>(16);
        private static readonly List<StationBase> EnemyBases = new List<StationBase>(16);

        /// <summary>
        /// One AWACS behind the front, and once it is manned a second one above own high-value objects the first does not cover, or on the
        /// other flank of a wide front. An aircraft keeps its station; a station whose aircraft was diverted against a Piledriver asks for no other one.
        /// </summary>
        private static void ProduceAwacs(DirectorState s, XZ home, float limit, float weight, double now)
        {
            ReadBases(s.Hq);
            BudgetPosture posture = DirectorEconomy.GetCachedContext(s.Hq).Posture;
            bool economyOk = !EconomyConfig.Enabled || (posture != BudgetPosture.Austerity && posture != BudgetPosture.Frugal);
            AwacsPost first = s.AwacsPosts[0];
            AwacsPost second = s.AwacsPosts[1];
            bool live0 = Manned(s, first);
            bool live1 = Manned(s, second);
            bool roomForSecond = DirectorConfig.AwacsSecondStation.Value && limit >= DirectorConfig.AwacsSecondStationMinLimit.Value;
            List<HvtPoint> hvts = DirectorConfig.AwacsCoverHvts.Value ? FriendlyHvtPoints : null;
            AwacsStations.Update(OwnBases, EnemyBases, hvts, roomForSecond || live1, DirectorConfig.AwacsStationSeparation.Value,
                ref first.Station, ref second.Station);
            if (!first.Station.Valid)
            {
                first.Station = new AwacsStation { Valid = true, BaseId = 0, Orbit = home, Rear = home };
            }
            TraceAwacsPlan(s, first);
            TraceAwacsPlan(s, second);
            bool useSecond = second.Station.Valid && (live1 || (live0 && roomForSecond && economyOk));
            ChooseLaserPost(s, live0, useSecond, live1, now);
            RequestAwacs(s, first, 180f * weight, live0, now);
            if (useSecond)
            {
                RequestAwacs(s, second, 120f * weight, live1, now);
            }
            else
            {
                second.EmptySince = double.NaN;
            }
        }

        private const double PlanTraceMeters = 5000.0;

        /// <summary>A station got another place: which one, and how much of the own high-value objects both stations cover now.</summary>
        private static void TraceAwacsPlan(DirectorState s, AwacsPost post)
        {
            AwacsStation st = post.Station;
            AwacsStation old = post.Traced;
            if (st.Valid == old.Valid && (!st.Valid || (st.Kind == old.Kind && XZ.Distance(st.Orbit, old.Orbit) < PlanTraceMeters)))
            {
                return;
            }
            post.Traced = st;
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.AwacsPlan);
            e.Faction = s.Name;
            e.A = !st.Valid ? "none" : st.Kind == AwacsStationKind.Hvt ? "hvt" : st.Kind == AwacsStationKind.Flank ? "flank" : "front";
            e.I0 = StationNumber(s, post);
            if (st.Valid)
            {
                e.F0 = (float)st.Orbit.X;
                e.F1 = (float)st.Orbit.Z;
            }
            e.F2 = AwacsStations.CoveredWeight(FriendlyHvtPoints, s.AwacsPosts[0].Station, s.AwacsPosts[1].Station, out float total);
            e.F3 = total;
            TraceLog.Emit(ref e, null);
        }

        private static void ReadBases(FactionHQ hq)
        {
            OwnBases.Clear();
            EnemyBases.Clear();
            foreach (Airbase ab in hq.GetAirbases())
            {
                if (ab != null && ab.center != null && !ab.disabled)
                {
                    OwnBases.Add(StationBaseOf(ab));
                }
            }
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab != null && ab.center != null && !ab.disabled && ab.CurrentHQ != null && ab.CurrentHQ != hq)
                {
                    EnemyBases.Add(StationBaseOf(ab));
                }
            }
        }

        private static StationBase StationBaseOf(Airbase ab)
        {
            GlobalPosition p = ab.center.GlobalPosition();
            return new StationBase(ab.GetInstanceID(), new XZ(p.x, p.z));
        }

        private static bool Manned(DirectorState s, AwacsPost post)
        {
            AwacsSlot(s, post, 0, out bool live0, out _);
            AwacsSlot(s, post, 1, out bool live1, out _);
            return live0 || live1;
        }

        /// <summary>
        /// Keeps one AWACS on the station all the time: asks for a replacement at once after a loss, and for a relief before the aircraft on
        /// station has to go home (<see cref="StationRelief"/>).
        /// </summary>
        private static void RequestAwacs(DirectorState s, AwacsPost post, float priority, bool manned, double now)
        {
            s.AwacsStationsWanted++;
            if (!manned && OnBmdDuty(s, post.LastBotId))
            {
                post.EmptySince = double.NaN;
                return;
            }
            XZ orbit = MapBounds.Clamp(SafeAwacsOrbit(s.Hq, post.Station.Orbit, post.Station.Rear), MapInfo.SizeX, MapInfo.SizeZ);
            orbit = OutOfJamming(s, post, AwayFromFighters(s, post, orbit, now), now);
            AwacsSlot(s, post, 0, out bool live0, out bool leaving0);
            AwacsSlot(s, post, 1, out bool live1, out bool leaving1);
            // The laser station: a weaker AWACS is relieved by one with a strong laser and holds the station until that one is there.
            bool laser = s.LaserPost >= 0 && ReferenceEquals(post, s.AwacsPosts[s.LaserPost]);
            bool weak0 = laser && live0 && !StrongIn(s, post, 0, orbit, out _);
            bool weak1 = laser && live1 && !StrongIn(s, post, 1, orbit, out _);
            StrongIn(s, post, 0, orbit, out bool arrived0);
            StrongIn(s, post, 1, orbit, out bool arrived1);
            live0 &= !(weak0 && arrived1);
            live1 &= !(weak1 && arrived0);
            leaving0 |= weak0;
            leaving1 |= weak1;
            int slot = StationRelief.NextSlot(post.Slot, live0, leaving0, live1, leaving1);
            if (slot != post.Slot)
            {
                post.Slot = slot;
                LogDecision(s, DecisionCategory.Request, DecisionTone.Neutral, 0, 0, 0, "AWACS relief",
                    weak0 || weak1 ? "The station needs a strong laser against Piledrivers" : "The AWACS on station is about to leave");
            }
            MissionRequest wanted = null;
            for (int i = 0; i < 2; i++)
            {
                if (slot == i || (i == 0 ? live0 : live1))
                {
                    MissionRequest r = Upsert(s, MissionType.Awacs, 0, post.TaskIds[i], orbit, priority, RequestSource.Director, now, matchByTaskId: true);
                    r.NeedLaser = laser && slot == i;
                    r.LaserOnly = r.NeedLaser && (i == 0 ? weak1 : weak0);
                    r.EmptyStation = slot == i && (!manned || r.LaserOnly);
                    if (slot == i)
                    {
                        wanted = r;
                    }
                }
            }
            TraceAwacsWait(s, post, wanted, manned, now);
        }

        /// <summary>The orbit moved back from known enemy fighters that fly at it (<see cref="AwacsStandoff"/>).</summary>
        private static XZ AwayFromFighters(DirectorState s, AwacsPost post, XZ orbit, double now)
        {
            AwacsStandoffState state = post.Standoff;
            XZ before = state.Moved ? state.Point : orbit;
            _stationGrid = RiskConfig.On ? RiskMap.GridOf(s.Hq) : null;
            _stationBand = RiskBands.General;
            XZ point = AwacsStandoff.Orbit(orbit, post.Station.Rear, EnemyAir, DirectorConfig.AwacsStandoff.Value, DirectorConfig.AlrAwacs.Value,
                _stationGrid != null ? StationRisk : NoRisk, MapInfo.SizeX, MapInfo.SizeZ, now, state);
            _stationGrid = null;
            string action = state.Moved ? "move" : double.IsNaN(state.Distance) ? null : "stay";
            if (action != post.StandoffState || (state.Moved && XZ.Distance(before, point) > 1000.0))
            {
                var e = TraceEvent.Of(Subsystem.Director, TraceKind.AwacsStandoff);
                e.Faction = s.Name;
                e.A = action ?? "back";
                e.I0 = state.ThreatId;
                e.I1 = StationNumber(s, post);
                e.F0 = (float)state.Distance;
                e.F1 = (float)XZ.Distance(orbit, point);
                e.F2 = state.ThreatId != 0 && TryTrackedPos(s, state.ThreatId, out XZ threat) ? (float)XZ.Distance(point, threat) : float.NaN;
                TraceLog.Emit(ref e, post.LastBotId != 0 ? BotRegistry.FindById(post.LastBotId) : null);
            }
            post.StandoffState = action;
            return point;
        }

        /// <summary>
        /// The orbit moved away from the jammer that blinds the AWACS of this station, while that takes it out of the jamming
        /// (<see cref="AwacsJamEscape"/>). Only a jammer whose position the faction knows.
        /// </summary>
        private static XZ OutOfJamming(DirectorState s, AwacsPost post, XZ orbit, double now)
        {
            BotState bot = post.LastBotId != 0 ? BotRegistry.FindById(post.LastBotId) : null;
            if (!DirectorConfig.AwacsJamEscape.Value || bot == null || bot.DeathReported || bot.Aircraft == null || bot.Aircraft.disabled)
            {
                post.JamMoved = false;
                post.JammerId = 0;
                post.JamState = null;
                return orbit;
            }
            if (bot.JammedById != 0 && bot.JammedAt > post.JammedAt)
            {
                post.JammerId = bot.JammedById;
                post.JammedAt = bot.JammedAt;
            }
            if (post.JammerId == 0)
            {
                return orbit;
            }
            bool alive = UnitRegistry.TryGetUnit(new PersistentID { Id = post.JammerId }, out Unit jammer) && jammer != null && !jammer.disabled;
            float range = JammerBook.EffectiveRange(bot.Aircraft);
            GlobalPosition p = bot.Aircraft.GlobalPosition();
            XZ jammerPos = default;
            double distance = double.NaN;
            string state;
            bool moved = false;
            XZ point = orbit;
            if (AwacsJamEscape.ShouldReturn(alive, now - post.JammedAt))
            {
                state = "back";
            }
            else if (!TryTrackedPos(s, post.JammerId, out jammerPos))
            {
                state = "unknown";
            }
            else
            {
                distance = XZ.Distance(new XZ(p.x, p.z), jammerPos);
                if (!AwacsJamEscape.CanGetOut(distance, range, DirectorConfig.AwacsJamEscapeDepth.Value, post.JamMoved))
                {
                    state = "deep";
                }
                else
                {
                    _stationGrid = RiskConfig.On ? RiskMap.GridOf(s.Hq) : null;
                    _stationBand = RiskBands.General;
                    moved = AwacsJamEscape.TryFind(orbit, jammerPos, range, AwacsOrbitRadius, DirectorConfig.AwacsJamEscapeMaxShift.Value,
                        DirectorConfig.AlrAwacs.Value, _stationGrid != null ? StationRisk : NoRisk, MapInfo.SizeX, MapInfo.SizeZ,
                        post.JamMoved, post.JamOrbit, out point);
                    _stationGrid = null;
                    state = moved ? "move" : "stay";
                }
            }
            post.JamMoved = moved;
            post.JamOrbit = point;
            if (state != post.JamState || (state != "back" && now >= post.NextJamTraceAt))
            {
                post.NextJamTraceAt = now + AwacsJamTraceSeconds;
                var e = TraceEvent.Of(Subsystem.Director, TraceKind.AwacsJam);
                e.Faction = s.Name;
                e.A = state;
                e.B = state == post.JamState ? "same" : "new";
                e.I0 = post.JammerId;
                e.I1 = StationNumber(s, post);
                e.F0 = (float)distance;
                e.F1 = range;
                e.F2 = (float)XZ.Distance(orbit, point);
                e.F3 = (float)(now - post.JammedAt);
                TraceLog.Emit(ref e, bot);
            }
            post.JamState = state;
            if (state == "back")
            {
                post.JammerId = 0;
                post.JamState = null;
            }
            return point;
        }

        /// <summary>As flown by <see cref="DirectorSteer.Steer"/>.</summary>
        private const float AwacsOrbitRadius = 6000f;
        private const double AwacsJamTraceSeconds = 10.0;

        /// <summary>The aircraft that flies this request slot of the station, or null.</summary>
        private static BotState AwacsIn(DirectorState s, AwacsPost post, int slot)
        {
            for (int i = 0; i < s.Packages.Count; i++)
            {
                Package pkg = s.Packages[i];
                if (!string.Equals(pkg.Request.TaskId, post.TaskIds[slot], StringComparison.Ordinal))
                {
                    continue;
                }
                for (int k = 0; k < pkg.Members.Count; k++)
                {
                    BotState bot = BotRegistry.FindById(pkg.Members[k].BotId);
                    if (bot != null && !bot.DeathReported && bot.Aircraft != null && !bot.Aircraft.disabled)
                    {
                        return bot;
                    }
                }
            }
            return null;
        }

        private static void AwacsSlot(DirectorState s, AwacsPost post, int slot, out bool live, out bool leaving)
        {
            BotState bot = AwacsIn(s, post, slot);
            live = bot != null;
            leaving = live && LeavesStation(bot);
            if (live && !leaving)
            {
                post.LastBotId = bot.Id;
            }
        }

        /// <summary>This AWACS is a member of a laser package against Piledrivers.</summary>
        private static bool OnBmdDuty(DirectorState s, uint botId)
        {
            if (botId == 0)
            {
                return false;
            }
            for (int i = 0; i < s.Packages.Count; i++)
            {
                Package pkg = s.Packages[i];
                if (pkg.Request == null || !pkg.Request.LaserBmd || !IsMember(pkg, botId))
                {
                    continue;
                }
                BotState b = BotRegistry.FindById(botId);
                return b != null && !b.DeathReported && b.Aircraft != null;
            }
            return false;
        }

        private const double AwacsWaitTraceSeconds = 30.0;

        /// <summary>How long a station has had no AWACS, what the last launch attempt failed on, and the AWACS that is still on the ground.</summary>
        private static void TraceAwacsWait(DirectorState s, AwacsPost post, MissionRequest r, bool manned, double now)
        {
            if (manned || r == null)
            {
                post.EmptySince = double.NaN;
                return;
            }
            if (double.IsNaN(post.EmptySince))
            {
                post.EmptySince = now;
                post.NextWaitTraceAt = now;
            }
            if (now < post.NextWaitTraceAt)
            {
                return;
            }
            post.NextWaitTraceAt = now + AwacsWaitTraceSeconds;
            int free = SortieFactory.FreeSlots(s.Hq, out _);
            EconomyContext eco = DirectorEconomy.GetContext(s.Hq);
            BotState ground = GroundedAwacs(s.Hq);
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.AwacsWait);
            e.Faction = s.Name;
            e.A = ground == null ? (SortieFactory.HasPending(s.Hq, r.Id) ? "launching" : "none")
                : AI.Airfield.RunwayControl.IsDeparting(ground.Pilot) ? "departing" : "parked";
            e.B = SortieFactory.LastBlockOf(s.Hq);
            e.C = eco.HoldAwacsPurchase ? "hold" : null;
            e.I0 = StationNumber(s, post);
            e.I1 = r.Id;
            e.I2 = ground != null ? (int)ground.Id : 0;
            e.F0 = (float)(now - post.EmptySince);
            e.F1 = free;
            e.F2 = eco.Balance;
            TraceLog.Emit(ref e, null);
        }

        private static int StationNumber(DirectorState s, AwacsPost post) => ReferenceEquals(post, s.AwacsPosts[0]) ? 1 : 2;

        /// <summary>1 or 2 = the station of this AWACS request, 0 = not a station.</summary>
        private static int StationNumber(string taskId)
        {
            return taskId == SupportAwacs || taskId == SupportAwacsRelief ? 1
                : taskId == SupportAwacsB || taskId == SupportAwacsReliefB ? 2 : 0;
        }

        /// <summary>An own AWACS without a task near the ground: it taxies out, or it is parked.</summary>
        private static BotState GroundedAwacs(FactionHQ hq)
        {
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (b.IsDirectorCombatant && !b.DeathReported && b.Assignment == null && b.Pilot != null && b.Aircraft != null && !b.Aircraft.disabled
                    && b.Aircraft.NetworkHQ == hq && b.Aircraft.radarAlt < 30f && AI.Tactics.PilotProfile.Loadout(b).IsAwacs)
                {
                    return b;
                }
            }
            return null;
        }

        /// <summary>How many bought AWACS the stations justify now.</summary>
        internal static int AwacsStationsWanted(FactionHQ hq)
        {
            DirectorState s = StateOf(hq);
            return s != null ? Math.Max(1, s.AwacsStationsWanted) : 1;
        }

        /// <summary>The AWACS goes home now or before a relief launched now could take over. Stays true once it was true.</summary>
        internal static bool LeavesStation(BotState bot)
        {
            if (!bot.LeavesStation)
            {
                Brain.FuelState f = bot.Brain.Fuel;
                bot.LeavesStation = bot.Brain.ShouldRtb
                    || StationRelief.FuelRunsOut(bot.Aircraft.GetFuelLevel(), f.Bingo, f.BurnPerSecond, DirectorConfig.AwacsReliefSeconds.Value);
            }
            return bot.LeavesStation;
        }
    }
}
