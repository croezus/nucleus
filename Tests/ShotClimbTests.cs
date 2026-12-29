using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    public class ShotClimbTests
    {
        private static ShotClimbInput Blocked() => new ShotClimbInput
        {
            Blocked = true,
            Verdict = LaunchRules.Ok,
            OwnY = 300f,
            RequiredY = 1800f,
            PreferredY = 2300f,
            Speed = 250f,
            Corner = 200f,
            CeilingY = 14000f,
            MaxClimb = 6000f,
            Range = 60000f,
            MinRange = 5000f,
            Closure = 300f,
            Risk = 0.1f,
            RiskLimit = 0.4f,
        };

        [Fact]
        public void ClimbsToTheAltitudeThatLeavesNoCover()
        {
            ShotClimbInput p = Blocked();
            Assert.Same(ShotClimb.Ok, ShotClimb.Judge(in p, p.OwnY));
            Assert.Equal(2300f, ShotClimb.Goal(in p, p.OwnY));

            // The preferred altitude is out of reach: the required one is enough for the shot.
            p.PreferredY = 9000f;
            Assert.Same(ShotClimb.Ok, ShotClimb.Judge(in p, p.OwnY));
            Assert.Equal(1800f, ShotClimb.Goal(in p, p.OwnY));
        }

        [Fact]
        public void RefusesForEveryReason()
        {
            ShotClimbInput p = Blocked();
            p.Blocked = false;
            Assert.Same(ShotClimb.NotBlocked, ShotClimb.Judge(in p, p.OwnY));

            p = Blocked();
            p.Verdict = LaunchRules.LowPk;
            Assert.Same(ShotClimb.OtherRule, ShotClimb.Judge(in p, p.OwnY));

            p = Blocked();
            p.Verdict = LaunchRules.OffNose;
            Assert.Same(ShotClimb.Ok, ShotClimb.Judge(in p, p.OwnY));

            p = Blocked();
            p.MissileInbound = true;
            Assert.Same(ShotClimb.Missile, ShotClimb.Judge(in p, p.OwnY));

            p = Blocked();
            p.CeilingY = 1500f;
            Assert.Same(ShotClimb.Ceiling, ShotClimb.Judge(in p, p.OwnY));

            p = Blocked();
            p.MaxClimb = 1000f;
            Assert.Same(ShotClimb.Ceiling, ShotClimb.Judge(in p, p.OwnY));

            p = Blocked();
            p.Range = 8000f; // 10 s to the minimum range, the climb takes 17 s
            Assert.Same(ShotClimb.TooLong, ShotClimb.Judge(in p, p.OwnY));

            p = Blocked();
            p.Risk = 0.5f;
            Assert.Same(ShotClimb.TooRisky, ShotClimb.Judge(in p, p.OwnY));
            p.RiskLimit = 0f; // no risk map
            Assert.Same(ShotClimb.Ok, ShotClimb.Judge(in p, p.OwnY));
        }

        [Fact]
        public void HoldsBrieflyAfterThePathClears()
        {
            var s = new ShotClimbState();
            ShotClimbInput p = Blocked();
            Assert.Equal(ShotClimbEvent.Start, ShotClimb.Step(ref s, in p, 7, 100f, out _));
            Assert.Equal(2300f, s.GoalY);

            p.OwnY = 1500f;
            p.Blocked = false;
            Assert.Equal(ShotClimbEvent.None, ShotClimb.Step(ref s, in p, 7, 102f, out _));
            Assert.True(s.Active);
            Assert.Equal(1500f, s.GoalY); // level: nose onto the target
            Assert.Equal(ShotClimbEvent.End, ShotClimb.Step(ref s, in p, 7, 104f, out _));
            Assert.False(s.Active);

            // Blocked again: no waiting after a normal end.
            p.Blocked = true;
            Assert.Equal(ShotClimbEvent.Start, ShotClimb.Step(ref s, in p, 7, 104.25f, out _));
        }

        [Fact]
        public void WaitsAfterARefusalAndGivesUpASlowClimb()
        {
            var s = new ShotClimbState();
            ShotClimbInput p = Blocked();
            p.Risk = 0.9f;
            Assert.Equal(ShotClimbEvent.Refused, ShotClimb.Step(ref s, in p, 7, 100f, out string why));
            Assert.Same(ShotClimb.TooRisky, why);
            p.Risk = 0f;
            Assert.Equal(ShotClimbEvent.None, ShotClimb.Step(ref s, in p, 7, 110f, out _));
            Assert.Equal(ShotClimbEvent.Start, ShotClimb.Step(ref s, in p, 7, 115.5f, out _));

            ShotClimbEvent ev = ShotClimbEvent.None;
            float t = 115.5f;
            while (ev == ShotClimbEvent.None && t < 300f)
            {
                t += 1f;
                ev = ShotClimb.Step(ref s, in p, 7, t, out why);
            }
            Assert.Equal(ShotClimbEvent.Refused, ev);
            Assert.Same(ShotClimb.TooLong, why);
            Assert.InRange(t - 115.5f, ShotClimb.TimeoutSeconds, ShotClimb.TimeoutSeconds + 1.1f);

            // Another target starts afresh.
            Assert.Equal(ShotClimbEvent.Start, ShotClimb.Step(ref s, in p, 8, t + 1f, out _));
        }

        [Fact]
        public void TheClimbLimitCountsFromTheStart()
        {
            var s = new ShotClimbState();
            ShotClimbInput p = Blocked();
            p.MaxClimb = 2500f;
            Assert.Equal(ShotClimbEvent.Start, ShotClimb.Step(ref s, in p, 7, 0f, out _));
            p.OwnY = 1700f;
            p.RequiredY = 3000f; // 1300 m more, but 2700 m from the start
            p.PreferredY = 3000f;
            Assert.Equal(ShotClimbEvent.Refused, ShotClimb.Step(ref s, in p, 7, 1f, out string why));
            Assert.Same(ShotClimb.Ceiling, why);
        }

        [Fact]
        public void PitchFollowsSpeedAndLevelsOff()
        {
            Assert.Equal(ShotClimb.MaxClimbDeg, ShotClimb.PitchDeg(5000f, 250f, 200f), 2);
            Assert.InRange(ShotClimb.PitchDeg(5000f, 110f, 140f), 10f, 25f); // a slow jet climbs too
            Assert.Equal(0f, ShotClimb.PitchDeg(5000f, 70f, 140f));
            Assert.True(ShotClimb.PitchDeg(100f, 250f, 200f) < 10f);
            Assert.Equal(0f, ShotClimb.PitchDeg(-50f, 250f, 200f));
        }

        [Fact]
        public void LongShotAtATarantulaBehindAMountain()
        {
            // 60 km shot along X, a 1500 m mountain 4.5 km in front of a target at 200 m.
            const int w = 700, h = 20;
            var data = new ushort[w * h];
            for (int z = 0; z < h; z++)
            {
                for (int x = 0; x < w; x++)
                {
                    float d = Math.Abs(x * 100f + 50f - 55500f);
                    data[z * w + x] = TerrainGrid.EncodeHeight(Math.Max(20f, 1500f - d));
                }
            }
            var g = new TerrainGrid("Mountain", 0, 0, 100f, w, h, data);
            const float loft = 3200f;
            float required = g.BlockingRidgeHeight(50, 300f, 1000, 60050, 200f, 1000, loft, 50f, 150f, true);
            float ducked = g.BlockingRidgeHeight(50, 300f, 1000, 60050, 50f, 1000, loft, 50f, 150f, true);
            Assert.True(required > 1550f, "above the mountain itself, got " + required);
            Assert.True(ducked > required);
            Assert.Equal(0f, g.BlockingRidgeHeight(50, required + 1f, 1000, 60050, 200f, 1000, loft, 50f, 150f, true));

            ShotClimbInput p = Blocked();
            p.RequiredY = required + 120f;
            p.PreferredY = ducked + 120f;
            p.MaxClimb = 12000f;
            p.Speed = 600f;
            var s = new ShotClimbState();
            Assert.Equal(ShotClimbEvent.Start, ShotClimb.Step(ref s, in p, 7, 0f, out _));
            Assert.True(s.GoalY >= required);
        }
    }
}
