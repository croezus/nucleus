using System;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Brain
{
    /// <summary>State of <see cref="SlowClimbPolicy"/> for one pilot.</summary>
    public struct SlowClimbState
    {
        /// <summary>The nose is held down to gain speed.</summary>
        public bool Speed;
        /// <summary>Radar altitude to hold meanwhile.</summary>
        public float Hold;
        /// <summary>The aircraft flies away from a slope it cannot outclimb.</summary>
        public bool Turn;
        public float DirX;
        public float DirZ;
        public float TurnUntil;
        /// <summary>Smoothed climb gradient the engine pays for at constant speed (NaN = not measured yet).</summary>
        public float Available;
        public float NextTerrainAt;

        public bool Active => Speed || Turn;

        public static SlowClimbState New => new SlowClimbState { Available = float.NaN };
    }

    public struct SlowClimbInput
    {
        public float Now;
        public float Dt;
        public float Speed;
        public float Corner;
        public float AoaDeg;
        public float RadarAlt;
        public float ClimbRate;
        /// <summary>Acceleration along the flight path, m/s².</summary>
        public float VtDot;
        public double X;
        public double Y;
        public double Z;
        /// <summary>Horizontal direction the pilot wants to fly (any length).</summary>
        public float GoalX;
        public float GoalZ;
    }

    /// <summary>
    /// A heavy slow aircraft low over rising ground (TV4: CI-22, stick fully back at 50 m/s, AoA 15–19°, sinking at full throttle). Below
    /// its best climb speed more pull means less climb: lower the nose, spend some height and accelerate. And do not fly at a
    /// slope the aircraft cannot outclimb: turn to the nearest heading it can.
    /// </summary>
    public static class SlowClimbPolicy
    {
        public const float SlowRatio = 0.6f;
        public const float DoneRatio = 0.7f;
        public const float MaxRadarAlt = 600f;
        public const float MushAoaDeg = 11f;
        public const float EnterRadarAlt = 80f;
        public const float FloorRadarAlt = 55f;
        public const float LookMeters = 4000f;
        private const float StepMeters = 200f;
        public const float ClearanceMeters = 45f;
        /// <summary>The slope must be steeper than the climb by this much before the aircraft turns away.</summary>
        private const float GradeMargin = 0.01f;
        private const float MaxCredit = 0.25f;
        public const float TurnSeconds = 10f;
        private const float SmoothSeconds = 3f;

        /// <summary>One step. Returns true while the policy changes the flight (<see cref="SlowClimbState.Active"/>).</summary>
        public static bool Step(ref SlowClimbState s, in SlowClimbInput p, TerrainGrid terrain)
        {
            float ratio = p.Corner > 10f ? p.Speed / p.Corner : 1f;
            if (ratio >= (s.Active ? DoneRatio : SlowRatio) || p.RadarAlt > MaxRadarAlt || p.Speed < 1f)
            {
                s = SlowClimbState.New;
                return false;
            }
            float now = p.ClimbRate / p.Speed + p.VtDot / 9.81f;
            s.Available = float.IsNaN(s.Available) ? now : s.Available + (now - s.Available) * Math.Min(1f, p.Dt / SmoothSeconds);

            if (!s.Speed && p.AoaDeg > MushAoaDeg && p.RadarAlt > EnterRadarAlt)
            {
                s.Speed = true;
                s.Hold = Math.Max(FloorRadarAlt, 0.5f * p.RadarAlt);
            }
            else if (s.Speed && p.RadarAlt < FloorRadarAlt * 0.8f)
            {
                s.Speed = false; // the height is spent
            }

            if (terrain != null && p.Now >= s.NextTerrainAt)
            {
                s.NextTerrainAt = p.Now + 1f;
                Steer(ref s, in p, terrain);
            }
            return s.Active;
        }

        private static void Steer(ref SlowClimbState s, in SlowClimbInput p, TerrainGrid terrain)
        {
            if (s.Turn && p.Now < s.TurnUntil)
            {
                return;
            }
            float len = (float)Math.Sqrt(p.GoalX * p.GoalX + p.GoalZ * p.GoalZ);
            if (len < 0.001f)
            {
                s.Turn = false;
                return;
            }
            float gx = p.GoalX / len;
            float gz = p.GoalZ / len;
            float can = Math.Max(0f, Math.Min(MaxCredit, s.Available));
            if (GradeNeeded(terrain, p.X, p.Y, p.Z, gx, gz) <= can + (s.Turn ? 0f : GradeMargin))
            {
                s.Turn = false;
                return;
            }
            float bestGrade = float.PositiveInfinity;
            for (int k = 1; k <= 6; k++)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    double a = side * k * Math.PI / 6.0;
                    float dx = (float)(gx * Math.Cos(a) + gz * Math.Sin(a));
                    float dz = (float)(gz * Math.Cos(a) - gx * Math.Sin(a));
                    float grade = GradeNeeded(terrain, p.X, p.Y, p.Z, dx, dz);
                    if (grade < bestGrade)
                    {
                        bestGrade = grade;
                        s.DirX = dx;
                        s.DirZ = dz;
                    }
                }
                if (bestGrade <= can)
                {
                    break; // the smallest turn that clears the ground
                }
            }
            s.Turn = true;
            s.TurnUntil = p.Now + TurnSeconds;
        }

        /// <summary>Climb gradient needed to pass the ground ahead with <see cref="ClearanceMeters"/> to spare (negative = room to descend).</summary>
        public static float GradeNeeded(TerrainGrid terrain, double x, double y, double z, float dx, float dz)
        {
            float worst = float.NegativeInfinity;
            for (float d = 2f * StepMeters; d <= LookMeters; d += StepMeters)
            {
                float h = Math.Max(0f, terrain.SampleHeight(x + dx * d, z + dz * d));
                worst = Math.Max(worst, (float)((h + ClearanceMeters - y) / d));
            }
            return worst;
        }
    }
}
