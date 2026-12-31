using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class PathSurvivalTests
    {
        private static readonly List<XZ> Way = new List<XZ> { new XZ(-100000, 0), new XZ(0, 0) };

        private static StampJob Sam(double x, float range, float pk)
        {
            var j = new StampJob { X = x, Z = 0, PkMax = pk, FullFraction = 0.9f, RadarAd = true };
            for (int b = 0; b < RiskBands.Count; b++)
            {
                j.BandRange[b] = range;
            }
            return j;
        }

        private static RiskGrid Grid(params StampJob[] sams)
        {
            var g = new RiskGrid(1000f);
            var s = new RiskStamper();
            foreach (StampJob j in sams)
            {
                s.Enqueue(j);
            }
            s.RunAll(g);
            return g;
        }

        private static SurvivalResult Fly(RiskGrid g, float release = 10000f)
            => PathSurvival.Along(g, Way, RiskBands.Low, release, 500f);

        [Fact]
        public void AnEmptyMapIsSafe()
        {
            SurvivalResult r = Fly(Grid());
            Assert.Equal(1f, r.Reach);
            Assert.Equal(0f, r.Loss);
            Assert.True(r.WorstAt < 0f);
            Assert.InRange(r.ReleaseAt, 89000f, 91000f);
        }

        [Fact]
        public void OneBatteryCountsOnce()
        {
            SurvivalResult r = Fly(Grid(Sam(-50000, 15000f, 0.4f)));
            Assert.InRange(r.Reach, 0.57f, 0.63f);
        }

        [Fact]
        public void TwoBatteriesCountTwice()
        {
            float one = Fly(Grid(Sam(-70000, 10000f, 0.4f))).Reach;
            float two = Fly(Grid(Sam(-70000, 10000f, 0.4f), Sam(-30000, 10000f, 0.4f))).Reach;
            Assert.InRange(two, one * one - 0.01f, one * 0.85f);
        }

        [Fact]
        public void DangerBehindTheReleaseDoesNotLowerTheChanceToGetThere()
        {
            SurvivalResult early = Fly(Grid(Sam(-60000, 8000f, 0.6f)));
            SurvivalResult late = Fly(Grid(Sam(0, 8000f, 0.6f)));
            Assert.True(late.Reach > 0.99f);
            Assert.True(early.Reach < 0.5f);
        }

        [Fact]
        public void DangerAtTheReleasePointIsMetAgainOnTheWayOut()
        {
            SurvivalResult r = Fly(Grid(Sam(0, 15000f, 0.5f)));
            Assert.True(r.Loss > 1f - r.Reach + 0.05f);
        }
    }

    public class RaidPolicyTests
    {
        private static RaidInput Good() => new RaidInput
        {
            Kind = RaidKind.Awacs, Worth = 400f, Reach = 0.7f, ReachFactor = 1f, Loss = 0.6f, Weapons = 5f, TrackAge = 2f, Mobile = true,
        };

        private static RaidVerdict Judge(RaidInput x)
        {
            RaidTuning t = RaidTuning.Default;
            return RaidPolicy.Evaluate(in x, in t);
        }

        [Fact]
        public void AWorthyTargetWithinReachIsAttacked()
        {
            RaidVerdict v = Judge(Good());
            Assert.True(v.Go);
            Assert.InRange(v.Gain, 195f, 197f); // 0.7 · 0.7 · 400
            Assert.InRange(v.MaxHull, 252f, 254f); // (196 / 1.25 - 5) / 0.6
            Assert.True(v.MaxHullBought < v.MaxHull);
        }

        [Fact]
        public void EachConditionAloneRefuses()
        {
            RaidInput x = Good();
            x.Kind = RaidKind.None;
            Assert.Equal("not_a_target", Judge(x).Reason);
            x = Good();
            x.TrackAge = 11f;
            Assert.Equal("stale_track", Judge(x).Reason);
            x = Good();
            x.SaferWay = true;
            Assert.Equal("safer_way", Judge(x).Reason);
            x = Good();
            x.Reach = 0.44f;
            Assert.Equal("out_of_reach", Judge(x).Reason);
            x = Good();
            x.Worth = 10f;
            Assert.Equal("not_worth", Judge(x).Reason);
        }

        [Fact]
        public void GroundTracksMayBeOlderAndBuildingsDoNotMove()
        {
            RaidInput x = Good();
            x.Kind = RaidKind.AirDefence;
            x.TrackAge = 50f;
            Assert.True(Judge(x).Go);
            x.TrackAge = 61f;
            Assert.Equal("stale_track", Judge(x).Reason);
            x.Mobile = false;
            Assert.True(Judge(x).Go);
        }

        [Fact]
        public void TheHullLimitIsWhereTheRaidJustPays()
        {
            RaidInput x = Good();
            RaidVerdict v = Judge(x);
            Assert.InRange(RaidPolicy.Ratio(v.Gain, v.MaxHull, x.Loss, x.Weapons), 1.249f, 1.251f);
            Assert.InRange(RaidPolicy.Ratio(v.Gain, v.MaxHullBought, x.Loss, x.Weapons), 1.499f, 1.501f);
        }

        [Fact]
        public void AnOpeningRaisesThePriorityOnly()
        {
            RaidInput x = Good();
            RaidVerdict closed = Judge(x);
            x.Opening = true;
            RaidVerdict open = Judge(x);
            Assert.True(open.Priority > closed.Priority);
            Assert.Equal(closed.MaxHull, open.MaxHull);
        }

        [Fact]
        public void TheAttackBeginsWithinItsLimits()
        {
            Assert.Equal(25000f, RaidPolicy.CommitDistance(5000f));
            Assert.Equal(40000f, RaidPolicy.CommitDistance(20000f));
            Assert.Equal(45000f, RaidPolicy.CommitDistance(60000f));
        }

        [Fact]
        public void TheRadarIsWorthTheLaunchersItGuides()
        {
            Assert.Equal(90f, RaidPolicy.TargetWorth(RaidKind.AirDefence, 40f, 100f));
            Assert.Equal(300f, RaidPolicy.TargetWorth(RaidKind.Awacs, 200f, 0f));
        }

        private static readonly XZ Target = new XZ(0, 0);
        private static readonly XZ West = new XZ(-80000, 0);
        private static readonly XZ North = new XZ(0, 80000);

        [Fact]
        public void TheSameWayAfterAFailureIsRefusedAndABetterOneIsNot()
        {
            var m = new RaidMemory();
            m.OnFailed(7, 0.6f, Target, West);
            RaidInput x = Good();
            x.Reach = 0.6f;
            x.ReachFactor = m.Factor(7, x.Reach, Target, West);
            Assert.Equal("out_of_reach", Judge(x).Reason); // 0.6 · 0.7 = 0.42
            // The same tick, a battery is gone: risk 0.4 -> 0.28.
            x.Reach = 0.72f;
            x.ReachFactor = m.Factor(7, x.Reach, Target, West);
            Assert.Equal(1f, x.ReachFactor);
            Assert.True(Judge(x).Go);
        }

        [Fact]
        public void FailuresAreForgottenWhenTheSituationChanges()
        {
            var m = new RaidMemory();
            m.OnFailed(7, 0.6f, Target, West);
            Assert.Equal(RaidMemory.FirstFailure, m.Factor(7, 0.6f, Target, West));
            m.OnFailed(7, 0.6f, Target, West);
            Assert.Equal(RaidMemory.SecondFailure, m.Factor(7, 0.6f, Target, West));
            Assert.Equal(1f, m.Factor(8, 0.6f, Target, West));
            Assert.Equal(1f, m.Factor(7, 0.6f, Target, North));
            Assert.Equal(0, m.Count);

            m.OnFailed(7, 0.6f, Target, West);
            Assert.Equal(1f, m.Factor(7, 0.6f, new XZ(0, 11000), West));

            m.OnFailed(7, 0.6f, Target, West);
            m.OnReleased(7);
            Assert.Equal(1f, m.Factor(7, 0.6f, Target, West));
        }
    }
}
