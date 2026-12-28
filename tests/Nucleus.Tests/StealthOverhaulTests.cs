using System;
using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public class StealthOverhaulTests
    {
        private static AirframeKinematics AlkyonKinematics => new AirframeKinematics
        {
            Known = true,
            MaxSpeed = 480f,
            TurnRate = 0.22f,
            ThrustWeight = 0.72f,
            CleanRcs = 0.0025f,
            HasIntegratedEcm = true,
            BaseMaxChargeKj = 500f,
        };

        [Fact]
        public void Capability_Add_AccumulatesLoadoutRcsForAllExternalWeaponTypes()
        {
            var cap = default(Capability);
            var extArad = new WeaponFacts { AntiRadar = 1f, MaxRange = 45000f, Rounds = 2, MountRcs = 0.04f, IsInternalBay = false };
            var extJammer = new WeaponFacts { Jammer = true, MaxRange = 60000f, Rounds = 1, MountRcs = 0.05f, IsInternalBay = false };
            var extAa = new WeaponFacts { AntiAir = 1f, MaxRange = 35000f, Rounds = 2, MountRcs = 0.03f, IsInternalBay = false };
            var intAg = new WeaponFacts { AntiSurface = 1f, MaxRange = 40000f, Rounds = 4, MountRcs = 0f, IsInternalBay = true };

            cap.Add(in extArad);
            cap.Add(in extJammer);
            cap.Add(in extAa);
            cap.Add(in intAg);

            Assert.Equal(0.12f, cap.LoadoutRcs, 3);
            Assert.Equal(3, cap.ExternalMountCount);
        }

        [Fact]
        public void LoadoutEvaluator_PreserveStealthBays_BlocksExternalWeaponsOnStrikeSeadCap_AllowsInternalAndSoj()
        {
            var alkyon = AlkyonKinematics;
            var target = new TargetProfile { RadarSamCount = 2, MaxRadarSamRange = 35000f, ClusterSize = 2 };
            var current = default(Capability);

            var extAshm = new WeaponFacts { AntiSurface = 1f, OverHorizon = true, HasMotor = true, MaxRange = 60000f, Rounds = 2, MountRcs = 0.05f, IsInternalBay = false, Speed = 600f, MunitionRcs = 0.005f };
            var extAshmCap = default(Capability); extAshmCap.Add(in extAshm);

            var intAshm = new WeaponFacts { AntiSurface = 1f, OverHorizon = true, HasMotor = true, MaxRange = 60000f, Rounds = 4, MountRcs = 0f, IsInternalBay = true, Speed = 600f, MunitionRcs = 0.005f };
            var intAshmCap = default(Capability); intAshmCap.Add(in intAshm);

            var extArad = new WeaponFacts { AntiRadar = 1f, HasMotor = true, MaxRange = 45000f, Rounds = 2, MountRcs = 0.04f, IsInternalBay = false };
            var extAradCap = default(Capability); extAradCap.Add(in extArad);

            var extJam = new WeaponFacts { Jammer = true, MaxRange = 60000f, Rounds = 1, MountRcs = 0.05f, IsInternalBay = false };
            var extJamCap = default(Capability); extJamCap.Add(in extJam);

            // External A-G / ARAD weapons are blocked when preserving stealth bays.
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(in extAshm, in extAshmCap, MissionType.Strike, StrikeKind.AntiShip, in target, in alkyon, in current, LoadoutArchetype.StandoffCruise, preserveStealthBays: true));
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(in extArad, in extAradCap, MissionType.Sead, StrikeKind.General, in target, in alkyon, in current, LoadoutArchetype.Balanced, preserveStealthBays: true));
            // Internal bay weapon scores strongly.
            Assert.True(LoadoutEvaluator.ScoreMount(in intAshm, in intAshmCap, MissionType.Strike, StrikeKind.AntiShip, in target, in alkyon, in current, LoadoutArchetype.StandoffCruise, preserveStealthBays: true) > 10f);
            // SOJ always allows external jamming pod.
            Assert.True(LoadoutEvaluator.ScoreMount(in extJam, in extJamCap, MissionType.Soj, StrikeKind.General, in target, in alkyon, in current, LoadoutArchetype.Balanced, preserveStealthBays: true) > 10f);
        }

        [Fact]
        public void LoadoutEvaluator_SeadJammerException_AllowsSingleExternalJammerOnlyWhenNoFriendlyEw()
        {
            var alkyon = AlkyonKinematics;
            var target = new TargetProfile { RadarSamCount = 2, MaxRadarSamRange = 35000f };
            var empty = default(Capability);
            var alreadyHasJam = new Capability { Jammer = true };

            var extJam = new WeaponFacts { Jammer = true, MaxRange = 60000f, Rounds = 1, MountRcs = 0.05f, IsInternalBay = false };
            var extJamCap = default(Capability); extJamCap.Add(in extJam);

            // Friendly EW already airborne -> keep Alkyon SEAD clean stealth (0 score for external jammer).
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(in extJam, in extJamCap, MissionType.Sead, StrikeKind.General, in target, in alkyon, in empty, LoadoutArchetype.Balanced,
                preserveStealthBays: true, allowExternalSeadJammer: false));

            // No friendly EW airborne -> allow 1 external jammer pod on SEAD, block 2nd pod.
            Assert.True(LoadoutEvaluator.ScoreMount(in extJam, in extJamCap, MissionType.Sead, StrikeKind.General, in target, in alkyon, in empty, LoadoutArchetype.Balanced,
                preserveStealthBays: true, allowExternalSeadJammer: true) > 20f);
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(in extJam, in extJamCap, MissionType.Sead, StrikeKind.General, in target, in alkyon, in alreadyHasJam, LoadoutArchetype.Balanced,
                preserveStealthBays: true, allowExternalSeadJammer: true));
        }

        [Fact]
        public void SortieChoice_PrefersCleanInternalStealthOverDirtyExternalStandardLoadout()
        {
            var alkyon = AlkyonKinematics;
            var tp = new TargetProfile { RadarSamCount = 2, MaxRadarSamRange = 35000f, TargetHardened = true };
            var demand = new SortieDemand
            {
                RequestId = 1,
                Role = MissionType.Strike,
                Kind = StrikeKind.Standoff,
                Count = 1,
                ThreatRange = 35000f,
                Target = new XZ(40000, 0),
                Priority = 100f,
                Contested = true,
                TargetProfile = tp,
            };

            var cleanCap = default(Capability);
            var intWp = new WeaponFacts { AntiSurface = 1f, OverHorizon = true, HasMotor = true, MaxRange = 60000f, Rounds = 8, MountRcs = 0f, IsInternalBay = true, Speed = 600f, MunitionRcs = 0.005f };
            cleanCap.Add(in intWp);

            var dirtyCap = default(Capability);
            dirtyCap.Add(in intWp);
            var extWp = new WeaponFacts { AntiSurface = 1f, OverHorizon = true, HasMotor = true, MaxRange = 60000f, Rounds = 2, MountRcs = 0.10f, IsInternalBay = false, Speed = 600f, MunitionRcs = 0.005f };
            dirtyCap.Add(in extWp);

            var options = new List<SortieOption>
            {
                new SortieOption { Type = 0, Loadout = 0, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = dirtyCap, Composed = false, CleanRcs = 0.0025f, Kinematics = alkyon },
                new SortieOption { Type = 0, Loadout = 1, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = cleanCap, Composed = true, ComposedFor = MissionType.Strike, CleanRcs = 0.0025f, Kinematics = alkyon },
            };

            Assert.True(SortieChoice.Choose(new[] { demand }, options, 30000f, out _, out int chosenIdx, out _, diversityRoll: null));
            Assert.Equal(1, chosenIdx); // Clean internal-only composed loadout beats dirty external standard preset
        }

        [Fact]
        public void ThreatModel_RcsRangeFactor_RespectsUltraStealthBelow030()
        {
            float alkyon = ThreatModel.RcsRangeFactor(0.0025f);
            float vortex = ThreatModel.RcsRangeFactor(0.001f);
            Assert.InRange(alkyon, 0.22f, 0.23f); // 0.0025^0.25 = 0.2236 (no longer clamped to 0.30)
            Assert.InRange(vortex, 0.179f, 0.185f); // clamped cleanly at 0.18
        }

        [Fact]
        public void RiskGrid_StealthDetectionRisk_CausesRouterToAvoidRadarDome()
        {
            var grid = new RiskGrid(2000f);
            var stamper = new RiskStamper();
            float[] refAlt = RiskBands.Default.RefArray();
            refAlt[RiskBands.General] = 3000f; // the radar ranges below are for this height
            // Realistic surface radar at (0, 0) with NO SAM weapon (minSignal 0.5: detects 1.0 m² out to 48 km, 0.0025 m² only to ~13.4 km).
            var radar = new SurfaceRadarSite(1, 0, 50f, 0, maxRange: 30000f, maxSignal: 4f, minSignal: 0.5f, clutterFactor: 0.1f);
            var detJob = new StampJob
            {
                X = 0,
                Z = 0,
                DetectionOnly = true,
                RadarSite = radar,
                SiteY = radar.Y,
                BandRefAlt = refAlt,
                EarthCurvature = false,
            };
            detJob.BandRange[RiskBands.General] = 40000f;
            stamper.Enqueue(detJob);
            stamper.RunAll(grid);
            grid.HasSurfaceRadars = true;

            var radarList = new List<SurfaceRadarSite> { radar };
            var stealthMask = new RiskMask
            {
                RcsFactor = ThreatModel.RcsRangeFactor(0.0025f),
                RadarSites = Array.Empty<StampJob>(),
                SurfaceRadars = radarList,
                BandRefAlt = refAlt,
                AircraftRcs = 0.0025f,
                AircraftRadius = 11f,
                EarthCurvature = false,
                StealthDetectionRisk = 0.22f,
            };

            // Inside detection range for 0.0025 m² (~13 km), stealth aircraft sees elevated detection risk (~0.22),
            // whereas outside (~25 km) it sees 0 risk even though a 1.0 m² jet is detected at 25 km.
            float nearDetRisk = grid.RiskAt(5000, 0, RiskBands.General, stealthMask);
            float midDetRisk = grid.RiskAt(25000, 0, RiskBands.General, stealthMask);
            Assert.True(nearDetRisk >= 0.15f, $"nearDetRisk={nearDetRisk}");
            Assert.Equal(0f, midDetRisk, 3);

            // Router plans around the stealth detection core when flying (-18 km, 0) -> (+18 km, 0).
            var router = new Router();
            var res = new RouteResult();
            var rp = RouteParams.Default;
            rp.Band = RiskBands.General;
            rp.Alr = 0.42f;
            rp.Mask = stealthMask;
            router.Plan(grid, in rp, new XZ(-18000, 0), new XZ(18000, 0), res);
            Assert.True(res.Found);
            Assert.True(res.Route.Exposure < res.Direct.Exposure * 0.5f, $"routeExp={res.Route.Exposure}, directExp={res.Direct.Exposure}");
        }

        [Fact]
        public void ShotPk_RadarMissile_PenalizesStealthTargetAtHighAltAndNonFighter()
        {
            var scythe = new AaWeaponSpec
            {
                Seeker = AaSeekerKind.Arh,
                MinRange = 1500f,
                MaxRange = 45000f,
                MaxSpeed = 1200f,
                BoresightDeg = 45f,
                Ammo = 4,
                Ready = true,
            };

            var baseInp = new ShotPkInput
            {
                Range = 28000f,
                Closure = 250f,
                Ata = 5f,
                HisAta = 35f,
                OwnSpeed = 350f,
                OwnAlt = 8000f,
                TargetSpeed = 420f,
                TargetCornerSpeed = 200f,
                TargetGLimit = 6f,
                TargetAlt = 8000f,
                TargetRadarAlt = 8000f,
                EstCapacitor = 0.7f,
                NonFighter = true,
                Skill = 3f,
                TotalAaAmmo = 6,
            };

            var convInp = baseInp; convInp.TargetRcs = 0.50f;
            var stealthInp = baseInp; stealthInp.TargetRcs = 0.0025f;

            ShotPkResult convRes = ShotPk.Evaluate(in scythe, 32000f, in convInp);
            ShotPkResult stealthRes = ShotPk.Evaluate(in scythe, 32000f, in stealthInp);

            Assert.True(stealthRes.Pk < convRes.Pk - 0.15f, $"conv={convRes.Pk}, stealth={stealthRes.Pk}");
        }

        [Fact]
        public void WeaponChoice_PrefersIrOverRadarAgainstStealthTargetInIrRange()
        {
            var specs = new[]
            {
                new AaWeaponSpec { StationIndex = 0, Seeker = AaSeekerKind.Arh, MinRange = 1500f, MaxRange = 45000f, MaxSpeed = 1200f, BoresightDeg = 45f, Ammo = 4, Ready = true },
                new AaWeaponSpec { StationIndex = 1, Seeker = AaSeekerKind.Ir, MinRange = 500f, MaxRange = 12000f, MaxSpeed = 900f, BoresightDeg = 45f, Ammo = 2, Ready = true },
            };

            var pkInp = new ShotPkInput
            {
                Range = 3000f, // V3: inside the range where IR shots hit; at 6.5 km the radar missile is the better shot now
                Closure = 180f,
                Ata = 6f,
                HisAta = 120f,
                OwnSpeed = 300f,
                OwnAlt = 3000f,
                TargetSpeed = 360f,
                TargetCornerSpeed = 200f,
                TargetGLimit = 8f,
                TargetAlt = 3000f,
                TargetRadarAlt = 1500f,
                TargetRcs = 0.0025f,
                TargetIrIntensity = 5.5f, // a jet's heat in the game: 2 at idle, 5-6.5 at full thrust
                TargetIrIdle = 2f,
                TargetAfterburner = true,
                EstCapacitor = 0.8f,
                EstFlares = 2, // tracker #71: with 8 flares left the radar missile is the better shot
                InWvr = true,
                Skill = 3f,
                TotalAaAmmo = 6,
            };

            var sel = new WeaponSelectionInput
            {
                Range = pkInp.Range,
                Closure = pkInp.Closure,
                Ata = pkInp.Ata,
                HisAta = pkInp.HisAta,
                InWvr = true,
                TargetAfterburner = true,
                TargetHasIr = true,
                OwnTrack = true,
                FactionTrack = true,
                Skill = 3f,
                UseShotPk = true,
                PkThresholdScale = 1f,
                PkInput = pkInp,
            };

            WeaponPick pick = WeaponChoice.Pick(specs, specs.Length, in sel);
            Assert.True(pick.Found);
            Assert.Equal(1, pick.SpecIndex); // Picks IR over ARH against clean stealth target
        }

        [Fact]
        public void AgShotPk_SmoothStealthCurve_RewardsStealthMunitionsAgainstSamAndPointDefNotLaser()
        {
            AgShotPkInput Make(float rcs, int sam, int pd, int laser) => new AgShotPkInput
            {
                Range = 20000f,
                MaxRange = 40000f,
                MunitionSpeed = 300f,
                MunitionRcs = rcs,
                HasMotor = true,
                SalvoRounds = 2,
                RadarSamCovering = sam,
                PointDefCovering = pd,
                LaserAdCovering = laser,
            };

            float s001 = AgShotPk.Evaluate(Make(0.001f, 2, 0, 0)).SurviveAd;
            float s005 = AgShotPk.Evaluate(Make(0.005f, 2, 0, 0)).SurviveAd;
            float s020 = AgShotPk.Evaluate(Make(0.020f, 2, 0, 0)).SurviveAd;
            float s080 = AgShotPk.Evaluate(Make(0.080f, 2, 0, 0)).SurviveAd;
            Assert.True(s001 > s005 && s005 > s020 && s020 > s080, $"s001={s001}, s005={s005}, s020={s020}, s080={s080}");

            // Radar-cued PointDef also drops intercept chance on stealth munitions.
            float pdStealth = AgShotPk.Evaluate(Make(0.001f, 0, 2, 0)).SurviveAd;
            float pdConv = AgShotPk.Evaluate(Make(0.080f, 0, 2, 0)).SurviveAd;
            Assert.True(pdStealth > pdConv, $"pdStealth={pdStealth}, pdConv={pdConv}");

            // Optical/Laser AD is unaffected by RCS.
            float laserStealth = AgShotPk.Evaluate(Make(0.001f, 0, 0, 2)).SurviveAd;
            float laserConv = AgShotPk.Evaluate(Make(0.080f, 0, 0, 2)).SurviveAd;
            Assert.Equal(laserConv, laserStealth, 4);
        }

        [Fact]
        public void LoadoutEvaluator_RevokerAndCompass_AreNotStealth_TakeExternalStoresNormally()
        {
            var revoker = new AirframeKinematics
            {
                Known = true,
                MaxSpeed = 450f,
                TurnRate = 0.35f,
                ThrustWeight = 1.15f,
                CleanRcs = 0.08f,
                HasInternalGun = true,
                HasIntegratedEcm = true,
            };
            var compass = new AirframeKinematics
            {
                Known = true,
                MaxSpeed = 290f,
                TurnRate = 0.28f,
                ThrustWeight = 0.70f,
                CleanRcs = 0.12f,
                HasIntegratedEcm = true,
            };
            var target = new TargetProfile { RadarSamCount = 2, MaxRadarSamRange = 35000f, ClusterSize = 2 };
            var current = default(Capability);

            var extAa = new WeaponFacts { AntiAir = 1f, MaxRange = 45000f, Rounds = 2, MountRcs = 0.04f, IsInternalBay = false };
            var extAaCap = default(Capability); extAaCap.Add(in extAa);

            var extAg = new WeaponFacts { AntiSurface = 1f, HasMotor = true, MaxRange = 20000f, Rounds = 4, MountRcs = 0.05f, IsInternalBay = false, Speed = 350f };
            var extAgCap = default(Capability); extAgCap.Add(in extAg);

            Assert.False(revoker.IsStealth);
            Assert.False(compass.IsStealth);

            // Even with preserveStealthBays=true, non-stealth airframes take external wing stores normally.
            Assert.True(LoadoutEvaluator.ScoreMount(in extAa, in extAaCap, MissionType.Cap, StrikeKind.General, in target, in revoker, in current, LoadoutArchetype.Balanced, preserveStealthBays: true) > 10f);
            Assert.True(LoadoutEvaluator.ScoreMount(in extAg, in extAgCap, MissionType.Strike, StrikeKind.General, in target, in revoker, in current, LoadoutArchetype.PrecisionCas, preserveStealthBays: true) > 5f);
            Assert.True(LoadoutEvaluator.ScoreMount(in extAg, in extAgCap, MissionType.Strike, StrikeKind.General, in target, in compass, in current, LoadoutArchetype.PrecisionCas, preserveStealthBays: true) > 5f);
        }

        [Fact]
        public void SortieChoice_Factor_NoStealthPenaltyOnNonStealthRevokerOrCompass()
        {
            var demand = new SortieDemand
            {
                RequestId = 1,
                Role = MissionType.Cap,
                Count = 1,
                Contested = true,
                Target = new XZ(20000, 0),
                Priority = 100f,
            };
            var capDirty = default(Capability);
            capDirty.Add(new WeaponFacts { AntiAir = 1f, MaxRange = 45000f, Rounds = 6, MountRcs = 0.12f, IsInternalBay = false });
            var capClean = default(Capability);
            capClean.Add(new WeaponFacts { AntiAir = 1f, MaxRange = 45000f, Rounds = 2, MountRcs = 0f, IsInternalBay = true });

            var revokerDirty = new SortieOption { CleanRcs = 0.08f, Cap = capDirty };
            var revokerClean = new SortieOption { CleanRcs = 0.08f, Cap = capClean };
            Assert.Equal(1f, SortieChoice.Factor(in revokerDirty, in demand, 20000.0, null, null), 4);
            Assert.Equal(1f, SortieChoice.Factor(in revokerClean, in demand, 20000.0, null, null), 4);
        }

        [Fact]
        public void Capability_StandardGunOnly_IsWinchester_WhileGunshipCannonIsNot()
        {
            var gunOnly = default(Capability);
            gunOnly.Add(new WeaponFacts { Gun = true, AntiAir = 0.8f, AntiSurface = 0.4f, MaxRange = 1800f, Rounds = 750 });
            Assert.False(gunOnly.Any);

            var gunship = default(Capability);
            gunship.Add(new WeaponFacts { Gun = true, AntiSurface = 1f, MaxRange = 20000f, Rounds = 500 });
            Assert.True(gunship.Any);
            Assert.True(gunship.GunshipCannonRange >= 14000f);
        }

        [Theory]
        // gunOnlyRtb, missile, gun ammo, other station on board -> armed
        [InlineData(true, false, true, false, true)]   // gun only from the start
        [InlineData(true, false, true, true, false)]   // missiles spent, their station is empty
        [InlineData(true, false, false, false, false)] // gun only, gun empty
        [InlineData(true, true, false, true, true)]    // missiles left
        [InlineData(false, false, true, true, true)]   // rule off: any gun counts
        [InlineData(false, false, false, true, false)]
        public void GunsLogic_ArmedForAir_GunCountsForGunFighter(bool gunOnlyRtb, bool missile, bool gunAmmo, bool otherStation, bool armed)
        {
            bool gunFighter = GunsLogic.IsGunFighter(hasStandardGun: true, hasOtherStation: otherStation);
            Assert.Equal(armed, GunsLogic.ArmedForAir(gunOnlyRtb, missile, gunAmmo, gunFighter));
        }

        [Fact]
        public void GunsLogic_IsGunFighter_NeedsAGun() => Assert.False(GunsLogic.IsGunFighter(false, false));

        [Fact]
        public void GunsLogic_CanOpportunisticGunShot_FiresOnlyInTightSnapshotCone()
        {
            // 20 mm gun maxRange = 1800 m -> snapshot fire range = 1080 m.
            Assert.True(GunsLogic.CanOpportunisticGunShot(range: 600f, gunRange: 1800f, leadOffDeg: 1.5f, targetRadius: 10f));
            Assert.False(GunsLogic.CanOpportunisticGunShot(range: 1400f, gunRange: 1800f, leadOffDeg: 1.0f, targetRadius: 10f));
            Assert.False(GunsLogic.CanOpportunisticGunShot(range: 600f, gunRange: 1800f, leadOffDeg: 15f, targetRadius: 10f));
            Assert.False(GunsLogic.CanOpportunisticGunShot(range: 600f, gunRange: 0f, leadOffDeg: 0f, targetRadius: 10f));
        }
    }
}
