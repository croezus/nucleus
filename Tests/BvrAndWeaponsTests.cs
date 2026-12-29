using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class BvrAndWeaponsTests
    {
        private static AaWeaponSpec IrmS2 => new AaWeaponSpec
        {
            StationIndex = 0, Seeker = AaSeekerKind.Ir, MinRange = 500f, MaxRange = 10000f,
            MaxSpeed = 900f, BoresightDeg = 40f, Ammo = 4, Ready = true,
        };

        private static AaWeaponSpec MmrS3 => new AaWeaponSpec
        {
            StationIndex = 1, Seeker = AaSeekerKind.Ir, MinRange = 1000f, MaxRange = 15000f,
            MaxSpeed = 1000f, BoresightDeg = 35f, Ammo = 4, Ready = true,
        };

        private static AaWeaponSpec Aam29 => new AaWeaponSpec
        {
            StationIndex = 2, Seeker = AaSeekerKind.Arh, MinRange = 2000f, MaxRange = 35000f,
            MaxSpeed = 1200f, BoresightDeg = 30f, Ammo = 4, Ready = true,
        };

        private static AaWeaponSpec Aam36 => new AaWeaponSpec
        {
            StationIndex = 3, Seeker = AaSeekerKind.Arh, MinRange = 5000f, MaxRange = 100000f,
            MaxSpeed = 1500f, BoresightDeg = 30f, HomeOnJam = true, Ammo = 2, Ready = true,
        };

        // ---------------------------------------------------------------- WeaponChoice

        [Fact]
        public void MixedIrLoadout_PicksShortRangeInsideMediumMinRange()
        {
            AaWeaponSpec[] specs = { MmrS3, IrmS2 };
            var inp = new WeaponSelectionInput
            {
                Range = 750f, Closure = 100f, Ata = 10f, HisAta = 150f,
                InWvr = true, OwnTrack = true, Skill = 1f, FlareHoldEnabled = true,
            };
            WeaponPick pick = WeaponChoice.Pick(specs, specs.Length, in inp);
            Assert.True(pick.Found);
            Assert.Equal(1, pick.SpecIndex); // IRM-S2 (minRange 500 m), not MMR-S3 (minRange 1000 m)
            Assert.False(pick.FlareHold);
            Assert.False(pick.BadGeometry);
        }

        [Fact]
        public void MixedArhLoadout_PicksLongRangeFarAndMediumRangeClose()
        {
            AaWeaponSpec[] specs = { Aam29, Aam36 };
            var far = new WeaponSelectionInput
            {
                Range = 45000f, Closure = 500f, Ata = 5f, HisAta = 10f,
                InWvr = false, OwnTrack = true, FactionTrack = true, Skill = 1f,
            };
            WeaponPick farPick = WeaponChoice.Pick(specs, specs.Length, in far);
            Assert.True(farPick.Found);
            Assert.Equal(1, farPick.SpecIndex); // AAM-36 at 45 km

            var close = far;
            close.Range = 3500f; // inside AAM-36 minRange (5000 m)
            close.InWvr = true;
            WeaponPick closePick = WeaponChoice.Pick(specs, specs.Length, in close);
            Assert.True(closePick.Found);
            Assert.Equal(0, closePick.SpecIndex); // AAM-29 at 3.5 km
        }

        [Fact]
        public void WvrFlareDiscipline_SwitchesToArhOrHoldsIrForSkilledPilot()
        {
            // With both IR and ARH in WVR against a flaring target at 4 km -> switch to ARH.
            AaWeaponSpec[] mixed = { IrmS2, Aam29 };
            var inp = new WeaponSelectionInput
            {
                Range = 4000f, Closure = 150f, Ata = 10f, HisAta = 40f,
                InWvr = true, TargetFlaring = true, OwnTrack = true, FactionTrack = true,
                Skill = 2f, FlareHoldEnabled = true, FlareRoll = 0.2,
            };
            WeaponPick pickMixed = WeaponChoice.Pick(mixed, mixed.Length, in inp);
            Assert.True(pickMixed.Found);
            Assert.Equal(1, pickMixed.SpecIndex); // switched to AAM-29
            Assert.False(pickMixed.FlareHold);

            // IR-only against flaring target -> skilled pilot holds fire.
            AaWeaponSpec[] irOnly = { IrmS2 };
            WeaponPick pickHold = WeaponChoice.Pick(irOnly, irOnly.Length, in inp);
            Assert.True(pickHold.Found);
            Assert.True(pickHold.FlareHold);

            // Weak pilot (skill 0) fires into flares anyway.
            var weak = inp;
            weak.Skill = 0f;
            WeaponPick pickWeak = WeaponChoice.Pick(irOnly, irOnly.Length, in weak);
            Assert.True(pickWeak.Found);
            Assert.False(pickWeak.FlareHold);

            // Dead-six close afterburner shot punches through flares even for skilled pilot.
            var deadSix = inp;
            deadSix.Range = 1500f;
            deadSix.HisAta = 165f;
            deadSix.TargetAfterburner = true;
            WeaponPick pickPunch = WeaponChoice.Pick(irOnly, irOnly.Length, in deadSix);
            Assert.True(pickPunch.Found);
            Assert.False(pickPunch.FlareHold);
        }

        [Fact]
        public void BadGeometry_RejectsCloseHighOffBoresightAndColdOuterEdge()
        {
            AaWeaponSpec[] specs = { IrmS2 };
            var tightHobs = new WeaponSelectionInput
            {
                Range = 900f, Closure = 50f, Ata = 35f, HisAta = 90f,
                InWvr = true, OwnTrack = true, Skill = 1f,
            };
            WeaponPick p1 = WeaponChoice.Pick(specs, specs.Length, in tightHobs);
            Assert.True(p1.Found);
            Assert.True(p1.BadGeometry);

            // LaunchRules reports geometry and flares cleanly.
            var check = new LaunchCheck
            {
                Range = 900f, Rlaunch = 6000f, MinRange = 500f, OffBoresight = 35f, BoresightLimit = 40f,
                InFlightAtTarget = 0, MaxPerTarget = 2, StationReady = true, TrackOk = true, Now = 10f, NextShotAt = 0f,
                BadGeometry = true,
            };
            Assert.Equal(LaunchRules.Geometry, LaunchRules.Check(in check));
            check.BadGeometry = false;
            check.FlareHold = true;
            Assert.Equal(LaunchRules.Flares, LaunchRules.Check(in check));
            Assert.Equal(LaunchRules.ShootLookGapWvr, LaunchRules.ShootLookDelay(true));
            Assert.Equal(LaunchRules.ShootLookGap, LaunchRules.ShootLookDelay(false));
        }

        // ---------------------------------------------------------------- BVR & Ranges

        [Fact]
        public void MarAndDor_ScaleWithSkill()
        {
            float marWeak = Ranges.Mar(50000f, 15000f, 0f);
            float marNorm = Ranges.Mar(50000f, 15000f, 1f);
            float marElite = Ranges.Mar(50000f, 15000f, 4f);
            Assert.True(marWeak < marNorm && marNorm < marElite);
            Assert.True(Ranges.Dor(marNorm, 500f) > marNorm);
            Assert.InRange(Ranges.PumpSeconds(Ranges.PumpOpen(50000f), 250f), 20f, 60f);
        }

        [Fact]
        public void BvrProfile_RespectsOutrangedAndSkill()
        {
            var inp = new ProfileInputs
            {
                Skill = 1.5f, OwnBestRange = 35000f, HisBestRange = 100000f,
                TargetOutsideOwnRange = true,
            };
            Assert.Equal(BvrProfileKind.CrankNotch, BvrProfile.Choose(in inp, BvrProfile.Score(in inp), 0.5));

            inp.Skill = 0.2f;
            Assert.Equal(BvrProfileKind.Wall, BvrProfile.Choose(in inp, BvrProfile.Score(in inp), 0.5));

            inp.DefensiveRole = true;
            Assert.Equal(BvrProfileKind.Defensive, BvrProfile.Choose(in inp, BvrProfile.Score(in inp), 0.5));

            Assert.False(BvrProfile.CrankDuringSupport(0.2f));
            Assert.True(BvrProfile.CrankDuringSupport(1.0f));
            Assert.False(BvrProfile.PressInsideMar(0.5f, 0.8f));
            Assert.True(BvrProfile.PressInsideMar(1.0f, 0.8f));
            Assert.True(BvrProfile.PressInsideMar(2.0f, 0.8f));
        }

        [Fact]
        public void Pump_OnlyWhereHisMissileMatters()
        {
            // Tracker #37: a Revoker pumped from a Tarantula (MAR 5.25 km) at 100 km.
            float dor = Ranges.Dor(5250f, 200f);
            Assert.False(BvrProfile.DefensivePump(100000f, dor, 5000f));
            Assert.True(BvrProfile.DefensivePump(dor - 100f, dor, 5000f));
            Assert.False(BvrProfile.DefensivePump(3000f, Ranges.Dor(0f, 500f), 0f)); // unarmed

            Assert.True(BvrProfile.SkatePump(36000f, 21000f, Ranges.Rdyn(50000f, 200f, 1000f)));
            Assert.False(BvrProfile.SkatePump(30000f, dor, Ranges.Rdyn(5000f, 200f, 800f)));
            Assert.False(BvrProfile.SkatePump(3000f, 10000f, Ranges.Rdyn(0f, 200f, 0f))); // unarmed
        }

        [Fact]
        public void BvrAltitudePolicy_DefaultLowAltitudeWithPopUpAndOptionalHighAlt()
        {
            // Default Nuclear Option doctrine: low-altitude clutter-riding (groundY = 200 m -> ~580 m MSL).
            float lowDefault = BvrProfile.TargetAltitude(3000f, 2800f, 100f, 4000f, outranged: false, hasRadarMissile: true, highEnergyTactics: true);
            Assert.InRange(lowDefault, 400f, 700f);

            // Optional high-altitude doctrine climbs when matched/advantaged.
            float climb = BvrProfile.TargetAltitude(3000f, 2800f, 100f, 4000f, outranged: false, hasRadarMissile: true, highEnergyTactics: true, lowAltDoctrine: false);
            Assert.True(climb > 4000f);
        }

        // ---------------------------------------------------------------- Separation & Arbiter

        [Fact]
        public void SeparationAndFuel_WorkWithHysteresis()
        {
            Assert.True(Separation.CanSeparate(4000f, 1500f, 280f, 260f, 20f));
            Assert.False(Separation.CanSeparate(1500f, 1500f, 180f, 260f, 15f));
            Assert.True(Separation.CanSeparate(1500f, 1500f, 180f, 260f, 120f));

            Assert.False(Separation.ShouldSeparate(0.2f, 0.5f, 60f, 0.5f, true));
            Assert.True(Separation.ShouldSeparate(1.0f, 0.5f, 40f, 0.6f, false));

            float need = Separation.FuelNeeded(40000f, 200f, 0.0005f, 0.12f);
            Assert.InRange(need, 0.21f, 0.23f);
            Assert.Equal(2, Separation.FuelState(0.20f, 0.22f, 0.32f, 0));
            Assert.Equal(2, Separation.FuelState(0.23f, 0.22f, 0.32f, 2)); // hysteresis keeps bingo
            Assert.Equal(1, Separation.FuelState(0.26f, 0.22f, 0.32f, 2)); // drops to joker
        }

        [Fact]
        public void ModeArbiter_OrdersBvrSupportWvrAndSeparateCorrectly()
        {
            var a = new ModeArbiter();
            var t = ArbiterTuning.Default;
            int mask = BrainModes.Bit(BrainMode.Bvr) | BrainModes.Bit(BrainMode.MissileEngage);
            Assert.True(a.Resolve(mask, 1.0, in t, out _));
            Assert.Equal(BrainMode.MissileEngage, a.Current);

            mask |= BrainModes.Bit(BrainMode.Wvr);
            Assert.True(a.Resolve(mask, 1.2, in t, out _));
            Assert.Equal(BrainMode.Wvr, a.Current);

            mask |= BrainModes.Bit(BrainMode.Separate);
            Assert.True(a.Resolve(mask, 1.4, in t, out _));
            Assert.Equal(BrainMode.Separate, a.Current);

            mask |= BrainModes.Bit(BrainMode.MissileDefeat);
            Assert.True(a.Resolve(mask, 1.6, in t, out _));
            Assert.Equal(BrainMode.MissileDefeat, a.Current);
        }

        [Fact]
        public void ModeArbiter_RespectsMinDwellBetweenBvrAndMissileEngage()
        {
            var a = new ModeArbiter();
            var t = ArbiterTuning.Default;
            Assert.True(a.Resolve(BrainModes.Bit(BrainMode.Bvr), 10.0, in t, out _));
            Assert.Equal(BrainMode.Bvr, a.Current);

            // 0.25 s later: MissileEngage waits for MinDwell (prevents Bvr <-> MissileEngage flip-flop).
            int both = BrainModes.Bit(BrainMode.Bvr) | BrainModes.Bit(BrainMode.MissileEngage);
            Assert.False(a.Resolve(both, 10.25, in t, out _));
            Assert.Equal(BrainMode.Bvr, a.Current);

            // After MinDwell (1.5 s): switches cleanly to MissileEngage.
            Assert.True(a.Resolve(both, 11.6, in t, out _));
            Assert.Equal(BrainMode.MissileEngage, a.Current);
        }

        // ---------------------------------------------------------------- 0.17.1 Defeat & Terrain refinements

        /// <summary>Tracker #85: only ARH / SARH seekers hear the jammer and only IR seekers follow flares (IL 0.35).</summary>
        [Theory]
        [InlineData("ARH", MissileCounter.Jammer)]
        [InlineData("SARH", MissileCounter.Jammer)]
        [InlineData("IR", MissileCounter.Flares)]
        [InlineData("Optical", MissileCounter.None)]
        [InlineData("INS / Opt.", MissileCounter.None)]
        [InlineData("Laser", MissileCounter.None)]
        [InlineData("ARAD", MissileCounter.None)]
        [InlineData("?", MissileCounter.None)]
        [InlineData(null, MissileCounter.None)]
        public void CounterFor_MatchesTheSeeker(string seeker, MissileCounter expected)
        {
            Assert.Equal(expected, DefeatPlanner.CounterFor(seeker));
        }

        [Fact]
        public void ShouldJam_GatesByTerminalWindowAndSeekerMode()
        {
            // Passive ARH at 12 km / TTI 15 s: do NOT jam.
            Assert.False(DefeatPlanner.ShouldJam(isArhPassive: true, dist: 12000f, tti: 15f));
            // Passive ARH pre-jam window (<= 7.0 km and TTI <= 8 s): jam.
            Assert.True(DefeatPlanner.ShouldJam(isArhPassive: true, dist: 6800f, tti: 7.5f));
            // Active ARH / SARH at 14 km / TTI 16 s: do NOT jam (avoid 20 s jamming while beaming).
            Assert.False(DefeatPlanner.ShouldJam(isArhPassive: false, dist: 14000f, tti: 16f));
            // Active ARH / SARH inside <= 7.5 km & TTI <= 10 s, or TTI <= 7 s: jam.
            Assert.True(DefeatPlanner.ShouldJam(isArhPassive: false, dist: 7200f, tti: 9.5f));
            Assert.True(DefeatPlanner.ShouldJam(isArhPassive: false, dist: 11000f, tti: 6.5f));
        }

        [Fact]
        public void UrgentThreatAndDefeated_PreventOverdefending()
        {
            // Distant SARH/ARH at 35 km, TTI 55 s: not urgent yet (let BVR handle it).
            Assert.False(DefeatPlanner.IsUrgentThreat(isRadar: true, isArhPassive: true, dist: 35000f, tti: 55f));
            Assert.True(DefeatPlanner.IsUrgentThreat(isRadar: true, isArhPassive: false, dist: 12000f, tti: 12f));
            Assert.False(DefeatPlanner.IsUrgentThreat(isRadar: false, isArhPassive: false, dist: 9000f, tti: 18f));
            Assert.True(DefeatPlanner.IsUrgentThreat(isRadar: false, isArhPassive: false, dist: 5000f, tti: 7f));

            // Hysteresis when already defending prevents flip-flop across the TTI / distance boundary.
            Assert.False(DefeatPlanner.IsUrgentThreat(isRadar: false, isArhPassive: false, dist: 9500f, tti: 12.6f, alreadyDefending: false));
            Assert.True(DefeatPlanner.IsUrgentThreat(isRadar: false, isArhPassive: false, dist: 9500f, tti: 12.6f, alreadyDefending: true));
            Assert.False(DefeatPlanner.IsUrgentThreat(isRadar: false, isArhPassive: false, dist: 9500f, tti: 16.0f, alreadyDefending: true));
            Assert.False(DefeatPlanner.IsUrgentThreat(isRadar: true, isArhPassive: false, dist: 24000f, tti: 24f, alreadyDefending: false));
            Assert.True(DefeatPlanner.IsUrgentThreat(isRadar: true, isArhPassive: false, dist: 24000f, tti: 24f, alreadyDefending: true));
            Assert.False(DefeatPlanner.IsUrgentThreat(isRadar: true, isArhPassive: false, dist: 28000f, tti: 28f, alreadyDefending: true));

            // Missile opening range for >= 1 s or pointing > 55 deg off us: defeated.
            Assert.False(DefeatPlanner.IsThreatDefeated(dist: 4000f, closure: 500f, missileOffAxisDeg: 10f, flightTime: 10f, openingSeconds: 0f));
            Assert.True(DefeatPlanner.IsThreatDefeated(dist: 4000f, closure: -40f, missileOffAxisDeg: 20f, flightTime: 10f, openingSeconds: 1.2f));
            Assert.True(DefeatPlanner.IsThreatDefeated(dist: 2000f, closure: 100f, missileOffAxisDeg: 70f, flightTime: 5f, openingSeconds: 0f));
        }

        [Fact]
        public void FlareInterval_CapsCloseBandAt2800mAndStopsBeyond3500m()
        {
            // MMR-S3 at 4.5 km / TTI 6 s -> off (+Inf, no wasting flares at 4-5 km!).
            Assert.True(float.IsPositiveInfinity(DefeatPlanner.FlareInterval(skill: 4f, missileRange: 4500f, missileMaxRange: 15000f, tti: 6f)));
            // Between 2.8 and 3.5 km with TTI > 3.5 s -> sparse.
            float mid = DefeatPlanner.FlareInterval(skill: 4f, missileRange: 3200f, missileMaxRange: 15000f, tti: 4.2f);
            Assert.Equal(DefeatPlanner.FlareIntervalFar, mid);
            // Inside 2.8 km -> ~4 flares per threat (1.4 s interval at elite).
            float close = DefeatPlanner.FlareInterval(skill: 4f, missileRange: 2500f, missileMaxRange: 15000f, tti: 3.0f);
            Assert.Equal(1.40f, close, 3);
        }

        [Fact]
        public void Separation_NeedsDefensiveBreakWhenBanditHotOnSix()
        {
            Assert.True(Separation.NeedsDefensiveBreak(range: 2500f, hisAtaToUs: 15f, ownSpeed: 150f, hisSpeed: 180f));
            Assert.False(Separation.NeedsDefensiveBreak(range: 6000f, hisAtaToUs: 15f, ownSpeed: 150f, hisSpeed: 180f));
            Assert.False(Separation.NeedsDefensiveBreak(range: 2500f, hisAtaToUs: 80f, ownSpeed: 150f, hisSpeed: 180f));
            Assert.False(Separation.NeedsDefensiveBreak(range: 2500f, hisAtaToUs: 15f, ownSpeed: 300f, hisSpeed: 200f));
        }

        [Fact]
        public void LaunchRules_BlocksWhenTerrainBlocked()
        {
            var check = new LaunchCheck
            {
                Range = 5000f, Rlaunch = 10000f, MinRange = 500f, OffBoresight = 5f, BoresightLimit = 30f,
                InFlightAtTarget = 0, MaxPerTarget = 2, StationReady = true, TrackOk = true, Now = 10f, NextShotAt = 0f,
                TerrainBlocked = true,
            };
            Assert.Equal(LaunchRules.Terrain, LaunchRules.Check(in check));
        }
    }
}
