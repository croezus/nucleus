using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>SX1 (tracker #88): a stealth jet hangs weapons outside when the task needs them and the risk map allows it.</summary>
    public class StealthLoadoutPolicyTests
    {
        private static readonly TargetProfile Group = new TargetProfile { ClusterSize = 10 };

        private static StealthLoadoutVerdict Strike(TargetProfile target, float cleanRisk, float fullRisk, bool map = true) =>
            StealthLoadoutPolicy.Decide(new StealthLoadoutCase
            {
                Need = StealthLoadoutPolicy.Need(MissionType.Strike, in target, 0),
                CleanStores = 4,
                FullStores = 10,
                HasMap = map,
                CleanRisk = cleanRisk,
                FullRisk = fullRisk,
            });

        [Fact]
        public void LiveRadarSam_StaysClean()
        {
            StealthLoadoutVerdict v = Strike(Group, 0.10f, 0.60f);
            Assert.False(v.External);
            Assert.Equal(StealthLoadoutReason.TooRisky, v.Reason);
        }

        [Fact]
        public void BigGroupWithoutAirDefence_TakesExternalStores() => Assert.True(Strike(Group, 0f, 0f).External);

        [Fact]
        public void SuppressedSamAndBigGroup_TakesExternalStores() => Assert.True(Strike(Group, 0.05f, 0.20f).External);

        [Fact]
        public void SingleTarget_StaysClean()
        {
            StealthLoadoutVerdict v = Strike(new TargetProfile { ClusterSize = 1 }, 0f, 0f);
            Assert.False(v.External);
            Assert.Equal(StealthLoadoutReason.BaysSuffice, v.Reason);
        }

        [Fact]
        public void NoRiskMap_StaysClean() => Assert.Equal(StealthLoadoutReason.NoMap, Strike(Group, 0f, 0f, map: false).Reason);

        [Fact]
        public void SmallGainForMoreRisk_StaysClean()
        {
            StealthLoadoutVerdict v = Strike(new TargetProfile { ClusterSize = 5 }, 0f, 0.2f);
            Assert.False(v.External);
            Assert.Equal(StealthLoadoutReason.NoGain, v.Reason);
        }

        [Fact]
        public void Need_CountsPointDefenceHardTargetsAndEnemyAircraft()
        {
            var guarded = new TargetProfile { ClusterSize = 3, PointDefCount = 1, LaserAdCount = 1 };
            var ship = new TargetProfile { ClusterSize = 2, TargetHardened = true };
            Assert.Equal(7f, StealthLoadoutPolicy.Need(MissionType.Strike, in guarded, 5));
            Assert.Equal(4f, StealthLoadoutPolicy.Need(MissionType.Strike, in ship, 0));
            Assert.Equal(2f, StealthLoadoutPolicy.Need(MissionType.Cap, default, 0));
            Assert.Equal(8f, StealthLoadoutPolicy.Need(MissionType.Escort, default, 4));
        }

        [Fact]
        public void RouteRisk_StopsAtTheLaunchPoint()
        {
            var grid = new RiskGrid(1000f);
            for (int cx = 80; cx <= 101; cx++)
            {
                grid.AddAd(cx, 0, RiskBands.Low, 1f);
            }
            var from = new XZ(500, 500);
            var target = new XZ(100500, 500);
            Assert.True(StealthLoadoutPolicy.RouteRisk(grid, from, target, 0f, RiskBands.Low, null) > 0.5f);
            Assert.Equal(0f, StealthLoadoutPolicy.RouteRisk(grid, from, target, 40000f, RiskBands.Low, null));
        }

        private static SortieOption Jet(bool external, int request) => new SortieOption
        {
            Loadout = external ? 1 : 0,
            CleanRcs = 0.01f,
            Composed = true,
            ComposedFor = MissionType.Escort,
            ExternalForRequest = external,
            RequestId = request,
            Cap = new Capability { AaStores = external ? 10 : 4, AaRange = 35000f, MedAaStores = 4, MedAaRange = 35000f, LoadoutRcs = external ? 0.2f : 0f },
        };

        private static HashSet<int> Loadouts(int request)
        {
            var demands = new[] { new SortieDemand { RequestId = request, Role = MissionType.Escort, Count = 1, Target = new XZ(40000, 0), Contested = true } };
            var options = new[] { Jet(false, 0), Jet(true, 7) };
            var picked = new HashSet<int>();
            for (double roll = 0.0; roll < 1.0; roll += 0.05)
            {
                Assert.True(SortieChoice.Choose(demands, options, 50000f, out _, out int o, out _, out _, diversityRoll: roll));
                picked.Add(options[o].Loadout);
            }
            return picked;
        }

        [Fact]
        public void ExternalStoresFlyOnlyForTheTaskTheyWereChosenFor()
        {
            Assert.Equal(new[] { 1 }, Loadouts(7));
            Assert.Equal(new[] { 0 }, Loadouts(8));
        }

        [Fact]
        public void ChosenExternalStoresAreNotPenalizedTwice()
        {
            var sd = new SortieDemand { RequestId = 7, Role = MissionType.Escort, Contested = true };
            SortieOption chosen = Jet(true, 7);
            SortieOption preset = chosen;
            preset.ExternalForRequest = false;
            Assert.Equal(1.20f, SortieChoice.Factor(in chosen, in sd, 40000, null, null), 3);
            Assert.Equal(0.65f, SortieChoice.Factor(in preset, in sd, 40000, null, null), 3);
        }
    }
}
