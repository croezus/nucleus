using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Terrain;
using UnityEngine;

namespace Nucleus.AI.Terrain
{
    /// <summary>
    /// On-demand Wavefront <c>.obj</c> 3D mesh exporter for Nuclear Option maps (<c>BepInEx\Nucleus logs\exports\</c>):
    /// <list type="bullet">
    /// <item><see cref="ExportDemObj"/>: exports a clean regular 3D heightfield mesh directly from the baked <see cref="TerrainGrid"/>.</item>
    /// <item><see cref="ExportRawCollidersObj"/>: exports the raw 1:1 3D <see cref="MeshCollider"/> / <see cref="MeshFilter"/> static terrain geometry.</item>
    /// </list>
    /// </summary>
    internal static class TerrainExporter
    {
        public static string ExportDirectory => ModFolder.Sub("exports");

        public static string LastResult { get; private set; } = "";

        /// <summary>Exports the baked DEM heightmap as a clean Wavefront <c>.obj</c> 3D mesh in global metres.</summary>
        public static bool ExportDemObj(out string path)
        {
            path = null;
            TerrainGrid g = TerrainMap.Grid;
            if (g == null)
            {
                LastResult = "DEM not ready yet.";
                return false;
            }
            try
            {
                long t0 = Stopwatch.GetTimestamp();
                Directory.CreateDirectory(ExportDirectory);
                string fileName = SafeName(g.MapName) + "_dem_" + Mathf.RoundToInt(g.CellSize) + "m.obj";
                path = Path.Combine(ExportDirectory, fileName);

                int w = g.Width;
                int h = g.Height;
                ushort[] raw = g.RawData;

                using (var sw = new StreamWriter(path, false, Encoding.ASCII, 65536))
                {
                    sw.WriteLine("# Project Nucleus DEM 3D Mesh Export");
                    sw.WriteLine("# Map: " + g.MapName + " | Grid: " + w + "x" + h + " | Cell: " + F(g.CellSize) + "m");
                    sw.WriteLine("o " + SafeName(g.MapName) + "_DEM");

                    for (int iz = 0; iz < h; iz++)
                    {
                        double z = g.CenterZ(iz);
                        int row = iz * w;
                        for (int ix = 0; ix < w; ix++)
                        {
                            double x = g.CenterX(ix);
                            float y = raw[row + ix] * TerrainGrid.HeightScale;
                            sw.Write("v ");
                            sw.Write(D(x));
                            sw.Write(' ');
                            sw.Write(F(y));
                            sw.Write(' ');
                            sw.WriteLine(D(z));
                        }
                    }

                    long tris = 0;
                    for (int iz = 0; iz < h - 1; iz++)
                    {
                        int row0 = iz * w + 1; // OBJ indices are 1-based
                        int row1 = (iz + 1) * w + 1;
                        for (int ix = 0; ix < w - 1; ix++)
                        {
                            int a = row0 + ix;
                            int b = row0 + ix + 1;
                            int c = row1 + ix;
                            int d = row1 + ix + 1;
                            sw.Write("f "); sw.Write(a); sw.Write(' '); sw.Write(c); sw.Write(' '); sw.WriteLine(b);
                            sw.Write("f "); sw.Write(b); sw.Write(' '); sw.Write(c); sw.Write(' '); sw.WriteLine(d);
                            tris += 2;
                        }
                    }
                    double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    LastResult = "DEM OBJ saved (" + (w * h) + " verts, " + tris + " tris, " + F((float)ms) + " ms): " + fileName;
                    ModLog.Info(Subsystem.Core, LastResult + " -> " + path);
                    return true;
                }
            }
            catch (Exception e)
            {
                LastResult = "DEM OBJ export failed: " + e.Message;
                ModLog.Error(Subsystem.Core, LastResult);
                return false;
            }
        }

        /// <summary>
        /// Exports all readable raw static terrain <see cref="MeshCollider"/> (and fallback <see cref="MeshFilter"/>)
        /// meshes under <c>LevelInfo.LoadedMapSettings</c> into a global-coordinate Wavefront <c>.obj</c> file.
        /// </summary>
        public static bool ExportRawCollidersObj(out string path)
        {
            path = null;
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            MapSettings settings = level != null ? level.LoadedMapSettings : null;
            if (settings == null)
            {
                LastResult = "No LoadedMapSettings active.";
                return false;
            }
            try
            {
                long t0 = Stopwatch.GetTimestamp();
                Directory.CreateDirectory(ExportDirectory);
                string mapName = SafeName(MapInfo.MapName);
                string fileName = mapName + "_raw_terrain.obj";
                path = Path.Combine(ExportDirectory, fileName);

                var seenTransforms = new HashSet<int>();
                var items = new List<(Transform tr, Mesh mesh, string name)>(64);
                int skippedUnreadable = 0;

                MeshCollider[] colliders = settings.GetComponentsInChildren<MeshCollider>(includeInactive: false);
                for (int i = 0; i < colliders.Length; i++)
                {
                    MeshCollider mc = colliders[i];
                    if (mc == null || !mc.enabled || mc.gameObject.layer != PhysicsLayers.Statics)
                    {
                        continue;
                    }
                    Mesh mesh = mc.sharedMesh;
                    if (mesh == null || mesh.vertexCount == 0)
                    {
                        continue;
                    }
                    if (!mesh.isReadable)
                    {
                        skippedUnreadable++;
                        continue;
                    }
                    seenTransforms.Add(mc.transform.GetInstanceID());
                    items.Add((mc.transform, mesh, mc.name));
                }

                // Also include readable static MeshFilters without a MeshCollider already added.
                MeshFilter[] filters = settings.GetComponentsInChildren<MeshFilter>(includeInactive: false);
                for (int i = 0; i < filters.Length; i++)
                {
                    MeshFilter mf = filters[i];
                    if (mf == null || mf.gameObject.layer != PhysicsLayers.Statics)
                    {
                        continue;
                    }
                    if (seenTransforms.Contains(mf.transform.GetInstanceID()))
                    {
                        continue;
                    }
                    Mesh mesh = mf.sharedMesh;
                    if (mesh == null || mesh.vertexCount == 0)
                    {
                        continue;
                    }
                    if (!mesh.isReadable)
                    {
                        skippedUnreadable++;
                        continue;
                    }
                    seenTransforms.Add(mf.transform.GetInstanceID());
                    items.Add((mf.transform, mesh, mf.name));
                }

                if (items.Count == 0)
                {
                    LastResult = "No readable raw meshes found (skipped " + skippedUnreadable + " GPU-only). Use Export DEM (.obj).";
                    ModLog.Warn(Subsystem.Core, LastResult);
                    return false;
                }

                long totalVerts = 0;
                long totalTris = 0;
                int vertexOffset = 1; // OBJ is 1-based

                using (var sw = new StreamWriter(path, false, Encoding.ASCII, 65536))
                {
                    sw.WriteLine("# Project Nucleus Raw 3D Terrain Mesh Export");
                    sw.WriteLine("# Map: " + MapInfo.MapName + " | Meshes: " + items.Count + " | Skipped GPU-only: " + skippedUnreadable);

                    for (int m = 0; m < items.Count; m++)
                    {
                        Transform tr = items[m].tr;
                        Mesh mesh = items[m].mesh;
                        Vector3[] verts = mesh.vertices;
                        int[] tris = mesh.triangles;
                        if (verts == null || verts.Length == 0 || tris == null || tris.Length < 3)
                        {
                            continue;
                        }

                        sw.Write("o ");
                        sw.WriteLine(SafeName(items[m].name) + "_" + m);

                        Matrix4x4 l2w = tr.localToWorldMatrix;
                        for (int i = 0; i < verts.Length; i++)
                        {
                            GlobalPosition gp = l2w.MultiplyPoint3x4(verts[i]).ToGlobalPosition();
                            sw.Write("v ");
                            sw.Write(F(gp.x));
                            sw.Write(' ');
                            sw.Write(F(gp.y));
                            sw.Write(' ');
                            sw.WriteLine(F(gp.z));
                        }

                        for (int i = 0; i < tris.Length; i += 3)
                        {
                            sw.Write("f ");
                            sw.Write(tris[i] + vertexOffset);
                            sw.Write(' ');
                            sw.Write(tris[i + 1] + vertexOffset);
                            sw.Write(' ');
                            sw.WriteLine(tris[i + 2] + vertexOffset);
                        }

                        vertexOffset += verts.Length;
                        totalVerts += verts.Length;
                        totalTris += tris.Length / 3;
                    }
                }

                double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                LastResult = "Raw OBJ saved (" + items.Count + " meshes, " + totalVerts + " verts, " + totalTris
                    + " tris, skipped " + skippedUnreadable + ", " + F((float)ms) + " ms): " + fileName;
                ModLog.Info(Subsystem.Core, LastResult + " -> " + path);
                return true;
            }
            catch (Exception e)
            {
                LastResult = "Raw OBJ export failed: " + e.Message;
                ModLog.Error(Subsystem.Core, LastResult);
                return false;
            }
        }

        private static string SafeName(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "map";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            }
            string r = sb.ToString().Trim('_');
            return r.Length > 0 ? r : "map";
        }

        private static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        private static string D(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
