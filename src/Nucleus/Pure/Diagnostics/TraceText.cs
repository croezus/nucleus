using System.Globalization;
using System.Text;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// Human-readable forms of a trace event: <see cref="Short"/> for the overlay; <see cref="AppendEvent"/> for the Nucleus
    /// text log when a subsystem's log level is Debug (<c>KR-67 #17 mode from=A to=B tgt=5 dist=1200</c>, the
    /// <see cref="TraceJson"/> field names, NaN fields left out).
    /// </summary>
    public static class TraceText
    {
        public static string Short(in TraceEvent e)
        {
            TraceSchema schema = TraceSchema.For(e.Kind);
            var sb = new StringBuilder(64);
            sb.Append(e.Time.ToString("0.0", CultureInfo.InvariantCulture)).Append(' ').Append(schema.Event);
            if (schema.A != null && e.A != null)
            {
                sb.Append(' ').Append(e.A);
            }
            if (schema.B != null && e.B != null)
            {
                sb.Append(schema.A != null && schema.A == "from" ? " -> " : " ").Append(e.B);
            }
            if (schema.F.Length > 0 && e.Kind != TraceKind.Sample)
            {
                float f = e.F0;
                if (!float.IsNaN(f))
                {
                    sb.Append(" (").Append(schema.F[0]).Append(' ').Append(f.ToString("0.#", CultureInfo.InvariantCulture)).Append(')');
                }
            }
            return sb.ToString();
        }

        public static void AppendEvent(StringBuilder sb, in TraceEvent e)
        {
            TraceSchema schema = TraceSchema.For(e.Kind);
            if (e.UnitId != 0)
            {
                sb.Append(e.UnitType ?? "?").Append(" #").Append(e.UnitId.ToString(CultureInfo.InvariantCulture)).Append(' ');
            }
            sb.Append(schema.Event);
            AppendProp(sb, schema.A, e.A);
            AppendProp(sb, schema.B, e.B);
            AppendProp(sb, schema.C, e.C);
            if (schema.I0 != null)
            {
                sb.Append(' ').Append(schema.I0).Append('=').Append(e.I0.ToString(CultureInfo.InvariantCulture));
            }
            if (schema.I1 != null)
            {
                sb.Append(' ').Append(schema.I1).Append('=').Append(e.I1.ToString(CultureInfo.InvariantCulture));
            }
            if (schema.I2 != null)
            {
                sb.Append(' ').Append(schema.I2).Append('=').Append(e.I2.ToString(CultureInfo.InvariantCulture));
            }
            for (int i = 0; i < schema.F.Length; i++)
            {
                float value = e.GetF(i);
                if (float.IsNaN(value) || float.IsInfinity(value))
                {
                    continue;
                }
                sb.Append(' ').Append(schema.F[i]).Append('=').Append(value.ToString("0.##", CultureInfo.InvariantCulture));
            }
        }

        private static void AppendProp(StringBuilder sb, string name, string value)
        {
            if (name != null && value != null)
            {
                sb.Append(' ').Append(name).Append('=').Append(value);
            }
        }
    }
}
