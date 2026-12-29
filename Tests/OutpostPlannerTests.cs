using System;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class OutpostPlannerTests
    {
        /// <summary>Own airbase in the west, the enemy's 60 km east of it.</summary>
        private static OutpostPicture Picture(Func<double, double, float> ground)
        {
            var p = new OutpostPicture { Ground = (x, z) => ground(x, z) };
            p.OwnBases.Add(new XZ(0, 0));
            p.EnemyBases.Add(new XZ(60000, 0));
            return p;
        }

        private static float Hills(double x, double z) => 100f + 40f * (float)(Math.Sin(x / 71.0) + Math.Sin(z / 67.0));

        private static OutpostPlanner Pick(OutpostPicture p)
        {
            var planner = new OutpostPlanner(p);
            for (int i = 0; i < 10000 && !planner.Done; i++)
            {
                planner.Step(40);
            }
            Assert.True(planner.Done);
            return planner;
        }

        [Fact]
        public void Pick_StaysOnTheOwnSideAndAwayFromTheAirbase()
        {
            OutpostPlanner o = Pick(Picture((x, z) => 50f));
            Assert.True(o.Found);
            double home = XZ.Distance(o.Spot, new XZ(0, 0));
            Assert.InRange(home, 6000.0, 30000.0);
            Assert.True(home < XZ.Distance(o.Spot, new XZ(60000, 0)));
            Assert.Equal(60000.0, o.Enemy.X);
        }

        [Fact]
        public void Pick_TakesThePlateauWithAView()
        {
            // rolling ground where nothing lands or sees far, and a plateau of 6 km
            var middle = new XZ(15000, 4500);
            OutpostPlanner o = Pick(Picture((x, z) => XZ.Distance(new XZ(x, z), middle) < 3000.0 ? 300f : Hills(x, z)));
            Assert.True(o.Found);
            Assert.InRange(XZ.Distance(o.Spot, middle), 0.0, 3000.0);
            Assert.InRange(o.SpotView, OutpostPlanner.MinView, 1f);
        }

        [Fact]
        public void Pick_LeavesOutWhatIsCoveredLostOrDangerous()
        {
            Func<double, double, float> ground = (x, z) => 50f;
            XZ first = Pick(Picture(ground)).Spot;
            OutpostPicture covered = Picture(ground);
            covered.AirDefence.Add(first);
            OutpostPicture lost = Picture(ground);
            lost.Refused.Add(first);
            OutpostPicture enemy = Picture(ground);
            enemy.EnemyGround.Add(first);
            OutpostPicture danger = Picture(ground);
            danger.Dangerous = p => XZ.Distance(p, first) < 5000.0;
            foreach (OutpostPicture p in new[] { covered, lost, enemy, danger })
            {
                OutpostPlanner o = Pick(p);
                Assert.True(o.Found);
                Assert.True(XZ.Distance(o.Spot, first) >= 4000.0);
            }
        }

        [Fact]
        public void Pick_NothingOnWaterOnSlopesOrWithoutAnEnemy()
        {
            Assert.False(Pick(Picture((x, z) => 0f)).Found);
            Assert.False(Pick(Picture((x, z) => Hills(x, z))).Found);
            OutpostPicture p = Picture((x, z) => 50f);
            p.EnemyBases.Clear();
            Assert.False(Pick(p).Found);
        }

        [Fact]
        public void View_AValleySeesLess()
        {
            // a ridge 2 km east of the place
            Assert.True(OutpostPlanner.View((x, z) => x > 1500 && x < 2500 ? 400f : 50f, new XZ(0, 0), new XZ(60000, 0)) < 0.5f);
            Assert.Equal(1f, OutpostPlanner.View((x, z) => 50f, new XZ(0, 0), new XZ(60000, 0)));
        }
    }
}
