using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Airbase importance, wanted and missing air defence, pressure, stance and priorities.</summary>
    public class AirbaseAssessmentTests
    {
        [Fact]
        public void Importance_AndWantedAirDefence()
        {
            Assert.Equal(BaseImportance.Helibase, AirbaseAssessment.ImportanceOf(0f, 10));
            Assert.Equal(BaseImportance.Minor, AirbaseAssessment.ImportanceOf(888f, 4));
            Assert.Equal(BaseImportance.Major, AirbaseAssessment.ImportanceOf(1500f, 9));
            Assert.Equal(BaseImportance.Major, AirbaseAssessment.ImportanceOf(3241f, 2));

            Assert.Equal(0, AirbaseAssessment.Wanted(BaseImportance.Major, 1f, 0).Total);
            AdCounts heli = AirbaseAssessment.Wanted(BaseImportance.Helibase, 0f, 2);
            Assert.Equal((1, 1, 0), (heli.Intercept, heli.Mid, heli.Long));
            AdCounts major = AirbaseAssessment.Wanted(BaseImportance.Major, 0.7f, 2);
            Assert.Equal((3, 2, 1), (major.Intercept, major.Mid, major.Long));
        }

        [Fact]
        public void Missing_CountsRolesFirstAndThenTheConfiguredMinimum()
        {
            AdCounts wanted = AirbaseAssessment.Wanted(BaseImportance.Helibase, 0f, 3);
            var have = new AdCounts();
            have.Add(AdRole.Intercept | AdRole.Mid);
            AdCounts m = AirbaseAssessment.Missing(in wanted, in have);
            Assert.Equal((0, 2, 0), (m.Intercept, m.Mid, m.Long)); // one laser covers both roles, two vehicles below the minimum
            have.Add(AdRole.Mid, 2);
            Assert.Equal(0, AirbaseAssessment.Missing(in wanted, in have).Total);
            var onlyMid = new AdCounts();
            onlyMid.Add(AdRole.Mid, 5);
            m = AirbaseAssessment.Missing(in wanted, in onlyMid);
            Assert.Equal((1, 0, 0), (m.Intercept, m.Mid, m.Long));
        }

        [Fact]
        public void LauncherCountsOnlyWithARadarInReach()
        {
            var launcher = new AdUnit { Id = 1, Roles = AdRole.Long, NeedsRadar = true, Position = new XZ(0f, 0f) };
            var far = new AdUnit { Id = 2, Roles = AdRole.Radar, Position = new XZ(400f, 0f) };
            var near = new AdUnit { Id = 3, Roles = AdRole.Radar, Position = new XZ(200f, 0f) };
            Assert.False(AirbaseAssessment.IsOperational(in launcher, new[] { launcher, far }, 300f));
            Assert.True(AirbaseAssessment.IsOperational(in launcher, new[] { launcher, far, near }, 300f));
        }

        [Fact]
        public void Pressure_RisesAtOnceAndDecays()
        {
            var hit = new PressureInput { EnemyGround = 2, EnemyMissiles = 2 };
            float raw = AirbaseAssessment.RawPressure(in hit);
            Assert.InRange(raw, 0.69f, 0.71f);
            float p = AirbaseAssessment.UpdatePressure(0f, raw, 5.0);
            Assert.Equal(raw, p);
            Assert.InRange(AirbaseAssessment.UpdatePressure(p, 0f, 120.0), p * 0.36f, p * 0.38f);
            var all = new PressureInput { EnemyGround = 20, EnemyAircraft = 20, EnemyMissiles = 20, DamagedBuildings = 20, LostAd = 20 };
            Assert.Equal(1f, AirbaseAssessment.RawPressure(in all));
        }

        [Fact]
        public void Stance_ChangesOnlyAfterAMinute()
        {
            var calm = new StanceInput { CaptureTarget = true, Budget = 0.4f };
            var hit = new StanceInput { CaptureTarget = true, Budget = 0.4f, MaxPressure = 1f, AveragePressure = 0.6f };
            float good = AirbaseAssessment.StanceScore(in calm);
            float bad = AirbaseAssessment.StanceScore(in hit);
            var t = new StanceTracker();
            Assert.Equal(LogisticsStance.Balanced, t.Update(good, 0.0));
            Assert.Equal(LogisticsStance.Balanced, t.Update(good, 59.0));
            Assert.Equal(LogisticsStance.Offensive, t.Update(good, 60.0));
            Assert.Equal(LogisticsStance.Offensive, t.Update(bad, 70.0));
            Assert.Equal(LogisticsStance.Offensive, t.Update(good, 100.0)); // a short scare does not count
            Assert.Equal(LogisticsStance.Offensive, t.Update(bad, 110.0));
            Assert.Equal(LogisticsStance.Defensive, t.Update(bad, 170.0));
        }

        [Fact]
        public void Priority_OrderOfTheProposal()
        {
            float P(AdRole role, bool barren = false, bool upgrade = false, float pressure = 0f, LogisticsStance s = LogisticsStance.Balanced)
                => AirbaseAssessment.AdPriority(role, barren, upgrade, BaseImportance.Helibase, pressure, s);
            Assert.True(P(AdRole.None, barren: true) > P(AdRole.Intercept, pressure: 1f, s: LogisticsStance.Defensive));
            Assert.True(P(AdRole.Intercept) > P(AdRole.Mid));
            Assert.True(P(AdRole.Mid) > P(AdRole.Long));
            Assert.True(P(AdRole.Long) > P(AdRole.Long, upgrade: true));
            Assert.True(P(AdRole.Mid, pressure: 1f) > P(AdRole.Mid));
        }

        [Fact]
        public void HelicopterLeavesOnlyFarBasesWithSeveralGaps()
        {
            Assert.True(AirbaseAssessment.LeaveToPlane(false, 3, 40000f, true));
            Assert.False(AirbaseAssessment.LeaveToPlane(true, 3, 40000f, true));
            Assert.False(AirbaseAssessment.LeaveToPlane(false, 2, 40000f, true));
            Assert.False(AirbaseAssessment.LeaveToPlane(false, 3, 20000f, true));
            Assert.False(AirbaseAssessment.LeaveToPlane(false, 3, 40000f, false));
        }
    }
}
