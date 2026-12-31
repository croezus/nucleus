using System.Collections.Generic;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>SL1: a StratoLance site is one threat on the risk map, and its danger fades with the energy of the missile.</summary>
    public class SamBatteryTests
    {
        private const float R9Range = 50000f;

        private static BatteryUnit Truck(uint id, double x, double z) => new BatteryUnit(id, x, z, true);

        private static BatteryUnit Launcher(uint id, double x, double z) => new BatteryUnit(id, x, z, false);

        private static List<SamBattery> Group(params BatteryUnit[] units)
        {
            var result = new List<SamBattery>();
            SamBattery.Group(new List<BatteryUnit>(units), result);
            return result;
        }

        private static float Pk(float d, float range) => ThreatModel.Pk(d, range, 0.65f,
            ThreatModel.CoreFractionOf(ThreatClass.SamRadar, 0.35f, range), ThreatModel.FalloffOf(ThreatClass.SamRadar, range));

        [Fact]
        public void ALauncherAndTheTruckBesideItAreOneSite()
        {
            // 20261231_193724: SEAD was tasked with launcher 196, the ARADs went at truck 206, 62 m away.
            Assert.True(SamBattery.SameSite(196, new XZ(-18509.6, 36052.1), 206, new XZ(-18555.1, 36094.4)));
            Assert.True(SamBattery.SameSite(206, new XZ(0, 0), 206, new XZ(900, 0)));
            Assert.False(SamBattery.SameSite(196, new XZ(0, 0), 186, new XZ(301, 0)));
        }

        [Fact]
        public void LaunchersAndTheirRadarAreOneSiteOnTheTruck()
        {
            // The launchers of the trace 20261229_120518, a truck between them.
            List<SamBattery> b = Group(Launcher(173, -36942, -10472), Launcher(172, -36876, -10561), Truck(180, -36880, -10480), Launcher(175, -36816, -10434));
            SamBattery site = Assert.Single(b);
            Assert.Equal(180u, site.Anchor.Id);
            Assert.Equal(3, site.Launchers);
            Assert.Equal(172u, site.FirstLauncher);
            Assert.False(site.Assumed);
        }

        [Fact]
        public void LaunchersWithoutAKnownTruckAreOneSiteInAnyOrder()
        {
            BatteryUnit a = Launcher(198, -17763, 33012), b = Launcher(203, -17680, 33211), c = Launcher(196, -17561, 33041);
            foreach (List<SamBattery> g in new[] { Group(a, b, c), Group(c, b, a), Group(b, c, a) })
            {
                SamBattery site = Assert.Single(g);
                Assert.Equal(196u, site.Anchor.Id);
                Assert.Equal(3, site.Launchers);
                Assert.False(site.Assumed);
            }
        }

        [Fact]
        public void ALauncherOutOfTheRadarsReachIsNotPartOfTheSite()
        {
            List<SamBattery> b = Group(Truck(1, 0, 0), Launcher(2, 100, 0), Launcher(3, 350, 0));
            Assert.Equal(2, b.Count);
            Assert.Equal(1, b[0].Launchers);
            Assert.Equal(3u, b[1].Anchor.Id);
        }

        [Fact]
        public void ATruckAloneIsAnAssumedSite()
        {
            SamBattery site = Assert.Single(Group(Truck(7, 0, 0)));
            Assert.True(site.Assumed);
            Assert.True(site.HasZone(scoutedClear: false));
            Assert.False(site.HasZone(scoutedClear: true));

            SamBattery seen = Assert.Single(Group(Truck(7, 0, 0), Launcher(8, 50, 0)));
            Assert.True(seen.HasZone(scoutedClear: true));
        }

        [Fact]
        public void ALongRangeSamFadesWithTheEnergyOfItsMissile()
        {
            Assert.True(Pk(10000f, R9Range) >= 0.6f);
            Assert.InRange(Pk(20000f, R9Range), 0.3f, 0.45f);
            Assert.InRange(Pk(30000f, R9Range), 0.05f, 0.2f);
            Assert.InRange(Pk(40000f, R9Range), 0f, 0.06f);
        }

        [Fact]
        public void AMediumSamKeepsItsShape()
        {
            Assert.Equal(ThreatModel.CoreFractionOf(ThreatClass.SamRadar, 0.35f), ThreatModel.CoreFractionOf(ThreatClass.SamRadar, 0.35f, 15000f));
            Assert.Equal(ThreatModel.FalloffOf(ThreatClass.SamRadar), ThreatModel.FalloffOf(ThreatClass.SamRadar, 15000f));
            Assert.Equal(ThreatModel.FalloffOf(ThreatClass.Gun), ThreatModel.FalloffOf(ThreatClass.Gun, R9Range));
        }

        [Fact]
        public void ARidgeHidesTheSiteAndItIsRemovedWithoutARest()
        {
            var heights = new ushort[60 * 60];
            for (int z = 0; z < 60; z++)
            {
                heights[z * 60 + 20] = TerrainGrid.EncodeHeight(1500f); // a wall 10 km east of the site
            }
            TerrainGrid dem = new TerrainGrid("Wall", -10500, -30500, 1000f, 60, 60, heights);
            float[] refs = RiskBands.Default.RefArray();
            var job = new StampJob
            {
                X = 0, Z = 0, PkMax = 0.65f, RadarAd = true, LongRange = true, Terrain = dem, SiteY = 0f, BandRefAlt = refs,
                FullFraction = ThreatModel.CoreFractionOf(ThreatClass.SamRadar, 0.35f),
                FalloffExp = ThreatModel.FalloffOf(ThreatClass.SamRadar),
            };
            for (int b = 0; b < RiskBands.Count; b++)
            {
                job.BandRange[b] = ThreatModel.BandRange(R9Range, 500f, 100000f, refs[b], ThreatClass.SamRadar);
            }
            var grid = new RiskGrid(1000f);
            var stamper = new RiskStamper();
            stamper.Enqueue(job);
            stamper.RunAll(grid);
            Assert.Equal(0f, grid.RiskAt(14000, 0, RiskBands.Low));
            Assert.True(grid.RiskAt(-8000, 0, RiskBands.Low) > 0.3f, "open side");
            Assert.True(grid.RiskAt(14000, 0, RiskBands.General) > 0.3f, "above the ridge");
            Assert.InRange(grid.RiskAt(-20000, 0, RiskBands.General), 0.3f, 0.45f); // the energy counts where the missile flies far

            stamper.Enqueue(job.Inverse());
            stamper.RunAll(grid);
            Assert.Equal(0f, grid.RiskAt(-8000, 0, RiskBands.Low), 5);
            Assert.Equal(0f, grid.RiskAt(14000, 0, RiskBands.General), 5);
        }
    }
}
