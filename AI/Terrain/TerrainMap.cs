using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Terrain;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace Nucleus.AI.Terrain
{
    /// <summary>
    /// Runtime Digital Elevation Model (DEM) manager for the active Nuclear Option map.
    /// Loads a cached binary <c>.dem</c> from <c>BepInEx\Nucleus logs\terrain\</c> in &lt; 3 ms, or bakes one incrementally
    /// from the map's raw 3D <c>PhysicsLayers.StaticsMask</c> colliders using multi-threaded <see cref="RaycastCommand.ScheduleBatch"/>
    /// across frames and caches it for all future sessions.
    /// </summary>
    internal static class TerrainMap
    {
        private const float RayStartY = 6500f;
        private const float RayLength = 6600f;

        private static TerrainGrid _grid;
        private static string _loadedKey;
        private static float _loadedCell;
        private static bool _baking;
        private static int _bakeWidth;
        private static int _bakeHeight;
        private static double _bakeOriginX;
        private static double _bakeOriginZ;
        private static float _bakeCell;
        private static string _bakeMapName;
        private static string _bakeCachePath;
        private static ushort[] _bakeBuffer;
        private static int _bakeCursor;
        private static long _bakeStartTicks;
        private static int _bakeFrames;
        private static int _version;
        /// <summary>A cache that did not fit the game was baked again; not a second time before the scene ends.</summary>
        private static bool _rebakedStale;

        private static NativeArray<RaycastCommand> _commands;
        private static NativeArray<RaycastHit> _hits;
        private static int _nativeCap;

        public static TerrainGrid Grid => TerrainConfig.On ? _grid : null;

        public static bool IsReady => TerrainConfig.On && _grid != null;

        public static bool IsBaking => _baking;

        public static int Version => _version;

        public static float BakeProgress => _baking && _bakeBuffer != null && _bakeBuffer.Length > 0
            ? (float)_bakeCursor / _bakeBuffer.Length
            : (_grid != null ? 1f : 0f);

        public static string CacheDirectory => ModFolder.Sub("terrain");

        public static string StatusSummary()
        {
            if (!TerrainConfig.On)
            {
                return "disabled";
            }
            if (_baking && _bakeBuffer != null)
            {
                float pct = 100f * _bakeCursor / Math.Max(1, _bakeBuffer.Length);
                return "baking " + _bakeMapName + " @" + F(_bakeCell, "0") + "m (" + F(pct, "0") + "%)";
            }
            if (_grid != null)
            {
                return _grid.MapName + " " + _grid.Width + "x" + _grid.Height + " @" + F(_grid.CellSize, "0")
                    + "m (max " + F(_grid.MaxHeight, "0") + "m)";
            }
            return "waiting for map";
        }

        // ------------------------------------------------------------------ queries

        /// <summary>Terrain height in metres ASL at global (gx, gz), or 0 if not ready / over water.</summary>
        public static float GroundAt(double gx, double gz)
        {
            TerrainGrid g = Grid;
            return g != null ? g.SampleHeight(gx, gz) : 0f;
        }

        /// <summary>Height above the ground or the sea, m; NaN when the DEM is not ready.</summary>
        public static float HeightAbove(GlobalPosition p)
        {
            TerrainGrid g = Grid;
            return g != null ? p.y - Mathf.Max(0f, g.SampleHeight(p.x, p.z)) : float.NaN;
        }

        /// <summary>
        /// Evaluates whether a radar at <paramref name="radarPos"/> has unobstructed terrain + Earth-curvature LOS
        /// to <paramref name="targetPos"/>. Returns true when DEM is not ready yet.
        /// </summary>
        public static bool CanRadarSee(GlobalPosition radarPos, GlobalPosition targetPos, float margin = 5f)
        {
            TerrainGrid g = Grid;
            if (g == null)
            {
                return true;
            }
            bool curvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
            return g.HasLineOfSight(radarPos.x, radarPos.y, radarPos.z, targetPos.x, targetPos.y, targetPos.z, curvature, margin);
        }

        // ------------------------------------------------------------------ lifecycle

        public static void Tick()
        {
            if (!TerrainConfig.On || !Session.Started)
            {
                return;
            }
            float desiredCell = Mathf.Clamp(TerrainConfig.CellMeters.Value, 50f, 500f);
            string mapKey = BuildMapKey(MapInfo.MapName, MapInfo.SizeX, MapInfo.SizeZ, desiredCell);

            if (!_baking && (!string.Equals(_loadedKey, mapKey, StringComparison.Ordinal) || Math.Abs(_loadedCell - desiredCell) > 0.5f))
            {
                // Only start once LevelInfo has real map settings loaded.
                if (MapInfo.Source == "fallback")
                {
                    MapInfo.Refresh();
                    if (MapInfo.Source == "fallback")
                    {
                        return;
                    }
                    mapKey = BuildMapKey(MapInfo.MapName, MapInfo.SizeX, MapInfo.SizeZ, desiredCell);
                }
                StartLoadOrBake(mapKey, desiredCell, forceRebake: false);
            }

            if (_baking)
            {
                StepBake();
            }
        }

        /// <summary>Forces a fresh bake from raw 3D colliders (e.g. from Debug UI button).</summary>
        public static void Rebake()
        {
            if (!Session.Started)
            {
                return;
            }
            MapInfo.Refresh();
            float desiredCell = Mathf.Clamp(TerrainConfig.CellMeters.Value, 50f, 500f);
            string mapKey = BuildMapKey(MapInfo.MapName, MapInfo.SizeX, MapInfo.SizeZ, desiredCell);
            CancelBake();
            StartLoadOrBake(mapKey, desiredCell, forceRebake: true);
        }

        public static void Reset()
        {
            CancelBake();
            _grid = null;
            _loadedKey = null;
            _loadedCell = 0f;
            _rebakedStale = false;
            _version++;
        }

        // ------------------------------------------------------------------ internals

        private static string FindExistingDem(string mapKey, string cachePath)
        {
            if (File.Exists(cachePath))
            {
                return cachePath;
            }
            string fileName = mapKey + ".dem";
            try
            {
                string dllPath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(dllPath))
                {
                    string dllDir = Path.GetDirectoryName(dllPath);
                    if (!string.IsNullOrEmpty(dllDir))
                    {
                        string beside = Path.Combine(dllDir, "terrain", fileName);
                        if (File.Exists(beside)) return beside;
                        string parent = Path.GetDirectoryName(dllDir);
                        if (!string.IsNullOrEmpty(parent))
                        {
                            string parentTerrain = Path.Combine(parent, "terrain", fileName);
                            if (File.Exists(parentTerrain)) return parentTerrain;
                        }
                    }
                }
            }
            catch
            {
                // Ignore assembly path inspection failures under ScriptEngine / in-memory load.
            }
            string pluginTerrain = Path.Combine(Paths.PluginPath, "Nucleus", "terrain", fileName);
            if (File.Exists(pluginTerrain)) return pluginTerrain;
            string rootPluginTerrain = Path.Combine(Paths.PluginPath, "terrain", fileName);
            if (File.Exists(rootPluginTerrain)) return rootPluginTerrain;
            return null;
        }

        private static void StartLoadOrBake(string mapKey, float cellSize, bool forceRebake)
        {
            _loadedKey = mapKey;
            _loadedCell = cellSize;
            string cachePath = Path.Combine(CacheDirectory, mapKey + ".dem");
            string foundPath = !forceRebake && TerrainConfig.DiskCache.Value ? FindExistingDem(mapKey, cachePath) : null;

            if (foundPath != null)
            {
                long t0 = Stopwatch.GetTimestamp();
                try
                {
                    using (FileStream fs = File.OpenRead(foundPath))
                    {
                        if (TerrainFile.TryLoad(fs, out TerrainGrid loaded, out string err))
                        {
                            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                            _grid = loaded;
                            _version++;
                            ModLog.Info(Subsystem.Core, "Terrain DEM loaded: " + loaded.MapName + " "
                                + loaded.Width + "x" + loaded.Height + " @" + F(loaded.CellSize, "0") + "m (max "
                                + F(loaded.MaxHeight, "0") + "m) in " + F((float)ms, "0.0") + " ms from " + foundPath);
                            Risk.RiskMap.OnTerrainReady();
                            if (!IsStale(loaded))
                            {
                                return;
                            }
                            _rebakedStale = true; // the old grid stays in use until the new one is ready
                        }
                        else
                        {
                            ModLog.Warn(Subsystem.Core, "Terrain DEM invalid (" + err + "), rebaking: " + foundPath);
                        }
                    }
                }
                catch (Exception e)
                {
                    ModLog.Warn(Subsystem.Core, "Terrain DEM read failed (" + e.Message + "), rebaking.");
                }
            }

            // Begin incremental multi-threaded raycast bake against raw Statics colliders.
            float sx = MapInfo.SizeX;
            float sz = MapInfo.SizeZ;
            _bakeWidth = Math.Max(16, (int)Math.Ceiling(sx / cellSize));
            _bakeHeight = Math.Max(16, (int)Math.Ceiling(sz / cellSize));
            _bakeOriginX = -sx * 0.5;
            _bakeOriginZ = -sz * 0.5;
            _bakeCell = cellSize;
            _bakeMapName = MapInfo.MapName;
            _bakeCachePath = cachePath;
            _bakeBuffer = new ushort[_bakeWidth * _bakeHeight];
            _bakeCursor = 0;
            _bakeStartTicks = Stopwatch.GetTimestamp();
            _bakeFrames = 0;
            _baking = true;

            ModLog.Info(Subsystem.Core, "Terrain DEM baking started: " + _bakeMapName + " " + _bakeWidth + "x" + _bakeHeight
                + " @" + F(cellSize, "0") + "m (" + _bakeBuffer.Length + " samples)...");
        }

        /// <summary>Measures a sample of the cached heights again (<see cref="TerrainCheck"/>); true = the game's terrain has changed.</summary>
        private static bool IsStale(TerrainGrid grid)
        {
            if (_rebakedStale)
            {
                return false;
            }
            int[] cells = TerrainCheck.Pick(grid);
            if (cells.Length == 0)
            {
                return false;
            }
            var measured = new float[cells.Length];
            int missed = 0;
            EnsureNative(cells.Length);
            try
            {
                var qp = new QueryParameters(PhysicsLayers.StaticsMask, hitMultipleFaces: false, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < cells.Length; i++)
                {
                    var top = new GlobalPosition((float)grid.CenterX(cells[i] % grid.Width), RayStartY, (float)grid.CenterZ(cells[i] / grid.Width));
                    _commands[i] = new RaycastCommand(top.ToLocalPosition(), Vector3.down, qp, RayLength);
                }
                RaycastCommand.ScheduleBatch(_commands.GetSubArray(0, cells.Length), _hits.GetSubArray(0, cells.Length), 64).Complete();
                for (int i = 0; i < cells.Length; i++)
                {
                    RaycastHit hit = _hits[i];
                    bool ground = hit.collider != null;
                    missed += ground ? 0 : 1;
                    measured[i] = ground ? Mathf.Max(0f, hit.point.y - Datum.LocalSeaY) : 0f;
                }
            }
            finally
            {
                DisposeNative();
            }
            if (missed == cells.Length)
            {
                // No colliders yet: a bake now would only save an empty map.
                ModLog.Warn(Subsystem.Core, "Terrain DEM not checked: no ground under any sample.");
                return false;
            }
            float changed = TerrainCheck.ChangedShare(grid, cells, measured);
            bool stale = TerrainCheck.IsStale(changed);
            string text = "Terrain DEM check: " + F(100f * changed, "0.0") + "% of " + cells.Length + " samples differ from the game";
            if (stale)
            {
                ModLog.Warn(Subsystem.Core, text + ", rebaking.");
            }
            else
            {
                ModLog.Info(Subsystem.Core, text + ".");
            }
            return stale;
        }

        private static void StepBake()
        {
            if (_bakeBuffer == null)
            {
                CancelBake();
                return;
            }
            int total = _bakeBuffer.Length;
            int batch = Math.Min(Mathf.Clamp(TerrainConfig.BakeRaysPerFrame.Value, 512, 65536), total - _bakeCursor);
            if (batch <= 0)
            {
                FinishBake();
                return;
            }

            EnsureNative(batch);
            var qp = new QueryParameters(PhysicsLayers.StaticsMask, hitMultipleFaces: false, QueryTriggerInteraction.Ignore);
            float localStartY = new GlobalPosition(0f, RayStartY, 0f).ToLocalPosition().y;
            float localSeaY = Datum.LocalSeaY;

            // Compute local-space XZ offset once for this physics step (floating origin is constant within a step).
            Vector3 originLocal = new GlobalPosition((float)_bakeOriginX, 0f, (float)_bakeOriginZ).ToLocalPosition();
            float step = _bakeCell;
            int width = _bakeWidth;
            int cursor = _bakeCursor;

            for (int i = 0; i < batch; i++)
            {
                int idx = cursor + i;
                int iz = idx / width;
                int ix = idx - iz * width;
                float lx = originLocal.x + (ix + 0.5f) * step;
                float lz = originLocal.z + (iz + 0.5f) * step;
                _commands[i] = new RaycastCommand(new Vector3(lx, localStartY, lz), Vector3.down, qp, RayLength);
            }

            NativeArray<RaycastCommand> cmdSlice = _commands.GetSubArray(0, batch);
            NativeArray<RaycastHit> hitSlice = _hits.GetSubArray(0, batch);
            JobHandle handle = RaycastCommand.ScheduleBatch(cmdSlice, hitSlice, 64);
            handle.Complete();

            for (int i = 0; i < batch; i++)
            {
                RaycastHit hit = hitSlice[i];
                if (hit.collider != null)
                {
                    float globalY = hit.point.y - localSeaY;
                    _bakeBuffer[cursor + i] = TerrainGrid.EncodeHeight(globalY);
                }
                else
                {
                    _bakeBuffer[cursor + i] = 0;
                }
            }

            _bakeCursor += batch;
            _bakeFrames++;

            if (_bakeCursor >= total)
            {
                FinishBake();
            }
        }

        private static void FinishBake()
        {
            double ms = (Stopwatch.GetTimestamp() - _bakeStartTicks) * 1000.0 / Stopwatch.Frequency;
            var grid = new TerrainGrid(_bakeMapName, _bakeOriginX, _bakeOriginZ, _bakeCell, _bakeWidth, _bakeHeight, _bakeBuffer);
            string cachePath = _bakeCachePath;
            int frames = _bakeFrames;
            CancelBake();

            _grid = grid;
            _version++;
            ModLog.Info(Subsystem.Core, "Terrain DEM baked: " + grid.MapName + " " + grid.Width + "x" + grid.Height
                + " @" + F(grid.CellSize, "0") + "m (max " + F(grid.MaxHeight, "0.0") + "m) in "
                + frames + " frames (" + F((float)ms, "0") + " ms wall).");

            if (TerrainConfig.DiskCache.Value && !string.IsNullOrEmpty(cachePath))
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cachePath));
                    string tmp = cachePath + ".tmp";
                    using (FileStream fs = File.Create(tmp))
                    {
                        TerrainFile.Save(fs, grid);
                    }
                    if (File.Exists(cachePath))
                    {
                        File.Delete(cachePath);
                    }
                    File.Move(tmp, cachePath);
                    ModLog.Info(Subsystem.Core, "Terrain DEM cached to " + cachePath);
                }
                catch (Exception e)
                {
                    ModLog.Warn(Subsystem.Core, "Failed to write terrain DEM cache: " + e.Message);
                }
            }

            Risk.RiskMap.OnTerrainReady();
        }

        private static void CancelBake()
        {
            _baking = false;
            _bakeBuffer = null;
            _bakeCursor = 0;
            DisposeNative();
        }

        private static void EnsureNative(int count)
        {
            if (_nativeCap >= count && _commands.IsCreated && _hits.IsCreated)
            {
                return;
            }
            DisposeNative();
            _commands = new NativeArray<RaycastCommand>(count, Allocator.Persistent);
            _hits = new NativeArray<RaycastHit>(count, Allocator.Persistent);
            _nativeCap = count;
        }

        private static void DisposeNative()
        {
            if (_commands.IsCreated)
            {
                _commands.Dispose();
            }
            if (_hits.IsCreated)
            {
                _hits.Dispose();
            }
            _nativeCap = 0;
        }

        private static string BuildMapKey(string mapName, float sizeX, float sizeZ, float cellSize)
        {
            var sb = new StringBuilder(64);
            string raw = string.IsNullOrWhiteSpace(mapName) ? "map" : mapName;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            }
            sb.Append('_').Append(Mathf.RoundToInt(sizeX / 1000f).ToString(CultureInfo.InvariantCulture))
              .Append('x').Append(Mathf.RoundToInt(sizeZ / 1000f).ToString(CultureInfo.InvariantCulture))
              .Append("km_").Append(Mathf.RoundToInt(cellSize).ToString(CultureInfo.InvariantCulture)).Append('m');
            return sb.ToString();
        }

        private static string F(float v, string fmt) => v.ToString(fmt, CultureInfo.InvariantCulture);
    }
}
