using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Airfield
{
    /// <summary>A point of the way off the runway: metres along the landing direction and to the right of where the aircraft was.</summary>
    public readonly struct GrassPoint
    {
        public readonly float Along;
        public readonly float Side;

        public GrassPoint(float along, float side)
        {
            Along = along;
            Side = side;
        }
    }

    /// <summary>
    /// QL1 (tracker #133): the way of a landed plane off the runway onto the grass and its speed there. The turn-off speed is what the player
    /// showed (FS-12, 28 m/s with full rudder, 2 degrees of bank); larger aircraft are slower because nobody has shown theirs.
    /// </summary>
    public sealed class GrassStop
    {
        public const float Step = 5f;
        /// <summary>Sideways acceleration in the turn, m/s2: less than half of what the brakes reach on the same wheels.</summary>
        public const float SideAcceleration = 3.5f;
        /// <summary>Braking the plan counts on, m/s2; the player's landings on the grass reached 8 to 10.</summary>
        public const float Braking = 5f;
        /// <summary>The same for light jets: on full brakes the bots reached about 7 on the grass (tracker #133).</summary>
        private const float LightBraking = 6.5f;
        /// <summary>Larger aircraft brake and turn like heavy ones.</summary>
        public const float HeavyRadius = 12f;
        private const float Crawl = 12f;

        public readonly List<GrassPoint> Points = new List<GrassPoint>(96);
        /// <summary>Metres of the way at which the turn begins.</summary>
        public readonly float TurnAt;
        /// <summary>Metres of the way at which the whole aircraft is off the runway.</summary>
        public readonly float ClearAt;
        public readonly float TurnSpeed;
        private readonly float _braking;

        /// <param name="turnAt">Metres ahead at which it leaves the straight.</param>
        /// <param name="side">1 = right, -1 = left.</param>
        /// <param name="angle">Degrees between the runway and the last, straight part.</param>
        /// <param name="lateral">Metres to the side until the aircraft is clear of the runway.</param>
        /// <param name="braking">Before the turn, <see cref="BrakingFor"/>.</param>
        public GrassStop(float turnAt, int side, float angle, float lateral, float turnSpeed, float braking = Braking)
        {
            _braking = braking;
            TurnAt = turnAt;
            TurnSpeed = turnSpeed;
            double radius = turnSpeed * turnSpeed / SideAcceleration;
            double a = angle * Math.PI / 180.0;
            double arc = radius * a;
            double arcSide = radius * (1.0 - Math.Cos(a));
            double clear = lateral <= arcSide
                ? radius * Math.Acos(1.0 - lateral / radius)
                : arc + (lateral - arcSide) / Math.Sin(a);
            ClearAt = turnAt + (float)clear;
            float length = ClearAt + StopLength(turnSpeed);
            for (float s = 0f; s < length + Step; s += Step)
            {
                double t = s - turnAt;
                if (t <= 0.0)
                {
                    Points.Add(new GrassPoint(s, 0f));
                }
                else if (t <= arc)
                {
                    double b = t / radius;
                    Points.Add(new GrassPoint((float)(turnAt + radius * Math.Sin(b)), (float)(side * radius * (1.0 - Math.Cos(b)))));
                }
                else
                {
                    Points.Add(new GrassPoint((float)(turnAt + radius * Math.Sin(a) + (t - arc) * Math.Cos(a)),
                        (float)(side * (arcSide + (t - arc) * Math.Sin(a)))));
                }
            }
        }

        public float Length => (Points.Count - 1) * Step;

        public static float SpeedFor(float aircraftRadius) => aircraftRadius > HeavyRadius ? 20f : 28f;

        public static float BrakingFor(float aircraftRadius) => aircraftRadius > HeavyRadius ? Braking : LightBraking;

        public static float StopLength(float speed) => speed * speed / (2f * Braking) + 10f;

        /// <summary>Metres until <paramref name="speed"/> is down to the turn-off speed.</summary>
        public static float BrakeLength(float speed, float turnSpeed, float braking = Braking)
        {
            return speed <= turnSpeed ? 0f : (speed * speed - turnSpeed * turnSpeed) / (2f * braking);
        }

        /// <summary>Seconds until the whole aircraft is off the runway; infinite when it hardly moves.</summary>
        public float ClearIn(float metres, float speed)
        {
            if (metres >= ClearAt)
            {
                return 0f;
            }
            if (!(speed > 5f))
            {
                return float.PositiveInfinity;
            }
            float straight = Math.Max(0f, TurnAt - metres);
            float rest = ClearAt - Math.Max(metres, TurnAt);
            return straight / (0.5f * (speed + Math.Min(speed, TurnSpeed))) + rest / (0.9f * Math.Min(speed, TurnSpeed));
        }

        /// <summary>The point nearest to the aircraft, not before <paramref name="from"/>.</summary>
        public int Nearest(int from, float along, float side, out float off)
        {
            int best = from;
            float least = float.MaxValue;
            for (int i = from; i < Points.Count && i < from + 20; i++)
            {
                float a = Points[i].Along - along;
                float s = Points[i].Side - side;
                float d = a * a + s * s;
                if (d < least)
                {
                    least = d;
                    best = i;
                }
            }
            off = (float)Math.Sqrt(least);
            return best;
        }

        /// <summary>The point to steer at.</summary>
        public GrassPoint Ahead(int index, float speed)
        {
            return Points[Math.Min(Points.Count - 1, index + 2 + (int)(speed * 0.8f / Step))];
        }

        /// <summary>Throttle and brake at <paramref name="metres"/> of the way: slow down to the turn, keep rolling until clear, then stop.</summary>
        public void Speed(float metres, float speed, out float throttle, out float brake)
        {
            throttle = 0f;
            brake = 0f;
            if (metres >= ClearAt)
            {
                brake = 1f;
                return;
            }
            float left = Math.Max(0f, TurnAt - metres);
            float want = (float)Math.Sqrt(TurnSpeed * TurnSpeed + 2f * _braking * left);
            if (speed > want)
            {
                brake = Math.Min(1f, (speed - want) * 0.4f);
            }
            else if (speed < (left > 30f ? TurnSpeed - 4f : Crawl))
            {
                throttle = 0.5f;
            }
        }
    }
}
