using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Airfield
{
    /// <summary>Places at an airbase where a vehicle may stand without blocking a taxiway or a runway (TX10).</summary>
    public sealed class ParkingSpot
    {
        /// <summary>Metres to the centreline of a taxiway, or to the edge of a runway.</summary>
        public const float Clearance = 35f;
        private const float FirstRing = 40f;
        private const float LastRing = 160f;
        private const float RingStep = 20f;
        private const int Directions = 16;

        private struct Line
        {
            public TaxiPoint Start;
            public float DirX;
            public float DirZ;
            public float Length;
            public float Clear;
        }

        private readonly List<Line> _lines = new List<Line>();

        /// <summary>A piece of a taxiway (half width 0) or a runway.</summary>
        public void Add(TaxiPoint a, TaxiPoint b, float halfWidth)
        {
            float dx = b.X - a.X;
            float dz = b.Z - a.Z;
            float length = (float)Math.Sqrt(dx * dx + dz * dz);
            if (length > 0.1f)
            {
                _lines.Add(new Line { Start = a, DirX = dx / length, DirZ = dz / length, Length = length, Clear = Clearance + halfWidth });
            }
        }

        public bool IsClear(float x, float z)
        {
            foreach (Line line in _lines)
            {
                if (QuickStrips.ToSegment(x, z, line.Start, line.DirX, line.DirZ, line.Length) < line.Clear)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>The nearest clear place that is <paramref name="usable"/> (ground, way to it).</summary>
        public bool TryFind(float x, float z, Func<float, float, bool> usable, out float spotX, out float spotZ)
        {
            for (float r = FirstRing; r <= LastRing; r += RingStep)
            {
                for (int i = 0; i < Directions; i++)
                {
                    double angle = i * 2.0 * Math.PI / Directions;
                    spotX = x + r * (float)Math.Sin(angle);
                    spotZ = z + r * (float)Math.Cos(angle);
                    if (IsClear(spotX, spotZ) && usable(spotX, spotZ))
                    {
                        return true;
                    }
                }
            }
            spotX = x;
            spotZ = z;
            return false;
        }
    }
}
