using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Brain
{
    public enum GunshipLeg : byte
    {
        Ingress,
        UprightLeg,
        TurnToInverted,
        InvertedLeg,
        TurnToUpright,
    }

    public struct GunshipLoiterState
    {
        public GunshipLeg Leg;
        public uint TargetId;
        public bool InvertedLatched;
    }

    public struct GunshipLoiterInput
    {
        public uint TargetId;
        public XZ SelfPos;
        public XZ TargetPos;
        public XZ FriendlyAnchor;
        public float SpeedMps;
        public float RadarAlt;
        public float WeaponMinRange;
        public float WeaponMaxRange;
        /// <summary>True when the side-firing cannon points out the aircraft's left side (e.g. VL-49 Tarantula 76 mm).</summary>
        public bool CannonOnLeft;
        public bool AllowInverted;
        public bool Evading;
        public bool ShouldRtb;
        public float TerrainUrgency;
    }

    public struct GunshipLoiterOutput
    {
        public XZ Destination;
        public float DesiredAgl;
        public bool WantInverted;
        public GunshipLeg Leg;
    }

    /// <summary>
    /// Friendly-territory racetrack loiter for side-firing gunships (e.g. VL-49 Tarantula with left-mounted 76 mm cannon).
    /// Flies two parallel legs on the friendly side of the target at safe standoff range:
    /// Leg A upright (target on the cannon side) and Leg B inverted 180 deg (cannon now faces the opposite world side,
    /// keeping the target in the firing arc without ever orbiting into enemy territory).
    /// Pure C#, zero Unity dependencies.
    /// </summary>
    public static class GunshipLoiter
    {
        public const float MinStandoffMeters = 9000f;
        public const float MaxStandoffMeters = 17500f;
        public const float LegHalfLengthMeters = 3600f;
        public const float TurnReachMeters = 1400f;
        public const float MinInvertedSpeedMps = 75f;
        public const float ExitInvertedSpeedMps = 68f;
        public const float MinInvertedAltMeters = 250f;
        public const float ExitInvertedAltMeters = 220f;
        public const float DefaultLoiterAgl = 850f;

        public static GunshipLoiterOutput Step(ref GunshipLoiterState state, in GunshipLoiterInput inp)
        {
            if (state.TargetId != inp.TargetId)
            {
                state.TargetId = inp.TargetId;
                state.Leg = GunshipLeg.Ingress;
                state.InvertedLatched = false;
            }

            // Direction from target toward friendly territory.
            double fx = inp.FriendlyAnchor.X - inp.TargetPos.X;
            double fz = inp.FriendlyAnchor.Z - inp.TargetPos.Z;
            double fLen = Math.Sqrt(fx * fx + fz * fz);
            double safeX, safeZ;
            if (fLen > 100.0)
            {
                safeX = fx / fLen;
                safeZ = fz / fLen;
            }
            else
            {
                double sx = inp.SelfPos.X - inp.TargetPos.X;
                double sz = inp.SelfPos.Z - inp.TargetPos.Z;
                double sLen = Math.Sqrt(sx * sx + sz * sz);
                if (sLen > 10.0)
                {
                    safeX = sx / sLen;
                    safeZ = sz / sLen;
                }
                else
                {
                    safeX = 0.0;
                    safeZ = 1.0;
                }
            }

            // Safe standoff range: outside short/medium AD, well inside 76 mm guided shell accuracy envelope.
            float maxR = inp.WeaponMaxRange > 1000f ? inp.WeaponMaxRange : 22000f;
            float minR = Math.Max(4000f, inp.WeaponMinRange + 1000f);
            float standoff = Clamp(maxR * 0.56f, Math.Max(MinStandoffMeters, minR), Math.Min(MaxStandoffMeters, maxR * 0.78f));

            // Center of the friendly-side racetrack.
            double centerX = inp.TargetPos.X + safeX * standoff;
            double centerZ = inp.TargetPos.Z + safeZ * standoff;

            // Tangent unit vector (T) perpendicular to safeDir:
            // In Unity XZ (x east, z north, y up), left of heading (tx, tz) is (-tz, tx).
            // For target (-safeX, -safeZ) to be on the LEFT of heading T: (-tz, tx) = (-safeX, -safeZ) => tx = -safeZ, tz = safeX.
            // If cannon is on the right instead of left, flip T.
            double tanX = inp.CannonOnLeft ? -safeZ : safeZ;
            double tanZ = inp.CannonOnLeft ? safeX : -safeX;

            // Endpoints of the racetrack on the friendly side.
            // EndA = start of UprightLeg / end of InvertedLeg (-T side); EndB = end of UprightLeg / start of InvertedLeg (+T side).
            var endA = new XZ(centerX - tanX * LegHalfLengthMeters, centerZ - tanZ * LegHalfLengthMeters);
            var endB = new XZ(centerX + tanX * LegHalfLengthMeters, centerZ + tanZ * LegHalfLengthMeters);
            // Outboard turnaround anchors shifted slightly further into friendly territory so turns never drift toward the target.
            var turnB = new XZ(endB.X + safeX * 1500.0 + tanX * 900.0, endB.Z + safeZ * 1500.0 + tanZ * 900.0);
            var turnA = new XZ(endA.X + safeX * 1500.0 - tanX * 900.0, endA.Z + safeZ * 1500.0 - tanZ * 900.0);

            // Safety gate for inverted flight (with hysteresis).
            bool canInvert = inp.AllowInverted && !inp.Evading && !inp.ShouldRtb && inp.TerrainUrgency <= 0.01f;
            if (state.InvertedLatched)
            {
                canInvert &= inp.SpeedMps >= ExitInvertedSpeedMps && inp.RadarAlt >= ExitInvertedAltMeters;
            }
            else
            {
                canInvert &= inp.SpeedMps >= MinInvertedSpeedMps && inp.RadarAlt >= MinInvertedAltMeters;
            }

            XZ dest;
            bool wantInverted = false;

            switch (state.Leg)
            {
                case GunshipLeg.Ingress:
                {
                    double distA = XZ.Distance(inp.SelfPos, endA);
                    double distB = XZ.Distance(inp.SelfPos, endB);
                    if (distA <= TurnReachMeters * 1.4f)
                    {
                        state.Leg = GunshipLeg.UprightLeg;
                        dest = endB;
                    }
                    else if (canInvert && distB <= TurnReachMeters * 1.4f)
                    {
                        state.Leg = GunshipLeg.InvertedLeg;
                        dest = endA;
                        wantInverted = true;
                    }
                    else
                    {
                        // Enter at the nearer end (prefer upright endA if inverted is disallowed or roughly equidistant).
                        dest = (canInvert && distB + 1200.0 < distA) ? endB : endA;
                    }
                    break;
                }

                case GunshipLeg.UprightLeg:
                {
                    if (XZ.Distance(inp.SelfPos, endB) <= TurnReachMeters)
                    {
                        state.Leg = GunshipLeg.TurnToInverted;
                        dest = turnB;
                    }
                    else
                    {
                        dest = endB;
                    }
                    break;
                }

                case GunshipLeg.TurnToInverted:
                {
                    if (XZ.Distance(inp.SelfPos, turnB) <= TurnReachMeters * 1.15f)
                    {
                        state.Leg = GunshipLeg.InvertedLeg;
                        dest = endA;
                        wantInverted = canInvert;
                    }
                    else
                    {
                        dest = turnB;
                    }
                    break;
                }

                case GunshipLeg.InvertedLeg:
                {
                    if (XZ.Distance(inp.SelfPos, endA) <= TurnReachMeters)
                    {
                        state.Leg = GunshipLeg.TurnToUpright;
                        dest = turnA;
                    }
                    else
                    {
                        dest = endA;
                        wantInverted = canInvert;
                    }
                    break;
                }

                case GunshipLeg.TurnToUpright:
                default:
                {
                    if (XZ.Distance(inp.SelfPos, turnA) <= TurnReachMeters * 1.15f)
                    {
                        state.Leg = GunshipLeg.UprightLeg;
                        dest = endB;
                    }
                    else
                    {
                        dest = turnA;
                    }
                    break;
                }
            }

            state.InvertedLatched = wantInverted;

            return new GunshipLoiterOutput
            {
                Destination = dest,
                DesiredAgl = DefaultLoiterAgl,
                WantInverted = wantInverted,
                Leg = state.Leg,
            };
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
