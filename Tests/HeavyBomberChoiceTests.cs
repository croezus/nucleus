using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>
    /// EC21 (tracker #11): the Darkreach is a jet with a low thrust-to-weight ratio, not a slow attacker. T/W, role weights and prices are
    /// those of the "Airframe roles" table in the trace 20261223_180707, top speeds are AircraftParameters.maxSpeed of game 0.35 (300 m/s for the
    /// Darkreach, the Alkyon and the Mercator alike, not the speed of the wiki); the stores are typical anti-ship loads.
    /// </summary>
    public sealed class HeavyBomberChoiceTests
    {
        private const float Km = 1000f;

        private static AirframeKinematics Darkreach => new AirframeKinematics
        {
            Known = true, MaxSpeed = 300f, TurnRate = 0.12f, ThrustWeight = 0.55f, CleanRcs = 0.010f, IsSupportAirframe = true, HasIntegratedEcm = true,
        };

        private static AirframeKinematics Alkyon => new AirframeKinematics
        {
            Known = true, MaxSpeed = 300f, TurnRate = 0.06f, ThrustWeight = 0.71f, CleanRcs = 0.0025f, HasIntegratedEcm = true,
        };

        private static AirframeKinematics Ifrit => new AirframeKinematics
        {
            Known = true, MaxSpeed = 600f, TurnRate = 0.11f, ThrustWeight = 1.39f, CleanRcs = 0.0015f, HasInternalGun = true, HasIntegratedEcm = true,
        };

        private static Capability CruiseMissiles(int count) => new Capability
        {
            AgStores = count, AgRange = 60 * Km, StandoffAgStores = count, StandoffAgRange = 60 * Km, OverHorizonStores = count, HeavyAgStores = count,
        };

        private static EconomyContext Wallet(float balance, BudgetPosture posture) => new EconomyContext
        {
            Enabled = true, Balance = balance, AiSlots = 4f, OperatingReserve = 20f, Posture = posture,
            FrugalityStrength = 1f, AttritionWeight = 0.35f, PreferPurchaseWhenFlush = true, ExpectedIncomeScoring = true,
        };

        private static SortieOption Bought(int type, float price, in AirframeKinematics kin, int missiles, RoleWeights roles) => new SortieOption
        {
            Type = type, Loadout = type, Composed = true, ComposedFor = MissionType.Strike, ComposedKind = StrikeKind.AntiShip,
            Cap = CruiseMissiles(missiles), CleanRcs = kin.CleanRcs, Kinematics = kin, HasRoles = true, Roles = roles,
            Cost = new SortieCost { HullPurchaseCost = price, HullReplacementValue = price, LoadoutCost = missiles * 1.5f },
            UsesDirectorOwnedHull = true,
        };

        private static AirframeKinematics Vortex => new AirframeKinematics
        {
            Known = true, MaxSpeed = 550f, TurnRate = 0.15f, ThrustWeight = 1.31f, CleanRcs = 0.0015f, HasInternalGun = true, HasIntegratedEcm = true,
        };

        private static List<SortieOption> Options => new List<SortieOption>
        {
            Bought(0, 225f, Darkreach, 20, new RoleWeights { Attacker = 0.77f, StrategicBomber = 0.82f, DeepStrike = 0.82f, AntiShip = 1f, RelativeCost = 3.46f }),
            Bought(1, 390f, Alkyon, 8, new RoleWeights { StrikeFighter = 0.33f, Attacker = 0.64f, StrategicBomber = 0.93f, DeepStrike = 0.79f, AntiShip = 0.84f, RelativeCost = 6f }),
            Bought(2, 126f, Ifrit, 4, new RoleWeights { StrikeFighter = 0.61f, Attacker = 0.62f, StrategicBomber = 0.32f, DeepStrike = 0.92f, AntiShip = 0.64f, RelativeCost = 1.94f }),
        };

        private static HashSet<int> TypesChosen(EconomyContext eco) => new HashSet<int>(TimesChosen(eco, default).Keys);

        /// <summary>How often each type is taken over 100 rolls.</summary>
        private static Dictionary<int, int> TimesChosen(EconomyContext eco, TargetProfile target, List<SortieOption> options = null,
            StrikeKind kind = StrikeKind.AntiShip)
        {
            options = options ?? Options;
            var demands = new List<SortieDemand>
            {
                new SortieDemand
                {
                    RequestId = 1, Role = MissionType.Strike, Kind = kind, Count = 1, Target = new XZ(70 * Km, 0), Priority = 60f,
                    Contested = true, TargetValue = 120f, TargetIncome = 30f, EstimatedLossProb = 0.3f, TargetProfile = target,
                },
            };
            var chosen = new Dictionary<int, int>();
            for (int i = 0; i < 100; i++)
            {
                if (SortieChoice.Choose(demands, options, 50 * Km, out _, out int option, out _, out _, roles: RoleTuning.Default,
                    diversityRoll: i / 100.0, loadoutTuning: LoadoutTuning.Default, economy: eco))
                {
                    chosen.TryGetValue(options[option].Type, out int n);
                    chosen[options[option].Type] = n + 1;
                }
            }
            return chosen;
        }

        [Fact]
        public void AStealthBomberWithLowThrustIsNoSlowAttacker()
        {
            Assert.False(Darkreach.IsSlowAttacker);
            Assert.False(Alkyon.IsSlowAttacker);
            Assert.True(new AirframeKinematics { Known = true, MaxSpeed = 215f, CleanRcs = 0.6f }.IsSlowAttacker); // Brawler: T/W unknown
            Assert.True(new AirframeKinematics { Known = true, MaxSpeed = 215f, ThrustWeight = 0.55f, CleanRcs = 0.01f }.IsSlowAttacker); // stealthy but slow
            Assert.True(new AirframeKinematics { Known = true, MaxSpeed = 300f, ThrustWeight = 0.39f, CleanRcs = 1f }.IsSlowAttacker); // Mercator
            Assert.True(new AirframeKinematics { Known = true, MaxSpeed = 300f, CleanRcs = 0.01f, IsHelo = true }.IsSlowAttacker);
        }

        [Theory]
        [InlineData(StrikeKind.AntiShip, 0f)]
        [InlineData(StrikeKind.Standoff, 0f)]
        [InlineData(StrikeKind.General, 50000f)]
        public void TheDarkreachIsOfferedCruiseMissiles(StrikeKind kind, float samRange)
        {
            var target = new TargetProfile { RadarSamCount = samRange > 0f ? 1 : 0, MaxRadarSamRange = samRange };
            var archetypes = new List<LoadoutArchetype>();
            LoadoutEvaluator.SelectArchetypes(in target, Darkreach, kind, archetypes);
            Assert.Contains(LoadoutArchetype.StandoffCruise, archetypes);
        }

        [Fact]
        public void AFlushDirectorSometimesBuysTheDarkreachForAShipStrike()
        {
            HashSet<int> chosen = TypesChosen(Wallet(1100f, BudgetPosture.Flush));
            Assert.Contains(0, chosen);
            Assert.True(chosen.Count > 1, "The Darkreach must not push the others out.");
        }

        /// <summary>
        /// Tracker #108: in 20261224_094419 a Vortex with a few AGM-99 beat the full Darkreach by a tenth, nine strikes out of ten. Role weights
        /// from the "Airframe roles" table of that trace.
        /// </summary>
        private static List<SortieOption> DarkreachOrVortex(int darkreachesUp)
        {
            SortieOption bomber = Bought(0, 225f, Darkreach, 20,
                new RoleWeights { Attacker = 0.77f, StrategicBomber = 0.82f, DeepStrike = 0.82f, AntiShip = 1f, RelativeCost = 3.46f });
            bomber.ComposedKind = StrikeKind.Standoff;
            bomber.ActiveSameType = darkreachesUp;
            SortieOption fighter = Bought(1, 90f, Vortex, 4, new RoleWeights
            {
                StrikeFighter = 0.67f, Attacker = 0.58f, StrategicBomber = 0.22f, DeepStrike = 0.86f, AntiShip = 0.55f, RelativeCost = 1.38f,
            });
            fighter.ComposedKind = StrikeKind.Standoff;
            fighter.Cap.AaStores = 2;
            return new List<SortieOption> { bomber, fighter };
        }

        [Fact]
        public void AVolleyFavoursTheDarkreachUntilTwoAreUp()
        {
            EconomyContext rich = Wallet(1100f, BudgetPosture.Flush);
            var group = new TargetProfile { RadarSamCount = 2, MaxRadarSamRange = 20 * Km, ClusterSize = 2, TargetsInReach = 12 };
            TargetProfile rewarded = group;
            rewarded.RewardVolley = true;
            int Share(TargetProfile t, int up)
            {
                TimesChosen(rich, t, DarkreachOrVortex(up), StrikeKind.Standoff).TryGetValue(0, out int n);
                return n;
            }
            Assert.True(Share(rewarded, 0) > Share(group, 0), $"before {Share(group, 0)}, now {Share(rewarded, 0)}");
            Assert.True(Share(rewarded, 2) < 50, $"with two up {Share(rewarded, 2)}");
        }

        /// <summary>SV7 (tracker #170): Darkreach and Alkyon with the weights of the trace 20261230_091942 and their volley weights.</summary>
        private static List<SortieOption> DarkreachOrAlkyon(int darkreachesUp, bool missiles)
        {
            SortieOption darkreach = Bought(0, 225f, Darkreach, 16, new RoleWeights
            {
                Attacker = 0.768f, StrategicBomber = 0.821f, DeepStrike = 0.82f, AntiShip = 1f, RelativeCost = 3.462f, Volley = 1f, VolleyBomber = 1f,
            });
            SortieOption alkyon = Bought(1, 390f, Alkyon, 12, new RoleWeights
            {
                StrikeFighter = 0.332f, Attacker = 0.637f, StrategicBomber = 0.929f, DeepStrike = 0.79f, AntiShip = 0.84f, RelativeCost = 6f,
                Volley = 0.5f, VolleyBomber = 0.643f,
            });
            darkreach.ActiveSameType = darkreachesUp;
            darkreach.ComposedKind = alkyon.ComposedKind = StrikeKind.Standoff;
            darkreach.Cap.VolleyStores = missiles ? 16 : 0;
            alkyon.Cap.VolleyStores = missiles ? 12 : 0;
            return new List<SortieOption> { darkreach, alkyon };
        }

        [Fact]
        public void TheBiggerVolleyCarrierIsPreferredForMissiles()
        {
            var target = new TargetProfile { RadarSamCount = 2, MaxRadarSamRange = 20 * Km, ClusterSize = 2, TargetsInReach = 12, RewardVolley = true };
            int Share(int up)
            {
                TimesChosen(Wallet(1100f, BudgetPosture.Flush), target, DarkreachOrAlkyon(up, true), StrikeKind.Standoff).TryGetValue(0, out int n);
                return n;
            }
            Assert.True(Share(0) >= 80, $"Darkreach {Share(0)} of 100");
            Assert.True(Share(2) < Share(0), $"with two up {Share(2)}, before {Share(0)}");
        }

        [Fact]
        public void TheVolleyWeightCountsOnlyWithMissiles()
        {
            RoleTuning t = RoleTuning.Default;
            RoleWeights alkyon = DarkreachOrAlkyon(0, true)[1].Roles;
            RoleWeights unknown = alkyon;
            unknown.Volley = unknown.VolleyBomber = 0f;
            float bombs = AirframeRoles.Suitability(in alkyon, MissionType.Strike, false, in t, StrikeKind.Standoff, true);
            float missiles = AirframeRoles.Suitability(in alkyon, MissionType.Strike, false, in t, StrikeKind.Standoff, true, volleyLoadout: true);
            Assert.True(missiles < bombs, $"missiles {missiles}, bombs {bombs}");
            Assert.Equal(bombs, AirframeRoles.Suitability(in unknown, MissionType.Strike, false, in t, StrikeKind.Standoff, true, volleyLoadout: true), 4);
        }

        [Fact]
        public void VolleyWeightsFollowTheMissilesCarried()
        {
            var facts = new List<AirframeFacts>
            {
                new AirframeFacts { MaxAg = 74, MaxVolley = 24, TurnRate = 0.12f, Cost = 225f },
                new AirframeFacts { MaxAg = 54, MaxVolley = 12, TurnRate = 0.06f, Cost = 390f },
                new AirframeFacts { MaxAg = 28, TurnRate = 0.15f, Cost = 90f },
            };
            var w = new List<RoleWeights>();
            AirframeRoles.Score(facts, w);
            Assert.Equal(1f, w[0].Volley, 3);
            Assert.Equal(0.5f, w[1].Volley, 3);
            Assert.Equal(0f, w[2].Volley, 3);
            Assert.True(w[1].StrategicBomber > w[0].StrategicBomber && w[1].VolleyBomber < w[0].VolleyBomber);
            Assert.Equal(0f, w[2].VolleyBomber, 3);
        }

        [Fact]
        public void ADirectorWithLittleMoneyDoesNotBuyTheDarkreach()
        {
            Assert.DoesNotContain(0, TypesChosen(Wallet(400f, BudgetPosture.Balanced)));
        }
    }
}
