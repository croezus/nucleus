using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace Nucleus.Pure.Statistics
{
    /// <summary>
    /// Writes the files of one match on a background thread: lines appended to tables, and whole files (match, summary) replaced.
    /// No size cap, nothing is ever deleted. One instance per match; <see cref="Dispose"/> writes the rest and stops the thread.
    /// </summary>
    public sealed class StatsWriter : IDisposable
    {
        private struct Item
        {
            public string File;
            public string Text;
            public bool Replace;
        }

        private readonly string _directory;
        private readonly object _lock = new object();
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly Dictionary<string, StreamWriter> _open = new Dictionary<string, StreamWriter>();
        private readonly Thread _thread;
        private List<Item> _pending = new List<Item>(64);
        private List<Item> _batch = new List<Item>(64);
        private volatile bool _stop;

        public StatsWriter(string directory)
        {
            _directory = directory;
            _thread = new Thread(Run) { IsBackground = true, Name = "Nucleus.StatsWriter" };
            _thread.Start();
        }

        public string LastError { get; private set; }

        public void Append(string file, string line) => Add(new Item { File = file, Text = line });

        public void Replace(string file, string text) => Add(new Item { File = file, Text = text, Replace = true });

        public void Dispose()
        {
            _stop = true;
            _signal.Set();
            if (!_thread.Join(2000))
            {
                LastError = "writer thread did not stop in time";
            }
        }

        private void Add(in Item item)
        {
            if (_stop)
            {
                return;
            }
            lock (_lock)
            {
                _pending.Add(item);
            }
        }

        private void Run()
        {
            while (!_stop)
            {
                _signal.WaitOne(1000);
                Drain();
            }
            Drain();
            foreach (StreamWriter w in _open.Values)
            {
                try
                {
                    w.Dispose();
                }
                catch (Exception e)
                {
                    LastError = e.GetType().Name + ": " + e.Message;
                }
            }
            _open.Clear();
        }

        private void Drain()
        {
            lock (_lock)
            {
                List<Item> swap = _pending;
                _pending = _batch;
                _batch = swap;
            }
            foreach (Item item in _batch)
            {
                try
                {
                    Write(item);
                }
                catch (Exception e)
                {
                    LastError = e.GetType().Name + ": " + e.Message;
                }
            }
            if (_batch.Count > 0)
            {
                foreach (StreamWriter w in _open.Values)
                {
                    try
                    {
                        w.Flush();
                    }
                    catch (Exception e)
                    {
                        LastError = e.GetType().Name + ": " + e.Message;
                    }
                }
            }
            _batch.Clear();
        }

        private void Write(in Item item)
        {
            string path = Path.Combine(_directory, item.File);
            if (item.Replace)
            {
                Directory.CreateDirectory(_directory);
                File.WriteAllText(path, item.Text, new UTF8Encoding(false));
                return;
            }
            if (!_open.TryGetValue(item.File, out StreamWriter w))
            {
                Directory.CreateDirectory(_directory);
                w = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
                _open[item.File] = w;
            }
            w.Write(item.Text);
            w.Write('\n');
        }
    }
}
