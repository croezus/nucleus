using Nucleus.Pure.Brain;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>
    /// Situations of the five guns fights a player won against a KR-67 on 2026-12-25 (open-issues V8–V16); numbers from Tacview.
    /// </summary>
    public sealed class PvpAceTests
    {
        private static BfmSituation HeadOn(float range, float own, float his) => new BfmSituation
        {
            Range = range, Ata = 8f, HisAta = 5f, HeadingDelta = 172f, OwnSpeed = own, HisSpeed = his,
            Corner = 196f, TurnRadius = 900f, Closure = own + his, RadarAlt = 3900f, HasTvc = true,
        };

        // ---- V10: the head-on pass

        [Theory]
        [InlineData(1130f, false)] // our shot first
        [InlineData(850f, true)] // 130051: shot down at about 600 m, so the break must be under way before that
        [InlineData(600f, true)]
        public void AceLeavesHisGunLineBeforeTheHeadOnPass(float range, bool wantBreak)
        {
            Assert.Equal(wantBreak, GunsLogic.BreakHeadOn(range, 522f, 3f, 2000f, 1.5f, true, 3.5f));
        }

        [Fact]
        public void HeadOnBreakNeedsHisGunOnUsAndAFastPass()
        {
            Assert.False(GunsLogic.BreakHeadOn(700f, 522f, 40f, 2000f, 1.5f, true, 3.5f)); // his nose is elsewhere
            Assert.False(GunsLogic.BreakHeadOn(700f, 100f, 3f, 2000f, 1.5f, true, 3.5f)); // no pass, a turning fight
            Assert.False(GunsLogic.BreakHeadOn(700f, 522f, 3f, 0f, 1.5f, true, 3.5f)); // he has no gun
            Assert.False(GunsLogic.BreakHeadOn(700f, 522f, 3f, 2000f, 1.5f, true, 0f)); // a rookie flies on
        }

        [Fact]
        public void WithoutAnOwnShotTheBreakComesAtHisFireRange()
        {
            Assert.True(GunsLogic.BreakHeadOn(1150f, 522f, 3f, 2000f, 1.5f, false, 3.5f));
            Assert.True(GunsLogic.BreakHeadOn(1150f, 522f, 3f, 2000f, 12f, true, 3.5f));
            Assert.False(GunsLogic.BreakHeadOn(1300f, 522f, 3f, 2000f, 12f, true, 3.5f));
        }

        // ---- V10: what is a merge

        [Fact]
        public void FastHeadOnPassIsAMerge()
        {
            BfmSituation s = HeadOn(1800f, 250f, 280f);
            Assert.True(Bfm.IsMerge(in s, 190f, false));
            Assert.False(Bfm.IsMerge(in s, 190f, true)); // the gun attack goes on
        }

        [Fact]
        public void HangingTargetIsNoMerge()
        {
            BfmSituation s = HeadOn(524f, 135f, 46f); // 130111 t 113.6, speed ratio 2.9
            Assert.False(Bfm.IsMerge(in s, 190f, false));
            BfmSituation cross = HeadOn(1500f, 250f, 250f);
            cross.Closure = 120f;
            Assert.False(Bfm.IsMerge(in cross, 190f, false));
        }

        // ---- V11, V12: guns

        [Fact]
        public void AttackThatDoesNotComeOnAimIsLeft()
        {
            float since = float.NaN;
            Assert.False(GunsLogic.Hopeless(ref since, 25f, 10f));
            Assert.False(GunsLogic.Hopeless(ref since, 25f, 12.5f));
            Assert.True(GunsLogic.Hopeless(ref since, 25f, 13.1f)); // 125821: 12-40 deg off for up to 15 s
            Assert.False(GunsLogic.Hopeless(ref since, 9f, 13.2f)); // coming on
            Assert.False(GunsLogic.Hopeless(ref since, 25f, 14f)); // the clock starts again
        }

        [Fact]
        public void CloseBurstGoesOnWhileThePipperStaysNear()
        {
            Assert.True(GunsLogic.KeepFiring(1.5f, 1.2f, 350f, 0.8f));
            Assert.False(GunsLogic.KeepFiring(2.5f, 1.2f, 350f, 0.8f)); // off him
            Assert.False(GunsLogic.KeepFiring(1.5f, 1.2f, 350f, 1.3f)); // long enough
            Assert.False(GunsLogic.KeepFiring(1.5f, 1.2f, 700f, 0.8f)); // far: short bursts
        }

        [Fact]
        public void ToleranceFollowsTheSizeOfTheTarget()
        {
            Assert.InRange(GunsLogic.FireTolerance(6f, 500f), 0.7f, 0.9f); // 6 m at 500 m is 0.7 deg, was 1.1
            Assert.InRange(GunsLogic.FireTolerance(6f, 200f), 1.8f, 2.1f);
        }

        [Fact]
        public void FastCloseApproachGoesUpInsteadOfPast()
        {
            Assert.True(GunsLogic.Overshooting(200f, 80f, 10f, 1f));
            Assert.False(GunsLogic.Overshooting(200f, 80f, 1f, 1.5f)); // on aim: shoot first
            Assert.False(GunsLogic.Overshooting(200f, 30f, 10f, 1f));
            Assert.False(GunsLogic.Overshooting(400f, 80f, 10f, 1f));
        }

        // ---- V13: a player who hangs in post-stall

        private static BfmSituation Hanging(float range, float own, float his, float hisAta = 90f) => new BfmSituation
        {
            Range = range, Ata = 20f, HisAta = hisAta, OwnSpeed = own, HisSpeed = his, Corner = 196f, TurnRadius = 900f, RadarAlt = 3000f,
        };

        [Fact]
        public void HangingTargetIsFoughtWithSpeed()
        {
            BfmSituation s = Hanging(700f, 150f, 45f); // 125821 t 64: the bot slowed down and circled beside him
            Assert.Equal(SlowPhase.Extend, Bfm.NextSlow(SlowPhase.None, in s, 190f));
            s = Hanging(1600f, 160f, 45f);
            Assert.Equal(SlowPhase.Extend, Bfm.NextSlow(SlowPhase.Extend, in s, 190f)); // no speed yet
            s = Hanging(1700f, 215f, 45f);
            Assert.Equal(SlowPhase.Slash, Bfm.NextSlow(SlowPhase.Extend, in s, 190f));
            s = Hanging(2600f, 150f, 45f);
            Assert.Equal(SlowPhase.Slash, Bfm.NextSlow(SlowPhase.Extend, in s, 190f)); // far enough
            s = Hanging(700f, 215f, 45f);
            Assert.Equal(SlowPhase.Slash, Bfm.NextSlow(SlowPhase.Slash, in s, 190f)); // the shot
            s = Hanging(280f, 215f, 45f);
            Assert.Equal(SlowPhase.Extend, Bfm.NextSlow(SlowPhase.Slash, in s, 190f)); // and out
            s = Hanging(1000f, 215f, 45f, hisAta: 10f);
            Assert.Equal(SlowPhase.Extend, Bfm.NextSlow(SlowPhase.Slash, in s, 190f)); // his nose is on us
        }

        [Fact]
        public void NormalFightWhenHeHasSpeedAgain()
        {
            BfmSituation s = Hanging(900f, 215f, 130f);
            Assert.Equal(SlowPhase.None, Bfm.NextSlow(SlowPhase.Slash, in s, 190f));
            s = Hanging(900f, 215f, 110f);
            Assert.Equal(SlowPhase.Slash, Bfm.NextSlow(SlowPhase.Slash, in s, 190f)); // hysteresis
            Assert.Equal(SlowPhase.None, Bfm.NextSlow(SlowPhase.None, in s, 190f));
            s = Hanging(900f, 120f, 90f);
            Assert.Equal(SlowPhase.None, Bfm.NextSlow(SlowPhase.None, in s, 190f)); // both slow: scissors
            s = Hanging(900f, 215f, 45f);
            Assert.Equal(SlowPhase.None, Bfm.NextSlow(SlowPhase.Slash, in s, 0f)); // not a fighter
        }

        // ---- V15, V16: missiles

        [Fact]
        public void OneIrShotMakesAHeadOnPlayerDefend()
        {
            // Ticket #80, VT-7 #2609: pk 0.11-0.15 against 0.19, no shot in the whole approach.
            Assert.True(ShotPk.Pressure(3000f, 10f, 0.12f, 0, 4, 100f));
            Assert.False(ShotPk.Pressure(3000f, 10f, 0.12f, 1, 4, 100f)); // one is in the air
            Assert.False(ShotPk.Pressure(3000f, 10f, 0.12f, 0, 1, 100f)); // the last one waits for a real shot
            Assert.False(ShotPk.Pressure(3000f, 90f, 0.12f, 0, 4, 100f)); // he is not pointing at us
            Assert.False(ShotPk.Pressure(6000f, 10f, 0.12f, 0, 4, 100f));
            Assert.False(ShotPk.Pressure(3000f, 10f, 0.04f, 0, 4, 100f)); // hopeless
            Assert.False(ShotPk.Pressure(3000f, 10f, 0.12f, 0, 4, 12f)); // one per pass
        }

        [Fact]
        public void TargetThatStillFightsIsShotAgainSoon()
        {
            Assert.True(BdaRules.StillFighting(true, 2.6f, 0f, 0f, true));
            Assert.False(BdaRules.StillFighting(true, 2.0f, 0f, 0f, true)); // look first
            Assert.False(BdaRules.StillFighting(true, 2.6f, 0f, 0.05f, true)); // parts came off
            Assert.False(BdaRules.StillFighting(true, 2.6f, 0f, 0f, false)); // flies straight on
            Assert.False(BdaRules.StillFighting(false, 2.6f, 0f, 0f, true)); // BVR keeps the full look
        }

        [Fact]
        public void DefensivePumpWaitsForTheOwnRadarMissile()
        {
            // Ticket #80, FS-20 #2511 t 1440.7: range 16050, DOR 19831, own missile not on its own seeker yet.
            Assert.False(BvrProfile.DefensivePump(16050f, 19831f, 20000f, true, 9000f));
            Assert.True(BvrProfile.DefensivePump(16050f, 19831f, 20000f, false, 9000f));
            Assert.True(BvrProfile.DefensivePump(8500f, 19831f, 20000f, true, 9000f)); // inside MAR
        }

        // ---- V9: energy in the turn

        [Theory]
        [InlineData(900f, 30f, true)] // the last degrees to the shot
        [InlineData(1900f, 30f, false)] // 2200 m was the old limit: AoA jumped from 15 to 32 deg there
        [InlineData(900f, 95f, false)] // a sustained turn: the fly-by-wire turns as fast and keeps the speed
        [InlineData(900f, 5f, false)] // on aim: assist on for the shot
        public void AssistOffOnlyToBringTheNoseOn(float range, float ata, bool off)
        {
            Assert.Equal(off, AssistPolicy.NoseSnap(range, ata, 1200f, 12f, 55f));
        }

        [Fact]
        public void NoOneCircleAgainstMoreEnergy()
        {
            BfmSituation s = HeadOn(300f, 190f, 275f); // after the pass of 125603
            s.Corner = 220f;
            Assert.NotEqual(MergeChoice.OneCircle, Bfm.Merge(in s, 0.15f, 0.99, 0.01, 0.01, 0.01, out _));
        }

        // ---- V14: departure

        [Fact]
        public void AlphaCeilingComesBackToTheLimiterWhenSlow()
        {
            float slow = AssistLimiter.AlphaCeiling(27f, 6f, true, true, 85f, 196f, wantKillPull: true); // 130111: 37 -> 89 deg at 85 m/s
            Assert.InRange(slow, 27f, 32f);
            Assert.True(AssistLimiter.AlphaCeiling(27f, 6f, true, true, 130f, 196f, wantKillPull: true) > 45f);
        }

        [Fact]
        public void DepartedAircraftPushesTheNoseBack()
        {
            // The game's signs: a nose above the flight path has a negative alpha, a push is a positive stick.
            Assert.True(AssistLimiter.Recovery(-60f, 0f, 85f, 196f, 9f, 0.19f) > 0.9f);
            Assert.True(AssistLimiter.Recovery(60f, 0f, 85f, 196f, 9f, 0.19f) < -0.9f);
            Assert.False(AssistLimiter.Departed(false, -40f, 45f));
            Assert.True(AssistLimiter.Departed(false, -50f, 45f));
            Assert.True(AssistLimiter.Departed(true, -35f, 45f)); // until the wing flies again
            Assert.False(AssistLimiter.Departed(true, -28f, 45f));
        }
    }
}
