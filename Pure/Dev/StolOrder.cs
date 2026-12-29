using System;
using System.Collections.Generic;
using System.Globalization;

namespace Nucleus.Pure.Dev
{
    /// <summary>
    /// <c>-nucleusStol Name@x,z,heading,length[,key=value…]</c>: the named AI transport lands on that strip (x, z = its start, metres; heading =
    /// degrees). Other keys: hill (1 = a hilltop: the rockets burn before the edge), go (0 = stay down), and numbers under test, which
    /// <c>FieldStolState</c> reads by name.
    /// </summary>
    public sealed class StolOrder
    {
        public string Name;
        public float X;
        public float Z;
        public float Heading;
        public float Length;
        public readonly Dictionary<string, float> Extra = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        public float Get(string key, float fallback) => Extra.TryGetValue(key, out float v) ? v : fallback;

        public static bool TryParse(string text, out StolOrder order)
        {
            order = null;
            int at = text != null ? text.LastIndexOf('@') : -1;
            if (at <= 0)
            {
                return false;
            }
            string[] parts = text.Substring(at + 1).Split(',');
            var o = new StolOrder { Name = text.Substring(0, at) };
            if (parts.Length < 4 || !Number(parts[0], out o.X) || !Number(parts[1], out o.Z) || !Number(parts[2], out o.Heading)
                || !Number(parts[3], out o.Length) || o.Length <= 0f)
            {
                return false;
            }
            for (int i = 4; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq <= 0 || !Number(parts[i].Substring(eq + 1), out float v))
                {
                    return false;
                }
                o.Extra[parts[i].Substring(0, eq)] = v;
            }
            order = o;
            return true;
        }

        /// <summary>The orders of a mission's <c>stol.txt</c>, one per line; unreadable lines go to <paramref name="errors"/>.</summary>
        public static List<StolOrder> ParseLines(string text, List<string> errors)
        {
            var orders = new List<StolOrder>();
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0)
                {
                    continue;
                }
                if (TryParse(line, out StolOrder order))
                {
                    orders.Add(order);
                }
                else
                {
                    errors.Add(line);
                }
            }
            return orders;
        }

        private static bool Number(string s, out float v) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }
}
