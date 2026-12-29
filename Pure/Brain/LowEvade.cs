using System;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Brain
{
    /// <summary>One look of <see cref="LowEvade"/>. Global metres and m/s.</summary>
    public struct LowEvadeInput
    {
        public float Now;
        public TerrainGrid Map;
        public Vec3 Self;
        public Vec3 Vel;
        public float RadarAlt;
        /// <summary>Distance to the attacker behind, m.</summary>
        public float Range;
        public float Corner;
        public float GLimit;
        public float Skill;
    }

    /// <summary>The turn flown now.</summary>
    public struct LowEvadeState
    {
        public bool On;
        public float Until;
        /// <summary>Side (right = 1) and load of the turn, G.</summary>
        public float Side;
        public float Load;
        public float PathAt;
        public float PathDeg;
        /// <summary>Turns begun, and those that put a ridge between, since the caller last took the count.</summary>
        public int Turns;
        public int Masked;
    }

    /// <summary>
    /// V52: guns defence near the ground, as the player of 192316 flew it: low, at full power, a new hard turn every 1-3 s and a long one now and then,
    /// the next ridge between him and the gun. A steady turn is what a gun lead foretells; a change is not. <see cref="LowTurn"/> keeps the height.
    /// The turn is chosen out of several by what the ground there offers, not by a script.
    /// </summary>
    public static class LowEvade
    {
        public const float Hold = 45f;
        private const float ShortTurn = 1.3f, LongTurn = 2.6f;
        private const float StayShare = 0.15f, StaySeconds = 2f;
        /// <summary>Load of the lightest turn, share of the G limit; and of all of them at low speed.</summary>
        private const float LeastLoad = 0.83f, SlowLoad = 0.65f;
        /// <summary>Below this share of corner speed the turns are eased: a full pull costs speed that does not come back.</summary>
        private const float FastShare = 1.15f;
        private const int Candidates = 8;
        private const float LookSeconds = 4f, LookStep = 0.25f;
        /// <summary>Steepest ground of a turn worth choosing.</summary>
        private const float SteepSlope = 0.45f;

        /// <summary>From behind, close enough to shoot, and an aircraft that can fly this way (<see cref="LowTurn.Applies"/>).</summary>
        public static bool Applies(bool before, bool mapKnown, float radarAlt, float speed, float corner, float gLimit, float range, bool behindUs) =>
            mapKnown && behindUs && range < (before ? 2300f : 2000f) && LowTurn.Applies(before, radarAlt, speed, corner, gLimit);

        /// <summary>The stick for this frame.</summary>
        public static void Step(in LowEvadeInput inp, in Vec3 bodyUp, float rollRateRight, ref LowEvadeState st, Random.ModRandom rng, out float pitch, out float roll)
        {
            float speed = Math.Max(60f, inp.Vel.Length);
            float perG = 9.81f / speed * 57.29578f;
            if (!st.On || inp.Now >= st.Until)
            {
                Choose(in inp, ref st, rng, speed, perG);
                st.PathAt = float.NegativeInfinity;
            }
            float rate = perG * (float)Math.Sqrt(Math.Max(0.25f, st.Load * st.Load - 1f));
            if (inp.Now - st.PathAt >= LowTurn.PathSeconds)
            {
                st.PathAt = inp.Now;
                var p = new TerrainFollowInput
                {
                    X = inp.Self.X, Y = inp.Self.Y, Z = inp.Self.Z, RadarAlt = inp.RadarAlt, VelX = inp.Vel.X, VelY = inp.Vel.Y, VelZ = inp.Vel.Z,
                    Hold = Hold, CornerSpeed = inp.Corner, Push = LowTurn.CrestPush, TurnDeg = st.Side * rate * Math.Max(0.5f, st.Until - inp.Now), TurnRateDeg = rate,
                };
                st.PathDeg = TerrainFollow.PathAngleDeg(inp.Map, in p);
                if (st.PathDeg < 0f)
                {
                    // The turns carry him up: come down as steeply as the ground ahead and along the turn lets him.
                    float sink = LowRoom.Sink(inp.Map, inp.Self, inp.RadarAlt, inp.Vel, Vec3.RotateY(inp.Vel, st.Side * rate), inp.GLimit, Hold);
                    st.PathDeg = Math.Max(DownGain * st.PathDeg, -(float)Math.Asin(Clamp(sink, 0f, MostSink)) * 57.29578f);
                }
            }
            Stick(in inp, in st, in bodyUp, rollRateRight, speed, perG, out pitch, out roll);
        }

        /// <summary>
        /// The bank carries the height, the pull the turn, and the pull goes on through the roll to the other side: <see cref="LowTurn"/> unloads there
        /// and is a straight line for a second in every change.
        /// </summary>
        private static void Stick(in LowEvadeInput inp, in LowEvadeState st, in Vec3 bodyUp, float rollRateRight, float speed, float perG, out float pitch, out float roll)
        {
            float maxLoad = BfmStick.MaxPitchRateDeg(speed, inp.Corner, inp.GLimit) / perG;
            float climb = (float)Math.Atan2(inp.Vel.Y, inp.Vel.Flat.Length) * 57.29578f;
            float cosClimb = (float)Math.Cos(climb / 57.29578f);
            float bankNow = (float)Math.Atan2(-bodyUp.X, bodyUp.Y) * 57.29578f;
            float cos = (float)Math.Cos(bankNow / 57.29578f);
            float up = cosClimb + (st.PathDeg - climb) / ClimbSeconds / perG;
            float load = Math.Min(maxLoad, Math.Max(st.Load, up));
            // Over a crest with the ground far below on, further round: an option for that place, not a habit.
            float down = MaxDown + MoreDown * Clamp((climb - st.PathDeg - RollClimbDeg) / RollClimbDeg, 0f, 1f);
            float bank = st.Side * (float)Math.Acos(Clamp(up / load, -down, 1f)) * 57.29578f;
            float off = Math.Abs(bank - bankNow);
            if (off > 25f)
            {
                // In the roll: pull as long as it does not carry him off the path, and never towards the ground.
                float free = cos > 0f ? 1f - Clamp((climb - st.PathDeg) / RollClimbDeg + (inp.RadarAlt - Hold) / HighBy - 0.3f, 0f, 1f) : 0f;
                load = Math.Max(Math.Min(load, 1f + (RollShare * load - 1f) * free), Math.Min(maxLoad, up * cos));
            }
            pitch = Clamp(-(load - cosClimb * cos) / maxLoad, -1f, 1f);
            roll = Clamp((bank - bankNow) * RollGain - rollRateRight * RollDamp, -1f, 1f);
        }

        private const float ClimbSeconds = 0.6f, RollClimbDeg = 8f, RollShare = 0.7f, MaxDown = 0.35f, MoreDown = 0.35f, DownGain = 4f, MostSink = 0.35f, HighBy = 120f;
        private const float RollGain = 1f / 34f, RollDamp = 0.12f;

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);

        private static void Choose(in LowEvadeInput inp, ref LowEvadeState st, Random.ModRandom rng, float speed, float perG)
        {
            float most = inp.GLimit * (speed < FastShare * inp.Corner ? SlowLoad : 1f) * PilotSkill.EvadeLoad.At(inp.Skill);
            float slow = PilotSkill.EvadeTurnScale.At(inp.Skill);
            float ground = inp.Map.SampleHeight(inp.Self.X, inp.Self.Z);
            float bestScore = float.NegativeInfinity;
            LowEvadeState best = st;
            bool mask = false;
            for (int i = 0; i < Candidates; i++)
            {
                float side = i % 2 == 0 ? 1f : -1f;
                float load = most * (LeastLoad + (1f - LeastLoad) * (float)rng.NextDouble());
                float seconds = (ShortTurn + (LongTurn - ShortTurn) * (float)rng.NextDouble()) * slow + (rng.NextDouble() < StayShare ? StaySeconds : 0f);
                float score = Score(in inp, side, load, seconds, speed, perG, ground, out bool masked)
                    + (st.On && side == st.Side ? 0f : 1f) + 1.2f * (float)rng.NextDouble();
                if (score > bestScore)
                {
                    bestScore = score;
                    mask = masked;
                    best.Side = side;
                    best.Load = load;
                    best.Until = inp.Now + seconds;
                }
            }
            best.On = true;
            best.Turns++;
            best.Masked += mask ? 1 : 0;
            st = best;
        }

        /// <summary>What the ground along the turn is worth: a ridge between him and us, no wall ahead, a valley rather than a hill.</summary>
        private static float Score(in LowEvadeInput inp, float side, float load, float seconds, float speed, float perG, float ground, out bool masked)
        {
            float heading = (float)Math.Atan2(inp.Vel.X, inp.Vel.Z);
            float turn = side * perG * (float)Math.Sqrt(load * load - 1f) / 57.29578f;
            double x = inp.Self.X, z = inp.Self.Z, hx = x, hz = z;
            float hisLag = LookSeconds - inp.Range / speed; // he comes along our track
            float slope = 0f, rise = 0f;
            for (float t = LookStep; t <= LookSeconds; t += LookStep)
            {
                heading += t <= seconds ? turn * LookStep : 0f;
                x += Math.Sin(heading) * speed * LookStep;
                z += Math.Cos(heading) * speed * LookStep;
                float up = inp.Map.SampleHeight(x, z) - ground;
                rise = Math.Max(rise, up);
                slope = Math.Max(slope, (up - Math.Max(0f, inp.RadarAlt - Hold)) / (speed * t));
                if (t <= hisLag)
                {
                    hx = x;
                    hz = z;
                }
            }
            masked = !inp.Map.HasLineOfSight(hx, inp.Map.SampleHeight(hx, hz) + Hold, hz, x, inp.Map.SampleHeight(x, z) + Hold, z);
            return (masked ? 1.5f : 0f) - rise / 80f - (slope > SteepSlope ? 5f : 0f);
        }
    }
}
