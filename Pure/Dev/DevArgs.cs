using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nucleus.Pure.Dev
{
    /// <summary>
    /// Developer command-line arguments for unattended test runs (<c>Tools/run_headless.py</c>). Without them the mod behaves as
    /// normal. Parsed from <c>Environment.GetCommandLineArgs()</c>; names are case-insensitive.
    /// <list type="bullet">
    /// <item><c>-nucleusSet Section.Key=Value</c> (repeatable): an in-memory config override, not saved to the cfg file. The section
    /// is everything before the last dot (<c>RiskMap.Threats.PkRadarSam=0.5</c> → section <c>RiskMap.Threats</c>, key <c>PkRadarSam</c>).</item>
    /// <item><c>-nucleusTimeScale N</c>: <c>Time.timeScale</c> during a mission (0.1–20).</item>
    /// <item><c>-nucleusQuitAfter S</c>: quit the game S seconds of mission time after the session starts.</item>
    /// <item><c>-nucleusQuitWhenDecided S</c>: quit S seconds after only one faction (or none) has bots left.</item>
    /// <item><c>-nucleusQuitWhenDone S</c>: quit S seconds after a subsystem reports the test scenario decided (a capture
    /// objective won, an operation given up).</item>
    /// <item><c>-nucleusEject Name@S</c> (repeatable): the AI aircraft whose mission unique name is <c>Name</c> ejects S seconds of
    /// mission time after the session starts (phase 9 CSAR tests: a pilot down where the mission wants it).</item>
    /// <item><c>-nucleusDamage Name@S</c> (repeatable): that AI aircraft loses about 15 % of its parts S seconds into the session and
    /// its pilot does not eject, like a player who flies on (tracker #69).</item>
    /// <item><c>-nucleusStol Name@x,z,heading,length[,key=value…]</c> (repeatable): that AI transport lands on this strip (<see cref="StolOrder"/>).</item>
    /// <item><c>-nucleusAiLimit N</c>: both factions get N as the mission's AI aircraft limit (1–64), once at the start.</item>
    /// </list>
    /// </summary>
    public sealed class DevArgs
    {
        public readonly List<ConfigOverride> Sets = new List<ConfigOverride>();
        public readonly List<string> Errors = new List<string>();
        public float TimeScale;
        public float QuitAfter;
        public float QuitWhenDecided;
        public float QuitWhenDone;
        public int AiLimit;
        public readonly List<KeyValuePair<string, float>> Ejects = new List<KeyValuePair<string, float>>();
        public readonly List<KeyValuePair<string, float>> Damages = new List<KeyValuePair<string, float>>();
        public readonly List<StolOrder> Stols = new List<StolOrder>();

        public bool Any => Sets.Count > 0 || TimeScale > 0f || QuitAfter > 0f || QuitWhenDecided > 0f || QuitWhenDone > 0f || AiLimit > 0 || Ejects.Count > 0 || Damages.Count > 0 || Stols.Count > 0;

        /// <summary>Any <c>-nucleus*</c> argument at all (an unattended run; file names then carry the process id).</summary>
        public static bool Present(IList<string> args)
        {
            if (args == null)
            {
                return false;
            }
            for (int i = 0; i < args.Count; i++)
            {
                if (args[i] != null && args[i].StartsWith("-nucleus", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static DevArgs Parse(IList<string> args)
        {
            var d = new DevArgs();
            if (args == null)
            {
                return d;
            }
            for (int i = 0; i < args.Count; i++)
            {
                string name = args[i];
                if (name == null || !name.StartsWith("-nucleus", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string value = i + 1 < args.Count ? args[i + 1] : null;
                switch (name.ToLowerInvariant())
                {
                    case "-nucleusset":
                        i++;
                        if (TrySplit(value, out ConfigOverride o))
                        {
                            d.Sets.Add(o);
                        }
                        else
                        {
                            d.Errors.Add("-nucleusSet expects Section.Key=Value, got '" + value + "'");
                        }
                        break;
                    case "-nucleustimescale":
                        i++;
                        d.TimeScale = Number(d, name, value, 0.1f, 20f);
                        break;
                    case "-nucleusquitafter":
                        i++;
                        d.QuitAfter = Number(d, name, value, 1f, 86400f);
                        break;
                    case "-nucleusquitwhendecided":
                        i++;
                        d.QuitWhenDecided = Number(d, name, value, 1f, 3600f);
                        break;
                    case "-nucleusquitwhendone":
                        i++;
                        d.QuitWhenDone = Number(d, name, value, 1f, 3600f);
                        break;
                    case "-nucleusailimit":
                        i++;
                        d.AiLimit = (int)Number(d, name, value, 1f, 64f);
                        break;
                    case "-nucleuseject":
                        i++;
                        AddTimed(d, d.Ejects, "-nucleusEject", value);
                        break;
                    case "-nucleusdamage":
                        i++;
                        AddTimed(d, d.Damages, "-nucleusDamage", value);
                        break;
                    case "-nucleusstol":
                        i++;
                        if (StolOrder.TryParse(value, out StolOrder stol))
                        {
                            d.Stols.Add(stol);
                        }
                        else
                        {
                            d.Errors.Add("-nucleusStol expects Name@x,z,heading,length[,key=value], got '" + value + "'");
                        }
                        break;
                    default:
                        d.Errors.Add("Unknown argument " + name);
                        break;
                }
            }
            return d;
        }

        /// <summary>"Name@seconds" of a named aircraft.</summary>
        private static void AddTimed(DevArgs d, List<KeyValuePair<string, float>> list, string arg, string value)
        {
            int at = value != null ? value.LastIndexOf('@') : -1;
            if (at > 0 && float.TryParse(value.Substring(at + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float t)
                && t >= 0f && t <= 86400f)
            {
                list.Add(new KeyValuePair<string, float>(value.Substring(0, at), t));
            }
            else
            {
                d.Errors.Add(arg + " expects Name@seconds, got '" + value + "'");
            }
        }

        /// <summary>"Section.Sub.Key=Value" → section "Section.Sub", key "Key", value "Value" (the value may contain '=').</summary>
        public static bool TrySplit(string text, out ConfigOverride result)
        {
            result = default;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            int eq = text.IndexOf('=');
            if (eq <= 0)
            {
                return false;
            }
            string path = text.Substring(0, eq).Trim();
            int dot = path.LastIndexOf('.');
            if (dot <= 0 || dot == path.Length - 1)
            {
                return false;
            }
            result = new ConfigOverride(path.Substring(0, dot), path.Substring(dot + 1), text.Substring(eq + 1).Trim());
            return true;
        }

        private static float Number(DevArgs d, string name, string value, float min, float max)
        {
            if (value != null && float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v >= min && v <= max)
            {
                return v;
            }
            d.Errors.Add(name + " expects a number in " + min.ToString(CultureInfo.InvariantCulture) + "–"
                + max.ToString(CultureInfo.InvariantCulture) + ", got '" + value + "'");
            return 0f;
        }
    }

    public readonly struct ConfigOverride
    {
        public readonly string Section;
        public readonly string Key;
        public readonly string Value;

        public ConfigOverride(string section, string key, string value)
        {
            Section = section;
            Key = key;
            Value = value;
        }

        public override string ToString() => Section + "." + Key + "=" + Value;
    }

    /// <summary>
    /// When an unattended run should end: a fixed mission time, or a delay after the fight is decided (at most one faction still
    /// has bots, after at least two had). Pure, so the rule is unit-tested.
    /// </summary>
    public sealed class QuitRule
    {
        private readonly float _after;
        private readonly float _whenDecided;
        private readonly float _whenDone;
        private bool _contested;
        private float _decidedAt = -1f;
        private float _doneAt = -1f;
        private string _doneWhy;

        public QuitRule(float after, float whenDecided, float whenDone = 0f)
        {
            _after = after;
            _whenDecided = whenDecided;
            _whenDone = whenDone;
        }

        public string Reason { get; private set; }

        /// <summary>A subsystem reports the scenario decided (first report wins; ignored without <c>-nucleusQuitWhenDone</c>).</summary>
        public void Done(float now, string why)
        {
            if (_whenDone > 0f && _doneAt < 0f)
            {
                _doneAt = now;
                _doneWhy = why;
            }
        }

        /// <param name="now">Mission time, s.</param>
        /// <param name="sidesWithBots">Number of factions that still have at least one bot.</param>
        public bool Update(float now, int sidesWithBots)
        {
            if (_after > 0f && now >= _after)
            {
                Reason = "mission time " + _after.ToString("0", CultureInfo.InvariantCulture) + " s reached";
                return true;
            }
            if (_doneAt >= 0f && now - _doneAt >= _whenDone)
            {
                Reason = "done (" + _doneWhy + ") for " + _whenDone.ToString("0.#", CultureInfo.InvariantCulture) + " s";
                return true;
            }
            if (_whenDecided <= 0f)
            {
                return false;
            }
            if (sidesWithBots >= 2)
            {
                _contested = true;
                _decidedAt = -1f;
                return false;
            }
            if (!_contested)
            {
                return false;
            }
            if (_decidedAt < 0f)
            {
                _decidedAt = now;
            }
            if (now - _decidedAt >= _whenDecided)
            {
                Reason = (sidesWithBots == 1 ? "one faction left" : "no bots left") + " for "
                    + _whenDecided.ToString("0.#", CultureInfo.InvariantCulture) + " s";
                return true;
            }
            return false;
        }
    }
}
