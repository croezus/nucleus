using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>
    /// The three guns fights a player won against a KR-67 on 0.22.45, 2026-12-25 (open-issues V23–V27). Measured over all fights of the day at
    /// 160–200 m/s and full power: 15° AoA turns 20.3°/s at no loss of speed, 30° turns 17.8°/s and loses 9 m/s every second.
    /// </summary>
    public sealed class PvpAlphaTests
    {
        private static float Pull(float alpha, float cap, float effort = 2f)
        {
            var inp = new BfmStickInput
            {
                BodyDir = new Vec3(0f, 1f, 0.2f), BodyUp = new Vec3(0f, 1f, 0f), Speed = 170f, CornerSpeed = 170f, GLimit = 9f,
                Skill = 3.5f, Effort = effort, Dt = 0.02f, Alpha = alpha, AlphaCap = cap,
            };
            var st = new BfmStickState();
            BfmStick.Step(in inp, ref st, out float pitch, out _, out _);
            return -pitch;
        }

        // ---- V23: no more angle of attack than the turn can use

        [Fact]
        public void PullEasesAtTheBestTurnAngle()
        {
            Assert.True(Pull(8f, 18f) > 0.95f);
            Assert.InRange(Pull(18f, 18f), 0.4f, 0.6f); // about the rate of the steady turn
            Assert.InRange(Pull(30f, 18f), -0.05f, 0.05f);
            Assert.True(Pull(30f, 0f) > 0.95f); // no cap outside a dogfight
        }

        [Fact]
        public void AngleLimitFollowsTheManoeuvre()
        {
            float turn = BfmStick.AlphaCapFor(27f, 1.5f, false, 1f, 3.5f);
            float hard = BfmStick.AlphaCapFor(27f, 2f, false, 1f, 3.5f);
            float shot = BfmStick.AlphaCapFor(27f, 2f, true, 1f, 3.5f);
            Assert.InRange(turn, 16f, 19f);
            Assert.InRange(hard, 19f, 22f);
            Assert.InRange(shot, 27f, 32f);
            Assert.Equal(hard, BfmStick.AlphaCapFor(27f, 2f, true, 0.7f, 3.5f), 2); // too slow for the snap
            Assert.True(BfmStick.AlphaCapFor(27f, 1.5f, false, 1f, 0f) > turn + 5f); // a rookie overpulls
        }

        [Fact]
        public void DogfightSnapIsShortAndNeedsSpeed()
        {
            AssistTuning t = AssistPolicy.InDogfight(AssistTuning.Default);
            var i = new AssistInput
            {
                Requested = true, QRatio = 0.6f, SpeedRatio = 0.7f, RadarAlt = 3000f, MinAltitude = 300f, BloodPressure = 1f, Now = 10f,
                AllowPostStall = false,
            };
            Assert.False(AssistPolicy.Decide(in i, in t)); // 140524 t 56: assist off at 120 m/s of 166
            i.SpeedRatio = 0.92f;
            Assert.True(AssistPolicy.Decide(in i, in t));
            i.CurrentlyOff = true;
            i.LastSwitchAt = 8.4f;
            Assert.False(AssistPolicy.Decide(in i, in t)); // 3 s cost 23-30 m/s
        }

        // ---- V24: thrust pushes forward

        [Fact]
        public void NozzlesStayBackInADogfight()
        {
            Assert.False(TvcController.AssistInDogfight(false, 120f, 169f, 20f)); // 140524 t 57-65: 119 -> 26 m/s at full power
            Assert.False(TvcController.AssistInDogfight(true, 100f, 169f, 15f));
            Assert.False(TvcController.AssistInDogfight(true, 130f, 169f, 30f));
            Assert.True(TvcController.AssistInDogfight(true, 130f, 169f, 15f));
        }

        // ---- V25: no climb after a hanging player

        private static BfmSituation Hanging(float range, float own, float his, float up, float hisAta = 110f) => new BfmSituation
        {
            Range = range, Ata = 12f, HisAta = hisAta, OwnSpeed = own, HisSpeed = his, Corner = 180f, TurnRadius = 1100f, RadarAlt = 2500f,
            HeightDiff = up,
        };

        [Fact]
        public void NoPassAtAPlayerFarAbove()
        {
            BfmSituation s = Hanging(2230f, 162f, 80f, 1778f); // 140210 t 35-50: 16 s straight up to him at 160 m/s, then past his nose
            Assert.Equal(SlowPhase.Extend, Bfm.NextSlow(SlowPhase.Slash, in s, 190f));
            Assert.Equal(SlowPhase.Extend, Bfm.NextSlow(SlowPhase.Extend, in s, 190f));
            s = Hanging(2230f, 250f, 80f, 1000f);
            Assert.Equal(SlowPhase.Slash, Bfm.NextSlow(SlowPhase.Extend, in s, 190f)); // speed enough for the climb
            s = Hanging(2230f, 190f, 80f, -300f);
            Assert.Equal(SlowPhase.Slash, Bfm.NextSlow(SlowPhase.Extend, in s, 190f));
        }

        // ---- V26: a slow jink goes down

        [Fact]
        public void SlowJinkUsesTheHeight()
        {
            var side = new Vec3(1f, 0f, 0f);
            Assert.True(GunsLogic.SlowJinkDir(side, 105f, 169f, 1200f).Y < -0.5f);
            Assert.Equal(0f, GunsLogic.SlowJinkDir(side, 105f, 169f, 400f).Y, 3); // no height to give
            Assert.Equal(0f, GunsLogic.SlowJinkDir(side, 170f, 169f, 1200f).Y, 3);
        }

        // ---- V27: the head-on shot starts as far as the bullets carry

        [Fact]
        public void HeadOnFireStartsFurtherOut()
        {
            Assert.InRange(GunsLogic.ClosingFireRange(1200f, 2000f, 540f, 1000f), 1700f, 1850f);
            Assert.Equal(1200f, GunsLogic.ClosingFireRange(1200f, 2000f, 100f, 1000f), 1); // a turning fight
            Assert.Equal(1500f, GunsLogic.ClosingFireRange(1200f, 1500f, 540f, 1000f), 1);
        }

        [Fact]
        public void HeadOnBurstGoesOnUntilTheBreak()
        {
            Assert.True(GunsLogic.KeepFiring(1.2f, 1.1f, 1300f, 0.9f, 540f));
            Assert.False(GunsLogic.KeepFiring(1.2f, 1.1f, 1300f, 0.9f, 100f));
            Assert.False(GunsLogic.KeepFiring(2.5f, 1.1f, 1300f, 0.9f, 540f));
        }

        // ---- V17: the turn after the pass at full power

        [Fact]
        public void NoIdleInTheTurnAt230()
        {
            var s = new BfmSituation { Range = 1840f, Ata = 60f, HisAta = 75f, OwnSpeed = 230f, HisSpeed = 258f, Corner = 186f, TurnRadius = 1100f };
            Assert.True(Bfm.KeepEnergy(1.08f * 186f, in s, 400f, true) > 245f); // 140210 t 17-19, 140524 t 16-18: throttle 0
        }
    }
}
