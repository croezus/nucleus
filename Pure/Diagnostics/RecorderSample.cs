namespace Nucleus.Pure.Diagnostics
{
    /// <summary>One flight recorder sample. Positions are global (floating origin independent).</summary>
    public struct RecorderSample
    {
        public double Time;
        public float X;
        public float Y;
        public float Z;
        public float Speed;
        public float RadarAlt;
        public float G;
        public float Fuel;
        /// <summary>Vanilla <c>AttackMode</c> value, -1 when not in the combat state.</summary>
        public int AttackMode;
        public int EvadeMode;
        /// <summary>Pilot brain mode (<c>BrainModes</c>), -1 when the brain does not fly the bot.</summary>
        public int BrainMode;
        public uint TargetId;
        public float TargetRange;
        /// <summary>Aspect angle, deg: 0 = we are on the target's six, 180 = head-on.</summary>
        public float TargetAspect;
        /// <summary>Distance to the nearest missile the bot knows about, m; NaN when none.</summary>
        public float NearestMissile;
        /// <summary>Nose pitch angle in degrees (-90..+90).</summary>
        public float Pitch;
        /// <summary>Vertical velocity (m/s).</summary>
        public float ClimbRate;
        /// <summary>Engine throttle (0..1).</summary>
        public float Throttle;
        /// <summary>RiskMap threat at own position and altitude band; NaN when unavailable.</summary>
        public float LocalRisk;
        /// <summary>Current acceptable level of risk (ALR); NaN when unavailable.</summary>
        public float Alr;
        /// <summary>Current Director assignment role (<see cref="Director.MissionType"/> cast to byte; 0 = None).</summary>
        public byte DirRole;
        /// <summary>Current Director assigned target id (0 = none).</summary>
        public uint DirTargetId;
        /// <summary>Remaining air-to-ground ordnance count.</summary>
        public short AgAmmo;
        /// <summary>Remaining air-to-air ordnance count.</summary>
        public short AaAmmo;
        /// <summary>Damage bitflags: 1 = onFire, 2 = detachedParts, 4 = deadEngine.</summary>
        public byte DamageFlags;
        /// <summary>Bank angle in degrees (-180..+180; + = right wing down).</summary>
        public float Roll;
        /// <summary>Angle of attack in degrees (+ = nose above velocity vector).</summary>
        public float AoA;
        /// <summary>Commanded pitch stick input (-1..+1; - = nose up).</summary>
        public float PitchCmd;
        /// <summary>Control bitflags: 1 = GroundAvoidOn, 2 = AssistOff.</summary>
        public byte ControlFlags;

        public bool HasNaN()
        {
            return float.IsNaN(X) || float.IsNaN(Y) || float.IsNaN(Z) || float.IsNaN(Speed)
                || float.IsInfinity(X) || float.IsInfinity(Y) || float.IsInfinity(Z) || float.IsInfinity(Speed);
        }
    }
}
