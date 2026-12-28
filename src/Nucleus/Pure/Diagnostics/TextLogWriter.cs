using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// The mod's own text log: <c>&lt;dir&gt;/&lt;stem&gt;.log</c>, one file per plugin load, written on a background thread.
    /// Lines are queued from any thread; the writer flushes every 250 ms, or at once after <see cref="Kick"/>.
    /// A file over the size cap continues in <c>_partN</c>; the oldest files matching <c>*&lt;suffix&gt;.log</c>
    /// beyond the count cap are deleted when a new one is opened.
    /// </summary>
    public sealed class TextLogWriter : IDisposable
    {
        private readonly string _directory;
        private readonly string _stem;
        private readonly string _suffix;
        private readonly object _lock = new object();
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly Thread _thread;
        private List<string> _pending = new List<string>(64);
        private List<string> _batch = new List<string>(64);
        private volatile bool _stop;

        private StreamWriter _out;
        private int _part;
        private long _bytes;

        /// <param name="stem">File name without extension; must end with <paramref name="suffix"/> so pruning finds it.</param>
        public TextLogWriter(string directory, string stem, string suffix, long maxFileBytes, int maxFiles, int maxPending = 20000)
        {
            _directory = directory;
            _stem = stem;
            _suffix = suffix;
            MaxFileBytes = maxFileBytes;
            MaxFiles = maxFiles;
            MaxPending = maxPending;
            _thread = new Thread(Run) { IsBackground = true, Name = "Nucleus.TextLogWriter" };
            _thread.Start();
        }

        public long MaxFileBytes { get; set; }

        public int MaxFiles { get; set; }

        /// <summary>Lines queued beyond this are dropped (counted in <see cref="Dropped"/>) so a log storm cannot eat memory.</summary>
        public int MaxPending { get; }

        public long Dropped { get; private set; }

        /// <summary>Path of the open file, or null before the first write.</summary>
        public string CurrentFile { get; private set; }

        /// <summary>Last I/O error on the writer thread, or null.</summary>
        public string LastError { get; private set; }

        public void Enqueue(string line)
        {
            if (line == null || _stop)
            {
                return;
            }
            lock (_lock)
            {
                if (_pending.Count >= MaxPending)
                {
                    Dropped++;
                    return;
                }
                _pending.Add(line);
            }
        }

        /// <summary>Write now instead of at the next 250 ms poll (errors, session boundaries).</summary>
        public void Kick() => _signal.Set();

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
            long dropped;
            lock (_lock)
            {
                List<string> swap = _pending;
                _pending = _batch;
                _batch = swap;
                dropped = Dropped;
                Dropped = 0;
            }
            if (_batch.Count == 0 && dropped == 0)
            {
                return;
            }
            try
            {
                if (_out == null)
                {
                    OpenFile();
                }
                if (dropped > 0)
                {
                    WriteLine("[log writer] " + dropped + " lines dropped (queue full)");
                }
                foreach (string line in _batch)
                {
                    WriteLine(line);
                }
                _out?.Flush();
            }
            catch (Exception e)
            {
                LastError = e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                _batch.Clear();
            }
        }

        private void WriteLine(string line)
        {
            if (_out == null)
            {
                return;
            }
            _out.Write(line);
            _out.Write('\n');
            _bytes += line.Length + 1;
            if (MaxFileBytes > 0 && _bytes >= MaxFileBytes)
            {
                CloseFile();
                _part++;
                OpenFile();
            }
        }

        private void OpenFile()
        {
            Directory.CreateDirectory(_directory);
            if (_part == 0)
            {
                PruneOldFiles();
            }
            string name = _part == 0 ? _stem + ".log" : _stem + "_part" + _part + ".log";
            string path = Path.Combine(_directory, name);
            _out = new StreamWriter(path, true, new UTF8Encoding(false));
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
            }
        }

        private void PruneOldFiles()
        {
            if (MaxFiles <= 0)
            {
                return;
            }
            FileInfo[] files = new DirectoryInfo(_directory).GetFiles("*" + _suffix + "*.log");
            if (files.Length < MaxFiles)
            {
                return;
            }
            Array.Sort(files, (x, y) => x.LastWriteTimeUtc.CompareTo(y.LastWriteTimeUtc));
            for (int i = 0; i <= files.Length - MaxFiles; i++)
            {
                try
                {
                    files[i].Delete();
                }
                catch (IOException)
                {
                    // Open in another process (an editor); try again next time.
                }
            }
        }
    }
}
