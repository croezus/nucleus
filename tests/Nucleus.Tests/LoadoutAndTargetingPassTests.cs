using Nucleus.Pure.Director;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class LoadoutAndTargetingPassTests
    {
        [Fact]
        public void AgVsAirPolicyBlocksCruiseMissilesAndBombsOnAirborneAircraft()
        {
            // Cruise missile (AGM-99 / AShM-300 / ALM-C450) vs airborne helicopter -> blocked.
            Assert.False(AgVsAirPolicy.AllowSurfaceWeaponOnAircraft(
                isOverHorizon: true, isBomb: false, isGlideBomb: false,
                antiAir: 0f, antiSurface: 1f, isGun: false, isEnergy: false, isJammer: false,
                targetRadarAlt: 80f, targetSpeed: 55f, targetMaxSpeed: 120f, targetGLimit: 3.5f, targetIsHeloOrTiltwing: true));

            // Glide bomb vs airborne fighter -> blocked.
            Assert.False(AgVsAirPolicy.AllowSurfaceWeaponOnAircraft(
                isOverHorizon: false, isBomb: false, isGlideBomb: true,
                antiAir: 0f, antiSurface: 1f, isGun: false, isEnergy: false, isJammer: false,
                targetRadarAlt: 500f, targetSpeed: 240f, targetMaxSpeed: 480f, targetGLimit: 9f, targetIsHeloOrTiltwing: false));

            // Parked fighter on ground -> allowed for cruise missile / bomb.
            Assert.True(AgVsAirPolicy.AllowSurfaceWeaponOnAircraft(
                isOverHorizon: true, isBomb: false, isGlideBomb: false,
                antiAir: 0f, antiSurface: 1f, isGun: false, isEnergy: false, isJammer: false,
                targetRadarAlt: 2f, targetSpeed: 0f, targetMaxSpeed: 480f, targetGLimit: 9f, targetIsHeloOrTiltwing: false));
        }

        [Fact]
        public void AgVsAirPolicyAllowsAgmOnHelicoptersAndSlowTargetsButBlocksFighters()
        {
            // AGM-48 / AGM-68 vs maneuverable fighter -> blocked.
            Assert.False(AgVsAirPolicy.AllowSurfaceWeaponOnAircraft(
                isOverHorizon: false, isBomb: false, isGlideBomb: false,
                antiAir: 0.1f, antiSurface: 0.9f, isGun: false, isEnergy: false, isJammer: false,
                targetRadarAlt: 1200f, targetSpeed: 280f, targetMaxSpeed: 480f, targetGLimit: 9f, targetIsHeloOrTiltwing: false));

            // AGM-48 / AGM-68 vs helicopter -> allowed.
            Assert.True(AgVsAirPolicy.AllowSurfaceWeaponOnAircraft(
                isOverHorizon: false, isBomb: false, isGlideBomb: false,
                antiAir: 0.1f, antiSurface: 0.9f, isGun: false, isEnergy: false, isJammer: false,
                targetRadarAlt: 120f, targetSpeed: 65f, targetMaxSpeed: 120f, targetGLimit: 3.5f, targetIsHeloOrTiltwing: true));

            // Dedicated A-A missile vs fighter -> always allowed.
            Assert.True(AgVsAirPolicy.AllowSurfaceWeaponOnAircraft(
                isOverHorizon: false, isBomb: false, isGlideBomb: false,
                antiAir: 1f, antiSurface: 0f, isGun: false, isEnergy: false, isJammer: false,
                targetRadarAlt: 3000f, targetSpeed: 350f, targetMaxSpeed: 500f, targetGLimit: 9f, targetIsHeloOrTiltwing: false));
        }

        [Fact]
        public void DefensiveEcmPodIsPrioritizedOnceWhenNoIntegratedEcm()
        {
            var ecmCap = new Capability { DefensiveEcm = true };
            var empty = default(Capability);
            var target = default(TargetProfile);
            var noEcmCarrier = new AirframeKinematics { Known = true, MaxSpeed = 150f, HasIntegratedEcm = false };
            var hasEcmCarrier = new AirframeKinematics { Known = true, MaxSpeed = 450f, HasIntegratedEcm = true };

            float scoreFirst = LoadoutEvaluator.ScoreMount(default, in ecmCap, MissionType.Strike, StrikeKind.AntiArmor, in target, in noEcmCarrier, in empty, LoadoutArchetype.PrecisionCas);
            Assert.True(scoreFirst >= 25f);

            // Second ECM pod should not waste another pylon.
            var alreadyHasEcm = new Capability { DefensiveEcm = true };
            float scoreSecond = LoadoutEvaluator.ScoreMount(default, in ecmCap, MissionType.Strike, StrikeKind.AntiArmor, in target, in noEcmCarrier, in alreadyHasEcm, LoadoutArchetype.PrecisionCas);
            Assert.Equal(0f, scoreSecond);

            // Airframe with integrated ECM does not mount an external ECM pod.
            float scoreIntegrated = LoadoutEvaluator.ScoreMount(default, in ecmCap, MissionType.Strike, StrikeKind.AntiArmor, in target, in hasEcmCarrier, in empty, LoadoutArchetype.PrecisionCas);
            Assert.Equal(0f, scoreIntegrated);
        }

        [Fact]
        public void StrikeSelfDefenceAaReservationOutscoresAgOnDesignatedPylon()
        {
            var irFacts = new WeaponFacts { AntiAir = 1f, IsIr = true, MaxRange = 8000f, MinRange = 300f, Rounds = 2 };
            var irCap = default(Capability);
            irCap.Add(in irFacts);

            var agFacts = new WeaponFacts { AntiSurface = 1f, HasMotor = true, MaxRange = 8000f, Rounds = 4, PierceDamage = 500f };
            var agCap = default(Capability);
            agCap.Add(in agFacts);

            var current = new Capability { AgStores = 8 };
            var target = default(TargetProfile);
            var carrier = new AirframeKinematics { Known = true, MaxSpeed = 380f, HasIntegratedEcm = true };

            float irReserved = LoadoutEvaluator.ScoreMount(in irFacts, in irCap, MissionType.Strike, StrikeKind.AntiArmor, in target, in carrier, in current, LoadoutArchetype.PrecisionCas, true, reserveSelfDefAa: true);
            float agNormal = LoadoutEvaluator.ScoreMount(in agFacts, in agCap, MissionType.Strike, StrikeKind.AntiArmor, in target, in carrier, in current, LoadoutArchetype.PrecisionCas, true, reserveSelfDefAa: true);
            Assert.True(irReserved > agNormal, "Designated Strike self-defence pylon should prefer IR A-A over A-G when AaStores == 0.");
        }

        [Fact]
        public void ZeroPenaltyInternalGunAlwaysScoresPositiveAcrossRolesWhileExternalGunpodRemainsGated()
        {
            var internalGun = new WeaponFacts { Gun = true, IsExternalGunpod = false, AntiAir = 0.8f, AntiSurface = 0.6f, MaxRange = 2000f, Rounds = 300 };
            var internalCap = default(Capability);
            internalCap.Add(in internalGun);

            var externalPod = internalGun;
            externalPod.IsExternalGunpod = true;
            var externalCap = default(Capability);
            externalCap.Add(in externalPod);

            var fastJet = new AirframeKinematics { Known = true, MaxSpeed = 480f, HasInternalGun = true, HasIntegratedEcm = true };
            var target = new TargetProfile { RadarSamCount = 1, MaxRadarSamRange = 15000f };
            var current = default(Capability);

            Assert.True(LoadoutEvaluator.ScoreMount(in internalGun, in internalCap, MissionType.Cap, StrikeKind.General, in target, in fastJet, in current, LoadoutArchetype.Balanced) > 0f);
            Assert.True(LoadoutEvaluator.ScoreMount(in internalGun, in internalCap, MissionType.Strike, StrikeKind.Standoff, in target, in fastJet, in current, LoadoutArchetype.StandoffCruise) > 0f);
            Assert.True(LoadoutEvaluator.ScoreMount(in internalGun, in internalCap, MissionType.Strike, StrikeKind.Fortified, in target, in fastJet, in current, LoadoutArchetype.Stratobomb) > 0f);
            Assert.True(LoadoutEvaluator.ScoreMount(in internalGun, in internalCap, MissionType.Soj, StrikeKind.General, in target, in fastJet, in current, LoadoutArchetype.Balanced) > 0f);

            // External gunpod on fast jet CAP / Standoff remains 0.
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(in externalPod, in externalCap, MissionType.Cap, StrikeKind.General, in target, in fastJet, in current, LoadoutArchetype.Balanced));
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(in externalPod, in externalCap, MissionType.Strike, StrikeKind.Standoff, in target, in fastJet, in current, LoadoutArchetype.StandoffCruise));
        }

        [Fact]
        public void IsReconUtilityMissileNeverFiltersAirToAirOrAradMissilesWithZeroWeaponInfoDamage()
        {
            // A-A missiles (Scythe, Scimitar, IRM-S2) have WeaponInfo.blastDamage == 0 in vanilla -> must NOT be ignored.
            Assert.False(Capability.IsReconUtilityMissile(
                isMissile: true, isNuclear: false, isJammer: false, isEnergy: false,
                antiAir: 1f, weaponInfoDamage: 0f,
                hasPrefabMissile: true, prefabYield: 0f, prefabPierce: 0f,
                weaponName: "AAM-29 Scythe"));

            // ARAD-116 / ARAD-45 have WeaponInfo.blastDamage == 0, real yield on Missile prefab -> must NOT be ignored.
            Assert.False(Capability.IsReconUtilityMissile(
                isMissile: true, isNuclear: false, isJammer: false, isEnergy: false,
                antiAir: 0f, weaponInfoDamage: 0f,
                hasPrefabMissile: true, prefabYield: 50f, prefabPierce: 0f,
                weaponName: "ARAD-116"));

            // Unknown prefab (fail-open) -> must NOT be ignored.
            Assert.False(Capability.IsReconUtilityMissile(
                isMissile: true, isNuclear: false, isJammer: false, isEnergy: false,
                antiAir: 0f, weaponInfoDamage: 0f,
                hasPrefabMissile: false, prefabYield: 0f, prefabPierce: 0f,
                weaponName: "ARAD-45"));

            // Eyeball Mk.II: 0 kg TNT prefab warhead -> ignored.
            Assert.True(Capability.IsReconUtilityMissile(
                isMissile: true, isNuclear: false, isJammer: false, isEnergy: false,
                antiAir: 0f, weaponInfoDamage: 0f,
                hasPrefabMissile: true, prefabYield: 0f, prefabPierce: 0f,
                weaponName: "AGM_scanner1"));

            // Eyeball Mk.II by name even without prefab -> ignored.
            Assert.True(Capability.IsReconUtilityMissile(
                isMissile: true, isNuclear: false, isJammer: false, isEnergy: false,
                antiAir: 0f, weaponInfoDamage: 0f,
                hasPrefabMissile: false, prefabYield: 0f, prefabPierce: 0f,
                weaponName: "Eyeball Mk.II"));
        }

        /// <summary>Tracker #67: with the real minCharge (2000 kJ) the Mercator still takes its laser, because its power module holds 5000 kJ.</summary>
        [Fact]
        public void MercatorLaser_CountsTheRealCapacityOfAnAvailablePowerModule()
        {
            var c75 = new AirframeKinematics { Known = true, MaxSpeed = 240f, HasIntegratedEcm = true, BaseMaxChargeKj = 400f };
            var laser = new WeaponFacts { PointDefense = true, Rounds = 1, LaserPowerKw = 1100f, LaserMinChargeKj = 2000f };
            var cap = default(Capability);
            cap.Add(in laser);
            var target = default(TargetProfile);
            var empty = default(Capability);

            float Score(MissionType role, float moduleKj) => LoadoutEvaluator.ScoreMount(in laser, in cap, role, StrikeKind.General,
                in target, in c75, in empty, LoadoutArchetype.Balanced, laserAvailable: true, capacitorAvailable: true, capacitorKj: moduleKj);

            Assert.True(Score(MissionType.Awacs, 5000f) >= 12f);
            Assert.True(Score(MissionType.Strike, 5000f) >= 10f);
            Assert.True(Score(MissionType.Awacs, 500f) < 1f);
        }

        [Fact]
        public void CapacitorAndLaser_CombinedScoringRewardsSynergyAndGatesUnpoweredLaser()
        {
            var c75 = new AirframeKinematics
            {
                Known = true,
                MaxSpeed = 240f,
                HasIntegratedEcm = true,
                BaseMaxChargeKj = 300f,
            };
            var target = new TargetProfile { RadarSamCount = 1, MaxRadarSamRange = 20000f };
            var capPod = new Capability { DefensiveEcm = true, DefensiveEcmCount = 1, ExtraCapacitanceKj = 600f };
            var empty = default(Capability);

            // Even with integrated ECM, capacitor pod scores strongly when a laser is available on the airframe.
            float capScoreWithLaser = LoadoutEvaluator.ScoreMount(default, in capPod, MissionType.Awacs, StrikeKind.General,
                in target, in c75, in empty, LoadoutArchetype.Balanced, kinematicsEnabled: true, reserveSelfDefAa: false,
                laserAvailable: true, capacitorAvailable: true);
            float capScoreNoDemand = LoadoutEvaluator.ScoreMount(default, in capPod, MissionType.Strike, StrikeKind.General,
                in target, in c75, in empty, LoadoutArchetype.Balanced, kinematicsEnabled: true, reserveSelfDefAa: false,
                laserAvailable: false, capacitorAvailable: true);
            Assert.True(capScoreWithLaser >= 30f);
            Assert.Equal(0f, capScoreNoDemand);

            // High-power laser (minCharge 500 kJ) on 300 kJ base supply is penalized without a capacitor, boosted with one.
            var laserFacts = new WeaponFacts { PointDefense = true, Rounds = 1, LaserPowerKw = 1100f, LaserMinChargeKj = 500f };
            var laserCap = default(Capability);
            laserCap.Add(in laserFacts);
            float unpowered = LoadoutEvaluator.ScoreMount(in laserFacts, in laserCap, MissionType.Awacs, StrikeKind.General,
                in target, in c75, in empty, LoadoutArchetype.Balanced, kinematicsEnabled: true, reserveSelfDefAa: false,
                laserAvailable: true, capacitorAvailable: false);
            float powered = LoadoutEvaluator.ScoreMount(in laserFacts, in laserCap, MissionType.Awacs, StrikeKind.General,
                in target, in c75, in capPod, LoadoutArchetype.Balanced, kinematicsEnabled: true, reserveSelfDefAa: false,
                laserAvailable: true, capacitorAvailable: true);
            Assert.True(unpowered < 1f);
            Assert.True(powered >= 12f);

            // AWACS Fit rewards Radome + Laser + Capacitor over Radome-only.
            var awacsBasic = new Capability { Radome = true };
            var awacsLaserCap = new Capability { Radome = true, DefensiveEcm = true, ExtraCapacitanceKj = 600f };
            awacsLaserCap.Add(in laserFacts);
            Assert.True(awacsLaserCap.Fit(MissionType.Awacs, 0f, StrikeKind.General, in target, in c75)
                > awacsBasic.Fit(MissionType.Awacs, 0f, StrikeKind.General, in target, in c75));
        }

        [Fact]
        public void ChicaneFlakChaingun_OutscoresStandardAmmoInContestedAirspace()
        {
            var chicane = new AirframeKinematics { Known = true, IsHelo = true, MaxSpeed = 100f, HasInternalGun = true };
            var contested = new TargetProfile { RadarSamCount = 1, MaxRadarSamRange = 15000f };
            var standardGun = new WeaponFacts { Gun = true, Rounds = 600, MaxRange = 3000f, AntiSurface = 0.6f, AntiAir = 0.4f };
            var flakGun = new WeaponFacts { Gun = true, Rounds = 600, MaxRange = 3000f, AntiSurface = 0.3f, AntiAir = 0.7f, Flak = true };
            var stdCap = default(Capability); stdCap.Add(in standardGun);
            var flakCap = default(Capability); flakCap.Add(in flakGun);
            var empty = default(Capability);

            float sStd = LoadoutEvaluator.ScoreMount(in standardGun, in stdCap, MissionType.Strike, StrikeKind.AntiArmor,
                in contested, in chicane, in empty, LoadoutArchetype.PrecisionCas);
            float sFlak = LoadoutEvaluator.ScoreMount(in flakGun, in flakCap, MissionType.Strike, StrikeKind.AntiArmor,
                in contested, in chicane, in empty, LoadoutArchetype.PrecisionCas);
            Assert.True(sFlak > sStd, $"Expected flak ({sFlak}) > standard ({sStd}) in contested airspace");
        }

        [Fact]
        public void CombatHelo_HardRangeCapBlocksDistantRearAirbaseSpawns()
        {
            var agm = new WeaponFacts { AntiSurface = 0.9f, MaxRange = 8000f, Rounds = 8, HasMotor = true };
            var cap = default(Capability); cap.Add(in agm);
            var heloKin = new AirframeKinematics { Known = true, IsHelo = true, MaxSpeed = 95f, CleanRcs = 0.02f };
            var demands = new[]
            {
                new SortieDemand { RequestId = 1, Role = MissionType.Strike, Count = 1, Target = new Nucleus.Pure.Risk.XZ(0, 0), Contested = true },
            };
            var farHelo = new[]
            {
                new SortieOption { Type = 1, Loadout = 1, Airbase = 1, AirbasePos = new Nucleus.Pure.Risk.XZ(55000, 0), Cap = cap, CleanRcs = 0.02f, Kinematics = heloKin },
            };
            var nearHelo = new[]
            {
                new SortieOption { Type = 1, Loadout = 1, Airbase = 2, AirbasePos = new Nucleus.Pure.Risk.XZ(12000, 0), Cap = cap, CleanRcs = 0.02f, Kinematics = heloKin },
            };

            Assert.False(SortieChoice.Choose(demands, farHelo, 50000f, out _, out _, out _, out _, maxCombatHeloRange: 30000f));
            Assert.True(SortieChoice.Choose(demands, nearHelo, 50000f, out _, out _, out _, out _, maxCombatHeloRange: 30000f));
        }
    }
}
