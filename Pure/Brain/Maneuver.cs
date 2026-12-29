namespace Nucleus.Pure.Brain
{
    /// <summary>How the executor flies a <see cref="Maneuver"/>.</summary>
    public enum SteerMode : byte
    {
        /// <summary>Through the vanilla autopilot (<c>AutopilotPlane.AutoAim</c>): pursuit to the track point, terrain avoidance inside.</summary>
        AutoAim,
        /// <summary>Direct stick (pitch / roll / yaw) + <c>Aircraft.FilterInputs</c>: fine gun track, unload, push, roll without pull.</summary>
        Stick,
        /// <summary>Falcon-adapted BFM direct-stick tracker (<see cref="BfmStick"/>) + <see cref="GroundAvoid"/> override.</summary>
        BfmStick,
    }

    /// <summary>
    /// The pilot → executor contract (ROADMAP §2 "Contracts"): one per FixedUpdate. All positions global.
    /// <see cref="SpeedTarget"/> &gt; 0 runs the speed controller; otherwise <see cref="Throttle"/> is written as is (0..1).
    /// </summary>
    public struct Maneuver
    {
        public SteerMode Steer;

        /// <summary>The point to fly at (AutoAim).</summary>
        public Vec3 TrackPoint;

        /// <summary>Aim with the velocity vector (true) or the nose (false, gun tracking).</summary>
        public bool AimVelocity;

        /// <summary>AutoAim effort: 0.25–1 as vanilla; above 1 lifts the below-corner authority limit (hard pull).</summary>
        public float Effort;

        /// <summary>Radar altitude the autopilot holds when it follows terrain, m.</summary>
        public float AltitudeHold;

        public bool FollowTerrain;

        /// <summary>Steepest bank AutoAim may use, deg; ≤ 0 = the executor's own limit.</summary>
        public float BankLimit;

        /// <summary>Skip AutoAim's terrain / collision urgency (guns only, never low).</summary>
        public bool IgnoreCollision;

        /// <summary>Target velocity passed to AutoAim (vanilla uses it to lead), m/s.</summary>
        public Vec3 TargetVelocity;

        /// <summary>Desired airspeed, m/s; ≤ 0 = use <see cref="Throttle"/>.</summary>
        public float SpeedTarget;

        /// <summary>Fixed throttle 0..1 when <see cref="SpeedTarget"/> ≤ 0.</summary>
        public float Throttle;

        /// <summary>Upper limit of the throttle, also over the speed controller; ≤ 0 = none.</summary>
        public float ThrottleCap;

        /// <summary>Height still to gain before the climb-angle limit, m; a large one allows the afterburner (<see cref="PowerPolicy.Climbing"/>). 0 = no climb.</summary>
        public float ClimbMeters;

        // Stick mode, in the game's signs (IL 0.34.6, ControlsFilter.FlyByWire: pitch × rate = target angular velocity about the
        // body x axis, and a positive x rotation lowers the nose): pitch < 0 pulls (nose up), > 0 pushes; roll > 0 rolls right;
        // yaw > 0 yaws right. Before 0.15.4 the code read a negative pitch as a push.
        public float Pitch;
        public float Roll;
        public float Yaw;

        /// <summary>Hold the gun trigger this frame.</summary>
        public bool FireGun;

        /// <summary>BFM stick hint: command ~0 G unload to build energy rapidly.</summary>
        public bool Unload;

        /// <summary>BFM stick hint (V2, guns only): pull ahead of the track point's own motion so the nose does not trail it.</summary>
        public bool LeadRate;

        /// <summary>V20: <see cref="BfmStickInput.ThroughRoll"/>; the executor drops it when the lift vector points at a ground too near.</summary>
        public bool ThroughRoll;

        /// <summary>V58: <see cref="BfmStickInput.Follow"/>.</summary>
        public bool Follow;
        /// <summary>V58: the aim point above and to the right of the gun axis, deg; the gun does not point where the nose does.</summary>
        public float FollowUp;
        public float FollowRight;

        /// <summary>BFM AoA / TVC hint: nose-authority / radius fight (one-circle, slow scissors, snapshot, break).</summary>
        public bool WantHighAoa;

        /// <summary>BFM kill-pull hint: close offensive firing pull permitted to enter controlled post-stall AoA.</summary>
        public bool WantKillPull;

        /// <summary>V39: a shallow gun pass at a low target: the ground override lets it down to <see cref="GroundAvoid.LowPassFloor"/>.</summary>
        public bool LowPass;
        /// <summary>V52: <see cref="Roll"/> of <see cref="SteerMode.Stick"/> is flown as it is, also where the dogfight stays upright.</summary>
        public bool OwnRoll;

        /// <summary>V59: past the stall on purpose: flight assist off without the bot's own limits, <see cref="Throttle"/> as it is.</summary>
        public bool PostStall;

        /// <summary>Throttle / TVC hint: explicitly allow airbrake (throttle = 0) and reverse-thrust braking.</summary>
        public bool WantAirbrake;

        /// <summary>True when every number is finite (checked before flying it; a NaN is an anomaly and falls back to vanilla).</summary>
        public bool IsFinite()
        {
            return TrackPoint.IsFinite && TargetVelocity.IsFinite && !float.IsNaN(Effort) && !float.IsNaN(BankLimit) && !float.IsNaN(AltitudeHold) && !float.IsNaN(SpeedTarget)
                && !float.IsNaN(Throttle) && !float.IsNaN(ThrottleCap) && !float.IsNaN(Pitch) && !float.IsNaN(Roll) && !float.IsNaN(Yaw) && !float.IsNaN(FollowUp) && !float.IsNaN(FollowRight)
                && !float.IsInfinity(Effort) && !float.IsInfinity(AltitudeHold) && !float.IsInfinity(SpeedTarget);
        }

        public static Maneuver To(Vec3 point, float speedTarget, float effort, float altitudeHold, bool followTerrain)
        {
            return new Maneuver
            {
                Steer = SteerMode.AutoAim,
                TrackPoint = point,
                AimVelocity = true,
                Effort = effort,
                AltitudeHold = altitudeHold,
                FollowTerrain = followTerrain,
                SpeedTarget = speedTarget,
                Throttle = 1f,
            };
        }
    }
}
