using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>
    /// Situations of the two guns fights FS-20 (player) against KR-67 on 0.22.44, 2026-12-25 (open-issues V17–V21): traces 132651 and 132822.
    /// </summary>
    public sealed class PvpEnergyTests
    {
        private static BfmSituation S(float range, float ata, float hisAta, float own, float his, float corner = 166f, float closure = 0f) => new BfmSituation
        {
            Range = range, Ata = ata, HisAta = hisAta, OwnSpeed = own, HisSpeed = his, Corner = corner, Closure = closure,
            TurnRadius = 1100f, RadarAlt = 1500f, HasTvc = true, ThrustToWeight = 1.39f,
        };

        // ---- V17: no braking while he is faster or far

        [Fact]
        public void NoIdleBehindAFasterPlayer()
        {
            BfmSituation s = S(2180f, 27f, 111f, 197f, 330f, 173f); // 132651 t 36: throttle 0 for 16 s
            Assert.True(Bfm.KeepEnergy(1.05f * 173f, in s, 400f, false) > 220f);
        }

        [Fact]
        public void TurnAfterThePassKeepsPowerAgainstAFasterPlayer()
        {
            BfmSituation s = S(1000f, 139f, 139f, 219f, 280f, 191f); // 132651 t 11.7: throttle 0.2, 254 -> 210 m/s
            // 0.22.46: was 222-232 (1.2 of corner). Measured: 230 m/s at 8.2 G turns as fast as 190 m/s at 6.5 G, so the lower cap only gave speed away.
            Assert.InRange(Bfm.KeepEnergy(1.08f * 191f, in s, 400f, true), 255f, 270f);
        }

        [Fact]
        public void SpeedStaysAsAskedAgainstASlowerPlayerAndInARadiusFight()
        {
            BfmSituation s = S(900f, 40f, 100f, 200f, 150f, 170f);
            Assert.Equal(183f, Bfm.KeepEnergy(183f, in s, 400f, false), 1);
            s = S(700f, 50f, 70f, 180f, 250f, 170f);
            Assert.Equal(143f, Bfm.KeepEnergy(143f, in s, 400f, false), 1); // one-circle: slow on purpose
            s = S(2200f, 20f, 110f, 197f, 330f, 173f);
            Assert.Equal(205f, Bfm.KeepEnergy(180f, in s, 205f, false), 1); // never above the top speed
        }

        // ---- V18: get the speed back while there is time

        [Fact]
        public void SlowBotUnloadsWhileThePlayerIsFar()
        {
            BfmSituation s = S(2836f, 85f, 58f, 134f, 297f, 162f); // 132822 t 432.8
            Assert.True(Bfm.RegainSpeed(false, in s));
            s.OwnSpeed = 160f;
            Assert.True(Bfm.RegainSpeed(true, in s)); // goes on to corner speed
            s.OwnSpeed = 172f;
            Assert.False(Bfm.RegainSpeed(true, in s));
            s = S(1500f, 85f, 20f, 145f, 297f, 162f);
            Assert.False(Bfm.RegainSpeed(true, in s)); // he is back: turn
        }

        [Fact]
        public void NoUnloadInFrontOfHisGunOrWithAShot()
        {
            BfmSituation s = S(626f, 79f, 17f, 132f, 220f);
            Assert.False(Bfm.RegainSpeed(false, in s));
            s = S(900f, 25f, 130f, 120f, 150f);
            Assert.False(Bfm.RegainSpeed(false, in s)); // our shot
            s = S(1000f, 50f, 125f, 145f, 200f);
            Assert.False(Bfm.RegainSpeed(false, in s)); // behind him: keep the angle
            s = S(2836f, 85f, 58f, 160f, 297f, 162f);
            Assert.False(Bfm.RegainSpeed(false, in s)); // fast enough
        }

        [Fact]
        public void SustainedPullGivesWayBelowCornerSpeed()
        {
            float At(float speed, float effort)
            {
                var inp = new BfmStickInput
                {
                    BodyDir = new Vec3(0f, 1f, 0.2f), BodyUp = new Vec3(0f, 1f, 0f), Speed = speed, CornerSpeed = 162f, GLimit = 9f,
                    Skill = 3.5f, Effort = effort, Dt = 0.02f,
                };
                var st = new BfmStickState();
                BfmStick.Step(in inp, ref st, out float pitch, out _, out _);
                return -pitch;
            }
            Assert.InRange(At(130f, 1.5f), 0.4f, 0.62f); // 132822 t 424-478: 4 G at 14-20 deg AoA held 130 m/s
            Assert.True(At(155f, 1.5f) > 0.85f);
            Assert.True(At(130f, 2f) > 0.95f); // a break or the shot still gets everything
        }

        // ---- V19: shoot at a hanging player

        [Fact]
        public void NearShotAtAHangingPlayerIsTaken()
        {
            BfmSituation s = S(585f, 24f, 44f, 152f, 62f, 170f); // 132651 t 55: the bot flew 1.9 km away instead
            Assert.Equal(SlowPhase.Slash, Bfm.NextSlow(SlowPhase.None, in s, 190f));
            s.HisAta = 18f;
            Assert.Equal(SlowPhase.Extend, Bfm.NextSlow(SlowPhase.None, in s, 190f)); // his gun comes on first
            s = S(585f, 70f, 90f, 152f, 62f, 170f);
            Assert.Equal(SlowPhase.Extend, Bfm.NextSlow(SlowPhase.None, in s, 190f)); // no shot within 2 s
        }

        [Fact]
        public void ExtensionEndsSoonerWithSpeed()
        {
            BfmSituation s = S(1300f, 171f, 51f, 187f, 65f, 171f);
            Assert.Equal(SlowPhase.Slash, Bfm.NextSlow(SlowPhase.Extend, in s, 190f));
            Assert.Equal(SlowPhase.Slash, Bfm.NextSlow(SlowPhase.Slash, in s, 190f)); // no way back to the extension at once
        }

        // ---- V20: one pull through the pass

        [Fact]
        public void PullKeepsItsPlaneThroughThePass()
        {
            var vel = new Vec3(0f, 0f, 180f);
            var pull = default(PullPlane);
            pull.Begin(vel, new Vec3(1f, 0f, 0f), new Vec3(0f, 1f, 0f));
            Vec3 d = pull.Dir(vel);
            Assert.True(d.X > 0.99f);
            d = pull.Dir(new Vec3(127f, 0f, 127f)); // 45 deg into the turn: still 90 deg ahead, the same way round
            Assert.InRange(d.X, 0.69f, 0.72f);
            Assert.InRange(d.Z, -0.72f, -0.69f);
        }

        [Fact]
        public void PullIsNeverAlongTheFlightPath()
        {
            // An attacker abeam: "90 deg out of his line of sight" is straight ahead, 0.4 G.
            var vel = new Vec3(0f, 0f, 180f);
            var pull = default(PullPlane);
            pull.Begin(vel, new Vec3(0f, 0.1f, 0.99f), new Vec3(0f, 1f, 0f));
            Assert.True(pull.Dir(vel).Y > 0.99f);
        }

        // ---- V21: cut the corner

        [Fact]
        public void TwoCircleTurnIsCutNotFollowed()
        {
            BfmSituation s = S(1024f, 47f, 110f, 176f, 215f, 163f); // 132822 t 116: lag, 40-55 deg off for 26 s
            Assert.Equal(PursuitMode.Lead, Bfm.SelectPursuit(BfmBranch.OffensiveClose, in s));
            s = S(1024f, 47f, 85f, 185f, 215f, 163f);
            Assert.Equal(PursuitMode.Lead, Bfm.SelectPursuit(BfmBranch.OffensiveClose, in s));
        }

        [Fact]
        public void FastBotStillLagsBehindASlowPlayer()
        {
            BfmSituation s = S(900f, 25f, 100f, 230f, 160f, 180f, 50f);
            Assert.Equal(PursuitMode.Lag, Bfm.SelectPursuit(BfmBranch.OffensiveClose, in s));
        }

        // ---- tracker #113 (0.22.87)

        private static float JinkPull(bool through)
        {
            double a = 150.0 * Math.PI / 180.0; // the new plane is 150 deg of roll away, the point 73 deg off the nose
            var inp = new BfmStickInput
            {
                BodyDir = new Vec3((float)Math.Sin(a), (float)Math.Cos(a), 0.3f), BodyUp = new Vec3(0f, 1f, 0f), Speed = 200f, CornerSpeed = 165f, GLimit = 9f,
                Skill = 3.5f, Effort = 2f, Dt = 0.02f, ThroughRoll = through,
            };
            var st = new BfmStickState();
            BfmStick.Step(in inp, ref st, out float pitch, out _, out _);
            return -pitch;
        }

        [Fact]
        public void JinkPullsThroughTheRoll()
        {
            Assert.True(JinkPull(true) >= 0.59f);
            Assert.InRange(JinkPull(false), 0.3f, 0.36f); // everything else rolls first
        }

        [Fact]
        public void BehindATurningTargetTheSpeedFitsTheCircle()
        {
            // 172826 t 36: 260 m/s, 840 m, nose 45 deg off, range opening slowly.
            float v = Dogfight.CircleSpeed(290f, 840f, 55f, -30f, 164f, 9f);
            Assert.InRange(v, 1.1f * 164f, 1.3f * 164f);
            Assert.Equal(1.1f * 164f, Dogfight.CircleSpeed(290f, 400f, 80f, 0f, 164f, 9f), 1); // never below 1.1 of corner
            Assert.Equal(170f, Dogfight.CircleSpeed(170f, 840f, 55f, -30f, 164f, 9f), 1); // only ever lowers it
        }

        [Fact]
        public void ARunnerIsChasedAtFullSpeed()
        {
            Assert.Equal(400f, Dogfight.CircleSpeed(400f, 1000f, 50f, -103f, 164f, 9f)); // V45
            Assert.Equal(400f, Dogfight.CircleSpeed(400f, 2000f, 50f, 0f, 164f, 9f)); // V17
            Assert.Equal(400f, Dogfight.CircleSpeed(400f, 700f, 10f, 0f, 164f, 9f)); // nearly on him
        }

        /// <summary>Mean time until the nose is within 35 deg of a target in a steady turn, 432 starts: 5.1 s, 6.0 s before.</summary>
        [Fact]
        public void NoseComesOnATurningTarget()
        {
            float sum = 0f;
            int n = 0;
            foreach (float v in new[] { 180f, 220f, 255f, 290f })
            foreach (float his in new[] { 150f, 180f, 210f, 240f })
            foreach (float off in new[] { 40f, 50f, 60f })
            foreach (float range in new[] { 750f, 1000f, 1300f })
            foreach (float g in new[] { 5f, 6.5f, 8f })
            {
                float rate = (float)(Math.Sqrt(g * g - 1f) * 9.81 / his * 57.3);
                var pos = new Vec3(0f, 2500f, 0f);
                var d = new DuelSim
                {
                    Pos = pos, Vel = new Vec3(0f, 0f, v), HisPos = pos + Vec3.RotateY(new Vec3(0f, 0f, 1f), off) * range,
                    HisVel = Vec3.RotateY(new Vec3(0f, 0f, 1f), off + 40f) * his,
                };
                float t = 0f;
                while (t < 40f && Geometry.OffNose(d.Pos, d.Vel.Normalized, d.HisPos) >= 35f)
                {
                    d.Run(DuelSim.Dt * 1.01f, (_, p, x) => Vec3.RotateY(x, rate * DuelSim.Dt));
                    t += DuelSim.Dt;
                }
                sum += t;
                n++;
            }
            Assert.True(sum / n < 5.5f, "mean " + sum / n);
        }
    }
}
