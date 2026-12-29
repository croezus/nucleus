using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class ColdFrontFixesTests
    {
        [Fact]
        public void Stratobomb_ClimbPitchDeg_PreventsVerticalStall_AndEasesOffWhenSlow()
        {
            // Fast: the full climb angle.
            Assert.Equal(50f, StratobombLogic.ClimbPitchDeg(speed: 250f, cornerSpeed: 180f, maxClimbDeg: 50f, fullSpeedFactor: 1.05f), 2);

            // Same true airspeed at ~11 km, where corner speed is 364 m/s: too slow to climb, levels off to accelerate.
            Assert.Equal(0f, StratobombLogic.ClimbPitchDeg(speed: 250f, cornerSpeed: 364f, maxClimbDeg: 50f, fullSpeedFactor: 1.05f));

            // Slow at low altitude: levels off at 0 deg to accelerate.
            Assert.Equal(0f, StratobombLogic.ClimbPitchDeg(speed: 130f, cornerSpeed: 180f, maxClimbDeg: 50f, fullSpeedFactor: 1.05f));

            // Stall-danger speed (Vortex #2000 at 57 m/s): pitches nose-down (-5 deg) to recover energy.
            Assert.Equal(-5f, StratobombLogic.ClimbPitchDeg(speed: 57f, cornerSpeed: 180f, maxClimbDeg: 50f, fullSpeedFactor: 1.05f));

            // Long plateaued climb above 9 km aborts cleanly to Cruise.
            Assert.True(StratobombLogic.ShouldAbortClimbToCruise(altMsl: 10500f, climbSeconds: 95f, climbRateMps: 2f, airDensity: 0.38f, minDensity: 0.15f));
            Assert.False(StratobombLogic.ShouldAbortClimbToCruise(altMsl: 6000f, climbSeconds: 40f, climbRateMps: 25f, airDensity: 0.65f, minDensity: 0.15f));
        }

        [Fact]
        public void Medusa_SupportAirframe_NeverScoresOrSpawnsForFighterRoles()
        {
            var medusaCap = new Capability { AaStores = 4, AaRange = 15000f, IrAaStores = 4, IrAaRange = 15000f, Jammer = true, JamRange = 50000f };
            var medusaKin = new AirframeKinematics { Known = true, MaxSpeed = 280f, IsSupportAirframe = true };

            // Without radome, Medusa still has IsSupportAirframe = true -> must score 0 for Cap, Escort, Intercept.
            Assert.Equal(0f, medusaCap.Fit(MissionType.Intercept, 0f, StrikeKind.General, default, in medusaKin, true));
            Assert.Equal(0f, medusaCap.Fit(MissionType.Cap, 0f, StrikeKind.General, default, in medusaKin, true));
            Assert.Equal(0f, medusaCap.Fit(MissionType.Escort, 0f, StrikeKind.General, default, in medusaKin, true));
            // Still eligible for SOJ.
            Assert.True(medusaCap.Fit(MissionType.Soj, 25000f, StrikeKind.General, default, in medusaKin, true) > 0f);

            // PackagePlanner also excludes IsSupportAirframe from Intercept.
            var needs = new List<SlotNeed> { new SlotNeed { Role = MissionType.Intercept, Count = 1 } };
            var cands = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 2118, Pos = new XZ(0, 0), Speed = 250f, Cap = medusaCap, IsSupportAirframe = true }
            };
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();
            PackagePlanner.Fill(needs, cands, new XZ(10000, 0), 0f, 50000f, picks, unfilled);
            Assert.Empty(picks);
            Assert.Single(unfilled);
        }

        [Fact]
        public void Ifrit_Sead_SelfDefencePolicy_RefusesTarantulaAndHotZonePvp()
        {
            // Case 1: Ifrit #2146 on SEAD with 4x ARAD-116 encountering a VL-49 Tarantula at 10 km -> must NOT engage.
            var tarantula = new SelfDefenceInput
            {
                IsAgMission = true,
                HasPrimaryAg = true,
                HasAaMissile = true,
                Range = 10182f,
                SelfDefRadius = 15000f,
                HisAtaDeg = 20f,
                HisSpeedMps = 65f,
                TargetIsHelo = true,
                BanditLockedUs = false,
                LocalRisk = 0.2f,
                Alr = 0.65f,
                TargetInSamCover = false,
            };
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in tarantula, isWvr: false));
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in tarantula, isWvr: true));

            // Case 2: Fast fighter at 8 km, but we are inside a red SAM hot zone (risk 2.6 > alr 0.65) and not locked -> must NOT PvP.
            var hotZone = new SelfDefenceInput
            {
                IsAgMission = true,
                HasPrimaryAg = true,
                HasAaMissile = true,
                Range = 8000f,
                SelfDefRadius = 15000f,
                HisAtaDeg = 15f,
                HisSpeedMps = 320f,
                TargetIsHelo = false,
                BanditLockedUs = false,
                LocalRisk = 2.6f,
                Alr = 0.65f,
                TargetInSamCover = true,
            };
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in hotZone, isWvr: false));
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in hotZone, isWvr: true));

            // Case 3: Fast enemy fighter closing head-on in clear airspace within 9 km -> SHOULD defend!
            var genuineFighter = new SelfDefenceInput
            {
                IsAgMission = true,
                HasPrimaryAg = true,
                HasAaMissile = true,
                Range = 9000f,
                SelfDefRadius = 15000f,
                HisAtaDeg = 15f,
                HisSpeedMps = 320f,
                TargetIsHelo = false,
                BanditLockedUs = false,
                LocalRisk = 0.1f,
                Alr = 0.65f,
                TargetInSamCover = false,
            };
            Assert.True(SelfDefencePolicy.AllowAirEngagement(in genuineFighter, isWvr: false));
            Assert.True(SelfDefencePolicy.AllowAirEngagement(in genuineFighter, isWvr: true));

            // Case 4: Close helicopter pointing nose at us inside 4 km (no radar lock) -> MUST defend!
            SelfDefenceInput closeHelo = tarantula;
            closeHelo.Range = 3200f;
            closeHelo.HisAtaDeg = 20f;
            Assert.True(SelfDefencePolicy.AllowAirEngagement(in closeHelo, isWvr: true));

            // Case 5: Close helicopter inside 3.5 km with A-A missiles even when not pointing straight at us -> engage!
            closeHelo.Range = 2800f;
            closeHelo.HisAtaDeg = 90f;
            Assert.True(SelfDefencePolicy.AllowAirEngagement(in closeHelo, isWvr: true));
        }

        [Fact]
        public void SelfDefencePolicy_BlocksRedZonePvpEvenWhenLocked_AndCapsOffMissionTime()
        {
            // Red SAM zone (risk 0.8 > alr 0.4) even with bandit radar lock at 4 km -> refuse WVR so Separate/Defeat pulls out first.
            var lockedInRed = new SelfDefenceInput
            {
                IsAgMission = true,
                HasPrimaryAg = true,
                HasAaMissile = true,
                Range = 4000f,
                SelfDefRadius = 15000f,
                HisAtaDeg = 10f,
                HisSpeedMps = 260f,
                TargetIsHelo = false,
                BanditLockedUs = true,
                LocalRisk = 0.8f,
                Alr = 0.4f,
                TargetInSamCover = false,
            };
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in lockedInRed, isWvr: true));
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in lockedInRed, isWvr: false));

            // Clear airspace, non-threatening passing bandit at 4.5 km (HisAta 110 deg, not locked) -> refuse WVR.
            var passingBandit = lockedInRed;
            passingBandit.LocalRisk = 0.1f;
            passingBandit.BanditLockedUs = false;
            passingBandit.Range = 4500f;
            passingBandit.HisAtaDeg = 110f;
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in passingBandit, isWvr: true));

            // V6: the same nose swing inside a running fight does not end it; a bandit that flies away, a red zone and the 15 s cap still do.
            SelfDefenceInput turning = passingBandit;
            turning.Range = 3500f;
            turning.HisAtaDeg = 80f;
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in turning, isWvr: true));
            turning.Engaged = true;
            Assert.True(SelfDefencePolicy.AllowAirEngagement(in turning, isWvr: true));
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in turning, isWvr: false));
            SelfDefenceInput t2 = turning;
            t2.HisAtaDeg = 120f;
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in t2, isWvr: true));
            t2 = turning;
            t2.Range = 5500f;
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in t2, isWvr: true));
            t2 = turning;
            t2.LocalRisk = 0.8f;
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in t2, isWvr: true));
            t2 = turning;
            t2.OffMissionSeconds = 16f;
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in t2, isWvr: true));

            // Off-mission cap: > 15 s chasing a fighter at 3.5 km while still carrying primary AG -> drop WVR.
            var overTime = passingBandit;
            overTime.Range = 3500f;
            overTime.HisAtaDeg = 20f;
            overTime.OffMissionSeconds = 16f;
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in overTime, isWvr: true));

            // Point-blank survival (< 2 km, nose on us) still allowed even past 15 s.
            overTime.Range = 1500f;
            Assert.True(SelfDefencePolicy.AllowAirEngagement(in overTime, isWvr: true));
        }

        [Fact]
        public void BehaviorAudit_CleanLandingDespawn_NotClassifiedAsGroundImpact()
        {
            var alerts = new AuditAlert[3];

            // Stationary ground ejection after clean rollout (EW-25 Medusa #1936: rAlt 0, spd 0.01, mode none) -> NOT ground_impact.
            var state1 = new BehaviorAuditState();
            var card1 = new SortieScorecard { AirborneSeconds = 329f };
            var landedSample = new RecorderSample { Time = 498.5, RadarAlt = 0f, Speed = 0.01f, BrainMode = -1 };
            int n1 = BehaviorAudit.CheckDeath(state1, card1, 498.6, "ejected", in landedSample, true, alerts);
            for (int i = 0; i < n1; i++)
            {
                Assert.NotEqual("ground_impact", alerts[i].Check);
            }

            // Flying CFIT (Q-4D Hammerhead #1964: rAlt 2.3, spd 84.3, mode bvr, pilot dead) -> MUST be ground_impact.
            var state2 = new BehaviorAuditState();
            var card2 = new SortieScorecard { AirborneSeconds = 45f };
            var cfitSample = new RecorderSample { Time = 350.4, RadarAlt = 2.3f, Speed = 84.3f, BrainMode = (int)BrainMode.Bvr };
            int n2 = BehaviorAudit.CheckDeath(state2, card2, 350.4, "pilot dead", in cfitSample, true, alerts);
            Assert.True(n2 >= 1);
            Assert.Equal("ground_impact", alerts[0].Check);
        }

        [Fact]
        public void BfmStick_HighEffortLowSpeed_CapsPullToPreventHammerheadStall()
        {
            var state = default(BfmStickState);
            var inp = new BfmStickInput
            {
                BodyDir = new Vec3(0f, 100f, 20f), // hard pull up
                BodyUp = new Vec3(0f, 1f, 0f),
                LocalAngVel = default,
                Speed = 75f,
                VtDot = -5f,
                CornerSpeed = 170f,
                GLimit = 12f,
                Skill = 4f,
                Effort = 2.0f, // missile_defeat high effort
                Unload = false,
                FlatTurn = false,
                Dt = 0.02f,
            };
            BfmStick.Step(in inp, ref state, out float pitch, out _, out _);
            // Negative pitch is nose-up pull; near-stall cap must keep |pitch| well below full -1.0 stick.
            Assert.True(pitch > -0.80f, "Expected near-stall pull cap (< 0.80), got pitch=" + pitch);
        }

        [Fact]
        public void LowAltPolicy_PostTakeoffAndHighGUcav_RaisesSafeFloor()
        {
            float normalFighter = LowAltPolicy.TargetRadarAlt(200f, 9f, 60f, 8f, false, false, false, false);
            float postTakeoffUcav = LowAltPolicy.TargetRadarAlt(95f, 12f, 60f, 7f, false, false, false, false);
            Assert.True(postTakeoffUcav > normalFighter + 40f,
                "Expected post-takeoff 12G UCAV floor (" + postTakeoffUcav + ") > normal fighter (" + normalFighter + ") + 40m");
        }

        [Fact]
        public void ModeArbiter_DefaultGraceSeconds_HoldsMissileDefeatAgainstMultiMissileFlipFlop()
        {
            var arbiter = new ModeArbiter();
            ArbiterTuning tuning = ArbiterTuning.Default;
            Assert.True(tuning.GraceSeconds >= 1.5f);

            int mslMask = BrainModes.Bit(BrainMode.MissileDefeat) | BrainModes.Bit(BrainMode.Bvr);
            Assert.True(arbiter.Resolve(mslMask, 10.0, in tuning, out _));
            Assert.Equal(BrainMode.MissileDefeat, arbiter.Current);

            // Missile drops lock 0.8 s later: GraceSeconds holds MissileDefeat so rapid salvos do not flip-flop.
            int bvrOnly = BrainModes.Bit(BrainMode.Bvr);
            Assert.False(arbiter.Resolve(bvrOnly, 10.8, in tuning, out _));
            Assert.Equal(BrainMode.MissileDefeat, arbiter.Current);

            // After 1.6 s with no missile, cleanly drops back to BVR.
            Assert.True(arbiter.Resolve(bvrOnly, 11.6, in tuning, out _));
            Assert.Equal(BrainMode.Bvr, arbiter.Current);
        }
    }
}
