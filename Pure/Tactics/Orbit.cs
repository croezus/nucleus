using System;

namespace Nucleus.Pure.Tactics
{
    /// <summary>Horizontal orbit around an anchor, for the idle patrol (ROADMAP phase 2.6). Plane coordinates x / z, metres.</summary>
    public static class Orbit
    {
        /// <summary>
        /// The point to fly to now. Far from the circle (beyond <paramref name="captureFactor"/> × radius) — the anchor itself;
        /// otherwise a point on the circle <paramref name="leadDegrees"/> ahead of our bearing from the anchor, in the orbit direction
        /// (<paramref name="clockwise"/> seen from above, with x east and z north).
        /// </summary>
        public static void Point(double x, double z, double anchorX, double anchorZ, double radius, double leadDegrees, bool clockwise,
            double captureFactor, out double outX, out double outZ)
        {
            double dx = x - anchorX;
            double dz = z - anchorZ;
            double dist = Math.Sqrt(dx * dx + dz * dz);
            if (radius <= 0 || dist > radius * captureFactor || dist < 1e-3)
            {
                outX = anchorX;
                outZ = anchorZ;
                if (dist < 1e-3 && radius > 0)
                {
                    outX = anchorX + radius; // on the anchor: head for the circle
                }
                return;
            }
            // Bearing measured from +z (north) towards +x (east): clockwise from above means increasing bearing.
            double bearing = Math.Atan2(dx, dz);
            double lead = leadDegrees * Math.PI / 180.0;
            bearing += clockwise ? lead : -lead;
            outX = anchorX + radius * Math.Sin(bearing);
            outZ = anchorZ + radius * Math.Cos(bearing);
        }

        /// <summary>Orbit radius from the aircraft's turn radius (scale rule: relative, clamped).</summary>
        public static float Radius(float turningRadius, float turnRadii, float min, float max)
        {
            float r = turningRadius > 0f ? turningRadius * turnRadii : min;
            if (r < min)
            {
                r = min;
            }
            if (r > max)
            {
                r = max;
            }
            return r;
        }
    }
}
