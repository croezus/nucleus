using System;

namespace Nucleus.Pure.Terrain
{
    /// <summary>
    /// 2.5D Digital Elevation Model (DEM) heightmap grid in global X/Z coordinates (pure C#, zero Unity dependencies).
    /// Heights are quantized to 0.1 m (<c>ushort</c>, 0..6553.5 m ASL; 0 = ocean sea level).
    /// Provides O(1) bilinear height queries, fast 2D DDA line-of-sight with Nuclear Option Earth curvature
    /// (<c>R = 6,371,000 m</c>), and missile trajectory ridge-clearance checks.
    /// </summary>
    public sealed class TerrainGrid
    {
        /// <summary>Height quantization step, metres per <c>ushort</c> unit (0.1 m, range 0..6553.5 m).</summary>
        public const float HeightScale = 0.1f;

        /// <summary>Inverse of <see cref="HeightScale"/>.</summary>
        public const float InvHeightScale = 10f;

        /// <summary>Earth radius used by Nuclear Option's <c>DetectorManager.EARTH_RADIUS</c>, metres.</summary>
        public const double EarthRadius = 6371000.0;

        private readonly ushort[] _heights;

        public TerrainGrid(string mapName, double originX, double originZ, float cellSize, int width, int height, ushort[] heights)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            if (!(cellSize > 0f)) throw new ArgumentOutOfRangeException(nameof(cellSize));
            if (heights == null || heights.Length != width * height)
            {
                throw new ArgumentException("Heights buffer length must equal width * height.", nameof(heights));
            }

            MapName = mapName ?? "";
            OriginX = originX;
            OriginZ = originZ;
            CellSize = cellSize;
            InvCellSize = 1.0 / cellSize;
            Width = width;
            Height = height;
            _heights = heights;

            ushort minRaw = ushort.MaxValue;
            ushort maxRaw = 0;
            for (int i = 0; i < heights.Length; i++)
            {
                ushort v = heights[i];
                if (v < minRaw) minRaw = v;
                if (v > maxRaw) maxRaw = v;
            }
            MinHeight = minRaw == ushort.MaxValue ? 0f : minRaw * HeightScale;
            MaxHeight = maxRaw * HeightScale;
        }

        public string MapName { get; }
        public double OriginX { get; }
        public double OriginZ { get; }
        public float CellSize { get; }
        public double InvCellSize { get; }
        public int Width { get; }
        public int Height { get; }
        public float MinHeight { get; }
        public float MaxHeight { get; }

        public float SizeX => Width * CellSize;
        public float SizeZ => Height * CellSize;
        public int CellCount => _heights.Length;

        /// <summary>Direct access to the quantized height array (index = <c>iz * Width + ix</c>) for serialization and export.</summary>
        public ushort[] RawData => _heights;

        /// <summary>Quantizes a height in metres ASL into a <c>ushort</c> decimetre value.</summary>
        public static ushort EncodeHeight(float meters)
        {
            if (!(meters > 0f))
            {
                return 0;
            }
            float scaled = meters * InvHeightScale + 0.5f;
            if (scaled >= ushort.MaxValue)
            {
                return ushort.MaxValue;
            }
            return (ushort)scaled;
        }

        /// <summary>Global X coordinate of cell centre <paramref name="ix"/>.</summary>
        public double CenterX(int ix) => OriginX + (ix + 0.5) * CellSize;

        /// <summary>Global Z coordinate of cell centre <paramref name="iz"/>.</summary>
        public double CenterZ(int iz) => OriginZ + (iz + 0.5) * CellSize;

        /// <summary>True when global coordinate (<paramref name="gx"/>, <paramref name="gz"/>) lies inside the grid bounds.</summary>
        public bool Contains(double gx, double gz)
        {
            double fx = (gx - OriginX) * InvCellSize;
            double fz = (gz - OriginZ) * InvCellSize;
            return fx >= 0.0 && fx < Width && fz >= 0.0 && fz < Height;
        }

        /// <summary>Height in metres ASL at cell (<paramref name="ix"/>, <paramref name="iz"/>); out-of-bounds returns 0 (sea level).</summary>
        public float CellHeight(int ix, int iz)
        {
            if ((uint)ix >= (uint)Width || (uint)iz >= (uint)Height)
            {
                return 0f;
            }
            return _heights[iz * Width + ix] * HeightScale;
        }

        /// <summary>O(1) bilinearly interpolated terrain height in metres ASL at global (<paramref name="gx"/>, <paramref name="gz"/>).</summary>
        public float SampleHeight(double gx, double gz)
        {
            double fx = (gx - OriginX) * InvCellSize - 0.5;
            double fz = (gz - OriginZ) * InvCellSize - 0.5;
            int x0 = (int)Math.Floor(fx);
            int z0 = (int)Math.Floor(fz);
            if (x0 < -1 || z0 < -1 || x0 >= Width || z0 >= Height)
            {
                return 0f;
            }
            float tx = (float)(fx - x0);
            float tz = (float)(fz - z0);

            int cx0 = Clamp(x0, Width - 1);
            int cx1 = Clamp(x0 + 1, Width - 1);
            int cz0 = Clamp(z0, Height - 1);
            int cz1 = Clamp(z0 + 1, Height - 1);

            float h00 = _heights[cz0 * Width + cx0] * HeightScale;
            float h10 = _heights[cz0 * Width + cx1] * HeightScale;
            float h01 = _heights[cz1 * Width + cx0] * HeightScale;
            float h11 = _heights[cz1 * Width + cx1] * HeightScale;

            float hx0 = h00 + (h10 - h00) * tx;
            float hx1 = h01 + (h11 - h01) * tx;
            return hx0 + (hx1 - hx0) * tz;
        }

        /// <summary>Maximum terrain height (m ASL) within <paramref name="radius"/> metres around (<paramref name="gx"/>, <paramref name="gz"/>).</summary>
        public float SampleMaxHeight(double gx, double gz, float radius)
        {
            if (!(radius > 0f))
            {
                return SampleHeight(gx, gz);
            }
            int x0 = Clamp((int)Math.Floor((gx - radius - OriginX) * InvCellSize), Width - 1);
            int x1 = Clamp((int)Math.Floor((gx + radius - OriginX) * InvCellSize), Width - 1);
            int z0 = Clamp((int)Math.Floor((gz - radius - OriginZ) * InvCellSize), Height - 1);
            int z1 = Clamp((int)Math.Floor((gz + radius - OriginZ) * InvCellSize), Height - 1);

            ushort maxRaw = 0;
            for (int iz = z0; iz <= z1; iz++)
            {
                int row = iz * Width;
                for (int ix = x0; ix <= x1; ix++)
                {
                    ushort v = _heights[row + ix];
                    if (v > maxRaw) maxRaw = v;
                }
            }
            return maxRaw * HeightScale;
        }

        /// <summary>Approximate terrain slope magnitude (rise/run, dimensionless) at global (<paramref name="gx"/>, <paramref name="gz"/>).</summary>
        public float SlopeAt(double gx, double gz)
        {
            int ix = (int)Math.Floor((gx - OriginX) * InvCellSize);
            int iz = (int)Math.Floor((gz - OriginZ) * InvCellSize);
            if ((uint)ix >= (uint)Width || (uint)iz >= (uint)Height)
            {
                return 0f;
            }
            int xm = ix > 0 ? ix - 1 : ix;
            int xp = ix + 1 < Width ? ix + 1 : ix;
            int zm = iz > 0 ? iz - 1 : iz;
            int zp = iz + 1 < Height ? iz + 1 : iz;

            float dx = (_heights[iz * Width + xp] - _heights[iz * Width + xm]) * HeightScale / ((xp - xm) * CellSize);
            float dz = (_heights[zp * Width + ix] - _heights[zm * Width + ix]) * HeightScale / ((zp - zm) * CellSize);
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        /// Fast 2D Amanatides-Woo DDA line-of-sight check between global 3D points A and B.
        /// Matches Nuclear Option's <c>DetectorManager</c> Earth curvature (<c>R = 6,371,000 m</c>) when <paramref name="earthCurvature"/> is true.
        /// Zero allocations; typically 1-3 microseconds per query.
        /// </summary>
        public bool HasLineOfSight(
            double ax, float ay, double az,
            double bx, float by, double bz,
            bool earthCurvature = true,
            float margin = 5f,
            double earthRadius = EarthRadius)
        {
            double dx = bx - ax;
            double dz = bz - az;
            double distSq = dx * dx + dz * dz;
            if (distSq < 1.0)
            {
                return true;
            }
            double dist = Math.Sqrt(distSq);

            if (earthCurvature)
            {
                // Exact horizon check matching DetectorManager.RequestRadarCheck: sqrt(2*R*y1) + sqrt(2*R*y2).
                double h1 = ay > 0f ? Math.Sqrt(2.0 * earthRadius * ay) : 0.0;
                double h2 = by > 0f ? Math.Sqrt(2.0 * earthRadius * by) : 0.0;
                if (h1 + h2 < dist)
                {
                    return false;
                }
            }

            // Quick reject if ray is completely above MaxHeight + curvature bulge + margin.
            double bulgePeak = earthCurvature ? distSq / (8.0 * earthRadius) : 0.0;
            float minEndY = ay < by ? ay : by;
            if (minEndY > MaxHeight + bulgePeak + margin)
            {
                return true;
            }

            double distSqOver2R = earthCurvature ? distSq / (2.0 * earthRadius) : 0.0;
            double fx0 = (ax - OriginX) * InvCellSize;
            double fz0 = (az - OriginZ) * InvCellSize;
            double fx1 = (bx - OriginX) * InvCellSize;
            double fz1 = (bz - OriginZ) * InvCellSize;

            int ix = (int)Math.Floor(fx0);
            int iz = (int)Math.Floor(fz0);
            int endIx = (int)Math.Floor(fx1);
            int endIz = (int)Math.Floor(fz1);

            if (ix == endIx && iz == endIz)
            {
                return true;
            }

            double dgx = fx1 - fx0;
            double dgz = fz1 - fz0;
            int stepX = dgx > 0.0 ? 1 : dgx < 0.0 ? -1 : 0;
            int stepZ = dgz > 0.0 ? 1 : dgz < 0.0 ? -1 : 0;

            double tDeltaX = stepX != 0 ? Math.Abs(1.0 / dgx) : double.PositiveInfinity;
            double tDeltaZ = stepZ != 0 ? Math.Abs(1.0 / dgz) : double.PositiveInfinity;

            double tMaxX = stepX > 0 ? (Math.Floor(fx0) + 1.0 - fx0) * tDeltaX
                         : stepX < 0 ? (fx0 - Math.Floor(fx0)) * tDeltaX
                         : double.PositiveInfinity;
            double tMaxZ = stepZ > 0 ? (Math.Floor(fz0) + 1.0 - fz0) * tDeltaZ
                         : stepZ < 0 ? (fz0 - Math.Floor(fz0)) * tDeltaZ
                         : double.PositiveInfinity;

            float dy = by - ay;
            int maxSteps = Math.Abs(endIx - ix) + Math.Abs(endIz - iz) + 2;

            for (int step = 0; step < maxSteps; step++)
            {
                double tNext;
                if (tMaxX < tMaxZ)
                {
                    tNext = tMaxX;
                    tMaxX += tDeltaX;
                    ix += stepX;
                }
                else
                {
                    tNext = tMaxZ;
                    tMaxZ += tDeltaZ;
                    iz += stepZ;
                }

                if (tNext >= 0.999)
                {
                    break;
                }

                // Skip the immediate endpoint cell to avoid ground-site self-occlusion.
                if (ix == endIx && iz == endIz)
                {
                    break;
                }

                if ((uint)ix < (uint)Width && (uint)iz < (uint)Height)
                {
                    // The ray is in this cell from tNext to tExit (a zero-length visit is only a corner touched on the way).
                    double tExit = Math.Min(Math.Min(tMaxX, tMaxZ), 1.0);
                    double tMid = 0.5 * (tNext + tExit);
                    if (tExit - tNext > 1e-9 && tMid > 0.001 && tMid < 0.999)
                    {
                        float h = _heights[iz * Width + ix] * HeightScale;
                        if (h > 0f)
                        {
                            double bulge = earthCurvature ? tMid * (1.0 - tMid) * distSqOver2R : 0.0;
                            float rayY = ay + dy * (float)tMid;
                            if (h + (float)bulge + margin > rayY)
                            {
                                return false;
                            }
                        }
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// The lowest altitude (m ASL) at (<paramref name="bx"/>, <paramref name="bz"/>) that A sees: <see cref="HasLineOfSight"/> is true
        /// for a target at or above it and false below. One ray for every altitude. <c>-∞</c> = everything is visible.
        /// </summary>
        public float MinVisibleHeight(double ax, float ay, double az, double bx, double bz, bool earthCurvature = true, float margin = 5f,
            double earthRadius = EarthRadius)
        {
            double dx = bx - ax;
            double dz = bz - az;
            double distSq = dx * dx + dz * dz;
            if (distSq < 1.0)
            {
                return float.NegativeInfinity;
            }
            double min = double.NegativeInfinity;
            double distSqOver2R = 0.0;
            if (earthCurvature)
            {
                distSqOver2R = distSq / (2.0 * earthRadius);
                double beyond = Math.Sqrt(distSq) - (ay > 0f ? Math.Sqrt(2.0 * earthRadius * ay) : 0.0);
                if (beyond > 0.0)
                {
                    min = beyond * beyond / (2.0 * earthRadius); // the target's own horizon has to cover the rest
                }
            }

            double fx0 = (ax - OriginX) * InvCellSize;
            double fz0 = (az - OriginZ) * InvCellSize;
            double fx1 = (bx - OriginX) * InvCellSize;
            double fz1 = (bz - OriginZ) * InvCellSize;
            int ix = (int)Math.Floor(fx0);
            int iz = (int)Math.Floor(fz0);
            int endIx = (int)Math.Floor(fx1);
            int endIz = (int)Math.Floor(fz1);
            if (ix == endIx && iz == endIz)
            {
                return (float)min;
            }

            // The same cell walk as HasLineOfSight.
            double dgx = fx1 - fx0;
            double dgz = fz1 - fz0;
            int stepX = dgx > 0.0 ? 1 : dgx < 0.0 ? -1 : 0;
            int stepZ = dgz > 0.0 ? 1 : dgz < 0.0 ? -1 : 0;
            double tDeltaX = stepX != 0 ? Math.Abs(1.0 / dgx) : double.PositiveInfinity;
            double tDeltaZ = stepZ != 0 ? Math.Abs(1.0 / dgz) : double.PositiveInfinity;
            double tMaxX = stepX > 0 ? (Math.Floor(fx0) + 1.0 - fx0) * tDeltaX
                         : stepX < 0 ? (fx0 - Math.Floor(fx0)) * tDeltaX
                         : double.PositiveInfinity;
            double tMaxZ = stepZ > 0 ? (Math.Floor(fz0) + 1.0 - fz0) * tDeltaZ
                         : stepZ < 0 ? (fz0 - Math.Floor(fz0)) * tDeltaZ
                         : double.PositiveInfinity;
            int maxSteps = Math.Abs(endIx - ix) + Math.Abs(endIz - iz) + 2;
            ushort[] heights = _heights;
            int width = Width;
            int height = Height;
            double eye = ay - (double)margin;
            for (int step = 0; step < maxSteps; step++)
            {
                double tNext;
                if (tMaxX < tMaxZ)
                {
                    tNext = tMaxX;
                    tMaxX += tDeltaX;
                    ix += stepX;
                }
                else
                {
                    tNext = tMaxZ;
                    tMaxZ += tDeltaZ;
                    iz += stepZ;
                }
                if (tNext >= 0.999 || (ix == endIx && iz == endIz))
                {
                    break;
                }
                if ((uint)ix >= (uint)width || (uint)iz >= (uint)height)
                {
                    continue;
                }
                ushort raw = heights[iz * width + ix];
                if (raw == 0)
                {
                    continue;
                }
                double tExit = tMaxX < tMaxZ ? tMaxX : tMaxZ;
                if (tExit > 1.0)
                {
                    tExit = 1.0;
                }
                double t = 0.5 * (tNext + tExit);
                if (tExit - tNext > 1e-9 && t > 0.001 && t < 0.999)
                {
                    // Blocked while h + bulge + margin > ay + (by - ay) * t, so visible from by = ay + (h + bulge + margin - ay) / t.
                    double rise = raw * HeightScale + t * (1.0 - t) * distSqOver2R - eye;
                    if (rise > (min - ay) * t)
                    {
                        min = ay + rise / t;
                    }
                }
            }
            return (float)min;
        }

        /// <summary>
        /// Checks a straight or lofted missile trajectory from A to B against the terrain DEM.
        /// Loft profile is <c>4 * loftPeakMeters * t * (1 - t)</c> (0 = straight line).
        /// Returns <c>0</c> if the path is clear; otherwise returns the minimum launch/pop-up altitude (m ASL) needed to clear the
        /// highest blocking ridge along the path (ignoring the first and last <paramref name="endpointSkipMeters"/>).
        /// </summary>
        public float BlockingRidgeHeight(
            double ax, float ay, double az,
            double bx, float by, double bz,
            float loftPeakMeters,
            float clearanceMeters = 45f,
            float endpointSkipMeters = 150f,
            bool earthCurvature = false)
        {
            double dx = bx - ax;
            double dz = bz - az;
            double distSq = dx * dx + dz * dz;
            if (distSq < 100.0)
            {
                return 0f;
            }
            double dist = Math.Sqrt(distSq);
            double tSkip = Math.Min(0.25, endpointSkipMeters / dist);
            double distSqOver2R = earthCurvature ? distSq / (2.0 * EarthRadius) : 0.0;

            double fx0 = (ax - OriginX) * InvCellSize;
            double fz0 = (az - OriginZ) * InvCellSize;
            double fx1 = (bx - OriginX) * InvCellSize;
            double fz1 = (bz - OriginZ) * InvCellSize;

            int ix = (int)Math.Floor(fx0);
            int iz = (int)Math.Floor(fz0);
            int endIx = (int)Math.Floor(fx1);
            int endIz = (int)Math.Floor(fz1);

            double dgx = fx1 - fx0;
            double dgz = fz1 - fz0;
            int stepX = dgx > 0.0 ? 1 : dgx < 0.0 ? -1 : 0;
            int stepZ = dgz > 0.0 ? 1 : dgz < 0.0 ? -1 : 0;

            double tDeltaX = stepX != 0 ? Math.Abs(1.0 / dgx) : double.PositiveInfinity;
            double tDeltaZ = stepZ != 0 ? Math.Abs(1.0 / dgz) : double.PositiveInfinity;

            double tMaxX = stepX > 0 ? (Math.Floor(fx0) + 1.0 - fx0) * tDeltaX
                         : stepX < 0 ? (fx0 - Math.Floor(fx0)) * tDeltaX
                         : double.PositiveInfinity;
            double tMaxZ = stepZ > 0 ? (Math.Floor(fz0) + 1.0 - fz0) * tDeltaZ
                         : stepZ < 0 ? (fz0 - Math.Floor(fz0)) * tDeltaZ
                         : double.PositiveInfinity;

            float dy = by - ay;
            float maxRequiredLaunchY = 0f;
            int maxSteps = Math.Abs(endIx - ix) + Math.Abs(endIz - iz) + 2;

            for (int step = 0; step < maxSteps; step++)
            {
                double tNext;
                if (tMaxX < tMaxZ)
                {
                    tNext = tMaxX;
                    tMaxX += tDeltaX;
                    ix += stepX;
                }
                else
                {
                    tNext = tMaxZ;
                    tMaxZ += tDeltaZ;
                    iz += stepZ;
                }

                if (tNext >= 1.0)
                {
                    break;
                }

                // The trajectory is in this cell from tNext to tExit.
                double tExit = Math.Min(Math.Min(tMaxX, tMaxZ), 1.0);
                double tMid = 0.5 * (tNext + tExit);
                if (tExit - tNext > 1e-9 && tMid >= tSkip && tMid <= 1.0 - tSkip && (uint)ix < (uint)Width && (uint)iz < (uint)Height)
                {
                    float h = _heights[iz * Width + ix] * HeightScale;
                    if (h > 0f)
                    {
                        double bulge = earthCurvature ? tMid * (1.0 - tMid) * distSqOver2R : 0.0;
                        float loft = loftPeakMeters > 0f ? (float)(4.0 * loftPeakMeters * tMid * (1.0 - tMid)) : 0f;
                        float trajY = ay + dy * (float)tMid + loft;
                        float neededY = h + (float)bulge + clearanceMeters;
                        if (neededY > trajY)
                        {
                            // Solve for launch altitude ay' such that ay'*(1-t) + by*t + loft >= neededY.
                            // A ridge close to B needs a very high launch; the caller decides whether that is in reach.
                            float reqLaunch = (neededY - by * (float)tMid - loft) / (float)(1.0 - tMid);
                            if (reqLaunch > maxRequiredLaunchY)
                            {
                                maxRequiredLaunchY = reqLaunch;
                            }
                        }
                    }
                }
            }
            return maxRequiredLaunchY;
        }

        /// <summary>Maximum terrain elevation (m ASL) encountered along the 2D segment from A to B.</summary>
        public float SegmentMaxHeight(double ax, double az, double bx, double bz)
        {
            double fx0 = (ax - OriginX) * InvCellSize;
            double fz0 = (az - OriginZ) * InvCellSize;
            double fx1 = (bx - OriginX) * InvCellSize;
            double fz1 = (bz - OriginZ) * InvCellSize;

            int ix = (int)Math.Floor(fx0);
            int iz = (int)Math.Floor(fz0);
            int endIx = (int)Math.Floor(fx1);
            int endIz = (int)Math.Floor(fz1);

            ushort maxRaw = 0;
            if ((uint)ix < (uint)Width && (uint)iz < (uint)Height)
            {
                maxRaw = _heights[iz * Width + ix];
            }
            if (ix == endIx && iz == endIz)
            {
                return maxRaw * HeightScale;
            }

            double dgx = fx1 - fx0;
            double dgz = fz1 - fz0;
            int stepX = dgx > 0.0 ? 1 : dgx < 0.0 ? -1 : 0;
            int stepZ = dgz > 0.0 ? 1 : dgz < 0.0 ? -1 : 0;

            double tDeltaX = stepX != 0 ? Math.Abs(1.0 / dgx) : double.PositiveInfinity;
            double tDeltaZ = stepZ != 0 ? Math.Abs(1.0 / dgz) : double.PositiveInfinity;

            double tMaxX = stepX > 0 ? (Math.Floor(fx0) + 1.0 - fx0) * tDeltaX
                         : stepX < 0 ? (fx0 - Math.Floor(fx0)) * tDeltaX
                         : double.PositiveInfinity;
            double tMaxZ = stepZ > 0 ? (Math.Floor(fz0) + 1.0 - fz0) * tDeltaZ
                         : stepZ < 0 ? (fz0 - Math.Floor(fz0)) * tDeltaZ
                         : double.PositiveInfinity;

            int maxSteps = Math.Abs(endIx - ix) + Math.Abs(endIz - iz) + 2;
            for (int step = 0; step < maxSteps; step++)
            {
                if (tMaxX < tMaxZ)
                {
                    tMaxX += tDeltaX;
                    ix += stepX;
                }
                else
                {
                    tMaxZ += tDeltaZ;
                    iz += stepZ;
                }
                if ((uint)ix < (uint)Width && (uint)iz < (uint)Height)
                {
                    ushort v = _heights[iz * Width + ix];
                    if (v > maxRaw) maxRaw = v;
                }
                if (ix == endIx && iz == endIz)
                {
                    break;
                }
            }
            return maxRaw * HeightScale;
        }

        private static int Clamp(int v, int max) => v < 0 ? 0 : v > max ? max : v;
    }
}
