using System.Collections.Generic;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>One line of the bookmark list in the debug window; texts are as they were when the bookmark was made.</summary>
    public sealed class BookmarkRow
    {
        /// <summary>Same number as <c>n</c> of the trace event.</summary>
        public int Number;
        /// <summary>Mission time in seconds, same clock as <c>t</c> in the trace.</summary>
        public double Time;
        /// <summary>The bookmarked bot (0 = none was selected).</summary>
        public uint UnitId;
        public string Label = "";
        public string Faction = "";
        public string Order = "";
        public string Mode = "";
        public string By = "";
    }

    /// <summary>The bookmarks of one match, oldest first. The only source of their numbers, whoever makes them.</summary>
    public sealed class BookmarkBook
    {
        /// <summary>Most rows shown in the debug window and sent to a client.</summary>
        public const int ShownRows = 30;

        private readonly List<BookmarkRow> _rows = new List<BookmarkRow>(16);

        public IReadOnlyList<BookmarkRow> Rows => _rows;

        /// <summary>Numbers the row (from 1) and keeps it.</summary>
        public int Add(BookmarkRow row)
        {
            row.Number = _rows.Count + 1;
            _rows.Add(row);
            return row.Number;
        }

        /// <summary>Appends the latest <see cref="ShownRows"/> rows to <paramref name="dest"/>, newest first.</summary>
        public void CopyLatest(List<BookmarkRow> dest)
        {
            for (int i = _rows.Count - 1; i >= 0 && i >= _rows.Count - ShownRows; i--)
            {
                dest.Add(_rows[i]);
            }
        }

        public void Clear() => _rows.Clear();
    }
}
