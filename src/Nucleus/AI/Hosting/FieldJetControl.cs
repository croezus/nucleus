using Nucleus.AI.Logistics;
using Nucleus.AI.Terrain;
using Nucleus.Patches;
using Nucleus.Pure.Logistics;
using UnityEngine;

namespace Nucleus.AI.Hosting
{
    /// <summary>
    /// Flies a VTOL jet onto a supply point and up again for <see cref="FieldRearmState"/> (tracker #99). The hover is the game's own
    /// (auto-hover and <c>Autopilot.Hover</c>, as in vanilla's vertical landing); a vertical take-off does not exist in vanilla's AI:
    /// nozzles down on the ground, full throttle, 30 m of hover climb, then the nozzles turn back as the wing takes over.
    /// </summary>
    internal sealed class FieldJetControl
    {
        private enum Lift : byte
        {
            Ground,
            Hover,
            Accelerate,
        }

        private const float SinkPerSecond = 2.5f;
        private const float LowestHold = -4f;
        private const float OverSiteMeters = 5f;
        private const float OverSiteSpeed = 2.5f;
        private const float GroundClearance = 40f;
        private const float TerrainMeters = 400f;
        private const double NozzleSeconds = 3.0;
        private const float AirborneMeters = 2.5f;
        private const float ClimbMeters = 32f;
        private const float DepartMeters = 1500f;
        private const float DepartClimb = 80f;
        private const float DoneMeters = 40f;
        private const float TurnGain = 20f;

        private Aircraft _a;
        private ControlInputs _in;
        private float _swivel;
        private float _hoverAxis;
        private float _wingSpeed;
        private float _hold;
        private Lift _lift;
        private double _liftSince;
        private Vector3 _heading;
        private GlobalPosition _from;

        public void Begin(Aircraft aircraft, ControlInputs inputs)
        {
            _a = aircraft;
            _in = inputs;
            _swivel = VtolLift.SwivelLimit(aircraft);
            _hoverAxis = VtolLift.HoverAxis(aircraft);
            _wingSpeed = Mathf.Max(60f, aircraft.GetAircraftParameters().landingSpeed);
            _hold = VtolProfile.HoverHeight;
        }

        /// <summary>One physics step of the way in. False = too fast to stop at the point.</summary>
        public bool FlyIn(GlobalPosition site, Airbase.VerticalLandingPoint pad, float distance)
        {
            if (_a.IsAutoHoverEnabled())
            {
                Vector3 flat = _a.rb.linearVelocity - (pad != null ? pad.GetVelocity() : Vector3.zero);
                flat.y = 0f;
                _hold = distance < OverSiteMeters && (flat.magnitude < OverSiteSpeed || _hold < VtolProfile.HoverHeight)
                    ? Mathf.Max(LowestHold, _hold - SinkPerSecond * Time.fixedDeltaTime)
                    : distance > 3f * OverSiteMeters ? VtolProfile.HoverHeight : _hold;
                _a.autopilot.Hover(site, _hold, _a.transform.forward);
                return true;
            }
            if (distance < VtolProfile.HoverMeters)
            {
                if (_a.speed > VtolProfile.MaxHoverEntrySpeed)
                {
                    return false;
                }
                _hold = VtolProfile.HoverHeight;
                HoverOn();
            }
            GlobalPosition self = _a.GlobalPosition();
            Vector3 to = site - self;
            to.y = 0f;
            float ahead = Mathf.Min(distance, 200f + 0.2f * distance);
            Vector3 dir = to.normalized;
            float here = WantedHeight(self, site, distance, ahead);
            float there = WantedHeight(self, site, distance - ahead, ahead);
            var aim = new GlobalPosition(self.x + dir.x * ahead, there, self.z + dir.z * ahead);
            float wanted = VtolProfile.ApproachSpeed(distance);
            SetNozzle(VtolProfile.ApproachNozzle(_a.speed, wanted, _wingSpeed));
            _in.throttle = VtolProfile.ApproachThrottle(_a.speed, wanted, _wingSpeed, self.y - here);
            _a.autopilot.AutoAim(aim, true, distance < 1500f, false, 1.01f, 65f, false, 0f, Vector3.zero);
            return true;
        }

        /// <summary>The glide path, but clear of the ground on the way.</summary>
        private static float WantedHeight(GlobalPosition self, GlobalPosition site, float left, float ahead)
        {
            float y = site.y + VtolProfile.ApproachHeight(Mathf.Max(0f, left));
            return left > TerrainMeters && TerrainMap.IsReady
                ? Mathf.Max(y, HeloTransportSearchPatch.HighestGround(self, site, ahead * 1.5f) + GroundClearance)
                : y;
        }

        /// <summary>Starts the way up, from the ground or out of a broken-off approach.</summary>
        public void StartLift(double now)
        {
            bool ground = _a.radarAlt < AirborneMeters;
            // Low and slow, as out of a hover, it needs height first.
            bool hovers = !ground && _a.radarAlt < ClimbMeters && _a.speed < 0.4f * _wingSpeed;
            _lift = ground ? Lift.Ground : hovers ? Lift.Hover : Lift.Accelerate;
            _liftSince = now;
            _from = _a.GlobalPosition();
            Vector3 nose = _a.transform.forward;
            nose.y = 0f;
            _heading = ground || hovers ? Departure(_from, nose.normalized) : nose.normalized;
            if (_lift == Lift.Accelerate)
            {
                HoverOff();
            }
        }

        /// <summary>True on the ground too long: it does not lift off.</summary>
        public bool Stuck(double now, double seconds) => _lift == Lift.Ground && now - _liftSince > seconds;

        /// <summary>One physics step of the way up. True = it flies on its wing.</summary>
        public bool FlyOut(double now)
        {
            if (_lift == Lift.Ground)
            {
                bool nozzlesDown = now - _liftSince >= NozzleSeconds;
                _in.customAxis1 = _hoverAxis;
                _in.throttle = nozzlesDown ? 1f : 0.2f;
                _in.brake = 1f;
                _in.pitch = 0f;
                _in.yaw = 0f;
                _in.roll = 0f;
                _a.FilterInputs();
                if (_a.radarAlt > AirborneMeters)
                {
                    HoverOn();
                    _lift = Lift.Hover;
                }
                return false;
            }
            _in.brake = 0f;
            if (_lift == Lift.Hover)
            {
                // Over the same place, the nose turned to the way out.
                _a.autopilot.Hover(_from, ClimbMeters + 8f, _heading);
                if (!_a.IsAutoHoverEnabled())
                {
                    HoverOn();
                }
                if (_a.radarAlt > ClimbMeters && Vector3.Angle(Flat(_a.transform.forward), _heading) < TurnGain)
                {
                    HoverOff();
                    _lift = Lift.Accelerate;
                }
                return false;
            }
            float climb = _a.rb.linearVelocity.y;
            SetNozzle(VtolProfile.ClimbNozzle(_a.speed, _wingSpeed, climb));
            _in.throttle = 1f;
            GlobalPosition self = _a.GlobalPosition();
            float top = TerrainMap.IsReady ? HeloTransportSearchPatch.HighestGround(self, self + _heading * DepartMeters, DepartMeters) : self.y - _a.radarAlt;
            var aim = new GlobalPosition(self.x + _heading.x * 1000f, Mathf.Max(self.y + 30f, top + DepartClimb), self.z + _heading.z * 1000f);
            // Slow, the velocity points anywhere: hold the nose instead.
            _a.autopilot.AutoAim(aim, _a.speed > 0.4f * _wingSpeed, false, false, 0.95f, 30f, false, 0f, Vector3.zero);
            if (_a.radarAlt > 5f * AirborneMeters && _a.gearState == LandingGear.GearState.LockedExtended)
            {
                _a.SetGear(deployed: false);
            }
            return FliesOnWing;
        }

        /// <summary>Fast and high enough for the combat state, which turns the nozzles back.</summary>
        public bool FliesOnWing => _a.speed >= _wingSpeed && _a.radarAlt > DoneMeters;

        /// <summary>Hover off (it would keep its own throttle), nozzles back: on its wheels, or when the aircraft is handed on.</summary>
        public void End()
        {
            HoverOff();
            _in.customAxis1 = 1f;
        }

        private void SetNozzle(float degrees) => _in.customAxis1 = Mathf.Clamp01(1f - degrees / _swivel);

        /// <summary>The toggle starts from the present throttle, <c>SetAutoHover</c> from the one of the last hover.</summary>
        private void HoverOn()
        {
            if (!_a.IsAutoHoverEnabled())
            {
                _a.GetControlsFilter().ToggleAutoHover();
                _a.SetFlightAssistToDefault();
            }
        }

        private void HoverOff()
        {
            if (_a.IsAutoHoverEnabled())
            {
                _a.GetControlsFilter().SetAutoHover(enabled: false);
                _a.SetFlightAssistToDefault();
            }
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }

        /// <summary>The way out with the lowest ground, the nose's own direction unless another is clearly better.</summary>
        private static Vector3 Departure(GlobalPosition from, Vector3 nose)
        {
            if (!TerrainMap.IsReady)
            {
                return nose;
            }
            Vector3 best = nose;
            float lowest = float.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                Vector3 dir = Quaternion.Euler(0f, k * 45f, 0f) * nose;
                float top = HeloTransportSearchPatch.HighestGround(from, from + dir * DepartMeters, DepartMeters) + (k == 0 ? 0f : 15f);
                if (top < lowest)
                {
                    lowest = top;
                    best = dir;
                }
            }
            return best;
        }
    }
}
