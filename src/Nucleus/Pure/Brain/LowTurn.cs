using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>One step of <see cref="LowTurn"/>.</summary>
    public struct LowTurnInput
    {
        /// <summary>World up in body axes (+x right, +y up, +z forward).</summary>
        public Vec3 BodyUp;
        /// <summary>Roll rate, rad/s, right wing down = positive.</summary>
        public float RollRateRight;
        public float Speed;
        /// <summary>Climb angle flown now and the one of the terrain follower, deg.</summary>
        public float ClimbDeg;
        public float PathDeg;
        /// <summary>Angle from the course to the goal, deg, right = positive.</summary>
        public float TurnDeg;
        public float CornerSpeed;
        public float GLimit;
    }

    /// <summary>
    /// LT1: flies along the terrain and turns without leaving the height. The game's <c>AutoAim</c> pulls with full stick at a point 28 deg to the
    /// side while it limits the bank by the height (45 deg at 50 m, 180 deg at 300 m; IL 0.35): the rest of the pull lifts the aircraft until the
    /// limit allows the bank of a level turn, about 84 deg at 124 m, whatever height is ordered. Here the path over the terrain
    /// decides the pull and the turn only gets the bank.
    /// </summary>
    public static class LowTurn
    {
        /// <summary>Largest bank while the height is held or gained, and while the path goes down: a little past 90 deg the turn goes on in the descent.</summary>
        public const float MaxBankDeg = 84f;
        public const float DownBankDeg = 110f;

        /// <summary>How often the path over the terrain is computed again, s.</summary>
        public const float PathSeconds = 0.25f;

        /// <summary>The climb angle and the course are reached in about this time, s.</summary>
        private const float ClimbSeconds = 1f;
        private const float TurnSeconds = 1.5f;

        private const float BehindDeg = 150f;

        /// <summary>Share of the load the aircraft can pull now that a turn may use: the rest is for the terrain.</summary>
        private const float TurnShare = 0.85f;

        /// <summary>Least vertical load, G: a push over a crest.</summary>
        private const float MinLoad = -0.5f;
        /// <summary>The same with the wings past <see cref="SteepBankDeg"/>: there the wing pulls down with a positive load.</summary>
        private const float MinSteepLoad = -2.5f;
        private const float SteepBankDeg = 60f;

        /// <summary>How much more an error of the vertical load counts than one of the side load at the bank flown now.</summary>
        private const float VerticalWeight = 25f;

        private const float RollGain = 1f / 34f;
        private const float RollDamp = 0.22f;
        private const float RadToDeg = 180f / (float)Math.PI;

        /// <summary>LT2: load taken off over a crest, G: the path of <see cref="TerrainFollow"/> may ask for what <see cref="MinLoad"/> gives.</summary>
        public const float CrestPush = 1.5f;

        /// <summary>Least G limit for this flight: a heavy aircraft turns with a small bank and stays with the game's autopilot.</summary>
        public const float LeastGLimit = 6f;

        private const float LeaveAlt = 600f, EnterAlt = 500f;
        private const float LeaveSpeed = 0.75f, EnterSpeed = 0.8f;

        /// <summary>Whether the aircraft can be flown this way now; <paramref name="before"/> = it was a moment ago.</summary>
        public static bool Applies(bool before, float radarAlt, float speed, float cornerSpeed, float gLimit) =>
            gLimit >= LeastGLimit && radarAlt < (before ? LeaveAlt : EnterAlt) && speed > (before ? LeaveSpeed : EnterSpeed) * cornerSpeed;

        /// <summary>LT3: rate of the turn flown at this speed, deg/s.</summary>
        public static float TurnRateDeg(float speed, float cornerSpeed, float gLimit)
        {
            speed = Math.Max(60f, speed);
            float perG = 9.81f / speed * RadToDeg;
            float load = TurnShare * BfmStick.MaxPitchRateDeg(speed, cornerSpeed, gLimit) / perG;
            return perG * (float)Math.Sqrt(Math.Max(0.25f, load * load - 1f));
        }

        /// <summary>Stick in the game's signs: <paramref name="pitch"/> &lt; 0 = nose up, <paramref name="roll"/> &gt; 0 = right.</summary>
        public static void Step(in LowTurnInput inp, out float pitch, out float roll)
        {
            float speed = Math.Max(60f, inp.Speed);
            float perG = 9.81f / speed * RadToDeg; // deg/s of course or climb for 1 G
            float fullRate = BfmStick.MaxPitchRateDeg(speed, inp.CornerSpeed, inp.GLimit);
            float maxLoad = fullRate / perG;
            float cosClimb = (float)Math.Cos(inp.ClimbDeg / RadToDeg);

            double now = Math.Atan2(-inp.BodyUp.X, inp.BodyUp.Y);
            float bankNow = (float)now * RadToDeg;
            float min = Math.Abs(bankNow) > SteepBankDeg ? MinSteepLoad : MinLoad;
            float up = Clamp(cosClimb + (inp.PathDeg - inp.ClimbDeg) / ClimbSeconds / perG, min, maxLoad);
            float turnLoad = TurnShare * maxLoad;
            float sideMax = (float)Math.Sqrt(Math.Max(0f, turnLoad * turnLoad - up * up)); // the terrain first
            float turn = inp.TurnDeg;
            if (Math.Abs(turn) > BehindDeg && Math.Abs(bankNow) > 15f && turn * bankNow < 0f)
            {
                turn = -turn; // straight behind the side is noise: go on the way the wings are
            }
            float side = Clamp(turn / TurnSeconds / perG, -sideMax, sideMax);
            float bankMax = up > 0.95f * cosClimb ? MaxBankDeg : DownBankDeg;
            float bank = Math.Abs(side) < -up ? 0f : Clamp((float)Math.Atan2(side, up) * RadToDeg, -bankMax, bankMax); // wings level: push instead

            // The load that comes closest to both at the bank flown now, the height first.
            float cos = (float)Math.Cos(now);
            float sin = (float)Math.Sin(now);
            float load = Clamp((VerticalWeight * up * cos + side * sin) / (VerticalWeight * cos * cos + sin * sin), MinLoad, maxLoad);
            pitch = Clamp(-(load - cosClimb * cos) / maxLoad, -1f, 1f);
            roll = Clamp((bank - bankNow) * RollGain - inp.RollRateRight * RollDamp, -1f, 1f);
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
    }

    /// <summary>LT1: height gained in each turn begun low, for the <c>low_turn</c> trace event.</summary>
    public struct LowTurnMeter
    {
        public const float BankDeg = 30f;
        public const float LeastSeconds = 6f;
        public const float StartBelow = 200f;

        public float Seconds;
        public float StartAlt;
        public float TopAlt;
        public float EndAlt;
        public float HoldSum;
        /// <summary>Time flown by <see cref="LowTurn"/>, s.</summary>
        public float OwnSeconds;
        private bool _on;

        public float MeanHold => Seconds > 0f ? HoldSum / Seconds : 0f;

        /// <summary>One frame of low flight. True when a turn worth recording has just ended; the fields describe it until the next call.</summary>
        public bool Step(float bankDeg, float radarAlt, float hold, bool own, float dt)
        {
            bool turning = Math.Abs(bankDeg) > BankDeg;
            if (!turning)
            {
                return Stop();
            }
            if (!_on)
            {
                this = default;
                _on = true;
                StartAlt = radarAlt;
                TopAlt = radarAlt;
            }
            Seconds += dt;
            HoldSum += hold * dt;
            OwnSeconds += own ? dt : 0f;
            TopAlt = Math.Max(TopAlt, radarAlt);
            EndAlt = radarAlt;
            return false;
        }

        /// <summary>The turn ends here: the aircraft does something else now.</summary>
        public bool Stop()
        {
            bool worth = _on && Seconds >= LeastSeconds && StartAlt < StartBelow;
            _on = false;
            return worth;
        }
    }
}
