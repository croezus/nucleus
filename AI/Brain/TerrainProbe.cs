using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// 0.16.2: terrain look-ahead for the brain's direct-stick paths (BFM stick, fine gun stick), which do not call <c>AutoAim</c> and so miss
    /// the vanilla <c>TerrainWarningSystem.CheckTerrain</c> (IL 0.34.6: a 2 Hz linecast along the velocity for 5 s of flight against
    /// statics and exclusion zones, plus the water plane). Same cast here at 10 Hz and for 6 s of flight; the result (distance and how
    /// squarely the path meets the surface) goes to <c>GroundAvoid</c>. Only numbers are kept between frames.
    /// </summary>
    internal static class TerrainProbe
    {
        public const float Interval = 0.1f;
        public const float LookAheadSeconds = 6f;
        public const float MinLength = 300f;
        public const float MaxLength = 3000f;

        private static readonly int Mask = PhysicsLayers.StaticsMask | PhysicsLayers.ExclusionZonesMask;

        /// <summary>Refreshes <see cref="PilotBrain.ObstacleDist"/> / <see cref="PilotBrain.ObstacleFacing"/> at most every <see cref="Interval"/>.</summary>
        public static void Update(BrainContext c)
        {
            PilotBrain b = c.B;
            if (c.Now - b.ProbeAt < Interval)
            {
                return;
            }
            b.ProbeAt = c.Now;
            b.ObstacleDist = float.PositiveInfinity;
            b.ObstacleFacing = 0f;

            Aircraft a = c.Aircraft;
            if (a == null || a.rb == null)
            {
                return;
            }
            Vector3 vel = a.rb.linearVelocity;
            float speed = vel.magnitude;
            if (speed < 10f)
            {
                return;
            }
            Vector3 dir = vel / speed;
            float length = Mathf.Clamp(speed * LookAheadSeconds, MinLength, MaxLength);
            Vector3 origin = (a.cockpit != null ? a.cockpit.xform.position : a.transform.position) - Vector3.up * a.maxRadius;

            float best = float.PositiveInfinity;
            Vector3 normal = Vector3.up;
            if (Datum.WaterPlane().Raycast(new Ray(origin, dir), out float enter) && enter > 0f && enter < length)
            {
                best = enter;
            }
            if (Physics.Linecast(origin, origin + dir * length, out RaycastHit hit, Mask) && hit.distance < best)
            {
                best = hit.distance;
                normal = hit.normal;
            }
            if (best < length)
            {
                b.ObstacleDist = best;
                b.ObstacleFacing = Mathf.Clamp(Vector3.Dot(-dir, normal), 0.25f, 1f);
            }
        }
    }
}
