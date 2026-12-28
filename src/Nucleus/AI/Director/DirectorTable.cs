using System;
using System.IO;
using BepInEx;
using Newtonsoft.Json;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// The director's target priorities (<see cref="PriorityTable"/>) from <c>BepInEx\config\Nucleus\director.json</c>: written with the
    /// defaults when missing, re-read at every scene change when the file changed (the <c>doctrine.json</c> pattern).
    /// </summary>
    internal static class DirectorTable
    {
        public const string FileName = "director.json";

        private static PriorityTable _table = PriorityTable.Default();
        private static DateTime _loadedStamp;

        public static PriorityTable Table => _table;

        public static string FilePath => Path.Combine(Path.Combine(Paths.ConfigPath, "Nucleus"), FileName);

        public static void Load()
        {
            string path = FilePath;
            try
            {
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path, JsonConvert.SerializeObject(PriorityTable.Default(), Formatting.Indented));
                    ModLog.Info(Subsystem.Director, "Director: wrote the default priorities to " + path);
                }
                DateTime stamp = File.GetLastWriteTimeUtc(path);
                if (stamp == _loadedStamp)
                {
                    return;
                }
                var t = new PriorityTable();
                JsonConvert.PopulateObject(File.ReadAllText(path), t);
                if (t.Sets.Count == 0)
                {
                    throw new InvalidDataException("no priority sets");
                }
                _table = t;
                _loadedStamp = stamp;
                ModLog.Info(Subsystem.Director, "Director: " + t.Sets.Count + " priority sets, worthy threshold " + t.WorthyThreshold
                    + ", objective bonus " + t.ObjectiveBonus + " from " + path);
            }
            catch (Exception e)
            {
                _table = PriorityTable.Default();
                _loadedStamp = default;
                ModLog.Warn(Subsystem.Director, "Director: cannot read " + path + " (" + e.GetType().Name + ": " + e.Message + "); built-in priorities used.");
            }
        }
    }
}
