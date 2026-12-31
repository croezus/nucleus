using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// Writes trace events to <c>&lt;dir&gt;/&lt;stem&gt;/&lt;stem&gt;.jsonl</c> (a folder per match) on a background thread.
    /// Files are opened and closed by <see cref="TraceKind.SessionStart"/> / <see cref="TraceKind.SessionEnd"/> events,
    /// so the order of events across sessions is kept. A file over the size cap continues in <c>_partN</c>;
    /// the oldest matches beyond the count cap are deleted, with all their files, when a new one starts.
    /// </summary>
    public sealed class TraceWriter : IDisposable
    {
        private readonly string _directory;
        private readonly TraceQueue _queue;
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly StringBuilder _sb = new StringBuilder(512);
        private readonly Thread _thread;
        private volatile bool _stop;

        private StreamWriter _out;
        private string _stem;
        private int _part;
        private long _bytes;
        private long _written;

        public TraceWriter(string directory, int capacity, long maxFileBytes, int maxFiles)
        {
            _directory = directory;
            _queue = new TraceQueue(capacity);
            MaxFileBytes = maxFileBytes;
            MaxFiles = maxFiles;
            _thread = new Thread(Run) { IsBackground = true, Name = "Nucleus.TraceWriter" };
            _thread.Start();
        }

        public long MaxFileBytes { get; set; }

        /// <summary>Matches kept, the current one included; 0 = all.</summary>
        public int MaxFiles { get; set; }

        public long Written => Interlocked.Read(ref _written);

        public long Dropped => _queue.Dropped;

        /// <summary>Path of the open file, or null.</summary>
        public string CurrentFile { get; private set; }

        /// <summary>Last I/O error on the writer thread, or null.</summary>
        public string LastError { get; private set; }

        public bool Enqueue(in TraceEvent e) => _queue.Enqueue(e);

        /// <summary>Wake the writer now instead of at its next 250 ms poll.</summary>
        public void Kick() => _signal.Set();

        /// <summary>Stops the thread after writing everything queued; waits up to <paramref name="timeoutMs"/>.</summary>
        public void Dispose() => Stop(2000);

        public void Stop(int timeoutMs)
        {
            _stop = true;
            _signal.Set();
            if (!_thread.Join(timeoutMs))
            {
                LastError = "writer thread did not stop in time";
            }
        }

        private void Run()
        {
            while (!_stop)
            {
                _signal.WaitOne(250);
                Drain();
            }
            Drain();
            CloseFile();
        }

        private void Drain()
        {
            int count = _queue.Swap(out TraceEvent[] batch);
            for (int i = 0; i < count; i++)
            {
                try
                {
                    Handle(in batch[i]);
                }
                catch (Exception e)
                {
                    LastError = e.GetType().Name + ": " + e.Message;
                }
            }
            Array.Clear(batch, 0, count);
            try
            {
                _out?.Flush();
            }
            catch (Exception e)
            {
                LastError = e.GetType().Name + ": " + e.Message;
            }
        }

        private void Handle(in TraceEvent e)
        {
            switch (e.Kind)
            {
                case TraceKind.SessionStart:
                    CloseFile();
                    _stem = e.A ?? "trace";
                    _part = 0;
                    OpenFile();
                    WriteLine(e.Raw);
                    break;
                case TraceKind.SessionEnd:
                    WriteEvent(in e);
                    CloseFile();
                    break;
                case TraceKind.Raw:
                    WriteLine(e.Raw);
                    break;
                default:
                    WriteEvent(in e);
                    break;
            }
        }

        private void WriteEvent(in TraceEvent e)
        {
            if (_out == null)
            {
                return;
            }
            _sb.Clear();
            TraceJson.AppendEvent(_sb, in e);
            WriteLine(_sb.ToString());
        }

        private void WriteLine(string line)
        {
            if (_out == null || line == null)
            {
                return;
            }
            _out.Write(line);
            _out.Write('\n');
            _bytes += line.Length + 1;
            Interlocked.Increment(ref _written);
            if (MaxFileBytes > 0 && _bytes >= MaxFileBytes)
            {
                CloseFile();
                _part++;
                OpenFile();
            }
        }

        private void OpenFile()
        {
            string directory = Path.Combine(_directory, _stem);
            Directory.CreateDirectory(directory);
            if (_part == 0)
            {
                PruneOldMatches();
            }
            string name = _part == 0 ? _stem + ".jsonl" : _stem + "_part" + _part + ".jsonl";
            string path = Path.Combine(directory, name);
            _out = new StreamWriter(path, false, new UTF8Encoding(false));
            _bytes = 0;
            CurrentFile = path;
        }

        private void CloseFile()
        {
            if (_out == null)
            {
                return;
            }
            try
            {
                _out.Flush();
                _out.Dispose();
            }
            finally
            {
                _out = null;
                CurrentFile = null;
            }
        }

        /// <summary>
        /// Deletes the oldest matches so that <see cref="MaxFiles"/> remain with the one being opened. A match folder holds
        /// <c>&lt;its name&gt;.jsonl</c> or <c>&lt;its name&gt;_nucleus.log</c>; other folders and files are not the writer's and stay.
        /// </summary>
        private void PruneOldMatches()
        {
            if (MaxFiles <= 0)
            {
                return;
            }
            var matches = new List<KeyValuePair<DateTime, DirectoryInfo>>();
            foreach (DirectoryInfo dir in new DirectoryInfo(_directory).GetDirectories())
            {
                if (string.Equals(dir.Name, _stem, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                DateTime time = DateTime.MinValue;
                foreach (string marker in Markers(dir))
                {
                    if (File.Exists(marker) && File.GetLastWriteTimeUtc(marker) > time)
                    {
                        time = File.GetLastWriteTimeUtc(marker);
                    }
                }
                if (time > DateTime.MinValue)
                {
                    matches.Add(new KeyValuePair<DateTime, DirectoryInfo>(time, dir));
                }
            }
            matches.Sort((x, y) => x.Key.CompareTo(y.Key));
            for (int i = 0; i <= matches.Count - MaxFiles; i++)
            {
                try
                {
                    DeleteMatch(matches[i].Value);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // Open in another program or read-only; try again next time.
                }
            }
        }

        private static string[] Markers(DirectoryInfo dir) => new[]
        {
            Path.Combine(dir.FullName, dir.Name + ".jsonl"),
            Path.Combine(dir.FullName, dir.Name + "_nucleus.log"),
        };

        /// <summary>Only the files named after the match. The markers go last: a folder that could not be emptied is still known as a match.</summary>
        private static void DeleteMatch(DirectoryInfo dir)
        {
            string[] markers = Markers(dir);
            foreach (FileInfo file in dir.GetFiles())
            {
                if (file.Name.StartsWith(dir.Name + "_", StringComparison.OrdinalIgnoreCase)
                    && Array.FindIndex(markers, m => string.Equals(m, file.FullName, StringComparison.OrdinalIgnoreCase)) < 0)
                {
                    file.Delete();
                }
            }
            foreach (string marker in markers)
            {
                File.Delete(marker);
            }
            if (dir.GetFileSystemInfos().Length == 0)
            {
                dir.Delete();
            }
        }
    }
}
