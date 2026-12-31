using Nucleus.AI.Director;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>State of <see cref="NavigateMode"/> for one pilot.</summary>
    internal sealed class NavigateState
    {
        /// <summary>Vanilla writes its first destination on its 1 s check; before that there is nothing to fly to.</summary>
        public float ReadyAt;
        /// <summary>The target whose attack run vanilla has.</summary>
        public uint HandedOver;
        public bool ToStation;
        public float NextSteerAt;
        public GlobalPosition Station;
    }

    /// <summary>
    /// The brain flies the plain legs: ingress, rendezvous, CAP and support stations, the long way to a target. Where to go is decided as
    /// before, once a second: vanilla's checks keep running (target choice, idle landing, fuel, weapon choice) and the mod's patches on
    /// them write the destination (<see cref="DirectorSteer"/>, <c>RiskRoutes</c>) and the height (low-altitude doctrine, support
    /// altitude). This mode flies there with the brain's own executor: ground avoidance, speed for the job, no vanilla evasion or threat turn.
    /// Vanilla gets the bot back for the attack run (<see cref="NavigatePolicy.HandOverDistance"/>), breaking off and going home.
    /// Planes only; the lowest mode above <see cref="BrainMode.Delegate"/>.
    /// </summary>
    internal static class NavigateMode
    {
        private const string ReasonRoute = "route";
        private const string ReasonTarget = "to_target";
        private const string ReasonStation = "station_return";
        private const float Effort = 0.3f;
        private const float MaxHeight = 8000f;
        private const float FirstCheckSeconds = 1.5f;

        private static readonly int FlyingToTargetMode = CombatModesAccess.AttackModeValue("FlyingToTarget");

        public static bool On => BrainConfig.OnFeature(BrainConfig.Navigate) && BrainAccess.CanNavigate;

        public static void OnEnter(PilotBrain b, float now)
        {
            b.Nav.ReadyAt = now + FirstCheckSeconds;
            b.Nav.HandedOver = 0;
            b.Nav.ToStation = false;
        }

        public static int Candidate(BrainContext c)
        {
            PilotBrain b = c.B;
            NavigateState s = b.Nav;
            if (!On || c.Now < s.ReadyAt || b.ShouldRtb
                || (!BrainConfig.OnFeature(BrainConfig.MissileDefeat) && c.Aircraft.GetMissileWarningSystem().knownMissiles.Count > 0))
            {
                s.ToStation = false;
                return 0;
            }
            string reason;
            int mode = CombatModesAccess.GetAttackMode(c.State);
            if (OffStation(c))
            {
                reason = ReasonStation;
            }
            else if (mode == CombatModesAccess.NoTargetMode)
            {
                s.HandedOver = 0;
                reason = ReasonRoute;
            }
            else if (mode == FlyingToTargetMode && LongLeg(c))
            {
                reason = ReasonTarget;
            }
            else
            {
                return 0;
            }
            b.Reasons[(int)BrainMode.Navigate] = reason;
            return BrainModes.Bit(BrainMode.Navigate);
        }

        public static Maneuver Fly(BrainContext c)
        {
            NavigateState s = c.B.Nav;
            GlobalPosition goal = BrainAccess.GetDestination(c.State);
            if (s.ToStation)
            {
                if (c.Now >= s.NextSteerAt)
                {
                    s.NextSteerAt = c.Now + 1f;
                    s.Station = goal;
                    DirectorSteer.Steer(c.Bot, ref s.Station);
                }
                goal = s.Station;
            }
            float height = BrainAccess.GetTargetHeight(c.State);
            bool followTerrain = BrainAccess.GetFollowTerrain(c.State);
            if (Risk.RiskRoutes.HoldsHigh(c.Bot, c.Aircraft, out float msl, out float ground))
            {
                // Terrain following would ignore the height of the goal and end at the executor's 12 km.
                goal.y = msl;
                height = msl - ground;
                followTerrain = false;
            }
            if (!c.Bot.Route.ForceVeryHighAlt)
            {
                height = Mathf.Min(height, MaxHeight); // vanilla's own clamp, which only runs while vanilla flies
            }
            goal = MaskSteering.Bend(c, goal, height, followTerrain && !s.ToStation);
            // Before the climb-angle limits below: they lower both. Under 1500 m the executor follows the terrain at the hold height.
            float toGain = followTerrain || c.RadarAlt < 1500f ? height - c.RadarAlt : goal.y - c.Self.Y;
            float climbDeg = Risk.RiskRoutes.IsPoppedUp(c.Bot) ? SeadPopUp.MaxClimbDeg : NavigatePolicy.MaxClimbDeg;
            height = NavigatePolicy.ClimbHold(height, c.RadarAlt, c.Speed, c.Corner, c.GLimit, climbDeg);
            Vec3 point = NavigatePolicy.ClimbPoint(c.Self, BrainContext.V(goal), c.Speed, c.Corner, climbDeg);
            Maneuver man = Maneuver.To(point, 0f, Effort, height, followTerrain);
            man.ClimbMeters = toGain;
            if (c.RadarAlt > 1500f && AuxSystems.OnLaserSteady(c.Bot) && !BrainAccess.NearExclusionZone(c.Aircraft.autopilot))
            {
                man.BankLimit = LaserSteerPolicy.SteadyBankDeg;
            }
            man.Throttle = Hurry(c) || PowerControl.WantsClimbPower(c, toGain) || c.B.Aux.WantCharge || c.Speed < 0.6f * c.Corner ? 1f : c.Params.cruiseThrottle;
            return man;
        }

        /// <summary>The way to vanilla's target is still long; close to weapon range vanilla flies the attack.</summary>
        private static bool LongLeg(BrainContext c)
        {
            NavigateState s = c.B.Nav;
            Unit target = BrainAccess.GetTarget(c.State);
            WeaponInfo wi = BrainAccess.GetWeaponInfo(c.State);
            if (target == null || target.disabled || wi == null || !c.Hq.TryGetKnownPosition(target, out GlobalPosition pos))
            {
                return false;
            }
            uint id = target.persistentID.Id;
            float handOver = NavigatePolicy.HandOverDistance(wi.targetRequirements.maxRange, wi.bomb && !wi.glideBomb, wi.gun, c.RadarAlt);
            if (Risk.RiskRoutes.WaitsAtSeadPoint(c.Bot, target.persistentID.Id) || Risk.RiskRoutes.HoldsHigh(c.Bot, c.Aircraft, out _, out _))
            {
                // Vanilla only takes over to shoot (its attack mode changes) or for the last part: it cannot hold more than 8000 m.
                handOver = Risk.RiskRoutes.WaitsAtSeadPoint(c.Bot, target.persistentID.Id)
                    ? 0f // climbs at or toward its launch point first
                    : Mathf.Min(handOver, Risk.RiskRoutes.CommitRange(wi));
            }
            if (NavigatePolicy.FliesToTarget(FastMath.Distance(pos, c.Aircraft.GlobalPosition()), handOver, s.HandedOver == id))
            {
                s.HandedOver = 0;
                return true;
            }
            s.HandedOver = id;
            return false;
        }

        /// <summary>An AWACS close to its leash goes back whatever vanilla is doing (a self-defence target drew one 27 km off).</summary>
        private static bool OffStation(BrainContext c)
        {
            NavigateState s = c.B.Nav;
            Assignment a = c.Bot.Assignment;
            if (!DirectorSteer.Active(c.Bot) || a.Role != MissionType.Awacs)
            {
                s.ToStation = false;
                return false;
            }
            float dist = (float)XZ.Distance(new XZ(c.Self.X, c.Self.Z), Risk.RiskRoutes.EffectiveAnchor(c.Bot, a.Anchor));
            bool back = NavigatePolicy.ReturnToStation(dist, DirectorConfig.AwacsLeash.Value, s.ToStation);
            if (back && !s.ToStation)
            {
                s.NextSteerAt = 0f;
            }
            s.ToStation = back;
            return back;
        }

        /// <summary>MIL power where time counts; cruise in transit and on station (unless the capacitor needs charge).</summary>
        private static bool Hurry(BrainContext c)
        {
            if (c.B.Reason != ReasonRoute)
            {
                return true;
            }
            Assignment a = c.Bot.Assignment;
            if (a == null || !a.HasAnchor)
            {
                return false;
            }
            if (a.Role == MissionType.Intercept || a.AwacsHunt || a.LaserBmd || (a.Role == MissionType.Escort && a.Phase == AssignmentPhase.Push))
            {
                return true;
            }
            return a.Phase == AssignmentPhase.Ingress
                && NavigatePolicy.LateForPush((float)XZ.Distance(new XZ(c.Self.X, c.Self.Z), a.Anchor), c.Speed, a.PushTime - c.Now);
        }
    }
}
