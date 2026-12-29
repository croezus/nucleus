using System;
using System.Collections.Generic;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;

namespace Nucleus.AI.Director
{
    /// <summary>The AWACS on station defends against Piledrivers with its laser (<see cref="LaserDuty"/>).</summary>
    internal static partial class FactionDirector
    {
        internal sealed class LaserDutyState
        {
            /// <summary>The AWACS that has the duty, 0 = none.</summary>
            public uint BotId;
            public bool HasAim;
            public XZ Aim;
            /// <summary>Where the salvo was when the aim point was chosen: the duty point must not wander with the missiles.</summary>
            public XZ Salvo;
            public uint MissileId;
            public double SeenAt = double.NegativeInfinity;
            public double Since;
            public double NextRefusalTraceAt;
        }

        private const string DutyRisk = "risk";
        private const double DutyRefusalTraceSeconds = 30.0;

        private static readonly List<XZ> PiledriverAims = new List<XZ>(16);
        private static readonly List<LaserDutyCandidate> DutyCandidates = new List<LaserDutyCandidate>(2);
        private static readonly List<(MissionRequest Request, BotState Bot, Assignment Task)> DutyAwacs =
            new List<(MissionRequest, BotState, Assignment)>(2);

        /// <summary>
        /// Moves the orbit of one AWACS to where its laser covers the point the Piledrivers fly at. Runs after the producers have written the
        /// normal orbits and before the packages take their anchors from them.
        /// </summary>
        private static void UpdateLaserDuty(DirectorState s, double now)
        {
            LaserDutyState d = s.LaserDuty;
            bool tracked = ReadPiledriverAim(d, now);
            if (!d.HasAim)
            {
                return;
            }
            if (now - d.SeenAt > LaserDuty.HoldSeconds)
            {
                EndDuty(s, d, "over", now);
                d.HasAim = false;
                return;
            }
            ReadDutyAwacs(s);
            int i = LaserDuty.Choose(DutyCandidates, d.BotId, d.Aim, d.Salvo, out XZ point, out string reason);
            if (i >= 0 && !SafeDutyPoint(s.Hq, DutyCandidates[i].Station, ref point))
            {
                i = -1;
                reason = DutyRisk;
            }
            if (i < 0)
            {
                reason = reason ?? "no_awacs";
                EndDuty(s, d, reason, now);
                if (tracked && now >= d.NextRefusalTraceAt)
                {
                    d.NextRefusalTraceAt = now + DutyRefusalTraceSeconds;
                    TraceDuty(s, d, DutyAwacs.Count > 0 ? DutyAwacs[0].Bot : null, "refused", reason, float.NaN, now);
                }
                return;
            }
            var duty = DutyAwacs[i];
            float moved = (float)XZ.Distance(DutyCandidates[i].Station, point);
            duty.Request.TargetPos = point;
            duty.Task.LaserDuty = true;
            if (d.BotId == duty.Bot.Id)
            {
                return;
            }
            EndDuty(s, d, "relieved", now);
            d.BotId = duty.Bot.Id;
            d.Since = now;
            TraceDuty(s, d, duty.Bot, "start", null, moved, now);
            LogDecision(s, DecisionCategory.Request, DecisionTone.Neutral, duty.Request.Id, 0, duty.Bot.Id, "AWACS on missile defence",
                "Its laser covers the point the Piledrivers fly at");
        }

        /// <summary>Refreshes the point to defend from the tracked Piledrivers. False = none threatens anything now.</summary>
        private static bool ReadPiledriverAim(LaserDutyState d, double now)
        {
            PiledriverAims.Clear();
            float urgent = float.PositiveInfinity;
            XZ aim = default;
            XZ pos = default;
            uint id = 0;
            bool on = DirectorConfig.Defence.Value && DirectorConfig.InterceptTbms.Value;
            for (int i = 0; on && i < EnemyTbms.Count; i++)
            {
                TbmContact t = EnemyTbms[i];
                if (!t.IsPiledriver
                    || !MissileIntercept.AimPoint(t.Pos, t.Vel, DefendPoints, MissileIntercept.DefaultPiledriverBmdRadiusMeters, true, out XZ a))
                {
                    continue;
                }
                PiledriverAims.Add(a);
                float tti = MissileIntercept.TtiSeconds(t.Pos, t.Vel, a, true);
                if (id == 0 || tti < urgent)
                {
                    urgent = tti;
                    aim = a;
                    pos = t.Pos;
                    id = t.Id;
                }
            }
            if (id == 0)
            {
                return false;
            }
            XZ chosen = LaserDuty.PickAim(d.HasAim, d.Aim, PiledriverAims, aim);
            if (!d.HasAim || !chosen.Equals(d.Aim))
            {
                d.Aim = chosen;
                d.Salvo = pos;
                d.HasAim = true;
            }
            d.MissileId = id;
            d.SeenAt = now;
            return true;
        }

        /// <summary>The AWACS flying the stations that are not about to leave, with their normal orbits.</summary>
        private static void ReadDutyAwacs(DirectorState s)
        {
            DutyCandidates.Clear();
            DutyAwacs.Clear();
            for (int i = 0; i < s.Packages.Count; i++)
            {
                Package pkg = s.Packages[i];
                if (StationNumber(pkg.Request.TaskId) == 0)
                {
                    continue;
                }
                for (int k = 0; k < pkg.Members.Count; k++)
                {
                    Member m = pkg.Members[k];
                    BotState bot = BotRegistry.FindById(m.BotId);
                    if (bot == null || bot.DeathReported || bot.Aircraft == null || bot.Aircraft.disabled || m.A == null)
                    {
                        continue;
                    }
                    m.A.LaserDuty = false;
                    if (LeavesStation(bot))
                    {
                        continue;
                    }
                    Capability cap = CapabilityReader.Of(bot.Aircraft);
                    DutyCandidates.Add(new LaserDutyCandidate
                    {
                        Id = bot.Id,
                        Station = pkg.Request.TargetPos,
                        LaserPowerKw = cap.PointDefense ? cap.LaserPowerKw : 0f,
                    });
                    DutyAwacs.Add((pkg.Request, bot, m.A));
                }
            }
        }

        /// <summary>Pulls the point back toward the station until the risk suits an AWACS. False = no useful safe place.</summary>
        private static bool SafeDutyPoint(FactionHQ hq, XZ station, ref XZ point)
        {
            XZ wanted = MapBounds.Clamp(point, MapInfo.SizeX, MapInfo.SizeZ);
            point = SafeAwacsOrbit(hq, wanted, station);
            RiskGrid grid = RiskConfig.On ? RiskMap.GridOf(hq) : null;
            if (grid == null)
            {
                return true;
            }
            float limit = Math.Max(DirectorConfig.AlrAwacs.Value, grid.RiskAt(station.X, station.Z, RiskBands.General));
            return XZ.Distance(wanted, point) <= LaserDuty.MaxPullBackMeters && grid.RiskAt(point.X, point.Z, RiskBands.General) <= limit;
        }

        private static void EndDuty(DirectorState s, LaserDutyState d, string reason, double now)
        {
            if (d.BotId == 0)
            {
                return;
            }
            BotState bot = BotRegistry.FindById(d.BotId);
            if (bot != null && bot.Assignment != null)
            {
                bot.Assignment.LaserDuty = false;
            }
            TraceDuty(s, d, bot, "end", reason, float.NaN, now);
            d.BotId = 0;
        }

        private static void TraceDuty(DirectorState s, LaserDutyState d, BotState bot, string action, string reason, float moved, double now)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.BmdDuty);
            e.Faction = s.Name;
            e.A = action;
            e.B = reason;
            e.I0 = (int)d.MissileId;
            e.I1 = PiledriverAims.Count;
            if (bot != null && bot.Aircraft != null)
            {
                GlobalPosition p = bot.Aircraft.GlobalPosition();
                e.F0 = (float)XZ.Distance(new XZ(p.x, p.z), d.Aim);
            }
            e.F1 = moved;
            e.F2 = action == "end" ? (float)(now - d.Since) : float.NaN;
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>How close the match is to strategic launches: the highest faction score against the mission's strategic threshold.</summary>
        internal static void ReadEscalation(out float escalation, out float strategicThreshold)
        {
            MissionManager m = NetworkSceneSingleton<MissionManager>.i;
            escalation = m != null ? m.currentEscalation : 0f;
            strategicThreshold = m != null ? m.strategicThreshold : float.PositiveInfinity;
        }

        /// <summary>A strong laser is needed on a station and has still to be launched.</summary>
        internal static bool LaserWanted(FactionHQ hq)
        {
            DirectorState s = StateOf(hq);
            return s != null && s.LaserWanted;
        }

        /// <summary>Whether a strong laser is needed, and which station has or gets it (<see cref="LaserDuty.PickPost"/>).</summary>
        private static void ChooseLaserPost(DirectorState s, bool live0, bool useSecond, bool live1, double now)
        {
            AwacsPost first = s.AwacsPosts[0];
            AwacsPost second = s.AwacsPosts[1];
            if (s.LaserNeed == LaserNeed.None)
            {
                s.LaserPost = -1;
                return;
            }
            var a = new LaserPost { Valid = true, Manned = live0, Strong = HasStrong(s, first), Orbit = first.Station.Orbit };
            var b = new LaserPost { Valid = useSecond, Manned = live1, Strong = HasStrong(s, second), Orbit = second.Station.Orbit };
            if (!a.Strong && !b.Strong && !s.LaserSupply && !LaserUnderway(s))
            {
                s.LaserPost = -1; // it cannot come: the stations keep the AWACS they have
                return;
            }
            s.LaserPost = LaserDuty.PickPost(in a, in b, s.LaserPost, s.LaserDuty.HasAim, s.LaserDuty.Aim);
        }

        /// <summary>Before the producers: the need for a strong laser, and whether one is there, on its way or can be launched.</summary>
        private static void ReadLaserNeed(DirectorState s, double now)
        {
            bool tracked = false;
            for (int i = 0; i < EnemyTbms.Count && !tracked; i++)
            {
                tracked = EnemyTbms[i].IsPiledriver;
            }
            ReadEscalation(out float escalation, out float threshold);
            bool on = DirectorConfig.Defence.Value && DirectorConfig.InterceptTbms.Value && DirectorConfig.AwacsEnabled.Value;
            s.LaserNeed = on ? LaserDuty.Need(escalation, threshold, DirectorConfig.TbmAwacsEscalationShare.Value, tracked,
                now - s.LastPiledriverAt, DirectorConfig.TbmAwacsMemorySeconds.Value) : LaserNeed.None;
            s.LaserWanted = s.LaserNeed != LaserNeed.None && !LaserOnStation(s) && !LaserUnderway(s);
            s.LaserSupply = s.LaserWanted && SortieFactory.CanSupplyLaser(s.Hq);
        }

        private static bool LaserOnStation(DirectorState s) => HasStrong(s, s.AwacsPosts[0]) || HasStrong(s, s.AwacsPosts[1]);

        /// <summary>An AWACS of this station has a strong laser and does not go home soon.</summary>
        private static bool HasStrong(DirectorState s, AwacsPost post)
            => StrongIn(s, post, 0, default, out _) || StrongIn(s, post, 1, default, out _);

        /// <summary>The same for one request slot; <paramref name="arrived"/>: it is near the orbit.</summary>
        private static bool StrongIn(DirectorState s, AwacsPost post, int slot, XZ orbit, out bool arrived)
        {
            arrived = false;
            BotState bot = AwacsIn(s, post, slot);
            if (bot == null || LeavesStation(bot) || !CapabilityReader.Of(bot.Aircraft).HasBmdLaser)
            {
                return false;
            }
            GlobalPosition p = bot.Aircraft.GlobalPosition();
            arrived = XZ.Distance(new XZ(p.x, p.z), orbit) <= LaserDuty.ArrivedMeters;
            return true;
        }

        /// <summary>An aircraft with a strong laser was ordered, taxies out, or has just taken off and waits for its task.</summary>
        private static bool LaserUnderway(DirectorState s)
        {
            if (SortieFactory.LaserPending(s.Hq))
            {
                return true;
            }
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState b = bots[i];
                if (b.IsDirectorCombatant && !b.DeathReported && b.Assignment == null && b.Aircraft != null && !b.Aircraft.disabled
                    && b.Aircraft.NetworkHQ == s.Hq && b.Pilot != null && !b.Brain.ShouldRtb && !b.UpgradeRtb
                    && (AI.Airfield.RunwayControl.IsDeparting(b.Pilot)
                        || (b.Pilot.AICombatState != null && ReferenceEquals(b.Pilot.currentState, b.Pilot.AICombatState)))
                    && CapabilityReader.Of(b.Aircraft).HasBmdLaser)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The next AWACS should be one with a strong laser (C-75 Mercator), if it can be paid for.</summary>
        private static bool PreferStrongLaser(DirectorState s, double now)
        {
            ReadEscalation(out float escalation, out float threshold);
            EconomyContext eco = DirectorEconomy.GetCachedContext(s.Hq);
            return LaserDuty.PreferStrongLaser(escalation, threshold, DirectorConfig.TbmAwacsEscalationShare.Value,
                eco.Enabled && eco.Posture == BudgetPosture.Flush, now - s.LastPiledriverAt, DirectorConfig.TbmAwacsMemorySeconds.Value);
        }
    }
}
