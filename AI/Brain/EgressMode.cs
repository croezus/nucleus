using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// Strike egress (phase 10 item 6, <c>Brain.Separate.Egress</c>; needs <c>RiskMap.Enabled</c>). Vanilla flies an air-to-ground
    /// attack to the release and on past the target: in 0.6.x NUC_PackageHot free A-19s launched from outside the IR SAM cover and then
    /// died inside it. Within 20 s of a release of a fire-and-forget surface weapon (any seeker but laser), or once the last own
    /// laser-guided weapon is gone (the designation is over), a bot whose ground risk here (air threats left out) is above
    /// <see cref="StartFraction"/> (0.75) × its ALR takes the tick (mode <c>separate</c>, reason <c>egress</c>) and flies the safest
    /// route on its faction's risk map to the nearest own airbase until the risk here is at or below <see cref="ClearFraction"/>
    /// (0.35) × the ALR (or 60 s). Vanilla
    /// then gets the bot back; re-attacks are left to the risk-aware target choice (<c>RiskMap.Targets</c>), and a fresh egress waits
    /// 30 s. A heavy SEAD aircraft that launched closer than its launch point (tracker #52) leaves once the salvo is out, whatever the risk:
    /// back to that point and beyond, at the height it has; a fighter that popped up for its salvo (SP1) dives and leaves low. The nearest airbase may lie at the front, and a dive leads into the short-range cover.
    /// </summary>
    internal static class EgressMode
    {
        public const string Reason = "egress";
        private const float WindowSeconds = 20f;
        private const float MaxSeconds = 60f;
        private const float ReEntrySeconds = 30f;
        private const float StartFraction = 0.75f;
        private const float ClearFraction = 0.35f;
        /// <summary>A launch point seen this long ago still belongs to the launch, s.</summary>
        private const float SeadPointSeconds = 10f;
        private const float SeadClearMeters = 2000f;
        private const float SeadBeyondMeters = 20000f;
        /// <summary>Lower than this the heavy SEAD aircraft leaves low like everyone else (radar altitude, m).</summary>
        private const float SeadHighMeters = 2000f;

        public static bool On => BrainConfig.OnFeature(BrainConfig.Egress) && RiskConfig.On;

        /// <summary>Own launch (from <see cref="PilotBrain.OnOwnLaunch"/>): a surface release opens the egress window; a shot at an aircraft or a missile does not.</summary>
        public static void OnLaunch(PilotBrain b, Missile m, float now)
        {
            if (m == null || !UnitRegistry.TryGetUnit(m.targetID, out Unit target)
                || target is Aircraft || target is Missile)
            {
                return;
            }
            if (m.GetSeekerType() == "Laser")
            {
                b.Egress.LaserOut = true;
                return;
            }
            EgressState s = b.Egress;
            s.ReleasedAt = now;
            s.Sead = m.GetSeekerType() == RadarControl.AradSeeker && now - s.PointAt <= SeadPointSeconds;
            if (s.Sead)
            {
                GlobalPosition t = target.GlobalPosition();
                s.SeadTarget = new XZ(t.x, t.z);
                s.SeadPoint = s.Point;
                s.PopUp = s.PointPopUp;
                s.SeadTargetId = m.targetID.Id;
            }
        }

        public static int Candidate(BrainContext c)
        {
            PilotBrain b = c.B;
            EgressState s = b.Egress;
            if (!On || (!s.Active && RaidControl.Pressing(c.Bot)))
            {
                s.Active = false; // a raid still has weapons for its target
                return 0;
            }
            if (s.Active)
            {
                if (Done(c))
                {
                    Stop(c, "clear");
                    return 0;
                }
                b.Reasons[(int)BrainMode.Separate] = Reason;
                return BrainModes.Bit(BrainMode.Separate);
            }
            // Kept up to date before the launch: with the last missile gone the aircraft is no longer a heavy SEAD one.
            if (Risk.RiskRoutes.TryCurrentSeadPoint(c.Bot, out SeadPoint point, out _))
            {
                s.Point = point;
                s.PointPopUp = Risk.RiskRoutes.IsPoppedUp(c.Bot);
                s.PointAt = c.Now;
            }
            if (s.LaserOut && !LaserInFlight(c))
            {
                s.LaserOut = false;
                s.ReleasedAt = c.Now; // the designation is over: the egress window opens now
            }
            if (c.Now - s.ReleasedAt > WindowSeconds || (c.Now < s.ReEntryAt && !s.Sead) || s.LaserOut)
            {
                return 0;
            }
            float alr = Risk.RiskRoutes.AlrOf(c.Bot);
            float risk = RiskHere(c);
            // A fighter leaves after its salvo from wherever it fired: it is up only for that (SP1).
            bool leaves = s.Sead && SeadLaunchPoint.ShouldLeave(s.PopUp ? 0f : SeadDistance(c), s.SeadPoint.Distance, c.Now - s.ReleasedAt, Risk.RiskRoutes.AradsOf(c.Bot));
            if (!leaves && risk <= StartFraction * alr)
            {
                return 0;
            }
            s.Active = true;
            s.StartedAt = c.Now;
            s.Goal = Goal(c);
            s.HighMsl = s.Sead && !s.PopUp && c.RadarAlt >= SeadHighMeters ? c.Self.Y : 0f;
            if (s.PopUp)
            {
                Risk.RiskRoutes.EndPopUp(c.Bot); // before the first low hold is asked for
            }
            if (s.Sead)
            {
                Risk.RiskRoutes.TraceSeadEgress(c.Bot, s.SeadTargetId, s.SeadPoint, SeadDistance(c), c.Self.Y);
            }
            Trace(c, "start", risk, alr);
            b.Reasons[(int)BrainMode.Separate] = Reason;
            return BrainModes.Bit(BrainMode.Separate);
        }

        public static Maneuver Fly(BrainContext c)
        {
            PilotBrain b = c.B;
            EgressState s = b.Egress;
            if (s.HighMsl > 0f)
            {
                return FlyHigh(c);
            }
            GlobalPosition goal = s.Sead ? SeadGoal(c) : s.Goal;
            if (Risk.RiskRoutes.Follow(c.Bot, c.Aircraft, goal, CheckpointKind.Egress, 3000f, Reason, out GlobalPosition waypoint))
            {
                goal = waypoint;
            }
            float low = Risk.RiskRoutes.LowHold(c.Bot, c.Aircraft);
            float hold = low > 0f ? low : Mathf.Clamp(c.RadarAlt, Mathf.Max(c.MinAlt, 150f), 6000f);
            Vec3 point = BrainContext.V(MaskSteering.Bend(c, goal, hold, true));
            point.Y = c.HeightForRadarAlt(hold);
            var man = Maneuver.To(point, 0f, 1f, hold, true);
            man.Throttle = 1f;
            return man;
        }

        /// <summary>Away from the radar at the height of the launch, not lower than the terrain asks.</summary>
        private static Maneuver FlyHigh(BrainContext c)
        {
            GlobalPosition goal = SeadGoal(c);
            float ground = c.Self.Y - c.RadarAlt;
            goal.y = Mathf.Max(c.B.Egress.HighMsl, ground + SeadHighMeters);
            var man = Maneuver.To(BrainContext.V(goal), 0f, 1f, goal.y - ground, false);
            man.Throttle = 1f;
            return man;
        }

        /// <summary>The launch point; near it or behind it, further on away from the radar.</summary>
        private static GlobalPosition SeadGoal(BrainContext c)
        {
            EgressState s = c.B.Egress;
            XZ to = s.SeadPoint.Pos;
            var self = new XZ(c.Self.X, c.Self.Z);
            if (XZ.Distance(self, to) < 3000.0 || SeadDistance(c) >= s.SeadPoint.Distance)
            {
                double dx = to.X - s.SeadTarget.X, dz = to.Z - s.SeadTarget.Z;
                double k = SeadBeyondMeters / System.Math.Max(1.0, System.Math.Sqrt(dx * dx + dz * dz));
                to = MapBounds.Clamp(new XZ(to.X + dx * k, to.Z + dz * k), MapInfo.SizeX, MapInfo.SizeZ);
            }
            return new GlobalPosition((float)to.X, c.Self.Y, (float)to.Z);
        }

        private static float SeadDistance(BrainContext c)
        {
            return (float)XZ.Distance(new XZ(c.Self.X, c.Self.Z), c.B.Egress.SeadTarget);
        }

        private static bool Done(BrainContext c)
        {
            EgressState s = c.B.Egress;
            if (c.Now - s.StartedAt > MaxSeconds)
            {
                return true;
            }
            if (s.Sead && SeadDistance(c) < s.SeadPoint.Distance + SeadClearMeters)
            {
                return false;
            }
            return RiskHere(c) <= ClearFraction * Risk.RiskRoutes.AlrOf(c.Bot);
        }

        private static void Stop(BrainContext c, string why)
        {
            EgressState s = c.B.Egress;
            Trace(c, why, RiskHere(c), Risk.RiskRoutes.AlrOf(c.Bot));
            s.Active = false;
            s.ReleasedAt = float.NegativeInfinity;
            s.Sead = false;
            s.PopUp = false;
            s.ReEntryAt = c.Now + ReEntrySeconds;
        }

        private static float RiskHere(BrainContext c)
        {
            RiskGrid grid = Risk.RiskMap.GridOf(c.Hq);
            if (grid == null)
            {
                return 0f;
            }
            GlobalPosition p = c.Aircraft.GlobalPosition();
            int band = RiskConfig.Bands.Of(c.RadarAlt);
            return grid.RiskAt(p.x, p.z, band, Risk.RiskRoutes.MaskOf(c.Bot, ignoreAir: true));
        }

        private static bool LaserInFlight(BrainContext c)
        {
            var own = c.Bot.Tactics.OwnMissiles;
            for (int i = 0; i < own.Count; i++)
            {
                Missile m = own[i];
                if (m != null && !m.disabled && m.GetSeekerType() == "Laser")
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The nearest own airbase; with none, 30 km straight back the way we came.</summary>
        private static GlobalPosition Goal(BrainContext c)
        {
            float best = float.MaxValue;
            GlobalPosition goal = BrainContext.G(c.Self - c.Fwd.Flat.Normalized * 30000f);
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab == null || ab.center == null || ab.CurrentHQ != c.Hq)
                {
                    continue;
                }
                GlobalPosition p = ab.center.GlobalPosition();
                float d = (BrainContext.V(p) - c.Self).Flat.Length;
                if (d < best)
                {
                    best = d;
                    goal = p;
                }
            }
            return goal;
        }

        private static void Trace(BrainContext c, string phase, float risk, float alr)
        {
            EgressState s = c.B.Egress;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainSeparate);
            e.A = Reason;
            e.B = phase;
            e.I0 = 0;
            e.F0 = risk;
            e.F1 = c.Aircraft.GetFuelLevel();
            e.F2 = c.Speed;
            e.F3 = c.Now - s.StartedAt;
            e.F4 = alr;
            TraceLog.Emit(ref e, c.Bot);
        }
    }

    /// <summary>Egress state of one pilot (phase 10).</summary>
    internal sealed class EgressState
    {
        public bool Active;
        public float ReleasedAt = float.NegativeInfinity;
        public bool LaserOut;
        public float StartedAt;
        public float ReEntryAt;
        public GlobalPosition Goal;
        /// <summary>The launch point the bot works with, and when it was last read.</summary>
        public SeadPoint Point;
        public float PointAt = float.NegativeInfinity;
        /// <summary>That point, and that of the last release, belong to a fighter's pop-up (SP1): it leaves low.</summary>
        public bool PointPopUp;
        public bool PopUp;
        /// <summary>The last release was an ARAD of a heavy SEAD aircraft: its launch point then, the target, the height to leave at (0 = low).</summary>
        public bool Sead;
        public SeadPoint SeadPoint;
        public XZ SeadTarget;
        public uint SeadTargetId;
        public float HighMsl;
    }
}
