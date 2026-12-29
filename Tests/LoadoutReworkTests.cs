using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class LoadoutReworkTests
    {
        private static AirframeKinematics FastStealthJet => new AirframeKinematics
        {
            Known = true,
            MaxSpeed = 500f,
            TurnRate = 0.45f,
            ThrustWeight = 1.15f,
            CleanRcs = 0.05f,
            IsHelo = false,
            HasInternalGun = true,
        };

        private static AirframeKinematics SlowBrawler => new AirframeKinematics
        {
            Known = true,
            MaxSpeed = 205f,
            TurnRate = 0.30f,
            ThrustWeight = 0.45f,
            CleanRcs = 0.60f,
            IsHelo = false,
            HasInternalGun = true,
        };

        private static WeaponFacts Pab80Lr(int rounds = 6, bool internalBay = false) => new WeaponFacts
        {
            AntiSurface = 1f,
            MaxRange = 28000f,
            Rounds = rounds,
            GroundOrdnance = true,
            GlideBomb = true,
            Speed = 240f,
            MunitionRcs = 0.001f,
            BlastDamage = 80f,
            PierceDamage = 0f,
            UnitCost = 0.06f,
            UnitMass = 125f,
            IsInternalBay = internalBay,
            MountRcs = internalBay ? 0f : 0.01f,
        };

        private static WeaponFacts Gbm500Lr(int rounds = 2, bool internalBay = false) => new WeaponFacts
        {
            AntiSurface = 1f,
            MaxRange = 30000f,
            Rounds = rounds,
            GroundOrdnance = true,
            GlideBomb = true,
            IsSubmunition = true,
            Speed = 250f,
            MunitionRcs = 0.001f,
            BlastDamage = 180f,
            PierceDamage = 100f,
            UnitCost = 2.5f,
            UnitMass = 500f,
            IsInternalBay = internalBay,
            MountRcs = internalBay ? 0f : 0.005f,
        };

        private static WeaponFacts Gpo500(int rounds = 2) => new WeaponFacts
        {
            AntiSurface = 1f,
            MaxRange = 6000f,
            Rounds = rounds,
            GroundOrdnance = true,
            IsGravityBomb = true,
            HeavyYield = true,
            Speed = 220f,
            MunitionRcs = 0.15f,
            BlastDamage = 400f,
            PierceDamage = 500f,
            UnitCost = 0.02f,
            UnitMass = 500f,
            MountRcs = 0.15f,
        };

        private static WeaponFacts Agm68(int rounds = 4) => new WeaponFacts
        {
            AntiSurface = 1f,
            MaxRange = 15000f,
            Rounds = rounds,
            HasMotor = true,
            Speed = 393f,
            MunitionRcs = 0.05f,
            BlastDamage = 130f,
            PierceDamage = 2500f,
            UnitCost = 0.12f,
            UnitMass = 250f,
            MountRcs = 0.05f,
        };

        private static WeaponFacts ExternalGunpod57mm => new WeaponFacts
        {
            AntiSurface = 0.8f,
            AntiAir = 0.5f,
            MaxRange = 6000f,
            Rounds = 150,
            Gun = true,
            IsExternalGunpod = true,
            MountRcs = 0.011f,
        };

        private static WeaponFacts InternalCannon35mm => new WeaponFacts
        {
            AntiSurface = 0.8f,
            MaxRange = 3500f,
            Rounds = 720,
            Gun = true,
            IsExternalGunpod = false,
        };

        private static Capability CapOf(params WeaponFacts[] weapons)
        {
            var c = default(Capability);
            for (int i = 0; i < weapons.Length; i++)
            {
                c.Add(in weapons[i]);
            }
            return c;
        }

        [Fact]
        public void BoltstrikeTarget_PrefersStealthGlideSwarmOverGravityBombs()
        {
            var boltstrike = new TargetProfile
            {
                RadarSamCount = 1,
                MaxRadarSamRange = 15000f,
                PointDefCount = 1,
                ClusterSize = 3,
                TargetArmored = true,
                TargetMobile = true,
            };

            WeaponFacts pab80 = Pab80Lr(6, internalBay: true);
            WeaponFacts gbm = Gbm500Lr(2, internalBay: true);
            WeaponFacts gpo = Gpo500(2);
            var empty = default(Capability);

            float sPab80 = LoadoutEvaluator.ScoreMount(in pab80, CapOf(pab80), MissionType.Strike, StrikeKind.Standoff,
                in boltstrike, FastStealthJet, in empty, LoadoutArchetype.GlideSwarm);
            float sGbm = LoadoutEvaluator.ScoreMount(in gbm, CapOf(gbm), MissionType.Strike, StrikeKind.Standoff,
                in boltstrike, FastStealthJet, in empty, LoadoutArchetype.GlideSwarm);
            float sGpo = LoadoutEvaluator.ScoreMount(in gpo, CapOf(gpo), MissionType.Strike, StrikeKind.Standoff,
                in boltstrike, FastStealthJet, in empty, LoadoutArchetype.Balanced);

            Assert.True(sPab80 > sGpo * 4f, $"Expected stealth PAB-80LR ({sPab80}) >> GPO-500 ({sGpo}) vs Boltstrike");
            Assert.True(sGbm > sGpo * 4f, $"Expected stealth submunition GBM-500LR ({sGbm}) >> GPO-500 ({sGpo}) vs Boltstrike");
        }

        [Theory]
        [InlineData(LoadoutArchetype.Balanced)]
        [InlineData(LoadoutArchetype.GlideSwarm)]
        public void ConvoyWithSpaag_AgmsRatherThanLightGlideBombs(LoadoutArchetype archetype)
        {
            var convoy = new TargetProfile { PointDefCount = 1, ClusterSize = 4, TargetArmored = true, TargetMobile = true };
            WeaponFacts pab80 = Pab80Lr(6, internalBay: true);
            WeaponFacts agm = Agm68(3);
            agm.IsInternalBay = true;
            agm.MountRcs = 0f;
            var empty = default(Capability);
            float sPab = LoadoutEvaluator.ScoreMount(in pab80, CapOf(pab80), MissionType.Strike, StrikeKind.AntiArmor,
                in convoy, FastStealthJet, in empty, archetype);
            float sAgm = LoadoutEvaluator.ScoreMount(in agm, CapOf(agm), MissionType.Strike, StrikeKind.AntiArmor,
                in convoy, FastStealthJet, in empty, archetype);
            Assert.True(sAgm > sPab * 1.3f, $"Expected AGM-68 ({sAgm}) well above PAB-80LR ({sPab}) under a SPAAG, {archetype}");
        }

        [Fact]
        public void SlowBrawler_RejectsHeavyGravityBombsAndExternalGunpodMix()
        {
            var convoy = new TargetProfile
            {
                IrSamCount = 1,
                MaxIrSamRange = 8000f,
                ClusterSize = 4,
                TargetArmored = true,
                TargetMobile = true,
            };

            WeaponFacts agm68 = Agm68(4);
            WeaponFacts gpo500 = Gpo500(2);
            WeaponFacts gunpod = ExternalGunpod57mm;
            WeaponFacts internalGun = InternalCannon35mm;
            var empty = default(Capability);

            // On slow Brawler, powered AGM-68 massively outscores heavy GPO-500 gravity bombs.
            float sAgm = LoadoutEvaluator.ScoreMount(in agm68, CapOf(agm68), MissionType.Strike, StrikeKind.AntiArmor,
                in convoy, SlowBrawler, in empty, LoadoutArchetype.PrecisionCas);
            float sGpo = LoadoutEvaluator.ScoreMount(in gpo500, CapOf(gpo500), MissionType.Strike, StrikeKind.AntiArmor,
                in convoy, SlowBrawler, in empty, LoadoutArchetype.PrecisionCas);
            Assert.True(sAgm > sGpo * 5f, $"Expected Brawler AGM-68 ({sAgm}) >> GPO-500 ({sGpo})");

            // Once an external gunpod is mounted, gravity bombs score strictly 0 (anti-Frankenstein).
            Capability withGunpod = CapOf(gunpod);
            float gpoWithGunpod = LoadoutEvaluator.ScoreMount(in gpo500, CapOf(gpo500), MissionType.Strike, StrikeKind.AntiArmor,
                in convoy, SlowBrawler, in withGunpod, LoadoutArchetype.GunshipCas);
            Assert.Equal(0f, gpoWithGunpod);

            // Once heavy gravity bombs are mounted, external gunpods score strictly 0.
            Capability withBombs = CapOf(gpo500);
            float gunpodWithBombs = LoadoutEvaluator.ScoreMount(in gunpod, CapOf(gunpod), MissionType.Strike, StrikeKind.AntiArmor,
                in convoy, SlowBrawler, in withBombs, LoadoutArchetype.GunshipCas);
            Assert.Equal(0f, gunpodWithBombs);

            // Internal dedicated cannon is still always kept.
            float internalScore = LoadoutEvaluator.ScoreMount(in internalGun, CapOf(internalGun), MissionType.Strike, StrikeKind.AntiArmor,
                in convoy, SlowBrawler, in withBombs, LoadoutArchetype.Balanced);
            Assert.True(internalScore > 0f);
        }

        [Fact]
        public void ExpensiveMunition_IsPenalizedOnSoftUndefendedTargetsOnly()
        {
            WeaponFacts cheap = Agm68(4);
            cheap.UnitCost = 0.3f;
            WeaponFacts expensive = Agm68(4);
            expensive.UnitCost = 1.65f; // $M, Tusko-B class
            var soft = new TargetProfile { ClusterSize = 1 };
            var defended = new TargetProfile { ClusterSize = 1, RadarSamCount = 1, MaxRadarSamRange = 15000f };
            var empty = default(Capability);

            float Score(in WeaponFacts w, in TargetProfile t) => LoadoutEvaluator.ScoreMount(in w, CapOf(w), MissionType.Strike,
                StrikeKind.General, in t, FastStealthJet, in empty, LoadoutArchetype.Balanced);

            Assert.Equal(0.60f, Score(in expensive, in soft) / Score(in cheap, in soft), 2);
            Assert.Equal(1f, Score(in expensive, in defended) / Score(in cheap, in defended), 2);
        }

        [Fact]
        public void GlideBombEffectiveRange_ScalesWithCarrierSpeed()
        {
            WeaponFacts pab80 = Pab80Lr(6);
            float fastRange = LoadoutEvaluator.EffectiveRange(in pab80, FastStealthJet);
            float slowRange = LoadoutEvaluator.EffectiveRange(in pab80, SlowBrawler);

            Assert.True(fastRange > slowRange * 1.5f, $"Fast jet glide range ({fastRange}) should exceed slow Brawler ({slowRange})");
        }

        private static TargetProfile GunsAndIr => new TargetProfile
        {
            PointDefCount = 2,
            IrSamCount = 1,
            MaxIrSamRange = 5000f,
            ClusterSize = 3,
            TargetArmored = true,
            TargetIsAirDefence = true,
        };

        /// <summary>SV5: guns shot down the PAB-80LR (15 % hits) far more often than AGMs (36 %).</summary>
        [Fact]
        public void GunDefence_FavorsPoweredMissilesOverLightGlideBombs()
        {
            TargetProfile guns = GunsAndIr;
            WeaponFacts pab80 = Pab80Lr(6);
            WeaponFacts agm68 = Agm68(4);
            var empty = default(Capability);

            float sGlide = LoadoutEvaluator.ScoreMount(in pab80, CapOf(pab80), MissionType.Strike, StrikeKind.AntiArmor,
                in guns, FastStealthJet, in empty, LoadoutArchetype.Balanced);
            float sMissile = LoadoutEvaluator.ScoreMount(in agm68, CapOf(agm68), MissionType.Strike, StrikeKind.AntiArmor,
                in guns, FastStealthJet, in empty, LoadoutArchetype.Balanced);
            Assert.True(sMissile > sGlide, $"Expected AGM-68 ({sMissile}) > PAB-80LR ({sGlide}) vs gun air defence");

            float fGlide = CapOf(Pab80Lr(12)).Fit(MissionType.Strike, 0f, StrikeKind.AntiArmor, in guns, FastStealthJet);
            float fMissile = CapOf(Agm68(8)).Fit(MissionType.Strike, 0f, StrikeKind.AntiArmor, in guns, FastStealthJet);
            Assert.True(fMissile > fGlide, $"Expected a load of AGM-68 ({fMissile}) > a load of PAB-80LR ({fGlide}) vs gun air defence");
        }

        [Fact]
        public void GunDefence_LeavesHeavierGlideBombsAndSubmunitionsAlone()
        {
            TargetProfile guns = GunsAndIr;
            WeaponFacts heavier = Pab80Lr(6);
            heavier.BlastDamage = 200f;
            heavier.UnitMass = 270f;
            float light = CapOf(Pab80Lr(6)).Fit(MissionType.Strike, 0f, StrikeKind.AntiArmor, in guns, FastStealthJet);
            float heavy = CapOf(heavier).Fit(MissionType.Strike, 0f, StrikeKind.AntiArmor, in guns, FastStealthJet);
            Assert.True(heavy > light * 1.5f, $"Expected PAB-250LR ({heavy}) without the penalty of the PAB-80LR ({light})");
            Assert.Equal(0, CapOf(heavier, Gbm500Lr()).LightGlideStores);
            Assert.Equal(6, CapOf(Pab80Lr(6), Gbm500Lr()).LightGlideStores);
        }

        [Fact]
        public void IrOnlyDefence_FavorsUnpoweredGlideBombsOverPoweredMissiles()
        {
            var irOnly = new TargetProfile
            {
                IrSamCount = 2,
                MaxIrSamRange = 10000f,
                ClusterSize = 3,
                TargetArmored = true,
            };

            WeaponFacts pab80 = Pab80Lr(6);
            WeaponFacts agm68 = Agm68(4);
            var empty = default(Capability);

            float sGlide = LoadoutEvaluator.ScoreMount(in pab80, CapOf(pab80), MissionType.Strike, StrikeKind.AntiArmor,
                in irOnly, FastStealthJet, in empty, LoadoutArchetype.Balanced);
            float sMissile = LoadoutEvaluator.ScoreMount(in agm68, CapOf(agm68), MissionType.Strike, StrikeKind.AntiArmor,
                in irOnly, FastStealthJet, in empty, LoadoutArchetype.Balanced);

            Assert.True(sGlide > sMissile, $"Expected IR-invisible PAB-80LR ({sGlide}) > AGM-68 ({sMissile}) vs IR-only AD on fast jet");
        }

        [Fact]
        public void TopKSelection_SamplesRanks1To3AndExcludesUnviableOptions()
        {
            // Options: #1 = 100, #2 = 85, #3 = 70, #4 = 30 (below 0.62 band)
            float[] scores = { 30f, 100f, 70f, 85f };
            var counts = new int[4];
            var rankCounts = new int[4];

            for (int i = 0; i < 100; i++)
            {
                double roll = (i + 0.5) / 100.0;
                int picked = LoadoutEvaluator.PickTopK(scores, topK: 3, band: 0.62f, exponent: 1.5f, roll: roll, out int rank);
                Assert.True(picked >= 0);
                counts[picked]++;
                rankCounts[rank]++;
            }

            Assert.Equal(0, counts[0]); // unviable option (30 < 62) never picked
            Assert.True(rankCounts[1] > rankCounts[2] && rankCounts[2] > rankCounts[3],
                $"Expected rank1 ({rankCounts[1]}) > rank2 ({rankCounts[2]}) > rank3 ({rankCounts[3]})");
            Assert.True(rankCounts[2] >= 20 && rankCounts[3] >= 10,
                $"Expected healthy #2 ({rankCounts[2]}%) and #3 ({rankCounts[3]}%) variety");
        }

        private static readonly object ScytheInfo = new object();
        private static readonly object MmrInfo = new object();

        /// <summary>CAP scores of a Revoker wing pylon pair (racks of 1, 2 and 3), after the cost factor of <paramref name="posture"/>.</summary>
        private static void WingRacks(BudgetPosture posture, bool withMmr, out List<float> scores, out List<float> raw,
            out List<object> weapons, out List<int> rounds)
        {
            scores = new List<float>();
            raw = new List<float>();
            weapons = new List<object>();
            rounds = new List<int>();
            var empty = default(Capability);
            for (int w = 0; w < (withMmr ? 2 : 1); w++)
            {
                for (int rack = 1; rack <= 3; rack++)
                {
                    int n = rack * 2;
                    Capability cap = w == 0
                        ? new Capability { AaStores = n, AaRange = 35000f, MedAaStores = n, MedAaRange = 35000f }
                        : new Capability { AaStores = n, AaRange = 15000f, IrAaStores = n, IrAaRange = 15000f };
                    float s = SortieChoice.MountScore(in cap, MissionType.Cap, StrikeKind.General, in empty);
                    raw.Add(s);
                    scores.Add(s * EconomyEvaluator.MountCostFactor(n * (w == 0 ? 0.9f : 0.37f), posture, 1f));
                    weapons.Add(w == 0 ? ScytheInfo : MmrInfo);
                    rounds.Add(n);
                }
            }
        }

        [Theory]
        [InlineData(BudgetPosture.Flush)]
        [InlineData(BudgetPosture.Balanced)]
        [InlineData(BudgetPosture.Frugal)]
        [InlineData(BudgetPosture.Austerity)]
        public void KeepBestRacks_VarietyAndThriftNeverPickASmallerRack(BudgetPosture posture)
        {
            WingRacks(posture, true, out List<float> scores, out List<float> raw, out List<object> weapons, out List<int> rounds);
            LoadoutEvaluator.KeepBestRacks(scores, raw, weapons, rounds);

            var picked = new HashSet<object>();
            for (int i = 0; i < 100; i++)
            {
                int idx = LoadoutEvaluator.PickTopK(scores, 3, 0.62f, 1.5f, (i + 0.5) / 100.0, out _);
                Assert.Equal(6, rounds[idx]); // MMR x2 and x3 score the same: the tie goes to the full rack
                picked.Add(weapons[idx]);
            }
            Assert.Equal(2, picked.Count); // variety between weapons stays
        }

        [Fact]
        public void KeepBestRacks_WithoutItThriftPrefersTheSmallerRack()
        {
            WingRacks(BudgetPosture.Frugal, false, out List<float> scores, out List<float> raw, out List<object> weapons, out List<int> rounds);
            Assert.Equal(2, rounds[LoadoutEvaluator.PickTopK(scores, 1, 0.62f, 1.5f, null, out _)]);

            LoadoutEvaluator.KeepBestRacks(scores, raw, weapons, rounds);
            Assert.Equal(6, rounds[LoadoutEvaluator.PickTopK(scores, 1, 0.62f, 1.5f, null, out _)]);
        }

        [Fact]
        public void KeepBestRacks_KeepsTheSmallerRackWhenTheBigOneIsForbiddenAndIgnoresMountsWithoutAWeapon()
        {
            var scores = new List<float> { 20f, 21f, 0f, 30f, 24f };
            var raw = new List<float> { 20f, 21f, 0f, 30f, 24f };
            var weapons = new List<object> { ScytheInfo, ScytheInfo, ScytheInfo, null, null };
            LoadoutEvaluator.KeepBestRacks(scores, raw, weapons, new List<int> { 2, 4, 6, 0, 0 });
            Assert.Equal(new[] { 0f, 21f, 0f, 30f, 24f }, scores);
        }

        [Fact]
        public void SortieChoice_RespectsTopKAndRecentPenalty()
        {
            var demand = new SortieDemand
            {
                RequestId = 1,
                Role = MissionType.Strike,
                Count = 1,
                Target = new XZ(20000, 0),
                Priority = 100f,
                Kind = StrikeKind.AntiArmor,
                TargetProfile = new TargetProfile { RadarSamCount = 1, MaxRadarSamRange = 15000f, ClusterSize = 3 },
            };

            Capability capA = CapOf(Pab80Lr(12, true));
            Capability capB = CapOf(Gbm500Lr(4, true));
            Capability capC = CapOf(Agm68(8));

            var options = new List<SortieOption>
            {
                new SortieOption { Type = 0, Loadout = 0, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = capA, Kinematics = FastStealthJet, RecentFactor = 0.70f },
                new SortieOption { Type = 0, Loadout = 1, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = capB, Kinematics = FastStealthJet, RecentFactor = 1.00f },
                new SortieOption { Type = 0, Loadout = 2, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = capC, Kinematics = FastStealthJet, RecentFactor = 1.00f },
            };

            var pickedLoadouts = new HashSet<int>();
            for (int i = 0; i < 20; i++)
            {
                double roll = (i + 0.5) / 20.0;
                bool ok = SortieChoice.Choose(new[] { demand }, options, 50000f, out _, out int opt, out _, out int rank,
                    diversityRoll: roll, loadoutTuning: LoadoutTuning.Default);
                Assert.True(ok);
                Assert.InRange(rank, 1, 3);
                pickedLoadouts.Add(options[opt].Loadout);
            }

            Assert.True(pickedLoadouts.Count >= 2, "Expected Top-K + RecentFactor to rotate across multiple viable loadouts");
        }

        [Fact]
        public void PowerHungryRadomeAwacs_TakesExtraCapacitorPodsAndRewardsEnergySynergy()
        {
            var mercator = new AirframeKinematics
            {
                Known = true,
                MaxSpeed = 240f,
                TurnRate = 0.20f,
                ThrustWeight = 0.45f,
                CleanRcs = 8f,
                HasIntegratedEcm = true,
                BaseMaxChargeKj = 500f,
                BaseChargePerRpm = 0.5f,
            };
            var capPod = new Capability { DefensiveEcm = true, DefensiveEcmCount = 1, ExtraCapacitanceKj = 500f, ExtraGenPower = 0.25f };
            var current = new Capability
            {
                Radome = true,
                RadarPowerDrawKw = 200f,
                PointDefense = true,
                LaserPowerKw = 1100f,
                LaserMinChargeKj = 400f,
                DefensiveEcm = true,
                DefensiveEcmCount = 2,
                ExtraCapacitanceKj = 1000f,
            };

            // Even with 2 capacitor pods already mounted, high radome + 1.1 MW laser demand still scores a 3rd capacitor/APU pod positively.
            float score3rd = LoadoutEvaluator.ScoreMount(
                default, in capPod, MissionType.Awacs, StrikeKind.General, default, in mercator, in current,
                LoadoutArchetype.Balanced, kinematicsEnabled: true, reserveSelfDefAa: false,
                laserAvailable: true, capacitorAvailable: true, radomePowerDrawKw: 200f);
            Assert.True(score3rd > 10f, $"Expected 3rd capacitor pod to score > 10 for power-hungry AWACS, got {score3rd}");

            // EnergyPowerFactor rewards extra capacitance & generator power on a power-hungry radome AWACS vs bare radome+laser.
            var bareAwacs = new Capability { Radome = true, RadarPowerDrawKw = 200f, PointDefense = true, LaserPowerKw = 1100f, LaserMinChargeKj = 400f };
            var oneGenAwacs = new Capability { Radome = true, RadarPowerDrawKw = 200f, PointDefense = true, LaserPowerKw = 1100f, LaserMinChargeKj = 400f, DefensiveEcm = true, DefensiveEcmCount = 1, ExtraCapacitanceKj = 1500f, ExtraGenPower = 0.5f };
            var dualGenAwacs = new Capability { Radome = true, RadarPowerDrawKw = 200f, PointDefense = true, LaserPowerKw = 1100f, LaserMinChargeKj = 400f, DefensiveEcm = true, DefensiveEcmCount = 2, ExtraCapacitanceKj = 3000f, ExtraGenPower = 1.0f };
            Assert.True(oneGenAwacs.EnergyPowerFactor(in mercator) > bareAwacs.EnergyPowerFactor(in mercator) * 1.4f);
            Assert.True(dualGenAwacs.EnergyPowerFactor(in mercator) > oneGenAwacs.EnergyPowerFactor(in mercator));

            // Fit(Awacs) strictly ranks 2x Power Modules > 1x Power Module > 0x Power Modules.
            float fitBare = bareAwacs.Fit(MissionType.Awacs, 0f, StrikeKind.General, default, in mercator);
            float fitOne = oneGenAwacs.Fit(MissionType.Awacs, 0f, StrikeKind.General, default, in mercator);
            float fitDual = dualGenAwacs.Fit(MissionType.Awacs, 0f, StrikeKind.General, default, in mercator);
            Assert.True(fitDual > fitOne * 1.15f, $"Expected dual power modules ({fitDual}) to clearly outscore single ({fitOne})");
            Assert.True(fitOne > fitBare * 1.5f, $"Expected single power module ({fitOne}) to outscore bare ({fitBare})");
        }

        [Fact]
        public void MercatorAwacs_LeavesCargoBayEmptyAndEquipsBothPowerModules()
        {
            // Cargo Bay precluding Forward/Rear Drop Bays must stay empty in AWACS mode.
            Assert.True(LoadoutEvaluator.ShouldLeaveBayEmptyForAwacs(
                isCargoBay: true, bayHasAwacsCore: false, bayHasPowerModule: false,
                precludesPowerOrCoreBay: true, precludedPowerBayCount: 2));
            // Even if Cargo Bay has no preclusion or offers a single power module while precluding both drop bays, leave it empty.
            Assert.True(LoadoutEvaluator.ShouldLeaveBayEmptyForAwacs(
                isCargoBay: true, bayHasAwacsCore: false, bayHasPowerModule: true,
                precludesPowerOrCoreBay: true, precludedPowerBayCount: 2));
            // Forward / Rear Drop Bays themselves (not cargo bays, offering Power Modules) must NOT be left empty.
            Assert.False(LoadoutEvaluator.ShouldLeaveBayEmptyForAwacs(
                isCargoBay: false, bayHasAwacsCore: false, bayHasPowerModule: true,
                precludesPowerOrCoreBay: false, precludedPowerBayCount: 0));
            // Roof Radome and Laser Turret bays must never be left empty.
            Assert.False(LoadoutEvaluator.ShouldLeaveBayEmptyForAwacs(
                isCargoBay: false, bayHasAwacsCore: true, bayHasPowerModule: false,
                precludesPowerOrCoreBay: false, precludedPowerBayCount: 0));

            // 2nd Power Module still scores strongly in AWACS even if 1st module alone exceeds base capacitance and before laser is scanned.
            var mercator = new AirframeKinematics { Known = true, MaxSpeed = 240f, BaseMaxChargeKj = 500f };
            var powerMod = new Capability { DefensiveEcm = true, DefensiveEcmCount = 1, ExtraCapacitanceKj = 2000f, ExtraGenPower = 1.0f };
            var afterFirst = new Capability { DefensiveEcm = true, DefensiveEcmCount = 1, ExtraCapacitanceKj = 2000f, ExtraGenPower = 1.0f };
            float score2nd = LoadoutEvaluator.ScoreMount(
                default, in powerMod, MissionType.Awacs, StrikeKind.General, default, in mercator, in afterFirst,
                LoadoutArchetype.Balanced, kinematicsEnabled: true, reserveSelfDefAa: false,
                laserAvailable: true, capacitorAvailable: true, radomePowerDrawKw: 0f);
            Assert.True(score2nd >= 24f, $"Expected 2nd Power Module to score >= 24 in AWACS, got {score2nd}");
        }

        [Fact]
        public void AntiArmor_MobileTarget_PrefersAgm68OverPab80Lr()
        {
            var convoy = new TargetProfile
            {
                RadarSamCount = 1,
                MaxRadarSamRange = 18000f,
                SuppressedBySead = true,
                ClusterSize = 3,
                TargetArmored = true,
                TargetMobile = true,
            };

            WeaponFacts pab80 = Pab80Lr(6);
            WeaponFacts agm68 = Agm68(4);
            var empty = default(Capability);

            float sAgm = LoadoutEvaluator.ScoreMount(in agm68, CapOf(agm68), MissionType.Strike, StrikeKind.AntiArmor,
                in convoy, FastStealthJet, in empty, LoadoutArchetype.PrecisionCas);
            float sPab = LoadoutEvaluator.ScoreMount(in pab80, CapOf(pab80), MissionType.Strike, StrikeKind.AntiArmor,
                in convoy, FastStealthJet, in empty, LoadoutArchetype.PrecisionCas);
            Assert.True(sAgm > sPab * 1.5f, $"Expected PrecisionCas AGM-68 ({sAgm}) > PAB-80LR ({sPab}) vs mobile armor");

            // Capability.Fit should keep AGM-68 competitive vs Boltstrike / SEAD-suppressed SAMs (no 0.15x cliff).
            Capability agmCap = CapOf(agm68);
            Capability pabCap = CapOf(pab80);
            float fitAgm = agmCap.Fit(MissionType.Strike, 18000f, StrikeKind.AntiArmor, in convoy, FastStealthJet);
            float fitPab = pabCap.Fit(MissionType.Strike, 18000f, StrikeKind.AntiArmor, in convoy, FastStealthJet);
            Assert.True(fitAgm > fitPab * 0.65f, $"Expected AGM-68 Fit ({fitAgm}) to stay competitive with PAB-80LR Fit ({fitPab})");
        }

        [Fact]
        public void SeadFit_PrefersFourAradsOverTwoAradRevoker()
        {
            var arad2 = new WeaponFacts { AntiRadar = 1f, MaxRange = 60000f, Rounds = 2, HasMotor = true };
            var arad4 = new WeaponFacts { AntiRadar = 1f, MaxRange = 60000f, Rounds = 4, HasMotor = true };
            var agm = Agm68(2);

            Capability revokerSead = CapOf(arad2);
            Capability vortexSead = CapOf(arad4, agm);

            float fit2 = revokerSead.Fit(MissionType.Sead, 18000f, StrikeKind.General, default, FastStealthJet);
            float fit4 = vortexSead.Fit(MissionType.Sead, 18000f, StrikeKind.General, default, FastStealthJet);

            Assert.True(fit4 > fit2 * 1.5f, $"Expected 4x ARAD + DEAD AGM ({fit4}) >> 2x ARAD Revoker ({fit2})");
        }

        [Fact]
        public void SeadMountScore_TakesDeadAgmOverExcessAa()
        {
            var arad = new WeaponFacts { AntiRadar = 1f, MaxRange = 60000f, Rounds = 2, HasMotor = true };
            var irAa = new WeaponFacts { AntiAir = 1f, MaxRange = 12000f, Rounds = 2, IsIr = true, HasMotor = true };
            var agm = Agm68(2);

            // Already carrying ARADs + 1 self-defence A-A pylon: leftover pylon should prefer DEAD AGM over extra A-A.
            Capability current = CapOf(arad, irAa);
            float sAgm = LoadoutEvaluator.ScoreMount(in agm, CapOf(agm), MissionType.Sead, StrikeKind.General,
                default, FastStealthJet, in current, LoadoutArchetype.Balanced);
            float sExtraAa = LoadoutEvaluator.ScoreMount(in irAa, CapOf(irAa), MissionType.Sead, StrikeKind.General,
                default, FastStealthJet, in current, LoadoutArchetype.Balanced);

            Assert.True(sAgm > sExtraAa * 2f, $"Expected SEAD DEAD AGM ({sAgm}) > excess A-A ({sExtraAa})");
        }

        [Fact]
        public void CapFit_RejectsDirtyMixedAgLoadoutVsCleanAa()
        {
            var scythe = new WeaponFacts { AntiAir = 1f, MaxRange = 45000f, MinRange = 2000f, Rounds = 4, HasMotor = true };
            var ir = new WeaponFacts { AntiAir = 1f, MaxRange = 12000f, Rounds = 2, IsIr = true, HasMotor = true };
            var agm = Agm68(2);

            Capability cleanAa = CapOf(scythe, ir);
            Capability mixedA2g = CapOf(scythe, ir, agm);

            float fitClean = cleanAa.Fit(MissionType.Cap, 0f, StrikeKind.General, default, FastStealthJet);
            float fitMixed = mixedA2g.Fit(MissionType.Cap, 0f, StrikeKind.General, default, FastStealthJet);

            Assert.True(fitClean > fitMixed * 3f, $"Expected clean CAP ({fitClean}) >> mixed A2G ({fitMixed})");
        }

        [Fact]
        public void ChicaneStealthHelo_KeepsExternalWingPylonsForAgm68()
        {
            var chicane = new AirframeKinematics
            {
                Known = true,
                MaxSpeed = 110f,
                CleanRcs = 0.02f, // < 0.025 stealth threshold, but IsHelo = true
                IsHelo = true,
                HasInternalGun = true,
            };
            WeaponFacts agm68Wing = Agm68(2); // external wing stub, MountRcs = 0.05
            var empty = default(Capability);

            float score = LoadoutEvaluator.ScoreMount(in agm68Wing, CapOf(agm68Wing), MissionType.Strike, StrikeKind.AntiArmor,
                default, in chicane, in empty, LoadoutArchetype.PrecisionCas, preserveStealthBays: true);

            Assert.True(score > 0f, $"Expected Chicane stealth helo to keep external AGM-68 wing pylons, got {score}");
        }

        [Fact]
        public void StrikeSelfDefAa_BeatsHighScoringGlideBombOnReservedPylon()
        {
            var target = new TargetProfile
            {
                RadarSamCount = 1,
                MaxRadarSamRange = 18000f,
                PointDefCount = 1,
                ClusterSize = 4,
            };
            WeaponFacts pab80 = Pab80Lr(6, internalBay: true);
            var irAa = new WeaponFacts { AntiAir = 1f, MaxRange = 12000f, Rounds = 2, IsIr = true, HasMotor = true };
            var empty = default(Capability);

            float sGlide = LoadoutEvaluator.ScoreMount(in pab80, CapOf(pab80), MissionType.Strike, StrikeKind.Standoff,
                in target, FastStealthJet, in empty, LoadoutArchetype.GlideSwarm, reserveSelfDefAa: true);
            float sAa = LoadoutEvaluator.ScoreMount(in irAa, CapOf(irAa), MissionType.Strike, StrikeKind.Standoff,
                in target, FastStealthJet, in empty, LoadoutArchetype.GlideSwarm, reserveSelfDefAa: true);

            Assert.True(sAa > sGlide, $"Expected reserved self-defence A-A ({sAa}) > high-scoring PAB-80LR ({sGlide})");
        }
    }
}
