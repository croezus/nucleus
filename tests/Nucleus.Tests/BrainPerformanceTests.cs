using System;
using System.Collections.Generic;
using System.Threading;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>The cheaper brain decides the same: cover search, risk masks, launch check, shared thinking time.</summary>
    public class BrainPerformanceTests
    {
        // ---------------------------------------------------------------- cover

        private static readonly float[] Angles =
        {
            -45f, 45f, -60f, 60f, -75f, 75f, -90f, 90f, -105f, 105f, -120f, 120f, -135f, 135f, -150f, 150f,
        };

        private static readonly float[] Distances = { 500f, 1000f, 1800f, 3000f, 4500f, 6000f };

        /// <summary>The search as it was before 0.22.9's performance pass: two or three rays for every candidate.</summary>
        internal static TerrainCoverResult OldCover(in CoverQuery q)
        {
            var res = new TerrainCoverResult();
            TerrainGrid dem = q.Dem;
            res.AlreadyMasked = !dem.HasLineOfSight(q.ThreatX, q.ThreatY, q.ThreatZ, q.OwnX, q.OwnY, q.OwnZ, q.EarthCurvature, 5f);
            double tx = q.ThreatX - q.OwnX, tz = q.ThreatZ - q.OwnZ, tl = Math.Sqrt(tx * tx + tz * tz);
            if (tl < 10.0) return res;
            double tdx = tx / tl, tdz = tz / tl;
            float tti = q.Tti;
            float spd = q.OwnSpeed > 120f ? q.OwnSpeed : 120f;
            float reach = tti > 0f && !float.IsInfinity(tti) ? Math.Min(q.MaxCoverDist, spd * tti * (q.MaxTtiFraction + 0.15f)) : q.MaxCoverDist;
            double px = 0, pz = 0;
            bool prev = false;
            if (q.HadPrevMask)
            {
                double dx = q.PrevMaskX - q.OwnX, dz = q.PrevMaskZ - q.OwnZ, l = Math.Sqrt(dx * dx + dz * dz);
                if (l > 1.0) { px = dx / l; pz = dz / l; prev = true; }
            }
            float best = float.NegativeInfinity;
            foreach (float dist in Distances)
            {
                if (dist > q.MaxCoverDist || (dist > reach && res.Found)) break;
                foreach (float angle in Angles)
                {
                    if (q.PreferBeamSide && Math.Abs(angle) < 70f) continue;
                    double rad = angle * (Math.PI / 180.0), cos = Math.Cos(rad), sin = Math.Sin(rad);
                    double dirX = tdx * cos - tdz * sin, dirZ = tdx * sin + tdz * cos;
                    float turnCos = (float)(q.OwnFwdX * dirX + q.OwnFwdZ * dirZ);
                    float time = dist / spd + Math.Max(0f, (1f - turnCos) * 2.5f);
                    bool reachable = float.IsInfinity(tti) || tti <= 0f || time <= tti * q.MaxTtiFraction;
                    if (q.PreferBeamSide && !reachable) continue;
                    double cx = q.OwnX + dirX * dist, cz = q.OwnZ + dirZ * dist;
                    float cy = dem.SampleHeight(cx, cz) + q.ClearanceAgl;
                    if (dem.HasLineOfSight(q.ThreatX, q.ThreatY, q.ThreatZ, cx, cy, cz, q.EarthCurvature, 5f)) continue;
                    bool also = !q.HasSeparateMissile || !dem.HasLineOfSight(q.MslX, q.MslY, q.MslZ, cx, cy, cz, q.EarthCurvature, 5f);
                    bool deep = !dem.HasLineOfSight(q.ThreatX, q.ThreatY, q.ThreatZ, cx, cy + 120f, cz, q.EarthCurvature, 5f);
                    float score = 100f + (reachable ? 45f : -35f) + turnCos * 24f - dist * 0.010f + (also ? 18f : 0f) + (deep ? 14f : 0f);
                    if (prev && px * dirX + pz * dirZ > 0.3) score += 12f;
                    if (score > best)
                    {
                        best = score;
                        res.Found = true;
                        res.X = cx; res.Y = cy; res.Z = cz;
                        res.Distance = dist;
                        res.TimeToCover = time;
                        res.AlsoMaskedMissile = also;
                    }
                }
            }
            return res;
        }

        private static TerrainGrid Hills(Random rnd, int n, float peak)
        {
            var data = new ushort[n * n];
            double px = rnd.NextDouble() * 6, pz = rnd.NextDouble() * 6, k = 0.05 + rnd.NextDouble() * 0.15;
            for (int z = 0; z < n; z++)
            {
                for (int x = 0; x < n; x++)
                {
                    double h = 0.5 + 0.25 * Math.Sin(px + x * k) + 0.25 * Math.Sin(pz + z * k * 1.3) + rnd.NextDouble() * 0.05;
                    data[z * n + x] = TerrainGrid.EncodeHeight((float)(h * peak));
                }
            }
            return new TerrainGrid("Hills", 0, 0, 100f, n, n, data);
        }

        internal static CoverQuery RandomQuery(Random rnd, TerrainGrid g, double size)
        {
            double ox = size * (0.2 + 0.6 * rnd.NextDouble()), oz = size * (0.2 + 0.6 * rnd.NextDouble());
            double bearing = rnd.NextDouble() * Math.PI * 2, range = 2000 + rnd.NextDouble() * 20000;
            double heading = rnd.NextDouble() * Math.PI * 2;
            double tx = ox + Math.Cos(bearing) * range, tz = oz + Math.Sin(bearing) * range;
            bool beam = rnd.Next(3) == 0;
            return new CoverQuery
            {
                Dem = g,
                OwnX = ox, OwnY = g.SampleHeight(ox, oz) + 50f + (float)rnd.NextDouble() * 600f, OwnZ = oz,
                OwnFwdX = (float)Math.Cos(heading), OwnFwdZ = (float)Math.Sin(heading),
                OwnSpeed = 100f + (float)rnd.NextDouble() * 300f,
                ClearanceAgl = 85f,
                ThreatX = tx, ThreatY = g.SampleHeight(tx, tz) + 15f + (float)rnd.NextDouble() * 1500f, ThreatZ = tz,
                HasSeparateMissile = rnd.Next(2) == 0,
                MslX = (ox + tx) / 2, MslY = 1500f, MslZ = (oz + tz) / 2,
                Tti = rnd.Next(4) == 0 ? float.PositiveInfinity : 3f + (float)rnd.NextDouble() * 30f,
                HadPrevMask = rnd.Next(2) == 0,
                PrevMaskX = ox + rnd.Next(-3000, 3000), PrevMaskZ = oz + rnd.Next(-3000, 3000),
                EarthCurvature = rnd.Next(2) == 0,
                PreferBeamSide = beam,
                MaxCoverDist = beam ? 3500f : 6500f,
                MaxTtiFraction = beam ? 0.65f : 0.85f,
            };
        }

        [Fact]
        public void CoverSearchFindsTheSameCoverAsBefore()
        {
            var rnd = new Random(20261222);
            int found = 0, masked = 0;
            for (int map = 0; map < 12; map++)
            {
                TerrainGrid g = Hills(rnd, 240, 150f + map * 100f);
                for (int i = 0; i < 250; i++)
                {
                    CoverQuery q = RandomQuery(rnd, g, 24000);
                    TerrainCoverResult was = OldCover(in q), now = TerrainEvasion.FindBestCover(in q);
                    Assert.Equal(was.AlreadyMasked, now.AlreadyMasked);
                    Assert.Equal(was.Found, now.Found);
                    Assert.Equal(was.X, now.X);
                    Assert.Equal(was.Y, now.Y);
                    Assert.Equal(was.Z, now.Z);
                    Assert.Equal(was.TimeToCover, now.TimeToCover);
                    Assert.Equal(was.AlsoMaskedMissile, now.AlsoMaskedMissile);
                    if (now.Found) found++;
                    if (now.AlreadyMasked) masked++;
                }
            }
            Assert.InRange(found, 500, 2900);
            Assert.InRange(masked, 50, 2900);
        }

        [Fact]
        public void CoverWorkerAnswersEveryBotAndSurvivesAStop()
        {
            var rnd = new Random(5);
            TerrainGrid g = Hills(rnd, 240, 700f);
            var worker = new CoverWorker();
            for (int round = 0; round < 2; round++)
            {
                var jobs = new CoverJob[40];
                var expected = new TerrainCoverResult[jobs.Length];
                for (int i = 0; i < jobs.Length; i++)
                {
                    CoverQuery q = RandomQuery(rnd, g, 24000);
                    expected[i] = TerrainEvasion.FindBestCover(in q);
                    jobs[i] = new CoverJob { Query = q };
                    Assert.True(worker.Submit(jobs[i]));
                }
                for (int i = 0; i < jobs.Length; i++)
                {
                    CoverJob job = jobs[i];
                    Assert.True(SpinWait.SpinUntil(() => !job.Pending, 10000));
                    Assert.True(job.TryTake(out TerrainCoverResult r));
                    Assert.Equal(expected[i].Found, r.Found);
                    Assert.Equal(expected[i].X, r.X);
                    Assert.False(job.TryTake(out _));
                }
                worker.Stop(); // a scene change: the next round starts a new thread
            }
            Assert.Equal(0, worker.Failed);
        }

        [Fact]
        public void AFailedCoverSearchIsNoCover()
        {
            var worker = new CoverWorker();
            var job = new CoverJob { Query = new CoverQuery { Dem = new TerrainGrid("Bad", 0, 0, 100f, 2, 2, new ushort[4]), OwnX = double.NaN } };
            worker.Submit(job);
            Assert.True(SpinWait.SpinUntil(() => !job.Pending, 10000));
            Assert.True(job.TryTake(out TerrainCoverResult r));
            Assert.False(r.Found);
            worker.Stop();
        }

        // ---------------------------------------------------------------- masks

        [Fact]
        public void MasksWithAndWithoutAircraftDoNotOverwriteEachOther()
        {
            var cache = new MaskCache();
            object task = new object();
            MaskCache.Slot all = cache.Of(false), ground = cache.Of(true);
            Assert.NotSame(all.Own, ground.Own);
            Assert.False(all.Valid(10, task, null));
            all.Store(10, task, null, all.Own);
            ground.Store(10.1, task, null, ground.Own);
            Assert.True(all.Valid(10.2, task, null));
            Assert.True(ground.Valid(10.2, task, null));
            Assert.Same(all.Own, cache.Of(false).Value);
            Assert.Same(ground.Own, cache.Of(true).Value);
            Assert.False(all.Valid(10.5, task, null));
            Assert.True(ground.Valid(10.5, task, null));
        }

        [Fact]
        public void AMaskIsDroppedWithItsTaskOrPackage()
        {
            MaskCache.Slot slot = new MaskCache().Of(false);
            object task = new object();
            var package = new RiskMask();
            slot.Store(10, task, package, package);
            Assert.True(slot.Valid(10.1, task, package));
            Assert.False(slot.Valid(10.1, new object(), package));
            Assert.False(slot.Valid(10.1, null, null));
            Assert.False(slot.Valid(10.1, task, new RiskMask()));
            Assert.False(slot.Valid(9, task, package)); // a new scene
        }

        // ---------------------------------------------------------------- launch

        [Fact]
        public void LookingLessOftenAlongTheLineOfFireGivesTheSameReason()
        {
            var rnd = new Random(3);
            int skipped = 0;
            for (int i = 0; i < 20000; i++)
            {
                var c = new LaunchCheck
                {
                    Range = rnd.Next(1, 100), Rlaunch = rnd.Next(20, 120), MinRange = rnd.Next(0, 10),
                    OffBoresight = rnd.Next(0, 60), BoresightLimit = 50, InFlightAtTarget = rnd.Next(0, 3), MaxPerTarget = 2,
                    StationReady = rnd.Next(8) != 0, TrackOk = rnd.Next(8) != 0, BdaHold = rnd.Next(10) == 0, Now = 10, NextShotAt = rnd.Next(0, 12),
                    HoldFire = rnd.Next(10) == 0, FlareHold = rnd.Next(10) == 0, BadGeometry = rnd.Next(10) == 0, LowPk = rnd.Next(10) == 0,
                };
                bool terrain = rnd.Next(3) == 0, friendly = rnd.Next(5) == 0;
                LaunchCheck full = c;
                full.TerrainBlocked = terrain;
                full.FriendlyBlocked = friendly;

                string why = LaunchRules.Check(in c);
                bool looked = LaunchRules.NeedsPath(why, 10f, 0f); // the last look is old
                if (looked)
                {
                    c.TerrainBlocked = terrain;
                    c.FriendlyBlocked = friendly;
                    why = LaunchRules.Check(in c);
                }
                else
                {
                    skipped++;
                }
                Assert.Same(LaunchRules.Check(in full), why);
            }
            Assert.True(skipped > 1000);
        }

        [Fact]
        public void AShotNeverGoesWithoutAFreshLook()
        {
            Assert.True(LaunchRules.NeedsPath(LaunchRules.Ok, 10f, 10.9f));
            Assert.False(LaunchRules.NeedsPath(LaunchRules.TooFar, 10f, 10.9f));
            Assert.True(LaunchRules.NeedsPath(LaunchRules.TooFar, 11f, 10.9f)); // it still climbs over the ridge on the way in
            Assert.False(LaunchRules.NeedsPath(LaunchRules.NoTrack, 11f, 10.9f));
        }

        // ---------------------------------------------------------------- budget

        /// <summary>Bots decide every 0.25 s in a fixed order at 50 Hz; returns the worst lateness and counts the runs per bot.</summary>
        private static double Simulate(int bots, long cost, long limit, int[] runs, out long worstFrame)
        {
            var budget = new BrainBudget();
            var due = new double[bots];
            double worst = 0;
            worstFrame = 0;
            for (int step = 0; step < 3000; step++)
            {
                double now = step * 0.02;
                budget.BeginFrame(now, limit);
                for (int b = 0; b < bots; b++)
                {
                    if (now < due[b] || !budget.TryRun((uint)b, ThinkKind.Decide, now, due[b]))
                    {
                        continue;
                    }
                    budget.Charge(cost);
                    worst = Math.Max(worst, now - due[b]);
                    due[b] = now + 0.25;
                    runs[b]++;
                }
                if (step > 100) worstFrame = Math.Max(worstFrame, budget.Spent);
            }
            return worst;
        }

        [Theory]
        [InlineData(50, 100)]  // fits easily
        [InlineData(100, 100)] // fits
        [InlineData(50, 400)]  // 4 ms of work for every ms allowed
        [InlineData(100, 400)]
        public void NobodyStarves(int bots, long cost)
        {
            var runs = new int[bots];
            double worst = Simulate(bots, cost, 1000, runs, out _);
            Assert.InRange(worst, 0.0, BrainBudget.MaxLateSeconds + 0.021);
            int min = int.MaxValue, max = 0;
            foreach (int r in runs)
            {
                min = Math.Min(min, r);
                max = Math.Max(max, r);
            }
            Assert.True(min >= 60.0 / (0.25 + BrainBudget.MaxLateSeconds + 0.04), "least served bot: " + min);
            Assert.True(max <= min * 1.25, $"served {min}..{max} times");
        }

        [Fact]
        public void AStampedeIsSpreadOverFrames()
        {
            // All 50 due in the same step at 100 units each: 5000 at once without a budget.
            Simulate(50, 100, 1000, new int[50], out long worst);
            Assert.InRange(worst, 1, 1100);
        }

        [Fact]
        public void TheLongestWaitingGoesFirst()
        {
            var b = new BrainBudget();
            for (int i = 0; i < 200; i++) b.Charge(100);
            b.BeginFrame(1.00, 90);
            Assert.True(b.TryRun(1, ThinkKind.Decide, 1.00, 0.99));
            b.Charge(100);
            Assert.False(b.TryRun(9, ThinkKind.Decide, 1.00, 0.98)); // does not fit any more
            b.BeginFrame(1.02, 90);
            Assert.False(b.TryRun(1, ThinkKind.Perceive, 1.02, 1.01)); // bot 9 has waited longer
            Assert.True(b.TryRun(9, ThinkKind.Decide, 1.02, 0.98));
            b.Charge(100);
            Assert.True(b.TryRun(1, ThinkKind.Perceive, 1.17, 1.01)); // late by 0.15 s: whatever it costs
        }

        [Fact]
        public void WaitersThatDiedAreForgotten()
        {
            var b = new BrainBudget();
            b.BeginFrame(1, 0);
            Assert.False(b.TryRun(1, ThinkKind.Decide, 1, 1));
            Assert.Equal(1, b.WaitingCount);
            b.BeginFrame(2, 0);
            Assert.Equal(0, b.WaitingCount);
        }
    }
}
