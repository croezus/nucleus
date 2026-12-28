using System.Globalization;
using System.Text;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>Formats trace records as one-line JSON (JSON Lines). Runs on the writer thread.</summary>
    public static class TraceJson
    {
        public static void AppendEvent(StringBuilder sb, in TraceEvent e)
        {
            TraceSchema schema = TraceSchema.For(e.Kind);
            sb.Append("{\"t\":");
            AppendNumber(sb, e.Time);
            sb.Append(",\"f\":").Append(e.Frame.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"sub\":");
            AppendString(sb, Subsystems.Name(e.Sub));
            sb.Append(",\"ev\":");
            AppendString(sb, schema.Event);
            if (e.UnitId != 0)
            {
                sb.Append(",\"id\":").Append(e.UnitId.ToString(CultureInfo.InvariantCulture));
                AppendProp(sb, "type", e.UnitType);
                AppendProp(sb, "fac", e.Faction);
            }
            else
            {
                AppendProp(sb, "type", e.UnitType); // faction-level events: a detail (rule, reason, target type) when set
                if (e.Faction != null)
                {
                    AppendProp(sb, "fac", e.Faction); // faction-level events (director, risk map) without a unit
                }
            }
            AppendProp(sb, schema.A, e.A);
            AppendProp(sb, schema.B, e.B);
            AppendProp(sb, schema.C, e.C);
            if (schema.I0 != null)
            {
                sb.Append(",\"").Append(schema.I0).Append("\":").Append(e.I0.ToString(CultureInfo.InvariantCulture));
            }
            if (schema.I1 != null)
            {
                sb.Append(",\"").Append(schema.I1).Append("\":").Append(e.I1.ToString(CultureInfo.InvariantCulture));
            }
            if (schema.I2 != null)
            {
                sb.Append(",\"").Append(schema.I2).Append("\":").Append(e.I2.ToString(CultureInfo.InvariantCulture));
            }
            for (int i = 0; i < schema.F.Length; i++)
            {
                sb.Append(",\"").Append(schema.F[i]).Append("\":");
                AppendNumber(sb, e.GetF(i));
            }
            sb.Append('}');
        }

        /// <summary>Writes <c>,"name":"value"</c>; nothing when the name or the value is null.</summary>
        public static void AppendProp(StringBuilder sb, string name, string value)
        {
            if (name == null || value == null)
            {
                return;
            }
            sb.Append(",\"").Append(name).Append("\":");
            AppendString(sb, value);
        }

        /// <summary>Up to 3 decimals; NaN and infinity become <c>null</c> (JSON has no NaN).</summary>
        public static void AppendNumber(StringBuilder sb, double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                sb.Append("null");
                return;
            }
            sb.Append(value.ToString("0.###", CultureInfo.InvariantCulture));
        }

        public static void AppendString(StringBuilder sb, string value)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            sb.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
