using System;
using System.Linq;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>
    /// Tracker #128: C-75 #2378 dropped four vehicles beside the open pit of Red Belt Opencut (Inland). It flew 299 degrees, so the first two came
    /// down in the pit, 190 m below their places, and never got out. Heights in metres from the terrain bake, 100 m cells, south to north.
    /// </summary>
    public class DropGroundTests
    {
        private static readonly int[] Pit =
        {
            768, 781, 797, 808, 819, 825, 839, 860, 879, 897, 913, 919, 922, 914, 912, 910, 905, 875, 788, 706, 706, 706, 706, 706, 765, 857, 893, 882,
            772, 796, 814, 828, 839, 845, 851, 864, 880, 900, 917, 928, 931, 925, 919, 912, 900, 822, 741, 706, 706, 706, 706, 706, 766, 859, 898, 885,
            774, 802, 821, 837, 846, 857, 865, 874, 888, 903, 921, 931, 934, 934, 933, 913, 850, 761, 706, 706, 706, 706, 706, 706, 766, 858, 907, 893,
            777, 794, 809, 821, 840, 860, 868, 879, 890, 903, 918, 926, 929, 933, 921, 891, 801, 706, 706, 706, 706, 706, 706, 706, 751, 842, 907, 896,
            771, 792, 820, 843, 856, 851, 863, 875, 888, 904, 914, 916, 920, 927, 920, 859, 767, 706, 706, 706, 706, 715, 741, 750, 752, 838, 905, 904,
            773, 799, 825, 852, 861, 866, 874, 882, 890, 902, 907, 905, 913, 920, 917, 838, 706, 706, 706, 706, 719, 772, 814, 850, 849, 844, 900, 910,
            794, 821, 848, 853, 867, 870, 875, 881, 886, 894, 892, 902, 910, 915, 915, 847, 741, 706, 706, 706, 736, 802, 859, 894, 898, 900, 902, 914,
            816, 843, 861, 838, 857, 867, 869, 870, 874, 879, 897, 901, 909, 909, 912, 853, 759, 706, 706, 717, 774, 833, 891, 898, 902, 907, 912, 916,
            838, 862, 825, 836, 843, 854, 858, 856, 870, 894, 900, 901, 904, 904, 909, 835, 742, 706, 706, 724, 784, 853, 894, 897, 902, 906, 910, 917,
            860, 834, 803, 813, 819, 826, 838, 863, 883, 899, 900, 900, 899, 901, 906, 822, 709, 706, 706, 714, 771, 828, 886, 896, 900, 904, 906, 911,
            844, 801, 780, 794, 807, 826, 838, 858, 907, 898, 899, 900, 899, 899, 900, 807, 706, 706, 706, 706, 733, 791, 849, 894, 897, 899, 901, 900,
            837, 838, 781, 802, 824, 846, 868, 882, 884, 896, 899, 899, 900, 900, 898, 806, 709, 706, 706, 706, 707, 754, 811, 861, 895, 896, 896, 896,
            778, 818, 856, 816, 838, 860, 881, 900, 900, 898, 896, 895, 896, 900, 900, 845, 762, 706, 706, 706, 706, 721, 772, 823, 881, 894, 893, 896,
            775, 789, 808, 868, 849, 872, 893, 900, 924, 895, 895, 895, 895, 897, 899, 890, 798, 723, 706, 706, 706, 706, 733, 782, 836, 892, 886, 896,
            785, 803, 820, 845, 865, 886, 900, 899, 895, 895, 895, 895, 895, 895, 900, 894, 852, 783, 728, 719, 709, 706, 708, 725, 771, 840, 883, 897,
            800, 820, 840, 857, 881, 900, 900, 895, 895, 895, 895, 895, 895, 895, 901, 896, 887, 848, 806, 776, 763, 732, 711, 711, 711, 803, 879, 899,
            812, 836, 856, 876, 897, 900, 897, 895, 907, 920, 895, 895, 894, 894, 894, 890, 885, 883, 853, 842, 827, 764, 718, 711, 711, 788, 870, 898,
            828, 849, 871, 892, 900, 900, 898, 895, 895, 895, 895, 892, 878, 856, 840, 861, 860, 860, 843, 842, 842, 776, 720, 711, 711, 799, 860, 893,
            850, 867, 888, 900, 900, 899, 898, 896, 907, 895, 894, 857, 797, 761, 742, 770, 772, 773, 780, 798, 793, 751, 713, 711, 731, 822, 870, 892,
            874, 890, 900, 900, 920, 907, 920, 896, 895, 896, 851, 786, 724, 711, 711, 711, 711, 711, 711, 714, 728, 716, 711, 711, 766, 838, 895, 898,
            896, 900, 900, 916, 896, 895, 895, 896, 899, 841, 780, 716, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 801, 841, 896, 907,
            900, 900, 900, 896, 916, 895, 896, 899, 842, 777, 714, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 746, 816, 875, 898, 912,
            900, 900, 897, 916, 895, 907, 899, 844, 778, 715, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 775, 819, 895, 901, 914,
            900, 897, 895, 895, 907, 899, 848, 776, 716, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 713, 794, 843, 896, 904, 933,
            896, 934, 895, 895, 899, 852, 779, 716, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 711, 764, 799, 880, 899, 905, 967,
            895, 895, 895, 898, 856, 784, 716, 711, 711, 711, 711, 711, 711, 712, 712, 713, 716, 726, 736, 745, 755, 765, 789, 851, 896, 902, 948, 1002,
            924, 915, 897, 894, 804, 719, 713, 713, 692, 713, 713, 713, 713, 713, 713, 714, 715, 735, 786, 818, 822, 848, 875, 895, 899, 932, 988, 1012,
            895, 895, 898, 871, 772, 716, 716, 661, 661, 661, 710, 716, 716, 716, 718, 725, 766, 811, 866, 896, 896, 897, 897, 900, 924, 978, 1025, 1052,
            895, 895, 898, 871, 774, 717, 683, 663, 664, 664, 664, 718, 718, 739, 777, 814, 847, 898, 899, 899, 900, 901, 903, 925, 970, 1026, 1035, 1058,
            895, 895, 898, 885, 790, 717, 682, 664, 664, 664, 684, 719, 757, 825, 865, 900, 900, 899, 902, 904, 919, 941, 954, 982, 1021, 1048, 1058, 1058,
        };

        private static readonly TerrainGrid Grid = new TerrainGrid("pit", -38420.0, -28620.0, 100f, 28, 30,
            Pit.Select(h => TerrainGrid.EncodeHeight(h)).ToArray());

        private static readonly Func<double, double, float> Ground = Grid.SampleHeight;
        private static readonly XZ Target = new XZ(-36980.0, -27387.0);
        private const int Units = 4;
        private const float Aim = 1.5f;
        private const float Spacing = 257f;

        private static double Sin(double degrees) => Math.Sin(degrees * Math.PI / 180.0);
        private static double Cos(double degrees) => Math.Cos(degrees * Math.PI / 180.0);

        private static bool Safe(double heading) => DropGround.StringIsSafe(Ground, Target, Sin(heading), Cos(heading), Units, Aim, Spacing);

        [Theory]
        [InlineData(-36472.5, -27529.1, -36980.5, -27386.9, false)] // AFV6 AA #2623, counted as arrived 301 m away
        [InlineData(-36696.4, -27397.5, -37326.9, -26786.9, false)] // AFV6 AA #2624, never got closer
        [InlineData(-36954.9, -27275.6, -37026.9, -27186.9, true)]
        [InlineData(-37195.8, -27124.2, -37176.9, -27446.7, true)]
        public void OnlyTheVehiclesOnThePlateauReachTheirPlaces(double x, double z, double tx, double tz, bool reach)
        {
            Assert.Equal(reach, DropGround.IsReachable(Ground, new XZ(x, z), new XZ(tx, tz)));
        }

        [Fact]
        public void TheHeadingFlownWasNotSafe_AnotherOneWas()
        {
            Assert.False(Safe(299.0));
            Assert.True(Safe(0.0));
            Assert.True(Safe(180.0));
        }

        [Fact]
        public void ThePlanTurnsToASafeHeading_AndKeepsTheTarget()
        {
            Assert.True(DropGround.TryPlan(Ground, Target, Sin(299.0), Cos(299.0), Units, Aim, Spacing, 1500f, out DropPlan plan));
            Assert.True(plan.Turned);
            Assert.Equal(0.0, XZ.Distance(plan.Aim, Target), 3);
            Assert.True(DropGround.StringIsSafe(Ground, plan.Aim, plan.DirX, plan.DirZ, Units, Aim, Spacing));
            Assert.Equal(1.0, Math.Sqrt(plan.DirX * plan.DirX + plan.DirZ * plan.DirZ), 3);
        }

        [Fact]
        public void ASafeHeadingIsKept()
        {
            Assert.True(DropGround.TryPlan(Ground, Target, Sin(5.0), Cos(5.0), Units, Aim, Spacing, 1500f, out DropPlan plan));
            Assert.False(plan.Turned);
            Assert.Equal(Sin(5.0), plan.DirX, 6);
            Assert.Equal(Cos(5.0), plan.DirZ, 6);
        }

        /// <summary>A shelf 300 m wide on a steep hillside that widens to a plain 900 m further east.</summary>
        private static float Shelf(double x, double z) => x > 600.0 ? 500f : (float)(500.0 + (Math.Abs(z) > 150.0 ? (Math.Abs(z) - 150.0) * 1.0 : 0.0))
            + (x < -200.0 ? (float)(-200.0 - x) : 0f);

        [Fact]
        public void WithoutASafeHeading_TheAimMovesToGroundWithAWayToTheTarget()
        {
            var target = new XZ(0.0, 0.0);
            Assert.True(DropGround.TryPlan(Shelf, target, 0.0, 1.0, 8, 3.5f, Spacing, 3000f, out DropPlan plan));
            Assert.True(XZ.Distance(plan.Aim, target) > 100.0);
            Assert.True(DropGround.IsReachable(Shelf, plan.Aim, target));
            Assert.True(DropGround.StringIsSafe(Shelf, plan.Aim, plan.DirX, plan.DirZ, 8, 3.5f, Spacing));
            Assert.False(DropGround.TryPlan(Shelf, target, 0.0, 1.0, 8, 3.5f, Spacing, 0f, out _));
        }

        [Fact]
        public void WithoutAMap_NothingChanges()
        {
            Assert.True(DropGround.TryPlan(null, Target, 0.0, 1.0, 8, 3.5f, Spacing, 1500f, out DropPlan plan));
            Assert.False(plan.Turned);
            Assert.True(DropGround.IsReachable(null, new XZ(0.0, 0.0), Target));
        }

        /// <summary>Tracker #129: two vehicles dropped at 85 m/s stay about 200 m from the aim, eight of a Mercator do not.</summary>
        [Fact]
        public void Reach_IsTheFarthestUnitOfTheString()
        {
            Assert.InRange(DropGround.Reach(1, 0f, 187f), 100f, 130f);
            Assert.InRange(DropGround.Reach(2, 0.5f, 187f), 190f, 210f);
            Assert.InRange(DropGround.Reach(8, 3.5f, 257f), 990f, 1010f);
        }

        [Fact]
        public void OnTheLine_TheAircraftIsLedBackToIt()
        {
            // 400 m right of a line to the north: the point ahead lies on the line.
            XZ p = DropGround.OnLine(new XZ(400.0, -6000.0), new XZ(0.0, 0.0), 0.0, 1.0, 2000f);
            Assert.Equal(0.0, p.X, 3);
            Assert.Equal(-4000.0, p.Z, 3);
            XZ start = DropGround.RunStart(new XZ(0.0, 0.0), 0.0, 1.0, 7000f);
            Assert.Equal(-7000.0, start.Z, 3);
        }
    }
}
