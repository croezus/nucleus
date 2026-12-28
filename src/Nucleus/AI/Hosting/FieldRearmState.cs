using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.AI.Director;
using Nucleus.AI.Logistics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Patches;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Logistics;
using UnityEngine;

namespace Nucleus.AI.Hosting
{
    /// <summary>
    /// Lands a helicopter or a VTOL jet at the supply point <see cref="FieldRearm"/> chose, takes on supplies and takes off again (tracker #99).
    /// The vanilla landing states end with the crew leaving and the aircraft going back to the stock, so they are of no use here.
    /// A helicopter takes off through vanilla <c>AIHeloTakeoffState</c>, which works from any place; a jet is flown by
    /// <see cref="FieldJetControl"/>. A missile on the way in gives the aircraft back to its
    /// combat state, which defends and then comes back.
    /// </summary>
    internal sealed class FieldRearmState : PilotBaseState
    {
        private enum Phase : byte
        {
            Approach,
            Stand,
            /// <summary>Jets only: up, and up to the speed at which the wing carries.</summary>
            Lift,
        }

        private const float ApproachHeight = 45f;
        private const float GearMeters = 600f;
        private const float QueueMeters = 600f;
        private const float FollowTerrainMeters = 200f;
        private const float DownAlt = 0.3f;
        private const float DownSpeed = 1f;
        private const double DownSeconds = 2.0;
        private const double BounceSeconds = 1.5;
        private const double ApproachSeconds = 150.0;
        private const double JetApproachSeconds = 200.0;
        private const float SupplyRetrySeconds = 5f;
        private const float CheckSeconds = 0.5f;
        private const float DriftMeters = 40f;
        private const float ObstacleMeters = 400f;
        /// <summary>A jet that has not left the ground by then never will.</summary>
        private const double LiftSeconds = 25.0;

        /// <summary>A <c>Queue</c>: the compiler does not find that type in the game's own BCL, hence by reflection.</summary>
        private static readonly FieldInfo LandingQueue = AccessTools.Field(typeof(Airbase.VerticalLandingPoint), "landingQueue");

        private readonly BotState _bot;
        private Phase _phase;
        private double _enteredAt;
        private double _downSince;
        private double _touchedAt;
        private double _standSince;
        private double _suppliedAt;
        private float _hoverNearest;
        private float _nextCheckAt;
        private float _nextRearmAt;
        private float _fuelBefore;
        private float _costBefore;
        private bool _rearmed;
        private Airbase.VerticalLandingPoint _queuedAt;
        private FieldJetControl _jet;

        public FieldRearmState(BotState bot)
        {
            _bot = bot;
        }

        /// <summary>It stands on the ground or is about to: no flight, for the checks that look for crashes.</summary>
        public bool Low => _phase != Phase.Approach || (aircraft != null && aircraft.radarAlt < 30f);

        public override void EnterState(Pilot pilot)
        {
            this.pilot = pilot;
            aircraft = pilot.aircraft;
            controlInputs = aircraft.GetInputs();
            stateDisplayName = "field rearm: approach";
            _phase = Phase.Approach;
            _enteredAt = Time.timeSinceLevelLoad;
            _downSince = _enteredAt;
            _touchedAt = double.NegativeInfinity;
            _nextCheckAt = 0f;
            aircraft.SetFlightAssistToDefault();
            if (_bot.IsPlane)
            {
                _jet ??= new FieldJetControl();
                _jet.Begin(aircraft, controlInputs);
            }
        }

        public override void UpdateState(Pilot pilot)
        {
        }

        public override void LeaveState()
        {
            aircraft.GetControlsFilter().SetAutoHover(enabled: false);
            _jet?.End();
            LeaveQueue();
        }

        public override void FixedUpdateState(Pilot pilot)
        {
            try
            {
                if (_phase == Phase.Lift)
                {
                    FlyOut();
                }
                else if (_bot.Field.Point == null)
                {
                    Return();
                }
                else if (_phase == Phase.Approach)
                {
                    Approach();
                }
                else
                {
                    Stand();
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("FieldRearmState", e, aircraft);
                _bot.Field.Resupplies = FieldRearmPolicy.MaxResupplies; // the airbase from now on
                GiveUp("error", close: true);
            }
        }

        private void Approach()
        {
            double now = Time.timeSinceLevelLoad;
            FieldRearmBot f = _bot.Field;
            GlobalPosition site = f.Site;
            GlobalPosition self = aircraft.GlobalPosition();
            float distance = FieldRearm.FlatDistance(self, site);
            if (now >= _nextCheckAt)
            {
                _nextCheckAt = (float)now + CheckSeconds;
                DamageCheck.Tick(_bot, (float)now);
                FieldRearmPoints.Of(aircraft.NetworkHQ, (float)now); // keeps the enemies near the point up to date
                if (HeloBrainLoop.NearestIncomingMissile(aircraft, out _, out _) != null)
                {
                    Emit("abort", "missile", 0f);
                    Return(); // the point stays chosen
                    return;
                }
                string problem = ProblemOf(f, site, distance, now);
                if (problem != null)
                {
                    GiveUp(problem, close: problem != "damaged");
                    return;
                }
                if (distance < GearMeters && aircraft.gearState == LandingGear.GearState.LockedRetracted)
                {
                    aircraft.SetGear(deployed: true);
                }
                if (f.Pad != null && LandingQueue != null && _queuedAt == null && distance < QueueMeters)
                {
                    _queuedAt = f.Pad;
                    f.Pad.RegisterLanding(aircraft);
                }
            }
            if (aircraft.radarAlt < DownAlt)
            {
                _touchedAt = now;
            }
            if (now - _touchedAt < BounceSeconds)
            {
                // Hands off at the first touch, as vanilla: the hover is off this low, and the way to the point would lift it off again.
                HoldOnGround();
                if (aircraft.radarAlt >= DownAlt || aircraft.speed >= DownSpeed)
                {
                    _downSince = now;
                }
                else if (now - _downSince >= DownSeconds)
                {
                    if (distance > DriftMeters)
                    {
                        GiveUp("short", close: true);
                        return;
                    }
                    StartStanding(now);
                }
                return;
            }
            _downSince = now;
            if (_jet == null)
            {
                FlyHelicopter(site, distance);
            }
            else if (!_jet.FlyIn(site, f.Pad, distance))
            {
                GiveUp("fast", close: true);
            }
        }

        private void FlyHelicopter(GlobalPosition site, float distance)
        {
            HeloTransportSearchPatch.ManageHover(aircraft, site, distance, ref _hoverNearest, stay: true);
            Vector3 deckVelocity = _bot.Field.Pad != null ? _bot.Field.Pad.GetVelocity() : Vector3.zero;
            if (aircraft.IsAutoHoverEnabled())
            {
                Ship ship = _bot.Field.Point.Unit as Ship;
                Vector3 nose = ship != null ? ship.transform.forward : aircraft.transform.forward;
                aircraft.autopilot.Hover(site, HeloApproach.HoverHold(distance, aircraft.radarAlt, false,
                    HeloHoverHeightPatch.TerrainAbove(aircraft, site, distance)), nose);
                stateDisplayName = "field rearm: touching down";
                return;
            }
            aircraft.autopilot.AutoAim(site, ApproachHeight, Vector3.zero, deckVelocity, followTerrain: distance > FollowTerrainMeters);
        }

        /// <summary>Why the landing cannot go on; null = it can.</summary>
        private string ProblemOf(FieldRearmBot f, GlobalPosition site, float distance, double now)
        {
            FieldSupply s = f.Point;
            if (_bot.Brain.Damage.Rtb)
            {
                return "damaged";
            }
            if (!s.Alive || ((f.Need & FieldNeed.Ammo) != 0 && (s.Rearmer == null || s.Rearmer.Capacity <= 0f)))
            {
                return "gone";
            }
            if (!FieldRearmPoints.IsStill(s))
            {
                return "moving";
            }
            if (s.EnemyNear)
            {
                return "enemy";
            }
            if (f.Pad != null ? !f.Pad.IsAvailable() || f.Pad.IsOccupied(aircraft)
                : distance < ObstacleMeters && aircraft.radarAlt > 5f && !FieldRearmPoints.IsClear(site, aircraft))
            {
                return "blocked";
            }
            return now - _enteredAt > (_jet != null ? JetApproachSeconds : ApproachSeconds) ? "timeout" : null;
        }

        private void StartStanding(double now)
        {
            _phase = Phase.Stand;
            _standSince = now;
            _suppliedAt = now;
            _nextCheckAt = 0f;
            _nextRearmAt = 0f;
            _rearmed = false;
            _fuelBefore = aircraft.GetFuelLevel();
            FieldRearm.MissingAmmo(aircraft, out float kg, out _costBefore);
            stateDisplayName = "field rearm: loading";
            Emit("land", _bot.Field.Point.Name, kg);
        }

        private void Stand()
        {
            HoldOnGround();
            double now = Time.timeSinceLevelLoad;
            if (now < _nextCheckAt)
            {
                return;
            }
            _nextCheckAt = (float)now + CheckSeconds;
            FieldRearmBot f = _bot.Field;
            FieldRearmPoints.Of(aircraft.NetworkHQ, (float)now);
            FieldRearm.MissingAmmo(aircraft, out float kgBefore, out _);
            if ((f.Need & FieldNeed.Ammo) != 0 || kgBefore > 0f)
            {
                TryRearm((float)now, kgBefore);
            }
            FieldRearm.MissingAmmo(aircraft, out float kg, out _);
            float fuel = aircraft.GetFuelLevel();
            FieldNeed still = FieldNeed.None;
            if ((f.Need & FieldNeed.Ammo) != 0 && !_rearmed)
            {
                still |= FieldNeed.Ammo;
            }
            bool fuelled = fuel > _fuelBefore + 0.02f;
            if ((f.Need & FieldNeed.Fuel) != 0 && !fuelled)
            {
                still |= FieldNeed.Fuel;
            }
            bool danger = HeloBrainLoop.NearestIncomingMissile(aircraft, out _, out _) != null || f.Point.EnemyNear;
            if (!FieldRearmPolicy.ShouldLeave(still, now - _standSince, now - _suppliedAt, danger, out bool served))
            {
                return;
            }
            Finish(served, danger, kg, now);
        }

        /// <summary>Vanilla refuses a bot's own request (<c>Unit.RequestRearm</c>), not the supplier's part of it.</summary>
        private void TryRearm(float now, float kgBefore)
        {
            if (now < _nextRearmAt || _rearmed)
            {
                return;
            }
            _nextRearmAt = now + SupplyRetrySeconds;
            RearmMissionController control = aircraft.NetworkHQ.RearmMissionController;
            FieldRearm.MissingAmmo(aircraft, out _, out float cost);
            if (control == null || !DirectorEconomy.CanPayFieldRearm(aircraft, cost) || !control.TryGetRearmer(aircraft, out Rearmer rearmer))
            {
                return;
            }
            bool given = rearmer.ProcessRearmRequest(aircraft, out _);
            // Without a missing round it still fills up the countermeasures.
            if (given || kgBefore <= 0f)
            {
                _rearmed = true;
                _suppliedAt = now;
            }
        }

        private void Finish(bool served, bool danger, float kgLeft, double now)
        {
            FieldRearmBot f = _bot.Field;
            FieldRearm.MissingAmmo(aircraft, out _, out float costLeft);
            float paid = DirectorEconomy.ChargeFieldRearm(aircraft, Mathf.Max(0f, _costBefore - costLeft));
            f.Resupplies++;
            FieldRearm.Refreshed(_bot, (float)now);
            if (served)
            {
                Emit("served", f.Point.Name, kgLeft, paid, now - _standSince);
            }
            else
            {
                Emit("abort", danger ? "danger" : "no_supply", kgLeft, paid, now - _standSince);
                FieldRearmPoints.Close(f.Point, (float)now);
            }
            Emit("liftoff", f.Point.Name, kgLeft, 0f, now - _standSince);
            Release();
            Return();
        }

        private void FlyOut()
        {
            double now = Time.timeSinceLevelLoad;
            if (_jet.FlyOut(now))
            {
                pilot.SwitchState(pilot.AICombatState);
            }
            else if (_jet.Stuck(now, LiftSeconds))
            {
                Emit("abort", "no_liftoff", 0f);
                aircraft.StartEjectionSequence(); // as vanilla does with an aircraft that cannot take off
                pilot.SwitchState(pilot.parkedState);
            }
        }

        private void GiveUp(string reason, bool close)
        {
            FieldSupply point = _bot.Field.Point;
            if (point != null)
            {
                Emit("abort", reason, 0f);
                if (close)
                {
                    FieldRearmPoints.Close(point, Time.timeSinceLevelLoad);
                }
            }
            Release();
            Return();
        }

        private void Release()
        {
            _bot.Field.Point = null;
            _bot.Field.Pad = null;
        }

        /// <summary>Back to the combat state; from the ground by way of the take-off.</summary>
        private void Return()
        {
            if (_jet != null)
            {
                if (_jet.FliesOnWing)
                {
                    pilot.SwitchState(pilot.AICombatState);
                    return;
                }
                _phase = Phase.Lift;
                stateDisplayName = "field rearm: take-off";
                LeaveQueue();
                _jet.StartLift(Time.timeSinceLevelLoad);
                return;
            }
            pilot.SwitchState(aircraft.radarAlt < 5f ? (PilotBaseState)pilot.AIHeloTakeoffState : pilot.AIHeloCombatState);
        }

        /// <summary>As the vanilla landing: everything to zero, wheels braked.</summary>
        private void HoldOnGround()
        {
            _jet?.End();
            controlInputs.brake = 1f;
            controlInputs.throttle = 0f;
            controlInputs.pitch = 0f;
            controlInputs.yaw = 0f;
            controlInputs.roll = 0f;
            aircraft.FilterInputs();
        }

        /// <summary>Vanilla frees a deck only when the aircraft is gone; this one flies on, so it is taken out of the queue here.</summary>
        private void LeaveQueue()
        {
            Airbase.VerticalLandingPoint pad = _queuedAt;
            _queuedAt = null;
            if (pad == null || LandingQueue == null)
            {
                return;
            }
            var others = new List<Aircraft>();
            foreach (Aircraft a in (IEnumerable<Aircraft>)LandingQueue.GetValue(pad))
            {
                if (a != null && a != aircraft)
                {
                    others.Add(a);
                }
            }
            LandingQueue.SetValue(pad, Activator.CreateInstance(LandingQueue.FieldType, others));
        }

        private void Emit(string action, string detail, float missing, float cost = 0f, double seconds = 0.0)
        {
            TraceEvent e = FieldRearm.Event(_bot, action, action == "abort" ? _bot.Field.Point?.Name : detail, action == "abort" ? detail : null);
            e.F5 = missing;
            e.F8 = cost;
            e.F9 = (float)seconds;
            TraceLog.Emit(ref e, _bot);
        }
    }
}
