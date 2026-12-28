using System.Globalization;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;

namespace Nucleus.Core
{
    /// <summary>
    /// Map bounds from runtime (ROADMAP §1). Source: <c>LevelInfo.LoadedMapSettings.MapSize</c>, else <c>LevelInfo.mapSize</c>.
    /// The map is assumed centred on the global origin (inferred from IL; in-game check pending).
    /// </summary>
    internal static class MapInfo
    {
        private const float FallbackSize = 200000f;

        public static float SizeX { get; private set; } = FallbackSize;

        public static float SizeZ { get; private set; } = FallbackSize;

        public static string MapName { get; private set; } = "unknown";

        public static string Source { get; private set; } = "fallback";

        public static GlobalPosition Min => new GlobalPosition(-SizeX * 0.5f, 0f, -SizeZ * 0.5f);

        public static GlobalPosition Max => new GlobalPosition(SizeX * 0.5f, 0f, SizeZ * 0.5f);

        public static bool Contains(GlobalPosition p)
        {
            return p.x >= -SizeX * 0.5f && p.x <= SizeX * 0.5f && p.z >= -SizeZ * 0.5f && p.z <= SizeZ * 0.5f;
        }

        public static void Refresh()
        {
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (level != null && level.LoadedMapSettings != null && level.LoadedMapSettings.MapSize.x > 0f)
            {
                SizeX = level.LoadedMapSettings.MapSize.x;
                SizeZ = level.LoadedMapSettings.MapSize.y > 0f ? level.LoadedMapSettings.MapSize.y : SizeX;
                MapName = CleanMapName(level.LoadedMapSettings.name);
                Source = "LevelInfo.LoadedMapSettings";
            }
            else if (level != null && level.mapSize > 0f)
            {
                SizeX = level.mapSize;
                SizeZ = level.mapSize;
                MapName = level.LoadedMapSettings != null ? CleanMapName(level.LoadedMapSettings.name) : "unknown";
                Source = "LevelInfo.mapSize";
            }
            else
            {
                SizeX = FallbackSize;
                SizeZ = FallbackSize;
                MapName = "unknown";
                Source = "fallback";
                ModLog.Warn(Subsystem.Core, "Map size not found in LevelInfo; using a " + (FallbackSize / 1000f) + " km fallback.");
            }
        }

        private static string CleanMapName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "unknown";
            }
            string s = raw.Trim();
            const string clone = "(Clone)";
            if (s.EndsWith(clone, System.StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - clone.Length).Trim();
            }
            return s.Length > 0 ? s : "unknown";
        }

        public static string Describe()
        {
            return MapName + " " + (SizeX / 1000f).ToString("0.#", CultureInfo.InvariantCulture) + " x "
                + (SizeZ / 1000f).ToString("0.#", CultureInfo.InvariantCulture) + " km (" + Source + ")";
        }
    }
}
