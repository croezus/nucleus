using System;
using System.Collections.Generic;
using System.Diagnostics;
using Nucleus.Pure.Diagnostics;
using UnityEngine.Profiling;

namespace Nucleus.Core.Diagnostics
{
    /// <summary>
    /// Per-subsystem cost (ROADMAP phase 1 "Diagnostics" §6): ms per rendered frame, average and max over the report interval.
    /// <see cref="Begin"/> / <see cref="End"/> also open Unity profiler samples with the name "Nucleus.&lt;Subsystem&gt;".
    /// <see cref="Stage"/> measures a part of a subsystem (<see cref="PerfStage"/>); its time also counts for the subsystem.
    /// Every frame is timed as well: <c>slow_frame</c> names what a slow one was spent on, <c>perf_frame</c> sums up the interval.
    /// Main thread only; calls must be balanced (use try / finally or using).
    /// </summary>
    internal static class Perf
    {
        private static readonly int N = Subsystems.Count;
        /// <summary>Counters: the subsystems (without their stages), then the stages. All times are exclusive.</summary>
        private static readonly int All = N + PerfStages.Count;
        private static readonly string[] Names = BuildNames("");
        private static readonly string[] SampleNames = BuildNames("Nucleus.");
        private static readonly long[] FrameTicks = new long[All];
        private static readonly double[] FrameMs = new double[All];
        private static readonly double[] WindowSumMs = new double[All];
        private static readonly double[] WindowMaxMs = new double[All];
        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
        private static int _windowFrames;
        private static double _modSumMs;
        private static double _modMaxMs;
        private static float _nextReport;
        private static readonly long[] ChildTicks = new long[16];
        private static int _depth;
        private static readonly FrameMonitor Frames = new FrameMonitor();
        private static long _frameStart;
        private static int _gcAtFrame;
        private static int _gcWindow;
        private static int _fixedSteps;

        /// <summary>Last reported average ms per frame, per subsystem.</summary>
        public static readonly float[] LastAvgMs = new float[N];

        /// <summary>Last reported max ms in one frame, per subsystem.</summary>
        public static readonly float[] LastMaxMs = new float[N];

        public static long Begin(Subsystem s) => Open((int)s);

        public static void End(Subsystem s, long start) => Close((int)s, start);

        /// <summary>Measures a stage until disposed: <c>using (Perf.Stage(PerfStage.BrainAux)) { … }</c>. No allocation.</summary>
        public static StageScope Stage(PerfStage s) => new StageScope(N + (int)s);

        internal readonly struct StageScope : IDisposable
        {
            private readonly int _index;
            private readonly long _start;

            public StageScope(int index)
            {
                _index = index;
                _start = Open(index);
            }

            public void Dispose() => Close(_index, _start);
        }

        private static long Open(int index)
        {
            Profiler.BeginSample(SampleNames[index]);
            if (_depth < ChildTicks.Length)
            {
                ChildTicks[_depth] = 0;
            }
            _depth++;
            return Stopwatch.GetTimestamp();
        }

        private static void Close(int index, long start)
        {
            long elapsed = Stopwatch.GetTimestamp() - start;
            long child = 0;
            if (_depth > 0)
            {
                _depth--;
                if (_depth < ChildTicks.Length)
                {
                    child = ChildTicks[_depth];
                    ChildTicks[_depth] = 0;
                }
                if (_depth > 0 && _depth - 1 < ChildTicks.Length)
                {
                    ChildTicks[_depth - 1] += elapsed;
                }
            }
            long exclusive = elapsed - child;
            if (exclusive > 0)
            {
                FrameTicks[index] += exclusive;
            }
            Profiler.EndSample();
        }

        /// <summary>Measured to name the culprit of a slow frame, but the game's own work: not part of the mod's or the director's cost.</summary>
        private static readonly int GameSpawn = N + (int)PerfStage.DirectorGameSpawn;

        /// <summary>One physics step began (several in one rendered frame multiply the cost of everything in FixedUpdate).</summary>
        public static void FixedStep() => _fixedSteps++;

        /// <summary>Closes the current frame. Called once per frame (LateUpdate).</summary>
        public static void FrameRoll()
        {
            double mod = 0.0;
            for (int i = 0; i < All; i++)
            {
                double ms = FrameTicks[i] * TicksToMs;
                FrameTicks[i] = 0;
                FrameMs[i] = ms;
                if (i != GameSpawn)
                {
                    mod += ms;
                }
            }
            for (int i = 0; i < PerfStages.Count; i++)
            {
                Count(N + i, FrameMs[N + i]);
            }
            for (int i = 0; i < N; i++)
            {
                double total = FrameMs[i];
                for (int k = 0; k < PerfStages.Count; k++)
                {
                    if ((int)PerfStages.Parent((PerfStage)k) == i && N + k != GameSpawn)
                    {
                        total += FrameMs[N + k];
                    }
                }
                Count(i, total);
            }
            _windowFrames++;
            _modSumMs += mod;
            _modMaxMs = Math.Max(_modMaxMs, mod);

            long now = Stopwatch.GetTimestamp();
            int gc = GC.CollectionCount(0);
            if (_frameStart != 0)
            {
                double frame = (now - _frameStart) * TicksToMs;
                int collected = gc - _gcAtFrame;
                _gcWindow += collected;
                double median = Frames.Median;
                if (Frames.Add(frame, mod, now * TicksToMs * 0.001, out int skipped))
                {
                    EmitSlow(frame, median, mod, collected, skipped);
                }
            }
            _frameStart = now;
            _gcAtFrame = gc;
            _fixedSteps = 0;
        }

        private static void Count(int index, double ms)
        {
            WindowSumMs[index] += ms;
            if (ms > WindowMaxMs[index])
            {
                WindowMaxMs[index] = ms;
            }
        }

        private static void EmitSlow(double frame, double median, double mod, int collected, int skipped)
        {
            var e = TraceEvent.Of(Subsystem.Diagnostics, TraceKind.SlowFrame);
            e.A = TakeTop(out e.F3);
            e.B = TakeTop(out e.F4);
            e.C = TakeTop(out e.F5);
            e.I0 = collected;
            e.I1 = BotsInCombat();
            e.I2 = _fixedSteps;
            e.F0 = (float)frame;
            e.F1 = (float)median;
            e.F2 = (float)mod;
            e.F6 = skipped;
            e.F7 = UnityEngine.Time.timeScale;
            TraceLog.Emit(ref e, null);
        }

        /// <summary>The most expensive counter of the frame not taken yet; null when nothing is left.</summary>
        private static string TakeTop(out float ms)
        {
            int best = 0;
            for (int i = 1; i < All; i++)
            {
                if (FrameMs[i] > FrameMs[best])
                {
                    best = i;
                }
            }
            ms = (float)FrameMs[best];
            if (FrameMs[best] <= 0.0)
            {
                ms = float.NaN;
                return null;
            }
            FrameMs[best] = 0.0;
            return Names[best];
        }

        /// <summary>Bots whose pilot is in its combat state (the ones the brain thinks for).</summary>
        private static int BotsInCombat()
        {
            int n = 0;
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                Pilot p = bots[i].Pilot;
                if ((object)p != null && !bots[i].DeathReported && p.currentState != null
                    && (ReferenceEquals(p.currentState, p.AICombatState) || ReferenceEquals(p.currentState, p.AIHeloCombatState)))
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>Every report interval: stores averages, writes perf trace events and checks the budget.</summary>
        public static void MaybeReport(float now)
        {
            if (now < _nextReport)
            {
                return;
            }
            float interval = NucleusConfig.PerfReportSeconds.Value;
            bool first = _nextReport == 0f;
            _nextReport = now + interval;
            if (first || _windowFrames == 0)
            {
                ResetWindow();
                return;
            }
            for (int i = 0; i < All; i++)
            {
                float avg = (float)(WindowSumMs[i] / _windowFrames);
                float max = (float)WindowMaxMs[i];
                if (i < N)
                {
                    LastAvgMs[i] = avg;
                    LastMaxMs[i] = max;
                }
                if (WindowSumMs[i] <= 0)
                {
                    continue;
                }
                var e = TraceEvent.Of(Subsystem.Diagnostics, TraceKind.Perf);
                e.A = Names[i];
                e.F0 = avg;
                e.F1 = max;
                e.F2 = UnityEngine.Time.timeScale; // time acceleration at the report (1 = real time)
                TraceLog.Emit(ref e, null);
                if (i < N)
                {
                    Anomalies.CheckBudget((Subsystem)i, avg);
                }
            }
            var f = TraceEvent.Of(Subsystem.Diagnostics, TraceKind.PerfFrame);
            f.I0 = _gcWindow;
            f.I1 = BotsInCombat();
            f.I2 = BotRegistry.Count;
            f.F0 = (float)Frames.WindowPercentile(0.5);
            f.F1 = (float)Frames.WindowPercentile(0.99);
            f.F2 = (float)Frames.WindowMax;
            f.F3 = (float)(_modSumMs / _windowFrames);
            f.F4 = (float)_modMaxMs;
            f.F5 = Frames.WindowFrames;
            f.F6 = UnityEngine.Time.timeScale;
            TraceLog.Emit(ref f, null);
            ResetWindow();
        }

        public static void Reset()
        {
            Array.Clear(FrameTicks, 0, All);
            Array.Clear(LastAvgMs, 0, N);
            Array.Clear(LastMaxMs, 0, N);
            _depth = 0;
            _frameStart = 0;
            _fixedSteps = 0;
            Frames.Reset();
            ResetWindow();
        }

        private static void ResetWindow()
        {
            Array.Clear(WindowSumMs, 0, All);
            Array.Clear(WindowMaxMs, 0, All);
            _windowFrames = 0;
            _modSumMs = 0.0;
            _modMaxMs = 0.0;
            _gcWindow = 0;
            Frames.ResetWindow();
        }

        private static string[] BuildNames(string prefix)
        {
            var names = new string[All];
            for (int i = 0; i < N; i++)
            {
                names[i] = prefix + Subsystems.Names[i];
            }
            for (int i = 0; i < PerfStages.Count; i++)
            {
                names[N + i] = prefix + PerfStages.Name((PerfStage)i);
            }
            return names;
        }
    }
}
