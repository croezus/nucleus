using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using Nucleus.Pure.Diagnostics;
using Xunit;

namespace Nucleus.Tests
{
    public class TraceJsonTests
    {
        private static JsonElement Format(TraceEvent e)
        {
            var sb = new StringBuilder();
            TraceJson.AppendEvent(sb, in e);
            return JsonDocument.Parse(sb.ToString()).RootElement;
        }

        [Fact]
        public void BrainModeEventUsesSchemaNames()
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainMode);
            e.Time = 12.3456;
            e.Frame = 99;
            e.UnitId = 17;
            e.UnitType = "KR-67";
            e.Faction = "BDF";
            e.A = "wvr";
            e.B = "merge_done";
            e.I0 = 23;
            e.F0 = 15234.5f;

            JsonElement json = Format(e);
            Assert.Equal("brain_mode", json.GetProperty("ev").GetString());
            Assert.Equal("Brain", json.GetProperty("sub").GetString());
            Assert.Equal(12.346, json.GetProperty("t").GetDouble(), 3);
            Assert.Equal(17u, json.GetProperty("id").GetUInt32());
            Assert.Equal("wvr", json.GetProperty("to").GetString());
            Assert.Equal("merge_done", json.GetProperty("reason").GetString());
            Assert.Equal(23, json.GetProperty("tgt").GetInt64());
            Assert.Equal(15234.5, json.GetProperty("dist").GetDouble(), 1);
        }

        [Fact]
        public void NaNBecomesNullAndStringsAreEscaped()
        {
            var e = TraceEvent.Of(Subsystem.Patches, TraceKind.Exception);
            e.A = "Where \"quoted\"";
            e.B = "line1\nline2\\ \u0001";
            JsonElement json = Format(e);
            Assert.Equal("Where \"quoted\"", json.GetProperty("where").GetString());
            Assert.Equal("line1\nline2\\ \u0001", json.GetProperty("message").GetString());

            var perf = TraceEvent.Of(Subsystem.Diagnostics, TraceKind.Perf);
            perf.A = "Hosting";
            perf.F0 = float.NaN;
            perf.F1 = float.PositiveInfinity;
            JsonElement p = Format(perf);
            Assert.Equal(JsonValueKind.Null, p.GetProperty("avgMs").ValueKind);
            Assert.Equal(JsonValueKind.Null, p.GetProperty("maxMs").ValueKind);
        }

        /// <summary>N-51: a number nobody measured is null, a measured 0 stays 0.</summary>
        [Fact]
        public void UnsetNumbersAreNull()
        {
            var e = TraceEvent.Of(Subsystem.Player, TraceKind.Sample);
            for (int i = 0; i < 20; i++)
            {
                Assert.True(float.IsNaN(e.GetF(i)), "F" + i);
            }
            e.F3 = 0f;
            JsonElement json = Format(e);
            Assert.Equal(0, json.GetProperty("spd").GetDouble());
            Assert.Equal(JsonValueKind.Null, json.GetProperty("pitch").ValueKind);
            Assert.Equal(JsonValueKind.Null, json.GetProperty("ctrlFlags").ValueKind);
            Assert.Equal(0, json.GetProperty("tgt").GetInt64()); // ids: 0 = none
        }

        [Fact]
        public void UnitFieldsOmittedWithoutUnit()
        {
            var e = TraceEvent.Of(Subsystem.Overlay, TraceKind.Bookmark);
            e.A = "manual";
            JsonElement json = Format(e);
            Assert.False(json.TryGetProperty("id", out _));
            Assert.Equal("bookmark", json.GetProperty("ev").GetString());
        }

        [Fact]
        public void EveryKindHasASchema()
        {
            foreach (TraceKind kind in Enum.GetValues(typeof(TraceKind)))
            {
                Assert.False(string.IsNullOrEmpty(TraceSchema.For(kind).Event));
                if (kind != TraceKind.Raw)
                {
                    Assert.NotEqual("raw", TraceSchema.For(kind).Event);
                }
            }
        }

        /// <summary>N-46: the gun and line-of-sight flags are written.</summary>
        [Fact]
        public void RiskTypeWritesItsFlags()
        {
            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RiskType);
            e.I0 = 1;
            JsonElement json = Format(e);
            Assert.Equal(1, json.GetProperty("gun").GetInt64());
            Assert.Equal(0, json.GetProperty("los").GetInt64());
        }

        [Fact]
        public void PlayerFightEventUsesSchemaNames()
        {
            var e = TraceEvent.Of(Subsystem.Player, TraceKind.PlayerFight);
            e.Time = 42.5;
            e.Frame = 1000;
            e.UnitId = 7;
            e.UnitType = "FS-20 Vortex";
            e.Faction = "Boscali";
            e.A = "wvr";
            e.B = "FA_OFF";
            e.I0 = 19;
            e.I1 = 0;
            e.F0 = 2400f;
            e.F2 = 265f;
            e.F4 = 28.5f;
            e.F5 = 24.1f;

            JsonElement json = Format(e);
            Assert.Equal("player_fight", json.GetProperty("ev").GetString());
            Assert.Equal("Player", json.GetProperty("sub").GetString());
            Assert.Equal("wvr", json.GetProperty("phase").GetString());
            Assert.Equal("FA_OFF", json.GetProperty("flags").GetString());
            Assert.Equal(19, json.GetProperty("tgt").GetInt64());
            Assert.Equal(28.5, json.GetProperty("aoa").GetDouble(), 1);
            Assert.Equal(24.1, json.GetProperty("turnRate").GetDouble(), 1);
        }
    }

    public class TraceWriterTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "nucleus-tests-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, true);
            }
        }

        [Fact]
        public void SessionWritesHeaderEventsAndEnd()
        {
            using (var writer = new TraceWriter(_dir, 1024, 0, 10))
            {
                writer.Enqueue(new TraceEvent { Kind = TraceKind.SessionStart, A = "run1", Raw = "{\"ev\":\"session\"}" });
                for (int i = 0; i < 5; i++)
                {
                    var e = TraceEvent.Of(Subsystem.Core, TraceKind.PilotState);
                    e.A = "a";
                    e.B = "b";
                    writer.Enqueue(in e);
                }
                writer.Enqueue(TraceEvent.Of(Subsystem.Core, TraceKind.SessionEnd));
            }
            string[] lines = File.ReadAllLines(Path.Combine(_dir, "run1", "run1.jsonl"));
            Assert.Equal(7, lines.Length);
            Assert.Equal("{\"ev\":\"session\"}", lines[0]);
            Assert.Contains("\"ev\":\"session_end\"", lines[6]);
            foreach (string line in lines)
            {
                JsonDocument.Parse(line).Dispose();
            }
        }

        [Fact]
        public void EventsOutsideASessionAreNotWritten()
        {
            using (var writer = new TraceWriter(_dir, 1024, 0, 10))
            {
                writer.Enqueue(TraceEvent.Of(Subsystem.Core, TraceKind.PilotState));
            }
            Assert.False(Directory.Exists(_dir) && Directory.GetFileSystemEntries(_dir).Length > 0);
        }

        private static void Run(TraceWriter writer, string stem, int events = 0)
        {
            writer.Enqueue(new TraceEvent { Kind = TraceKind.SessionStart, A = stem, Raw = "{}" });
            for (int i = 0; i < events; i++)
            {
                writer.Enqueue(TraceEvent.Of(Subsystem.Core, TraceKind.BotRemoved));
            }
            writer.Enqueue(TraceEvent.Of(Subsystem.Core, TraceKind.SessionEnd));
        }

        /// <summary>A match of day <paramref name="day"/> with a trace, a text log and a report.</summary>
        private string OldMatch(string stem, int day)
        {
            string dir = Path.Combine(_dir, stem);
            Directory.CreateDirectory(dir);
            foreach (string end in new[] { ".jsonl", "_nucleus.log", "_audit.md" })
            {
                File.WriteAllText(Path.Combine(dir, stem + end), "{}");
                File.SetLastWriteTimeUtc(Path.Combine(dir, stem + end), new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc));
            }
            return dir;
        }

        [Fact]
        public void PartsOfOneMatchStayTogether()
        {
            using (var writer = new TraceWriter(_dir, 4096, 400, 1))
            {
                Run(writer, "s0", 20);
            }
            string[] files = Directory.GetFiles(Path.Combine(_dir, "s0")).Select(Path.GetFileName).ToArray();
            Assert.Contains("s0.jsonl", files);
            Assert.Contains("s0_part2.jsonl", files); // the cap counts matches, not parts
            Assert.Empty(Directory.GetFiles(_dir));
        }

        [Fact]
        public void OldestMatchesAreDeletedWhole()
        {
            string first = OldMatch("m1", 1);
            string second = OldMatch("m2", 2);
            string third = OldMatch("m3", 3);
            using (var writer = new TraceWriter(_dir, 1024, 0, 2))
            {
                Run(writer, "run");
            }
            Assert.False(Directory.Exists(first));
            Assert.False(Directory.Exists(second));
            Assert.Equal(3, Directory.GetFiles(third).Length);
            Assert.True(File.Exists(Path.Combine(_dir, "run", "run.jsonl")));
        }

        [Fact]
        public void PruningLeavesEverythingElseAlone()
        {
            string old = OldMatch("m1", 1);
            string note = Path.Combine(old, "my notes.txt");
            File.WriteAllText(note, "x");
            string flat = Path.Combine(_dir, "20260101_000000_Old.jsonl"); // written before the match folders
            File.WriteAllText(flat, "{}");
            string other = Path.Combine(_dir, "headless", "a.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(other));
            File.WriteAllText(other, "{}");
            using (var writer = new TraceWriter(_dir, 1024, 0, 1))
            {
                Run(writer, "run");
            }
            Assert.Equal(new[] { note }, Directory.GetFiles(old));
            Assert.True(File.Exists(flat));
            Assert.True(File.Exists(other));
        }

        /// <summary>N-45: the oldest trace is open in another program without delete sharing.</summary>
        [Fact]
        public void LockedOldFileDoesNotStopTheRecording()
        {
            string locked = Path.Combine(OldMatch("m1", 1), "m1.jsonl");
            string next = OldMatch("m2", 2);
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var writer = new TraceWriter(_dir, 1024, 0, 1))
            {
                Run(writer, "run");
            }
            Assert.Equal(2, File.ReadAllLines(Path.Combine(_dir, "run", "run.jsonl")).Length);
            Assert.True(File.Exists(locked)); // still marks the folder, so the next match tries again
            Assert.False(Directory.Exists(next)); // the pruning went on after the locked file
        }

        [Fact]
        public void FullQueueDropsAndCounts()
        {
            var queue = new TraceQueue(16);
            for (int i = 0; i < 20; i++)
            {
                queue.Enqueue(TraceEvent.Of(Subsystem.Core, TraceKind.BotRemoved));
            }
            Assert.Equal(4, queue.Dropped);
            Assert.Equal(16, queue.Swap(out _));
            Assert.Equal(0, queue.Swap(out _));
        }
    }

    public class LogDeduperTests
    {
        [Fact]
        public void RepeatsInsideWindowAreCountedThenReported()
        {
            var d = new LogDeduper(5);
            Assert.True(d.ShouldLog("x", 2, 0));
            Assert.False(d.ShouldLog("x", 2, 1));
            Assert.False(d.ShouldLog("x", 2, 2));
            Assert.True(d.ShouldLog("y", 3, 2));

            var output = new List<LogDeduper.Repeat>();
            d.Flush(4, output);
            Assert.Empty(output);
            d.Flush(6, output);
            Assert.Single(output);
            Assert.Equal("x", output[0].Message);
            Assert.Equal(2, output[0].Count);
            Assert.Equal(2, output[0].Tag);
            Assert.True(d.ShouldLog("x", 2, 6.5));
        }

        [Fact]
        public void ZeroWindowDisablesDedup()
        {
            var d = new LogDeduper(0);
            Assert.True(d.ShouldLog("x", 0, 0));
            Assert.True(d.ShouldLog("x", 0, 0));
        }
    }

    public class FlipFlopDetectorTests
    {
        [Fact]
        public void ReportsOnlyWhenTooManySwitchesInWindowOncePerWindow()
        {
            var f = new FlipFlopDetector();
            bool any = false;
            for (int i = 0; i < 3; i++)
            {
                any |= f.Record(i * 5.0, 3, 10);
            }
            Assert.False(any); // slow switches

            f.Reset();
            Assert.False(f.Record(100, 3, 10));
            Assert.False(f.Record(101, 3, 10));
            Assert.False(f.Record(102, 3, 10));
            Assert.True(f.Record(103, 3, 10));
            Assert.False(f.Record(104, 3, 10)); // already reported in this window
            Assert.False(f.Record(113, 3, 10));   // last 4: 102..113, span 11 s
            Assert.False(f.Record(113.5, 3, 10)); // 103..113.5, span 10.5 s
            Assert.True(f.Record(114, 3, 10));    // 104..114, span 10 s, 11 s after the last report
        }
    }

    public class TraceTextTests
    {
        [Fact]
        public void DefeatEventIsReadableAndSkipsNaN()
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainDefeat);
            e.UnitId = 125;
            e.UnitType = "FS-12 Revoker";
            e.A = "beam";
            e.B = "best";
            e.I0 = 127;
            e.F0 = 11764.036f;
            e.F1 = 7.5f;
            e.F2 = float.NaN; // mslSpeed: left out
            var sb = new StringBuilder();
            TraceText.AppendEvent(sb, in e);
            string line = sb.ToString();
            Assert.StartsWith("FS-12 Revoker #125 brain_defeat maneuver=beam choice=best msl=127 dist=11764.04 tti=7.5", line);
            Assert.DoesNotContain("mslSpeed", line);
        }

        [Fact]
        public void LogEventUsesLevelAndMessage()
        {
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Log);
            e.A = "info";
            e.B = "Session started";
            var sb = new StringBuilder();
            TraceJson.AppendEvent(sb, in e);
            JsonElement root = JsonDocument.Parse(sb.ToString()).RootElement;
            Assert.Equal("log", root.GetProperty("ev").GetString());
            Assert.Equal("info", root.GetProperty("level").GetString());
            Assert.Equal("Session started", root.GetProperty("message").GetString());
        }
    }

    public class ConfigEventTests
    {
        [Fact]
        public void ConfigEventCarriesKeyAndValue()
        {
            var e = TraceEvent.Of(Subsystem.Core, TraceKind.Config);
            e.A = "Tactics.Enabled";
            e.B = "false";
            var sb = new StringBuilder();
            TraceJson.AppendEvent(sb, in e);
            JsonElement root = JsonDocument.Parse(sb.ToString()).RootElement;
            Assert.Equal("config", root.GetProperty("ev").GetString());
            Assert.Equal("Tactics.Enabled", root.GetProperty("key").GetString());
            Assert.Equal("false", root.GetProperty("value").GetString());
        }

        [Fact]
        public void MissileGoneCarriesTargetState()
        {
            var e = TraceEvent.Of(Subsystem.Vanilla, TraceKind.MissileGone);
            e.A = "ARH";
            e.B = "out";
            e.I0 = 129;
            e.I1 = 125;
            e.F0 = 12.5f;
            e.F1 = float.NaN;
            var sb = new StringBuilder();
            TraceJson.AppendEvent(sb, in e);
            JsonElement root = JsonDocument.Parse(sb.ToString()).RootElement;
            Assert.Equal("msl_gone", root.GetProperty("ev").GetString());
            Assert.Equal("out", root.GetProperty("tgtState").GetString());
            Assert.Equal(129, root.GetProperty("msl").GetInt32());
            Assert.Equal(125, root.GetProperty("tgt").GetInt32());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("tgtDist").ValueKind);
        }

        [Fact]
        public void PerfEventCarriesTimeScale()
        {
            var e = TraceEvent.Of(Subsystem.Diagnostics, TraceKind.Perf);
            e.A = "Tactics";
            e.F2 = 2f;
            var sb = new StringBuilder();
            TraceJson.AppendEvent(sb, in e);
            Assert.Equal(2.0, JsonDocument.Parse(sb.ToString()).RootElement.GetProperty("timeScale").GetDouble());
        }
    }

    public class TextLogWriterTests
    {
        [Fact]
        public void WritesLinesAndPrunesOldFiles()
        {
            string dir = Path.Combine(Path.GetTempPath(), "nucleus_textlog_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    string old = Path.Combine(dir, "2026010" + i + "_000000_nucleus.log");
                    File.WriteAllText(old, "old");
                    File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-10 + i));
                }
                File.WriteAllText(Path.Combine(dir, "keep.jsonl"), "{}");

                using (var writer = new TextLogWriter(dir, "20261118_120000_nucleus", "_nucleus", 0, 3))
                {
                    writer.Enqueue("first");
                    writer.Enqueue("second");
                }

                string path = Path.Combine(dir, "20261118_120000_nucleus.log");
                Assert.Equal(new[] { "first", "second" }, File.ReadAllLines(path));
                string[] logs = Directory.GetFiles(dir, "*_nucleus*.log").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                Assert.Equal(new[] { "20260101_000000_nucleus.log", "20260102_000000_nucleus.log", "20261118_120000_nucleus.log" }, logs);
                Assert.True(File.Exists(Path.Combine(dir, "keep.jsonl")));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }

    public class TraceSchemaTests
    {
        [Fact]
        public void AllTraceKindsHaveUniqueEventSchemas()
        {
            var events = new HashSet<string>(StringComparer.Ordinal);
            foreach (TraceKind kind in Enum.GetValues(typeof(TraceKind)))
            {
                TraceSchema schema = TraceSchema.For(kind);
                Assert.NotNull(schema);
                Assert.False(string.IsNullOrEmpty(schema.Event), $"TraceKind.{kind} has empty event name");
                Assert.True(events.Add(schema.Event), $"Duplicate event name '{schema.Event}' for TraceKind.{kind}");
            }
        }

        [Fact]
        public void KeySchemasExposeExpectedFields()
        {
            TraceSchema profile = TraceSchema.For(TraceKind.BrainProfile);
            Assert.Equal("brain_profile", profile.Event);
            Assert.Equal(5, profile.F.Length);

            TraceSchema fuel = TraceSchema.For(TraceKind.BrainFuel);
            Assert.Equal("brain_fuel", fuel.Event);
            Assert.Equal(5, fuel.F.Length);

            TraceSchema roles = TraceSchema.For(TraceKind.DirRoles);
            Assert.Equal("dir_roles", roles.Event);
            Assert.Equal(11, roles.F.Length);
            Assert.Equal("volley", roles.F[10]);
            Assert.NotNull(roles.I1);

            // N-52: the order RiskRoutes.Fill writes.
            TraceSchema route = TraceSchema.For(TraceKind.RiskRoute);
            Assert.Equal("pts", route.I0);
            Assert.Equal("tgt", route.I1);
            Assert.Equal(new[] { "directMax", "routeMax", "directExp", "routeExp", "ratio", "alr", "band", "ms", "extra", "expanded", "maxStepMs", "frames" }, route.F);

            TraceSchema assign = TraceSchema.For(TraceKind.DirAssign);
            Assert.Equal("dir_assign", assign.Event);
            Assert.Equal(new[] { "dist", "alr", "engageR", "pushIn", "score", "req", "near", "nearDist", "plain", "nearShare" }, assign.F);
        }
    }
}
