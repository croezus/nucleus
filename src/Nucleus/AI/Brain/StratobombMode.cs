using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Nucleus.AI.Director;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>Per-bot state for <see cref="StratobombMode"/>.</summary>
    internal sealed class StratobombState
    {
        public StratobombPhase Phase = StratobombPhase.None;
        public int PackageId;
        public uint TargetId;
        public Vec3 ClimbDir;
        /// <summary>Climb: the commanded heading, which turns slowly toward the wanted one, and when it was last flown.</summary>
        public Vec3 ClimbHeading;
        public float ClimbFlownAt = float.NegativeInfinity;
        /// <summary>Climb: turned in toward the target, for good.</summary>
        public bool Inbound;
        /// <summary>Climb: since when it has not gained height, NaN while it does.</summary>
        public float WeakClimbSince = float.NaN;
        public float InitialDist;
        public float CruiseAlt;
        public float StartedAt;
        public float DiveStartedAt;
        public float ReleasedAt = float.NegativeInfinity;
        public bool ReleasedNuclear;
        public bool RadarSilenced;
        public GlobalPosition EgressGoal;
        public float LastFireAt = float.NegativeInfinity;
        public float EgressAt = float.NegativeInfinity;
        /// <summary>Cruise: flying away from a target that is too close for the dive.</summary>
        public bool Extending;
        /// <summary>Dive: at most 3 s before the release window opens, or inside it.</summary>
        public bool NearRelease;
        /// <summary>Tracker #61: going home after a run, in afterburner while the fuel allows. Survives <see cref="Reset"/>; a new run clears it.</summary>
        public bool GoingHome;
        /// <summary>From the target to the nearest own airbase, m; refreshed every 5 s in the cruise.</summary>
        public float HomeFromTarget;
        public float NextHomeAt;
        /// <summary>Tracker #106: the way hidden from the known radars.</summary>
        public StratobombPlan Way;
        public float NextWayAt;
        /// <summary>Checks in a row that found no hidden way.</summary>
        public int NoWay;
        /// <summary>A known radar has seen it on this run (traced once).</summary>
        public bool SeenTraced;
        /// <summary>Tracker #130: seen inside the distance of the shallowest worthwhile dive; checked every second there.</summary>
        public bool SeenClose;
        public float NextSeenAt;

        public void Reset()
        {
            Way = default;
            NextWayAt = 0f;
            NoWay = 0;
            SeenTraced = false;
            SeenClose = false;
            NextSeenAt = 0f;
            Phase = StratobombPhase.None;
            PackageId = 0;
            TargetId = 0;
            ClimbDir = default;
            ClimbHeading = default;
            ClimbFlownAt = float.NegativeInfinity;
            Inbound = false;
            WeakClimbSince = float.NaN;
            InitialDist = 0f;
            CruiseAlt = 0f;
            StartedAt = 0f;
            DiveStartedAt = 0f;
            ReleasedAt = float.NegativeInfinity;
            ReleasedNuclear = false;
            RadarSilenced = false;
            EgressGoal = default;
            LastFireAt = float.NegativeInfinity;
            EgressAt = float.NegativeInfinity;
            Extending = false;
            NearRelease = false;
            HomeFromTarget = 0f;
            NextHomeAt = 0f;
        }
    }

    /// <summary>
    /// 4-phase high-altitude stealth stratobombing mode:
    /// <list type="number">
    /// <item>Before the dive it keeps to a way that no known radar sees (<see cref="StratobombRoutes"/>), or goes home with its bombs.</item>
    /// <item><c>Climb</c>: radar OFF (EMCON), perpendicular full-AB climb (up to 50°) away from enemies to <c>FlameoutAltitude - 305 m</c>.</item>
    /// <item><c>Cruise</c>: level at ceiling altitude, turn toward target, hold full AB; flies away first when too close for the dive.</item>
    /// <item><c>Dive</c>: full-AB dive (65° with the direct stick, vanilla <c>AutoAim</c> cannot exceed 51.6°; from farther out, down to 45°, when a radar sees it) onto target; radar-missile notching suppressed; release when the predicted miss is small and bomb ETA meets
    /// survivability threshold (always respecting the bomb's <c>armDelay</c>), or between <c>armDelay + 1 s</c> and <c>+ 2.5 s</c> for nukes,
    /// or earlier with a radar missile inside <c>RadarReleaseTti</c> (bombs that cannot reach the target stay aboard and the dive ends). At the pull-out floor, or past the target, bombs that would miss are kept.</item>
    /// <item><c>Egress</c>: pull out away from target/blast zone, re-enable missile defence, sprint to nearest friendly airbase, then RTB.</item>
    /// </list>
    /// </summary>
    internal static class StratobombMode
    {
        private const float MaxEgressSeconds = 40f;
        private const float MaxPulloutSeconds = 8f;
        private const float NearReleaseSeconds = 3f;
        private const float ClimbGapSeconds = 1f;
        private const float WayCheckSeconds = 5f;
        private const float SeenCheckSeconds = 1f;
        /// <summary>Checks without a hidden way after which the run is given up: radars and tracks come and go.</summary>
        private const int NoWayChecks = 2;
        private static readonly List<Unit> BombTargetScratch = new List<Unit>(16);
        private static readonly List<Vec3> BombPositionScratch = new List<Vec3>(16);

        public static bool On => BrainConfig.OnFeature(BrainConfig.StratobombEnabled);

        /// <summary>True while the bot is committed to the terminal stratobombing dive (suppresses radar-missile notching and air distractions).</summary>
        public static bool IsInDive(PilotBrain b) => b != null && b.Stratobomb.Phase == StratobombPhase.Dive;

        /// <summary>True in the last seconds before the bomb release: no missile of any kind may turn the aircraft away.</summary>
        public static bool IsReleasing(PilotBrain b) => IsInDive(b) && b.Stratobomb.NearRelease;

        /// <summary>True while the aircraft still has to pull out of its dive near the ground: no other mode may take the lift for a turn.</summary>
        public static bool IsPullingOut(BrainContext c)
        {
            StratobombState s = c.B.Stratobomb;
            return s.Phase == StratobombPhase.Egress && c.Vel.Y < -20f && c.RadarAlt < 4000f && c.Now - s.EgressAt < MaxPulloutSeconds;
        }

        /// <summary>True while the bot is actively flying any stratobombing phase.</summary>
        public static bool IsActive(PilotBrain b) => b != null && b.Stratobomb.Phase != StratobombPhase.None;

        public static int Candidate(BrainContext c)
        {
            PilotBrain b = c.B;
            StratobombState s = b.Stratobomb;
            if (!On)
            {
                if (s.Phase != StratobombPhase.None)
                {
                    RestoreRadar(c);
                    s.Reset();
                }
                return 0;
            }
            Assignment a = DirectorConfig.On ? c.Bot.Assignment : null;
            bool hasOrder = a != null && a.Stratobomb && a.Role == MissionType.Strike;

            // Continue Egress after release even if the director already released the assignment (winchester / target dead).
            if (s.Phase == StratobombPhase.Egress)
            {
                if (EgressDone(c))
                {
                    FinishEgress(c);
                    return 0;
                }
                b.Reasons[(int)BrainMode.Stratobomb] = "egress";
                return BrainModes.Bit(BrainMode.Stratobomb);
            }

            if (!hasOrder)
            {
                if (s.Phase != StratobombPhase.None)
                {
                    RestoreRadar(c);
                    s.Reset();
                }
                return 0;
            }

            // Initialize a fresh stratobombing run when package changes or first entering combat state.
            if (s.Phase == StratobombPhase.None || s.PackageId != a.PackageId)
            {
                // Going home with bombs left: no second run before the director takes the order back.
                if (b.Fuel.ForcedRtb || !HasAnyBombAmmo(c.Aircraft))
                {
                    return 0;
                }
                Init(c, a);
            }

            // Abort to Egress if bombs are expended mid-run.
            if (!HasAnyBombAmmo(c.Aircraft))
            {
                EnterEgress(c, "winchester");
                b.Reasons[(int)BrainMode.Stratobomb] = "egress";
                return BrainModes.Bit(BrainMode.Stratobomb);
            }

            b.Reasons[(int)BrainMode.Stratobomb] = StratobombLogic.PhaseName(s.Phase);
            return BrainModes.Bit(BrainMode.Stratobomb);
        }

        public static Maneuver Fly(BrainContext c)
        {
            StratobombState s = c.B.Stratobomb;
            StratobombTuning t = BrainConfig.StratobombTuning;
            Assignment a = c.Bot.Assignment;

            // Keep radar OFF during Climb, Cruise, and Dive to prevent Medusa triangulation and RWR pings.
            if (s.Phase == StratobombPhase.Climb || s.Phase == StratobombPhase.Cruise || s.Phase == StratobombPhase.Dive)
            {
                SilenceRadar(c);
            }
            else
            {
                RestoreRadar(c);
            }

            GlobalPosition tgtPos = ResolveTargetPos(c, a, out Unit liveTarget, out Vector3 tgtVel);
            float horizDist = HorizontalDist(c.Aircraft.GlobalPosition(), tgtPos);
            if (s.Phase == StratobombPhase.Climb || s.Phase == StratobombPhase.Cruise)
            {
                WeaponInfo bomb = FindPrimaryBombStation(c.Aircraft)?.WeaponInfo;
                if (bomb != null)
                {
                    t.DiveAngleDeg = StratobombLogic.PlannedDiveDeg(Mathf.Max(c.Self.Y, s.CruiseAlt) - tgtPos.y, c.Speed,
                        CapabilityReader.ArmDelayOf(bomb), bomb.nuclear, in t);
                }
            }

            if ((s.Phase == StratobombPhase.Climb || s.Phase == StratobombPhase.Cruise) 
                && !InCommitZone(c, in t, tgtPos, horizDist) && !KeepHidden(c, s, a, tgtPos, horizDist))
            {
                EnterEgress(c, "no_hidden_way", horizDist);
            }

            switch (s.Phase)
            {
                case StratobombPhase.Climb:
                    return FlyClimb(c, s, in t, tgtPos, horizDist);

                case StratobombPhase.Cruise:
                    return FlyCruise(c, s, in t, tgtPos, horizDist);

                case StratobombPhase.Dive:
                    return FlyDive(c, s, in t, tgtPos, tgtVel, liveTarget, horizDist);

                default:
                    return FlyEgress(c, s, tgtPos);
            }
        }

        public static void OnExit(BrainContext c)
        {
            // Only restore radar when leaving stratobombing completely (not on brief self-defence interruptions in Climb/Cruise).
            if (c.B.Stratobomb.Phase == StratobombPhase.None || c.B.Stratobomb.Phase == StratobombPhase.Egress)
            {
                RestoreRadar(c);
            }
        }

        // ------------------------------------------------------------------ phase implementations

        private static void Init(BrainContext c, Assignment a)
        {
            StratobombState s = c.B.Stratobomb;
            s.Reset();
            s.GoingHome = false;
            s.PackageId = a.PackageId;
            s.TargetId = a.TargetId;
            s.StartedAt = c.Now;

            EngineData eng = EngineBook.Get(c.Aircraft);
            StratobombTuning t = BrainConfig.StratobombTuning;
            s.CruiseAlt = StratobombLogic.TargetCruiseAlt(eng.FlameoutAltitude, t.CruiseMarginMeters);

            GlobalPosition self = c.Aircraft.GlobalPosition();
            var selfXz = new XZ(self.x, self.z);
            s.ClimbDir = StratobombLogic.ChooseClimbBearing(selfXz, a.TargetPos, a.ClimbRef, a.HasClimbRef);
            s.InitialDist = HorizontalDist(self, new GlobalPosition((float)a.TargetPos.X, 0f, (float)a.TargetPos.Z));

            if (StratobombLogic.ShouldTransitionToCruise(self.y, s.CruiseAlt, c.Aircraft.airDensity, eng.MinDensity))
            {
                s.Phase = StratobombPhase.Cruise;
            }
            else
            {
                s.Phase = StratobombPhase.Climb;
            }
            SilenceRadar(c);
            if (StratobombRoutes.On)
            {
                FindWay(c, s, a, a.TargetPos, Terrain.TerrainMap.Grid != null ? Terrain.TerrainMap.Grid.SampleHeight(a.TargetPos.X, a.TargetPos.Z) : 0f, "start");
            }
            Trace(c, StratobombLogic.PhaseName(s.Phase), "start", 0f, 0f, s.InitialDist);
        }

        /// <summary>
        /// Every few seconds: is the rest of the way still hidden from the known radars? If not, takes another one. False when there has
        /// been none for <see cref="NoWayChecks"/> checks.
        /// </summary>
        private static bool KeepHidden(BrainContext c, StratobombState s, Assignment a, GlobalPosition tgtPos, float horizDist)
        {
            if (!StratobombRoutes.On || s.Extending || c.Now < s.NextWayAt)
            {
                return true;
            }
            var target = new XZ(tgtPos.x, tgtPos.z);
            StratobombStart start = WayStart(c, s, target, tgtPos.y);
            StratobombRadars radars = StratobombRoutes.Radars(c.Hq);
            if (!s.SeenTraced && StratobombRoute.SeenNow(in start, in radars, out StratobombPlan seen))
            {
                s.SeenTraced = true;
                StratobombRoutes.Trace("seen", "air", a != null ? a.RequestId : 0, s.TargetId, horizDist, in seen, c.Bot);
            }
            if (s.Way.Hidden && StratobombRoute.IsHidden(in start, in s.Way, in radars))
            {
                s.NextWayAt = c.Now + WayCheckSeconds;
                s.NoWay = 0;
                return true;
            }
            FindWay(c, s, a, target, tgtPos.y, "replan");
            return s.NoWay < NoWayChecks;
        }

        /// <summary>Close enough to dive now: no other way is looked for here.</summary>
        private static bool InCommitZone(BrainContext c, in StratobombTuning t, GlobalPosition tgtPos, float horizDist)
            => StratobombLogic.ShouldDiveEarly(horizDist, c.Self.Y - tgtPos.y, c.Speed, t.DiveAngleDeg, true);

        /// <summary>Tracker #130: a known radar sees it, or a radar missile comes, before the point of the steep dive.</summary>
        private static bool SeenBeforeDive(BrainContext c, StratobombState s, in StratobombTuning t, GlobalPosition tgtPos, float horizDist)
        {
            if (!InCommitZone(c, in t, tgtPos, horizDist))
            {
                return false;
            }
            if (!s.SeenClose && c.Now >= s.NextSeenAt)
            {
                s.NextSeenAt = c.Now + SeenCheckSeconds;
                StratobombStart start = WayStart(c, s, new XZ(tgtPos.x, tgtPos.z), tgtPos.y);
                StratobombRadars radars = StratobombRoutes.Radars(c.Hq);
                bool radar = StratobombRoute.SeenNow(in start, in radars, out StratobombPlan seen);
                NearestIncomingTti(c, out float radarTti, out _);
                s.SeenClose = radar || !float.IsInfinity(radarTti);
                if (s.SeenClose)
                {
                    Assignment a = c.Bot.Assignment;
                    StratobombRoutes.Trace("seen_close", "air", a != null ? a.RequestId : 0, s.TargetId, horizDist, in seen, c.Bot);
                }
            }
            return s.SeenClose;
        }

        private static StratobombStart WayStart(BrainContext c, StratobombState s, XZ target, float targetAlt)
        {
            StratobombStart start = StratobombRoutes.StartOf(c.Aircraft, target, targetAlt);
            start.CruiseAlt = s.CruiseAlt;
            start.ClimbDir = s.ClimbDir;
            start.InitialDist = s.InitialDist;
            start.Inbound = s.Inbound || s.Phase == StratobombPhase.Cruise;
            return start;
        }

        /// <summary>Takes the shortest hidden way from here. Without one the old way stays and <c>NoWay</c> counts.</summary>
        private static void FindWay(BrainContext c, StratobombState s, Assignment a, XZ target, float targetAlt, string decision)
        {
            s.NextWayAt = c.Now + WayCheckSeconds;
            StratobombStart start = WayStart(c, s, target, targetAlt);
            StratobombPlan way = StratobombRoute.Find(in start, StratobombRoutes.Radars(c.Hq));
            if (way.Hidden)
            {
                s.Way = way;
                s.ClimbDir = way.ClimbDir;
                s.NoWay = 0;
            }
            else
            {
                s.Way.Hidden = false;
                s.NoWay++;
                decision = s.NoWay >= NoWayChecks ? "abort" : decision;
            }
            StratobombRoutes.Trace(decision, "air", a != null ? a.RequestId : 0, s.TargetId, (float)XZ.Distance(start.Pos, target), in way, c.Bot);
        }

        /// <summary>Where to fly now, the via point or the target, and the distance to the target that way.</summary>
        private static GlobalPosition Goal(BrainContext c, StratobombState s, GlobalPosition tgtPos, float horizDist, out float wayDist)
        {
            wayDist = horizDist;
            if (!s.Way.HasVia)
            {
                return tgtPos;
            }
            var self = new XZ(c.Self.X, c.Self.Z);
            var target = new XZ(tgtPos.x, tgtPos.z);
            if (StratobombRoute.ViaDone(self, s.Way.Via, target))
            {
                s.Way.HasVia = false;
                return tgtPos;
            }
            wayDist = (float)(XZ.Distance(self, s.Way.Via) + XZ.Distance(s.Way.Via, target));
            return new GlobalPosition((float)s.Way.Via.X, tgtPos.y, (float)s.Way.Via.Z);
        }

        private static Maneuver FlyClimb(BrainContext c, StratobombState s, in StratobombTuning t, GlobalPosition tgtPos, float horizDist)
        {
            EngineData eng = EngineBook.Get(c.Aircraft);
            float climbRate = c.Aircraft.rb != null ? c.Aircraft.rb.linearVelocity.y : 0f;
            float climbSec = c.Now - s.StartedAt;
            // After an interruption (missile defence) the heading and the plateau timer start from what the aircraft does now.
            float dt = c.Now - s.ClimbFlownAt;
            if (!(dt <= ClimbGapSeconds))
            {
                dt = 0f;
                s.ClimbHeading = c.Vel.Flat.SqrLength > 100f ? c.Vel : c.Fwd;
                s.WeakClimbSince = float.NaN;
            }
            s.ClimbFlownAt = c.Now;

            bool weak = StratobombLogic.ShouldAbortClimbToCruise(c.Self.Y, climbSec, climbRate, c.Aircraft.airDensity, eng.MinDensity);
            string done = null;
            if (StratobombLogic.ShouldTransitionToCruise(c.Self.Y, s.CruiseAlt, c.Aircraft.airDensity, eng.MinDensity))
            {
                done = "ceiling_reached";
            }
            else if (StratobombLogic.ClimbStalled(ref s.WeakClimbSince, c.Now, weak))
            {
                done = "climb_stalled";
            }
            else if (s.Inbound && horizDist <= StratobombLogic.DiveTriggerDistance(c.Self.Y - tgtPos.y, c.Speed, t.DiveAngleDeg))
            {
                done = "dive_distance";
            }
            else if (s.Inbound && SeenBeforeDive(c, s, in t, tgtPos, horizDist))
            {
                done = "seen";
            }
            if (done != null)
            {
                if (c.Self.Y < s.CruiseAlt - 300f)
                {
                    s.CruiseAlt = Mathf.Max(8500f, c.Self.Y);
                }
                s.Phase = StratobombPhase.Cruise;
                Trace(c, "cruise", done, 0f, 0f, horizDist);
                return FlyCruise(c, s, in t, tgtPos, horizDist);
            }

            // As steep as the speed allows, then a constant-load push-over onto the cruise altitude.
            float climbDeg = Mathf.Min(
                StratobombLogic.ClimbPitchDeg(c.Speed, c.Corner, t.ClimbAngleDeg, t.MinClimbSpeedFactor),
                StratobombLogic.LevelOffPitchDeg(s.CruiseAlt - c.Self.Y, c.Speed));
            float rad = climbDeg * Mathf.Deg2Rad;
            float diveTrigger = StratobombLogic.DiveTriggerDistance(Mathf.Max(500f, s.CruiseAlt - tgtPos.y), Mathf.Max(c.Speed, 380f), StratobombLogic.CommitAngle(t.DiveAngleDeg));
            s.Inbound = s.Inbound || StratobombLogic.ShouldTurnIn(horizDist, c.Self.Y, s.CruiseAlt, s.InitialDist, diveTrigger);
            Vec3 wanted = StratobombLogic.ClimbHeading(
                new XZ(c.Self.X, c.Self.Z), new XZ(tgtPos.x, tgtPos.z),
                s.ClimbDir, c.Self.Y, s.CruiseAlt, s.InitialDist, diveTrigger, s.Inbound);
            GlobalPosition goal = Goal(c, s, tgtPos, horizDist, out _);
            if (s.Inbound && s.Way.HasVia)
            {
                wanted = new Vec3(goal.x - c.Self.X, 0f, goal.z - c.Self.Z).Normalized;
            }
            s.ClimbHeading = StratobombLogic.StepClimbHeading(s.ClimbHeading, wanted, dt);
            Vec3 flat = s.ClimbHeading;
            Vec3 aimDir = new Vec3(flat.X * Mathf.Cos(rad), Mathf.Sin(rad), flat.Z * Mathf.Cos(rad));
            Vec3 track = c.Self + aimDir * 8000f;
            // Near the ground the executor forces terrain following, which steers by the hold altitude and ignores the track point's height.
            float hold = StratobombLogic.ClimbHoldAgl(c.RadarAlt, climbDeg, c.Speed, c.GLimit);
            var m = Maneuver.To(track, 0f, 0.9f, hold, false);
            m.Throttle = 1f;
            return m;
        }

        private static Maneuver FlyCruise(BrainContext c, StratobombState s, in StratobombTuning t, GlobalPosition tgtPos, float horizDist)
        {
            float altAboveTarget = Mathf.Max(500f, c.Self.Y - tgtPos.y);
            float triggerDist = StratobombLogic.DiveTriggerDistance(altAboveTarget, c.Speed, t.DiveAngleDeg);
            bool extend = StratobombLogic.NeedsExtend(horizDist, altAboveTarget, c.Speed, t.DiveAngleDeg, s.Extending);
            if (extend != s.Extending)
            {
                s.Extending = extend;
                Trace(c, "extend", extend ? "too_close" : "turn_in", 0f, 0f, horizDist);
            }
            bool seen = !extend && horizDist > triggerDist && SeenBeforeDive(c, s, in t, tgtPos, horizDist);
            if (!extend && (seen || horizDist <= triggerDist))
            {
                s.Phase = StratobombPhase.Dive;
                s.DiveStartedAt = c.Now;
                Trace(c, "dive", seen ? "seen" : "overhead", 0f, 0f, horizDist);
                return FlyDive(c, s, in t, tgtPos, Vector3.zero, null, horizDist);
            }

            // Fly toward the target, over the via point if there is one (or away from the target while extending), at the ceiling in full afterburner.
            GlobalPosition goal = tgtPos;
            float wayDist = horizDist;
            if (!extend)
            {
                goal = Goal(c, s, tgtPos, horizDist, out wayDist);
            }
            Vec3 toTgt = new Vec3(goal.x - c.Self.X, 0f, goal.z - c.Self.Z);
            Vec3 dir = toTgt.SqrLength > 1f ? toTgt.Normalized : c.Fwd.Flat.Normalized;
            if (extend)
            {
                dir = -dir;
            }
            // Clamp target Y safely below flameout density.
            EngineData eng = EngineBook.Get(c.Aircraft);
            float targetY = (eng.MinDensity > 0f && c.Aircraft.airDensity <= eng.MinDensity * 1.04f)
                ? Mathf.Min(s.CruiseAlt, c.Self.Y - 150f)
                : s.CruiseAlt;
            Vec3 track = new Vec3(c.Self.X + dir.X * 10000f, targetY, c.Self.Z + dir.Z * 10000f);
            var m = Maneuver.To(track, 0f, 0.85f, targetY, false);
            m.Throttle = StratobombLogic.CruiseThrottle(
                c.Aircraft.GetFuelLevel(), c.B.Fuel.Joker, eng.MilThrottle, eng.EfficientAfterburner, wayDist, c.Speed,
                extend ? float.PositiveInfinity : AbNeed(c, s, tgtPos, wayDist));
            return m;
        }

        /// <summary>Fuel fraction for afterburner to the target and MIL home from there; infinite when switched off.</summary>
        private static float AbNeed(BrainContext c, StratobombState s, GlobalPosition tgtPos, float horizDist)
        {
            if (!BrainConfig.StratobombFullAb.Value)
            {
                return float.PositiveInfinity;
            }
            if (c.Now >= s.NextHomeAt)
            {
                s.NextHomeAt = c.Now + 5f;
                s.HomeFromTarget = TryNearestAirbase(c.Hq, tgtPos, out GlobalPosition home) ? HorizontalDist(tgtPos, home) : 60000f;
            }
            FuelSpec fuel = AirframeCatalog.FuelOf(c.Aircraft.definition);
            return FuelPlan.StratobombLegFraction(in fuel, horizDist, s.HomeFromTarget, BrainConfig.FuelBingoReserve.Value);
        }

        private static Maneuver FlyDive(BrainContext c, StratobombState s, in StratobombTuning t,
            GlobalPosition tgtPos, Vector3 tgtVel, Unit liveTarget, float horizDist)
        {
            WeaponStation primary = FindPrimaryBombStation(c.Aircraft);
            if (primary == null)
            {
                EnterEgress(c, "no_bombs");
                return FlyEgress(c, s, tgtPos);
            }

            WeaponInfo wi = primary.WeaponInfo;
            float armDelay = CapabilityReader.ArmDelayOf(wi);
            float heightAboveAirburst = c.Self.Y - (tgtPos.y + wi.airburstHeight);
            Vector3 releaseVel = (c.Aircraft.rb != null ? c.Aircraft.rb.linearVelocity : Vector3.zero)
                + c.Aircraft.transform.forward * wi.muzzleVelocity;
            float fallEta = StratobombLogic.FallTime(heightAboveAirburst, releaseVel.y);

            // The floor leaves room for the pull-out at this speed and angle; the release window opens at least 1.5 s above it.
            float floorAgl = Mathf.Max(t.PulloutFloorMeters, StratobombLogic.PulloutAltitude(c.Speed, c.Vel.Y, c.GLimit));
            float floorEta = StratobombLogic.FallTime(floorAgl + 1.5f * Mathf.Max(0f, -c.Vel.Y) - wi.airburstHeight, releaseVel.y);
            float windowEta = StratobombLogic.ReleaseWindowEta(armDelay, wi.nuclear, floorEta, in t);
            s.NearRelease = fallEta > 0f && fallEta <= windowEta + NearReleaseSeconds;

            float miss = StratobombLogic.PredictMiss(c.Self, BrainContext.V(releaseVel), BrainContext.V(tgtPos), BrainContext.V(tgtVel), fallEta, out _, out _);

            // Aim where the bomb has to be thrown: lead for a moving target, and above it by the drop during the fall.
            float leadT = fallEta > 0f ? Mathf.Min(fallEta, Mathf.Max(15f, windowEta)) : 0f;
            float dropT = Mathf.Min(leadT, windowEta);
            Vec3 aimPoint = BrainContext.V(tgtPos + tgtVel * leadT + Vector3.up * (4.905f * dropT * dropT));

            NearestIncomingTti(c, out float radarTti, out float irTti);
            if (StratobombLogic.ShouldRelease(fallEta, armDelay, wi.nuclear, radarTti, irTti, c.RadarAlt, floorAgl, floorEta, miss, in t, out string why))
            {
                bool firedAny = ReleaseBombSalvo(c, liveTarget, c.Self + BrainContext.V(releaseVel) * fallEta, fallEta, out bool droppedNuke);
                if (firedAny)
                {
                    s.ReleasedAt = c.Now;
                    s.ReleasedNuclear |= droppedNuke;
                    Trace(c, "release", why, fallEta, armDelay, horizDist, miss);
                }
                // If all bombs are gone, or this was a nuclear drop / threat / floor pullout, immediately egress.
                if (!HasAnyBombAmmo(c.Aircraft) || droppedNuke || why == "radar_threat" || why == "ir_threat" || why == "pullout_floor"
                    || (!float.IsNegativeInfinity(s.ReleasedAt) && c.Now - s.ReleasedAt > 1.2f))
                {
                    EnterEgress(c, why, horizDist, miss);
                    return FlyEgress(c, s, tgtPos);
                }
            }
            else if (StratobombLogic.ShouldBreakOff(fallEta, armDelay, wi.nuclear, radarTti, miss, in t))
            {
                // Tracker #96: no hit from here and the dive does not evade radar missiles: keep the bombs, evade and go home.
                EnterEgress(c, "radar_threat", horizDist, miss);
                return FlyEgress(c, s, tgtPos);
            }
            else if (c.RadarAlt <= floorAgl || (c.Self.Y < tgtPos.y + 800f))
            {
                // Safety floor reached without a valid arming window or a hit in sight: pull out to save the aircraft.
                EnterEgress(c, "abort_floor", horizDist, miss);
                return FlyEgress(c, s, tgtPos);
            }
            else if (StratobombLogic.Overshot(horizDist, heightAboveAirburst, 2f * StratobombLogic.AllowedMiss(wi.nuclear, in t),
                BrainConfig.StratobombStick ? StratobombLogic.StickLimitDeg : StratobombLogic.AutopilotLimitDeg))
            {
                // Not even the steepest dive reaches the target any more: keep the bombs and the height.
                EnterEgress(c, "overshoot", horizDist, miss);
                return FlyEgress(c, s, tgtPos);
            }

            var dive = Maneuver.To(aimPoint, 0f, BrainConfig.StratobombStick ? StratobombLogic.DiveEffort : 1.2f, t.PulloutFloorMeters, false);
            if (BrainConfig.StratobombStick)
            {
                dive.Steer = SteerMode.BfmStick;
            }
            dive.Throttle = 1f;
            return dive;
        }

        private static Maneuver FlyEgress(BrainContext c, StratobombState s, GlobalPosition tgtPos)
        {
            GlobalPosition self = c.Aircraft.GlobalPosition();
            Vec3 awayFromTgt = new Vec3(self.x - tgtPos.x, 0f, self.z - tgtPos.z);
            Vec3 toBase = new Vec3(s.EgressGoal.x - self.x, 0f, s.EgressGoal.z - self.z);
            Vec3 dir;
            bool pullOut = IsPullingOut(c)
                && (!s.ReleasedNuclear || c.RadarAlt < 1.6f * StratobombLogic.PulloutAltitude(c.Speed, c.Vel.Y, c.GLimit));
            // The target is ahead at release: a turn away from it would take the lift the pull-out needs.
            if (pullOut)
            {
                dir = c.Fwd.Flat.Normalized;
            }
            // First 6 s after release (or inside 4 km of a nuke drop): pull cleanly away from the target/blast zone.
            else if ((s.ReleasedNuclear && awayFromTgt.Length < 6000f) || (c.Now - s.ReleasedAt < 4f && awayFromTgt.SqrLength > 1f))
            {
                dir = awayFromTgt.SqrLength > 1f
                    ? (awayFromTgt.Normalized + (toBase.SqrLength > 1f ? toBase.Normalized * 0.6f : default)).Normalized
                    : (toBase.SqrLength > 1f ? toBase.Normalized : c.Fwd.Flat.Normalized);
            }
            else
            {
                dir = toBase.SqrLength > 1f ? toBase.Normalized : c.Fwd.Flat.Normalized;
                if (DefenceMap.TryAngle(c, DefenceTurn.Escape, 0, dir, 0f, float.PositiveInfinity, c.RadarAlt, out float mapAngle))
                {
                    dir = Vec3.RotateY(dir, mapAngle);
                }
            }
            // Pull up out of any remaining dive, then accelerate horizontally toward the nearest airbase.
            float holdAgl = Mathf.Clamp(Mathf.Max(c.RadarAlt, 600f), 600f, 3500f);
            if (pullOut)
            {
                holdAgl = c.RadarAlt + 2500f; // both the 3D point and the terrain-following waypoint ask for a full pull
            }
            float targetY = Mathf.Max(c.HeightForRadarAlt(holdAgl), c.Self.Y + (c.Vel.Y < -20f ? 1200f : 0f));
            Vec3 track = new Vec3(c.Self.X + dir.X * 8000f, targetY, c.Self.Z + dir.Z * 8000f);
            var m = Maneuver.To(track, 0f, 1.5f, holdAgl, c.RadarAlt < 1200f);
            m.Throttle = 1f;
            return m;
        }

        private static void EnterEgress(BrainContext c, string reason, float dist = 0f, float miss = float.NaN)
        {
            StratobombState s = c.B.Stratobomb;
            s.Phase = StratobombPhase.Egress;
            s.EgressAt = c.Now;
            s.GoingHome = true;
            s.NearRelease = false;
            if (float.IsNegativeInfinity(s.ReleasedAt))
            {
                s.ReleasedAt = c.Now;
            }
            s.EgressGoal = NearestFriendlyAirbase(c);
            RestoreRadar(c);
            Trace(c, "egress", reason, 0f, 0f, dist, miss);
        }

        private static bool EgressDone(BrainContext c)
        {
            StratobombState s = c.B.Stratobomb;
            if (c.Now - s.ReleasedAt > MaxEgressSeconds)
            {
                return true;
            }
            Assignment a = c.Bot.Assignment;
            float distFromTarget = a != null
                ? (float)XZ.Distance(new XZ(c.Self.X, c.Self.Z), a.TargetPos)
                : 99999f;
            float clearDist = BrainConfig.StratobombTuning.EgressClearDistMeters;
            return distFromTarget >= clearDist && c.Vel.Y > -15f && c.RadarAlt > 400f;
        }

        private static void FinishEgress(BrainContext c)
        {
            RestoreRadar(c);
            c.B.Stratobomb.Reset();
            // Mark RTB so DirectorNoTargetPatch / vanilla landing immediately brings the surviving stealth jet home,
            // also with bombs left. ForcedRtb keeps it set through SeparateMode.TickFuel.
            c.B.Fuel.ForcedRtb = true;
            c.B.Fuel.Rtb = true;
            Trace(c, "rtb", "clear", 0f, 0f, 0f);
        }

        // ------------------------------------------------------------------ weapons & sensors helpers

        private static bool ReleaseBombSalvo(BrainContext c, Unit liveTarget, Vec3 impact, float fallEta, out bool droppedNuke)
        {
            droppedNuke = false;
            Aircraft a = c.Aircraft;
            WeaponManager wm = a.weaponManager;
            if (wm == null || a.weaponStations == null)
            {
                return false;
            }
            bool firedAny = false;
            for (int i = 0; i < a.weaponStations.Count; i++)
            {
                WeaponStation st = a.weaponStations[i];
                if (!IsBombStation(st) || st.Ammo <= 0 || !st.Ready() || st.SalvoInProgress || st.SafetyIsOn(a))
                {
                    continue;
                }
                wm.currentWeaponStation = st;
                BrainAccess.SetWeaponInfo(c.State, st.WeaponInfo);
                List<Unit> list = wm.GetTargetList();
                list.Clear();
                if (liveTarget != null && !liveTarget.disabled)
                {
                    BombTargetScratch.Clear();
                    if (CombatAI.LookForBombingTargets(a, liveTarget, st, BombTargetScratch) <= 0)
                    {
                        BombTargetScratch.Clear();
                    }
                    BombPositionScratch.Clear();
                    for (int k = 0; k < BombTargetScratch.Count; k++)
                    {
                        BombPositionScratch.Add(c.Hq.TryGetKnownPosition(BombTargetScratch[k], out GlobalPosition known)
                            ? BrainContext.V(known)
                            : new Vec3(float.NaN, float.NaN, float.NaN));
                    }
                    // Tracker #95: only targets the bombs can still turn to, the assigned one always.
                    float reach = StratobombLogic.BombReach(fallEta);
                    int redirected = StratobombLogic.SpreadTargets(BombTargetScratch, BombPositionScratch, liveTarget, impact, reach, list);
                    AuxSystems.TraceAux(c, "bomb_spread", liveTarget.persistentID.Id, list.Count, reach, redirected);
                }
                wm.TargetListChanged();
                int before = st.Ammo;
                c.Pilot.Fire();
                if (st.Ammo < before || st.SalvoInProgress || !st.Ready())
                {
                    firedAny = true;
                    if (st.WeaponInfo.nuclear)
                    {
                        droppedNuke = true;
                    }
                }
            }
            return firedAny;
        }

        private static WeaponStation FindPrimaryBombStation(Aircraft a)
        {
            if (a == null || a.weaponStations == null)
            {
                return null;
            }
            WeaponStation best = null;
            for (int i = 0; i < a.weaponStations.Count; i++)
            {
                WeaponStation st = a.weaponStations[i];
                if (!IsBombStation(st) || st.Ammo <= 0)
                {
                    continue;
                }
                if (st.WeaponInfo.nuclear)
                {
                    return st; // nuclear bomb dictates the arming window
                }
                if (best == null || st.WeaponInfo.blastDamage > best.WeaponInfo.blastDamage)
                {
                    best = st;
                }
            }
            return best;
        }

        private static bool HasAnyBombAmmo(Aircraft a)
        {
            if (a == null || a.weaponStations == null)
            {
                return false;
            }
            for (int i = 0; i < a.weaponStations.Count; i++)
            {
                if (IsBombStation(a.weaponStations[i]) && a.weaponStations[i].Ammo > 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsBombStation(WeaponStation st)
        {
            return st != null && !st.Cargo && st.WeaponInfo != null
                && (st.WeaponInfo.bomb || st.WeaponInfo.glideBomb);
        }

        /// <summary>Time to impact of the nearest noticed IR missile and of the nearest other one (<see cref="MissileThreat.Radar"/>); infinite for none.</summary>
        private static void NearestIncomingTti(BrainContext c, out float radarTti, out float irTti)
        {
            radarTti = float.PositiveInfinity;
            irTti = float.PositiveInfinity;
            List<MissileThreat> threats = c.Bot.Tactics.Threats;
            Vector3 self = c.Aircraft.transform.position;
            Vector3 ownVel = c.Aircraft.rb != null ? c.Aircraft.rb.linearVelocity : Vector3.zero;
            PersistentID me = c.Aircraft.persistentID;
            for (int i = 0; i < threats.Count; i++)
            {
                MissileThreat t = threats[i];
                Missile m = t.Missile;
                if (m == null || m.disabled || m.targetID != me || float.IsNaN(t.NoticeAt) || c.Now < t.NoticeAt)
                {
                    continue;
                }
                Vector3 toMe = self - m.transform.position;
                float dist = toMe.magnitude;
                Vector3 mv = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
                float closure = Vector3.Dot(dist > 1f ? toMe / dist : Vector3.forward, mv - ownVel);
                if (closure <= 10f)
                {
                    continue;
                }
                float tti = DefencePlanner.TimeToImpact(dist, closure);
                if (!(tti > 0f))
                {
                    continue;
                }
                if (t.Radar)
                {
                    radarTti = Mathf.Min(radarTti, tti);
                }
                else
                {
                    irTti = Mathf.Min(irTti, tti);
                }
            }
        }

        private static GlobalPosition ResolveTargetPos(BrainContext c, Assignment a, out Unit liveTarget, out Vector3 tgtVel)
        {
            liveTarget = null;
            tgtVel = Vector3.zero;
            if (a != null && a.TargetId != 0 && c.Hq != null
                && c.Hq.trackingDatabase.TryGetValue(new PersistentID { Id = a.TargetId }, out TrackingInfo info) && info != null)
            {
                if (info.TryGetUnit(out Unit u) && u != null && !u.disabled)
                {
                    liveTarget = u;
                    if (u.rb != null)
                    {
                        tgtVel = u.rb.linearVelocity;
                    }
                    return info.GetPosition();
                }
                return info.GetPosition();
            }
            if (a != null)
            {
                float groundY = Terrain.TerrainMap.Grid != null
                    ? Terrain.TerrainMap.Grid.SampleHeight(a.TargetPos.X, a.TargetPos.Z)
                    : 0f;
                return new GlobalPosition((float)a.TargetPos.X, groundY, (float)a.TargetPos.Z);
            }
            return c.Aircraft.GlobalPosition() + c.Aircraft.transform.forward * 10000f;
        }

        private static GlobalPosition NearestFriendlyAirbase(BrainContext c)
        {
            return TryNearestAirbase(c.Hq, c.Aircraft.GlobalPosition(), out GlobalPosition goal)
                ? goal
                : BrainContext.G(c.Self - c.Fwd.Flat.Normalized * 30000f);
        }

        /// <summary>The usable airbase of <paramref name="hq"/> nearest to <paramref name="from"/>.</summary>
        internal static bool TryNearestAirbase(FactionHQ hq, GlobalPosition from, out GlobalPosition goal)
        {
            float best = float.MaxValue;
            goal = from;
            foreach (Airbase ab in FactionRegistry.airbaseLookup.Values)
            {
                if (ab == null || ab.disabled || ab.center == null || ab.CurrentHQ != hq)
                {
                    continue;
                }
                GlobalPosition p = ab.center.GlobalPosition();
                float d = HorizontalDist(from, p);
                if (d < best)
                {
                    best = d;
                    goal = p;
                }
            }
            return best < float.MaxValue;
        }

        private static void SilenceRadar(BrainContext c)
        {
            Aircraft a = c.Aircraft;
            if (a != null && a.radar != null)
            {
                RadarControl.SetSilence(c.Bot, RadarSilenceReason.Stratobomb, true);
                c.B.Stratobomb.RadarSilenced = true;
            }
        }

        private static void RestoreRadar(BrainContext c)
        {
            if (c.B.Stratobomb.RadarSilenced)
            {
                RadarControl.SetSilence(c.Bot, RadarSilenceReason.Stratobomb, false);
            }
            c.B.Stratobomb.RadarSilenced = false;
        }

        /// <summary>Forwards to <see cref="RadarControl.SetRadarActive"/>.</summary>
        internal static void SetRadarActive(Aircraft a, bool active)
        {
            RadarControl.SetRadarActive(a, active);
        }

        internal static float HorizontalDist(GlobalPosition a, GlobalPosition b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static void Trace(BrainContext c, string phase, string reason, float eta, float armDelay, float dist, float miss = float.NaN)
        {
            StratobombState s = c.B.Stratobomb;
            int bombs = 0;
            if (c.Aircraft != null && c.Aircraft.weaponStations != null)
            {
                for (int i = 0; i < c.Aircraft.weaponStations.Count; i++)
                {
                    if (IsBombStation(c.Aircraft.weaponStations[i]))
                    {
                        bombs += c.Aircraft.weaponStations[i].Ammo;
                    }
                }
            }
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.Stratobomb);
            e.A = phase;
            e.B = reason;
            e.I0 = s.TargetId;
            e.I1 = bombs;
            e.F0 = c.Self.Y;
            e.F1 = s.CruiseAlt;
            e.F2 = c.Speed;
            e.F3 = dist;
            e.F4 = eta;
            e.F5 = armDelay;
            e.F6 = miss;
            e.F7 = c.Speed > 1f ? Mathf.Asin(Mathf.Clamp(-c.Vel.Y / c.Speed, -1f, 1f)) * Mathf.Rad2Deg : 0f;
            TraceLog.Emit(ref e, c.Bot);
        }
    }
}
