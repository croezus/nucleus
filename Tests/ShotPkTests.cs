using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class ShotPkTests
    {
        private static readonly AaWeaponSpec IrmS2 = new AaWeaponSpec
        {
            StationIndex = 0, Seeker = AaSeekerKind.Ir, MinRange = 500f, MaxRange = 10000f,
            MaxSpeed = 900f, BoresightDeg = 40f, Ammo = 4, Ready = true,
        };

        private static readonly AaWeaponSpec Aam29 = new AaWeaponSpec
        {
            StationIndex = 2, Seeker = AaSeekerKind.Arh, MinRange = 2000f, MaxRange = 35000f,
            MaxSpeed = 1200f, BoresightDeg = 30f, Ammo = 4, Ready = true,
        };

        private static readonly AaWeaponSpec Aam36 = new AaWeaponSpec
        {
            StationIndex = 3, Seeker = AaSeekerKind.Arh, MinRange = 5000f, MaxRange = 100000f,
            MaxSpeed = 1500f, BoresightDeg = 30f, HomeOnJam = true, Ammo = 2, Ready = true,
        };

        private static ShotPkInput NimbleFighterBvr(float range, float hisAta, float closure, float radarAlt = 350f) => new ShotPkInput
        {
            Range = range,
            Closure = closure,
            Ata = 8f,
            HisAta = hisAta,
            OwnSpeed = 280f,
            OwnAlt = 500f,
            TargetSpeed = 240f,
            TargetCornerSpeed = 220f,
            TargetGLimit = 9f,
            TargetAlt = radarAlt + 100f,
            TargetRadarAlt = radarAlt,
            TargetRcs = 0.25f,
            TargetIrIntensity = 1.6f,
            EstCapacitor = 0.9f,
            EstFlares = 24,
            TotalAaAmmo = 6,
            Skill = 1f,
        };

        [Fact]
        public void RadarBvr_BeamingAndFlankingLowAltFighter_RejectedAsLowPk()
        {
            // Beaming (~88 deg) at 22 km, low AGL, full capacitor -> trivial notch.
            ShotPkInput beaming = NimbleFighterBvr(22000f, 88f, 40f, radarAlt: 350f);
            ShotPkResult rBeam = ShotPk.Evaluate(in Aam29, 24500f, in beaming);
            Assert.False(rBeam.Pass);
            Assert.True(rBeam.Pk < 0.25f, $"Expected low Pk against beaming fighter, got {rBeam.Pk:0.00}");

            // Flanking / oblique drag (135 deg = 45 deg off cold) with negative closure -> low Pk.
            ShotPkInput flanking = NimbleFighterBvr(18000f, 135f, -90f, radarAlt: 400f);
            ShotPkResult rFlank = ShotPk.Evaluate(in Aam29, 22000f, in flanking);
            Assert.True(rFlank.Pk < 0.25f); // V31: low, but not hopeless: such shots hit about 30 %
        }

        [Fact]
        public void RadarBvr_ShortEtaHotNoEscapeShot_PassesWithHighPk()
        {
            // Hot head-on at 10 km -> short ETA, target cannot reach 90 deg notch in time.
            ShotPkInput hotClose = NimbleFighterBvr(10000f, 10f, 520f, radarAlt: 400f);
            ShotPkResult r = ShotPk.Evaluate(in Aam29, 28000f, in hotClose);
            Assert.True(r.Pass, $"Expected hot 10 km shot to pass, got Pk={r.Pk:0.00} MinPk={r.MinPk:0.00}");
            Assert.True(r.Pk >= 0.45f);
            Assert.True(r.Eta < 10f);
        }

        [Fact]
        public void RadarBvr_ManeuverabilityAndSpeedAffectTimeToNotchAndPk()
        {
            // Corner-speed nimble fighter vs stalled slow fighter vs heavy non-fighter at identical 17 km hot geometry.
            ShotPkInput nimble = NimbleFighterBvr(17000f, 20f, 380f, radarAlt: 400f);
            ShotPkInput stalled = nimble;
            stalled.TargetSpeed = 95f; // < 0.5 corner speed -> sluggish turn & low energy
            ShotPkInput bomber = nimble;
            bomber.NonFighter = true;
            bomber.TargetGLimit = 3.5f;

            ShotPkResult rNimble = ShotPk.Evaluate(in Aam29, 26000f, in nimble);
            ShotPkResult rStalled = ShotPk.Evaluate(in Aam29, 26000f, in stalled);
            ShotPkResult rBomber = ShotPk.Evaluate(in Aam29, 26000f, in bomber);

            Assert.True(rStalled.Pk > rNimble.Pk, $"Stalled ({rStalled.Pk:0.00}) should have higher Pk than corner-speed ({rNimble.Pk:0.00})");
            Assert.True(rBomber.Pk > rNimble.Pk, $"Bomber ({rBomber.Pk:0.00}) should have higher Pk than fighter ({rNimble.Pk:0.00})");
            Assert.True(rBomber.TimeToNotch > rNimble.TimeToNotch);
        }

        [Fact]
        public void RadarBvr_HighAltitudeAndDrainedCapacitorBoostPk()
        {
            ShotPkInput lowFull = NimbleFighterBvr(19000f, 25f, 350f, radarAlt: 300f);
            ShotPkInput highAlt = lowFull;
            highAlt.TargetRadarAlt = 4800f;
            highAlt.TargetAlt = 5000f;

            ShotPkInput drainedCap = lowFull;
            drainedCap.EstCapacitor = 0.08f;

            ShotPkResult rLow = ShotPk.Evaluate(in Aam29, 26000f, in lowFull);
            ShotPkResult rHigh = ShotPk.Evaluate(in Aam29, 26000f, in highAlt);
            ShotPkResult rDrained = ShotPk.Evaluate(in Aam29, 26000f, in drainedCap);

            // The notch term counts less off the beam since V4, so the margins are small.
            Assert.True(rHigh.Pk > rLow.Pk + 0.03f, $"High alt ({rHigh.Pk:0.00}) should beat low clutter ({rLow.Pk:0.00})");
            Assert.True(rDrained.Pk > rLow.Pk + 0.03f, $"Drained cap ({rDrained.Pk:0.00}) should beat full cap ({rLow.Pk:0.00})");
        }

        [Fact]
        public void RadarBvr_HomeOnJamIgnoresCapacitorOutside6Km()
        {
            ShotPkInput fullCap = NimbleFighterBvr(28000f, 30f, 400f, radarAlt: 500f);
            fullCap.EstCapacitor = 1.0f;
            ShotPkInput emptyCap = fullCap;
            emptyCap.EstCapacitor = 0.05f;

            ShotPkResult rFull = ShotPk.Evaluate(in Aam36, 70000f, in fullCap);
            ShotPkResult rEmpty = ShotPk.Evaluate(in Aam36, 70000f, in emptyCap);
            Assert.Equal(rFull.Pk, rEmpty.Pk, 3);
        }

        [Fact]
        public void RadarBvr_HelicopterHoveringBelowRadarFloor_LowPk_MovingHeloEngageable()
        {
            ShotPkInput hover = NimbleFighterBvr(9000f, 15f, 250f, radarAlt: 12f);
            hover.TargetSpeed = 10f;
            ShotPkResult rHover = ShotPk.Evaluate(in Aam29, 25000f, in hover);
            Assert.False(rHover.Pass);
            Assert.True(rHover.Pk < 0.25f);

            // Moving helicopter at 25 m AGL, 55 m/s should still be engageable with ARH from standoff (not crushed to 0.08x).
            ShotPkInput movingHelo = hover;
            movingHelo.TargetRadarAlt = 25f;
            movingHelo.TargetSpeed = 55f;
            movingHelo.NonFighter = true;
            ShotPkResult rMoving = ShotPk.Evaluate(in Aam29, 25000f, in movingHelo);
            Assert.True(rMoving.Pass, $"Moving helo at 9 km should be engageable, got Pk={rMoving.Pk:0.00} < MinPk={rMoving.MinPk:0.00}");
        }

        [Fact]
        public void RadarBvr_HotHeadOnThreatened_FiresInsteadOfHolding()
        {
            ShotPkInput hotHeadOn = NimbleFighterBvr(18000f, 15f, 420f, radarAlt: 400f);
            hotHeadOn.Threatened = true;
            ShotPkResult r = ShotPk.Evaluate(in Aam29, 28000f, in hotHeadOn);
            Assert.True(r.Pass, $"Hot head-on threatened BVR shot at 18 km should fire, got Pk={r.Pk:0.00} < MinPk={r.MinPk:0.00}");
        }

        [Fact]
        public void TaskSaturation_BracketedOrDogfightingTargetRescuesBvrShot()
        {
            ShotPkInput beaming = NimbleFighterBvr(18000f, 85f, 60f, radarAlt: 400f);
            ShotPkInput bracketed = beaming;
            bracketed.TargetBracketed = true;
            ShotPkInput dogfighting = beaming;
            dogfighting.TargetDogfightingAlly = true;

            ShotPkResult rAlone = ShotPk.Evaluate(in Aam29, 24000f, in beaming);
            ShotPkResult rBrack = ShotPk.Evaluate(in Aam29, 24000f, in bracketed);
            ShotPkResult rDog = ShotPk.Evaluate(in Aam29, 24000f, in dogfighting);

            Assert.False(rAlone.Pass);
            Assert.True(rBrack.Pass && rBrack.Pk > rAlone.Pk + 0.20f);
            Assert.True(rDog.Pass && rDog.Pk > rAlone.Pk + 0.15f);
        }

        [Fact]
        public void IrShot_HotRearAfterburnerPassesWhileColdHighFlareFarShotHolds()
        {
            // Cold front-aspect turboprop at 5.5 km with plenty of flares -> low Pk.
            var cold = new ShotPkInput
            {
                Range = 5500f, Closure = 120f, Ata = 10f, HisAta = 35f,
                OwnSpeed = 240f, TargetSpeed = 140f, TargetCornerSpeed = 140f, TargetGLimit = 6f,
                TargetIrIntensity = 0.55f, TargetAfterburner = false, EstFlares = 30,
                InWvr = true, TotalAaAmmo = 4, Skill = 1.5f,
            };
            ShotPkResult rCold = ShotPk.Evaluate(in IrmS2, 7000f, in cold);
            Assert.False(rCold.Pass, $"Expected cold front 5.5 km IR shot to hold, got Pk={rCold.Pk:0.00} MinPk={rCold.MinPk:0.00}");

            // Same cold target with 0 flares -> much higher Pk.
            ShotPkInput noFlares = cold;
            noFlares.EstFlares = 0;
            ShotPkResult rNoFlares = ShotPk.Evaluate(in IrmS2, 7000f, in noFlares);
            Assert.True(rNoFlares.Pk > rCold.Pk + 0.15f);

            // Close behind an afterburning fighter with flares: passes. From 2.2 km such shots hit 6 of 31 in the recorded matches (tracker #71).
            var hotRear = new ShotPkInput
            {
                Range = 1000f, Closure = 60f, Ata = 8f, HisAta = 165f,
                OwnSpeed = 280f, TargetSpeed = 260f, TargetCornerSpeed = 220f, TargetGLimit = 9f,
                TargetIrIntensity = 5.8f, TargetIrIdle = 2f, TargetAfterburner = true, EstFlares = 20,
                InWvr = true, TotalAaAmmo = 4, Skill = 2f,
            };
            ShotPkResult rHot = ShotPk.Evaluate(in IrmS2, 7000f, in hotRear);
            Assert.True(rHot.Pass && rHot.Pk >= 0.30f, $"Expected hot rear AB shot to pass, got Pk={rHot.Pk:0.00}");
            hotRear.Range = 2200f;
            float farther = ShotPk.Evaluate(in IrmS2, 7000f, in hotRear).Pk;
            Assert.True(farther < rHot.Pk);
            hotRear.EstFlares = 0;
            Assert.True(ShotPk.Evaluate(in IrmS2, 7000f, in hotRear).Pk > farther + 0.25f);
        }

        [Fact]
        public void DynamicThreshold_ScalesWithSkillAmmoAndThreatened()
        {
            float weak = ShotPk.MinThreshold(0f, false, false, false, 6);
            float norm = ShotPk.MinThreshold(1f, false, false, false, 6);
            float strong = ShotPk.MinThreshold(2f, false, false, false, 6);
            float elite = ShotPk.MinThreshold(4f, false, false, false, 6);
            Assert.True(weak < norm && norm < strong && strong < elite);

            float lowAmmo = ShotPk.MinThreshold(1f, false, false, true, 2);
            float threatened = ShotPk.MinThreshold(1f, false, true, false, 6);
            Assert.True(lowAmmo > norm);
            Assert.True(threatened < norm && threatened >= 0.12f);
        }

        [Fact]
        public void FogOfWarNoise_ClampsCleanly()
        {
            Assert.InRange(ShotPk.ApplyFogNoise(0.95f, 0f, 1f, 1f, 0.3f), 0f, 1f);
            Assert.InRange(ShotPk.ApplyFogNoise(0.05f, 0f, 1f, -1f, 0.3f), 0f, 1f);
            Assert.Equal(0, ShotPk.ApplyFlareFogNoise(0, -1f, 0.3f));
            Assert.True(ShotPk.ApplyFlareFogNoise(20, 0.5f, 0.3f) > 20);
            Assert.Equal(-1, ShotPk.ApplyFlareFogNoise(-1, 0.5f, 0.3f));
        }

        [Fact]
        public void WeaponChoice_WithShotPk_SwitchesFromLowPkArhToHigherPkIr()
        {
            // Low-altitude beaming helicopter at 4 km: AAM-29 fails radar floor (LowPk), IRM-S2 passes (no flares left, tracker #71) -> WeaponChoice picks IRM-S2.
            AaWeaponSpec[] specs = { Aam29, IrmS2 };
            var pkInp = new ShotPkInput
            {
                Range = 4000f, Closure = 150f, Ata = 8f, HisAta = 90f,
                OwnSpeed = 240f, OwnAlt = 300f,
                TargetSpeed = 45f, TargetCornerSpeed = 80f, TargetGLimit = 3f,
                TargetAlt = 30f, TargetRadarAlt = 25f, TargetRcs = 0.5f,
                TargetIrIntensity = 1.6f, EstCapacitor = 0.8f, EstFlares = 0,
                InWvr = true, TotalAaAmmo = 8, Skill = 1f,
            };
            var sel = new WeaponSelectionInput
            {
                Range = 4000f, Closure = 150f, Ata = 8f, HisAta = 90f,
                InWvr = true, OwnTrack = true, FactionTrack = true, Skill = 1f,
                UseShotPk = true, PkThresholdScale = 1f, PkInput = pkInp,
            };
            WeaponPick pick = WeaponChoice.Pick(specs, specs.Length, in sel);
            Assert.True(pick.Found);
            Assert.Equal(1, pick.SpecIndex); // IRM-S2 instead of AAM-29
            Assert.False(pick.LowPk);
            Assert.True(pick.Pk >= pick.MinPk);

            // LaunchRules reports LowPk cleanly.
            var check = new LaunchCheck
            {
                Range = 22000f, Rlaunch = 25000f, MinRange = 2000f, OffBoresight = 5f, BoresightLimit = 30f,
                InFlightAtTarget = 0, MaxPerTarget = 2, StationReady = true, TrackOk = true, Now = 10f, NextShotAt = 0f,
                LowPk = true,
            };
            Assert.Equal(LaunchRules.LowPk, LaunchRules.Check(in check));
        }

        [Fact]
        public void ColdTurbopropCloseRange_IrMissilePassesMinPk()
        {
            // CI-22 Cricket: cold turboprop (IR ~0.45), non-flaring, at 2.5 km in WVR -> IRM-S2 must pass MinPk.
            var cricket = new ShotPkInput
            {
                Range = 2500f, Closure = 90f, Ata = 10f, HisAta = 120f,
                OwnSpeed = 230f, TargetSpeed = 110f, TargetCornerSpeed = 115f, TargetGLimit = 6f,
                TargetIrIntensity = 0.45f, TargetAfterburner = false, TargetFlaring = false, EstFlares = 0,
                NonFighter = true, InWvr = true, TotalAaAmmo = 6, Skill = 2f,
            };
            ShotPkResult res = ShotPk.Evaluate(in IrmS2, 7000f, in cricket);
            Assert.True(res.Pass, $"Expected IRM-S2 vs a Cricket without flares at 2.5 km to pass, got Pk={res.Pk:0.00} < MinPk={res.MinPk:0.00}");

            // Tracker #71: the same Cricket with flares left decoys the missile.
            cricket.EstFlares = 16;
            Assert.False(ShotPk.Evaluate(in IrmS2, 7000f, in cricket).Pass);
        }

        [Fact]
        public void LowTurningTurboprop_RadarMissileNotCrushedLikeHoveringHelo()
        {
            // Low-turning Cricket (38 m AGL, 90 m/s) vs hovering helo on the deck (12 m AGL, 10 m/s) at 4 km.
            var cricket = new ShotPkInput
            {
                Range = 4000f, Closure = 150f, Ata = 8f, HisAta = 140f,
                OwnSpeed = 240f, OwnAlt = 400f,
                TargetSpeed = 90f, TargetCornerSpeed = 115f, TargetGLimit = 6f,
                TargetAlt = 38f, TargetRadarAlt = 38f, TargetRcs = 0.6f,
                EstCapacitor = 0.2f, NonFighter = true, InWvr = true, TotalAaAmmo = 6, Skill = 2f,
            };
            var helo = cricket;
            helo.TargetSpeed = 10f;
            helo.TargetRadarAlt = 12f;

            ShotPkResult rCricket = ShotPk.Evaluate(in Aam29, 25000f, in cricket);
            ShotPkResult rHelo = ShotPk.Evaluate(in Aam29, 25000f, in helo);
            Assert.True(rCricket.Pass, $"Expected AAM-29 vs low-turning Cricket to pass, got Pk={rCricket.Pk:0.00} < MinPk={rCricket.MinPk:0.00}");
            Assert.False(rHelo.Pass);
            Assert.True(rCricket.Pk > rHelo.Pk * 2.5f);
        }

        private static AaWeaponSpec WithSpeed(AaWeaponSpec w, float speed)
        {
            w.MaxSpeed = speed;
            return w;
        }

        /// <summary>Farthest range at which <see cref="WeaponChoice"/> gives a passing shot, km (0 = none).</summary>
        private static float FarthestShotKm(AaWeaponSpec w, float skill, float alt, float hisAta, float closure, int ammo = 8)
        {
            float best = 0f;
            for (float r = 4000f; r <= 90000f; r += 250f)
            {
                var pk = new ShotPkInput
                {
                    Range = r, Closure = closure, Ata = 5f, HisAta = hisAta, OwnSpeed = 280f, OwnAlt = alt,
                    TargetSpeed = 280f, TargetCornerSpeed = 180f, TargetGLimit = 9f, TargetAlt = alt, TargetRadarAlt = Math.Min(alt, 3000f) - 100f,
                    TargetRcs = 0.6f, TargetIrIntensity = 1.6f, EstCapacitor = 0.8f, EstFlares = 24, TotalAaAmmo = ammo, Skill = skill,
                };
                var sel = new WeaponSelectionInput
                {
                    Range = r, Closure = closure, Ata = 5f, HisAta = hisAta, OwnTrack = true, FactionTrack = true, Skill = skill,
                    UseShotPk = true, PkThresholdScale = 1f, OwnAlt = alt, MapSizeKm = 82f, PkInput = pk,
                };
                WeaponPick p = WeaponChoice.Pick(new[] { w }, 1, in sel);
                if (p.Found && !p.LowPk && !p.BadGeometry)
                {
                    best = r;
                }
            }
            return best / 1000f;
        }

        // V4: launch ranges of an ace. Aspect 0 = hot; closure as two fighters at 280 m/s would have it.
        [Theory]
        [InlineData(false, 500f, 15f, 520f, 30f, 34f)]
        [InlineData(false, 500f, 60f, 380f, 24f, 29f)]    // V31: 24–30 km off the beam hit 17 of 55
        [InlineData(false, 500f, 90f, 200f, 6f, 12f)]   // the beam stays a bad shot down low
        [InlineData(false, 500f, 165f, 0f, 20f, 25f)]    // V31: running targets are hit as often as others
        [InlineData(false, 5000f, 60f, 380f, 27f, 33f)]
        [InlineData(true, 500f, 15f, 520f, 57f, 62f)]
        [InlineData(true, 500f, 60f, 380f, 38f, 48f)]
        [InlineData(true, 500f, 165f, 0f, 24f, 32f)]    // a fighter that runs away
        [InlineData(true, 5000f, 60f, 380f, 65f, 72f)]
        public void RadarLaunchRangesOfAnAce(bool scimitar, float alt, float hisAta, float closure, float minKm, float maxKm)
        {
            AaWeaponSpec w = scimitar ? WithSpeed(Aam36, 1276f) : WithSpeed(Aam29, 1150f); // the game's top speeds
            float km = FarthestShotKm(w, 3.5f, alt, hisAta, closure);
            Assert.InRange(km, minKm, maxKm);
            Assert.True(km >= FarthestShotKm(w, 1f, alt, hisAta, closure) - 0.01f, "an ace never shoots shorter than an average pilot");
        }

        [Fact]
        public void IrHasItsOwnBarOnTheScaleOfRealHits()
        {
            // The IR estimate is calibrated on recorded hits (tracker #71), so its bar is a real hit chance.
            float ir = ShotPk.MinThreshold(3.5f, true, false, false, 8, 1f, AaSeekerKind.Ir);
            Assert.InRange(ir, 0.18f, 0.20f);
            Assert.Equal(ir, ShotPk.MinThreshold(3.5f, false, false, false, 8, 1f, AaSeekerKind.Ir), 3);
            Assert.Equal(ir - 0.02f, ShotPk.MinThreshold(3.5f, true, true, false, 8, 1f, AaSeekerKind.Ir), 3);
            Assert.Equal(0.12f, ShotPk.MinThreshold(3.5f, false, false, false, 8, 1f, AaSeekerKind.Arh), 3); // V31: was 0.20
            Assert.Equal(0.20f, ShotPk.MinThreshold(3.5f, false, false, false, 8, 1f, AaSeekerKind.Arh, longReach: true), 3);
            // The estimate counts flares the same for every target, so a non-fighter has the same bar (tracker #71).
            Assert.Equal(ir, ShotPk.MinThreshold(3.5f, true, false, false, 8, 1f, AaSeekerKind.Ir, true), 4);
        }

        private static readonly AaWeaponSpec MmrS3 = new AaWeaponSpec
        {
            StationIndex = 1, Seeker = AaSeekerKind.Ir, MinRange = 1000f, MaxRange = 15000f,
            MaxSpeed = 1050f, BoresightDeg = 30f, Ammo = 6, Ready = true,
        };

        // At 0.12 nearly every shot at a target full of flares passes again.
        [Theory]
        [InlineData(1f)]
        [InlineData(2f)]
        [InlineData(3f)]
        [InlineData(4f)]
        public void IrBarStaysAboveTheHopelessShotsInAThreatenedDogfight(float skill)
        {
            Assert.True(ShotPk.MinThreshold(skill, true, true, false, 8, 1f, AaSeekerKind.Ir) >= 0.129f);
        }

        /// <summary>A jet fighter with the engine heat of the game's prefabs: 5 at full dry thrust, 2 at idle.</summary>
        private static ShotPkInput Jet(float range, float hisAta, float closure, int flares, float skill) => new ShotPkInput
        {
            Range = range, Closure = closure, Ata = 6f, HisAta = hisAta,
            OwnSpeed = 220f, OwnAlt = 1500f, TargetSpeed = 220f, TargetCornerSpeed = 180f, TargetGLimit = 9f,
            TargetIrIntensity = 4.4f, TargetIrIdle = 2f, EstFlares = flares,
            InWvr = true, TotalAaAmmo = 8, Skill = skill,
        };

        [Theory]
        [InlineData(2000f, 90f, 100f, false)]
        [InlineData(3000f, 90f, 100f, true)]
        [InlineData(3000f, 10f, 400f, false)]
        [InlineData(4500f, 10f, 400f, true)]
        [InlineData(5000f, 90f, 100f, true)]
        public void IrShotAtAJetFullOfFlaresIsHeld(float range, float hisAta, float closure, bool mmr)
        {
            foreach (float skill in new[] { 1f, 2f, 3.5f })
            {
                ShotPkInput inp = Jet(range, hisAta, closure, 64, skill);
                ShotPkResult r = ShotPk.Evaluate(mmr ? MmrS3 : IrmS2, mmr ? 12000f : 8000f, in inp);
                Assert.False(r.Pass, $"skill {skill}: Pk={r.Pk:0.00} MinPk={r.MinPk:0.00}");
            }
        }

        [Theory]
        [InlineData(2500f, 90f, 100f, 0)]  // nothing left to drop
        [InlineData(1000f, 170f, 40f, 64)] // close behind it: the lock outlasts the flares
        public void IrShotAtAJetThatCannotDecoyItGoes(float range, float hisAta, float closure, int flares)
        {
            ShotPkInput inp = Jet(range, hisAta, closure, flares, 3.5f);
            ShotPkResult r = ShotPk.Evaluate(in IrmS2, 8000f, in inp);
            Assert.True(r.Pass, $"Pk={r.Pk:0.00} MinPk={r.MinPk:0.00}");
        }

        /// <summary>The player's Brawler #7807 of tracker #71 as Compass #7810 closed on it: about 120 flares, a cool engine (2 at idle, 2.5 at full power).</summary>
        private static ShotPkInput Brawler(float range) => new ShotPkInput
        {
            Range = range, Closure = 367f, Ata = 3f, HisAta = 42f,
            OwnSpeed = 258f, OwnAlt = 1256f, TargetSpeed = 160f, TargetCornerSpeed = 150f, TargetGLimit = 7f,
            TargetIrIntensity = 2.43f, TargetIrIdle = 2f, EstFlares = 122,
            NonFighter = true, InWvr = true, TotalAaAmmo = 4, Skill = 4f,
        };

        [Theory]
        [InlineData(1444f, true)]  // recorded: held at 0.12 with the bar at 0.215, then the merge without a shot
        [InlineData(1300f, true)]
        [InlineData(3335f, false)]
        [InlineData(4671f, false)]
        public void IrCloseHeadOnShotGoesBeforeEnoughFlaresAreOut(float range, bool fires)
        {
            ShotPkInput inp = Brawler(range);
            ShotPkResult r = ShotPk.Evaluate(in MmrS3, 10800f, in inp);
            Assert.True(r.Pass == fires, $"Pk={r.Pk:0.00} MinPk={r.MinPk:0.00}");
        }

        [Fact]
        public void IrShotJustOutsideMinRangeIsWorseThanOneFartherOut()
        {
            // Inside 0.8 km 1 of 15 recorded shots at targets with flares hit, at 0.8-1.5 km 16 of 56 (tracker #71).
            ShotPkInput close = Brawler(1050f);
            ShotPkInput farther = Brawler(1400f);
            Assert.True(ShotPk.Evaluate(in MmrS3, 10800f, in close).Pk < ShotPk.Evaluate(in MmrS3, 10800f, in farther).Pk);
        }

        /// <summary>The Ibis #1779 of tracker #71 as Compass #1787 saw it, with the engine heat of its prefab (1 at idle, 1.6 at full power).</summary>
        private static ShotPkInput Ibis(float range, float hisAta, float closure, int flares) => new ShotPkInput
        {
            Range = range, Closure = closure, Ata = 6f, HisAta = hisAta,
            OwnSpeed = 165f, OwnAlt = 1600f, TargetSpeed = 50f, TargetCornerSpeed = 100f, TargetGLimit = 4f,
            TargetIrIntensity = 1.5f, TargetIrIdle = 1f, EstFlares = flares,
            NonFighter = true, InWvr = true, TotalAaAmmo = 8, Skill = 3.7f,
        };

        [Theory]
        [InlineData(4655f, 17f, 180f, true)]
        [InlineData(3577f, 66f, 166f, true)]
        [InlineData(2744f, 77f, 176f, false)]
        [InlineData(1629f, 55f, 153f, false)]
        public void IrShotAtAHelicopterFullOfFlaresIsHeld(float range, float hisAta, float closure, bool mmr)
        {
            AaWeaponSpec w = mmr ? MmrS3 : IrmS2;
            float rlaunch = mmr ? 13500f : 9000f;
            ShotPkInput full = Ibis(range, hisAta, closure, 64);
            ShotPkResult r = ShotPk.Evaluate(in w, rlaunch, in full);
            Assert.False(r.Pass, $"Pk={r.Pk:0.00} MinPk={r.MinPk:0.00}");

            // An ally close to the target or another missile does not help an IR seeker against flares.
            full.TargetDogfightingAlly = true;
            Assert.Equal(r.Pk, ShotPk.Evaluate(in w, rlaunch, in full).Pk, 4);
            full.TargetBracketed = true;
            Assert.Equal(r.Pk, ShotPk.Evaluate(in w, rlaunch, in full).Pk, 4);
        }

        [Theory]
        [InlineData(2744f, 77f, 0)]   // no flares left
        [InlineData(700f, 170f, 64)] // close behind it: no time for enough flares
        public void IrShotAtAHelicopterThatCannotDecoyItGoes(float range, float hisAta, int flares)
        {
            ShotPkInput inp = Ibis(range, hisAta, 120f, flares);
            ShotPkResult r = ShotPk.Evaluate(in IrmS2, 9000f, in inp);
            Assert.True(r.Pass, $"Pk={r.Pk:0.00} MinPk={r.MinPk:0.00}");
        }

        [Fact]
        public void LongShotAllowsAFollowUpOnTheWayIn()
        {
            Assert.True(LaunchRules.IsLongShot(true, 30000f, 32000f));
            Assert.False(LaunchRules.IsLongShot(true, 15000f, 32000f));
            Assert.False(LaunchRules.IsLongShot(false, 7000f, 8000f)); // IR
            Assert.False(LaunchRules.FollowUpOpen(25000f, 30000f));
            Assert.True(LaunchRules.FollowUpOpen(18000f, 30000f));
            Assert.False(LaunchRules.FollowUpOpen(5000f, 0f)); // no long shot was fired
        }

        [Fact]
        public void ScimitarCarrierCommitsOutsideItsOwnLaunchRange()
        {
            // Against a Scythe carrier (35 km) the old rule gave 35 km + closure term, half of the Scimitar's reach.
            float reach = Ranges.Rlaunch(100000f, 100000f, 3.5f, false, false, 500f, 82f, false, true);
            Assert.Equal(60000f, reach, 0);
            Assert.True(Ranges.Commit(100000f, 35000f, 0f, 0.5f, 0f) < 40000f);
            Assert.True(Ranges.Commit(100000f, 35000f, 0f, 0.5f, 0f, reach) > reach);
            // The shorter missile's owner is not pushed out by more than his own margin.
            float scythe = Ranges.Rlaunch(35000f, 35000f, 3.5f, false, false, 500f, 82f, false, true);
            Assert.InRange(Ranges.Commit(35000f, 100000f, 0f, 0.5f, 0f, scythe), 35000f, 38000f);
        }
    }
}
