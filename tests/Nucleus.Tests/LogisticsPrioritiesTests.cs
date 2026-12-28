using System.Collections.Generic;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class LogisticsPrioritiesTests
    {
        private static LogisticsPicture Picture(bool falling = false, string main = null, double enemyAt = 20000.0)
        {
            var p = new LogisticsPicture { MainBase = main };
            p.Bases.Add(new BaseSituation { Key = "A", Position = new XZ(0, 0), Falling = falling });
            p.EnemyBases.Add(new XZ(enemyAt, 0));
            return p;
        }

        private static LogisticsNeed Need(LogisticsNeedKind kind, string anchor = null, AdRole role = AdRole.None, bool upgrade = false)
        {
            return new LogisticsNeed { Kind = kind, AnchorKey = anchor, Position = new XZ(100, 0), Role = role, Upgrade = upgrade };
        }

        [Fact]
        public void NoPicture_ChangesNothing()
        {
            LogisticsNeed n = Need(LogisticsNeedKind.AirbaseRepair, "rep_A");
            NeedWeight w = LogisticsPriorities.Weigh(in n, null, 0f);
            Assert.Equal(1f, w.Factor);
            Assert.Equal("", w.Describe());
        }

        [Fact]
        public void MainBase_RaisesRepairAirDefenceAndRadar_NotUpgrades()
        {
            LogisticsPicture p = Picture(main: "A");
            LogisticsNeed repair = Need(LogisticsNeedKind.AirbaseRepair, "rep_A");
            LogisticsNeed mid = Need(LogisticsNeedKind.AirbaseAd, LogisticsPlanner.AirbaseAdKey("A", AdRole.Mid, false), AdRole.Mid);
            LogisticsNeed radar = Need(LogisticsNeedKind.StratolanceRadar, "radar_1");
            LogisticsNeed upgrade = Need(LogisticsNeedKind.AirbaseAd, LogisticsPlanner.AirbaseAdKey("A", AdRole.Long, true), AdRole.Long, true);
            LogisticsNeed other = Need(LogisticsNeedKind.AirbaseRepair, "rep_B");
            Assert.Equal(1.2f, LogisticsPriorities.Weigh(in repair, p, 0f).Factor, 3);
            Assert.Equal(1.2f, LogisticsPriorities.Weigh(in mid, p, 0f).Factor, 3);
            Assert.Equal(1.2f, LogisticsPriorities.Weigh(in radar, p, 0f).Factor, 3);
            Assert.Equal(1f, LogisticsPriorities.Weigh(in upgrade, p, 0f).Factor, 3);
            Assert.Equal(1f, LogisticsPriorities.Weigh(in other, p, 0f).Factor, 3);
        }

        [Theory]
        [InlineData(LogisticsNeedKind.LandSupply, 1.25f)]
        [InlineData(LogisticsNeedKind.HoldAdReplace, 1.25f)]
        [InlineData(LogisticsNeedKind.AirbaseCapture, 1.25f)]
        [InlineData(LogisticsNeedKind.AirbaseRepair, 1f)]
        public void Operation_RaisesWhatServesIt(LogisticsNeedKind kind, float expected)
        {
            LogisticsPicture p = Picture();
            p.Operations.Add(new OperationArea { Id = 2, Position = new XZ(29000, 0) });
            p.Operations.Add(new OperationArea { Id = 3, Position = new XZ(15000, 0) });
            LogisticsNeed n = Need(kind);
            NeedWeight w = LogisticsPriorities.Weigh(in n, p, 0f);
            Assert.Equal(expected, w.Factor, 3);
            Assert.Equal(expected > 1f ? "x1.25 operation#3" : "", w.Describe());
        }

        [Fact]
        public void Operation_FarAway_DoesNotCount()
        {
            LogisticsPicture p = Picture();
            p.Operations.Add(new OperationArea { Id = 2, Position = new XZ(31000, 0) });
            LogisticsNeed n = Need(LogisticsNeedKind.LandSupply);
            Assert.Equal(1f, LogisticsPriorities.Weigh(in n, p, 0f).Factor);
        }

        [Fact]
        public void CalmRear_IsLowered_ButNotABarrenOrAttackedBase()
        {
            LogisticsPicture p = Picture(enemyAt: 70000.0);
            LogisticsNeed mid = Need(LogisticsNeedKind.AirbaseAd, LogisticsPlanner.AirbaseAdKey("A", AdRole.Mid, false), AdRole.Mid);
            LogisticsNeed barren = Need(LogisticsNeedKind.AirbaseAd, LogisticsPlanner.AirbaseAdKey("A", AdRole.None, false));
            LogisticsNeed ship = Need(LogisticsNeedKind.NavalSupply);
            Assert.Equal(0.8f, LogisticsPriorities.Weigh(in mid, p, 0f).Factor, 3);
            Assert.Equal(1f, LogisticsPriorities.Weigh(in mid, p, 0.5f).Factor, 3);
            Assert.Equal(1f, LogisticsPriorities.Weigh(in barren, p, 0f).Factor, 3);
            Assert.Equal(1f, LogisticsPriorities.Weigh(in ship, p, 0f).Factor, 3); // a ship that shot itself empty is not in a calm place
        }

        [Fact]
        public void NoEnemyBase_IsNoRear()
        {
            LogisticsPicture p = Picture();
            p.EnemyBases.Clear();
            LogisticsNeed n = Need(LogisticsNeedKind.AirbaseRepair, "rep_A");
            Assert.Equal(1f, LogisticsPriorities.Weigh(in n, p, 0f).Factor);
        }

        [Fact]
        public void FallingBase_LowersTheSlowAndDear_NotWhatSavesIt()
        {
            LogisticsPicture p = Picture(falling: true);
            LogisticsNeed repair = Need(LogisticsNeedKind.AirbaseRepair, "rep_A");
            LogisticsNeed far = Need(LogisticsNeedKind.AirbaseAd, LogisticsPlanner.AirbaseAdKey("A", AdRole.Long, false), AdRole.Long);
            LogisticsNeed intercept = Need(LogisticsNeedKind.AirbaseAd, LogisticsPlanner.AirbaseAdKey("A", AdRole.Intercept, false), AdRole.Intercept);
            LogisticsNeed garrison = Need(LogisticsNeedKind.BaseGarrison, "garrison_A");
            Assert.Equal(0.5f, LogisticsPriorities.Weigh(in repair, p, 1f).Factor, 3);
            Assert.Equal(0.5f, LogisticsPriorities.Weigh(in far, p, 1f).Factor, 3);
            Assert.Equal(1f, LogisticsPriorities.Weigh(in intercept, p, 1f).Factor, 3);
            Assert.Equal(1f, LogisticsPriorities.Weigh(in garrison, p, 1f).Factor, 3);
        }

        [Fact]
        public void Factor_StaysInItsLimits()
        {
            LogisticsPicture p = Picture(falling: true, enemyAt: 70000.0);
            LogisticsNeed n = Need(LogisticsNeedKind.AirbaseRepair, "rep_A");
            Assert.Equal(LogisticsPriorities.MinFactor, LogisticsPriorities.Weigh(in n, p, 0f).Factor, 3); // 0.8 x 0.5
        }

        [Theory]
        [InlineData(100f, 1.2f, 120f)]
        [InlineData(112f, 1.2f, 124f)] // not before a base without air defence (125)
        [InlineData(130f, 1.2f, 130f)]
        [InlineData(130f, 0.5f, 65f)]
        public void Apply_KeepsBarrenBasesFirst(float priority, float factor, float expected)
        {
            Assert.Equal(expected, LogisticsPriorities.Apply(priority, factor), 3);
        }

        [Theory]
        [InlineData(1, 0, false)]
        [InlineData(2, 0, true)]
        [InlineData(3, 3, false)]
        [InlineData(4, 3, true)]
        public void Falling_NeedsMoreEnemiesThanArmor(int enemies, int armor, bool expected)
        {
            Assert.Equal(expected, LogisticsPriorities.IsFalling(enemies, armor));
        }

        [Fact]
        public void MainBase_NeedsLaunches_AndDoesNotFlicker()
        {
            Assert.Null(LogisticsPriorities.MainBaseOf(new Dictionary<string, int> { ["A"] = 2 }, null));
            Assert.Equal("B", LogisticsPriorities.MainBaseOf(new Dictionary<string, int> { ["A"] = 4, ["B"] = 5 }, null));
            Assert.Equal("A", LogisticsPriorities.MainBaseOf(new Dictionary<string, int> { ["A"] = 4, ["B"] = 5 }, "A"));
            Assert.Equal("B", LogisticsPriorities.MainBaseOf(new Dictionary<string, int> { ["A"] = 3, ["B"] = 5 }, "A"));
        }
    }
}
