using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Nucleus.AI.Tactics;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Risk
{
    /// <summary>A bot's current risk-aware route (phase 4 consumer). Main thread only.</summary>
    internal sealed class RouteState
    {
        public bool Planned;
        public bool Active;
        public string User;
        public XZ Goal;
        public int Band;
        public int GridVersion;
        public double PlannedAt = double.NegativeInfinity;
        public readonly List<XZ> Points = new List<XZ>(16);
        public int Next;
        public PathRiskResult Route;
        public PathRiskResult Direct;
        public float Ratio = 1f;
        public float Alr;
        public uint TargetId;
        /// <summary>The altitude band the last plan ordered (<see cref="RiskBands"/>); −1 = the aircraft keeps its own altitude.</summary>
        public int FlyBand = -1;
        /// <summary>The last plan was made for an aircraft with an altitude of its own: its order ends with the route.</summary>
        public bool OwnAltitude;
        /// <summary>Whether the aircraft can fly under 45 m now (<see cref="RiskRoutes.CanNap"/>), and when that was checked.</summary>
        public bool NapOk;
        public double NapAt = double.NegativeInfinity;
        /// <summary>Steepest ground ahead (<see cref="RiskRoutes.GradeAhead"/>), and when it was measured.</summary>
        public float Grade = float.PositiveInfinity;
        public double GradeAt = double.NegativeInfinity;
        /// <summary>Height of <see cref="RiskRoutes.LowRadarAlt"/>, and when it was set.</summary>
        public float LowAlt = float.NaN;
        public double LowAltAt = double.NegativeInfinity;
        /// <summary>Anti-radar missiles left (<see cref="RiskRoutes.HighSead"/>), and when they were counted.</summary>
        public int Arads;
        public double AradsAt = double.NegativeInfinity;
        public bool ForceVeryHighAlt => FlyBand == RiskBands.VeryHigh;

        /// <summary>Launch points of a SEAD aircraft: for its assigned radar, and for the target vanilla attacks.</summary>
        public readonly SeadPointState SeadTask = new SeadPointState();
        public readonly SeadPointState SeadAttack = new SeadPointState();

        /// <summary><see cref="RiskRoutes.SafeAnchor"/> cache: the anchor it was computed for, the result, when.</summary>
        public XZ SafeFor;
        public XZ Safe;
        public bool SafeMoved;
        public double SafeAt = double.NegativeInfinity;

        /// <summary>Since when a transport helicopter holds off a hot landing zone; NaN = it does not.</summary>
        public double LzHotSince = double.NaN;
        /// <summary>A transport helicopter flies our point until the next check: vanilla must not write its destination.</summary>
        public bool OwnCourse;

        /// <summary><see cref="RiskRoutes.AttackPointOf"/> state: the target and weapon range it was computed for, the point,
        /// whether the straight-in leg is hot, when, and whether the bot has reached it (then it attacks straight from there).</summary>
        public uint AttackFor;
        public float AttackRange;
        public XZ AttackPt;
        public bool AttackHot;
        public bool AttackReached;
        public double AttackAt = double.NegativeInfinity;

        /// <summary>The last target the target choice skipped as too dangerous, and when (trace only).</summary>
        public uint LastHotTarget;
        public double LastHotAt = double.NegativeInfinity;

        /// <summary>Per-bot risk masks of <see cref="RiskRoutes.MaskOf"/>, one with the aircraft layer and one without: the target choice asks for both in turn.</summary>
        public readonly MaskCache Masks = new MaskCache();

        /// <summary>The route as checkpoints (<see cref="RiskRoutes.Follow"/>), built from <see cref="Points"/> at each planning.</summary>
        public readonly RoutePlan Plan = new RoutePlan();
        public CheckpointKind PlanKind;
        /// <summary><see cref="PlannedAt"/> of the planning <see cref="Plan"/> was built from.</summary>
        public double PlanStamp = double.NegativeInfinity;
        /// <summary>The checkpoints after the current goal (launch, egress, home): known before the launch.</summary>
        public readonly List<Checkpoint> Tail = new List<Checkpoint>(8);
        public bool TailChanged;
        /// <summary>Off the route after a defence: plan again at the next chance.</summary>
        public bool ReplanNow;
        /// <summary>Since when the way to the goal has been above the acceptable risk (NaN = it is not).</summary>
        public double BlockedSince = double.NaN;
        /// <summary>Last <see cref="RiskRoutes.Follow"/> call: after a break the blocked time starts again.</summary>
        public double FollowedAt = double.NegativeInfinity;
        /// <summary>When the bot last asked for its way outside the terminal radius (<see cref="RiskRoutes.ViewBandOf"/>).</summary>
        public double SteeredAt = double.NegativeInfinity;
        /// <summary>The ground target given up because its way stayed closed, and until when it is not chosen again.</summary>
        public uint GivenUpTarget;
        public double GivenUpUntil = double.NegativeInfinity;
        /// <summary>Where the bot waits while the way is closed, and when that was chosen.</summary>
        public XZ Hold;
        public double HoldAt = double.NegativeInfinity;

        public void Clear()
        {
            SeadTask.Clear();
            SeadAttack.Clear();
            Plan.Clear();
            Tail.Clear();
            PlanStamp = double.NegativeInfinity;
            BlockedSince = double.NaN;
            FollowedAt = double.NegativeInfinity;
            SteeredAt = double.NegativeInfinity;
            GivenUpTarget = 0;
            GivenUpUntil = double.NegativeInfinity;
            HoldAt = double.NegativeInfinity;
            TailChanged = false;
            ReplanNow = false;
            Planned = false;
            Active = false;
            FlyBand = -1;
            OwnAltitude = false;
            NapOk = false;
            NapAt = double.NegativeInfinity;
            GradeAt = double.NegativeInfinity;
            LowAlt = float.NaN;
            LowAltAt = double.NegativeInfinity;
            AradsAt = double.NegativeInfinity;
            User = null;
            Points.Clear();
            Next = 0;
            PlannedAt = double.NegativeInfinity;
        }
    }

    /// <summary>A launch point of <see cref="SeadLaunchPoint"/> kept for one target.</summary>
    internal sealed class SeadPointState
    {
        public uint Target;
        public bool Valid;
        public SeadPoint Point;
        /// <summary>When it was last checked, and when somebody last asked for it.</summary>
        public double At = double.NegativeInfinity;
        public double UsedAt = double.NegativeInfinity;
        /// <summary>The bot goes in from the point; since when it waits there; it waited long enough for this target.</summary>
        public bool GoesIn;
        public double WaitSince = double.NaN;
        public bool GaveUp;
        /// <summary>Added to the point's altitude after the radar was not seen from it, m.</summary>
        public float ExtraMsl;
        /// <summary>SP2: no point is under the ALR, this is the least risky one; it is flown to and fired from all the same.</summary>
        public bool Forced;
        /// <summary>Traced already: no point anywhere, too high for the engines.</summary>
        public bool Unreachable;
        public double GaveUpAt = double.NegativeInfinity;
        /// <summary>SP1: the pop-up of a fighter.</summary>
        public readonly SeadPopUp PopUp = new SeadPopUp();

        public void Clear()
        {
            Target = 0;
            Valid = false;
            At = double.NegativeInfinity;
            UsedAt = double.NegativeInfinity;
            GoesIn = false;
            WaitSince = double.NaN;
            GaveUp = false;
            ExtraMsl = 0f;
            Forced = false;
            Unreachable = false;
            GaveUpAt = double.NegativeInfinity;
            PopUp.Reset();
        }
    }

    /// <summary>
    /// First consumer of the risk map (ROADMAP phase 4; the director's <c>SafestRoute</c> comes in phase 5): a bot flying to a
    /// ground target (vanilla <c>FlyToTarget</c>, also brain bots in delegate frames) or the brain's transit to its objective
    /// follows the safest route instead of the straight line, until it is within its attack (terminal) radius. A route is flown
    /// only when it lowers the exposure clearly and is not much longer; otherwise the bot flies straight, as vanilla.
    /// </summary>
    internal static class RiskRoutes
    {
        /// <summary>One bot's wish for a plan; at most one per bot in <see cref="Requests"/>.</summary>
        private sealed class PlanRequest
        {
            public BotState Bot;
            public Aircraft Aircraft;
            public XZ Goal;
            public float Terminal;
            public string User;
            public bool NewGoal;
        }

        /// <summary>The plan being computed: the request and everything read when it started.</summary>
        private sealed class PlanJob
        {
            public PlanRequest Request;
            public RiskGrid Grid;
            public int Generation;
            public int Version;
            public XZ Self;
            public RouteParams P;
            public readonly RiskMask Mask = new RiskMask();
            /// <summary>The bands to search, in the order of preference; the results are in <see cref="BandResults"/> at the same index.</summary>
            public readonly int[] Bands = new int[RiskBands.Count];
            public readonly BandOption[] Options = new BandOption[RiskBands.Count];
            public int Count;
            public int Index;
            /// <summary>The first band is the aircraft's own altitude, not an order (support aircraft, helicopters, glide bombers).</summary>
            public bool OwnFirst;
            /// <summary>The bands are listed from the highest down (<see cref="HighSead"/>).</summary>
            public bool HighFirst;
            public int Committed;
            public double RouteDist;
            public bool WasActive;
            public bool StrikeLike;
            public long Ticks;
            public long MaxStepTicks;
            public int Frames;
        }

        private static readonly Router Router = new Router();
        private static readonly Router LegRouter = new Router();
        private static readonly RouteResult[] BandResults = NewResults();
        private static readonly RouteResult LegResult = new RouteResult();
        private static readonly List<PlanRequest> Requests = new List<PlanRequest>(32);
        private static readonly PlanJob Job = new PlanJob();
        private static int _lastLegFrame = -1;
        /// <summary>While a goal waits for its plan the old route serves only when the goal moved less than this.</summary>
        private const double OldRouteMeters = 10000.0;
        /// <summary>A bot this far from where its route was planned gets a new one when it rejoins.</summary>
        private const double RejoinReplanMeters = 8000.0;
        private static readonly int FlyingToTargetMode = CombatModesAccess.AttackModeValue("FlyingToTarget");

        public const string UserStrike = "strike";
        public const string UserTransit = "transit";

        private static RouteResult[] NewResults()
        {
            var all = new RouteResult[RiskBands.Count];
            for (int i = 0; i < all.Length; i++)
            {
                all[i] = new RouteResult();
            }
            return all;
        }

        // ---------------------------------------------------------------- altitude bands

        /// <summary>
        /// The band the aircraft flies its way in: the plan's order, else as low as it can. Aircraft with an altitude of their own
        /// (<see cref="KeepsOwnAltitude"/>) are in the band they are in.
        /// </summary>
        public static int BandOf(BotState bot, Aircraft aircraft)
        {
            RouteState r = bot.Route;
            if (HoldsAtSeadPoint(bot))
            {
                return RiskBands.General;
            }
            if (PoppedUp(bot) != null)
            {
                return RiskConfig.Bands.Of(aircraft.radarAlt);
            }
            if (AltitudeOrdered(bot))
            {
                return r.FlyBand == RiskBands.Nap && !CanNap(bot, aircraft) ? RiskBands.Low : r.FlyBand;
            }
            if (KeepsOwnAltitude(bot, aircraft))
            {
                return RiskConfig.Bands.Of(aircraft.radarAlt);
            }
            return CanNap(bot, aircraft) ? RiskBands.Nap : RiskBands.Low;
        }

        /// <summary>
        /// The band the risk map picture shows for this bot: that of its route while it flies one (also while it still climbs or
        /// descends to it), else the one it is in. The order of an old plan outlives the route, so it does not count in a fight.
        /// </summary>
        public static int ViewBandOf(BotState bot, Aircraft aircraft)
        {
            double age = Time.timeSinceLevelLoad - bot.Route.SteeredAt;
            return RiskConfig.RoutingOn && age >= 0.0 && age <= FollowGapSeconds
                ? BandOf(bot, aircraft) : RiskConfig.Bands.Of(aircraft.radarAlt);
        }

        /// <summary>Whether the band of <see cref="BandOf"/> is an altitude order to this aircraft.</summary>
        public static bool AltitudeOrdered(BotState bot)
        {
            RouteState r = bot.Route;
            if (HoldsAtSeadPoint(bot))
            {
                return true;
            }
            return r.Planned && r.FlyBand >= 0
                && (r.Active || (r.FlyBand <= RiskBands.Low && !r.OwnAltitude) || (r.FlyBand >= RiskBands.General && HighSead(bot)));
        }

        /// <summary>A big aircraft with anti-radar missiles on a SEAD sortie: flies high when that is safe (<see cref="AltBandPolicy.IsHighSead"/>).</summary>
        public static bool HighSead(BotState bot)
        {
            Pure.Director.Assignment task = DirectorConfig.On ? bot.Assignment : null;
            Aircraft aircraft = bot.Aircraft;
            return RiskConfig.HighSead != null && RiskConfig.HighSead.Value && task != null && !task.Stratobomb
                && task.Raid == Pure.Director.RaidKind.None // a raid goes in low
                && task.Role == Pure.Director.MissionType.Sead && aircraft != null
                && AltBandPolicy.IsHighSead(bot.IsPlane, true, AradsLeft(bot.Route, aircraft), aircraft.maxRadius);
        }

        /// <summary>A fighter on SEAD with anti-radar missiles of <paramref name="range"/>: low to its launch point, up, salvo, down (SP1).</summary>
        private static bool PopUpSead(BotState bot, float range)
        {
            Pure.Director.Assignment task = DirectorConfig.On ? bot.Assignment : null;
            Aircraft aircraft = bot.Aircraft;
            return RiskConfig.SeadPopUp != null && RiskConfig.SeadPopUp.Value && task != null && !task.Stratobomb
                && task.Role == Pure.Director.MissionType.Sead && aircraft != null
                && SeadPopUp.Applies(bot.IsPlane, true, AradsLeft(bot.Route, aircraft), range, aircraft.maxRadius);
        }

        /// <summary>The launch point of a fighter that climbs to it or shoots from its height now; null = it is low.</summary>
        private static SeadPointState PoppedUp(BotState bot)
        {
            SeadPointState s = bot.Route.SeadAttack;
            return s.Valid && s.PopUp.HoldsHeight && Time.timeSinceLevelLoad - s.UsedAt <= SeadPointAttackSeconds
                && bot.Assignment != null && bot.Assignment.Role == Pure.Director.MissionType.Sead ? s : null;
        }

        /// <summary>Whether a fighter climbs to its launch height or holds it now.</summary>
        public static bool IsPoppedUp(BotState bot) => PoppedUp(bot) != null;

        /// <summary>A fighter still low on its way to its launch point: vanilla's own climb to a hidden target would come far too early.</summary>
        public static bool LowToSeadPoint(BotState bot)
        {
            SeadPointState s = bot.Route.SeadAttack;
            return s.Valid && s.PopUp.Phase == SeadPopUpPhase.Approach && Time.timeSinceLevelLoad - s.UsedAt <= SeadPointAttackSeconds;
        }

        /// <summary>The salvo is out: the fighter goes down again. A later attack starts with a new approach.</summary>
        public static void EndPopUp(BotState bot)
        {
            if (bot.Route.SeadAttack.PopUp.Phase != SeadPopUpPhase.Off)
            {
                bot.Route.SeadAttack.PopUp.Leave();
            }
        }

        /// <summary>SP2: the assigned radar outranges every way in, and the bot goes to its least risky launch point all the same.</summary>
        public static bool ForcedSead(BotState bot, uint targetId)
        {
            SeadPointState s = bot.Route.SeadTask;
            return s.Forced && s.Valid && SameSite(s.Target, targetId) && Time.timeSinceLevelLoad - s.UsedAt <= SeadPointTaskSeconds
                && bot.Assignment != null && bot.Assignment.Role == Pure.Director.MissionType.Sead && AradsOf(bot) > 0;
        }

        /// <summary>Distance from the assigned radar to the launch point the bot works with, m; 0 = none.</summary>
        public static float LaunchPointDistance(BotState bot)
        {
            SeadPointState s = RiskConfig.RoutingOn && AradsOf(bot) > 0 ? CurrentSeadPoint(bot) : null;
            return s != null ? s.Point.Distance : 0f;
        }

        /// <summary>The task may name a StratoLance launcher, while the anti-radar missile goes at the radar truck beside it.</summary>
        private static bool SameSite(uint a, uint b)
        {
            return a == b || (UnitRegistry.TryGetUnit(new PersistentID { Id = a }, out Unit ua) && UnitRegistry.TryGetUnit(new PersistentID { Id = b }, out Unit ub)
                && ua != null && ub != null && Pure.Risk.SamBattery.SameSite(a, XzOf(ua), b, XzOf(ub)));
        }

        private static XZ XzOf(Unit u)
        {
            GlobalPosition p = u.GlobalPosition();
            return new XZ(p.x, p.z);
        }

        /// <summary>
        /// Reach of the air defence an anti-radar missile's target belongs to, m: its own missiles, or those of the launchers that a radar
        /// truck guides (a truck has no weapon itself, its site on the risk map has).
        /// </summary>
        public static float SiteReach(FactionHQ hq, Unit target)
        {
            float reach = Director.TargetGate.SurfaceAdRange(target);
            AdStation[] stations = target != null ? RiskMap.ThreatOf(hq, target.persistentID.Id)?.Stations : null;
            for (int i = 0; stations != null && i < stations.Length; i++)
            {
                reach = Mathf.Max(reach, stations[i].Range);
            }
            return reach;
        }

        /// <summary>
        /// Asked by the fire gate, while vanilla flies the attack and does not come back to <see cref="OnFlyToTarget"/>: keeps the launch height.
        /// Distance from which a popped-up fighter fires whatever it could gain by closing in, m; 0 = it has not popped up at this target.
        /// </summary>
        public static float PopUpFireRange(BotState bot, uint targetId)
        {
            SeadPointState s = PoppedUp(bot);
            if (s == null || s.Target != targetId)
            {
                return 0f;
            }
            s.UsedAt = Time.timeSinceLevelLoad;
            return s.Point.Distance + PopUpFireMargin;
        }

        private const float PopUpFireMargin = 1500f;

        /// <summary>Anti-radar missiles still on board; counted once a second.</summary>
        private static int AradsLeft(RouteState r, Aircraft aircraft)
        {
            double now = Time.timeSinceLevelLoad;
            if (now < r.AradsAt + 1.0 && now >= r.AradsAt)
            {
                return r.Arads;
            }
            r.AradsAt = now;
            r.Arads = 0;
            List<WeaponStation> stations = aircraft.weaponStations;
            for (int i = 0; stations != null && i < stations.Count; i++)
            {
                WeaponStation st = stations[i];
                WeaponInfo wi = st != null ? st.WeaponInfo : null;
                if (wi != null && wi.missile && !wi.jammer && st.Ammo > 0 && IsArad(wi))
                {
                    r.Arads += st.Ammo;
                }
            }
            return r.Arads;
        }

        /// <summary>
        /// Whether a <see cref="HighSead"/> aircraft holds a high band now, on its route and after it up to the launch, or a fighter its launch
        /// height (<see cref="SeadPopUp"/>), and at which altitude (<paramref name="msl"/>; <paramref name="ground"/> = the terrain under it).
        /// </summary>
        public static bool HoldsHigh(BotState bot, Aircraft aircraft, out float msl, out float ground)
        {
            msl = 0f;
            ground = 0f;
            SeadPointState popped = RiskConfig.RoutingOn ? PoppedUp(bot) : null;
            if (popped != null)
            {
                GlobalPosition at = aircraft.GlobalPosition();
                ground = Terrain.TerrainMap.IsReady ? Terrain.TerrainMap.GroundAt(at.x, at.z) : 0f;
                msl = popped.Point.Msl;
                return true;
            }
            int band = HoldsAtSeadPoint(bot) ? RiskBands.General : bot.Route.FlyBand;
            if (band < RiskBands.General || !RiskConfig.RoutingOn || !AltitudeOrdered(bot) || !HighSead(bot))
            {
                return false;
            }
            GlobalPosition p = aircraft.GlobalPosition();
            ground = Terrain.TerrainMap.IsReady ? Terrain.TerrainMap.GroundAt(p.x, p.z) : 0f;
            msl = HighBandMsl(aircraft, band, ground);
            SeadPointState point = CurrentSeadPoint(bot);
            if (point != null)
            {
                msl = Math.Max(msl, point.Point.Msl);
            }
            return true;
        }

        // ---------------------------------------------------------------- launch point of a SEAD aircraft (tracker #52, SP1, SP2)

        private const double SeadPointRefreshSeconds = 10.0;
        /// <summary>A point nobody asked for this long is not flown to any more (the director asks once per tick).</summary>
        private const double SeadPointTaskSeconds = 60.0;
        private const double SeadPointAttackSeconds = 5.0;

        /// <summary>The point the bot works with now: that of vanilla's target, else that of its assigned radar; null = none.</summary>
        private static SeadPointState CurrentSeadPoint(BotState bot)
        {
            RouteState r = bot.Route;
            double now = Time.timeSinceLevelLoad;
            if (r.SeadAttack.Valid && now - r.SeadAttack.UsedAt <= SeadPointAttackSeconds)
            {
                return r.SeadAttack;
            }
            Pure.Director.Assignment task = bot.Assignment;
            return r.SeadTask.Valid && now - r.SeadTask.UsedAt <= SeadPointTaskSeconds && task != null && task.TargetId == r.SeadTask.Target
                ? r.SeadTask : null;
        }

        /// <summary>With a launch point and no route under way the aircraft climbs, whatever the last plan ordered (or without one).</summary>
        private static bool HoldsAtSeadPoint(BotState bot)
        {
            RouteState r = bot.Route;
            return !r.Active && r.FlyBand < RiskBands.General && RiskConfig.RoutingOn && CurrentSeadPoint(bot) != null && HighSead(bot);
        }

        /// <summary>
        /// The launch point where a heavy SEAD aircraft waits for its assigned radar. False = none, or not such an aircraft: a fighter does not
        /// wait at its point, and nobody at a forced one (SP2). Both are looked up here, so that <see cref="ForcedSead"/> knows the radar.
        /// </summary>
        public static bool TrySeadPoint(BotState bot, uint radarId, XZ radar, float range, out XZ point)
        {
            point = default;
            if (bot == null || bot.Aircraft == null || !RefreshSeadPoint(bot, bot.Route.SeadTask, "task", radarId, radar, range))
            {
                return false;
            }
            point = bot.Route.SeadTask.Point.Pos;
            return !bot.Route.SeadTask.Forced && HighSead(bot);
        }

        /// <summary>Whether the bot still climbs at its launch point for this target instead of attacking it.</summary>
        public static bool WaitsAtSeadPoint(BotState bot, uint targetId)
        {
            SeadPointState s = bot.Route.SeadAttack;
            return s.Valid && s.Target == targetId && !s.GoesIn && !s.GaveUp && ReferenceEquals(CurrentSeadPoint(bot), s)
                && (HighSead(bot) || s.PopUp.Phase == SeadPopUpPhase.Approach || s.PopUp.Phase == SeadPopUpPhase.Climb);
        }

        /// <summary>The launch point a heavy SEAD aircraft or a popped-up fighter works with now, and its radar. False = none.</summary>
        public static bool TryCurrentSeadPoint(BotState bot, out SeadPoint point, out uint targetId)
        {
            point = default;
            targetId = 0;
            SeadPointState s = bot != null && bot.Aircraft != null && RiskConfig.RoutingOn && RiskConfig.SeadStandoffLaunch.Value
                ? HighSead(bot) ? CurrentSeadPoint(bot) : PoppedUp(bot) : null;
            if (s == null)
            {
                return false;
            }
            point = s.Point;
            targetId = s.Target;
            return true;
        }

        /// <summary>Anti-radar missiles left, for a bot that may have none (<see cref="HighSead"/> is false then).</summary>
        public static int AradsOf(BotState bot) => AradsLeft(bot.Route, bot.Aircraft);

        /// <summary>Trace: the aircraft turns away after its salvo (<see cref="SeadLaunchPoint.ShouldLeave"/>).</summary>
        public static void TraceSeadEgress(BotState bot, uint targetId, SeadPoint point, float distance, float alt)
        {
            EmitSeadPoint(bot, targetId, point, "egress", "egress", distance, alt);
        }

        private static bool RefreshSeadPoint(BotState bot, SeadPointState s, string user, uint targetId, XZ target, float range)
        {
            Aircraft aircraft = bot.Aircraft;
            RiskGrid grid = RiskConfig.RoutingOn ? RiskMap.GridOf(aircraft.NetworkHQ) : null;
            bool popUp = PopUpSead(bot, range);
            if (grid == null || !RiskConfig.SeadStandoffLaunch.Value || !Terrain.TerrainMap.IsReady || !(popUp || HighSead(bot))
                || !AttackCommit.IsStandoffArad(range, true))
            {
                s.Valid = false;
                return false;
            }
            double now = Time.timeSinceLevelLoad;
            if (s.Target != targetId)
            {
                s.Clear();
                s.Target = targetId;
                SeadPointState task = bot.Route.SeadTask;
                if (!ReferenceEquals(s, task) && task.Valid && SameSite(task.Target, targetId))
                {
                    s.Point = task.Point; // the same radar: go on with the point it waits at
                    s.Forced = task.Forced;
                    s.Valid = true;
                }
            }
            s.UsedAt = now;
            if (now < s.At + SeadPointRefreshSeconds)
            {
                return s.Valid;
            }
            s.At = now;
            GlobalPosition p = aircraft.GlobalPosition();
            float flameout = aircraft.definition != null ? Brain.EngineBook.Get(aircraft.definition).FlameoutAltitude : 0f;
            float samRange = UnitRegistry.TryGetUnit(new PersistentID { Id = targetId }, out Unit radar) ? SiteReach(aircraft.NetworkHQ, radar) : 0f;
            var q = new SeadPointQuery
            {
                Grid = grid,
                Mask = MaskOf(bot),
                Dem = Terrain.TerrainMap.Grid,
                Self = new XZ(p.x, p.z),
                SelfMsl = p.y,
                Target = target,
                TargetMsl = Terrain.TerrainMap.GroundAt(target.X, target.Z) + 5f,
                WeaponRange = range,
                CloseRange = Pure.Tactics.AgLaunchRange.AradCloseMeters(BrainConfig.AradCloseRange.Value, samRange),
                GeneralRef = RiskConfig.GeneralRef.Value,
                GeneralTop = RiskConfig.GeneralTop.Value,
                CeilingMsl = flameout > 1000f ? flameout - AltBandPolicy.DefaultFlameoutMarginMeters : RiskConfig.GeneralTop.Value,
                Alr = AlrOf(bot),
                MapX = MapInfo.SizeX,
                MapZ = MapInfo.SizeZ,
                PopUp = popUp,
                Bands = RiskConfig.Bands,
            };
            // A fighter that climbs or shoots keeps its point; a forced one is looked for again only while it is still low (a better one may open).
            if (s.Valid && (!s.Forced || s.PopUp.HoldsHeight) && XZ.Distance(s.Point.Pos, target) <= range * 0.9
                && SeadLaunchPoint.Evaluate(in q, s.Point.Pos, s.Forced ? float.PositiveInfinity : q.Alr * SeadLaunchPoint.KeepRiskFactor, out SeadPoint kept))
            {
                s.Point = kept;
                s.Point.Msl = Mathf.Min(kept.Msl + s.ExtraMsl, Mathf.Max(kept.Msl, q.CeilingMsl));
                return true;
            }
            bool had = s.Valid;
            bool wasForced = s.Forced;
            XZ old = s.Point.Pos;
            s.ExtraMsl = 0f;
            s.Forced = false;
            s.Valid = SeadLaunchPoint.Find(in q, out s.Point);
            // SP2, the user's decision: at the assigned radar that outranges every way in the salvo is fired at any risk. In a raid at any radar.
            if (!s.Valid && RiskConfig.SeadPopUp.Value && SameSite(bot.Assignment.TargetId, targetId)
                && (Brain.RaidControl.OnSurfaceRaid(bot) || Pure.Tactics.AgLaunchRange.OutrangesClosing(samRange)))
            {
                s.Forced = s.Valid = SeadLaunchPoint.FindForced(in q, out s.Point);
                if (!s.Valid && !s.Unreachable)
                {
                    TraceSeadPoint(bot, s, "unreachable", user, q.Self, target, p.y); // too high for the engines everywhere
                }
                s.Unreachable = !s.Valid;
            }
            if (s.Valid && !(had && s.Forced && wasForced && XZ.Distance(old, s.Point.Pos) < 1.0))
            {
                if (!s.PopUp.GaveUp)
                {
                    s.PopUp.Reset(); // another point: low again on the way to it
                }
                TraceSeadPoint(bot, s, s.Forced ? "forced" : "new", user, q.Self, target, p.y);
            }
            return s.Valid;
        }

        /// <summary>
        /// Keeps the bot at its launch point until it is high enough to see <paramref name="target"/>, at most
        /// <see cref="SeadLaunchPoint.MaxWaitSeconds"/>. A bot that went in and still does not see it (<paramref name="obscured"/>, vanilla's own
        /// check, which the terrain grid does not always match) comes back and climbs more. False = attack.
        /// </summary>
        private static bool SeadWait(BotState bot, Aircraft aircraft, uint targetId, GlobalPosition target, float range, bool obscured,
            out GlobalPosition destination)
        {
            destination = target;
            var t = new XZ(target.x, target.z);
            SeadPointState s = bot.Route.SeadAttack;
            bool resumed = Time.timeSinceLevelLoad - s.UsedAt <= SeadPointAttackSeconds;
            if (s.PopUp.GaveUp && Time.timeSinceLevelLoad - s.GaveUpAt > PopUpRetrySeconds)
            {
                s.GaveUp = false;
                s.PopUp.Reset();
            }
            if (!RefreshSeadPoint(bot, s, "attack", targetId, t, range) || s.GaveUp)
            {
                return false;
            }
            if (PopUpSead(bot, range))
            {
                if (bot.Brain.Egress.Active)
                {
                    return false; // on its way out after a salvo: not up again yet
                }
                if (!resumed)
                {
                    s.PopUp.Reset(); // a new approach, for example after a missile defence
                    s.GoesIn = false;
                }
                return PopUpWait(bot, aircraft, s, target, range, obscured, out destination);
            }
            GlobalPosition p = aircraft.GlobalPosition();
            var self = new XZ(p.x, p.z);
            double now = Time.timeSinceLevelLoad;
            float radius = Director.DirectorSteer.OrbitRadius(aircraft);
            bool near = XZ.Distance(self, s.Point.Pos) <= radius * 1.5f;
            float eye = Terrain.TerrainMap.GroundAt(t.X, t.Z) + 5f;
            if (s.GoesIn && SeadLaunchPoint.TurnsBack((float)XZ.Distance(self, t), s.Point.Distance, obscured))
            {
                s.GoesIn = false;
                s.ExtraMsl += SeadLaunchPoint.TurnBackClimb;
                s.Point.Msl += SeadLaunchPoint.TurnBackClimb; // the next refresh limits it to the ceiling
                TraceSeadPoint(bot, s, "back", "attack", self, t, p.y);
            }
            bool seen = !obscured && XZ.Distance(self, t) <= range && p.y >= Terrain.TerrainMap.Grid.MinVisibleHeight(t.X, eye, t.Z, self.X, self.Z);
            bool goes = seen || (SeadLaunchPoint.HighEnough(p.y, s.Point.Msl, s.GoesIn) && (near || s.GoesIn));
            if (goes)
            {
                if (!s.GoesIn)
                {
                    TraceSeadPoint(bot, s, "go_in", "attack", self, t, p.y);
                }
                s.GoesIn = true;
                return false;
            }
            s.GoesIn = false;
            if (near && double.IsNaN(s.WaitSince))
            {
                s.WaitSince = now;
            }
            if (now - s.WaitSince > SeadLaunchPoint.MaxWaitSeconds)
            {
                s.GaveUp = true;
                TraceSeadPoint(bot, s, "timeout", "attack", self, t, p.y);
                return false;
            }
            var goal = new GlobalPosition((float)s.Point.Pos.X, s.Point.Msl, (float)s.Point.Pos.Z);
            if (Follow(bot, aircraft, goal, CheckpointKind.Launch, radius * 1.5f, UserStrike, out destination))
            {
                GoOnThroughBlock(bot, s, goal, ref destination);
                return true;
            }
            Pure.Tactics.Orbit.Point(self.X, self.Z, s.Point.Pos.X, s.Point.Pos.Z, radius, 40f, (bot.Id & 1) == 0, 1.5f, out double x, out double z);
            destination = new GlobalPosition((float)x, s.Point.Msl, (float)z);
            return true;
        }

        /// <summary>SP2: a closed way does not stop the bot on its way to a forced point.</summary>
        private static void GoOnThroughBlock(BotState bot, SeadPointState s, GlobalPosition goal, ref GlobalPosition destination)
        {
            if (s.Forced && bot.Route.Plan.Blocked)
            {
                destination = goal;
                bot.Route.BlockedSince = double.NaN;
            }
        }

        /// <summary>
        /// SP1, a fighter: low along its route to the launch point, up just before it, then at that height toward the radar until vanilla fires
        /// or the radar stays unseen for too long. False = fly to the target.
        /// </summary>
        private static bool PopUpWait(BotState bot, Aircraft aircraft, SeadPointState s, GlobalPosition target, float range, bool obscured,
            out GlobalPosition destination)
        {
            destination = target;
            var t = new XZ(target.x, target.z);
            GlobalPosition p = aircraft.GlobalPosition();
            var self = new XZ(p.x, p.z);
            float toRadar = (float)XZ.Distance(self, t);
            SeadPopUpPhase was = s.PopUp.Phase;
            if (was == SeadPopUpPhase.Shoot && obscured && toRadar < s.Point.Distance - PopUpFirstStep - s.ExtraMsl * PopUpStepRatio)
            {
                // The game's own line of sight is stricter than the terrain grid: higher, without turning back.
                s.ExtraMsl += SeadLaunchPoint.TurnBackClimb;
                s.Point.Msl += SeadLaunchPoint.TurnBackClimb;
            }
            SeadPopUpPhase phase = s.PopUp.Next(new SeadPopUpInput
            {
                ToPoint = (float)XZ.Distance(self, s.Point.Pos),
                ToRadar = toRadar,
                PointDistance = s.Point.Distance,
                SelfMsl = p.y,
                NeedMsl = s.Point.Msl,
                Seen = !obscured && toRadar <= range,
                Now = Time.timeSinceLevelLoad,
            });
            if (phase != was && phase != SeadPopUpPhase.Approach)
            {
                TraceSeadPoint(bot, s, phase == SeadPopUpPhase.Climb ? "climb" : phase == SeadPopUpPhase.Shoot ? "go_in" : "timeout", "popup", self, t, p.y);
            }
            s.GoesIn = phase == SeadPopUpPhase.Shoot;
            s.GaveUp = s.PopUp.GaveUp;
            if (s.GaveUp)
            {
                s.GaveUpAt = Time.timeSinceLevelLoad;
            }
            if (phase == SeadPopUpPhase.Shoot || phase == SeadPopUpPhase.Off)
            {
                return false;
            }
            var goal = new GlobalPosition((float)s.Point.Pos.X, target.y, (float)s.Point.Pos.Z);
            if (phase == SeadPopUpPhase.Climb)
            {
                // Straight on, never back to a point already passed.
                destination = toRadar > s.Point.Distance && XZ.Distance(self, s.Point.Pos) > PopUpPointRadius ? goal : target;
                return true;
            }
            if (Follow(bot, aircraft, goal, CheckpointKind.Launch, PopUpPointRadius, UserStrike, out destination))
            {
                GoOnThroughBlock(bot, s, goal, ref destination);
            }
            return true;
        }

        private const float PopUpPointRadius = 1500f;
        /// <summary>A fighter that does not see the radar climbs more this far inside its point, then again after 1.5 m for each metre of the last step.</summary>
        private const float PopUpFirstStep = 1000f;
        private const float PopUpStepRatio = 1.5f;
        /// <summary>After a pop-up without sight of the radar the next one is tried this much later, s.</summary>
        private const double PopUpRetrySeconds = 60.0;

        private static void TraceSeadPoint(BotState bot, SeadPointState s, string action, string user, XZ self, XZ target, float alt)
        {
            EmitSeadPoint(bot, s.Target, s.Point, action, user, (float)XZ.Distance(self, target), alt);
        }

        private static void EmitSeadPoint(BotState bot, uint targetId, SeadPoint point, string action, string user, float own, float alt)
        {
            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.SeadPoint);
            e.A = action;
            e.B = user;
            e.I0 = targetId;
            e.F0 = point.Distance;
            e.F1 = own;
            e.F2 = point.Msl;
            e.F3 = alt;
            e.F4 = point.Risk;
            e.F5 = AlrOf(bot);
            e.F6 = (float)point.Pos.X;
            e.F7 = (float)point.Pos.Z;
            TraceLog.Emit(ref e, bot);
        }

        private static bool IsArad(WeaponInfo weapon) => weapon.effectiveness.antiRadar >= Pure.Director.Capability.ArmMinAntiRadar;

        /// <summary>Within this distance of its target a bot with <paramref name="weapon"/> is committed (<see cref="AttackCommit.Range"/>).</summary>
        public static float CommitRange(WeaponInfo weapon)
        {
            return AttackCommit.Range(weapon.targetRequirements.maxRange, IsArad(weapon), RiskConfig.AradCommitFraction.Value);
        }

        /// <summary>Support aircraft, stratobombers, glide bombers and helicopters have an altitude of their own; so has everyone with low flying off.</summary>
        internal static bool KeepsOwnAltitude(BotState bot, Aircraft aircraft)
        {
            if (HighSead(bot))
            {
                return false; // before the support check: a Medusa with ARADs on SEAD is routed too
            }
            if (OwnBandOnly(bot) || (BrainConfig.LowAltEnabled != null && !BrainConfig.LowAltEnabled.Value))
            {
                return true;
            }
            Pure.Director.Capability cap = Director.CapabilityReader.Of(aircraft);
            return cap.GlideBombStores > 0 && cap.GlideBombStores == cap.AgStores;
        }

        private static bool OwnBandOnly(BotState bot)
        {
            return !bot.IsPlane || IsSupportAirframe(bot) || (bot.Assignment != null && bot.Assignment.Stratobomb);
        }

        /// <summary>Whether this aircraft can fly under 45 m where it is now (<see cref="Pure.Brain.LowAltPolicy.CanFlyNap"/>); checked twice a second.</summary>
        public static bool CanNap(BotState bot, Aircraft aircraft)
        {
            RouteState r = bot.Route;
            double now = Time.timeSinceLevelLoad;
            if (now < r.NapAt + 0.5 && now >= r.NapAt)
            {
                return r.NapOk;
            }
            r.NapAt = now;
            if (!bot.IsPlane || BrainConfig.NapEnabled == null || !BrainConfig.NapEnabled.Value || !Terrain.TerrainMap.IsReady || aircraft.rb == null)
            {
                return r.NapOk = false;
            }
            return r.NapOk = Pure.Brain.LowAltPolicy.CanFlyNap(
                aircraft.speed, GLimitOf(bot), aircraft.maxRadius, bot.Brain.Skill, BrainConfig.NapMinSkill.Value, GradeAhead(bot, aircraft), r.NapOk);
        }

        /// <summary>Steepest ground on the next seconds of flight, measured twice a second; infinite without a terrain map.</summary>
        public static float GradeAhead(BotState bot, Aircraft aircraft)
        {
            RouteState r = bot.Route;
            double now = Time.timeSinceLevelLoad;
            if (now >= r.GradeAt + 0.5 || now < r.GradeAt)
            {
                r.GradeAt = now;
                r.Grade = float.PositiveInfinity;
                if (Terrain.TerrainMap.IsReady && aircraft.rb != null)
                {
                    GlobalPosition p = aircraft.GlobalPosition();
                    Vector3 v = aircraft.rb.linearVelocity;
                    r.Grade = Pure.Brain.LowAltPolicy.GradeAhead(Terrain.TerrainMap.Grid, p.x, p.z, v.x, v.z);
                }
            }
            return r.Grade;
        }

        /// <summary>
        /// Radar altitude of a plane on a low leg, for every mode that flies low: <see cref="Pure.Brain.LowAltPolicy.TargetRadarAlt"/>, less
        /// where the ground ahead is gentle (TF6, needs the terrain follower). Does not check the exceptions (AWACS, glide bombs, pop-up).
        /// </summary>
        public static float LowRadarAlt(BotState bot, Aircraft aircraft)
        {
            RouteState r = bot.Route;
            double now = Time.timeSinceLevelLoad;
            double age = now - r.LowAltAt;
            if (age >= 0.0 && age < 0.5 && !float.IsNaN(r.LowAlt))
            {
                return r.LowAlt;
            }
            float baseM = BrainConfig.LowAltBaseMeters != null ? BrainConfig.LowAltBaseMeters.Value : Pure.Brain.LowAltPolicy.DefaultBaseMeters;
            float maxM = BrainConfig.LowAltMaxMeters != null ? BrainConfig.LowAltMaxMeters.Value : Pure.Brain.LowAltPolicy.DefaultMaxMeters;
            float gLim = GLimitOf(bot);
            float alt = Pure.Brain.LowAltPolicy.TargetRadarAlt(
                aircraft.speed, gLim, aircraft.GetAircraftParameters().minimumRadarAlt, aircraft.maxRadius,
                false, false, false, false, true, baseM, maxM);
            if (BrainConfig.AdaptiveHold != null && BrainConfig.AdaptiveHold.Value && Brain.TerrainFollower.On)
            {
                float grade = GradeAhead(bot, aircraft);
                alt = Pure.Brain.LowAltPolicy.AgileTop(
                    alt, BrainConfig.AgileMeters.Value, aircraft.speed, gLim, aircraft.maxRadius, bot.Brain.Skill, BrainConfig.NapMinSkill.Value, grade);
                float low = Pure.Brain.LowAltPolicy.AdaptiveRadarAlt(
                    alt, aircraft.speed, gLim, aircraft.maxRadius, bot.Brain.Skill, BrainConfig.NapMinSkill.Value, grade);
                alt = BrainConfig.NapEnabled.Value ? low : Math.Min(alt, Math.Max(low, RiskBands.DefaultNapTop));
            }
            r.LowAlt = Pure.Brain.LowAltPolicy.Smooth(age >= 0.0 && age < 2.0 ? r.LowAlt : float.NaN, alt, (float)Math.Min(age, 2.0));
            r.LowAltAt = now;
            return r.LowAlt;
        }

        public static float GLimitOf(BotState bot) => bot.Brain.Fbw.Known ? bot.Brain.Fbw.GLimit : 7f;

        /// <summary>Altitude (MSL) flown in <paramref name="band"/> General or VeryHigh over ground at <paramref name="ground"/>, under the engine's ceiling.</summary>
        public static float HighBandMsl(Aircraft aircraft, int band, float ground)
        {
            float flameout = aircraft.definition != null ? Brain.EngineBook.Get(aircraft.definition).FlameoutAltitude : 0f;
            if (band == RiskBands.VeryHigh)
            {
                return AltBandPolicy.TargetVeryHighMsl(ground, RiskConfig.GeneralTop.Value, RiskConfig.VeryHighRef.Value, flameout);
            }
            float msl = ground + RiskConfig.GeneralRef.Value;
            return flameout > 1000f ? Math.Min(msl, flameout - AltBandPolicy.DefaultFlameoutMarginMeters) : msl;
        }

        /// <summary>The steepest climb of <see cref="OnFlyToTarget"/> to a held band, as height over distance (8.5°), and to a fighter's launch height (20°).</summary>
        private const float HoldClimbSlope = 0.15f;
        private const float PopUpClimbSlope = 0.36f;

        /// <summary>
        /// Postfix of <c>AIPilotCombatModes.FlyToTarget(checkMode: true)</c>: steer to the next waypoint of a ground target's route. An
        /// aircraft that holds a high band (<see cref="HoldsHigh"/>) flies to a point at that altitude, not along the terrain: vanilla's
        /// terrain following ends at 8000 m.
        /// </summary>
        public static void OnFlyToTarget(AIPilotCombatModes state, Aircraft aircraft, Unit target, WeaponInfo weapon, ref GlobalPosition destination,
            ref bool followTerrain, bool obscured)
        {
            BotState bot = BotRegistry.Get(aircraft);
            if (bot == null || !bot.IsPlane)
            {
                return;
            }
            if (target == null || target is Aircraft || weapon == null || CombatModesAccess.GetAttackMode(state) != FlyingToTargetMode)
            {
                if (bot.Route.Active && bot.Route.User == UserStrike)
                {
                    Release(bot, target == null ? "no_target" : target is Aircraft ? "air_target" : "attack");
                }
                return;
            }
            if (Brain.NavigateMode.On && RiskMap.GridOf(aircraft.NetworkHQ) != null && aircraft.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition known))
            {
                // Vanilla turned the destination away from threats (up to 80°), and a route to that point leads past the target.
                destination = known;
            }
            float range = weapon.targetRequirements.maxRange;
            float terminal = AttackCommit.Terminal(range, IsArad(weapon), RiskConfig.AradCommitFraction.Value,
                RiskConfig.TerminalMin.Value, RiskConfig.TerminalRangeFactor.Value);
            uint targetId = target.persistentID.Id;
            if (bot.Route.TargetId != targetId && bot.Route.User == UserStrike)
            {
                bot.Route.ReplanNow = true;
                bot.Route.BlockedSince = double.NaN;
            }
            bot.Route.TargetId = targetId;
            if (IsArad(weapon) && SeadWait(bot, aircraft, targetId, destination, range, obscured, out GlobalPosition wait))
            {
                destination = wait; // climbs at its launch point first
            }
            else if (AttackPointOf(bot, aircraft, target, destination, range, CommitRange(weapon), out GlobalPosition attack))
            {
                // Phase 5: the straight-in leg is hot; go to the safest launch point on the ring and attack from there.
                destination = Follow(bot, aircraft, attack, CheckpointKind.Launch, AttackReachRadius, UserStrike, out GlobalPosition w) ? w : attack;
            }
            else if (Follow(bot, aircraft, destination, CheckpointKind.Ip, terminal, UserStrike, out GlobalPosition waypoint))
            {
                destination = waypoint;
            }
            if (HoldsHigh(bot, aircraft, out float msl, out _))
            {
                GlobalPosition sp = aircraft.GlobalPosition();
                float dx = destination.x - sp.x;
                float dz = destination.z - sp.z;
                destination.y = Mathf.Min(msl, sp.y + Mathf.Sqrt(dx * dx + dz * dz) * (IsPoppedUp(bot) ? PopUpClimbSlope : HoldClimbSlope));
                followTerrain = false;
            }
            if (RiskConfig.CheckpointsOn && BlockedSeconds(bot) > MaxStrikeBlockedSeconds)
            {
                Release(bot, "blocked_timeout");
                // The way stays closed until a new plan says otherwise, and the target is left alone for a while.
                bot.Route.ReplanNow = true;
                bot.Route.BlockedSince = double.NaN;
                bot.Route.GivenUpTarget = targetId;
                bot.Route.GivenUpUntil = Time.timeSinceLevelLoad + GiveUpSeconds;
                Brain.BrainAccess.SetTarget(state, null);
                Brain.BrainAccess.SetWeaponInfo(state, null);
                Brain.BrainAccess.ResetTimeWithoutTarget(state);
                if (ReferenceEquals(bot.Brain.Target, target))
                {
                    bot.Brain.Target = null;
                    bot.Brain.TargetKeptSince = float.NaN;
                }
            }
        }

        private const float MaxStrikeBlockedSeconds = 60f;
        private const double GiveUpSeconds = 60.0;
        /// <summary>A longer break between two <see cref="Follow"/> calls (vanilla asks every second) is a new approach.</summary>
        private const double FollowGapSeconds = 5.0;

        private const float AttackReachRadius = 1500f;
        private const double AttackRefreshSeconds = 10.0;

        /// <summary>
        /// The launch point to fly to before attacking <paramref name="target"/>, when the straight-in launch point (ring fraction x
        /// <paramref name="range"/> on the line from the bot) is above the bot's ALR and the ring has a lower-risk point. False =
        /// attack straight in (the caller's route): the leg is not hot, the bot is already inside <paramref name="commit"/>, or it has reached the
        /// point (latched per target until the target changes). Refreshed every 10 s.
        /// </summary>
        private static bool AttackPointOf(BotState bot, Aircraft aircraft, Unit target, GlobalPosition targetPos, float range, float commit, out GlobalPosition point)
        {
            point = targetPos;
            if (!RiskConfig.RoutingOn || !RiskConfig.AttackPoint.Value || range <= 0f)
            {
                return false;
            }
            RiskGrid grid = RiskMap.GridOf(aircraft.NetworkHQ);
            if (grid == null)
            {
                return false;
            }
            RouteState r = bot.Route;
            uint id = target.persistentID.Id;
            GlobalPosition sp = aircraft.GlobalPosition();
            var self = new XZ(sp.x, sp.z);
            var t = new XZ(targetPos.x, targetPos.z);
            double now = Time.timeSinceLevelLoad;
            if (r.AttackFor != id || Math.Abs(r.AttackRange - range) > 1f)
            {
                r.AttackFor = id;
                r.AttackRange = range;
                r.AttackReached = false;
                r.AttackAt = double.NegativeInfinity;
            }
            if (r.AttackReached)
            {
                return false;
            }
            double dist = XZ.Distance(self, t);
            if (dist <= commit)
            {
                r.AttackReached = true; // committed
                return false;
            }
            if (now >= r.AttackAt + AttackRefreshSeconds)
            {
                r.AttackAt = now;
                int band = BandOf(bot, aircraft);
                float alr = AlrOf(bot);
                RiskMask mask = MaskOf(bot, ignoreAir: true);
                if (r.ForceVeryHighAlt
                    || (CanFlyVeryHigh(bot, aircraft, mask, dist)
                        && !AttackRisk.TooHot(grid, t, self, range, RiskConfig.RingFraction.Value, RiskBands.VeryHigh, alr, RiskConfig.RingSamples.Value, out _, mask, commit)))
                {
                    r.AttackHot = false;
                    return false;
                }
                float ringR = AttackCommit.RingRadius(range, RiskConfig.RingFraction.Value, dist);
                var straight = new XZ(t.X + (self.X - t.X) / dist * ringR, t.Z + (self.Z - t.Z) / dist * ringR);
                float straightRisk = grid.RiskAt(straight.X, straight.Z, band, mask);
                bool wasHot = r.AttackHot;
                r.AttackHot = false;
                if (straightRisk > alr)
                {
                    float best = AttackRisk.BestOnRing(grid, t, self, ringR, band, RiskConfig.RingSamples.Value * 2, out XZ p, mask);
                    if (best <= alr || best < straightRisk * 0.5f)
                    {
                        r.AttackHot = true;
                        r.AttackPt = p;
                        if (!wasHot)
                        {
                            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RiskRoute);
                            e.A = "attack_point";
                            e.B = target.definition != null ? target.definition.unitName : "?";
                            e.I1 = id;
                            e.F0 = straightRisk;
                            e.F1 = best;
                            e.F5 = alr;
                            e.F6 = band;
                            e.F8 = ringR;
                            TraceLog.Emit(ref e, bot);
                        }
                    }
                }
            }
            if (!r.AttackHot)
            {
                return false;
            }
            if (XZ.Distance(self, r.AttackPt) <= AttackReachRadius)
            {
                r.AttackReached = true;
                return false;
            }
            point = new GlobalPosition((float)r.AttackPt.X, targetPos.y, (float)r.AttackPt.Z);
            return true;
        }

        /// <summary>
        /// The point to fly to now on the way to <paramref name="goal"/>: the next route waypoint (true), or false = fly to the
        /// goal as the caller would. Plans and replans as needed.
        /// </summary>
        public static bool Steer(BotState bot, Aircraft aircraft, GlobalPosition goal, float terminalRadius, string user, out GlobalPosition waypoint)
        {
            waypoint = goal;
            RouteState r = bot.Route;
            if (!RiskConfig.RoutingOn)
            {
                if (r.Planned)
                {
                    Release(bot, "off");
                    r.Clear();
                }
                return false;
            }
            RiskGrid grid = RiskMap.GridOf(aircraft.NetworkHQ);
            if (grid == null)
            {
                return false;
            }
            GlobalPosition selfPos = aircraft.GlobalPosition();
            var self = new XZ(selfPos.x, selfPos.z);
            var g = new XZ(goal.x, goal.z);
            if (XZ.Distance(self, g) <= terminalRadius)
            {
                if (r.Active)
                {
                    Release(bot, "terminal");
                }
                return false;
            }
            r.SteeredAt = Time.timeSinceLevelLoad;
            int band = BandOf(bot, aircraft);
            bool planned = EnsurePlan(bot, aircraft, grid, self, g, band, terminalRadius, user);
            if (!r.Active || (!planned && !OldRouteServes(r, g, user)))
            {
                return false;
            }
            float radius = RiskConfig.WaypointRadius.Value;
            while (r.Next < r.Points.Count - 1)
            {
                XZ cur = r.Points[r.Next];
                // Abeam/overshoot check: after a brief defensive evade or opportunistic shot, advance forward instead of turning back.
                if (XZ.Distance(self, cur) < radius || RoutePlan.PastAbeam(self, cur, r.Points[r.Next + 1]))
                {
                    if (bot.IsTransportHelo)
                    {
                        TraceWaypoint(bot, user, (float)XZ.Distance(self, cur));
                    }
                    r.Next++;
                    continue;
                }
                break;
            }
            if (r.Next >= r.Points.Count - 1)
            {
                Release(bot, "arrived");
                return false; // the last leg is straight to the goal: the caller's own point
            }
            XZ w = r.Points[r.Next];
            waypoint = new GlobalPosition((float)w.X, WaypointY(bot, aircraft, w, goal.y, band), (float)w.Z);
            return true;
        }

        /// <summary>How far from a waypoint the helicopter passed it: far = it does not fly the route.</summary>
        private static void TraceWaypoint(BotState bot, string user, float distance)
        {
            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RiskRoute);
            e.A = "waypoint";
            e.B = user;
            e.F8 = distance;
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>
        /// Asks for a plan or replan of the way to <paramref name="g"/> when it is due; <see cref="TickPlans"/> computes it over the next
        /// frames. True when the current plan is for this goal; false = its first plan is not ready, the previous one stays.
        /// </summary>
        private static bool EnsurePlan(BotState bot, Aircraft aircraft, RiskGrid grid, XZ self, XZ g, int band, float terminalRadius, string user)
        {
            RouteState r = bot.Route;
            double now = Time.timeSinceLevelLoad;
            bool newGoal = !r.Planned || r.User != user || XZ.Distance(r.Goal, g) > Math.Max(2000.0, terminalRadius * 0.25);
            bool due = r.ReplanNow || now >= r.PlannedAt + RiskConfig.ReplanSeconds.Value
                || (((r.FlyBand < 0 && band != r.Band) || grid.Version != r.GridVersion) && now >= r.PlannedAt + RiskConfig.MinReplanSeconds.Value);
            if (newGoal || due)
            {
                Ask(bot, aircraft, g, terminalRadius, user, newGoal);
            }
            return !newGoal;
        }

        /// <summary>Whether the route of an earlier plan is worth flying until the one to <paramref name="g"/> is ready.</summary>
        private static bool OldRouteServes(RouteState r, XZ g, string user)
        {
            return r.User == user && XZ.Distance(r.Goal, g) < OldRouteMeters;
        }

        // ---------------------------------------------------------------- planning queue

        private static void Ask(BotState bot, Aircraft aircraft, XZ goal, float terminal, string user, bool newGoal)
        {
            double tolerance = Math.Max(2000.0, terminal * 0.25);
            if (Job.Request != null && ReferenceEquals(Job.Request.Bot, bot))
            {
                if (Job.Request.User == user && XZ.Distance(Job.Request.Goal, goal) <= tolerance)
                {
                    return; // being computed
                }
                DropJob();
            }
            PlanRequest q = null;
            for (int i = 0; i < Requests.Count; i++)
            {
                if (ReferenceEquals(Requests[i].Bot, bot))
                {
                    q = Requests[i];
                    break;
                }
            }
            if (q == null)
            {
                q = new PlanRequest { Bot = bot };
                Requests.Add(q);
            }
            q.Aircraft = aircraft;
            q.Goal = goal;
            q.Terminal = terminal;
            q.User = user;
            q.NewGoal = newGoal;
        }

        private static void CancelPlan(BotState bot)
        {
            if (Job.Request != null && ReferenceEquals(Job.Request.Bot, bot))
            {
                DropJob();
            }
            for (int i = 0; i < Requests.Count; i++)
            {
                if (ReferenceEquals(Requests[i].Bot, bot))
                {
                    Requests.RemoveAt(i);
                    return;
                }
            }
        }

        private static void DropJob()
        {
            Router.Cancel();
            Job.Request = null;
            Job.Grid = null;
            Job.P = default;
        }

        public static void ResetPlans()
        {
            DropJob();
            Requests.Clear();
        }

        /// <summary>Computes waiting plans within the frame's time budget: goals without a plan first, then in order. Once per rendered frame.</summary>
        public static void TickPlans()
        {
            if (!RiskConfig.RoutingOn)
            {
                ResetPlans();
                return;
            }
            if (Job.Request == null && Requests.Count == 0)
            {
                return;
            }
            long perf = Perf.Begin(Subsystem.RiskMap);
            try
            {
                long deadline = Stopwatch.GetTimestamp() + RiskMap.FrameBudgetTicks(RiskConfig.MaxPlanMsPerFrame.Value);
                do
                {
                    if (Job.Request != null && Job.Grid.Generation != Job.Generation)
                    {
                        PlanRequest again = Job.Request; // the grid was dropped under the search
                        DropJob();
                        Requests.Insert(0, again);
                    }
                    if (Job.Request != null && Gone(Job.Request))
                    {
                        DropJob();
                    }
                    if (Job.Request == null && !StartNext())
                    {
                        return;
                    }
                    StepJob(deadline);
                }
                while (Stopwatch.GetTimestamp() < deadline);
            }
            catch
            {
                DropJob(); // a broken plan must not come back every frame
                throw;
            }
            finally
            {
                Perf.End(Subsystem.RiskMap, perf);
            }
        }

        private static bool Gone(PlanRequest q) => q.Aircraft == null || q.Aircraft.disabled || !ReferenceEquals(q.Bot.Aircraft, q.Aircraft);

        private static bool StartNext()
        {
            while (Requests.Count > 0)
            {
                int pick = 0;
                for (int i = 0; i < Requests.Count; i++)
                {
                    if (Requests[i].NewGoal)
                    {
                        pick = i;
                        break;
                    }
                }
                PlanRequest q = Requests[pick];
                Requests.RemoveAt(pick);
                if (!Gone(q) && StartJob(q))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The altitude (MSL) to fly the way to <paramref name="w"/> at: the route's band, never below <paramref name="goalY"/> unless terrain masked.</summary>
        private static float WaypointY(BotState bot, Aircraft aircraft, XZ w, float goalY, int band)
        {
            bool ordered = AltitudeOrdered(bot);
            float wpY = goalY;
            float ground = Terrain.TerrainMap.IsReady ? Terrain.TerrainMap.GroundAt(w.X, w.Z) : 0f;
            if (band == RiskBands.VeryHigh || (ordered && band == RiskBands.General))
            {
                float msl = HighBandMsl(aircraft, band, ground);
                wpY = ordered ? msl : Math.Max(goalY, msl);
            }
            else if (Terrain.TerrainMap.IsReady)
            {
                float cruise = band == RiskBands.General ? (aircraft.radarAlt < 5000f ? 1800f : 5000f)
                    : band == RiskBands.Mask ? RiskConfig.MaskRef.Value
                    : LowCruise(bot, aircraft, band);
                wpY = ordered ? ground + cruise : Math.Max(goalY, ground + cruise);
            }
            return wpY;
        }

        /// <summary>
        /// Radar altitude for a mode that wants to get away low: that of the route's band, the low cruise without one; 0 = the aircraft
        /// flies a high band or an altitude of its own.
        /// </summary>
        public static float LowHold(BotState bot, Aircraft aircraft)
        {
            int band = BandOf(bot, aircraft);
            return band == RiskBands.Mask ? RiskConfig.MaskRef.Value : band > RiskBands.Mask ? 0f : LowCruise(bot, aircraft, band);
        }

        private static float LowCruise(BotState bot, Aircraft aircraft, int band)
        {
            float gLim = GLimitOf(bot);
            if (band == RiskBands.Nap && bot.IsPlane && CanNap(bot, aircraft))
            {
                return Pure.Brain.LowAltPolicy.NapRadarAlt(aircraft.speed, gLim);
            }
            if (BrainConfig.LowAltEnabled != null && !BrainConfig.LowAltEnabled.Value)
            {
                return 180f;
            }
            if (bot.IsPlane)
            {
                return LowRadarAlt(bot, aircraft);
            }
            float baseM = BrainConfig.LowAltBaseMeters != null ? BrainConfig.LowAltBaseMeters.Value : Pure.Brain.LowAltPolicy.DefaultBaseMeters;
            float maxM = BrainConfig.LowAltMaxMeters != null ? BrainConfig.LowAltMaxMeters.Value : Pure.Brain.LowAltPolicy.DefaultMaxMeters;
            float agl = Pure.Brain.LowAltPolicy.TargetRadarAlt(
                aircraft.speed, gLim, aircraft.GetAircraftParameters().minimumRadarAlt, aircraft.maxRadius,
                true, false, false, false, true, baseM, maxM);
            return agl > 0f ? agl : 180f;
        }

        // ---------------------------------------------------------------- checkpoints

        /// <summary>
        /// Flies the way to <paramref name="goal"/> as a checkpoint plan. Unlike <see cref="Steer"/> there is always a plan: a straight line
        /// is one too, with its risk checked, and a goal the way to which is above the bot's ALR with no detour is held short of (the safest
        /// point near it) instead of flown through. <see cref="CheckpointKind.Home"/> is never held short of. The checkpoints after the goal
        /// come from <see cref="SetTail"/>. False = no risk map, routing off or inside <paramref name="terminalRadius"/>:
        /// <paramref name="waypoint"/> is the goal.
        /// </summary>
        public static bool Follow(BotState bot, Aircraft aircraft, GlobalPosition goal, CheckpointKind kind, float terminalRadius, string user, out GlobalPosition waypoint)
        {
            if (!RiskConfig.CheckpointsOn)
            {
                return Steer(bot, aircraft, goal, terminalRadius, user, out waypoint);
            }
            waypoint = goal;
            RouteState r = bot.Route;
            RiskGrid grid = RiskMap.GridOf(aircraft.NetworkHQ);
            if (grid == null)
            {
                return false;
            }
            GlobalPosition selfPos = aircraft.GlobalPosition();
            var self = new XZ(selfPos.x, selfPos.z);
            var g = new XZ(goal.x, goal.z);
            double now = Time.timeSinceLevelLoad;
            if (r.User != user || now - r.FollowedAt > FollowGapSeconds)
            {
                // The wait of another task or an earlier approach does not count.
                r.BlockedSince = r.User == user && r.Plan.Blocked ? now : double.NaN;
            }
            r.FollowedAt = now;
            if (XZ.Distance(self, g) <= terminalRadius)
            {
                // Committed: straight in. A bot that leaves the radius again gets a new plan.
                Release(bot, "terminal");
                r.Plan.Clear();
                r.PlanStamp = double.NegativeInfinity;
                r.ReplanNow = true;
                return false;
            }
            r.SteeredAt = now;
            int band = BandOf(bot, aircraft);
            if (!EnsurePlan(bot, aircraft, grid, self, g, band, terminalRadius, user))
            {
                if (r.Plan.HasCurrent && !r.Plan.Blocked && OldRouteServes(r, g, user))
                {
                    XZ old = r.Plan.Current.Pos;
                    waypoint = new GlobalPosition((float)old.X, WaypointY(bot, aircraft, old, goal.y, band), (float)old.Z);
                }
                return true;
            }
            if (r.PlanStamp != r.PlannedAt || r.PlanKind != kind || r.TailChanged)
            {
                BuildPlan(bot, aircraft, grid, self, g, band, kind, terminalRadius);
            }
            RoutePlan plan = r.Plan;
            plan.Move(kind, g);
            if (plan.Blocked)
            {
                waypoint = HoldShort(bot, aircraft, grid, self, goal, band, user);
                return true;
            }
            if (plan.Advance(self, Math.Min(RiskConfig.WaypointRadius.Value, Math.Max(1000f, terminalRadius))) > 0)
            {
                TraceCheckpoint(bot, "advance");
            }
            r.Next = Math.Min(plan.Next + 1, Math.Max(1, r.Points.Count - 1));
            Checkpoint cp = plan.Current;
            if (cp.Kind >= kind)
            {
                return true; // the last leg: the caller's own point
            }
            waypoint = new GlobalPosition((float)cp.Pos.X, WaypointY(bot, aircraft, cp.Pos, goal.y, band), (float)cp.Pos.Z);
            return true;
        }

        /// <summary>The checkpoints after the current goal, in order (an attack: launch, egress, home). They show in the plan at once.</summary>
        public static void SetTail(BotState bot, IReadOnlyList<Checkpoint> tail)
        {
            RouteState r = bot.Route;
            r.Tail.Clear();
            for (int i = 0; tail != null && i < tail.Count; i++)
            {
                r.Tail.Add(tail[i]);
            }
            r.TailChanged = true;
        }

        /// <summary>
        /// Back to the route after a defence or a fight: continue from the nearest checkpoint ahead. Far off the route the next
        /// <see cref="Follow"/> plans again from here.
        /// </summary>
        public static void Rejoin(BotState bot, Aircraft aircraft)
        {
            RouteState r = bot.Route;
            if (!RiskConfig.CheckpointsOn || !r.Planned || !r.Plan.HasCurrent)
            {
                return;
            }
            GlobalPosition p = aircraft.GlobalPosition();
            var self = new XZ(p.x, p.z);
            Vector3 v = aircraft.rb != null ? aircraft.rb.linearVelocity : aircraft.transform.forward;
            r.Plan.Rejoin(self, v.x, v.z);
            if (r.Points.Count > 0 && XZ.Distance(self, r.Points[0]) > RejoinReplanMeters)
            {
                r.ReplanNow = true;
            }
            TraceCheckpoint(bot, "rejoin");
        }

        /// <summary>Seconds the way to the goal has been closed by air defence (0 = open).</summary>
        public static float BlockedSeconds(BotState bot)
        {
            double since = bot.Route.BlockedSince;
            return double.IsNaN(since) ? 0f : (float)(Time.timeSinceLevelLoad - since);
        }

        /// <summary>Marks the first remaining checkpoint of <paramref name="kind"/> as passed (e.g. <see cref="CheckpointKind.Launch"/> on surface launch).</summary>
        public static void CompleteCheckpoint(BotState bot, CheckpointKind kind)
        {
            if (bot == null || !RiskConfig.CheckpointsOn)
            {
                return;
            }
            RouteState r = bot.Route;
            if (r.Plan.Complete(kind) && r.Plan.Count > 0)
            {
                TraceCheckpoint(bot, "complete");
            }
        }

        /// <summary>
        /// The way from <paramref name="from"/> to <paramref name="to"/> with the least risk, without touching the bot's own route (the
        /// egress is planned before the launch). Appends the bends and the goal. False = the frame's planning budget is used up.
        /// </summary>
        public static bool TryPlanLeg(BotState bot, Aircraft aircraft, XZ from, XZ to, CheckpointKind bends, CheckpointKind end, List<Checkpoint> into)
        {
            RiskGrid grid = RiskConfig.RoutingOn ? RiskMap.GridOf(aircraft.NetworkHQ) : null;
            if (grid == null)
            {
                into.Add(new Checkpoint(to, end));
                return true;
            }
            int frame = Time.frameCount;
            if (frame == _lastLegFrame)
            {
                return false;
            }
            _lastLegFrame = frame;
            RouteParams p = RouteParams.Default;
            p.Band = BandOf(bot, aircraft);
            p.Alr = AlrOf(bot);
            p.NodeSize = RiskConfig.NodeSize.Value;
            p.Weight = RiskConfig.Weight.Value;
            p.AlrPenalty = RiskConfig.AlrPenalty.Value;
            p.SampleStep = grid.CellSize * 0.5f;
            p.Mask = MaskOf(bot, ignoreAir: true);
            p.Terrain = Terrain.TerrainMap.Grid;
            p.TerrainWeight = TerrainConfig.On ? TerrainConfig.RouteTerrainWeight.Value : 0f;
            LegRouter.Plan(grid, in p, from, to, LegResult);
            if (LegResult.LengthRatio <= RiskConfig.MaxDetour.Value)
            {
                for (int i = 1; i < LegResult.Points.Count - 1; i++)
                {
                    into.Add(new Checkpoint(LegResult.Points[i], bends));
                }
            }
            into.Add(new Checkpoint(to, end));
            return true;
        }

        private static void BuildPlan(BotState bot, Aircraft aircraft, RiskGrid grid, XZ self, XZ g, int band, CheckpointKind kind, float terminal)
        {
            RouteState r = bot.Route;
            RoutePlan plan = r.Plan;
            bool sameGoal = r.PlanKind == kind && plan.HasCurrent;
            bool wasBlocked = plan.Blocked && sameGoal;
            int oldCount = plan.Count;
            int passed = r.PlanStamp == r.PlannedAt ? plan.Next : 0; // the same route with another end: the passed points stay passed
            plan.Clear();
            r.PlanStamp = r.PlannedAt;
            r.TailChanged = false;
            r.PlanKind = kind;
            CheckpointAlt alt = r.FlyBand >= 0 ? (CheckpointAlt)(r.FlyBand + 1) : CheckpointAlt.Auto;
            plan.Direct = !r.Active;
            plan.Alr = r.Alr;
            plan.Risk = r.Active ? r.Route : r.Direct;
            if (r.Active)
            {
                for (int i = 1; i < r.Points.Count - 1; i++)
                {
                    plan.Add(r.Points[i], CheckpointKind.Transit, alt);
                }
            }
            plan.Add(g, kind, alt);
            for (int i = 0; i < r.Tail.Count; i++)
            {
                if (r.Tail[i].Kind > kind)
                {
                    plan.Add(r.Tail[i].Pos, r.Tail[i].Kind, r.Tail[i].AltMode);
                }
            }

            plan.SkipTo(Math.Min(passed, r.Active ? r.Points.Count - 2 : 0));

            // Closed: air defence above the limit on the way, worse than where the bot already is. Home is always flown to.
            // r.Alr is the ALR, for an interceptor at most InterceptCoverLimit (IC1).
            float ahead = 0f;
            // A raid goes on whatever the way costs; the director weighs it again (BZ2).
            if (kind != CheckpointKind.Home && kind != CheckpointKind.Egress && plan.Risk.Max > r.Alr && !Brain.RaidControl.Active(bot))
            {
                int flown = r.FlyBand >= 0 ? r.FlyBand : band;
                RiskMask mask = MaskOf(bot, ignoreAir: true);
                XZ from = self;
                for (int i = plan.Next; i < plan.Count; i++)
                {
                    XZ to = plan[i].Pos;
                    bool end = plan[i].Kind == kind;
                    if (end)
                    {
                        to = AltBandPolicy.ApproachPoint(from, g, terminal);
                    }
                    ahead = Math.Max(ahead, PathRisk.Along(grid, from, to, flown, grid.CellSize * 0.5f, mask).Max);
                    from = to;
                    if (end)
                    {
                        break;
                    }
                }
                float here = grid.RiskAt(self.X, self.Z, band, mask);
                plan.Blocked = ahead > Math.Max(r.Alr * (wasBlocked ? 0.95f : 1.05f), here + 0.02f);
            }
            if (!plan.Blocked)
            {
                r.BlockedSince = double.NaN;
            }
            else if (double.IsNaN(r.BlockedSince))
            {
                r.BlockedSince = Time.timeSinceLevelLoad;
            }
            if (sameGoal && plan.Count == oldCount && plan.Blocked == wasBlocked)
            {
                return; // a periodic replan that changed nothing
            }
            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RoutePlan);
            e.A = plan.Blocked ? "blocked" : plan.Direct ? "direct" : r.FlyBand >= 0 ? RiskBands.Name(r.FlyBand) : "route";
            e.B = r.User;
            e.C = KindName(kind);
            e.I0 = plan.Count;
            e.I1 = r.TargetId;
            e.F0 = plan.Risk.Max;
            e.F1 = plan.Alr;
            e.F2 = plan.Risk.Exposure;
            e.F3 = (float)XZ.Distance(self, g);
            e.F4 = (float)g.X;
            e.F5 = (float)g.Z;
            e.F6 = ahead;
            TraceLog.Emit(ref e, bot);
        }

        private static bool PursuesAir(BotState bot)
        {
            return bot.Assignment != null && bot.Assignment.Role == Pure.Director.MissionType.Intercept && !bot.Assignment.LaserBmd;
        }

        /// <summary><paramref name="limit"/>, for an interceptor at most <c>InterceptCoverLimit</c> (IC1).</summary>
        public static float InterceptLimit(BotState bot, float limit) =>
            CoverEscape.Limit(limit, bot != null && PursuesAir(bot), RiskConfig.InterceptCoverLimit.Value);

        /// <summary>Seconds an interceptor has waited now for a way to its target that air defence closed (0 = not waiting, or busy with a fight).</summary>
        public static float InterceptWaitSeconds(BotState bot)
        {
            RouteState r = bot.Route;
            return PursuesAir(bot) && r.Plan.Blocked && r.User == UserTransit && Time.timeSinceLevelLoad - r.FollowedAt <= FollowGapSeconds
                ? BlockedSeconds(bot) : 0f;
        }

        /// <summary>A place under the ALR to wait at while the way to the goal is closed: near the goal when the way there is open, else near the bot.</summary>
        private static GlobalPosition HoldShort(BotState bot, Aircraft aircraft, RiskGrid grid, XZ self, GlobalPosition goal, int band, string user)
        {
            RouteState r = bot.Route;
            double now = Time.timeSinceLevelLoad;
            if (now >= r.HoldAt + SafeRefreshSeconds)
            {
                r.HoldAt = now;
                float alr = InterceptLimit(bot, AlrOf(bot));
                RiskMask mask = MaskOf(bot, ignoreAir: true);
                XZ hold = self;
                bool found = false;
                if (SafeAnchor(bot, aircraft, goal, user, out GlobalPosition safe, holding: true))
                {
                    hold = new XZ(safe.x, safe.z);
                    found = PathRisk.Along(grid, self, hold, band, grid.CellSize * 0.5f, mask).Max <= alr;
                }
                if (!found)
                {
                    hold = self;
                    float best = grid.RiskAt(self.X, self.Z, band, mask);
                    for (int i = 0; i < HoldRadii.Length && best > alr * 0.5f; i++)
                    {
                        float risk = AttackRisk.BestOnRing(grid, self, new XZ(2 * self.X - goal.x, 2 * self.Z - goal.z), HoldRadii[i], band,
                            RiskConfig.RingSamples.Value, out XZ p, mask);
                        if (risk < best)
                        {
                            best = risk;
                            hold = p;
                        }
                    }
                }
                r.Hold = MapBounds.Clamp(hold, MapInfo.SizeX, MapInfo.SizeZ, MapBounds.DefaultMarginMeters);
            }
            return new GlobalPosition((float)r.Hold.X, WaypointY(bot, aircraft, r.Hold, goal.y, band), (float)r.Hold.Z);
        }

        private static readonly string[] KindNames = { "transit", "rendezvous", "ip", "launch", "egress", "home" };

        public static string KindName(CheckpointKind k) => KindNames[(int)k];

        private static void TraceCheckpoint(BotState bot, string action)
        {
            RouteState r = bot.Route;
            Checkpoint cp = r.Plan.Current;
            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.Checkpoint);
            e.A = action;
            e.B = r.User;
            e.C = KindName(cp.Kind);
            e.I0 = r.Plan.Next;
            e.I1 = r.Plan.Count;
            e.F0 = (float)cp.Pos.X;
            e.F1 = (float)cp.Pos.Z;
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>The bot's acceptable level of risk: role ALR when assigned by the director, else striker / fighter (scaled for 0.35 mechanical UCAVs and live remaining missile count).</summary>
        public static float AlrOf(BotState bot)
        {
            if (bot == null)
            {
                return RiskConfig.AlrFighter.Value;
            }
            if (bot.IsTransportHelo && bot.Assignment == null)
            {
                return Logistics.LogisticsDirector.TransportAlr(plane: false);
            }
            float alr = DirectorConfig.On && bot.Assignment != null
                ? bot.Assignment.Alr
                : (PilotProfile.Loadout(bot).IsStriker ? RiskConfig.AlrStrike.Value : RiskConfig.AlrFighter.Value);
            if (bot.IsMechanical && RiskConfig.MechanicalAlrMultiplier != null)
            {
                alr = Mathf.Min(0.92f, alr * RiskConfig.MechanicalAlrMultiplier.Value);
            }
            if ((RiskConfig.AmmoRiskScaling == null || RiskConfig.AmmoRiskScaling.Value) && bot.Aircraft != null)
            {
                bool isSupport = bot.Scorecard.IsSupportAirframe
                    || PilotProfile.Loadout(bot).IsAwacs
                    || (bot.Assignment != null
                        && (bot.Assignment.Role == Pure.Director.MissionType.Awacs
                            || bot.Assignment.Role == Pure.Director.MissionType.Soj));
                bool isAaRole;
                if (DirectorConfig.On && bot.Assignment != null)
                {
                    Pure.Director.MissionType role = bot.Assignment.Role;
                    isAaRole = role == Pure.Director.MissionType.Cap
                        || role == Pure.Director.MissionType.Escort
                        || role == Pure.Director.MissionType.Intercept;
                }
                else
                {
                    isAaRole = !PilotProfile.Loadout(bot).IsStriker;
                }
                CountLiveMissiles(bot.Aircraft, isAaRole, out int aaMissiles, out int agMissiles, out int cruiseMissiles, out bool hasRoleMissileStation);
                float minMult = RiskConfig.AmmoRiskMinMultiplier != null
                    ? RiskConfig.AmmoRiskMinMultiplier.Value
                    : AmmoRiskPolicy.DefaultMinAlrMultiplier;
                float cruiseBonus = RiskConfig.CruiseSalvoAlrBonus != null
                    ? RiskConfig.CruiseSalvoAlrBonus.Value
                    : AmmoRiskPolicy.DefaultCruiseSalvoAlrBonus;
                float mult = AmmoRiskPolicy.AlrMultiplier(
                    isAaRole, aaMissiles, agMissiles, cruiseMissiles, hasRoleMissileStation, isSupport, minMult, cruiseBonus);
                alr = AmmoRiskPolicy.EffectiveAlr(alr, mult, isSupport);
            }
            bool economyRisk = EconomyConfig.Enabled && EconomyConfig.EconomyRiskScaling;
            bool hullRisk = DirectorConfig.HullValueRisk == null || DirectorConfig.HullValueRisk.Value;
            if ((economyRisk || hullRisk) && bot.Aircraft != null && bot.Aircraft.NetworkHQ != null)
            {
                Pure.Director.MissionType role = bot.Assignment != null ? bot.Assignment.Role : bot.SpawnRole;
                bool isSupport = bot.Scorecard.IsSupportAirframe
                    || PilotProfile.Loadout(bot).IsAwacs
                    || bot.IsTransportPlane || bot.IsTransportHelo
                    || role == Pure.Director.MissionType.Awacs
                    || role == Pure.Director.MissionType.Soj
                    || (bot.Assignment != null && bot.Assignment.LaserBmd);
                float econMult = 1f;
                if (economyRisk)
                {
                    Pure.Director.EconomyContext eco = Director.DirectorEconomy.GetCachedContext(bot.Aircraft.NetworkHQ);
                    econMult = Pure.Director.EconomyRiskPolicy.SortieAlrMultiplier(
                        bot.SortieHullSource, bot.SortieHullPaid, bot.SortieWeaponsPaid, in eco, role, isSupport);
                }
                if (hullRisk && !isSupport)
                {
                    econMult = Mathf.Max(Pure.Director.EconomyRiskPolicy.MinAlrMultiplier, econMult
                        * Pure.Director.AirRoleWorth.HullAlrMultiplier(role, Director.AirframeCatalog.RelativeCostOf(bot.Aircraft.definition)));
                }
                if (Math.Abs(econMult - 1f) > 0.001f)
                {
                    alr = Mathf.Clamp(alr * econMult, AmmoRiskPolicy.MinEffectiveAlr, AmmoRiskPolicy.MaxEffectiveAlr);
                }
            }
            return alr;
        }

        private static void CountLiveMissiles(Aircraft aircraft, bool isAaRole, out int aaMissiles, out int agMissiles, out int cruiseMissiles, out bool hasRoleMissileStation)
        {
            aaMissiles = 0;
            agMissiles = 0;
            cruiseMissiles = 0;
            hasRoleMissileStation = false;
            List<WeaponStation> stations = aircraft.weaponStations;
            if (stations == null)
            {
                return;
            }
            for (int i = 0; i < stations.Count; i++)
            {
                WeaponStation st = stations[i];
                WeaponInfo wi = st != null ? st.WeaponInfo : null;
                if (wi == null || st.Cargo || wi.cargo || wi.troops || wi.sling || wi.gun || wi.energy || wi.jammer || !wi.missile)
                {
                    continue;
                }
                RoleIdentity eff = wi.effectiveness;
                bool isAa = eff.antiAir > 0f && eff.antiAir >= eff.antiSurface;
                bool isAg = eff.antiSurface > 0f || eff.antiRadar > 0f || wi.overHorizon;
                int ammo = st.Ammo > 0 ? st.Ammo : 0;
                if (isAa)
                {
                    aaMissiles += ammo;
                    if (isAaRole)
                    {
                        hasRoleMissileStation = true;
                    }
                }
                if (isAg && !isAa)
                {
                    agMissiles += ammo;
                    if (wi.overHorizon && !wi.nuclear)
                    {
                        cruiseMissiles += ammo;
                    }
                    if (!isAaRole)
                    {
                        hasRoleMissileStation = true;
                    }
                }
            }
        }

        /// <summary>
        /// 0.22.9: O(1) zero-allocation SAM corridor check along <paramref name="from"/> → <paramref name="to"/>
        /// (midpoint and 75 % leg) against the bot's ALR and air-defence mask, so CAP aircraft do not charge through
        /// a lethal SAM umbrella to reach a distant bandit inside their blue patrol ring.
        /// </summary>
        public static bool CorridorHot(BotState bot, RiskGrid grid, XZ from, XZ to, float radarAlt)
        {
            if (bot == null || grid == null || !RiskConfig.On)
            {
                return false;
            }
            float alr = AlrOf(bot);
            int band = RiskConfig.Bands.Of(radarAlt);
            RiskMask mask = MaskOf(bot, ignoreAir: true);
            double mx = from.X + (to.X - from.X) * 0.50;
            double mz = from.Z + (to.Z - from.Z) * 0.50;
            if (grid.Risk(grid.CellX(mx), grid.CellZ(mz), band, mask) > alr)
            {
                return true;
            }
            double qx = from.X + (to.X - from.X) * 0.75;
            double qz = from.Z + (to.Z - from.Z) * 0.75;
            return grid.Risk(grid.CellX(qx), grid.CellZ(qz), band, mask) > alr;
        }

        /// <summary>
        /// Threats excluded or scaled for this bot's risk queries:
        /// 0.20.7 live stealth <c>Unit.RCS^0.25</c> radar scaling + 0.20.8 live IR signature &amp; flare count IR-SAM scaling
        /// + any package suppression mask. Zero allocations per query.
        /// </summary>

        public static RiskMask MaskOf(BotState bot, bool ignoreAir = false)
        {
            if (bot == null)
            {
                return null;
            }
            double now = Time.timeSinceLevelLoad;
            MaskCache.Slot slot = bot.Route.Masks.Of(ignoreAir);
            Pure.Director.Assignment task = bot.Assignment;
            RiskMask package = task != null ? task.Mask : null;
            if (!slot.Valid(now, task, package))
            {
                slot.Store(now, task, package, BuildMask(bot, ignoreAir));
            }
            return slot.Value;
        }

        private static readonly Dictionary<UnitDefinition, bool> Rotorcraft = new Dictionary<UnitDefinition, bool>();

        /// <summary>CE4: mean aspect factor on the RCS (1 with the vanilla profile).</summary>
        private static float RcsFactorOf(Aircraft a)
        {
            UnitDefinition def = a.definition;
            if (!CnoEvilCompat.Active || def == null)
            {
                return 1f;
            }
            if (!Rotorcraft.TryGetValue(def, out bool rotor))
            {
                rotor = a.GetComponentInChildren<SwashRotor>(true) != null;
                Rotorcraft[def] = rotor;
            }
            return Pure.Compat.BalanceProfile.Current.RcsFactor(def.radarSize, rotor, def.length, def.width);
        }

        private static RiskMask BuildMask(BotState bot, bool ignoreAir)
        {
            RiskMask pkgMask = DirectorConfig.On && bot.Assignment != null && bot.Assignment.Mask != null && bot.Assignment.Mask.Count > 0
                ? bot.Assignment.Mask : null;
            if (bot.Aircraft != null)
            {
                float rcsF = RiskConfig.StealthRcs != null && RiskConfig.StealthRcs.Value
                    ? ThreatModel.RcsRangeFactor(bot.Aircraft.RCS, RiskConfig.StealthRefRcs.Value, RiskConfig.StealthMinFactor.Value)
                    : 1f;
                byte flareSt = PilotProfile.Loadout(bot).FlareStation;
                int flares = flareSt != CountermeasureAccess.None
                    ? CountermeasureAccess.Ammo(bot.Aircraft.countermeasureManager, flareSt) : 0;
                float irInt = Brain.VisionTick.CombatIrIntensity(bot.Aircraft);
                float irScale = flares >= 0 ? ThreatModel.IrRiskScale(irInt, flares) : 1f;

                RiskMap.FactionMap fm = RiskMap.MapOf(bot.Aircraft.NetworkHQ);
                bool hasSurfaceRadars = fm != null && fm.SurfaceRadars.Count > 0;
                bool hasAirRadars = fm != null && fm.AirRadars.Count > 0;
                if (ignoreAir || rcsF < 0.95f || Math.Abs(irScale - 1f) > 0.02f || hasSurfaceRadars || hasAirRadars)
                {
                    RiskMask m = bot.Route.Masks.Of(ignoreAir).Own;
                    m.Clear();
                    m.IgnoreAir = ignoreAir;
                    m.RcsFactor = rcsF;
                    m.IrScale = irScale;
                    m.RadarSites = fm?.RadarStamps;
                    m.SurfaceRadars = hasSurfaceRadars ? fm.SurfaceRadars : null;
                    m.AirRadars = hasAirRadars ? fm.AirRadars : null;
                    m.Terrain = Terrain.TerrainMap.Grid;
                    m.BandRefAlt = fm?.BandRefAlt;
                    m.AircraftRcs = bot.Aircraft.RCS * RcsFactorOf(bot.Aircraft);
                    m.AircraftRadius = bot.Aircraft.maxRadius;
                    m.EarthCurvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
                    float stealthMax = DirectorConfig.LoadoutStealthRcsThreshold != null
                        ? DirectorConfig.LoadoutStealthRcsThreshold.Value
                        : Pure.Director.SortieChoice.StealthRcsMax;
                    if (rcsF < 0.75f && Pure.Director.SortieChoice.IsStealthRcs(bot.Aircraft.RCS, stealthMax))
                    {
                        float stealthFrac = Mathf.Clamp01((0.75f - rcsF) / 0.55f);
                        float maxDetRisk = RiskConfig.StealthDetectionRisk != null ? RiskConfig.StealthDetectionRisk.Value : 0.22f;
                        m.StealthDetectionRisk = Mathf.Lerp(RadarDetection.AmbientDetectionRisk, maxDetRisk, stealthFrac);
                    }
                    if (pkgMask != null)
                    {
                        for (int i = 0; i < pkgMask.Jobs.Count; i++)
                        {
                            m.Add(pkgMask.Jobs[i]);
                        }
                    }
                    return m;
                }
            }
            return pkgMask;
        }

        /// <summary>
        /// Target choice: true when <paramref name="target"/> (a surface unit) is too dangerous to attack with
        /// <paramref name="station"/> (see <see cref="AttackRisk.TooHot"/>). Writes <c>risk_target</c> when the bot's hot target changes.
        /// </summary>
        public static bool TooHot(BotState bot, RiskGrid grid, Aircraft aircraft, Unit target, GlobalPosition targetPos, WeaponStation station)
        {
            if (ForcedSead(bot, target.persistentID.Id) && IsArad(station.WeaponInfo))
            {
                return false; // SP2: fired at whatever the risk
            }
            if (Brain.RaidControl.IsRaidTarget(bot, target))
            {
                return false; // the risk was weighed before the raid was sent
            }
            if (target.persistentID.Id == bot.Route.GivenUpTarget && Time.timeSinceLevelLoad < bot.Route.GivenUpUntil)
            {
                return true; // its way stayed closed for MaxStrikeBlockedSeconds
            }
            float range = station.WeaponInfo.targetRequirements.maxRange;
            float commit = CommitRange(station.WeaponInfo);
            GlobalPosition selfPos = aircraft.GlobalPosition();
            int band = BandOf(bot, aircraft);
            float alr = AlrOf(bot);
            var t = new XZ(targetPos.x, targetPos.z);
            var self = new XZ(selfPos.x, selfPos.z);
            // 0.22.6: evaluate surface targets against air defence only (aligned with FactionDirector.AdOnly so CAP does not abort strikes).
            RiskMask mask = MaskOf(bot, ignoreAir: true);
            if (!AttackRisk.TooHot(grid, t, self, range, RiskConfig.RingFraction.Value, band, alr, RiskConfig.RingSamples.Value, out float ring, mask, commit))
            {
                return false;
            }
            // Another band of terrain masking may open a safe attack ring.
            bool highSead = HighSead(bot);
            if (highSead || !OwnBandOnly(bot))
            {
                for (int b = RiskBands.Low; b <= (highSead ? RiskBands.General : RiskBands.Mask); b++)
                {
                    if (b != band && (b == RiskBands.Low || Terrain.TerrainMap.IsReady)
                        && !AttackRisk.TooHot(grid, t, self, range, RiskConfig.RingFraction.Value, b, alr, RiskConfig.RingSamples.Value, out _, mask, commit))
                    {
                        return false;
                    }
                }
            }
            // If lower bands are blocked, check if a stealth high-ceiling jet can employ standoff/guided ordnance from VeryHigh (>= 48 kft).
            if (band < RiskBands.VeryHigh && !station.WeaponInfo.gun && range >= 4000f
                && CanFlyVeryHigh(bot, aircraft, mask, double.MaxValue)
                && !AttackRisk.TooHot(grid, t, self, range, RiskConfig.RingFraction.Value, RiskBands.VeryHigh, alr, RiskConfig.RingSamples.Value, out _, mask, commit))
            {
                return false;
            }
            RouteState r = bot.Route;
            uint id = target.persistentID.Id;
            double now = Time.timeSinceLevelLoad;
            if (now - r.LastHotAt >= 3.0 && (r.LastHotTarget != id || now - r.LastHotAt > 60.0))
            {
                r.LastHotTarget = id;
                r.LastHotAt = now;
                var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RiskTarget);
                e.A = target.definition != null ? target.definition.unitName : "?";
                e.B = station.WeaponInfo.name;
                e.I0 = id;
                e.I1 = band;
                e.F0 = ring;
                e.F1 = alr;
                e.F2 = range;
                e.F3 = (float)XZ.Distance(self, t);
                TraceLog.Emit(ref e, bot);
                float maxAgRange = MaxAgRange(bot.Aircraft);
                Anomalies.OnRiskTargetRejected(bot, station.WeaponInfo.name, range, bot.Scorecard.AgLast, maxAgRange, id);
            }
            return true;
        }

        private static float MaxAgRange(Aircraft aircraft)
        {
            float best = 0f;
            if (aircraft == null || aircraft.weaponStations == null)
            {
                return 0f;
            }
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null || ws.WeaponInfo == null || ws.Ammo <= 0 || ws.WeaponInfo.gun || ws.WeaponInfo.energy)
                {
                    continue;
                }
                if (ws.WeaponInfo.effectiveness.antiSurface > 0.1f || ws.WeaponInfo.effectiveness.antiRadar > 0.1f)
                {
                    float r = ws.WeaponInfo.targetRequirements.maxRange;
                    if (r > best)
                    {
                        best = r;
                    }
                }
            }
            return best;
        }

        private static readonly float[] HoldRadii = { 5000f, 10000f, 15000f, 20000f, 30000f, 45000f };
        private const double SafeRefreshSeconds = 10.0;

        /// <summary>
        /// Where a bot with nothing to attack should hold instead of <paramref name="anchor"/> (vanilla's closest objective, the idle
        /// patrol or brain anchor): the anchor itself when its risk is within the bot's ALR, else the lowest-risk point of the
        /// smallest ring around it (5-45 km) that is within the ALR (the largest ring's best point when none is). Cached per bot
        /// for 10 s or until the anchor moves 2 km. True = moved.
        /// </summary>
        /// <summary>
        /// 0.22.9+: the point a bot actually holds at for <paramref name="anchor"/>: the safe-hold point while
        /// <see cref="SafeAnchor"/> has moved it, otherwise the anchor itself.
        /// </summary>
        public static XZ EffectiveAnchor(BotState bot, XZ anchor)
        {
            RouteState r = bot != null ? bot.Route : null;
            if (r != null && r.SafeMoved && XZ.Distance(anchor, r.SafeFor) < 2000.0)
            {
                return r.Safe;
            }
            return anchor;
        }

        public static bool SafeAnchor(BotState bot, Aircraft aircraft, GlobalPosition anchor, string user, out GlobalPosition safe, bool holding = false)
        {
            safe = anchor;
            if (!RiskConfig.RoutingOn || !RiskConfig.SafeHold.Value)
            {
                return false;
            }
            // Active air-to-air interceptors must be allowed to pursue tracked enemies (including off-map targets)
            // without being held short or clamped inside the map border; LaserBmd Mercator hulls still stay safe/in-bounds.
            // Only a closed way (holding, IC1) makes them wait, at a point outside the air defence.
            if (PursuesAir(bot) && !holding)
            {
                return false;
            }
            RiskGrid grid = RiskMap.GridOf(aircraft.NetworkHQ);
            if (grid == null)
            {
                return false;
            }
            RouteState r = bot.Route;
            var a = new XZ(anchor.x, anchor.z);
            double now = Time.timeSinceLevelLoad;
            if (now < r.SafeAt + SafeRefreshSeconds && XZ.Distance(a, r.SafeFor) < 2000.0)
            {
                if (r.SafeMoved)
                {
                    safe = new GlobalPosition((float)r.Safe.X, anchor.y, (float)r.Safe.Z);
                }
                return r.SafeMoved;
            }
            bool wasMoved = r.SafeMoved && XZ.Distance(a, r.SafeFor) < 2000.0;
            r.SafeFor = a;
            r.SafeAt = now;
            r.SafeMoved = false;
            int band = BandOf(bot, aircraft);
            float alr = InterceptLimit(bot, AlrOf(bot));
            bool isSupport = PilotProfile.Loadout(bot).IsAwacs
                || (bot.Assignment != null && (bot.Assignment.Role == Pure.Director.MissionType.Awacs
                    || bot.Assignment.Role == Pure.Director.MissionType.Soj
                    || bot.Assignment.LaserBmd));
            // For AWACS/SOJ support orbits, evaluate hold safety against SAM/AD risk only (SeparateMode already handles
            // close enemy fighters), and cap hold displacement to <= 20 km so passing fighters do not fling AWACS 45 km off-station.
            RiskMask mask = MaskOf(bot, ignoreAir: isSupport || holding);
            XZ clampedAnchor = MapBounds.Clamp(a, MapInfo.SizeX, MapInfo.SizeZ, MapBounds.DefaultMarginMeters);
            bool anchorOutsideMap = Math.Abs(clampedAnchor.X - a.X) > 1.0 || Math.Abs(clampedAnchor.Z - a.Z) > 1.0;
            float here = grid.RiskAt(clampedAnchor.X, clampedAnchor.Z, band, mask);
            if (here <= alr)
            {
                if (anchorOutsideMap)
                {
                    r.Safe = clampedAnchor;
                    r.SafeMoved = true;
                    safe = new GlobalPosition((float)clampedAnchor.X, anchor.y, (float)clampedAnchor.Z);
                    return true;
                }
                if (wasMoved)
                {
                    TraceHold(bot, "clear", user, here, here, alr, band, 0f);
                }
                return false;
            }
            GlobalPosition sp = aircraft.GlobalPosition();
            var self = new XZ(sp.x, sp.z);
            XZ best = clampedAnchor;
            float bestRisk = here;
            float radius = 0f;
            float maxHoldRadius = isSupport ? 20000f : float.MaxValue;
            for (int i = 0; i < HoldRadii.Length; i++)
            {
                if (HoldRadii[i] > maxHoldRadius)
                {
                    break;
                }
                float risk = AttackRisk.BestOnRing(grid, clampedAnchor, self, HoldRadii[i], band, RiskConfig.RingSamples.Value * 2, out XZ p, mask);
                if (risk < bestRisk)
                {
                    best = p;
                    bestRisk = risk;
                    radius = HoldRadii[i];
                }
                if (risk <= alr)
                {
                    break;
                }
            }
            if (radius <= 0f)
            {
                if (anchorOutsideMap)
                {
                    r.Safe = clampedAnchor;
                    r.SafeMoved = true;
                    safe = new GlobalPosition((float)clampedAnchor.X, anchor.y, (float)clampedAnchor.Z);
                    return true;
                }
                return false;
            }
            // Clamp hold point inside map bounds (4 km margin) so low-ALR roles like AWACS never drift off-map.
            best = MapBounds.Clamp(best, MapInfo.SizeX, MapInfo.SizeZ, MapBounds.DefaultMarginMeters);
            r.Safe = best;
            r.SafeMoved = true;
            if (!wasMoved)
            {
                TraceHold(bot, "hold", user, here, bestRisk, alr, band, radius);
            }
            safe = new GlobalPosition((float)best.X, anchor.y, (float)best.Z);
            return true;
        }

        private static void TraceHold(BotState bot, string action, string user, float anchorRisk, float holdRisk, float alr, int band, float radius)
        {
            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RiskRoute);
            e.A = action;
            e.B = user;
            e.F0 = anchorRisk;
            e.F1 = holdRisk;
            e.F5 = alr;
            e.F6 = band;
            e.F8 = radius;
            TraceLog.Emit(ref e, bot);
        }

        public static void Release(BotState bot, string reason)
        {
            CancelPlan(bot);
            RouteState r = bot.Route;
            r.BlockedSince = double.NaN;
            if (!r.Active)
            {
                return;
            }
            r.Active = false;
            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RiskRoute);
            e.A = "release";
            e.B = (r.User ?? "-") + ":" + reason;
            e.I0 = r.Points.Count;
            e.I1 = r.TargetId;
            Fill(ref e, r, 0f, 0);
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>Reads the bot's state and starts the search in the first band. False = no risk map.</summary>
        private static bool StartJob(PlanRequest q)
        {
            BotState bot = q.Bot;
            Aircraft aircraft = q.Aircraft;
            RiskGrid grid = RiskMap.GridOf(aircraft.NetworkHQ);
            if (grid == null)
            {
                return false;
            }
            long start = Stopwatch.GetTimestamp();
            GlobalPosition sp = aircraft.GlobalPosition();
            Pure.Director.MissionType? role = bot.Assignment != null ? bot.Assignment.Role : (Pure.Director.MissionType?)null;
            Job.Request = q;
            Job.Grid = grid;
            Job.Generation = grid.Generation;
            Job.Version = grid.Version;
            Job.Self = new XZ(sp.x, sp.z);
            Job.RouteDist = XZ.Distance(Job.Self, q.Goal);
            Job.WasActive = bot.Route.Active;
            Job.StrikeLike = q.User == UserStrike || role == Pure.Director.MissionType.Strike || role == Pure.Director.MissionType.Sead;
            Job.Ticks = 0;
            Job.MaxStepTicks = 0;
            Job.Frames = 0;

            RouteParams p = RouteParams.Default;
            p.Alr = InterceptLimit(bot, AlrOf(bot));
            p.TerminalRadius = q.Terminal;
            p.NodeSize = RiskConfig.NodeSize.Value;
            p.Weight = RiskConfig.Weight.Value;
            p.AlrPenalty = RiskConfig.AlrPenalty.Value;
            p.SampleStep = grid.CellSize * 0.5f;
            bool strikeAvoidAir = RiskConfig.StrikeRouteAvoidAir == null || RiskConfig.StrikeRouteAvoidAir.Value;
            RiskMask mask = MaskOf(bot, (!strikeAvoidAir && Job.StrikeLike) || PursuesAir(bot)); // an interceptor does not route around the aircraft it is after
            if (mask != null)
            {
                Job.Mask.CopyFrom(mask);
                p.Mask = Job.Mask;
            }
            p.Terrain = Terrain.TerrainMap.Grid;
            p.TerrainWeight = TerrainConfig.On ? TerrainConfig.RouteTerrainWeight.Value : 0f;
            ListBands(q, p.Mask);
            p.Band = Job.Bands[0];
            Job.P = p;
            Router.Begin(grid, in p, Job.Self, q.Goal, BandResults[0]);
            Job.Ticks = Stopwatch.GetTimestamp() - start;
            Job.MaxStepTicks = Job.Ticks;
            return true;
        }

        private static void StepJob(long deadline)
        {
            long start = Stopwatch.GetTimestamp();
            Job.Frames++;
            bool done = false;
            while (Router.Step(deadline))
            {
                if (!NextStage())
                {
                    done = true;
                    break;
                }
                if (Stopwatch.GetTimestamp() >= deadline)
                {
                    break;
                }
            }
            long ticks = Stopwatch.GetTimestamp() - start;
            Job.Ticks += ticks;
            Job.MaxStepTicks = Math.Max(Job.MaxStepTicks, ticks);
            if (done)
            {
                Commit();
                DropJob();
            }
        }

        /// <summary>
        /// The bands this aircraft can fly the way in, lowest first (an aircraft with an altitude of its own starts with that one; a
        /// <see cref="HighSead"/> aircraft from the highest down). The
        /// minimum leg of the high bands applies to a new goal only: the rest of a committed leg gets shorter all the time.
        /// </summary>
        private static void ListBands(PlanRequest q, RiskMask mask)
        {
            BotState bot = q.Bot;
            RouteState r = bot.Route;
            Job.Count = 0;
            Job.Index = 0;
            Job.Committed = HoldsAtSeadPoint(bot) ? RiskBands.General : AltitudeOrdered(bot) ? r.FlyBand : -1;
            Job.HighFirst = HighSead(bot);
            Job.OwnFirst = KeepsOwnAltitude(bot, q.Aircraft);
            double veryHighDist = Job.Committed == RiskBands.VeryHigh && !q.NewGoal ? double.MaxValue : Job.RouteDist;
            if (Job.HighFirst)
            {
                if (RiskConfig.Bands.Of(q.Aircraft.radarAlt) == RiskBands.VeryHigh)
                {
                    veryHighDist = double.MaxValue; // up there already
                }
                if (CanFlyVeryHigh(bot, q.Aircraft, mask, veryHighDist))
                {
                    AddBand(RiskBands.VeryHigh);
                }
                if (Terrain.TerrainMap.IsReady)
                {
                    AddBand(RiskBands.General);
                }
            }
            if (Job.OwnFirst)
            {
                AddBand(RiskConfig.Bands.Of(q.Aircraft.radarAlt));
                if (OwnBandOnly(bot))
                {
                    return;
                }
            }
            else if (CanNap(bot, q.Aircraft))
            {
                AddBand(RiskBands.Nap);
            }
            AddBand(RiskBands.Low);
            if (Terrain.TerrainMap.IsReady)
            {
                AddBand(RiskBands.Mask);
                if (Job.RouteDist >= RiskConfig.VeryHighMinRouteMeters.Value || (Job.Committed == RiskBands.General && !q.NewGoal))
                {
                    AddBand(RiskBands.General);
                }
            }
            if (!Job.HighFirst && CanFlyVeryHigh(bot, q.Aircraft, mask, veryHighDist))
            {
                AddBand(RiskBands.VeryHigh);
            }
        }

        private static void AddBand(int band)
        {
            for (int i = 0; i < Job.Count; i++)
            {
                if (Job.Bands[i] == band)
                {
                    return;
                }
            }
            Job.Bands[Job.Count++] = band;
        }

        private static int IndexOfBand(int band)
        {
            for (int i = 0; i < Job.Count; i++)
            {
                if (Job.Bands[i] == band)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// Stores the finished search and starts the next band, if one is needed: the first safe band ends the climb, only the very-high
        /// cruise of a stealth jet is still compared with it. False = done.
        /// </summary>
        private static bool NextStage()
        {
            RouteResult done = BandResults[Job.Index];
            var option = new BandOption(Job.Bands[Job.Index], done.Route.Max, done.Found && done.LengthRatio <= RiskConfig.MaxDetour.Value);
            Job.Options[Job.Index] = option;
            int next = Job.Index + 1;
            int committed = IndexOfBand(Job.Committed);
            if (AltBandPolicy.IsSafe(in option, Job.P.Alr, committed > Job.Index))
            {
                int veryHigh = IndexOfBand(RiskBands.VeryHigh);
                bool compare = veryHigh >= next && (Job.Committed == RiskBands.VeryHigh || (Job.StrikeLike && done.Direct.Max > 0.01f));
                next = compare ? veryHigh : Job.Count;
            }
            for (int i = Job.Index + 1; i < next && i < Job.Count; i++)
            {
                Job.Options[i] = new BandOption(Job.Bands[i], 0f, false); // not searched
            }
            if (next >= Job.Count)
            {
                return false;
            }
            Job.Index = next;
            Job.P.Band = Job.Bands[next];
            Router.Begin(Job.Grid, in Job.P, Job.Self, Job.Request.Goal, BandResults[next]);
            return true;
        }

        /// <summary>Chooses among the searched bands and makes the result the bot's route.</summary>
        private static void Commit()
        {
            PlanRequest q = Job.Request;
            BotState bot = q.Bot;
            RouteState r = bot.Route;
            RouteParams p = Job.P;
            XZ self = Job.Self;
            XZ goal = q.Goal;
            string user = q.User;
            float terminal = q.Terminal;
            bool newGoal = q.NewGoal;
            bool wasActive = Job.WasActive;
            float maxDetour = RiskConfig.MaxDetour.Value;

            int pick = Job.HighFirst
                ? AltBandPolicy.ChooseBandHighFirst(Job.Options, Job.Count, p.Alr, Job.Committed)
                : AltBandPolicy.ChooseBand(Job.Options, Job.Count, p.Alr, Job.Committed, Job.StrikeLike);
            if (pick < 0)
            {
                // No way within the detour limit: straight, in the preferred band (never high on a way that is not safe).
                pick = Job.HighFirst ? IndexOfBand(RiskBands.Low) : 0;
            }
            RouteResult chosen = BandResults[pick];
            int band = Job.Bands[pick];
            r.OwnAltitude = Job.OwnFirst;
            r.FlyBand = Job.OwnFirst && pick == 0 ? -1 : band;
            float ms = (float)(Job.Ticks * 1000.0 / Stopwatch.Frequency);

            // Out of the usual height: a straight way is a route too, so that it is flown in its band.
            bool altChanged = r.FlyBand > RiskBands.Low || (Job.OwnFirst && r.FlyBand >= 0);
            bool better = chosen.Route.Exposure <= chosen.Direct.Exposure * (1f - RiskConfig.MinGain.Value) - 1e-4f
                || chosen.Route.Max < chosen.Direct.Max - 0.05f;
            bool fly = altChanged
                ? (chosen.Points.Count >= 2 && chosen.LengthRatio <= maxDetour)
                : (chosen.Points.Count > 2 && chosen.LengthRatio <= maxDetour && better);

            r.Planned = true;
            r.User = user;
            r.Goal = goal;
            r.Band = band;
            r.GridVersion = Job.Version;
            r.PlannedAt = Time.timeSinceLevelLoad;
            r.ReplanNow = false;
            r.Alr = p.Alr;
            r.Route = chosen.Route;
            r.Direct = chosen.Direct;
            r.Ratio = chosen.LengthRatio;
            r.Points.Clear();
            r.Points.AddRange(chosen.Points);
            if (fly && altChanged && r.Points.Count == 2)
            {
                // Straight line at the new altitude band: insert an approach point inside terminalRadius so Steer holds the band until handoff.
                r.Points.Insert(1, AltBandPolicy.ApproachPoint(self, goal, terminal));
            }
            r.Next = 1;
            r.Active = fly;

            string action;
            string reason;
            if (fly)
            {
                action = wasActive && !newGoal ? "replan" : "plan";
                reason = chosen.Route.Max <= p.Alr ? "under_alr" : "over_alr";
            }
            else
            {
                if (!wasActive && !newGoal)
                {
                    return; // still straight: nothing new to report
                }
                action = "direct";
                reason = chosen.Direct.Max <= 0f ? "no_risk"
                    : chosen.LengthRatio > RiskConfig.MaxDetour.Value ? "detour"
                    : chosen.Points.Count <= 2 ? "straight"
                    : "no_gain";
            }
            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RiskRoute);
            e.A = action;
            e.B = user + ":" + reason;
            e.I0 = chosen.Points.Count;
            e.I1 = r.TargetId;
            Fill(ref e, r, ms, chosen.Expanded);
            e.F8 = (float)XZ.Distance(self, goal);
            e.F10 = (float)(Job.MaxStepTicks * 1000.0 / Stopwatch.Frequency);
            e.F11 = Job.Frames;
            TraceLog.Emit(ref e, bot);
        }

        private static void Fill(ref TraceEvent e, RouteState r, float ms, int expanded)
        {
            e.F0 = r.Direct.Max;
            e.F1 = r.Route.Max;
            e.F2 = r.Direct.Exposure;
            e.F3 = r.Route.Exposure;
            e.F4 = r.Ratio;
            e.F5 = r.Alr;
            e.F6 = r.Band;
            e.F7 = ms;
            e.F8 = float.NaN;
            e.F9 = expanded;
            e.F10 = float.NaN;
            e.F11 = float.NaN;
        }

        /// <summary>Overlay: the selected bot's route.</summary>
        public static void Describe(StringBuilder sb, BotState bot)
        {
            RouteState r = bot.Route;
            if (!r.Planned)
            {
                return;
            }
            sb.Append("\n  route (").Append(r.User).Append("): ");
            if (!r.Active)
            {
                sb.Append("straight, risk ").Append(F(r.Direct.Max * 100f)).Append(" %");
                return;
            }
            sb.Append("wp ").Append(r.Next).Append('/').Append(r.Points.Count - 1);
            if (r.FlyBand >= 0)
            {
                sb.Append(" [").Append(RiskBands.Name(r.FlyBand).ToUpperInvariant()).Append(']');
            }
            sb.Append(", x").Append(r.Ratio.ToString("0.00", CultureInfo.InvariantCulture))
              .Append(" length, max ").Append(F(r.Direct.Max * 100f)).Append(" -> ").Append(F(r.Route.Max * 100f)).Append(" %, exposure ")
              .Append(r.Direct.Exposure.ToString("0.0", CultureInfo.InvariantCulture)).Append(" -> ")
              .Append(r.Route.Exposure.ToString("0.0", CultureInfo.InvariantCulture));
        }

        private static bool IsSupportAirframe(BotState bot)
        {
            return bot != null && (bot.Scorecard.IsSupportAirframe
                || PilotProfile.Loadout(bot).IsAwacs
                || bot.IsTransportPlane
                || bot.IsTransportHelo
                || (bot.Assignment != null && (bot.Assignment.Role == Pure.Director.MissionType.Awacs
                    || bot.Assignment.Role == Pure.Director.MissionType.Soj)));
        }

        private static bool CanFlyVeryHigh(BotState bot, Aircraft aircraft, RiskMask mask, double routeDistMeters)
        {
            if (bot == null || aircraft == null || aircraft.definition == null)
            {
                return false;
            }
            if (HighSead(bot))
            {
                return AltBandPolicy.CanHighSeadVeryHigh(
                    Brain.EngineBook.Get(aircraft.definition).FlameoutAltitude, RiskConfig.GeneralTop.Value, routeDistMeters,
                    RiskConfig.GeneralTop.Value - aircraft.radarAlt);
            }
            if (mask == null)
            {
                return false;
            }
            if (RiskConfig.StealthVeryHighRouting != null && !RiskConfig.StealthVeryHighRouting.Value)
            {
                return false;
            }
            float flameout = Brain.EngineBook.Get(aircraft.definition).FlameoutAltitude;
            float highTop = RiskConfig.GeneralTop.Value;
            float minRoute = RiskConfig.VeryHighMinRouteMeters != null ? RiskConfig.VeryHighMinRouteMeters.Value : AltBandPolicy.DefaultMinRouteMeters;
            float stealthMax = DirectorConfig.LoadoutStealthRcsThreshold != null
                ? DirectorConfig.LoadoutStealthRcsThreshold.Value
                : Pure.Director.SortieChoice.StealthRcsMax;
            return AltBandPolicy.CanEvaluateVeryHigh(
                bot.IsPlane,
                IsSupportAirframe(bot),
                mask.HasStealth,
                Pure.Director.SortieChoice.IsStealthRcs(aircraft.RCS, stealthMax),
                flameout,
                highTop,
                routeDistMeters,
                minRoute);
        }

        private static string F(float v) => v.ToString("0", CultureInfo.InvariantCulture);
    }
}
