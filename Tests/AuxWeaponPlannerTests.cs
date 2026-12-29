using System;
using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class AuxWeaponPlannerTests
    {
        [Fact]
        public void PickJamTargets_PrioritizesSarhLauncherOverActiveArhAndRadar_AndNeverJamsHoj()
        {
            var candidates = new List<JamCandidate>
            {
                new JamCandidate { Id = 10, Kind = JamCandidateKind.EnemyRadar, Range = 20000f, HomeOnJam = false },
                new JamCandidate { Id = 20, Kind = JamCandidateKind.OwnActiveArh, Range = 12000f, HomeOnJam = true }, // HoJ Scimitar: forbidden!
                new JamCandidate { Id = 30, Kind = JamCandidateKind.OwnActiveArh, Range = 14000f, HomeOnJam = false },
                new JamCandidate { Id = 40, Kind = JamCandidateKind.OwnSarhLauncher, Range = 30000f, HomeOnJam = false },
                new JamCandidate { Id = 50, Kind = JamCandidateKind.AllyMissile, Range = 18000f, HomeOnJam = false },
            };
            var picked = new uint[2];
            int count = AuxWeaponPlanner.PickJamTargets(candidates, 2, 50000f, picked);

            Assert.Equal(2, count);
            Assert.Equal(40u, picked[0]); // OwnSarhLauncher first
            Assert.Equal(30u, picked[1]); // OwnActiveArh (non-HoJ) second; HoJ #20 skipped
        }

        [Fact]
        public void PowerHysteresis_EnforcesRechargeAndEmergencyOverride()
        {
            Assert.False(AuxWeaponPlanner.JammerPowerAllowed(0.30f, wasActive: false, emergency: false));
            Assert.True(AuxWeaponPlanner.JammerPowerAllowed(0.30f, wasActive: true, emergency: false));
            Assert.True(AuxWeaponPlanner.JammerPowerAllowed(0.16f, wasActive: false, emergency: true));
            Assert.False(AuxWeaponPlanner.JammerPowerAllowed(0.05f, wasActive: true, emergency: true));

            Assert.False(AuxWeaponPlanner.LaserPowerAllowed(0.45f, wasActive: false, emergency: false));
            Assert.True(AuxWeaponPlanner.LaserPowerAllowed(0.45f, wasActive: true, emergency: false));
            Assert.True(AuxWeaponPlanner.LaserPowerAllowed(0.22f, wasActive: false, emergency: true));
            Assert.False(AuxWeaponPlanner.LaserPowerAllowed(0.10f, wasActive: true, emergency: true));
        }

        [Fact]
        public void JamPods_StepDownWithTheChargeAndBackWithHysteresis()
        {
            Assert.Equal(4, AuxWeaponPlanner.JamPodsAllowed(0.61f, 4, 4, false));
            Assert.Equal(2, AuxWeaponPlanner.JamPodsAllowed(0.59f, 4, 4, false));
            Assert.Equal(2, AuxWeaponPlanner.JamPodsAllowed(0.79f, 4, 2, false));
            Assert.Equal(4, AuxWeaponPlanner.JamPodsAllowed(0.80f, 4, 2, false));
            Assert.Equal(1, AuxWeaponPlanner.JamPodsAllowed(0.49f, 4, 2, false));
            Assert.Equal(1, AuxWeaponPlanner.JamPodsAllowed(0.61f, 4, 1, false));
            Assert.Equal(2, AuxWeaponPlanner.JamPodsAllowed(0.62f, 4, 1, false));
            Assert.Equal(2, AuxWeaponPlanner.JamPodsAllowed(0.55f, 4, 0, false));
            Assert.Equal(1, AuxWeaponPlanner.JamPodsAllowed(0.55f, 2, 1, false));
            Assert.Equal(4, AuxWeaponPlanner.JamPodsAllowed(0.20f, 4, 1, emergency: true));
            Assert.Equal(4, AuxWeaponPlanner.JamPodsAllowed(float.NaN, 4, 1, false));
            Assert.Equal(1, AuxWeaponPlanner.JamPodsAllowed(0.10f, 1, 1, false));
        }

        [Fact]
        public void ChargePower_HasHysteresisAndNeedsAKnownCharge()
        {
            Assert.False(AuxWeaponPlanner.WantsChargePower(0.90f, was: false));
            Assert.True(AuxWeaponPlanner.WantsChargePower(0.84f, was: false));
            Assert.True(AuxWeaponPlanner.WantsChargePower(0.90f, was: true));
            Assert.False(AuxWeaponPlanner.WantsChargePower(0.97f, was: true));
            Assert.False(AuxWeaponPlanner.WantsChargePower(float.NaN, was: true));
        }

        [Theory]
        [InlineData(1f, false, 0.27f, 0.31f)] // logged: 0.289 with four pods at full throttle
        [InlineData(1f, true, 0.45f, 1f)]
        [InlineData(0.74f, true, 0.45f, 1f)]
        public void MedusaCapacitor_KeepsAReserveWhileJamming(float throttle, bool saver, float low, float high)
        {
            // Prefab EW1: 1070 + 100 kJ, 2 engines x 0.004 kW/RPM, 1000-3000 RPM, pods 13 kW, radar 5 kW.
            float gen = 2f * 0.004f * (1000f + 2000f * throttle);
            float kj = 1170f;
            float min = 1f;
            int pods = 4;
            const float dt = 0.25f;
            for (float t = 0f; t < 900f; t += dt)
            {
                float charge = kj / 1170f;
                if (saver)
                {
                    pods = AuxWeaponPlanner.JamPodsAllowed(charge, 4, pods, false);
                }
                float u = System.Math.Min(1f, kj / 1070f / 0.7f);
                float supply = u * u * (3f - 2f * u);
                kj = System.Math.Min(1170f, kj + (gen - (13f * pods + 5f) * supply) * dt);
                min = System.Math.Min(min, kj / 1170f);
            }
            Assert.InRange(min, low, high);
        }

        [Fact]
        public void PickLaserTarget_PrefersOwnIncomingMissileInsideCone()
        {
            var candidates = new List<LaserCandidate>
            {
                new LaserCandidate { Id = 1, Range = 3000f, OffNoseDeg = 45f, TargetingMe = true },  // outside 30 deg cone
                new LaserCandidate { Id = 2, Range = 4000f, OffNoseDeg = 10f, TargetingMe = false }, // ally missile
                new LaserCandidate { Id = 3, Range = 6000f, OffNoseDeg = 15f, TargetingMe = true },  // own missile inside cone
            };
            uint best = AuxWeaponPlanner.PickLaserTarget(candidates, AuxWeaponPlanner.DefaultLaserRange, AuxWeaponPlanner.DefaultLaserConeDeg);
            Assert.Equal(3u, best);
        }

        [Fact]
        public void MountScore_PreservesGunAndPointDefenseLaser_AndMixesInterceptLoadout()
        {
            var gunMount = default(Capability);
            gunMount.GunRange = 1800f;
            Assert.True(SortieChoice.MountScore(in gunMount, MissionType.Intercept) > 0f);
            Assert.True(SortieChoice.MountScore(in gunMount, MissionType.Cap) > 0f);
            Assert.True(SortieChoice.MountScore(in gunMount, MissionType.Strike) > 0f);

            var laserMount = default(Capability);
            laserMount.PointDefense = true;
            Assert.True(SortieChoice.MountScore(in laserMount, MissionType.Awacs) > 0f);
            Assert.True(SortieChoice.MountScore(in laserMount, MissionType.Sead) > 0f);

            // Intercept with 0 missiles prefers LongAa (Scimitar), then after 4 LongAa switches to MedAa (Scythe).
            var scimitar = new Capability { AaStores = 2, AaRange = 100000f, LongAaStores = 2, LongAaRange = 100000f };
            var scythe = new Capability { AaStores = 4, AaRange = 35000f, MedAaStores = 4, MedAaRange = 35000f };
            var empty = default(Capability);
            var alreadyLong = new Capability { AaStores = 4, AaRange = 100000f, LongAaStores = 4, LongAaRange = 100000f };

            Assert.True(SortieChoice.MountScore(in scimitar, MissionType.Intercept, StrikeKind.General, in empty)
                > SortieChoice.MountScore(in scythe, MissionType.Intercept, StrikeKind.General, in empty));
            Assert.True(SortieChoice.MountScore(in scythe, MissionType.Intercept, StrikeKind.General, in alreadyLong)
                > SortieChoice.MountScore(in scimitar, MissionType.Intercept, StrikeKind.General, in alreadyLong));
        }

        [Fact]
        public void SortieChoice_FleetVarietyPenaltyAndStochasticDiversity_BreakSingleAirframeMonopoly()
        {
            var demands = new List<SortieDemand>
            {
                new SortieDemand { RequestId = 1, Role = MissionType.Cap, Count = 1, Target = new XZ(20000, 0), Priority = 50f },
            };
            var fighterCap = new Capability { AaStores = 8, AaRange = 35000f, MedAaStores = 6, MedAaRange = 35000f, IrAaStores = 2, IrAaRange = 15000f };
            var revoker = new SortieOption { Type = 0, Loadout = 0, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = fighterCap, ActiveSameType = 3 };
            var vortex = new SortieOption { Type = 1, Loadout = 1, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = fighterCap, ActiveSameType = 0 };
            var options = new List<SortieOption> { revoker, vortex };

            // With 3 active Revokers and 0 active Vortex, Vortex wins even deterministically.
            Assert.True(SortieChoice.Choose(demands, options, 50000f, out _, out int chosen, out _));
            Assert.Equal(1, chosen);

            // With equal scores, diversityRoll samples across both options.
            revoker.ActiveSameType = 0;
            options[0] = revoker;
            Assert.True(SortieChoice.Choose(demands, options, 50000f, out _, out int cLow, out _, diversityRoll: 0.1));
            Assert.True(SortieChoice.Choose(demands, options, 50000f, out _, out int cHigh, out _, diversityRoll: 0.9));
            Assert.NotEqual(cLow, cHigh);
        }

        [Fact]
        public void WeaponChoice_RejectsScimitarCloseBeamGeometry()
        {
            var scimitar = new AaWeaponSpec
            {
                StationIndex = 0,
                Seeker = AaSeekerKind.Arh,
                MinRange = 4000f,
                MaxRange = 100000f,
                MaxSpeed = 1200f,
                BoresightDeg = 30f,
                HomeOnJam = true,
                Ammo = 4,
                Ready = true,
            };
            var inp = new WeaponSelectionInput
            {
                Range = 9500f,
                Closure = 50f,
                Ata = 10f,
                HisAta = 90f, // beaming
                InWvr = false,
                OwnTrack = true,
                FactionTrack = true,
                Skill = 1f,
            };
            Assert.True(WeaponChoice.IsBadLaunchGeometry(in scimitar, in inp, 45000f));
        }

        private static AaWeaponSpec Missile(AaSeekerKind seeker, float minRange, float maxRange, int ammo = 4) => new AaWeaponSpec
        {
            Seeker = seeker, MinRange = minRange, MaxRange = maxRange, MaxSpeed = 1200f, BoresightDeg = 45f, Ammo = ammo, Ready = true,
        };

        private static WeaponPick BeamShot(float range, bool scythe, int irLeft, bool targetIsMissile = false)
        {
            AaWeaponSpec radar = scythe ? Missile(AaSeekerKind.Arh, 1500f, 35000f) : Missile(AaSeekerKind.Arh, 4000f, 100000f);
            // The IR missile is out of range here: only its being aboard counts.
            var specs = new[] { radar, Missile(AaSeekerKind.Ir, 100f, 1500f, irLeft) };
            float ata = scythe ? 35f : 10f; // close and far off the nose: bad geometry for the Scythe
            var inp = new WeaponSelectionInput
            {
                InWvr = scythe, Range = range, Closure = 50f, Ata = ata, HisAta = 90f, OwnTrack = true, FactionTrack = true, Skill = 3.5f,
                NoIrLeft = irLeft == 0, TargetIsMissile = targetIsMissile, UseShotPk = true, PkThresholdScale = 10f, // a bar no beam shot reaches
                PkInput = new ShotPkInput { Range = range, Closure = 50f, Ata = ata, HisAta = 90f, Skill = 3.5f, TargetSpeed = 250f, TargetRcs = 0.01f, TargetAlt = 60f, TargetRadarAlt = 60f, OwnAlt = 2000f },
            };
            return WeaponChoice.Pick(specs, 2, in inp);
        }

        /// <summary>NI2: FS-20EX #223 (20261228_154947) with 12 Scimitars and no IR missile held fire on a beaming target at 6.7-7.8 km.</summary>
        [Theory]
        [InlineData(7200f, false, 0, true)]
        [InlineData(5000f, false, 0, true)]
        [InlineData(4900f, false, 0, false)]
        [InlineData(15100f, false, 0, false)]
        [InlineData(7200f, false, 2, false)] // an IR missile is left: the usual bar
        [InlineData(2000f, true, 0, true)]
        [InlineData(1900f, true, 0, false)]
        [InlineData(15100f, true, 0, false)]
        [InlineData(2010f, true, 2, false)]
        public void Pick_WithoutIrMissiles_RadarShotsAreNotHeldForGeometryOrPk(float range, bool scythe, int irLeft, bool free)
        {
            WeaponPick pick = BeamShot(range, scythe, irLeft);
            Assert.True(pick.Found);
            Assert.Equal(0, pick.SpecIndex);
            Assert.Equal(free, !pick.BadGeometry && !pick.LowPk);
        }

        [Fact]
        public void Pick_WithoutIrMissiles_MissileTargetsKeepTheUsualBar()
        {
            Assert.True(BeamShot(7200f, false, 0, targetIsMissile: true).LowPk);
        }

        [Fact]
        public void LaserPowerAllowed_EnforcesMinChargeKjAndAircraftReserve()
        {
            // Below Laser.minCharge (kJ) -> blocked even if normalized charge looks okay.
            Assert.False(AuxWeaponPlanner.LaserPowerAllowed(0.80f, false, true, chargeKj: 200f, minChargeKj: 250f));
            Assert.True(AuxWeaponPlanner.LaserPowerAllowed(0.80f, false, false, chargeKj: 400f, minChargeKj: 250f));

            // Non-missile targets require high capacitor reserve (>= 70% start, >= 55% sustain).
            Assert.False(AuxWeaponPlanner.LaserPowerAllowed(0.60f, false, false, chargeKj: 600f, minChargeKj: 200f, nonMissileOnly: true));
            Assert.True(AuxWeaponPlanner.LaserPowerAllowed(0.75f, false, false, chargeKj: 750f, minChargeKj: 200f, nonMissileOnly: true));

            // Non-emergency offensive jamming yields to active missile-defense laser.
            Assert.True(AuxWeaponPlanner.JammerYieldsToLaser(laserActive: true, laserOnMissile: true, jamEmergency: false));
            Assert.False(AuxWeaponPlanner.JammerYieldsToLaser(laserActive: true, laserOnMissile: true, jamEmergency: true));
            Assert.False(AuxWeaponPlanner.JammerYieldsToLaser(laserActive: true, laserOnMissile: false, jamEmergency: false));
        }

        [Fact]
        public void PickLaserTarget_PrioritizesMissilesOverCloseAircraft()
        {
            var list = new List<LaserCandidate>
            {
                new LaserCandidate { Id = 10, Range = 2000f, OffNoseDeg = 5f, TargetingMe = false, IsNonMissile = true },
                new LaserCandidate { Id = 20, Range = 6500f, OffNoseDeg = 10f, TargetingMe = false, IsNonMissile = false },
                new LaserCandidate { Id = 30, Range = 9000f, OffNoseDeg = 15f, TargetingMe = true, IsNonMissile = false },
            };
            Assert.Equal(30u, AuxWeaponPlanner.PickLaserTarget(list, 15000f, 180f));

            list.RemoveAt(2);
            Assert.Equal(20u, AuxWeaponPlanner.PickLaserTarget(list, 15000f, 180f));

            list.RemoveAt(1);
            Assert.Equal(10u, AuxWeaponPlanner.PickLaserTarget(list, 15000f, 180f));
        }

        [Fact]
        public void LaserPowerAllowed_RespectsAlliedMissileReserveThreshold()
        {
            // Allied/distant missile pauses below 0.40 and requires 0.50 to start.
            Assert.False(AuxWeaponPlanner.LaserPowerAllowed(0.45f, wasActive: false, emergency: false, chargeKj: 900f, minChargeKj: 200f, nonMissileOnly: false, alliedOnly: true));
            Assert.True(AuxWeaponPlanner.LaserPowerAllowed(0.52f, wasActive: false, emergency: false, chargeKj: 1040f, minChargeKj: 200f, nonMissileOnly: false, alliedOnly: true));
            Assert.True(AuxWeaponPlanner.LaserPowerAllowed(0.42f, wasActive: true, emergency: false, chargeKj: 840f, minChargeKj: 200f, nonMissileOnly: false, alliedOnly: true));
            Assert.False(AuxWeaponPlanner.LaserPowerAllowed(0.38f, wasActive: true, emergency: false, chargeKj: 760f, minChargeKj: 200f, nonMissileOnly: false, alliedOnly: true));

            // Own missile still allowed at 0.38 when active.
            Assert.True(AuxWeaponPlanner.LaserPowerAllowed(0.38f, wasActive: true, emergency: false, chargeKj: 760f, minChargeKj: 200f, nonMissileOnly: false, alliedOnly: false));
        }

        /// <summary>Tracker #77: the Mercator's turret laser fires down to 30 % and starts again at 40 %.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void LaserPowerAllowed_TurretLaserFiresDownToThirtyPercent(bool alliedOnly)
        {
            bool Allowed(float charge, bool wasActive, float turretMin) => AuxWeaponPlanner.LaserPowerAllowed(charge, wasActive, emergency: false,
                chargeKj: charge * 10400f, minChargeKj: 2000f, nonMissileOnly: false, alliedOnly: alliedOnly, turretMinCharge: turretMin);

            Assert.True(Allowed(0.31f, true, AuxWeaponPlanner.DefaultLaserTurretMinCharge));
            Assert.False(Allowed(0.29f, true, AuxWeaponPlanner.DefaultLaserTurretMinCharge));
            Assert.False(Allowed(0.39f, false, AuxWeaponPlanner.DefaultLaserTurretMinCharge));
            Assert.True(Allowed(0.41f, false, AuxWeaponPlanner.DefaultLaserTurretMinCharge));

            // A nose laser (Medusa) keeps its own limits.
            Assert.False(Allowed(0.34f, true, float.NaN));
            Assert.False(Allowed(0.49f, false, float.NaN));
            Assert.True(Allowed(0.50f, false, float.NaN));
        }

        [Fact]
        public void LaserPowerAllowed_TurretLimitLeavesEmergenciesAircraftAndMinChargeAlone()
        {
            const float Turret = AuxWeaponPlanner.DefaultLaserTurretMinCharge;
            Assert.True(AuxWeaponPlanner.LaserPowerAllowed(0.21f, false, emergency: true, 5000f, 2000f, turretMinCharge: Turret));
            Assert.False(AuxWeaponPlanner.LaserPowerAllowed(0.54f, true, emergency: false, 5000f, 2000f, nonMissileOnly: true, turretMinCharge: Turret));
            Assert.False(AuxWeaponPlanner.LaserPowerAllowed(0.60f, true, emergency: false, 2000f, 2000f, turretMinCharge: Turret));
        }

        /// <summary>Tracker #67: a turret that cannot get on its target gives it up after 8 s, also when it touches the target for moments.</summary>
        [Fact]
        public void LaserAim_TimesOutAfterEightSecondsWithoutSteadyAim()
        {
            float Run(float seconds, Func<int, bool> onTarget)
            {
                float t = 0f;
                for (int i = 0; i < (int)(seconds * 50f); i++)
                {
                    t = AuxWeaponPlanner.LaserAimlessSeconds(t, onTarget(i), 0.02f);
                }
                return t;
            }

            Assert.False(AuxWeaponPlanner.LaserAimTimedOut(Run(7.5f, i => false)));
            Assert.True(AuxWeaponPlanner.LaserAimTimedOut(Run(8.5f, i => false)));
            // On target every tenth frame only.
            Assert.True(AuxWeaponPlanner.LaserAimTimedOut(Run(20f, i => i % 10 == 0)));
            // Slews for 6 s, then burns: no timeout, and the time is worked off.
            Assert.Equal(0f, Run(12f, i => i >= 300));
            // On target half of the time is good enough.
            Assert.False(AuxWeaponPlanner.LaserAimTimedOut(Run(60f, i => i % 2 == 0)));
        }

        [Fact]
        public void EvaluateLaserIntercept_HandlesTurretAndGimbalNoseTurnTime()
        {
            // Turret laser (Mercator 1.1 MW): holds course & intercepts inside range with charge & TTI above last-ditch.
            Assert.Equal(LaserInterceptDecision.HoldAndIntercept,
                DefeatPlanner.EvaluateLaserIntercept(
                    hasReadyLaser: true, isTurret: true, laserMaxRange: 18000f, laserMaxConeDeg: 90f, laserPowerKw: 1100f,
                    missileDist: 12000f, missileOffNoseDeg: 60f, tti: 14f, lastDitchSec: 2.5f,
                    incomingCount: 2, ownSpeed: 220f, sustainedG: 3f,
                    charge: 0.65f, chargeKj: 1300f, laserMinChargeKj: 200f, aimSeconds: 4.7f));
            // Behind the 90 deg cone: about 9 s of turn, then aim, burn and the last-ditch margin.
            Assert.Equal(LaserInterceptDecision.Evade,
                DefeatPlanner.EvaluateLaserIntercept(
                    hasReadyLaser: true, isTurret: true, laserMaxRange: 18000f, laserMaxConeDeg: 90f, laserPowerKw: 1100f,
                    missileDist: 12000f, missileOffNoseDeg: 140f, tti: 14f, lastDitchSec: 2.5f,
                    incomingCount: 2, ownSpeed: 220f, sustainedG: 3f,
                    charge: 0.65f, chargeKj: 1300f, laserMinChargeKj: 200f, aimSeconds: 4.7f));
            Assert.Equal(LaserInterceptDecision.TurnToIntercept,
                DefeatPlanner.EvaluateLaserIntercept(
                    hasReadyLaser: true, isTurret: true, laserMaxRange: 18000f, laserMaxConeDeg: 90f, laserPowerKw: 1100f,
                    missileDist: 12000f, missileOffNoseDeg: 140f, tti: 22f, lastDitchSec: 2.5f,
                    incomingCount: 2, ownSpeed: 220f, sustainedG: 3f,
                    charge: 0.65f, chargeKj: 1300f, laserMinChargeKj: 200f, aimSeconds: 4.7f));
            Assert.Equal(LaserInterceptDecision.Evade,
                DefeatPlanner.EvaluateLaserIntercept(
                    hasReadyLaser: true, isTurret: true, laserMaxRange: 18000f, laserMaxConeDeg: 90f, laserPowerKw: 1100f,
                    missileDist: 12000f, missileOffNoseDeg: 170f, tti: 60f, lastDitchSec: 2.5f,
                    incomingCount: 2, ownSpeed: 220f, sustainedG: 3f,
                    charge: 0.65f, chargeKj: 1300f, laserMinChargeKj: 200f, aimSeconds: 4.7f));

            // Turret laser falls back to Evade when overwhelmed by > 3 missiles or low charge or imminent impact.
            Assert.Equal(LaserInterceptDecision.Evade,
                DefeatPlanner.EvaluateLaserIntercept(
                    true, true, 18000f, 90f, 1100f,
                    12000f, 90f, 14f, 2.5f, incomingCount: 4, 220f, 3f, 0.65f, 1300f, 200f));
            Assert.Equal(LaserInterceptDecision.Evade,
                DefeatPlanner.EvaluateLaserIntercept(
                    true, true, 18000f, 90f, 1100f,
                    2000f, 0f, 3.0f, 2.5f, incomingCount: 1, 220f, 3f, 0.65f, 1300f, 200f));
            Assert.Equal(LaserInterceptDecision.Evade,
                DefeatPlanner.EvaluateLaserIntercept(
                    true, true, 18000f, 90f, 1100f,
                    8000f, 0f, 10f, 2.5f, incomingCount: 1, 220f, 3f, 0.20f, 400f, 200f));

            // Gimbaled nose laser (Medusa 120 kW, 30° cone):
            // Already inside inner cone -> HoldAndIntercept.
            Assert.Equal(LaserInterceptDecision.HoldAndIntercept,
                DefeatPlanner.EvaluateLaserIntercept(
                    true, isTurret: false, 10000f, 30f, 120f,
                    7000f, missileOffNoseDeg: 15f, tti: 11f, lastDitchSec: 2.5f,
                    incomingCount: 1, ownSpeed: 240f, sustainedG: 5f,
                    charge: 0.70f, chargeKj: 700f, laserMinChargeKj: 100f));

            // 50° off-nose with ample TTI -> TurnToIntercept.
            Assert.Equal(LaserInterceptDecision.TurnToIntercept,
                DefeatPlanner.EvaluateLaserIntercept(
                    true, isTurret: false, 10000f, 30f, 120f,
                    8000f, missileOffNoseDeg: 50f, tti: 14f, lastDitchSec: 2.5f,
                    incomingCount: 1, ownSpeed: 240f, sustainedG: 5f,
                    charge: 0.70f, chargeKj: 700f, laserMinChargeKj: 100f));

            // 50° off-nose with short TTI (not enough time to turn + burn + last-ditch) -> Evade.
            Assert.Equal(LaserInterceptDecision.Evade,
                DefeatPlanner.EvaluateLaserIntercept(
                    true, isTurret: false, 10000f, 30f, 120f,
                    4000f, missileOffNoseDeg: 50f, tti: 5.5f, lastDitchSec: 2.5f,
                    incomingCount: 1, ownSpeed: 240f, sustainedG: 5f,
                    charge: 0.70f, chargeKj: 700f, laserMinChargeKj: 100f));

            // > 110° off-nose for nose laser -> Evade (never reverse 180° into a missile), however much time there is.
            Assert.Equal(LaserInterceptDecision.Evade,
                DefeatPlanner.EvaluateLaserIntercept(
                    true, isTurret: false, 10000f, 30f, 120f,
                    8000f, missileOffNoseDeg: 120f, tti: 40f, lastDitchSec: 2.5f,
                    incomingCount: 1, ownSpeed: 240f, sustainedG: 5f,
                    charge: 0.70f, chargeKj: 700f, laserMinChargeKj: 100f));
        }

        /// <summary>EW-25 Medusa: 15 km, 30° cone, 6 g limit (3.9 g sustained), skill 4.</summary>
        private static LaserInterceptDecision Medusa(float dist, float offNose, float tti, bool turning = false, int incoming = 1)
            => DefeatPlanner.EvaluateLaserIntercept(true, false, 15000f, 30f, 120f, dist, offNose, tti, 0.75f, incoming, 240f, 3.9f,
                0.8f, 850f, 50f, turning: turning);

        [Fact]
        public void EvaluateLaserIntercept_MedusaTurnsToMissileOnTheBeam()
        {
            // 90°: 66.6° of turn at 9.1°/s = 7.3 s, 1.6 s of burn, 2.5 s of margin = 11.4 s.
            Assert.Equal(LaserInterceptDecision.TurnToIntercept, Medusa(12000f, 90f, 12f));
            Assert.Equal(LaserInterceptDecision.Evade, Medusa(12000f, 90f, 10f));
            Assert.Equal(LaserInterceptDecision.Evade, Medusa(12000f, 90f, 12f, incoming: 3));
        }

        [Fact]
        public void EvaluateLaserIntercept_MissileMayComeIntoReachDuringTheTurn()
        {
            // Reach 13.8 km: 4 s of turn at 1.33 km/s bring the missile from 16 km inside it, 25 km not.
            Assert.Equal(LaserInterceptDecision.TurnToIntercept, Medusa(16000f, 60f, 12f));
            Assert.Equal(LaserInterceptDecision.Evade, Medusa(25000f, 60f, 18.75f));
            Assert.Equal(LaserInterceptDecision.Evade, Medusa(16000f, 0f, 12f));
        }

        [Fact]
        public void EvaluateLaserIntercept_TurnIsKeptOnceBegun()
        {
            Assert.Equal(LaserInterceptDecision.Evade, Medusa(11000f, 90f, 10.8f));
            Assert.Equal(LaserInterceptDecision.TurnToIntercept, Medusa(11000f, 90f, 10.8f, turning: true));
            Assert.Equal(LaserInterceptDecision.Evade, Medusa(11000f, 90f, 10f, turning: true));
            // In the cone the nose stays on the missile until it is too close.
            Assert.Equal(LaserInterceptDecision.HoldAndIntercept, Medusa(8000f, 10f, 6f));
            Assert.Equal(LaserInterceptDecision.TurnToIntercept, Medusa(8000f, 10f, 6f, turning: true));
            Assert.Equal(LaserInterceptDecision.Evade, Medusa(2500f, 10f, 2f, turning: true));
        }

        [Fact]
        public void HoldForPiledriver_NoseLaserKeepsDefendingAllies()
        {
            Assert.False(AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierAlly, 0.5f, false, isTurret: false));
            Assert.True(AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierAircraft, 1f, false, isTurret: false));
        }

        [Fact]
        public void PickLaserTargets_PrioritizesPiledriverOverCloserAlliedMissile()
        {
            var cands = new List<LaserCandidate>
            {
                new LaserCandidate { Id = 10, Range = 6000f, OffNoseDeg = 0f, TargetingMe = false, IsPiledriver = false, Effectiveness = 0.9f },
                new LaserCandidate { Id = 20, Range = 22000f, OffNoseDeg = 0f, TargetingMe = false, IsPiledriver = true, Effectiveness = 0.6f },
                new LaserCandidate { Id = 30, Range = 15000f, OffNoseDeg = 0f, TargetingMe = false, IsNonMissile = true, Effectiveness = 0.8f },
                new LaserCandidate { Id = 40, Range = 9000f, OffNoseDeg = 0f, TargetingMe = true, Urgent = true, Effectiveness = 0.9f },
                new LaserCandidate { Id = 50, Range = 8000f, OffNoseDeg = 0f, TargetingMe = true, Effectiveness = 0.9f },
            };

            uint[] picked = new uint[5];
            int count = AuxWeaponPlanner.PickLaserTargets(cands, 35000f, 180f, picked, 5);
            Assert.Equal(5, count);
            Assert.Equal(40u, picked[0]); // Tier 0: own missile about to hit
            Assert.Equal(20u, picked[1]); // Tier 1: Piledriver TBM even though farther than allied missile
            Assert.Equal(50u, picked[2]); // Tier 2: own missile with time left
            Assert.Equal(10u, picked[3]); // Tier 3: regular allied missile
            Assert.Equal(30u, picked[4]); // Tier 4: high-alt aircraft
        }

        private static uint[] PickAimed(params LaserCandidate[] cands)
        {
            var picked = new uint[cands.Length];
            Assert.Equal(cands.Length, AuxWeaponPlanner.PickLaserTargets(cands, 150000f, 90f, picked, cands.Length));
            return picked;
        }

        private static LaserCandidate Pile(uint id, float range, float aim, bool current = false)
            => new LaserCandidate { Id = id, Range = range, IsPiledriver = true, Effectiveness = 0.5f, AimSeconds = aim, Current = current };

        [Fact]
        public void PickLaserTargets_ShortestTurretTravelFirst()
            => Assert.Equal(new uint[] { 2, 3, 1 }, PickAimed(Pile(1, 90000f, 5f), Pile(2, 105000f, 0.4f), Pile(3, 100000f, 2f)));

        [Fact]
        public void PickLaserTargets_KeepsTheCurrentTarget()
        {
            Assert.Equal(new uint[] { 1, 2 }, PickAimed(Pile(2, 90000f, 0.1f), Pile(1, 105000f, 3f, current: true)));
            // A more important one still goes first.
            var own = new LaserCandidate { Id = 9, Range = 5000f, TargetingMe = true, Urgent = true, Effectiveness = 0.9f, AimSeconds = 6f };
            Assert.Equal(new uint[] { 9, 1 }, PickAimed(Pile(1, 105000f, 0f, current: true), own));
        }

        [Fact]
        public void PickLaserTargets_RangeDecidesForOwnMissilesAndNoseLasers()
        {
            var near = new LaserCandidate { Id = 1, Range = 5000f, TargetingMe = true, Urgent = true, AimSeconds = 5f };
            var far = new LaserCandidate { Id = 2, Range = 9000f, TargetingMe = true, Urgent = true, AimSeconds = 0.1f, Current = true };
            Assert.Equal(new uint[] { 1, 2 }, PickAimed(far, near));
            Assert.Equal(new uint[] { 1, 2 }, PickAimed(Pile(2, 9000f, 0f), Pile(1, 8000f, 0f)));
        }

        [Theory]
        [InlineData(8f, 14000f, true)]
        [InlineData(30f, 30000f, false)]
        [InlineData(float.NaN, 30000f, true)] // unknown
        [InlineData(float.PositiveInfinity, 30000f, false)] // not closing
        [InlineData(float.PositiveInfinity, 3000f, true)] // close anyway
        public void IsUrgent_ByTimeToImpactAndRange(float seconds, float range, bool expected)
            => Assert.Equal(expected, AuxWeaponPlanner.IsUrgent(seconds, range));

        [Theory]
        [InlineData(70000f, 0f, 1500f, true)] // in reach, even flying away
        [InlineData(150000f, 0f, -1500f, true)] // closing
        [InlineData(150000f, 0f, 1500f, false)] // receding
        [InlineData(150000f, 100000f, -1500f, false)] // passes 100 km aside
        [InlineData(240000f, 0f, -1500f, false)] // still 105 km away after the 90 s
        [InlineData(110000f, 0f, 20f, true)] // vertical boost, near
        [InlineData(150000f, 0f, -20f, false)] // vertical boost, far
        public void PiledriverExpected_FollowsTrackAndBoost(float dx, float dz, float vx, bool expected)
        {
            float range = (float)System.Math.Sqrt(dx * dx + dz * dz);
            Assert.Equal(expected, AuxWeaponPlanner.PiledriverExpected(dx, dz, vx, 0f, range, 80000f));
        }

        [Theory]
        [InlineData(35000f, 150000f, true, 150000f)] // Mercator: the full range of the weapon
        [InlineData(10000f, 15000f, false, 10000f)] // nose laser keeps its reach
        [InlineData(35000f, 0f, true, 35000f)] // weapon range unknown
        public void PiledriverReach_TurretUsesWeaponRange(float capped, float weapon, bool turret, float expected)
            => Assert.Equal(expected, AuxWeaponPlanner.PiledriverReach(capped, weapon, turret));

        [Theory]
        [InlineData(0.5f, 1)] // thin air
        [InlineData(0.10f, 0)] // dense air, below the floor
        public void PickLaserTargets_FarPiledriverOnlyInThinAir(float effectiveness, int expected)
        {
            var cands = new List<LaserCandidate>
            {
                new LaserCandidate { Id = 7, Range = 140000f, OffNoseDeg = 20f, IsPiledriver = true, Effectiveness = effectiveness },
            };
            float reach = AuxWeaponPlanner.PiledriverReach(35000f, 150000f, true);
            Assert.Equal(expected, AuxWeaponPlanner.PickLaserTargets(cands, reach, 90f, new uint[1], 1));
        }

        [Fact]
        public void HoldForPiledriver_SavesChargeButNeverOwnDefence()
        {
            Assert.True(AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierAircraft, 1f, true));
            Assert.True(AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierAlly, 0.80f, false));
            Assert.False(AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierAlly, 0.80f, true));
            Assert.True(AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierAlly, 0.74f, true));
            Assert.False(AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierAlly, 0.86f, false));
            Assert.False(AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierOwn, 0.1f, false));
            Assert.False(AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierOwnUrgent, 0.1f, false));
            Assert.False(AuxWeaponPlanner.HoldForPiledriver(AuxWeaponPlanner.TierPiledriver, 0.1f, false));
        }

        [Fact]
        public void IsLaserIneffective_AllowsExtendedBurnForPiledriver()
        {
            // Regular missile times out at 3.0 s.
            Assert.True(AuxWeaponPlanner.IsLaserIneffective(false, 3.2f, 3.0f, 5.5f, isPiledriver: false));

            // Heavy Piledriver TBM gets extended 12.0 s burn budget.
            Assert.False(AuxWeaponPlanner.IsLaserIneffective(false, 3.2f, 3.0f, 5.5f, isPiledriver: true));
            Assert.False(AuxWeaponPlanner.IsLaserIneffective(false, 11.5f, 3.0f, 5.5f, isPiledriver: true));
            Assert.True(AuxWeaponPlanner.IsLaserIneffective(false, 12.0f, 3.0f, 5.5f, isPiledriver: true));
        }

        [Fact]
        public void ShouldDeactivateRadarForPower_BalancesCapacitorLaserAndSoleIlluminator()
        {
            // Non-power-hungry radar or no laser -> never deactivate.
            Assert.False(AuxWeaponPlanner.ShouldDeactivateRadarForPower(false, true, true, 0.30f, false, false, false, true));
            Assert.False(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, false, false, 0.30f, false, false, false, true));

            // Charging capacitor (not firing): turns OFF below 0.80, stays OFF until >= 0.92.
            Assert.True(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, true, false, 0.75f, false, false, false, false));
            Assert.True(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, true, false, 0.88f, true, false, false, false));
            Assert.False(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, true, false, 0.93f, true, false, false, false));
            Assert.False(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, true, false, 0.85f, false, false, false, false));

            // With Piledrivers active: pre-charges earlier (< 0.88 off, >= 0.96 restore).
            Assert.True(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, true, false, 0.85f, false, false, false, true));
            Assert.True(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, true, false, 0.94f, true, false, false, true));
            Assert.False(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, true, false, 0.97f, true, false, false, true));

            // Firing laser when another friendly unit illuminates -> radar OFF to maximize laser output.
            Assert.True(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, true, true, 0.99f, false, false, false, true));

            // Sole illuminator for Piledriver -> MUST keep radar ON both while charging and while firing laser.
            Assert.False(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, true, false, 0.40f, true, isSoleIlluminatorForPiledriver: true, false, true));
            Assert.False(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, true, true, 0.60f, true, isSoleIlluminatorForPiledriver: true, false, true));

            // Sole illuminator for distant laser target -> keep radar ON while firing.
            Assert.False(AuxWeaponPlanner.ShouldDeactivateRadarForPower(true, true, true, 0.60f, false, false, isSoleIlluminatorForLaserTarget: true, false));
        }

        private static bool Blind(bool was, float charge, bool enabled = true, bool laserActive = false, bool sole = true, bool piledrivers = true,
            bool urgent = false)
            => AuxWeaponPlanner.BlindCharge(was, enabled, laserActive, sole, piledrivers, urgent, charge);

        [Fact]
        public void BlindCharge_SoleIlluminatorGoesDark_OnlyWhenTheLaserCannotFire()
        {
            Assert.True(Blind(was: false, charge: 0.12f)); // tracker #104: 13 s of waiting with the radar on
            Assert.False(Blind(was: false, charge: 0.20f));
            Assert.False(Blind(was: false, charge: 0.60f));
            Assert.False(Blind(was: false, charge: 0.12f, sole: false)); // the ordinary silence covers it
            Assert.False(Blind(was: false, charge: 0.12f, laserActive: true));
            Assert.False(Blind(was: false, charge: 0.12f, enabled: false));
            Assert.False(Blind(was: false, charge: float.NaN));
        }

        [Fact]
        public void BlindCharge_HoldsUntilTheWakeCharge_AlsoWhenOwnDetectionsAreOld()
        {
            Assert.True(Blind(was: true, charge: 0.25f, sole: false)); // dark for a while: it no longer counts as an illuminator
            Assert.False(Blind(was: true, charge: 0.30f, sole: false));
            Assert.False(Blind(was: true, charge: 0.25f, piledrivers: false));
            Assert.False(Blind(was: true, charge: 0.25f, enabled: false));
            Assert.False(Blind(was: true, charge: float.NaN));
        }

        [Fact]
        public void BlindCharge_UrgentTargetEndsItAsSoonAsTheLaserCanFire()
        {
            Assert.True(Blind(was: true, charge: 0.19f, urgent: true));
            Assert.False(Blind(was: true, charge: 0.20f, urgent: true));
            Assert.True(AuxWeaponPlanner.LaserPowerAllowed(AuxWeaponPlanner.BlindChargeOffThreshold, false, true));
        }
    }
}
