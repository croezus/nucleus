using System;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Brain
{
    public enum HeloSightKind : byte
    {
        /// <summary>The terrain map offers nothing: the plain pop-up of <see cref="HeloTactics.ComputeNoeAltitude"/>.</summary>
        None = 0,
        /// <summary>The target comes into sight from here at <see cref="HeloSightState.Agl"/>.</summary>
        Climb = 1,
        /// <summary>Too high a ridge: fly low to a place from which a normal pop-up sees the target.</summary>
        Move = 2,
    }

    /// <summary>One look (1 Hz) of a helicopter at the ground between it and its ground target. Global metres.</summary>
    public struct HeloSightInput
    {
        public float Now;
        public uint TargetId;
        public double OwnX;
        public double OwnZ;
        public float RadarAlt;
        public double TargetX;
        public float TargetY;
        public double TargetZ;
        public float MinRange;
        public float MaxRange;
        /// <summary>The game's own line of sight: it decides, the 100 m map only plans.</summary>
        public bool HasLos;
    }

    public struct HeloSightState
    {
        public uint TargetId;
        public HeloSightKind Kind;
        /// <summary>Height above the ground to fly, m (of <see cref="HeloSightKind.Climb"/>).</summary>
        public float Agl;
        public double X;
        public double Z;
        /// <summary>Added because the game saw nothing from the height the map gave, m.</summary>
        public float Extra;
        public float BlindSince;
        /// <summary>The game had the target in sight at the last look (kept by the caller, for the trace).</summary>
        public bool Seen;
    }

    /// <summary>From which height, or from which place nearby, an attack helicopter sees its target over the terrain (HT1).</summary>
    public static class HeloSight
    {
        /// <summary>Over the line of sight: the game looks from 5 m under the helicopter.</summary>
        public const float ClearMeters = 10f;
        /// <summary>The ray starts this high over the target: the map keeps 5 m from the ground, and its cells are off by a few metres.</summary>
        public const float TargetEyeMeters = 10f;
        public const float RaiseMeters = 20f;
        public const float RaiseSeconds = 2f;
        /// <summary>This close to the chosen place it pops up if it can, m.</summary>
        public const float ArriveMeters = 250f;
        /// <summary>HT3: a pop-up already begun goes on up to here, m; a new one starts only up to <see cref="HeloTactics.PopUpMaxMeters"/>.</summary>
        public const float HoldMaxMeters = 220f;
        /// <summary>On the way to a place only a pop-up this low is worth stopping for, m.</summary>
        public const float SureMeters = 130f;
        /// <summary>A little more height from where it already is beats sinking and flying off, m.</summary>
        public const float TopUpMeters = 30f;
        /// <summary>This close there is nothing left to fly to: another place is looked for, m.</summary>
        public const float AtPlaceMeters = 100f;
        private const int Bearings = 16;
        private static readonly float[] Distances = { 500f, 1000f, 1500f, 2000f, 3000f };

        /// <summary>Height above the ground at (x, z) from which the target is seen, m.</summary>
        public static float SightAgl(TerrainGrid dem, double tx, float ty, double tz, double x, double z)
        {
            float lowest = dem.MinVisibleHeight(tx, ty + TargetEyeMeters, tz, x, z);
            return Math.Max(0f, lowest - Math.Max(0f, dem.SampleHeight(x, z))) + ClearMeters;
        }

        public static void Step(TerrainGrid dem, in HeloSightInput q, ref HeloSightState st)
        {
            if (st.TargetId != q.TargetId)
            {
                st = new HeloSightState { TargetId = q.TargetId, BlindSince = q.Now };
            }
            float here = SightAgl(dem, q.TargetX, q.TargetY, q.TargetZ, q.OwnX, q.OwnZ);
            double toPlace = st.Kind == HeloSightKind.Move ? Flat(st.X - q.OwnX, st.Z - q.OwnZ) : 0.0;
            if (q.HasLos || here <= ClimbLimit(in q, st.Kind, toPlace))
            {
                float top = here > HeloTactics.PopUpMaxMeters ? HoldMaxMeters : HeloTactics.PopUpMaxMeters;
                float want = Math.Min(top, Math.Max(HeloTactics.NoeCruiseMeters, here) + st.Extra);
                if (q.HasLos || st.Kind != HeloSightKind.Climb || q.RadarAlt < want - 5f)
                {
                    st.BlindSince = q.Now;
                }
                else if (q.Now - st.BlindSince >= RaiseSeconds)
                {
                    st.BlindSince = q.Now;
                    st.Extra = Math.Min(HeloTactics.PopUpMaxMeters, st.Extra + RaiseMeters);
                    want = Math.Min(top, want + RaiseMeters);
                }
                st.Kind = HeloSightKind.Climb;
                st.Agl = want;
                return;
            }
            if (st.Kind == HeloSightKind.Move && toPlace > AtPlaceMeters && Serves(dem, in q, st.X, st.Z))
            {
                return;
            }
            st.Kind = HeloSightKind.None;
            st.Extra = 0f;
            for (int d = 0; d < Distances.Length && st.Kind == HeloSightKind.None; d++)
            {
                float lowest = float.MaxValue;
                for (int i = 0; i < Bearings; i++)
                {
                    double a = i * 2.0 * Math.PI / Bearings;
                    double x = q.OwnX + Math.Sin(a) * Distances[d];
                    double z = q.OwnZ + Math.Cos(a) * Distances[d];
                    if (!Serves(dem, in q, x, z))
                    {
                        continue;
                    }
                    float agl = SightAgl(dem, q.TargetX, q.TargetY, q.TargetZ, x, z);
                    if (agl < lowest)
                    {
                        lowest = agl;
                        st.Kind = HeloSightKind.Move;
                        st.X = x;
                        st.Z = z;
                    }
                }
            }
        }

        /// <summary>
        /// Up to which needed height it pops up here. The need changes by tens of metres from one map cell to the next, so what it does
        /// already counts: one limit for all made it climb and leave in turns (HT3).
        /// </summary>
        private static float ClimbLimit(in HeloSightInput q, HeloSightKind kind, double toPlace)
        {
            if (kind == HeloSightKind.Climb || (kind == HeloSightKind.Move && toPlace <= ArriveMeters))
            {
                return HoldMaxMeters;
            }
            return kind == HeloSightKind.Move
                ? SureMeters
                : Math.Max(HeloTactics.PopUpMaxMeters, Math.Min(HoldMaxMeters, q.RadarAlt + TopUpMeters));
        }

        private static bool Serves(TerrainGrid dem, in HeloSightInput q, double x, double z)
        {
            double range = Flat(q.TargetX - x, q.TargetZ - z);
            return dem.Contains(x, z) && range >= q.MinRange && range <= q.MaxRange
                && SightAgl(dem, q.TargetX, q.TargetY, q.TargetZ, x, z) <= HeloTactics.PopUpMaxMeters;
        }

        private static double Flat(double x, double z) => Math.Sqrt(x * x + z * z);
    }
}
