using BepInEx.Configuration;

namespace Nucleus.Core
{
    /// <summary>
    /// Configuration for the Digital Elevation Model (DEM) terrain map, automatic baking/caching,
    /// terrain-aware radar viewsheds, A* valley routing, and 3D mesh export.
    /// </summary>
    internal static class TerrainConfig
    {
        public static ConfigEntry<bool> Enabled;
        public static ConfigEntry<float> CellMeters;
        public static ConfigEntry<int> BakeRaysPerFrame;
        public static ConfigEntry<bool> EarthCurvature;
        public static ConfigEntry<float> RouteTerrainWeight;
        public static ConfigEntry<bool> DiskCache;

        public static void Bind(ConfigFile cfg)
        {
            const string s = "Terrain";
            Enabled = cfg.Bind(s, "Enabled", true,
                "Master switch for the baked DEM terrain heightmap (used for 2D SAM radar viewsheds, valley A* routing, missile trajectory checks, and fast terrain masking).");
            CellMeters = cfg.Bind(s, "CellMeters", 100f,
                new ConfigDescription("DEM grid spacing in metres (100 m = ~1.3 MB for Heartland, ~2.6 MB for Ignus Archipelago, ~5.1 MB for Inland). Changing this rebakes/loads a separate cache file.",
                    new AcceptableValueRange<float>(50f, 500f)));
            BakeRaysPerFrame = cfg.Bind(s, "BakeRaysPerFrame", 8192,
                new ConfigDescription("Vertical physics raycasts per FixedUpdate while baking a new map (batched across CPU cores via RaycastCommand.ScheduleBatch).",
                    new AcceptableValueRange<int>(512, 65536)));
            EarthCurvature = cfg.Bind(s, "EarthCurvature", true,
                "Include Nuclear Option's Earth curvature (R = 6,371 km) in DEM radar line-of-sight and horizon calculations.");
            RouteTerrainWeight = cfg.Bind(s, "RouteTerrainWeight", 0.35f,
                new ConfigDescription("Low-altitude A* routing penalty for climbing over high ridges relative to valleys (0 = ignore elevation in edge cost, rely on SAM viewshed only).",
                    new AcceptableValueRange<float>(0f, 5f)));
            DiskCache = cfg.Bind(s, "DiskCache", true,
                "Save baked DEM files to BepInEx\\Nucleus logs\\terrain\\*.dem so subsequent missions on the same map load in < 3 ms.");
        }

        public static bool On => Enabled != null && Enabled.Value;
    }
}
