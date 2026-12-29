using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Nucleus.Pure.Statistics
{
    /// <summary>One CSV line: <c>;</c> between the fields, a decimal point, quotes only where a field needs them. NaN = an empty field.</summary>
    public sealed class StatsCsv
    {
        public const char Separator = ';';

        private readonly StringBuilder _sb = new StringBuilder(512);
        private bool _first = true;

        public StatsCsv Add(string value)
        {
            Next();
            if (string.IsNullOrEmpty(value))
            {
                return this;
            }
            if (value.IndexOf(Separator) < 0 && value.IndexOf('"') < 0 && value.IndexOf('\n') < 0 && value.IndexOf('\r') < 0)
            {
                _sb.Append(value);
                return this;
            }
            _sb.Append('"').Append(value.Replace("\"", "\"\"").Replace("\r", "").Replace('\n', ' ')).Append('"');
            return this;
        }

        public StatsCsv Add(long value)
        {
            Next();
            _sb.Append(value.ToString(CultureInfo.InvariantCulture));
            return this;
        }

        public StatsCsv Add(double value, string format = "0.#")
        {
            Next();
            if (!double.IsNaN(value) && !double.IsInfinity(value))
            {
                _sb.Append(value.ToString(format, CultureInfo.InvariantCulture));
            }
            return this;
        }

        /// <summary>The finished line; the builder is empty again.</summary>
        public string Take()
        {
            string line = _sb.ToString();
            _sb.Length = 0;
            _first = true;
            return line;
        }

        public static string Header(IEnumerable<string> columns) => string.Join(Separator.ToString(), columns);

        private void Next()
        {
            if (!_first)
            {
                _sb.Append(Separator);
            }
            _first = false;
        }
    }
}
