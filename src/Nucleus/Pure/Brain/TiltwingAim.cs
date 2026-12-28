using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Direction the tiltwing cruise autopilot steers its flight path to (HL5). The pitch error is an angle around the wing axis, so an aim point
    /// behind the aircraft reads as "half a loop": below it, the nose went to −75° and into the ground. Vanilla <c>AutopilotTiltwing</c> never aims
    /// more than 0.5 rad off the flight path; the same limit holds here.
    /// </summary>
    public static class TiltwingAim
    {
        /// <summary>Vanilla: <c>Vector3.RotateTowards(velocity, destination, 0.5f, 0f)</c>.</summary>
        public const float MaxLeadDeg = 28.6f;
        public const float Reach = 1200f;
        /// <summary>Below this ground speed the flight path has no usable heading and the nose gives it.</summary>
        public const float MinGroundSpeed = 10f;

        /// <param name="turnDeg">Turn to the destination, + = right.</param>
        /// <param name="climb">Height of the aim point over the aircraft at <see cref="Reach"/>, m.</param>
        public static void Aim(float velX, float velZ, float noseX, float noseZ, float turnDeg, float climb, out float x, out float y, out float z)
        {
            double hx = velX, hz = velZ;
            double len = Math.Sqrt(hx * hx + hz * hz);
            if (len < MinGroundSpeed)
            {
                hx = noseX;
                hz = noseZ;
                len = Math.Max(Math.Sqrt(hx * hx + hz * hz), 1e-4);
            }
            double lead = Math.Max(-MaxLeadDeg, Math.Min(MaxLeadDeg, turnDeg)) * Math.PI / 180.0;
            double cos = Math.Cos(lead), sin = Math.Sin(lead);
            x = (float)((hx * cos + hz * sin) / len * Reach);
            z = (float)((hz * cos - hx * sin) / len * Reach);
            y = climb;
        }
    }
}
