using Nucleus.Pure.Director;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>Laser-guided rockets are worth what the aircraft's laser designators can guide.</summary>
    public class LaserDesignationTests
    {
        private static readonly TargetProfile Group = new TargetProfile { ClusterSize = 4, TargetArmored = true, TargetMobile = true };
        private static readonly TargetProfile Single = new TargetProfile { ClusterSize = 1, TargetArmored = true, TargetMobile = true };

        private static WeaponFacts Kingpin(int rounds = 8) => new WeaponFacts
        {
            AntiSurface = 1f, MaxRange = 8000f, Rounds = rounds, HasMotor = true, LaserGuided = true, GroundOrdnance = true,
            Speed = 754f, MunitionRcs = 0.01f, BlastDamage = 10f, PierceDamage = 300f, UnitCost = 0.09f, UnitMass = 58f, MountRcs = 0.02f,
        };

        private static WeaponFacts Agm68(int rounds = 4) => new WeaponFacts
        {
            AntiSurface = 1f, MaxRange = 15000f, Rounds = rounds, HasMotor = true,
            Speed = 393f, MunitionRcs = 0.05f, BlastDamage = 130f, PierceDamage = 2500f, UnitCost = 0.12f, UnitMass = 250f, MountRcs = 0.05f,
        };

        /// <summary>One airframe with a varying designator count, so only the count differs.</summary>
        private static AirframeKinematics Carrier(int designators) => new AirframeKinematics
        {
            Known = true, MaxSpeed = 220f, TurnRate = 0.3f, ThrustWeight = 0.5f, CleanRcs = 0.1f, HasIntegratedEcm = true,
            LaserDesignators = designators,
        };

        private static Capability CapOf(params WeaponFacts[] weapons)
        {
            var c = default(Capability);
            foreach (WeaponFacts w in weapons)
            {
                c.Add(in w);
            }
            return c;
        }

        private static float Score(WeaponFacts w, int designators, TargetProfile target, Capability current = default, bool kinematics = true)
            => LoadoutEvaluator.ScoreMount(in w, CapOf(w), MissionType.Strike, StrikeKind.AntiArmor, in target, Carrier(designators),
                in current, LoadoutArchetype.PrecisionCas, kinematics);

        private static float Fit(Capability cap, int designators, TargetProfile target, bool kinematics = true)
            => cap.Fit(MissionType.Strike, 0f, StrikeKind.AntiArmor, in target, Carrier(designators), kinematics);

        [Fact]
        public void Factor_RisesWithDesignatorsAndFallsWithGroupSizeForOne()
        {
            for (int d = 0; d < 4; d++)
            {
                Assert.True(LaserDesignation.Factor(d, 3) < LaserDesignation.Factor(d + 1, 3));
            }
            Assert.True(LaserDesignation.Factor(1, 1) > LaserDesignation.Factor(1, 2));
            Assert.True(LaserDesignation.Factor(1, 2) > LaserDesignation.Factor(1, 3));
            Assert.Equal(0f, LaserDesignation.Factor(0, 1));
            Assert.Equal(1f, LaserDesignation.Factor(LaserDesignation.Unknown, 5));
            Assert.Equal(LaserDesignation.Factor(4, 3), LaserDesignation.Factor(6, 3));
        }

        [Fact]
        public void RocketMount_AgainstGroup_RanksByDesignators()
        {
            float compass = Score(Kingpin(), 1, Group);
            float cricket = Score(Kingpin(), 2, Group);
            float brawler = Score(Kingpin(), 3, Group);
            float chicane = Score(Kingpin(), 4, Group);
            Assert.True(chicane > brawler && brawler > cricket && cricket > compass, $"{chicane} {brawler} {cricket} {compass}");
            Assert.True(compass > 0f);
        }

        [Fact]
        public void OneDesignator_PrefersAgmAgainstGroup_FourGainOverUnknown()
        {
            Assert.True(Score(Agm68(), 1, Group) > Score(Kingpin(), 1, Group) * 1.5f);
            Assert.True(Score(Kingpin(), 4, Group) > Score(Kingpin(), LaserDesignation.Unknown, Group));
        }

        [Fact]
        public void OneDesignator_LosesMuchOfTheRocketScoreEvenAgainstSingleTarget()
        {
            float ratio = Score(Kingpin(), 1, Single) / Score(Kingpin(), LaserDesignation.Unknown, Single);
            Assert.Equal(0.60f, ratio, 3);
        }

        /// <summary>Flags as stored in the game's assets (0.35): the rockets have no <c>missile</c> flag.</summary>
        [Fact]
        public void GameFlags_RocketsAreLaserStoresWithMotor()
        {
            Assert.True(LaserDesignation.IsLaserStore(laserGuided: true, gun: false, energy: false));
            Assert.True(LaserDesignation.IsPowered(laserGuided: true, missile: false, bomb: false, glideBomb: false, gun: false, energy: false));
        }

        [Fact]
        public void GameFlags_OtherWeaponsKeepTheirClass()
        {
            // AGM-48 / AGM-68
            Assert.False(LaserDesignation.IsLaserStore(laserGuided: false, gun: false, energy: false));
            Assert.True(LaserDesignation.IsPowered(laserGuided: false, missile: true, bomb: false, glideBomb: false, gun: false, energy: false));
            // gravity bomb, glide bomb
            Assert.False(LaserDesignation.IsPowered(laserGuided: false, missile: false, bomb: true, glideBomb: false, gun: false, energy: false));
            Assert.False(LaserDesignation.IsPowered(laserGuided: false, missile: false, bomb: false, glideBomb: true, gun: false, energy: false));
            // laser-guided bomb: a designator, but no motor
            Assert.True(LaserDesignation.IsLaserStore(laserGuided: true, gun: false, energy: false));
            Assert.False(LaserDesignation.IsPowered(laserGuided: true, missile: false, bomb: true, glideBomb: false, gun: false, energy: false));
            // guns and energy weapons
            Assert.False(LaserDesignation.IsLaserStore(laserGuided: true, gun: true, energy: false));
            Assert.False(LaserDesignation.IsLaserStore(laserGuided: true, gun: false, energy: true));
            Assert.False(LaserDesignation.IsPowered(laserGuided: true, missile: false, bomb: false, glideBomb: false, gun: true, energy: false));
        }

        [Fact]
        public void OneDesignator_PrefersAgmAgainstSingleTarget_FourPreferRocketsAgainstGroup()
        {
            Assert.True(Score(Agm68(), 1, Single) > Score(Kingpin(), 1, Single));
            Assert.True(Score(Kingpin(), 4, Group) > Score(Agm68(), 4, Group));
        }

        [Fact]
        public void Rockets_AreNoFollowUpOrdnanceOfSeadJets()
        {
            WeaponFacts rocket = Kingpin();
            WeaponFacts agm = Agm68();
            AirframeKinematics jet = Carrier(1);
            Capability armed = default;
            armed.AaStores = 2;
            Capability rocketCap = CapOf(rocket);
            Capability agmCap = CapOf(agm);
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(in rocket, in rocketCap, MissionType.Sead, StrikeKind.General, in Group, in jet, in armed, LoadoutArchetype.Balanced));
            Assert.True(LoadoutEvaluator.ScoreMount(in agm, in agmCap, MissionType.Sead, StrikeKind.General, in Group, in jet, in armed, LoadoutArchetype.Balanced) > 0f);
            Assert.Equal(0f, SortieChoice.MountScore(in rocketCap, MissionType.Sead, StrikeKind.General, in armed));
        }

        [Fact]
        public void Fit_RocketsGetNoReachCreditFromAGlideBomb()
        {
            var glide = new WeaponFacts { AntiSurface = 1f, MaxRange = 10000f, Rounds = 6, GroundOrdnance = true, GlideBomb = true, Speed = 240f, MunitionRcs = 0.001f };
            Capability cap = CapOf(Kingpin(8), glide);
            var sam = new TargetProfile { ClusterSize = 4, TargetArmored = true, TargetMobile = true, RadarSamCount = 1, MaxRadarSamRange = 18000f };
            var open = sam;
            open.MaxRadarSamRange = 0f;
            float ratio = Fit(cap, 4, sam) / Fit(cap, 4, open);
            Assert.True(ratio < 0.2f, ratio.ToString());
        }

        [Fact]
        public void SecondPod_IsSurplusOnOneDesignatorOnly()
        {
            Capability onePod = CapOf(Kingpin(8));
            Assert.Equal(LaserDesignation.SurplusFactor, Score(Kingpin(), 1, Group, onePod) / Score(Kingpin(), 1, Group), 3);
            Assert.Equal(Score(Kingpin(), 4, Group), Score(Kingpin(), 4, Group, onePod), 3);
        }

        [Fact]
        public void NoDesignator_NeverTakesRockets_EvenWithoutKinematicsPreference()
        {
            Assert.Equal(0f, Score(Kingpin(), 0, Single));
            Assert.Equal(0f, Score(Kingpin(), 0, Single, default, kinematics: false));
            Assert.Equal(0f, Fit(CapOf(Kingpin()), 0, Single));
            Assert.Equal(0f, Fit(CapOf(Kingpin()), 0, Single, kinematics: false));
            Assert.True(Fit(CapOf(Kingpin(), Agm68()), 0, Single) > 0f);
        }

        [Fact]
        public void KinematicsPreferenceOff_IgnoresTheCount()
        {
            Assert.Equal(Score(Kingpin(), 4, Group, default, false), Score(Kingpin(), 1, Group, default, false));
            Assert.Equal(Fit(CapOf(Kingpin()), 4, Group, false), Fit(CapOf(Kingpin()), 1, Group, false));
        }

        [Fact]
        public void Fit_RocketSortie_PrefersMoreDesignators_AndMixedLoadSuffersLess()
        {
            Capability rockets = CapOf(Kingpin(16));
            Capability mixed = CapOf(Kingpin(8), Agm68(8));
            Assert.Equal(16, rockets.LaserAgStores);
            Assert.Equal(8, mixed.LaserAgStores);
            Assert.True(Fit(rockets, 1, Group) < Fit(rockets, 4, Group) * 0.6f);
            Assert.True(Fit(mixed, 1, Group) / Fit(mixed, 4, Group) > Fit(rockets, 1, Group) / Fit(rockets, 4, Group));
        }

        [Fact]
        public void WithoutLaserWeapons_NothingChanges()
        {
            for (int d = 0; d <= 4; d++)
            {
                Assert.Equal(Score(Agm68(), LaserDesignation.Unknown, Group), Score(Agm68(), d, Group));
                Assert.Equal(Fit(CapOf(Agm68(8)), LaserDesignation.Unknown, Group), Fit(CapOf(Agm68(8)), d, Group));
            }
        }

        [Fact]
        public void UnknownAirframe_IsScoredAsBefore()
        {
            AirframeKinematics unknown = default;
            WeaponFacts w = Kingpin();
            Capability cap = CapOf(w);
            float s = LoadoutEvaluator.ScoreMount(in w, in cap, MissionType.Strike, StrikeKind.General, in Group, in unknown,
                default, LoadoutArchetype.Balanced);
            Assert.True(s > 0f);
            Assert.True(cap.Fit(MissionType.Strike, 0f, StrikeKind.General) > 0f);
        }
    }
}
