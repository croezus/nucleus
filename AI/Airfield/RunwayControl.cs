using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.AI.Logistics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Airfield;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Airfield
{
    /// <summary>
    /// Stage 5b (0.20.1): fixes vanilla <c>Airbase.Runway</c> queue deadlocks (airborne / stale aircraft stuck at the head
    /// of <c>takeoffQueue</c> or inside <c>landingList</c>) and coordinates multi-ship formation takeoffs and offset pair
    /// landings using <c>Runway.width</c> and <c>Aircraft.maxRadius</c>.
    /// </summary>
    internal static class RunwayControl
    {
        private static readonly AccessTools.FieldRef<Airbase.Runway, float> WidthRef = Field<float>("width");
        private static readonly AccessTools.FieldRef<Airbase.Runway, List<Aircraft>> LandingListRef = Field<List<Aircraft>>("landingList");
        private static readonly AccessTools.FieldRef<Airbase.Runway, List<Airbase.Runway>> CrossingRunwaysRef = Field<List<Airbase.Runway>>("crossingRunways");
        private static readonly System.Reflection.FieldInfo TakeoffQueueField = AccessTools.Field(typeof(Airbase.Runway), "takeoffQueue");
        private static readonly System.Reflection.MethodInfo QueueClearMethod = TakeoffQueueField?.FieldType.GetMethod("Clear");
        private static readonly System.Reflection.MethodInfo QueueEnqueueMethod = TakeoffQueueField?.FieldType.GetMethod("Enqueue");
        private static readonly object[] EnqueueArg = new object[1];

        /// <summary>A bot on its way to a runway: its wait for the clearance and the aircraft ahead of it (TX9).</summary>
        private sealed class Taxier
        {
            public Aircraft Aircraft;
            public Airbase Airbase;
            public Vector3 Start;
            public float LookedAt = -10f;
            public Aircraft Leader;
            public float AskedAt = -10f;
            public float Waited;
            public float WaitedFree;
            public float BannedUntil;
        }

        private sealed class TakeoffSlotEntry
        {
            public Airbase.Runway Runway;
            public bool Reverse;
            public FormationSlot Slot;
            public float WaveStartTime;
        }

        private struct TakeoffRoll
        {
            public Aircraft Aircraft;
            public Airbase.Runway Runway;
            public bool Reverse;
        }

        private sealed class LandingSlotEntry
        {
            public Airbase.Runway Runway;
            public bool Reverse;
            public FormationSlot Slot;
        }

        private sealed class TakeoffWave
        {
            public FactionHQ Hq;
            public float MaxRadius;
            public int Lanes;
            public float StartedAt;
            public readonly List<Aircraft> Members = new List<Aircraft>(6);
        }

        private static readonly AccessTools.FieldRef<AIPilotTaxiState, bool> TaxiDisembarkingRef = TaxiField<bool>("disembarking");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, bool> TaxiQueuedRef = TaxiField<bool>("takeoffQueued");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, Airbase.Runway.RunwayUsage?> TaxiRunwayRef =
            TaxiField<Airbase.Runway.RunwayUsage?>("takeoffRunwayUsage");
        private static readonly System.Reflection.FieldInfo LandingModeField = AccessTools.Field(typeof(AIPilotLandingState), "landingMode");
        private static readonly System.Reflection.MethodInfo SwitchLandingModeMethod = AccessTools.Method(typeof(AIPilotLandingState), "SwitchMode");
        private static readonly object[] AbortArg = new object[1];
        private static readonly System.Reflection.MethodInfo GetNextWaypointsMethod = AccessTools.Method(typeof(PathfindingAgent), "GetNextWaypoints");
        private static readonly object[] NodesArg = new object[1];
        private static readonly Dictionary<uint, float> ResupplyTaxiSince = new Dictionary<uint, float>(16);
        private static readonly HashSet<uint> ResupplyDisembarkLogged = new HashSet<uint>();
        private static readonly Dictionary<uint, float> BounceStartAt = new Dictionary<uint, float>(16);
        private static readonly Dictionary<uint, (float steerAngle, float nextTurn)> TaxiTurnAngles = new Dictionary<uint, (float, float)>(16);
        private static readonly List<TaxiPoint> TaxiScratch = new List<TaxiPoint>(8);
        /// <summary>Waypoints kept loaded ahead, so that a turn back is seen before the aircraft drives into it (vanilla: 3).</summary>
        private const int TaxiRouteAhead = 6;

        private static AccessTools.FieldRef<AIPilotTaxiState, T> TaxiField<T>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<AIPilotTaxiState, T>(name);
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Core, "RunwayControl: AIPilotTaxiState." + name + " not found (" + e.GetType().Name + ").");
                return null;
            }
        }
        private static readonly Dictionary<Airbase.Runway, HeadWait> HeadWaits = new Dictionary<Airbase.Runway, HeadWait>(8);
        private static readonly Dictionary<Airbase.Runway, TakeoffWave> ActiveWaves = new Dictionary<Airbase.Runway, TakeoffWave>(8);
        private static readonly Dictionary<uint, TakeoffSlotEntry> TakeoffSlots = new Dictionary<uint, TakeoffSlotEntry>(16);
        private static readonly Dictionary<uint, TakeoffAbort> TakeoffAborts = new Dictionary<uint, TakeoffAbort>(16);
        /// <summary>Bots in the takeoff state and the runway direction they use.</summary>
        private static readonly Dictionary<uint, TakeoffRoll> TakeoffRolls = new Dictionary<uint, TakeoffRoll>(16);
        private static readonly Dictionary<uint, GoAround> GoArounds = new Dictionary<uint, GoAround>(16);
        private static readonly Dictionary<uint, LandingSlotEntry> LandingSlots = new Dictionary<uint, LandingSlotEntry>(16);
        private static readonly List<Aircraft> QueueScratch = new List<Aircraft>(8);
        private static readonly Dictionary<uint, Taxier> Taxiers = new Dictionary<uint, Taxier>(16);
        private static readonly TakeoffLine Line = new TakeoffLine();

        /// <summary>Active lateral runway offset applied only during a bot's Takeoff or Landing FixedUpdate.</summary>
        internal static Vector3 ActiveTakeoffOffset;
        internal static Vector3 ActiveLandingOffset;
        /// <summary>LA4: height of the aim point above the aircraft during this tick of its landing roll; NaN = vanilla's.</summary>
        internal static float ActiveRolloutRise = float.NaN;

        private static AccessTools.FieldRef<Airbase.Runway, T> Field<T>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<Airbase.Runway, T>(name);
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Core, "RunwayControl: Airbase.Runway." + name + " not found (" + e.GetType().Name + ").");
                return null;
            }
        }

        public static void Reset()
        {
            HeadWaits.Clear();
            Taxiers.Clear();
            Line.Clear();
            ActiveWaves.Clear();
            TakeoffSlots.Clear();
            TakeoffAborts.Clear();
            TakeoffRolls.Clear();
            GoArounds.Clear();
            LandingSlots.Clear();
            ResupplyTaxiSince.Clear();
            ResupplyDisembarkLogged.Clear();
            BounceStartAt.Clear();
            TaxiTurnAngles.Clear();
            QuickTakeoff.Reset();
            QuickLanding.Reset();
            ShortRunwayTraced.Clear();
            ActiveTakeoffOffset = Vector3.zero;
            ActiveLandingOffset = Vector3.zero;
            ActiveRolloutRise = float.NaN;
        }

        public static float WidthOf(Airbase.Runway runway)
        {
            if (runway == null || WidthRef == null)
            {
                return 0f;
            }
            float w = WidthRef(runway);
            return w > 1f ? w : 0f;
        }

        /// <summary>For a runway made by the mod (<see cref="QuickTakeoff"/>).</summary>
        public static void SetWidth(Airbase.Runway runway, float width)
        {
            if (WidthRef != null)
            {
                WidthRef(runway) = width;
            }
        }

        /// <summary>A runway made by the mod is gone.</summary>
        public static void Forget(Airbase.Runway runway)
        {
            HeadWaits.Remove(runway);
            ActiveWaves.Remove(runway);
        }

        /// <summary>Another bot is on its takeoff roll on this runway; vanilla forgets it from 10 m/s on.</summary>
        public static bool RollsOn(Airbase.Runway runway, Aircraft except)
        {
            foreach (KeyValuePair<uint, TakeoffRoll> pair in TakeoffRolls)
            {
                TakeoffRoll roll = pair.Value;
                if (roll.Runway == runway && roll.Aircraft != null && roll.Aircraft != except && !roll.Aircraft.disabled
                    && roll.Aircraft.radarAlt < 15f && InTakeoffState(roll.Aircraft))
                {
                    return true;
                }
            }
            return false;
        }

        // ------------------------------------------------------------------ deadlock sanitization

        /// <summary>
        /// Evicts airborne, destroyed, off-state, duplicate, or timed-out aircraft from <c>takeoffQueue</c> and <c>landingList</c>.
        /// </summary>
        public static void Sanitize(Airbase.Runway runway)
        {
            if (!AirfieldConfig.SanitizeOn || runway == null)
            {
                return;
            }
            float now = Time.timeSinceLevelLoad;

            if (LandingListRef != null)
            {
                List<Aircraft> landing = LandingListRef(runway);
                if (landing != null)
                {
                    for (int i = landing.Count - 1; i >= 0; i--)
                    {
                        Aircraft a = landing[i];
                        if (!IsActivelyLanding(a))
                        {
                            landing.RemoveAt(i);
                            if (a != null)
                            {
                                LandingSlots.Remove(a.persistentID.Id);
                            }
                        }
                    }
                }
            }

            if (TakeoffQueueField != null)
            {
                object qObj = TakeoffQueueField.GetValue(runway);
                if (qObj is IEnumerable<Aircraft> qEnum)
                {
                    QueueScratch.Clear();
                    bool dirty = false;
                    int rawCount = 0;
                    foreach (Aircraft a in qEnum)
                    {
                        rawCount++;
                        if (!IsValidTakeoffHolder(runway, a) || QueueScratch.Contains(a))
                        {
                            dirty = true;
                            continue;
                        }
                        QueueScratch.Add(a);
                    }

                    // Timeout guard: a head that has not used a free runway for QueueTimeoutSeconds goes. Waiting for a landing does not count (TX9).
                    if (QueueScratch.Count > 0)
                    {
                        Aircraft head = QueueScratch[0];
                        if (!HeadWaits.TryGetValue(runway, out HeadWait wait))
                        {
                            wait = new HeadWait();
                            HeadWaits[runway] = wait;
                        }
                        if (wait.Evict(head.persistentID.Id, head.speed >= 1f || InTakeoffState(head), InUse(runway, head), now,
                            AirfieldConfig.QueueTimeoutSeconds.Value))
                        {
                            QueueScratch.RemoveAt(0);
                            wait.Clear();
                            dirty = true;
                            LosePlace(head);
                            if (Taxiers.TryGetValue(head.persistentID.Id, out Taxier evicted))
                            {
                                evicted.BannedUntil = now + TakeoffTurn.BanSeconds;
                            }
                            TraceQueue("queue_evict", head, null);
                            ModLog.Info(Subsystem.Core, "RunwayControl: evicted stalled aircraft " + head.name + " #" + head.persistentID.Id
                                + " from takeoffQueue after " + AirfieldConfig.QueueTimeoutSeconds.Value.ToString("0") + " s.");
                        }
                    }
                    else if (HeadWaits.TryGetValue(runway, out HeadWait idle))
                    {
                        idle.Clear();
                    }

                    if (dirty && rawCount > 0 && QueueClearMethod != null && QueueEnqueueMethod != null)
                    {
                        QueueClearMethod.Invoke(qObj, null);
                        for (int i = 0; i < QueueScratch.Count; i++)
                        {
                            EnqueueArg[0] = QueueScratch[i];
                            QueueEnqueueMethod.Invoke(qObj, EnqueueArg);
                        }
                    }
                }
            }
        }

        // ------------------------------------------------------------------ whose turn it is (TX9)

        /// <summary>A landing or another takeoff roll keeps this runway, or one that crosses it, busy.</summary>
        private static bool InUse(Airbase.Runway runway, Aircraft except)
        {
            if (Busy(runway, except))
            {
                return true;
            }
            List<Airbase.Runway> crossing = CrossingRunwaysRef != null ? CrossingRunwaysRef(runway) : null;
            for (int i = 0; crossing != null && i < crossing.Count; i++)
            {
                if (crossing[i] != null && Busy(crossing[i], except))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool Busy(Airbase.Runway runway, Aircraft except)
        {
            return (LandingListRef != null && LandingListRef(runway) is List<Aircraft> landing && landing.Count > 0)
                || RollsOn(runway, except) || QuickTakeoff.Occupies(runway, except);
        }

        /// <summary>
        /// A bot asks for its clearance, about once a second. The place in the queue goes to the one nearest to the start; vanilla gives it to
        /// whoever asks first on a free runway, also to one behind the first in line, and both wait for each other. False: it must wait on.
        /// </summary>
        public static bool TakeTurn(Airbase.Runway runway, Aircraft querier)
        {
            if (!AirfieldConfig.SanitizeOn || TaxiQueuedRef == null || TakeoffQueueField == null || querier == null
                || !Taxiers.TryGetValue(querier.persistentID.Id, out Taxier me) || !(TakeoffQueueField.GetValue(runway) is IEnumerable<Aircraft> queue))
            {
                return true;
            }
            AIPilotTaxiState state = querier.pilots[0].AITaxiState;
            Aircraft head = null;
            bool queued = false;
            foreach (Aircraft a in queue)
            {
                head = head ?? a;
                queued |= a == querier;
            }
            if (TaxiQueuedRef(state) && !queued)
            {
                TaxiQueuedRef(state) = false; // vanilla never queues it again otherwise
            }
            float now = Time.timeSinceLevelLoad;
            bool first = head == null || head == querier;
            if (!first && now >= me.BannedUntil && head.pilots[0].currentState is AIPilotTaxiState && SameStart(head, querier)
                && TakeoffTurn.Yields(ToStart(head, me.Start), ToStart(querier, me.Start), holderFixed: false))
            {
                GivePlace(queue, head, querier);
                TraceQueue("queue_turn", querier, head);
                first = true;
            }
            CountWait(me, querier, first && !InUse(runway, querier), now);
            return now >= me.BannedUntil;
        }

        private static bool SameStart(Aircraft a, Aircraft b)
        {
            Airbase.Runway.RunwayUsage? ua = TaxiedTo(a);
            Airbase.Runway.RunwayUsage? ub = TaxiedTo(b);
            return ua.HasValue && ub.HasValue && ua.Value.Runway == ub.Value.Runway && ua.Value.Reverse == ub.Value.Reverse;
        }

        private static float ToStart(Aircraft a, Vector3 start)
        {
            return Vector3.Distance(a.transform.position, start);
        }

        private static void GivePlace(IEnumerable<Aircraft> queue, Aircraft from, Aircraft to)
        {
            QueueScratch.Clear();
            QueueScratch.Add(to);
            foreach (Aircraft a in queue)
            {
                if (a != from && a != to)
                {
                    QueueScratch.Add(a);
                }
            }
            QueueClearMethod.Invoke(queue, null);
            for (int i = 0; i < QueueScratch.Count; i++)
            {
                EnqueueArg[0] = QueueScratch[i];
                QueueEnqueueMethod.Invoke(queue, EnqueueArg);
            }
            LosePlace(from);
            TaxiQueuedRef(to.pilots[0].AITaxiState) = true;
        }

        /// <summary>Without this vanilla takes it for queued and never asks for a place again.</summary>
        private static void LosePlace(Aircraft aircraft)
        {
            AIPilotTaxiState state = aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null
                ? aircraft.pilots[0].AITaxiState : null;
            if (state != null && TaxiQueuedRef != null)
            {
                TaxiQueuedRef(state) = false;
            }
        }

        private static void CountWait(Taxier me, Aircraft aircraft, bool free, float now)
        {
            float dt = now - me.AskedAt;
            me.AskedAt = now;
            if (dt > 5f || aircraft.speed >= 1f)
            {
                return;
            }
            me.Waited += dt;
            me.WaitedFree += free ? dt : 0f;
        }

        /// <summary>
        /// After a vanilla taxi tick: an aircraft behind one that waits for its clearance waits too. Vanilla runs its stuck timer meanwhile and
        /// sends it back to the hangar, and lets it creep on until it pushes the one ahead.
        /// </summary>
        public static void KeepInLine(Pilot pilot, Airbase airbase, bool toRunway, bool waits, Transform destination, ControlInputs inputs,
            ref float stuckSpeed, ref float stuckYaw)
        {
            Aircraft aircraft = pilot != null ? pilot.aircraft : null;
            if (!AirfieldConfig.SanitizeOn || aircraft == null || !toRunway || destination == null || inputs == null
                || !(pilot.currentState is AIPilotTaxiState) || BotRegistry.Get(aircraft) == null)
            {
                return;
            }
            uint id = aircraft.persistentID.Id;
            float now = Time.timeSinceLevelLoad;
            if (!Taxiers.TryGetValue(id, out Taxier me))
            {
                me = new Taxier { Aircraft = aircraft, Airbase = airbase };
                Taxiers[id] = me;
            }
            me.Start = destination.position;
            if (waits)
            {
                Line.Waits(id, now);
                return;
            }
            if (now - me.LookedAt > 0.5f)
            {
                me.LookedAt = now;
                me.Leader = Ahead(me);
            }
            if (me.Leader == null || aircraft.speed > 5f || !Line.Follows(id, me.Leader.persistentID.Id, now))
            {
                return;
            }
            stuckSpeed = 0f;
            stuckYaw = 0f;
            if (TakeoffTurn.MustBrake(Vector3.Distance(me.Leader.transform.position, aircraft.transform.position),
                aircraft.maxRadius + me.Leader.maxRadius))
            {
                inputs.throttle = 0f;
                inputs.brake = 1f;
            }
        }

        /// <summary>QT1: bots of this airbase that taxi to the same runway start and are nearer to it: the line this one would join.</summary>
        public static int OnTheWay(Aircraft aircraft, Airbase airbase, Vector3 start)
        {
            float mine = ToStart(aircraft, start);
            int count = 0;
            foreach (KeyValuePair<uint, Taxier> pair in Taxiers)
            {
                Aircraft other = pair.Value.Aircraft;
                if (other != null && other != aircraft && !other.disabled && pair.Value.Airbase == airbase
                    && (pair.Value.Start - start).sqrMagnitude < 30f * 30f && ToStart(other, start) < mine)
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>The nearest aircraft ahead on the way to the same runway start. Only one closer to the start: no two wait for each other.</summary>
        private static Aircraft Ahead(Taxier me)
        {
            Transform t = me.Aircraft.transform;
            float mine = ToStart(me.Aircraft, me.Start);
            Aircraft best = null;
            float bestDistance = float.MaxValue;
            foreach (KeyValuePair<uint, Taxier> pair in Taxiers)
            {
                Aircraft other = pair.Value.Aircraft;
                if (other == null || other == me.Aircraft || other.disabled || pair.Value.Airbase != me.Airbase
                    || ToStart(other, me.Start) >= mine)
                {
                    continue;
                }
                Vector3 to = other.transform.position - t.position;
                float along = Vector3.Dot(to, t.forward);
                float side = Vector3.Dot(to, t.right);
                float distance = along * along + side * side;
                if (distance < bestDistance && TakeoffTurn.IsAhead(along, side, me.Aircraft.maxRadius + other.maxRadius))
                {
                    best = other;
                    bestDistance = distance;
                }
            }
            return best;
        }

        private static void TraceQueue(string what, Aircraft aircraft, Aircraft other)
        {
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
            e.A = what;
            Taxiers.TryGetValue(aircraft.persistentID.Id, out Taxier me);
            e.B = BaseName(me) + (other != null ? " from #" + other.persistentID.Id : "");
            TraceLog.Emit(ref e, BotRegistry.Get(aircraft));
        }

        private static string BaseName(Taxier me)
        {
            Airbase airbase = me != null ? me.Airbase : null;
            return airbase == null ? "?"
                : airbase.SavedAirbase != null && !string.IsNullOrEmpty(airbase.SavedAirbase.UniqueName) ? airbase.SavedAirbase.UniqueName : airbase.name;
        }

        /// <summary>The wait at the runway is over, by a takeoff or a return: how long it was, and how much of it on a free runway.</summary>
        private static void EndWait(Aircraft aircraft, uint id)
        {
            Line.Forget(id);
            if (!Taxiers.TryGetValue(id, out Taxier me))
            {
                return;
            }
            Taxiers.Remove(id);
            if (me.Waited < 10f)
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
            e.A = "takeoff_wait";
            e.B = BaseName(me) + " waited " + me.Waited.ToString("0") + " free " + me.WaitedFree.ToString("0");
            TraceLog.Emit(ref e, BotRegistry.Get(aircraft));
        }

        /// <summary>Prevents duplicate entries in <c>takeoffQueue</c>.</summary>
        public static bool ShouldQueueTakeoff(Airbase.Runway runway, Aircraft plane)
        {
            if (runway == null || plane == null)
            {
                return false;
            }
            Sanitize(runway);
            if (TakeoffQueueField != null && TakeoffQueueField.GetValue(runway) is IEnumerable<Aircraft> qEnum)
            {
                foreach (Aircraft a in qEnum)
                {
                    if (a == plane)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private static bool IsValidTakeoffHolder(Airbase.Runway runway, Aircraft a)
        {
            if (a == null || a.disabled || a.radarAlt > 5f)
            {
                return false;
            }
            Pilot p = a.pilots != null && a.pilots.Length > 0 ? a.pilots[0] : null;
            if (p == null)
            {
                return false;
            }
            // Player aircraft keep vanilla behaviour; AI must still be in Taxi or Takeoff state.
            if (!(p.currentState is PilotPlayerState) && !(p.currentState is AIPilotTaxiState) && !(p.currentState is AIPilotTakeoffState))
            {
                return false;
            }
            if (runway != null && runway.Start != null && runway.End != null)
            {
                Vector3 nearest = runway.GetNearestPoint(a.transform.position, extend: false);
                if ((nearest - a.transform.position).sqrMagnitude > 400f * 400f)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool InTakeoffState(Aircraft a)
        {
            Pilot p = a != null && a.pilots != null && a.pilots.Length > 0 ? a.pilots[0] : null;
            return p != null && p.currentState is AIPilotTakeoffState;
        }

        /// <summary>True when a pilot is actively taxiing to takeoff or taking off (not taxiing off the runway to disembark/resupply).</summary>
        public static bool IsDeparting(Pilot pilot)
        {
            if (pilot == null || pilot.currentState == null)
            {
                return false;
            }
            if (pilot.currentState is AIPilotTakeoffState)
            {
                return true;
            }
            if (pilot.currentState is AIPilotTaxiState taxi)
            {
                return TaxiDisembarkingRef == null || !TaxiDisembarkingRef(taxi);
            }
            return false;
        }

        /// <summary>False when the vanilla field is gone (a game update): callers then fall back to the state alone.</summary>
        public static bool KnowsLandingMode => LandingModeField != null;

        /// <summary>
        /// Phase of the vanilla landing state: on the final approach or rollout, and touched down. The mode is reset when the pilot
        /// leaves the state, so a caller that needs it later must remember it.
        /// </summary>
        public static void ReadLandingPhase(AIPilotLandingState state, out bool onFinal, out bool touchedDown)
        {
            int mode = state != null && LandingModeField != null ? Convert.ToInt32(LandingModeField.GetValue(state)) : -1;
            touchedDown = mode == ModeTouchedDown;
            onFinal = mode >= ModeStabilizedApproach && mode <= ModeTouchedDown;
        }

        public static bool HasTouchedDown(AIPilotLandingState state) => LandingModeOf(state) == ModeTouchedDown;

        /// <summary>The aircraft whose landing state runs right now and is still on the way to the pattern (TF6); null outside that call.</summary>
        internal static Aircraft JoiningAircraft;

        /// <summary>The landing state still looks for its airbase (also right after it was entered).</summary>
        public static bool IsJoiningPattern(AIPilotLandingState state)
        {
            return state != null && LandingModeField != null && Convert.ToInt32(LandingModeField.GetValue(state)) == 0;
        }

        /// <summary>True for the vanilla <c>LandingMode.Aborting_Landing</c>, boxed.</summary>
        public static bool IsAbortMode(object landingMode)
        {
            return landingMode != null && Convert.ToInt32(landingMode) == ModeAbortingLanding;
        }

        /// <summary>Restarts the 35 s limit of <see cref="TickResupplyTaxi"/>: a transport that unloads needs longer.</summary>
        public static void RestartResupplyGuard(Aircraft aircraft)
        {
            ResupplyTaxiSince[aircraft.persistentID.Id] = Time.timeSinceLevelLoad;
        }

        /// <summary>The pilot is taking off or in the last part of a landing: the MIL cap must leave the throttle alone.</summary>
        public static bool NeedsFullPower(Pilot pilot)
        {
            PilotBaseState state = pilot != null ? pilot.currentState : null;
            int landingMode = state is AIPilotLandingState && LandingModeField != null ? Convert.ToInt32(LandingModeField.GetValue(state)) : -1;
            return Pure.Brain.PowerPolicy.RunwayPhaseNeedsFullPower(state is AIPilotTakeoffState || state is Hosting.FieldRearmState || state is Hosting.FieldStolState, landingMode);
        }

        private static bool IsActivelyLanding(Aircraft a)
        {
            if (a == null || a.disabled)
            {
                return false;
            }
            Pilot p = a.pilots != null && a.pilots.Length > 0 ? a.pilots[0] : null;
            if (p == null)
            {
                return false;
            }
            if (p.currentState is PilotPlayerState)
            {
                return true;
            }
            // LR16: it stands on the runway and unloads; nobody may land or take off through it.
            return p.currentState is AIPilotLandingState
                || (p.currentState is AIPilotTaxiState && LogisticsDirector.TaskOf(a) is LogisticsDirector.HeloTask task && task.Stranded);
        }

        // ------------------------------------------------------------------ formation takeoff

        private static bool AllowsFormationRunway(Airbase.Runway runway)
        {
            if (runway == null || runway.SkiJump || runway.Arrestor || runway.Length < 600f || WidthOf(runway) < 36f)
            {
                return false;
            }
            return runway.GetVelocity().sqrMagnitude <= 0.25f;
        }

        private static void PruneWave(TakeoffWave wave)
        {
            for (int i = wave.Members.Count - 1; i >= 0; i--)
            {
                Aircraft m = wave.Members[i];
                if (m == null || m.disabled || m.radarAlt > 15f || !IsValidTakeoffHolder(null, m))
                {
                    if (m != null)
                    {
                        TakeoffSlots.Remove(m.persistentID.Id);
                    }
                    wave.Members.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// When formation takeoffs are enabled and the runway fits ≥ 2 lanes for <paramref name="querier"/>, grants
        /// simultaneous clearance to join an active same-faction takeoff wave on that runway.
        /// </summary>
        public static bool CanJoinFormationTakeoff(Airbase.Runway runway, Aircraft querier)
        {
            if (!AirfieldConfig.TakeoffOn || querier == null || !AllowsFormationRunway(runway))
            {
                return false;
            }
            if (LandingListRef != null && LandingListRef(runway).Count > 0)
            {
                return false;
            }
            // 0.35: respect crossingRunways so formation wingmen never enter a runway crossed by active traffic.
            if (CrossingRunwaysRef != null)
            {
                List<Airbase.Runway> crossing = CrossingRunwaysRef(runway);
                if (crossing != null)
                {
                    for (int i = 0; i < crossing.Count; i++)
                    {
                        Airbase.Runway cr = crossing[i];
                        if (cr != null && cr.OtherAircraftUsingRunway(querier))
                        {
                            return false;
                        }
                    }
                }
            }
            float width = WidthOf(runway);
            int lanes = RunwayFormation.ComputeLanes(width, querier.maxRadius, AirfieldConfig.WingtipClearanceMeters.Value,
                AirfieldConfig.RunwayEdgeMarginMeters.Value, AirfieldConfig.MaxFormationTakeoff.Value, allowFormation: true);
            if (lanes < 2)
            {
                return false;
            }
            if (!ActiveWaves.TryGetValue(runway, out TakeoffWave wave))
            {
                return false;
            }
            PruneWave(wave);
            if (wave.Members.Count == 0)
            {
                ActiveWaves.Remove(runway);
                return false;
            }
            if (wave.Members.Contains(querier))
            {
                return true;
            }
            if (wave.Hq != querier.NetworkHQ)
            {
                return false;
            }
            // 0.20.3 / 0.22.4: only clear a wingman when the lead is genuinely rolling on the runway AND the querier is
            // within 25 m of the runway (its nearest point), so planes exiting distant revetments never cut across dirt.
            Aircraft lead = wave.Members[0];
            if (lead == null || !InTakeoffState(lead) || lead.speed < 15f || !runway.AircraftOnRunway(lead))
            {
                return false;
            }
            Vector3 holdNearest = runway.GetNearestPoint(querier.transform.position, extend: false);
            if ((holdNearest - querier.transform.position).sqrMagnitude > 25f * 25f)
            {
                return false;
            }
            float combinedRadius = Math.Max(wave.MaxRadius, querier.maxRadius);
            int combinedLanes = RunwayFormation.ComputeLanes(width, combinedRadius, AirfieldConfig.WingtipClearanceMeters.Value,
                AirfieldConfig.RunwayEdgeMarginMeters.Value, AirfieldConfig.MaxFormationTakeoff.Value, allowFormation: true);
            if (combinedLanes < 2)
            {
                return false;
            }
            int maxWave = Math.Min(AirfieldConfig.MaxFormationTakeoff.Value, combinedLanes * 2);
            return wave.Members.Count < maxWave;
        }

        /// <summary>The runway and direction the aircraft taxied to; null without one (players, a changed game).</summary>
        private static Airbase.Runway.RunwayUsage? TaxiedTo(Aircraft aircraft)
        {
            Pilot pilot = aircraft != null && aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
            return pilot == null || pilot.AITaxiState == null || TaxiRunwayRef == null ? null : TaxiRunwayRef(pilot.AITaxiState);
        }

        /// <summary>
        /// TX7: the takeoff state asks for a runway again. A runway used in the last 30 s offers only the end used then, so at a base with
        /// several runways the start of another one can be closer, and the aircraft drives there across the grass. Returns true when the
        /// aircraft stands at the start it taxied to: <paramref name="usage"/> is then that runway.
        /// </summary>
        private static bool KeepTaxiedRunway(Aircraft aircraft, ref Airbase.Runway.RunwayUsage? usage, ref Vector3 runwayVector)
        {
            Airbase.Runway.RunwayUsage? taxied = TaxiedTo(aircraft);
            if (!taxied.HasValue)
            {
                return false;
            }
            Airbase.Runway runway = taxied.Value.Runway;
            bool reverse = taxied.Value.Reverse;
            if (runway == null || runway.Start == null || runway.End == null || runway.airbase != usage.Value.Runway?.airbase)
            {
                return false;
            }
            Vector3 p = aircraft.transform.position;
            Vector3 start = taxied.Value.GetStart().position;
            if (!TakeoffDirection.StandsAtStart(p.x, p.z, start.x, start.z))
            {
                return false;
            }
            Airbase.Runway given = usage.Value.Runway;
            bool givenReverse = usage.Value.Reverse;
            if (given == runway && givenReverse == reverse)
            {
                return true;
            }
            usage = taxied;
            runwayVector = runway.GetDirection(reverse);
            runway.SetUsageDirection(reverse);
            runway.RegisterStartTakeoff(aircraft); // vanilla took it out of the queue of the other runway
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
            e.A = "takeoff_runway";
            e.B = (runway.airbase != null ? runway.airbase.name : "?") + " " + given.GetName(givenReverse) + " -> " + runway.GetName(reverse);
            TraceLog.Emit(ref e, BotRegistry.Get(aircraft));
            return true;
        }

        /// <summary>Remembers the runway and direction of a bot that starts its takeoff, for <see cref="OpposingTakeoff"/>.</summary>
        public static void RegisterRoll(Aircraft aircraft, Airbase.Runway.RunwayUsage? usage)
        {
            if (aircraft != null && usage.HasValue && BotRegistry.Get(aircraft) != null)
            {
                TakeoffRolls[aircraft.persistentID.Id] = new TakeoffRoll
                {
                    Aircraft = aircraft,
                    Runway = usage.Value.Runway,
                    Reverse = usage.Value.Reverse,
                };
            }
        }

        /// <summary>
        /// TX7: another bot is taking off from the other end of the runway <paramref name="querier"/> taxied to. Vanilla frees the runway as
        /// soon as that aircraft rolls faster than 10 m/s.
        /// </summary>
        public static bool OpposingTakeoff(Airbase.Runway runway, Aircraft querier)
        {
            if (TakeoffRolls.Count == 0 || AirfieldConfig.TakeoffDirectionFix == null || !AirfieldConfig.TakeoffDirectionFix.Value)
            {
                return false;
            }
            Airbase.Runway.RunwayUsage? taxied = TaxiedTo(querier);
            if (!taxied.HasValue || taxied.Value.Runway != runway || BotRegistry.Get(querier) == null)
            {
                return false;
            }
            foreach (KeyValuePair<uint, TakeoffRoll> pair in TakeoffRolls)
            {
                TakeoffRoll roll = pair.Value;
                if (roll.Runway == runway && roll.Reverse != taxied.Value.Reverse && roll.Aircraft != null && roll.Aircraft != querier
                    && !roll.Aircraft.disabled && InTakeoffState(roll.Aircraft))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// TX7 first (<see cref="KeepTaxiedRunway"/>). TV5: the takeoff state got the direction the runway was last used in, and the aircraft
        /// stands at the other end: turn the usage around before the roll starts (<see cref="TakeoffDirection"/>).
        /// </summary>
        public static void FixTakeoffDirection(Aircraft aircraft, ref Airbase.Runway.RunwayUsage? usage, ref Vector3 runwayVector)
        {
            if (AirfieldConfig.TakeoffDirectionFix == null || !AirfieldConfig.TakeoffDirectionFix.Value || aircraft == null || !usage.HasValue
                || BotRegistry.Get(aircraft) == null)
            {
                return;
            }
            if (KeepTaxiedRunway(aircraft, ref usage, ref runwayVector))
            {
                return;
            }
            Airbase.Runway runway = usage.Value.Runway;
            bool reverse = usage.Value.Reverse;
            if (runway == null || runway.Start == null || runway.End == null || (!reverse && !runway.Reversable))
            {
                return;
            }
            Vector3 p = aircraft.transform.position;
            Vector3 start = usage.Value.GetStart().position;
            Vector3 end = usage.Value.GetEnd().position;
            if (!TakeoffDirection.ShouldReverse(p.x, p.z, start.x, start.z, end.x, end.z))
            {
                return;
            }
            usage = new Airbase.Runway.RunwayUsage(runway, !reverse);
            runwayVector = runway.GetDirection(!reverse);
            runway.SetUsageDirection(!reverse);
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
            e.A = "takeoff_direction";
            e.B = reverse ? "to_forward" : "to_reverse";
            TraceLog.Emit(ref e, BotRegistry.Get(aircraft));
        }

        /// <summary>Called when a bot enters <c>AIPilotTakeoffState</c>: assigns its lane &amp; echelon stagger slot.</summary>
        public static void OnEnterTakeoff(Aircraft aircraft, Airbase.Runway.RunwayUsage? usage)
        {
            if (!AirfieldConfig.TakeoffOn || aircraft == null || !usage.HasValue)
            {
                return;
            }
            Airbase.Runway runway = usage.Value.Runway;
            if (!AllowsFormationRunway(runway))
            {
                TakeoffSlots.Remove(aircraft.persistentID.Id);
                return;
            }
            float width = WidthOf(runway);
            int lanes = RunwayFormation.ComputeLanes(width, aircraft.maxRadius, AirfieldConfig.WingtipClearanceMeters.Value,
                AirfieldConfig.RunwayEdgeMarginMeters.Value, AirfieldConfig.MaxFormationTakeoff.Value, allowFormation: true);
            if (lanes < 2)
            {
                TakeoffSlots.Remove(aircraft.persistentID.Id);
                return;
            }

            float now = Time.timeSinceLevelLoad;
            if (!ActiveWaves.TryGetValue(runway, out TakeoffWave wave))
            {
                wave = new TakeoffWave { Hq = aircraft.NetworkHQ, MaxRadius = aircraft.maxRadius, Lanes = lanes, StartedAt = now };
                ActiveWaves[runway] = wave;
            }
            else
            {
                PruneWave(wave);
                if (wave.Members.Count == 0 || wave.Hq != aircraft.NetworkHQ || now - wave.StartedAt > 35f)
                {
                    wave.Members.Clear();
                    wave.Hq = aircraft.NetworkHQ;
                    wave.MaxRadius = aircraft.maxRadius;
                    wave.Lanes = lanes;
                    wave.StartedAt = now;
                }
            }

            int slotIndex = wave.Members.IndexOf(aircraft);
            if (slotIndex < 0)
            {
                slotIndex = wave.Members.Count;
                wave.Members.Add(aircraft);
                wave.MaxRadius = Math.Max(wave.MaxRadius, aircraft.maxRadius);
                wave.Lanes = RunwayFormation.ComputeLanes(width, wave.MaxRadius, AirfieldConfig.WingtipClearanceMeters.Value,
                    AirfieldConfig.RunwayEdgeMarginMeters.Value, AirfieldConfig.MaxFormationTakeoff.Value, allowFormation: true);
            }

            FormationSlot slot = RunwayFormation.Layout(slotIndex, wave.Lanes, width, wave.MaxRadius,
                AirfieldConfig.WingtipClearanceMeters.Value, AirfieldConfig.RunwayEdgeMarginMeters.Value,
                AirfieldConfig.EchelonStaggerSeconds.Value);

            TakeoffSlots[aircraft.persistentID.Id] = new TakeoffSlotEntry
            {
                Runway = runway,
                Reverse = usage.Value.Reverse,
                Slot = slot,
                WaveStartTime = wave.StartedAt,
            };
        }

        public static void OnLeaveTakeoff(Aircraft aircraft)
        {
            if (aircraft == null)
            {
                return;
            }
            uint id = aircraft.persistentID.Id;
            TakeoffAborts.Remove(id);
            TakeoffRolls.Remove(id);
            if (TakeoffSlots.TryGetValue(id, out TakeoffSlotEntry entry))
            {
                if (entry.Runway != null && ActiveWaves.TryGetValue(entry.Runway, out TakeoffWave wave))
                {
                    wave.Members.Remove(aircraft);
                    if (wave.Members.Count == 0)
                    {
                        ActiveWaves.Remove(entry.Runway);
                    }
                }
                TakeoffSlots.Remove(id);
            }
        }

        /// <summary>Sets <see cref="ActiveTakeoffOffset"/> for the duration of <c>AIPilotTakeoffState.FixedUpdateState</c>.</summary>
        public static void BeginTakeoffTick(Aircraft aircraft)
        {
            ActiveTakeoffOffset = Vector3.zero;
            if (!AirfieldConfig.TakeoffOn || aircraft == null || aircraft.radarAlt > 5f)
            {
                return;
            }
            if (!TakeoffSlots.TryGetValue(aircraft.persistentID.Id, out TakeoffSlotEntry entry) || entry.Runway == null)
            {
                return;
            }
            // Solo takeoff: always stay on runway centerline (never offset left/right when alone in the wave).
            if (!ActiveWaves.TryGetValue(entry.Runway, out TakeoffWave wave) || wave.Members.Count <= 1)
            {
                return;
            }
            if (Mathf.Abs(entry.Slot.LateralOffset) < 0.1f)
            {
                return;
            }
            Vector3 fwd = entry.Runway.GetDirection(entry.Reverse).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            ActiveTakeoffOffset = right * entry.Slot.LateralOffset;
        }

        /// <summary>
        /// MT1: gives up a takeoff that left the runway too slow and gains no speed (<see cref="TakeoffAbort"/>). The aircraft brakes to a stop
        /// and vanilla's 12 s stuck rule takes the crew out. Not from ships, ski jumps or for vertical takeoffs.
        /// </summary>
        public static void TickTakeoffAbort(AIPilotTakeoffState state, Aircraft aircraft, ControlInputs inputs,
            Airbase.Runway.RunwayUsage? usage, Airbase airbase)
        {
            if (AirfieldConfig.TakeoffAbort == null || !AirfieldConfig.TakeoffAbort.Value || aircraft == null || aircraft.disabled
                || inputs == null || !usage.HasValue || usage.Value.Runway == null || usage.Value.Runway.SkiJump
                || airbase == null || airbase.AttachedAirbase
                || aircraft.pilots == null || aircraft.pilots.Length == 0 || aircraft.pilots[0] == null
                || aircraft.pilots[0].currentState != state) // vanilla left the state in this tick
            {
                return;
            }
            AircraftParameters ap = aircraft.GetAircraftParameters();
            BotState bot = BotRegistry.Get(aircraft);
            if (bot == null || ap == null || ap.verticalLanding)
            {
                return;
            }
            uint id = aircraft.persistentID.Id;
            if (!TakeoffAborts.TryGetValue(id, out TakeoffAbort abort))
            {
                TakeoffAborts[id] = abort = new TakeoffAbort();
            }
            bool onGround = aircraft.radarAlt < 2f;
            if (abort.Update(Time.timeSinceLevelLoad, onGround, usage.Value.Runway.AircraftOnRunway(aircraft), aircraft.speed, ap.takeoffSpeed))
            {
                var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
                e.A = "takeoff_abort";
                TraceLog.Emit(ref e, bot);
            }
            if (abort.Aborted && onGround)
            {
                inputs.throttle = 0f;
                inputs.brake = 1f;
            }
        }

        /// <summary>Applies echelon throttle stagger for wingmen at the start of a formation takeoff roll.</summary>
        public static void PostTakeoffTick(Aircraft aircraft, ControlInputs inputs)
        {
            if (!AirfieldConfig.TakeoffOn || aircraft == null || inputs == null || aircraft.radarAlt > 2f)
            {
                return;
            }
            if (!TakeoffSlots.TryGetValue(aircraft.persistentID.Id, out TakeoffSlotEntry entry) || entry.Slot.SlotIndex == 0)
            {
                return;
            }
            float elapsed = Time.timeSinceLevelLoad - entry.WaveStartTime;
            if (elapsed < entry.Slot.DelaySeconds && aircraft.speed < 15f)
            {
                inputs.throttle = 0.05f;
                inputs.brake = 1f;
            }
        }

        // ------------------------------------------------------------------ formation landing

        /// <summary>Sets <see cref="ActiveLandingOffset"/> for paired non-VTOL rollouts on wide land runways.</summary>
        public static void BeginLandingTick(Aircraft aircraft, Airbase.Runway.RunwayUsage usage)
        {
            ActiveLandingOffset = Vector3.zero;
            if (!AirfieldConfig.LandingOn || aircraft == null || usage.Runway == null || !AllowsFormationRunway(usage.Runway))
            {
                return;
            }
            AircraftParameters ap = aircraft.GetAircraftParameters();
            if (ap != null && ap.verticalLanding)
            {
                return; // VTOL aircraft (e.g. FS-20 Vortex) use vertical hover touchdown
            }
            // Only offset once on or near the runway rollout (radarAlt < 15 m) so vanilla's glideslope PID is not fought on final.
            if (aircraft.radarAlt > 15f)
            {
                return;
            }
            Airbase.Runway runway = usage.Runway;
            float width = WidthOf(runway);
            int lanes = RunwayFormation.ComputeLanes(width, aircraft.maxRadius, AirfieldConfig.WingtipClearanceMeters.Value,
                AirfieldConfig.RunwayEdgeMarginMeters.Value, 2, allowFormation: true);
            if (lanes < 2)
            {
                return;
            }
            List<Aircraft> landing = LandingListRef != null ? LandingListRef(runway) : null;
            if (landing == null || landing.Count < 2)
            {
                LandingSlots.Remove(aircraft.persistentID.Id);
                return;
            }
            int idx = landing.IndexOf(aircraft);
            if (idx < 0)
            {
                return;
            }
            if (!LandingSlots.TryGetValue(aircraft.persistentID.Id, out LandingSlotEntry entry) || entry.Runway != runway)
            {
                FormationSlot slot = RunwayFormation.Layout(idx % 2, 2, width, aircraft.maxRadius,
                    AirfieldConfig.WingtipClearanceMeters.Value, AirfieldConfig.RunwayEdgeMarginMeters.Value, 0f);
                entry = new LandingSlotEntry { Runway = runway, Reverse = usage.Reverse, Slot = slot };
                LandingSlots[aircraft.persistentID.Id] = entry;
            }
            Vector3 fwd = runway.GetDirection(usage.Reverse).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            ActiveLandingOffset = right * entry.Slot.LateralOffset;
        }

        /// <summary>Airbase of the last <c>short_runway</c> trace per aircraft.</summary>
        private static readonly Dictionary<uint, string> ShortRunwayTraced = new Dictionary<uint, string>(16);

        /// <summary>
        /// LA5 (tracker #164): the runway length the landing state should ask for instead of the take-off distance of the type; NaN = vanilla's.
        /// </summary>
        /// <param name="chosen">On final: the runway it flies to. Null while it looks for an airbase.</param>
        public static float LandingLength(Aircraft aircraft, AircraftParameters ap, Airbase.Runway chosen)
        {
            if (!AirfieldConfig.ShortRunwaysOn || aircraft == null || aircraft.disabled || ap == null || ap.verticalLanding
                || BotRegistry.Get(aircraft) == null)
            {
                return float.NaN;
            }
            Logistics.LogisticsDirector.HeloTask task = Logistics.LogisticsDirector.TaskOf(aircraft);
            if (task != null && task.Land && !task.Delivered)
            {
                return float.NaN; // TransportLandingPatches
            }
            float speed = Mathf.Sqrt(aircraft.GetMass() / aircraft.definition.aircraftInfo.maxWeight) * ap.landingSpeed;
            float need = LandingRun.Required(speed, ap.takeoffDistance, aircraft.maxRadius);
            if (need >= ap.takeoffDistance)
            {
                return float.NaN;
            }
            return chosen != null ? LandingRun.OnFinal(need, chosen.Length) : need;
        }

        /// <summary>Traces an airbase that vanilla would have passed by.</summary>
        public static void TraceShortRunway(Aircraft aircraft, Airbase airbase, Airbase.Runway runway, float vanillaLength, float need)
        {
            if (aircraft == null || airbase == null || runway == null || runway.Length > vanillaLength)
            {
                return;
            }
            uint id = aircraft.persistentID.Id;
            string name = NameOf(airbase);
            BotState bot = BotRegistry.Get(aircraft);
            if (bot == null || (ShortRunwayTraced.TryGetValue(id, out string last) && last == name))
            {
                return;
            }
            ShortRunwayTraced[id] = name;
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
            e.A = "short_runway";
            e.B = name + " " + runway.Length.ToString("0") + " m, needs " + need.ToString("0") + ", game " + vanillaLength.ToString("0");
            TraceLog.Emit(ref e, bot);
        }

        private static string NameOf(Airbase airbase)
        {
            return airbase.SavedAirbase != null && !string.IsNullOrEmpty(airbase.SavedAirbase.UniqueName) ? airbase.SavedAirbase.UniqueName : airbase.name;
        }

        public static void OnLeaveLanding(Aircraft aircraft)
        {
            if (aircraft != null)
            {
                uint id = aircraft.persistentID.Id;
                LandingSlots.Remove(id);
                BounceStartAt.Remove(id);
                GoArounds.Remove(id);
                QuickLanding.Forget(id);
                BotState bot = BotRegistry.Get(aircraft);
                if (bot != null)
                {
                    EndRollout(bot, aircraft, null);
                    bot.FlareTaken = false;
                    bot.Approach.Restart();
                }
            }
        }

        /// <summary>Below this fuel level an unstable approach is landed anyway: another circuit takes 2-3 minutes.</summary>
        private const float MinGoAroundFuel = 0.08f;
        private const float MaxGoAroundDetached = 0.02f;

        /// <summary>Metres to the right of the centreline in the landing direction, and along it to the touchdown point (positive = ahead).</summary>
        private static bool RunwayOffsets(Aircraft aircraft, Airbase.Runway.RunwayUsage usage, out Vector3 dir, out float lateral, out float ahead)
        {
            dir = Vector3.zero;
            lateral = float.NaN;
            ahead = float.NaN;
            if (usage.Runway == null || usage.Runway.Start == null || usage.Runway.End == null)
            {
                return false;
            }
            dir = usage.GetDirection();
            dir.y = 0f;
            dir = dir.normalized;
            Vector3 toTouch = usage.GetTouchdownPoint() - aircraft.GlobalPosition();
            ahead = Vector3.Dot(toTouch, dir);
            lateral = -Vector3.Dot(toTouch, Vector3.Cross(Vector3.up, dir));
            return true;
        }

        /// <summary>LA1: sends a plane on an unstable final around (<see cref="ApproachGate"/>) with vanilla's own abort; GA1 ends it.</summary>
        public static void TickApproachGate(AIPilotLandingState state, BotState bot, Aircraft aircraft, Airbase.Runway.RunwayUsage usage)
        {
            if (!AirfieldConfig.StableApproachOn || state == null || LandingModeField == null || SwitchLandingModeMethod == null
                || aircraft == null || aircraft.disabled || aircraft.rb == null)
            {
                return;
            }
            if (LandingModeOf(state) != ModeStabilizedApproach)
            {
                bot.Approach.Restart();
                return;
            }
            AircraftParameters ap = aircraft.GetAircraftParameters();
            if (ap == null || ap.verticalLanding || usage.Runway == null || usage.Runway.Arrestor
                || usage.Runway.GetVelocity().sqrMagnitude > 0.25f || aircraft.GetFuelLevel() < MinGoAroundFuel
                || (aircraft.partDamageTracker != null && aircraft.partDamageTracker.GetDetachedRatio() > MaxGoAroundDetached)
                || !RunwayOffsets(aircraft, usage, out Vector3 dir, out float lateral, out float ahead))
            {
                return;
            }
            Vector3 v = aircraft.rb.linearVelocity;
            var ground = new Vector3(v.x, 0f, v.z);
            float closing = Vector3.Dot(ground, dir);
            if (closing < 20f)
            {
                return;
            }
            UnstableApproach reason = bot.Approach.Update(Time.timeSinceLevelLoad, ahead / closing, aircraft.radarAlt, ground.magnitude, lateral,
                Vector3.Angle(ground, dir), -v.y, RollOf(aircraft));
            if (reason == UnstableApproach.None)
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
            e.A = "unstable_approach";
            e.B = reason.ToString().ToLowerInvariant();
            TraceLog.Emit(ref e, bot);
            AbortArg[0] = Enum.ToObject(LandingModeField.FieldType, ModeAbortingLanding);
            _ownAbort = true;
            try
            {
                SwitchLandingModeMethod.Invoke(state, AbortArg);
            }
            finally
            {
                _ownAbort = false;
            }
        }

        /// <summary>
        /// LA2: writes vanilla's flare correction when its own rule would aim below the runway (<see cref="FlareLaw"/>). Vanilla adds at most
        /// 4 m/s x one step to it in the same tick. Taken over once, the flare stays with the mod until the landing ends.
        /// </summary>
        public static void TickFlare(AIPilotLandingState state, Aircraft aircraft, Airbase.Runway.RunwayUsage usage, float touchdownTime,
            Vector3 glideslopeCorrection, ref float flareTweak)
        {
            // 2 s is vanilla's start of the flare; touchdownTime is from the last tick and negative past the touchdown point.
            if (!AirfieldConfig.FlareFixOn || touchdownTime >= 2f || aircraft == null || aircraft.disabled || aircraft.rb == null
                || LandingModeOf(state) != ModeStabilizedApproach)
            {
                return;
            }
            BotState bot = BotRegistry.Get(aircraft);
            AircraftParameters ap = bot != null ? aircraft.GetAircraftParameters() : null;
            if (ap == null || ap.verticalLanding || usage.Runway == null || usage.Runway.Arrestor
                || usage.Runway.GetVelocity().sqrMagnitude > 0.25f || !RunwayOffsets(aircraft, usage, out _, out _, out float ahead))
            {
                return;
            }
            if (ahead > 3f * aircraft.speed)
            {
                return; // touchdownTime is still 0, or from the last landing, on the first tick of the approach
            }
            float vy = aircraft.rb.linearVelocity.y;
            if (!bot.FlareTaken)
            {
                if (!FlareLaw.Needed(aircraft.radarAlt, vy))
                {
                    return;
                }
                bot.FlareTaken = true;
                var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
                e.A = "flare";
                e.B = "ralt " + aircraft.radarAlt.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                    + " vy " + vy.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                TraceLog.Emit(ref e, bot);
            }
            // The aim point of StabilizedApproach: 200 m + 20 % of the distance (negative past the point with the gear down) along the nose.
            GlobalPosition self = aircraft.GlobalPosition();
            Vector3 aim = usage.GetNearestGlideslopePoint(self + aircraft.transform.forward * (200f + ahead * 0.2f),
                aircraft.definition.spawnOffset.y, touchdownTime) - glideslopeCorrection - self;
            float distance = Mathf.Sqrt(aim.x * aim.x + aim.z * aim.z);
            float tweak = FlareLaw.Correction(aircraft.radarAlt, vy, aircraft.speed, aim.y, distance);
            flareTweak = tweak == 0f ? 0.001f : tweak; // 0 = vanilla sets its own start value
        }

        private const float RolloutAimMeters = 100f;
        private const float SlopeLookMeters = 60f;
        /// <summary>Beyond the end of the runway the ground may fall away.</summary>
        private const float MaxLocalSlope = 0.04f;

        /// <summary>LA4: before a tick of the landing roll. Sets <see cref="ActiveRolloutRise"/> (<see cref="RolloutAim"/>) for vanilla's aim point.</summary>
        public static void TickRollout(AIPilotLandingState state, Aircraft aircraft, Airbase.Runway.RunwayUsage usage)
        {
            ActiveRolloutRise = float.NaN;
            BotState bot = BotRegistry.Get(aircraft);
            if (bot == null || aircraft.disabled || aircraft.rb == null)
            {
                return;
            }
            int mode = LandingModeOf(state);
            if (mode != ModeTouchedDown)
            {
                if (bot.Rollout.Started)
                {
                    EndRollout(bot, aircraft, mode == ModeAbortingLanding ? "aborted" : "left");
                }
                return;
            }
            AircraftParameters ap = aircraft.GetAircraftParameters();
            if (ap == null || ap.verticalLanding || usage.Runway == null || usage.Runway.Start == null || usage.Runway.End == null
                || usage.Runway.Arrestor || usage.Runway.GetVelocity().sqrMagnitude > 0.25f)
            {
                return;
            }
            if (!bot.Rollout.Started)
            {
                bot.LandingLegs = LegsOf(aircraft);
            }
            float slope = SlopeAhead(aircraft, usage);
            Vector3 v = aircraft.rb.linearVelocity;
            float ground = Mathf.Sqrt(v.x * v.x + v.z * v.z);
            bot.Rollout.Update(Time.timeSinceLevelLoad, aircraft.radarAlt, v.y - slope * ground);
            if (AirfieldConfig.RolloutFixOn)
            {
                ActiveRolloutRise = RolloutAim.Rise(aircraft.radarAlt, v.y, ground, slope, RolloutAimMeters);
            }
        }

        /// <summary>LA4: after vanilla's tick: no brakes while the wheels are off the ground.</summary>
        public static void LimitRolloutBrake(BotState bot, ControlInputs inputs)
        {
            if (inputs != null && !float.IsNaN(ActiveRolloutRise) && bot.Rollout.Started)
            {
                inputs.brake = Mathf.Min(inputs.brake, bot.Rollout.Brake(Time.timeSinceLevelLoad));
            }
        }

        /// <summary>Rise of the ground per metre from here to 60 m ahead; without ground there, that of the whole runway.</summary>
        private static float SlopeAhead(Aircraft aircraft, Airbase.Runway.RunwayUsage usage)
        {
            Vector3 dir = usage.GetDirection();
            float rise = dir.y;
            dir.y = 0f;
            float length = Mathf.Max(1f, dir.magnitude);
            dir /= length;
            GlobalPosition self = aircraft.GlobalPosition();
            float here = QuickTakeoff.Ground(self, self.y, out _);
            float ahead = QuickTakeoff.Ground(self + dir * SlopeLookMeters, self.y, out _);
            float whole = rise / length;
            return float.IsNaN(here) || float.IsNaN(ahead) ? whole
                : Mathf.Clamp((ahead - here) / SlopeLookMeters, whole - MaxLocalSlope, whole + MaxLocalSlope);
        }

        public static int LegsOf(Aircraft aircraft) => aircraft.GetComponentsInChildren<LandingGear>().Length;

        private static void EndRollout(BotState bot, Aircraft aircraft, string end)
        {
            Rollout r = bot.Rollout;
            if (!r.Started)
            {
                return;
            }
            if (end == null)
            {
                LogisticsDirector.HeloTask task = LogisticsDirector.TaskOf(aircraft);
                end = bot.QuickStopped ? "quick" : task != null && task.Stranded ? "stranded" : aircraft.speed < 1f ? "stopped" : "taxi";
            }
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Rollout);
            e.A = end;
            e.I0 = bot.LandingLegs;
            e.I1 = LegsOf(aircraft);
            e.F0 = (float)r.AirSeconds;
            e.F1 = r.MaxHeight;
            e.F2 = r.HardestSink;
            e.F3 = aircraft.speed;
            e.F4 = aircraft.partDamageTracker != null ? aircraft.partDamageTracker.GetDetachedRatio() : float.NaN;
            TraceLog.Emit(ref e, bot);
            r.Restart();
        }

        /// <summary>
        /// LR16: a plane that came to unload and stands still on its landing roll, for example on a broken leg, changes to the taxi state, where
        /// it unloads. Vanilla sends the crew out 10 s after the touchdown, with the cargo aboard. True = the state has changed.
        /// </summary>
        public static bool TickStranded(AIPilotLandingState state, Pilot pilot, Aircraft aircraft)
        {
            if (pilot == null || aircraft == null || aircraft.disabled || aircraft.speed >= 1f || aircraft.radarAlt > RolloutAim.AirborneHeight + 2f
                || LandingModeOf(state) != ModeTouchedDown || BotRegistry.Get(aircraft) == null || !LogisticsDirector.TryStrand(aircraft))
            {
                return false;
            }
            pilot.AITaxiState = pilot.AITaxiState ?? new AIPilotTaxiState();
            pilot.SwitchState(pilot.AITaxiState);
            return true;
        }

        private static float RollOf(Aircraft aircraft)
        {
            return Mathf.DeltaAngle(0f, aircraft.transform.eulerAngles.z);
        }

        /// <summary>
        /// GA1: ends an aborted landing that vanilla would fly on for ever (<see cref="GoAround"/>). The way out is vanilla's own, the combat
        /// state, which sends the aircraft to land again. Called after vanilla's 2 s check, which has given the runway back by then.
        /// </summary>
        public static void TickGoAround(AIPilotLandingState state, Pilot pilot, Aircraft aircraft)
        {
            if (AirfieldConfig.GoAroundLimit == null || !AirfieldConfig.GoAroundLimit.Value || state == null || LandingModeField == null
                || aircraft == null || aircraft.disabled || pilot == null || pilot.dead || pilot.AICombatState == null
                || !ReferenceEquals(pilot.currentState, state)) // vanilla left the state in this check
            {
                return;
            }
            BotState bot = BotRegistry.Get(aircraft);
            AircraftParameters ap = aircraft.GetAircraftParameters();
            if (bot == null || ap == null)
            {
                return;
            }
            uint id = aircraft.persistentID.Id;
            bool aborting = LandingModeOf(state) == ModeAbortingLanding;
            if (!GoArounds.TryGetValue(id, out GoAround rule))
            {
                if (!aborting)
                {
                    return;
                }
                GoArounds[id] = rule = new GoAround();
            }
            if (!rule.Update(Time.timeSinceLevelLoad, aborting, aircraft.radarAlt, aircraft.speed, ap.takeoffSpeed))
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
            e.A = "go_around";
            TraceLog.Emit(ref e, bot);
            pilot.SwitchState(pilot.AICombatState);
        }

        /// <summary>The vanilla landing mode as a number, -1 when unknown.</summary>
        public static int LandingModeOf(AIPilotLandingState state)
        {
            return state != null && LandingModeField != null ? Convert.ToInt32(LandingModeField.GetValue(state)) : -1;
        }

        /// <summary>Traces a change of the landing mode with what may keep the aircraft slow: lost parts and the gear.</summary>
        public static void TraceLandingMode(AIPilotLandingState state, Aircraft aircraft, Airbase.Runway.RunwayUsage usage, int from)
        {
            int to = LandingModeOf(state);
            BotState bot = to != from && from >= 0 && aircraft != null ? BotRegistry.Get(aircraft) : null;
            if (bot == null)
            {
                return;
            }
            AircraftParameters ap = aircraft.GetAircraftParameters();
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.LandingMode);
            e.A = LandingModeName(to);
            e.B = LandingModeName(from);
            e.C = aircraft.gearState.ToString();
            e.F0 = aircraft.speed;
            e.F1 = ap != null ? ap.cornerSpeed : float.NaN;
            e.F2 = aircraft.radarAlt;
            e.F3 = aircraft.partDamageTracker != null ? aircraft.partDamageTracker.GetDetachedRatio() : float.NaN;
            e.F4 = aircraft.rb != null ? aircraft.rb.linearVelocity.y : float.NaN;
            e.F5 = RollOf(aircraft);
            if (RunwayOffsets(aircraft, usage, out _, out float lateral, out _))
            {
                e.F6 = lateral;
            }
            TraceLog.Emit(ref e, bot);
        }

        private static string LandingModeName(int mode)
        {
            switch (mode)
            {
                case 0: return "pattern";
                case 1: return "final_turn";
                case ModeStabilizedApproach: return "approach";
                case 3: return "vertical";
                case ModeTouchedDown: return "touched_down";
                case ModeAbortingLanding: return "aborting";
                default: return "unknown";
            }
        }

        /// <summary>The approach check of the mod aborts right now: that one stands.</summary>
        private static bool _ownAbort;

        /// <summary>
        /// QL1 (tracker #133): vanilla goes around behind a plane on the runway by distance and closing speed alone. The approach goes on when all
        /// that made it do so are bots on their way to the grass that will be off the runway in time. Vanilla asks again every 2 s.
        /// </summary>
        public static bool KeepsApproach(AIPilotLandingState state, object newMode, Aircraft aircraft, Airbase.Runway.RunwayUsage usage,
            float landingSpeed)
        {
            if (_ownAbort || !AirfieldConfig.QuickLandingOn || newMode == null || aircraft == null || aircraft.rb == null || usage.Runway == null
                || Convert.ToInt32(newMode) != ModeAbortingLanding || LandingModeOf(state) != ModeStabilizedApproach)
            {
                return false;
            }
            List<Aircraft> landing = LandingListRef != null ? LandingListRef(usage.Runway) : null;
            Aircraft leaving = null;
            for (int i = 0; landing != null && i < landing.Count; i++)
            {
                Aircraft other = landing[i];
                if (other == null || other == aircraft || other.rb == null)
                {
                    continue;
                }
                Vector3 to = other.transform.position - aircraft.transform.position;
                if (Vector3.Dot(to, aircraft.transform.forward) < 0f
                    || (aircraft.rb.linearVelocity - other.rb.linearVelocity).magnitude <= (to.magnitude - 200f) * 0.1f)
                {
                    continue; // not one that vanilla goes around for
                }
                if (!LandingGap.Keeps(QuickLanding.ClearIn(other), to.magnitude, aircraft.speed, landingSpeed))
                {
                    return false;
                }
                leaving = other;
            }
            if (leaving == null)
            {
                return false;
            }
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
            e.A = "landing_kept";
            e.B = "behind #" + leaving.persistentID.Id + " clear in " + QuickLanding.ClearIn(leaving).ToString("0.0") + " s, "
                + Vector3.Distance(leaving.transform.position, aircraft.transform.position).ToString("0") + " m";
            TraceLog.Emit(ref e, BotRegistry.Get(aircraft));
            return true;
        }

        private const int ModeStabilizedApproach = 2;
        private const int ModeTouchedDown = 4;
        private const int ModeAbortingLanding = 5;

        /// <summary>
        /// 0.20.2: suppresses premature <c>Touched_Down -> Aborting_Landing</c> switches caused by a small landing-gear bounce
        /// (vanilla aborts at <c>radarAlt &gt; 1 m</c>; stiff VTOL jets like FS-20 Vortex routinely bounce 1.5–3 m on touchdown).
        /// </summary>
        public static bool SuppressLandingBounceAbort(AIPilotLandingState state, object newModeObj, Aircraft aircraft,
            Airbase.Runway.RunwayUsage usage, float adjustedLandingSpeed)
        {
            if (!AirfieldConfig.BounceGuardOn || state == null || newModeObj == null || aircraft == null
                || LandingModeField == null || usage.Runway == null)
            {
                return false;
            }
            int next = Convert.ToInt32(newModeObj);
            if (next != ModeAbortingLanding)
            {
                return false;
            }
            int cur = Convert.ToInt32(LandingModeField.GetValue(state));
            if (cur != ModeTouchedDown)
            {
                return false;
            }
            float maxSpeed = Math.Max(75f, adjustedLandingSpeed * 1.25f);
            if (aircraft.radarAlt > 5.0f || aircraft.speed > maxSpeed || !usage.Runway.AircraftOnRunway(aircraft))
            {
                return false;
            }
            uint id = aircraft.persistentID.Id;
            float now = Time.timeSinceLevelLoad;
            if (!BounceStartAt.TryGetValue(id, out float since))
            {
                BounceStartAt[id] = now;
                since = now;
            }
            if (now - since > 3.5f)
            {
                return false; // genuinely still airborne after 3.5 s: allow abort
            }
            return true;
        }

        /// <summary>
        /// Guard against vanilla <c>AIPilotTaxiState</c> ("taxiing to resupply") circling indefinitely around an exit/service point
        /// when the aircraft's turning radius exceeds the 20 m capture radius: after 35 s, trigger clean disembark to free the runway.
        /// </summary>
        public static void TickResupplyTaxi(AIPilotTaxiState state, Pilot pilot)
        {
            if (!AirfieldConfig.SanitizeOn || state == null || pilot == null || pilot.aircraft == null
                || !pilot.flightInfo.HasTakenOff || TaxiDisembarkingRef == null)
            {
                return;
            }
            uint id = pilot.aircraft.persistentID.Id;
            float now = Time.timeSinceLevelLoad;
            if (!ResupplyTaxiSince.TryGetValue(id, out float since))
            {
                ResupplyTaxiSince[id] = now;
                return;
            }
            if (now - since > 35f && !TaxiDisembarkingRef(state))
            {
                TaxiDisembarkingRef(state) = true;
                if (ResupplyDisembarkLogged.Add(id))
                {
                    BotState bot = BotRegistry.Get(pilot.aircraft);
                    string who = bot != null ? bot.Label : (pilot.aircraft.name + " #" + id);
                    ModLog.Info(Subsystem.Core, "RunwayControl: " + who + " circled in 'taxiing to resupply' for 35 s; triggering disembark.");
                }
            }
        }

        public static void OnLeaveTaxi(Aircraft aircraft)
        {
            if (aircraft != null)
            {
                uint id = aircraft.persistentID.Id;
                ResupplyTaxiSince.Remove(id);
                ResupplyDisembarkLogged.Remove(id);
                TaxiTurnAngles.Remove(id);
                EndWait(aircraft, id);
            }
        }

        /// <summary>
        /// Centerline-hugging taxiway steerpoint for AI aircraft only (never affects ground vehicles or ships).
        /// Replaces vanilla <c>PathfindingAgent.GetSteerpoint</c>'s 20 m corner-cutting radius and 2 m right-hand road offset.
        /// </summary>
        public static bool TryGetAircraftTaxiSteerpoint(PathfindingAgent agent, Unit unit, Transform movingTarget,
            List<GlobalPosition> waypoints, List<RoadPathfinding.Node> nodes, GlobalPosition position, Vector3 forward,
            out SteeringInfo? result)
        {
            result = null;
            if (!AirfieldConfig.TaxiFixOn || !(unit is Aircraft aircraft) || movingTarget != null || waypoints == null)
            {
                return false;
            }
            bool loaded = false;
            // Every call takes at least one node off the list, so the loop ends.
            while (waypoints.Count < TaxiRouteAhead && nodes != null && nodes.Count > 0 && GetNextWaypointsMethod != null)
            {
                NodesArg[0] = nodes;
                int nodesBefore = nodes.Count;
                if (GetNextWaypointsMethod.Invoke(agent, NodesArg) is List<GlobalPosition> next && next.Count > 0)
                {
                    waypoints.AddRange(next);
                    loaded = true;
                }
                if (nodes.Count >= nodesBefore)
                {
                    break;
                }
            }
            if (loaded)
            {
                TrimTaxiSpur(aircraft, waypoints, position);
            }
            if (waypoints.Count == 0)
            {
                return false;
            }

            TaxiScratch.Clear();
            int count = Math.Min(waypoints.Count, 6);
            for (int i = 0; i < count; i++)
            {
                GlobalPosition wp = waypoints[i];
                TaxiScratch.Add(new TaxiPoint(wp.x, wp.y, wp.z));
            }

            TaxiSteerResult res = TaxiSteering.Evaluate(
                new TaxiPoint(position.x, position.y, position.z),
                new TaxiPoint(forward.x, forward.y, forward.z),
                TaxiScratch);

            if (res.PopCount > 0)
            {
                int toRemove = Math.Min(res.PopCount, waypoints.Count);
                waypoints.RemoveRange(0, toRemove);
            }
            if (!res.Valid)
            {
                if (waypoints.Count == 0)
                {
                    result = SteeringInfo.None;
                    return true;
                }
                return false;
            }

            TaxiTurnAngles[aircraft.persistentID.Id] = (res.SteerAngleDeg, res.NextTurnAngleDeg);
            result = new SteeringInfo(new Vector3(res.SteerX, res.SteerY, res.SteerZ), res.NextTurnAngleDeg);
            return true;
        }

        /// <summary>Takes a turn back at a node out of the route ahead (<see cref="TaxiSteering.TrimSpur"/>); the aircraft itself is its first point.</summary>
        private static void TrimTaxiSpur(Aircraft aircraft, List<GlobalPosition> waypoints, GlobalPosition position)
        {
            TaxiScratch.Clear();
            TaxiScratch.Add(new TaxiPoint(position.x, position.y, position.z));
            for (int i = 0; i < waypoints.Count; i++)
            {
                TaxiScratch.Add(new TaxiPoint(waypoints[i].x, waypoints[i].y, waypoints[i].z));
            }
            int removed = TaxiSteering.TrimSpur(TaxiScratch);
            if (removed == 0)
            {
                return;
            }
            waypoints.Clear();
            for (int i = 1; i < TaxiScratch.Count; i++)
            {
                waypoints.Add(new GlobalPosition(TaxiScratch[i].X, TaxiScratch[i].Y, TaxiScratch[i].Z));
            }
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
            e.A = "taxi_spur";
            e.B = removed + " points at " + position.x.ToString("0") + "," + position.z.ToString("0");
            TraceLog.Emit(ref e, BotRegistry.Get(aircraft));
        }

        /// <summary>Clamps aircraft taxi speed gently before and during tight revetment curves so they stay on asphalt without nose-gear slams.</summary>
        public static void ClampTaxiCornerSpeed(Aircraft aircraft, ControlInputs inputs, bool takeoffQueued)
        {
            if (!AirfieldConfig.TaxiFixOn || aircraft == null || inputs == null)
            {
                return;
            }
            if (!TaxiTurnAngles.TryGetValue(aircraft.persistentID.Id, out var angles))
            {
                return;
            }
            float safe = TaxiSteering.SafeSpeed(angles.steerAngle, angles.nextTurn, takeoffQueued);
            if (aircraft.speed > safe)
            {
                inputs.throttle = 0.05f;
                float excess = aircraft.speed - safe;
                float brake = Mathf.Min(0.45f, excess * 0.18f);
                inputs.brake = Mathf.Clamp01(Mathf.Max(inputs.brake, brake));
            }
        }
    }
}
