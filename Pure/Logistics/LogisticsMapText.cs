using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Nucleus.Pure.Net;

namespace Nucleus.Pure.Logistics
{
    public enum BaseLevel : byte
    {
        Good,
        /// <summary>Something is missing, or some pressure.</summary>
        Warn,
        /// <summary>Falling, without air defence, or under high pressure.</summary>
        Bad,
    }

    /// <summary>Colour level and labels of the logistics layer on the tactical map.</summary>
    public static class LogisticsMapText
    {
        public const float SomePressure = 0.3f;
        private const int NeedsShown = 2;

        public static BaseLevel LevelOf(DebugAirbaseRow b)
        {
            if (b.Falling || b.Barren || b.Pressure >= AirbaseAssessment.HighPressure)
            {
                return BaseLevel.Bad;
            }
            return b.Missing.Total > 0 || b.Pressure >= SomePressure ? BaseLevel.Warn : BaseLevel.Good;
        }

        /// <summary>The airbase, then its most urgent needs, one per line. <paramref name="needs"/> comes sorted by priority.</summary>
        public static string Airbase(DebugAirbaseRow b, List<DebugNeedRow> needs)
        {
            int have = Filled(b.Standing + b.Near, b.Wanted);
            int coming = Filled(b.Standing + b.Inbound, b.Wanted) - have;
            var text = new StringBuilder(96);
            text.Append(b.Key).Append(b.MainBase ? " MAIN" : "").Append(b.Falling ? " FALLING" : "").Append('\n');
            text.Append(b.Barren ? "NO AD " : "AD ").Append(have).Append('/').Append(b.Wanted.Total);
            if (coming > 0)
            {
                text.Append(" (+").Append(coming).Append(" on the way)");
            }
            text.Append("  pressure ").Append(b.Pressure.ToString("0.00", CultureInfo.InvariantCulture));
            int count = 0;
            for (int i = 0; i < needs.Count; i++)
            {
                if (string.Equals(needs[i].Base, b.Key, StringComparison.Ordinal) && ++count <= NeedsShown)
                {
                    text.Append('\n').Append(Need(needs[i]));
                }
            }
            if (count > NeedsShown)
            {
                text.Append("\n+").Append(count - NeedsShown).Append(" needs");
            }
            return text.ToString();
        }

        /// <summary>Wanted places that are filled. Per role: a surplus of one role does not fill the gap of another.</summary>
        private static int Filled(AdCounts have, AdCounts wanted)
        {
            return Math.Min(have.Intercept, wanted.Intercept) + Math.Min(have.Mid, wanted.Mid) + Math.Min(have.Long, wanted.Long);
        }

        public static string Need(DebugNeedRow n)
        {
            // Without an airbase the detail is the place, which the map shows by itself.
            string detail = n.Base.Length > 0 && n.Detail.Length > 0 ? " " + n.Detail : "";
            return n.Kind + detail + " " + n.Priority.ToString("0", CultureInfo.InvariantCulture) + (n.Assigned ? " ASSIGNED" : " OPEN");
        }

        public static string Delivery(DebugDeliveryRow d)
        {
            return d.Kind + " " + DeliveryStages.Name(d.Stage) + (d.Left >= 0 ? " " + d.Left + "/" + d.Full : "");
        }

        /// <summary>The need stands in the label of its airbase, so it gets no marker of its own.</summary>
        public static bool IsAtShownBase(DebugNeedRow n, List<DebugAirbaseRow> bases)
        {
            for (int i = 0; n.Base.Length > 0 && i < bases.Count; i++)
            {
                if (string.Equals(bases[i].Key, n.Base, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
