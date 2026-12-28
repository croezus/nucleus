using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.AI.Logistics;
using Nucleus.Core;
using Nucleus.AI.Terrain;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Dev;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Terrain;
using UnityEngine;

namespace Nucleus.AI.Hosting
{
    /// <summary>
    /// Lands a C-75 away from any airbase, on a field or a hilltop: front rockets (JAL) and reverse thrust stop it, it unloads and takes off on
    /// the rear rockets (JATO). Vanilla's AI never fires them, and its landing, taxi and take-off states all need an airbase.
    /// </summary>
    internal sealed class FieldStolState : PilotBaseState
    {
        private enum Phase : byte
        {
            Join,
            Turn,
            Final,
            Stop,
            Stand,
            Backup,
            Run,
            Climb,
            GoAround,
        }

        private const float FinalMeters = 6000f;
        private const float GateMeters = 9500f;
        private const float TurnMeters = 1300f;
        private const float GearMeters = 4000f;
        private const float DownAlt = 0.3f;
        private const float ShallowMeters = 500f;
        private const int MaxGoArounds = 2;
        private const float DoneAlt = 75f;
        private const double TelemetrySeconds = 0.25;

        private static readonly AccessTools.FieldRef<MountedJATO, Transform> ThrustOf =
            AccessTools.FieldRefAccess<MountedJATO, Transform>("thrustTransform");

        private readonly BotState _bot;
        private readonly StolOrder _order;
        /// <summary>The delivery it is for; null in test runs.</summary>
        private readonly LogisticsDirector.HeloTask _task;
        private double _freeAt;
        private Phase _phase;
        private double _phaseAt;
        private double _telemetryAt;
        private double _slowSince;
        private double _dropAt;
        private GlobalPosition _start;
        private GlobalPosition _touch;
        private Vector3 _dir;
        private Vector3 _side;
        private float _slope;
        private float _thin = 1f;
        private float _wheels;
        private float _approach;
        private float _pathBias;
        private bool _wheelsHit;
        private float _crossBias;
        private int _goArounds;
        private int _legs;
        private LandingGear[] _gear;
        private string[] _gearNames;
        private int _parts;
        private bool _hill;
        private bool _lit;
        private bool _noseDown;
        private double _noseDownAt;
        private float _noseWas = float.MaxValue;
        private float _litSpeed;
        private float _litAlpha;
        private bool _jato;
        private bool _down;
        private bool _reported;

        private FieldStolState(BotState bot, StolOrder order, LogisticsDirector.HeloTask task)
        {
            _task = task;
            _bot = bot;
            _order = order;
        }

        /// <summary>The landing takes over the pilot. False: no ground at the strip.</summary>
        public static bool Start(BotState bot, Pilot pilot, StolOrder order, LogisticsDirector.HeloTask task = null)
        {
            var state = new FieldStolState(bot, order, task);
            if (!state.Survey())
            {
                return false;
            }
            pilot.SwitchState(state);
            return true;
        }

        public static StolOrder OrderFor(LogisticsDirector.HeloTask task) => OrderFor(in task.Strip, "delivery " + task.NeedId);

        public static StolOrder OrderFor(in StolSite site, string name)
        {
            var o = new StolOrder { Name = name, X = (float)site.X, Z = (float)site.Z, Heading = site.Heading, Length = site.Length };
            o.Extra["hill"] = site.Hilltop ? 1f : 0f;
            return o;
        }

        /// <summary>Speed factor at this height above the sea (<see cref="StolProfile.SpeedFactor"/>).</summary>
        public static float ThinAir(float altitude)
        {
            return LevelInfo.airDensityChart.IsCreated
                ? StolProfile.SpeedFactor(LevelInfo.GetAirDensity(StolProfile.ReferenceAltitude), LevelInfo.GetAirDensity(altitude)) : 1f;
        }

        private bool Survey()
        {
            _dir = Quaternion.Euler(0f, _order.Heading, 0f) * Vector3.forward;
            _side = Quaternion.Euler(0f, 90f, 0f) * _dir;
            _hill = _order.Get("hill", 0f) > 0f;
            var end = new GlobalPosition(_order.X + _dir.x * _order.Length, 0f, _order.Z + _dir.z * _order.Length);
            _start = new GlobalPosition(_order.X, 0f, _order.Z);
            if (!Ground(ref _start) || !Ground(ref end))
            {
                return false;
            }
            _slope = (end.y - _start.y) / _order.Length;
            _thin = _order.Get("thin", 1f) > 0f ? ThinAir(_start.y) : 1f;
            float touch = _order.Get("touch", _hill ? StolProfile.HilltopTouchdownMeters : StolProfile.TouchdownMeters);
            _touch = OnStrip(touch);
            GlobalPosition ground = _touch;
            if (!_hill && Ground(ref ground))
            {
                _touch.y = ground.y; // a field may be up to 2 m off its straight line there
            }
            if (DevMode.StolRun)
            {
                LogObstacles();
            }
            return true;
        }

        /// <summary>Test runs: whatever stands above the glide path or on the strip, with its name (log).</summary>
        private void LogObstacles()
        {
            int found = 0;
            string last = null;
            for (int row = -1; row <= 1; row++)
            {
                var line = new System.Text.StringBuilder("Dev landing " + _order.Name + ": profile side " + row * 6 + ":");
                for (float along = -100f; along <= _order.Length + 500f; along += along < _order.Length + 20f ? 5f : 20f)
                {
                    var p = new GlobalPosition(_start.x + _dir.x * along + _side.x * row * 6f, 0f, _start.z + _dir.z * along + _side.z * row * 6f);
                    line.Append(' ').Append(along.ToString("0")).Append('=').Append(Ground(ref p) ? (p.y - _start.y).ToString("0.0") : "?");
                }
                ModLog.Always(line.ToString());
            }
            for (float along = -1500f; along < _order.Length + 600f && found < 12; along += 8f)
            {
                float line = along < 0f ? _start.y - along * StolProfile.GlideSlope
                    : _start.y + _slope * Mathf.Min(along, _order.Length) + Mathf.Max(0f, along - _order.Length) * StolProfile.GlideSlope;
                for (float side = -40f; side <= 40f; side += 8f)
                {
                    Vector3 at = new GlobalPosition(_start.x + _dir.x * along + _side.x * side, line, _start.z + _dir.z * along + _side.z * side).ToLocalPosition();
                    float allowed = Mathf.Abs(side) > 12f ? 3f : 1.5f;
                    if (!Physics.Linecast(at + Vector3.up * 400f, at + Vector3.up * allowed, out RaycastHit hit, PhysicsLayers.OnlySolid))
                    {
                        continue;
                    }
                    string name = hit.collider.name + " layer " + hit.collider.gameObject.layer;
                    if (name != last)
                    {
                        found++;
                        ModLog.Always("Dev landing " + _order.Name + ": " + name + " at along " + along.ToString("0") + " side " + side.ToString("0") + ", "
                            + (hit.point.y - at.y).ToString("0.0") + " m above the path");
                    }
                    last = name;
                }
            }
        }

        private static bool Ground(ref GlobalPosition p)
        {
            Vector3 local = p.ToLocalPosition();
            if (!Physics.Linecast(local + Vector3.up * 3000f, local - Vector3.up * 100f, out RaycastHit hit, PhysicsLayers.StaticsMask))
            {
                return false;
            }
            p = hit.point.ToGlobalPosition();
            return true;
        }

        private GlobalPosition OnStrip(float along)
        {
            return new GlobalPosition(_start.x + _dir.x * along, _start.y + _slope * along, _start.z + _dir.z * along);
        }

        public override void EnterState(Pilot pilot)
        {
            this.pilot = pilot;
            aircraft = pilot.aircraft;
            controlInputs = aircraft.GetInputs();
            pilot.flightInfo.HasTakenOff = true;
            aircraft.SetFlightAssist(enabled: true);
            _wheels = aircraft.definition.spawnOffset.y;
            _legs = Legs();
            _parts = Parts();
            Go(Phase.Join, "field landing: joining");
            Emit("site");
        }

        public override void UpdateState(Pilot pilot)
        {
        }

        public override void LeaveState()
        {
            controlInputs.customAxis1 = 1f;
            controlInputs.brake = 0f;
            if (_bot != null)
            {
                TransportDefence.Release(_bot, aircraft);
            }
        }

        public override void FixedUpdateState(Pilot pilot)
        {
            try
            {
                Step();
            }
            catch (Exception e)
            {
                PatchGuard.Report("FieldStolState", e, aircraft);
                Abort("error");
            }
        }

        private void Go(Phase phase, string name)
        {
            _phase = phase;
            _phaseAt = Time.timeSinceLevelLoad;
            stateDisplayName = name;
        }

        private double Now => Time.timeSinceLevelLoad;

        private void Step()
        {
            GlobalPosition self = aircraft.GlobalPosition();
            Vector3 from = self - _start;
            from.y = 0f;
            float along = Vector3.Dot(from, _dir);
            float cross = Vector3.Dot(from, _side);
            float height = self.y - _wheels - (_start.y + _slope * Mathf.Clamp(along, 0f, _order.Length));
            float mass = aircraft.GetMass();
            _approach = StolProfile.ApproachSpeed(mass, aircraft.definition.aircraftInfo.maxWeight, aircraft.GetAircraftParameters().landingSpeed)
                * _order.Get("v", _hill ? StolProfile.HilltopSpeedShare : StolProfile.FieldSpeedShare) * _thin;
            CheckLegs();
            UrgeParked();
            if (_bot != null)
            {
                TransportDefence.TickCountermeasures(_bot, aircraft, (float)Now);
            }
            if (DevMode.StolRun && _phase != Phase.Stand && Now >= _telemetryAt)
            {
                _telemetryAt = Now + (_phase >= Phase.Final && along > -1500f ? TelemetrySeconds : 2.0);
                Emit("fly");
            }
            switch (_phase)
            {
                case Phase.Join:
                case Phase.Turn:
                    Join(self, along, cross);
                    break;
                case Phase.Final:
                    Final(self, along, cross, height);
                    break;
                case Phase.Stop:
                    Stop(self, along);
                    break;
                case Phase.Stand:
                    Stand();
                    break;
                case Phase.Backup:
                    Backup(self, along);
                    break;
                case Phase.Run:
                    Run(self, along, height, mass);
                    break;
                case Phase.Climb:
                    Climb(self);
                    break;
                case Phase.GoAround:
                    Climb(self);
                    break;
            }
        }

        // ------------------------------------------------------------------ the way in

        private void Join(GlobalPosition self, float along, float cross)
        {
            AircraftParameters p = aircraft.GetAircraftParameters();
            float left = -along;
            if (_task != null && Now >= _freeAt)
            {
                _freeAt = Now + 5.0;
                if (!FieldStrips.IsFree(aircraft.NetworkHQ, _task.Strip, aircraft))
                {
                    Abort("blocked");
                    return;
                }
            }
            if (_bot != null && TransportDefence.TrySteerEvade(_bot, aircraft, isHelo: false, out GlobalPosition evade, out float evadeAlt))
            {
                evade.y = Mathf.Max(TerrainMap.GroundAt(evade.x, evade.z), self.y - aircraft.radarAlt) + evadeAlt;
                Speed(p.maxSpeed);
                aircraft.autopilot.AutoAim(evade, false, false, false, 1.1f, 135f, true, 100f, Vector3.zero);
                Go(Phase.Join, "field landing: evading");
                return;
            }
            Vector3 v = aircraft.rb.linearVelocity;
            v.y = 0f;
            float off = Vector3.Angle(v, _dir);
            float over = self.y - _wheels - _touch.y - PathAt(left);
            if (left > 2500f && left < FinalMeters + 3000f && Mathf.Abs(cross) < 0.05f * left && off < 12f && over > -40f && over < 100f)
            {
                _pathBias = 0f;
                _wheelsHit = false;
                _crossBias = 0f;
                Go(Phase.Final, "field landing: final");
                return;
            }
            // From behind straight to the start of the long final, from ahead past it on one side, with room for the half turn.
            GlobalPosition gate;
            if (_phase == Phase.Join)
            {
                bool ahead = left < GateMeters - 1000f;
                float side = !ahead ? 0f : Mathf.Sign(cross) * TurnMeters * 2f;
                gate = OnPath(GateMeters + (ahead ? 1500f : 0f)) + _side * side;
                Vector3 to = gate - self;
                to.y = 0f;
                if (to.magnitude < 1200f || (!ahead && Mathf.Abs(cross) < 1500f && off < 60f))
                {
                    Go(Phase.Turn, "field landing: turning to final");
                }
            }
            else
            {
                if (left < 2500f)
                {
                    Go(Phase.GoAround, "field landing: going around");
                    _slowSince = Now;
                    return;
                }
                // Onto the centre line first, along it afterwards.
                gate = OnPath(Mathf.Max(1000f, left - Mathf.Max(1200f, Mathf.Abs(cross))));
                // The autopilot points the nose, not the path: without this it settles 60 m low and never gets to the final.
                gate.y += Mathf.Clamp(-2f * over, -150f, 150f);
            }
            if (_phase == Phase.Join)
            {
                // Terrain following looks further ahead than the floor below, and goes around what it cannot climb.
                float hold = Mathf.Clamp(gate.y - Mathf.Max(0f, TerrainMap.GroundAt(self.x, self.z)), 180f, 600f);
                Speed(p.cornerSpeed * 0.8f);
                aircraft.autopilot.AutoAim(gate, false, false, false, 0.9f, 135f, true, hold, Vector3.zero);
                return;
            }
            float wanted = Mathf.Max(gate.y, FloorAhead(self));
            Vector3 way = gate - self;
            way.y = 0f;
            gate = self + Vector3.ClampMagnitude(way, 2000f);
            gate.y = Mathf.Clamp(wanted, self.y - 200f, self.y + 400f);
            Speed(_approach + 25f);
            aircraft.autopilot.AutoAim(gate, false, false, false, 1.1f, 60f, false, 0f, Vector3.zero);
        }

        /// <summary>Lowest altitude over the terrain of the next 20 s; the autopilot looks at the ground only with terrain following.</summary>
        private float FloorAhead(GlobalPosition self)
        {
            TerrainGrid grid = TerrainMap.Grid;
            Vector3 v = aircraft.rb.linearVelocity;
            GlobalPosition ahead = self + new Vector3(v.x, 0f, v.z) * 20f;
            return grid == null ? float.MinValue : grid.SegmentMaxHeight(self.x, self.z, ahead.x, ahead.z) + 90f;
        }

        private void Speed(float wanted)
        {
            float over = aircraft.speed - wanted;
            controlInputs.throttle = 0.5f - over * 0.1f;
            controlInputs.customAxis1 = 1f - over * 0.1f;
            controlInputs.throttle = over > 10f ? 1f : Mathf.Clamp01(controlInputs.throttle);
            controlInputs.customAxis1 = Mathf.Clamp01(controlInputs.customAxis1);
            controlInputs.brake = 0f;
        }

        private GlobalPosition OnPath(float left) => _touch - _dir * left + Vector3.up * (PathAt(left) + _wheels);

        private void Final(GlobalPosition self, float along, float cross, float height)
        {
            Vector3 v = aircraft.rb.linearVelocity;
            Vector3 to = _touch - self;
            float left = Vector3.Dot(to, _dir);
            float overTouch = self.y - _wheels - _touch.y;
            if (left < GearMeters && aircraft.gearState == LandingGear.GearState.LockedRetracted)
            {
                aircraft.SetGear(deployed: true);
            }
            if (!_lit)
            {
                string why = Unstable(left, cross, overTouch);
                if (why != null)
                {
                    GoAround(why);
                    return;
                }
            }
            _wheelsHit |= _lit && Blend > 0f && WheelsDown(); // a bounce on the edge counts
            // With the nose up the main wheels roll while the radar altitude stays at 0.5 to 0.7 m: 3 s without brakes.
            if ((aircraft.radarAlt < DownAlt && (along > -10f || _lit)) || (_wheelsHit && along > 0f))
            {
                Land();
                return;
            }
            float speed = Mathf.Max(20f, aircraft.speed);
            float ahead = 200f + 0.2f * Mathf.Max(0f, left);
            float path = StolProfile.GlideSlope;
            float flare = _order.Get("flare", 8f);
            float wantedSink;
            // The flare always sinks. Before a hilltop the height is that over the strip, still hundreds of metres ahead: stay on the path until the rockets burn.
            bool early = _hill && !_lit && Blend > 0f;
            if (!early && Mathf.Min(height, aircraft.radarAlt) < flare)
            {
                wantedSink = StolProfile.FlareSink(Mathf.Min(height, aircraft.radarAlt), speed, _order.Get("rate", 0.5f), _order.Get("sink", _lit ? 2.2f : 1.8f));
            }
            else
            {
                // Level before the rockets: they take the lift away, and what it sinks by then comes on top.
                float shallow = _order.Get("path", _hill ? 0.015f : StolProfile.GlideSlope);
                path = StolProfile.PathSlope(left, shallow, ShallowMeters, Blend);
                float error = overTouch - PathAt(left);
                _pathBias = Mathf.Clamp(_pathBias + error * 0.02f * Time.fixedDeltaTime, -1.5f, 1.5f);
                wantedSink = Mathf.Clamp(-path * speed - error * 0.25f - _pathBias, -8f, 3f);
            }
            _crossBias = Mathf.Clamp(_crossBias + cross * 0.05f * Time.fixedDeltaTime, -10f, 10f);
            GlobalPosition aim = self + _dir * ahead - _side * (cross + _crossBias);
            aim.y = self.y + wantedSink / speed * ahead;
            // The nose lags behind the velocity: ask for the difference as well.
            aim.y += (wantedSink - v.y) * _order.Get("lead", 0.6f) / speed * ahead;

            float lightAt = speed * (StolProfile.IgnitionDelay + _order.Get("ign", 0.3f)) + _order.Get("ignm", _hill ? 75f : 0f) * _thin * _thin;
            float toDown = _hill ? left : Mathf.Max(0f, Mathf.Min(height, aircraft.radarAlt)) / Mathf.Max(0.8f, -v.y) * speed;
            if (!_lit && toDown < lightAt && along > -400f)
            {
                _lit = FireRockets(aircraft, braking: true);
                Emit(_lit ? "ignite" : "no_rockets");
                if (!_lit && _order.Length < 800f)
                {
                    GoAround("no_rockets");
                    return;
                }
                _lit = true;
                _litSpeed = speed;
                _litAlpha = -Mathf.DeltaAngle(0f, aircraft.transform.eulerAngles.x) - Mathf.Asin(Mathf.Clamp(v.y / speed, -1f, 1f)) * Mathf.Rad2Deg;
            }
            if (_lit)
            {
                controlInputs.throttle = _order.Get("airthr", 1f);
                controlInputs.customAxis1 = _order.Get("airrev", 0f);
            }
            else
            {
                Speed(_approach + 0.015f * Mathf.Max(0f, left - 500f));
            }
            if (_lit && _order.Get("nose", 1f) > 0f)
            {
                // The velocity follows the nose too late while the rockets take the speed away: point the nose itself.
                float pitch = StolProfile.BurnPitch(wantedSink, v.y, speed - _order.Get("pred", _hill ? 0.6f : 0f) * StolProfile.RocketThrust / aircraft.GetMass(), _litSpeed, _litAlpha, _order.Get("gain", 1f));
                pitch = Mathf.Clamp(pitch, _order.Get("minpitch", 4f), _order.Get("maxpitch", _hill ? 13f : 12f));
                float nose = -Mathf.DeltaAngle(0f, aircraft.transform.eulerAngles.x);
                // The autopilot answers a small error with little stick, and there are only two seconds.
                pitch = Mathf.Clamp(nose + (pitch - nose) * _order.Get("amp", 5f), -40f, 40f);
                aim.y = self.y + Mathf.Tan(pitch * Mathf.Deg2Rad) * ahead;
                aircraft.autopilot.AutoAim(aim, false, true, true, 1.01f, 20f, false, 0f, Vector3.zero);
                return;
            }
            aircraft.autopilot.AutoAim(aim, true, true, left < 400f, 1.01f, left < 600f ? 20f : 45f, false, 0f, Vector3.zero);
        }

        /// <summary>Metres over which it rounds out. A sudden change is flown too late: 3 to 6 m low or high at the ignition.</summary>
        private float Blend => _order.Get("round", 0f);

        /// <summary>Height above the touchdown point it should have <paramref name="left"/> metres before it.</summary>
        private float PathAt(float left)
        {
            float shallow = _order.Get("path", _hill ? 0.015f : StolProfile.GlideSlope);
            return StolProfile.PathHeight(left, shallow, ShallowMeters, Blend)
                + _order.Get("up", _hill ? 3f : 0f);
        }

        private string Unstable(float left, float cross, float overTouch)
        {
            if (AI.Brain.HeloBrainLoop.NearestIncomingMissile(aircraft, out _, out _) != null)
            {
                return "missile";
            }
            if (left > 1200f)
            {
                return null;
            }
            if (left < -0.4f * _order.Length)
            {
                return "long";
            }
            float high = overTouch - PathAt(left);
            if (Mathf.Abs(cross) > (left < 400f ? 15f : 30f))
            {
                return "off_line";
            }
            if (high > 20f || high < (left < 600f ? -10f : -20f))
            {
                return high > 0f ? "high" : "low";
            }
            if (left < 500f && aircraft.speed > _approach + 12f)
            {
                return "fast";
            }
            return null;
        }

        private void GoAround(string why)
        {
            _goArounds++;
            Emit("go_around", why);
            if (_goArounds > MaxGoArounds)
            {
                Abort(why);
                return;
            }
            Go(Phase.GoAround, "field landing: going around");
            _slowSince = Now;
        }

        // ------------------------------------------------------------------ on the ground

        private void Land()
        {
            _down = true;
            _legs = Math.Max(_legs, Legs()); // 0 when the state started before the gear was there
            Emit("touchdown");
            if (!_lit)
            {
                _lit = true;
                Emit(FireRockets(aircraft, braking: true) ? "ignite" : "no_rockets");
            }
            Go(Phase.Stop, "field landing: braking");
            _slowSince = Now;
        }

        private void Stop(GlobalPosition self, float along)
        {
            float speed = Vector3.Dot(aircraft.rb.linearVelocity, _dir);
            controlInputs.brake = Mathf.Clamp01((float)(Now - _phaseAt) * _order.Get("brake", 2f));
            float nose = -Mathf.DeltaAngle(0f, aircraft.transform.eulerAngles.x);
            // Down = it no longer falls: at 1 degree the wheel is still in the air, and full brakes then break the leg.
            if (!_noseDown && ((nose < 1.5f && nose >= _noseWas) || speed < 20f))
            {
                _noseDown = true;
                _noseDownAt = Now;
            }
            _noseWas = nose;
            if (_noseDown && Now - _noseDownAt < _order.Get("settle", 0f))
            {
                controlInputs.brake = Mathf.Min(controlInputs.brake, 0.5f); // the leg is still springing back
            }
            float ease = _order.Get("ease", 0f);
            if (ease > 0f && !_noseDown && nose < ease)
            {
                controlInputs.brake = 0f; // under full brakes the nose slams down and its leg breaks
            }
            bool reverse = speed > _order.Get("rev", 12f);
            controlInputs.throttle = reverse ? 1f : 0f;
            controlInputs.customAxis1 = reverse ? 0f : 1f;
            RollOn(self);
            if (speed > 10f && _order.Get("stick", 0f) != 0f)
            {
                controlInputs.pitch = _order.Get("stick", 0f); // straight to the elevator, past the autopilot and the filter
            }
            if (Mathf.Abs(speed) > 1f || aircraft.speed > 1.5f)
            {
                _slowSince = Now;
            }
            else if (Now - _slowSince > 1.5)
            {
                Emit("stop", along > _order.Length ? "overrun" : along < 0f ? "short" : null);
                // Back before the ramp opens: afterwards the vehicles stand behind it.
                if (_order.Get("go", 1f) > 0f && _order.Length - along < RunNeed() && along > BackLimit + 20f)
                {
                    Go(Phase.Backup, "field landing: rolling back");
                    _slowSince = Now;
                    return;
                }
                OpenRamp();
            }
        }

        /// <summary>A hilltop is too short for any run: all of it.</summary>
        private float RunNeed() => _hill ? _order.Length : StolProfile.RunMeters(aircraft.GetMass(), 60f);

        /// <summary>How near the start of the strip it rolls back; the edge of a hilltop is round.</summary>
        private float BackLimit => _order.Get("back", 20f);

        private void OpenRamp()
        {
            Go(Phase.Stand, "field landing: unloading");
            _dropAt = Now;
        }

        private int _parked;
        private int _dropped;
        private readonly List<(GroundVehicle vehicle, GlobalPosition spot)> _leaving = new List<(GroundVehicle, GlobalPosition)>();
        private double _urgeAt;

        /// <summary>
        /// An ordered landing with the keys parkx, parkz (first spot) and parkdx, parkdz (step to the next): the vehicle that just left the ramp
        /// clears the strip for the next plane and holds there.
        /// </summary>
        internal static void Park(Aircraft from, GroundVehicle vehicle)
        {
            if (from.pilots == null || from.pilots.Length == 0 || !(from.pilots[0].currentState is FieldStolState s) || s._task != null
                || !s._order.Extra.TryGetValue("parkx", out float x) || !s._order.Extra.TryGetValue("parkz", out float z))
            {
                return;
            }
            var spot = new GlobalPosition(x + s._parked * s._order.Get("parkdx", 0f), 0f, z + s._parked * s._order.Get("parkdz", 0f));
            if (Ground(ref spot))
            {
                s._parked++;
                s._leaving.Add((vehicle, spot));
                LogisticsDirector.DriveStraight(vehicle, spot);
            }
        }

        /// <summary>A vehicle stops while the aircraft stands in its way and often stays there afterwards, in the approach of the next plane: order it again.</summary>
        private void UrgeParked()
        {
            if (_leaving.Count == 0 || Now < _urgeAt)
            {
                return;
            }
            _urgeAt = Now + 3.0;
            for (int i = _leaving.Count - 1; i >= 0; i--)
            {
                (GroundVehicle vehicle, GlobalPosition spot) = _leaving[i];
                Vector3 to = vehicle != null && !vehicle.disabled ? spot - vehicle.GlobalPosition() : Vector3.zero;
                to.y = 0f;
                if (to.magnitude < 12f)
                {
                    _leaving.RemoveAt(i);
                }
                else if (vehicle.speed < 0.5f)
                {
                    LogisticsDirector.DriveStraight(vehicle, spot);
                }
            }
        }

        private void RollOn(GlobalPosition self)
        {
            Vector3 from = self - _start;
            GlobalPosition aim = _phase == Phase.Run && _order.Get("swing", 0f) != 0f
                ? self + RunDir * 100f
                : self + _dir * 100f - _side * Mathf.Clamp(Vector3.Dot(from, _side), -30f, 30f);
            if (_phase == Phase.Stop && aircraft.speed > 15f)
            {
                aim += Vector3.up * _order.Get("hold", 0f); // the rockets and the brakes throw the nose down
            }
            aircraft.autopilot.AutoAim(aim, false, true, true, 1.01f, 5f, false, 0f, Vector3.zero);
        }

        private void Stand()
        {
            controlInputs.brake = 1f;
            controlInputs.throttle = 0f;
            controlInputs.customAxis1 = 1f;
            controlInputs.pitch = 0f;
            controlInputs.yaw = 0f;
            controlInputs.roll = 0f;
            aircraft.FilterInputs();
            if (_order.Get("go", 1f) <= 0f)
            {
                if (Now - _phaseAt > 5.0)
                {
                    Report();
                }
                return;
            }
            if (Unload())
            {
                return;
            }
            Emit("unload");
            if (_task != null)
            {
                LogisticsDirector.OnStripUnloaded(aircraft, _task);
            }
            Go(Phase.Run, "field landing: take-off");
        }

        /// <summary>True while something is left aboard or the last vehicle is still behind the ramp.</summary>
        private bool Unload()
        {
            UnitCargo next = null;
            for (int i = 0; next == null && i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null || ws.WeaponInfo == null || !ws.WeaponInfo.cargo || ws.Ammo <= 0)
                {
                    continue;
                }
                for (int w = 0; next == null && w < ws.Weapons.Count; w++)
                {
                    next = ws.Weapons[w] is UnitCargo uc && uc.GetAmmoLoaded() > 0 ? uc : null;
                }
            }
            if (next == null)
            {
                return Now - _dropAt < 8.0;
            }
            if (Now - _dropAt > (_dropped > 0 ? _order.Get("gap", 6f) : 6f)) // side by side behind the ramp two vehicles block each other
            {
                _dropAt = Now;
                _dropped++;
                next.ServerCargoDrop();
                if (_task != null)
                {
                    LogisticsDirector.OnStripDrop(_task);
                }
            }
            return true;
        }

        // ------------------------------------------------------------------ the way out

        /// <summary>Rolls back on reverse thrust until the strip ahead is long enough.</summary>
        private void Backup(GlobalPosition self, float along)
        {
            float speed = Vector3.Dot(aircraft.rb.linearVelocity, aircraft.transform.forward);
            if (speed < -1f)
            {
                _slowSince = Now;
            }
            // Broken legs may hold it: then from where it stands.
            bool enough = _order.Length - along >= RunNeed() || along < BackLimit + speed * speed * 0.3f || Now - _phaseAt > 90.0 || Now - _slowSince > 15.0;
            if (enough)
            {
                controlInputs.throttle = 0f;
                controlInputs.customAxis1 = 1f;
                controlInputs.brake = 1f;
                aircraft.FilterInputs();
                if (aircraft.speed < 0.5f)
                {
                    OpenRamp();
                }
                return;
            }
            controlInputs.brake = speed < -6f ? 0.5f : 0f;
            controlInputs.customAxis1 = 0f;
            controlInputs.throttle = Mathf.Clamp01(0.4f + (speed + 5f) * 0.1f);
            controlInputs.pitch = 0f;
            controlInputs.roll = 0f;
            // Backwards it wanders up to 30 m off the line. Nose towards the side it stands on, so that it rolls back to the line; the wheel works the other way round.
            Vector3 nose = aircraft.transform.forward;
            nose.y = 0f;
            float off = Vector3.SignedAngle(_dir, nose, Vector3.up);
            float want = Mathf.Clamp(Vector3.Dot(self - _start, _side) * 1.5f, -12f, 12f);
            controlInputs.yaw = speed < -0.5f ? Mathf.Clamp((off - want) * 0.05f * _order.Get("bsteer", 0f), -1f, 1f) : 0f;
            aircraft.FilterInputs();
        }

        private void Run(GlobalPosition self, float along, float height, float mass)
        {
            controlInputs.throttle = 1f;
            controlInputs.customAxis1 = 1f;
            double t = Now - _phaseAt;
            float spoolSeconds = _order.Get("spool", 4f);
            bool spool = t < spoolSeconds;
            float lift = Mathf.Sqrt(mass / aircraft.definition.aircraftInfo.maxWeight) * _order.Get("vr", 75f) * _thin;
            controlInputs.brake = spool ? 1f : 0f;
            // Late: the engines alone cover less ground while it is slow (the same impulse, a shorter run).
            // On a hilltop and with a broken leg there is no such run: at once.
            float light = _hill || _legs < _gear.Length ? 0f : lift - StolProfile.RocketSpeedGain(mass) * _order.Get("jshare", 0.9f);
            if (!_jato && (t > spoolSeconds - StolProfile.IgnitionDelay && aircraft.speed + 2f >= light))
            {
                _jato = true;
                Emit("jato", FireRockets(aircraft, braking: false) ? null : "no_rockets");
            }
            // Past the edge of a hilltop the nose stays up: following the slope down only gains speed towards the ground.
            bool edge = _hill && along > _order.Length - 15f;
            if (aircraft.speed < lift && aircraft.radarAlt < 2f && !edge)
            {
                RollOn(self);
                if (t > 30.0 && aircraft.speed < 5f)
                {
                    Abort("stuck");
                }
                return;
            }
            Up(self, edge ? _order.Get("rise", 50f) : 50f);
            if (t > 40.0 && aircraft.speed < 5f)
            {
                Abort("stuck");
                return;
            }
            if (aircraft.radarAlt > 3f)
            {
                Emit("liftoff");
                Go(Phase.Climb, "field landing: climbing out");
            }
        }

        /// <summary>The take-off run may leave the strip's line by some degrees, to clear a ridge that goes on behind the edge.</summary>
        private Vector3 RunDir => Quaternion.Euler(0f, _order.Get("swing", 0f), 0f) * _dir;

        private void Up(GlobalPosition self, float rise)
        {
            Vector3 way = _phase == Phase.Run ? RunDir : aircraft.rb.linearVelocity;
            float leave = _order.Get("leave", 0f);
            if (leave != 0f && _phase == Phase.Climb)
            {
                way = Quaternion.Euler(0f, leave, 0f) * _dir; // away from the ridge the strip lies on
            }
            way.y = 0f;
            aircraft.autopilot.AutoAim(self + way.normalized * 300f + Vector3.up * rise, true, false, aircraft.radarAlt < 3f, 0.95f, 30f, false, 0f,
                Vector3.zero);
        }

        private void Climb(GlobalPosition self)
        {
            controlInputs.throttle = 1f;
            controlInputs.customAxis1 = 1f;
            controlInputs.brake = 0f;
            if (aircraft.speed > 5f)
            {
                _slowSince = Now;
            }
            else if (Now - _slowSince > 10.0)
            {
                _down = true; // it went into the ground on the way up
                Abort("stuck");
                return;
            }
            Up(self, aircraft.speed < _approach ? _order.Get("rise", _hill ? 50f : 15f) : 45f);
            if (aircraft.radarAlt > 15f && aircraft.gearState == LandingGear.GearState.LockedExtended)
            {
                aircraft.SetGear(deployed: false);
            }
            if (aircraft.radarAlt < DoneAlt || aircraft.speed < _approach * 1.1f)
            {
                return;
            }
            if (_phase == Phase.GoAround)
            {
                if (aircraft.radarAlt > 200f)
                {
                    Go(Phase.Join, "field landing: joining");
                }
                return;
            }
            Emit("away");
            Report();
            pilot.SwitchState(pilot.AICombatState);
        }

        private void Abort(string why)
        {
            Emit("abort", why);
            Report();
            if (_task != null)
            {
                LogisticsDirector.OnStripFailed(aircraft, _task, why);
            }
            if (_down)
            {
                aircraft.StartEjectionSequence(); // as vanilla does with an aircraft that cannot take off
                pilot.SwitchState(pilot.parkedState);
                return;
            }
            pilot.SwitchState(_task != null ? (PilotBaseState)pilot.AILandingState : pilot.AICombatState);
        }

        private void Report()
        {
            if (!_reported)
            {
                _reported = true;
                DevMode.StolDone();
            }
        }

        // ------------------------------------------------------------------ rockets, gear, trace

        /// <summary>
        /// Lights the front (JAL) or rear (JATO) rockets, as <c>WeaponManager.Fire</c> does; all of one mount burn together, once. Server only.
        /// </summary>
        internal static bool FireRockets(Aircraft aircraft, bool braking)
        {
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation ws = aircraft.weaponStations[i];
                if (ws == null || ws.WeaponInfo == null || !ws.WeaponInfo.jato || ws.Ammo <= 0 || ws.Weapons.Count == 0
                    || !(ws.Weapons[0] is MountedJATO rocket) || ThrustOf == null || ThrustOf(rocket) == null
                    || Vector3.Dot(ThrustOf(rocket).forward, aircraft.transform.forward) < 0f != braking)
                {
                    continue;
                }
                if (ws.SafetyIsOn(aircraft))
                {
                    ModLog.Warn(Subsystem.Logistics, "Rockets held by the weapon safety.");
                    return false;
                }
                ws.Fire(aircraft, null);
                ws.AccountAmmo();
                ws.Updated();
                return true;
            }
            return false;
        }

        /// <summary>A broken leg is destroyed. The legs are looked up once: later the hierarchy no longer holds them.</summary>
        private int Legs()
        {
            if (_gear == null || _gear.Length == 0) // empty while the aircraft is still being set up
            {
                _gear = aircraft.GetComponentsInChildren<LandingGear>();
                _gearNames = Array.ConvertAll(_gear, g => g.name);
            }
            int n = 0;
            for (int i = 0; i < _gear.Length; i++)
            {
                n += _gear[i] != null ? 1 : 0;
            }
            return n;
        }

        /// <summary>Two wheels carry weight.</summary>
        private bool WheelsDown()
        {
            Legs();
            int n = 0;
            for (int i = 0; i < _gear.Length; i++)
            {
                n += _gear[i] != null && _gear[i].WeightOnWheel(0.1f) ? 1 : 0;
            }
            return n >= 2;
        }

        private int Parts()
        {
            int n = 0;
            foreach (UnitPart part in aircraft.GetAllParts())
            {
                n += part != null && !part.IsDetached() ? 1 : 0;
            }
            return n;
        }

        private double _legsAt;

        private void CheckLegs()
        {
            if (!_down || Now < _legsAt)
            {
                return;
            }
            _legsAt = Now + 0.5;
            int legs = Legs();
            if (legs < _legs)
            {
                _legs = legs;
                Emit("gear", "broken:" + string.Join("+", _gearNames.Where((_, i) => _gear[i] == null)));
            }
        }

        private void Emit(string action, string reason = null)
        {
            GlobalPosition self = aircraft.GlobalPosition();
            Vector3 from = self - _start;
            float along = Vector3.Dot(from, _dir);
            Vector3 angles = aircraft.transform.eulerAngles;
            var e = TraceEvent.Of(Subsystem.Logistics, TraceKind.Stol);
            e.A = action;
            e.B = PhaseNames[(int)_phase];
            e.C = reason;
            e.I0 = _goArounds;
            e.I1 = _legs;
            e.I2 = _hill ? 1 : 0;
            e.F0 = _start.x;
            e.F1 = _start.z;
            e.F2 = _order.Length;
            e.F3 = aircraft.GetMass();
            e.F4 = aircraft.speed;
            e.F5 = aircraft.rb.linearVelocity.y;
            e.F6 = along;
            e.F7 = Vector3.Dot(from, _side);
            e.F8 = self.y - _wheels - (_start.y + _slope * Mathf.Clamp(along, 0f, _order.Length));
            e.F9 = -Mathf.DeltaAngle(0f, angles.x);
            e.F10 = Mathf.DeltaAngle(0f, angles.z);
            e.F11 = (float)(Now - _phaseAt);
            e.F12 = controlInputs.throttle;
            e.F13 = controlInputs.customAxis1;
            e.F14 = aircraft.radarAlt;
            e.F15 = action == "fly" ? float.NaN : Parts() - _parts;
            e.F16 = _order.Heading;
            TraceLog.Emit(ref e, _bot);
        }

        private static readonly string[] PhaseNames = Enum.GetNames(typeof(Phase));
    }
}
