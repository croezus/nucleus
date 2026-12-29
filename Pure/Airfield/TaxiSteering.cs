using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Airfield
{
    /// <summary>Pure 3D point for aircraft taxiway path evaluation (zero Unity dependencies).</summary>
    public readonly struct TaxiPoint
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public TaxiPoint(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    /// <summary>Result of evaluating the next aircraft taxi steerpoint on a taxiway network.</summary>
    public readonly struct TaxiSteerResult
    {
        public readonly bool Valid;
        public readonly float SteerX;
        public readonly float SteerY;
        public readonly float SteerZ;
        /// <summary>Immediate heading error between aircraft nose and steer vector, degrees.</summary>
        public readonly float SteerAngleDeg;
        /// <summary>Maximum upcoming corner angle within look-ahead distance, degrees.</summary>
        public readonly float NextTurnAngleDeg;
        /// <summary>Number of leading waypoints reached and ready to pop.</summary>
        public readonly int PopCount;

        public TaxiSteerResult(bool valid, float sx, float sy, float sz, float steerAngleDeg, float nextTurnAngleDeg, int popCount)
        {
            Valid = valid;
            SteerX = sx;
            SteerY = sy;
            SteerZ = sz;
            SteerAngleDeg = steerAngleDeg;
            NextTurnAngleDeg = nextTurnAngleDeg;
            PopCount = popCount;
        }
    }

    /// <summary>
    /// Pure centerline-hugging taxiway steering and corner-speed limiting for AI aircraft.
    /// Replaces vanilla <c>PathfindingAgent.GetSteerpoint</c>'s 20 m corner-cutting radius and 2 m right-hand road
    /// offset (designed for ground vehicles on 2-lane roads) so aircraft exiting revetments follow curved taxiways
    /// without cutting across dirt and damaging landing gear.
    /// </summary>
    public static class TaxiSteering
    {
        /// <summary>Tight look-ahead along the active taxiway segment, metres.</summary>
        public const float LookAheadMeters = 6.0f;

        /// <summary>Distance at which a taxiway waypoint is considered reached, metres.</summary>
        public const float PopRadiusMeters = 6.0f;

        /// <summary>Distance at which the last waypoint is considered reached, metres.</summary>
        public const float LastPopRadiusMeters = 4.0f;

        /// <summary>Maximum distance at which a waypoint behind the nose may be popped, metres.</summary>
        public const float BehindPopRadiusMeters = 12.0f;

        /// <summary>
        /// A waypoint this near is also passed when the aircraft is beyond it in the direction of the next one. Without it an aircraft
        /// circles for ever round a point inside its turning circle.
        /// </summary>
        public const float BeyondPopRadiusMeters = 20.0f;

        /// <summary>The way back runs this near to the way in: a turn back at a node (<see cref="TrimSpur"/>).</summary>
        public const float SpurWidthMeters = 8.0f;

        /// <summary>Cosine of the turn from which a corner is a turn back, 120°.</summary>
        private const float TurnBackCos = -0.5f;

        /// <summary>Distance ahead over which upcoming curve angles are inspected for corner braking, metres.</summary>
        public const float TurnLookAheadMeters = 45.0f;

        public static TaxiSteerResult Evaluate(TaxiPoint self, TaxiPoint fwd, IReadOnlyList<TaxiPoint> waypoints)
        {
            if (waypoints == null || waypoints.Count == 0)
            {
                return default;
            }

            float fLen = (float)Math.Sqrt(fwd.X * fwd.X + fwd.Z * fwd.Z);
            float fx = fLen > 1e-4f ? fwd.X / fLen : 0f;
            float fz = fLen > 1e-4f ? fwd.Z / fLen : 1f;

            // The radii do not depend on the wingspan: the wheels must stay on the taxiway, and scaled radii led the Alkyon across the
            // inside of every curve into the grass (tracker #89).
            // Pop leading waypoints that are genuinely reached or closely passed behind the aircraft.
            int pop = 0;
            while (pop < waypoints.Count)
            {
                TaxiPoint wp = waypoints[pop];
                float dx = wp.X - self.X;
                float dz = wp.Z - self.Z;
                float dist = (float)Math.Sqrt(dx * dx + dz * dz);
                bool last = pop == waypoints.Count - 1;
                float popDist = last ? LastPopRadiusMeters : PopRadiusMeters;
                float dotFwd = dx * fx + dz * fz;
                bool passed = dist < popDist || (dist < BehindPopRadiusMeters && dotFwd < -1.0f)
                    || (!last && dist < BeyondPopRadiusMeters && dotFwd < dist * 0.5f && Beyond(dx, dz, wp, waypoints[pop + 1]));
                if (!passed)
                {
                    break;
                }
                pop++;
            }

            if (pop >= waypoints.Count)
            {
                return new TaxiSteerResult(false, 0f, 0f, 0f, 0f, 0f, pop);
            }

            TaxiPoint wp0 = waypoints[pop];
            float targetX = wp0.X;
            float targetY = wp0.Y;
            float targetZ = wp0.Z;

            float d0x = wp0.X - self.X;
            float d0z = wp0.Z - self.Z;
            float distToWp0 = (float)Math.Sqrt(d0x * d0x + d0z * d0z);

            // Blend only a short lead onto the next segment once close to wp0, never cutting across corners.
            if (pop + 1 < waypoints.Count && distToWp0 < LookAheadMeters * 2f)
            {
                TaxiPoint wp1 = waypoints[pop + 1];
                float segX = wp1.X - wp0.X;
                float segY = wp1.Y - wp0.Y;
                float segZ = wp1.Z - wp0.Z;
                float segLen = (float)Math.Sqrt(segX * segX + segZ * segZ);
                if (segLen > 0.5f)
                {
                    float advance = Math.Max(0f, LookAheadMeters - distToWp0 * 0.5f);
                    if (advance > segLen)
                    {
                        advance = segLen;
                    }
                    float t = advance / segLen;
                    targetX = wp0.X + segX * t;
                    targetY = wp0.Y + segY * t;
                    targetZ = wp0.Z + segZ * t;
                }
            }

            float sx = targetX - self.X;
            float sy = targetY - self.Y;
            float sz = targetZ - self.Z;
            float sFlat = (float)Math.Sqrt(sx * sx + sz * sz);
            if (sFlat < 1e-3f)
            {
                return new TaxiSteerResult(false, 0f, 0f, 0f, 0f, 0f, pop);
            }

            float steerAngle = Angle2D(fx, fz, sx / sFlat, sz / sFlat);

            // Inspect upcoming turns within TurnLookAheadMeters (up to 2 segments ahead) so the plane slows before curves.
            float maxTurn = steerAngle;
            float accumDist = distToWp0;
            float prevDirX = sFlat > 1e-3f ? sx / sFlat : fx;
            float prevDirZ = sFlat > 1e-3f ? sz / sFlat : fz;

            for (int i = pop; i + 1 < waypoints.Count && i < pop + 3 && accumDist <= TurnLookAheadMeters; i++)
            {
                TaxiPoint a = waypoints[i];
                TaxiPoint b = waypoints[i + 1];
                float segX = b.X - a.X;
                float segZ = b.Z - a.Z;
                float segLen = (float)Math.Sqrt(segX * segX + segZ * segZ);
                if (segLen > 0.5f)
                {
                    float nx = segX / segLen;
                    float nz = segZ / segLen;
                    float turn = Angle2D(prevDirX, prevDirZ, nx, nz);
                    if (turn > maxTurn)
                    {
                        maxTurn = turn;
                    }
                    prevDirX = nx;
                    prevDirZ = nz;
                    accumDist += segLen;
                }
            }

            return new TaxiSteerResult(true, sx, sy, sz, steerAngle, maxTurn, pop);
        }

        /// <summary>
        /// Cuts a turn back out of the route: vanilla drives into a node and back nearly the same way when two taxiways branch off there,
        /// a turn of about 180° on the spot that no jet makes on the pavement (tracker #89). The part driven twice goes, the aircraft turns
        /// off where the ways part. The first and the last point stay. Returns the number of points removed.
        /// </summary>
        public static int TrimSpur(List<TaxiPoint> route)
        {
            int before = route.Count;
            for (int i = route.Count - 1; i > 0; i--)
            {
                if (Distance(route[i], route[i - 1]) < 0.5f) // two roads share their node
                {
                    route.RemoveAt(i);
                }
            }
            int duplicates = before - route.Count;
            for (int tip = 1; tip < route.Count - 2; tip++)
            {
                float ux = route[tip].X - route[tip - 1].X, uz = route[tip].Z - route[tip - 1].Z;
                float vx = route[tip + 1].X - route[tip].X, vz = route[tip + 1].Z - route[tip].Z;
                float lengths = (float)Math.Sqrt((ux * ux + uz * uz) * (vx * vx + vz * vz));
                if (ux * vx + uz * vz > TurnBackCos * lengths)
                {
                    continue;
                }
                int back = tip;
                while (back + 2 < route.Count && DistanceToRoute(route, tip, route[back + 1]) < SpurWidthMeters)
                {
                    back++;
                }
                if (back == tip)
                {
                    continue; // the way back runs elsewhere
                }
                float reach = Distance(route[back], route[tip]) + 1f;
                int keep = tip;
                while (keep > 0 && Distance(route[keep], route[tip]) < reach)
                {
                    keep--;
                }
                route.RemoveRange(keep + 1, back - keep);
                tip = keep;
            }
            return before - route.Count - duplicates;
        }

        /// <summary>Beyond the waypoint in the direction of the next one; (dx, dz) points from the aircraft to the waypoint.</summary>
        private static bool Beyond(float dx, float dz, TaxiPoint waypoint, TaxiPoint next)
        {
            return dx * (next.X - waypoint.X) + dz * (next.Z - waypoint.Z) < 0f;
        }

        private static float Distance(TaxiPoint a, TaxiPoint b)
        {
            float dx = a.X - b.X, dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>Distance from a point to the route up to its point <paramref name="end"/>.</summary>
        private static float DistanceToRoute(List<TaxiPoint> route, int end, TaxiPoint p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < end; i++)
            {
                float dx = route[i + 1].X - route[i].X, dz = route[i + 1].Z - route[i].Z;
                float t = ((p.X - route[i].X) * dx + (p.Z - route[i].Z) * dz) / Math.Max(dx * dx + dz * dz, 1e-6f);
                t = Math.Max(0f, Math.Min(1f, t));
                best = Math.Min(best, Distance(p, new TaxiPoint(route[i].X + dx * t, 0f, route[i].Z + dz * t)));
            }
            return best;
        }

        /// <summary>
        /// Maximum safe ground taxi speed (m/s) given current steering error and upcoming curve angle.
        /// Sharp revetment turns (&gt;= 45°) are capped to 4.2 m/s so aircraft stay on asphalt.
        /// </summary>
        public static float SafeSpeed(float steerAngleDeg, float nextTurnAngleDeg, bool takeoffQueued)
        {
            float worst = Math.Max(Math.Abs(steerAngleDeg), Math.Abs(nextTurnAngleDeg));
            float speed;
            if (worst <= 15f)
            {
                speed = 11.0f;
            }
            else if (worst < 45f)
            {
                float t = (worst - 15f) / 30f;
                speed = 11.0f - t * 5.0f; // 11.0 -> 6.0 m/s
            }
            else if (worst < 75f)
            {
                float t = (worst - 45f) / 30f;
                speed = 6.0f - t * 1.8f; // 6.0 -> 4.2 m/s
            }
            else
            {
                speed = 4.2f;
            }
            if (takeoffQueued)
            {
                speed = Math.Min(speed, 5.5f);
            }
            return speed;
        }

        private static float Angle2D(float ax, float az, float bx, float bz)
        {
            float dot = ax * bx + az * bz;
            if (dot > 1f) dot = 1f;
            else if (dot < -1f) dot = -1f;
            return (float)(Math.Acos(dot) * (180.0 / Math.PI));
        }
    }
}
