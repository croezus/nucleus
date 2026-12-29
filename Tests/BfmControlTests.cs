using System;
using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    public class BfmStickTests
    {
        private static BfmStickInput BaseInput() => new BfmStickInput
        {
            BodyDir = new Vec3(0f, 1f, 1f), // 45° above nose
            BodyUp = new Vec3(0f, 1f, 0f),
            LocalAngVel = Vec3.Zero,
            Speed = 180f,
            VtDot = 0f,
            CornerSpeed = 180f,
            GLimit = 9f,
            Skill = 1f,
            Effort = 1f,
            Unload = false,
            Dt = 0.02f,
        };

        /// <summary>Pitch-plane loop: a point turning at a constant rate, the aircraft as a first-order rate response. Returns the final error, deg.</summary>
        private static float TrackingLag(float pointRateDeg, bool lead, float startErrDeg = 20f)
        {
            const float dt = 0.02f;
            const float d2r = (float)Math.PI / 180f;
            var state = new BfmStickState();
            var rate = new DirectionRate();
            BfmStickInput inp = BaseInput();
            inp.Skill = 3.5f;
            inp.LeadRate = lead;
            float maxRate = BfmStick.MaxPitchRateDeg(inp.Speed, inp.CornerSpeed, inp.GLimit);
            float nose = 0f, q = 0f, point = startErrDeg;
            for (int i = 0; i < 750; i++)
            {
                point += pointRateDeg * dt;
                var world = new Vec3(0f, (float)Math.Sin(point * d2r), (float)Math.Cos(point * d2r));
                Vec3 omega = rate.Step(world, 1u, dt);
                float err = (point - nose) * d2r;
                inp.BodyDir = new Vec3(0f, (float)Math.Sin(err), (float)Math.Cos(err));
                inp.LocalAngVel = new Vec3(-q * d2r, 0f, 0f);
                inp.TrackRateUp = -omega.X / d2r;
                BfmStick.Step(in inp, ref state, out float pitch, out float _, out float _);
                q += (-pitch * maxRate - q) * dt / 0.25f;
                nose += q * dt;
            }
            return point - nose;
        }

        [Theory]
        [InlineData(12f)]
        [InlineData(16f)]
        public void LeadRateRemovesTheTrackingLag(float pointRateDeg)
        {
            float without = TrackingLag(pointRateDeg, false);
            float with = TrackingLag(pointRateDeg, true);
            Assert.True(without > 10f, $"proportional pull trails the point, got {without:0.0}");
            Assert.True(Math.Abs(with) < FineTrack.EnterDeg, $"the lead brings the nose into fine tracking, got {with:0.0}");
        }

        [Fact]
        public void TrackRateIsIgnoredWithoutTheLeadFlag()
        {
            BfmStickInput inp = BaseInput();
            inp.BodyDir = new Vec3(0f, 0.3f, 1f);
            var a = new BfmStickState();
            var b = new BfmStickState();
            BfmStick.Step(in inp, ref a, out float p0, out float r0, out float _);
            inp.TrackRateUp = 15f;
            BfmStick.Step(in inp, ref b, out float p1, out float r1, out float _);
            Assert.Equal(p0, p1);
            Assert.Equal(r0, r1);
        }

        [Fact]
        public void DirectionRateRestartsOnANewTargetAndBoundsJumps()
        {
            var rate = new DirectionRate();
            rate.Step(new Vec3(0f, 0f, 1f), 1u, 0.02f);
            Assert.True(rate.Step(new Vec3(1f, 0f, 0f), 1u, 0.02f).Length <= DirectionRate.MaxRate);
            Assert.True(rate.Omega.Y > 0f); // turning right = positive about the up axis, as Unity's angularVelocity
            Assert.Equal(0f, rate.Step(new Vec3(0f, 0f, 1f), 2u, 0.02f).Length);
        }

        [Fact]
        public void FlatTurnBanksTowardTargetBehindInsteadOfPullingUp()
        {
            var state = new BfmStickState();
            BfmStickInput inp = BaseInput();
            inp.FlatTurn = true;
            inp.BodyDir = new Vec3(0.3f, 0.6f, -1f); // behind, high and slightly right
            for (int i = 0; i < 5; i++)
            {
                BfmStick.Step(in inp, ref state, out float _, out float _, out float _);
            }
            BfmStick.Step(in inp, ref state, out float p, out float r, out float _);
            Assert.True(r > 0.5f, "rolls right toward the target's horizontal side");
            Assert.True(p > -0.6f, "pull is held back until the bank is set");

            // Bank at the flat-turn angle (≈ 82° for 9 G): the controller holds it and pulls ≈ 0.85.
            var held = new BfmStickState();
            float bank = (float)(Math.Acos(1.0 / (0.85 * 9.0)));
            inp.BodyUp = new Vec3(-(float)Math.Sin(bank), (float)Math.Cos(bank), 0f);
            for (int i = 0; i < 10; i++)
            {
                BfmStick.Step(in inp, ref held, out float _, out float _, out float _);
            }
            BfmStick.Step(in inp, ref held, out float p2, out float r2, out float _);
            Assert.InRange(r2, -0.15f, 0.15f);
            Assert.InRange(p2, -0.9f, -0.75f);
        }

        [Fact]
        public void FlatTurnOffOrTargetAheadKeepsLiftVectorControl()
        {
            BfmStickInput inp = BaseInput();
            inp.BodyDir = new Vec3(0.3f, 0.6f, -1f);
            var off = new BfmStickState();
            BfmStick.Step(in inp, ref off, out float pOff, out float rOff, out float _);
            var on = new BfmStickState();
            inp.FlatTurn = true;
            BfmStick.Step(in inp, ref on, out float pOn, out float rOn, out float _);
            Assert.True(pOn > pOff + 0.2f, "flat turn pulls less than the lift-vector pull while banking up");

            // Target ahead of the 3/9 line: identical with and without the flat turn.
            inp.BodyDir = new Vec3(0.3f, 0.6f, 1f);
            var a = new BfmStickState();
            var b = new BfmStickState();
            BfmStick.Step(in inp, ref a, out float pa, out float ra, out float _);
            inp.FlatTurn = false;
            BfmStick.Step(in inp, ref b, out float pb, out float rb, out float _);
            Assert.Equal(pa, pb);
            Assert.Equal(ra, rb);
        }

        [Fact]
        public void FlatTurnSkippedInTheVertical()
        {
            BfmStickInput inp = BaseInput();
            inp.FlatTurn = true;
            inp.BodyDir = new Vec3(0.3f, 0.6f, -1f);
            inp.BodyUp = new Vec3(0f, 0.5f, 0.866f); // nose 60° up
            Assert.False(BfmStick.FlatTurnApplies(in inp, 120f));
            inp.BodyUp = new Vec3(0f, -1f, 0f); // inverted
            Assert.False(BfmStick.FlatTurnApplies(in inp, 120f));
            inp.BodyUp = new Vec3(0f, 1f, 0f);
            Assert.True(BfmStick.FlatTurnApplies(in inp, 120f));
            Assert.False(BfmStick.FlatTurnApplies(in inp, 80f));
        }

        [Fact]
        public void PullsUpWhenTargetAboveNose()
        {
            var state = new BfmStickState();
            BfmStickInput inp = BaseInput();
            BfmStick.Step(in inp, ref state, out float p, out float r, out float y);
            Assert.True(p < -0.5f, "Negative pitch pulls nose up towards +y target");
            Assert.InRange(r, -0.05f, 0.05f);
            Assert.InRange(y, -0.05f, 0.05f);
        }

        [Fact]
        public void RollsRightWhenTargetToRight()
        {
            var state = new BfmStickState();
            BfmStickInput inp = BaseInput();
            inp.BodyDir = new Vec3(1f, 0f, 1f); // 45° right
            BfmStick.Step(in inp, ref state, out float p, out float r, out float _);
            Assert.True(r > 0.5f, "Positive roll swings lift vector right");
            Assert.True(p < 0f && p > -0.6f, "Pull is scaled down while roll error is 90°");
        }

        [Fact]
        public void NearHorizonJitterDoesNotWhipRoll()
        {
            // Small azimuth + tiny vertical jitter across the horizon (8° right, ±1° elevation) must produce consistent gentle right roll, never ±1.0 whips.
            var sUp = new BfmStickState();
            BfmStickInput inpUp = BaseInput();
            inpUp.BodyDir = new Vec3(0.14f, 0.015f, 1f);
            BfmStick.Step(in inpUp, ref sUp, out _, out float rUp, out _);

            var sDown = new BfmStickState();
            BfmStickInput inpDown = BaseInput();
            inpDown.BodyDir = new Vec3(0.14f, -0.015f, 1f);
            BfmStick.Step(in inpDown, ref sDown, out _, out float rDown, out _);

            Assert.True(rUp > 0f && rUp < 0.85f, $"expected gentle right roll, got {rUp}");
            Assert.True(rDown > 0f && rDown < 0.85f, $"expected gentle right roll below horizon too, got {rDown}");
            Assert.True(Math.Abs(rUp - rDown) < 0.35f, $"roll should not whip across horizon (up={rUp}, down={rDown})");
        }

        [Fact]
        public void PushesNegativeGWhenTargetSlightlyBelowNose()
        {
            var state = new BfmStickState();
            BfmStickInput inp = BaseInput();
            // ~7° directly below nose: should push (pitch > 0) rather than rolling 180°.
            inp.BodyDir = new Vec3(0f, -0.12f, 1f);
            BfmStick.Step(in inp, ref state, out float p, out float r, out float _);
            Assert.True(p > 0.1f, "Positive pitch pushes nose down");
            Assert.InRange(r, -0.1f, 0.1f);
        }

        [Fact]
        public void UnloadCommandsMildPushInsteadOfHardPull()
        {
            var state = new BfmStickState();
            BfmStickInput inp = BaseInput();
            inp.Unload = true;
            BfmStick.Step(in inp, ref state, out float p, out float _, out float _);
            Assert.True(p > -0.2f && p < 0.3f, "Unload avoids high-G pull");
        }

        [Fact]
        public void AceEasesPullBelowCornerSpeed()
        {
            var sFast = new BfmStickState();
            BfmStickInput fast = BaseInput();
            fast.Skill = 2f;
            fast.Speed = 180f;
            BfmStick.Step(in fast, ref sFast, out float pFast, out float _, out float _);

            var sSlow = new BfmStickState();
            BfmStickInput slow = BaseInput();
            slow.Skill = 2f;
            slow.Speed = 120f;
            slow.VtDot = -15f;
            BfmStick.Step(in slow, ref sSlow, out float pSlow, out float _, out float _);

            Assert.True(pSlow > pFast, "Slow ace eases pull (less negative pitch) to preserve corner energy");
        }

        [Fact]
        public void CommitsRollDirectionAcrossDeadSixSingularity()
        {
            var state = new BfmStickState();
            BfmStickInput inp = BaseInput();
            inp.BodyDir = new Vec3(0.05f, -0.05f, -1f); // dead-6, slightly right/below
            BfmStick.Step(in inp, ref state, out float _, out float r1, out float _);
            Assert.True(r1 > 0.5f, "Initial roll commits right");

            // Attacker weaves slightly left across dead-6: must NOT reverse roll direction.
            inp.BodyDir = new Vec3(-0.05f, -0.05f, -1f);
            BfmStick.Step(in inp, ref state, out float _, out float r2, out float _);
            Assert.True(r2 > 0.5f, "Roll stays committed right instead of reversing");
        }

        [Fact]
        public void CommandsFullSaturatedPullDuringMaxGTurn()
        {
            var state = new BfmStickState();
            BfmStickInput inp = BaseInput();
            inp.BodyDir = new Vec3(0f, 1f, 0.5f); // 63° above nose, aligned
            inp.LocalAngVel = new Vec3(-0.6f, 0f, 0f); // already pitching up at 0.6 rad/s
            inp.Speed = 200f; // above corner
            inp.VtDot = -20f; // bleeding speed hard
            inp.Skill = 2f;
            BfmStick.Step(in inp, ref state, out float p, out float _, out float _);
            Assert.Equal(-1f, p, 3);
        }

        [Fact]
        public void ReleasesRollCommitAndPullsFullWhenAlignedBehindTarget()
        {
            var state = new BfmStickState();
            BfmStickInput inp = BaseInput();
            // Start with rear-hemisphere target below belly (+150 deg roll error): latches right.
            inp.BodyDir = new Vec3(0.2f, -0.35f, -1f);
            BfmStick.Step(in inp, ref state, out float _, out float r1, out float _);
            Assert.True(r1 > 0.5f);

            // Jet rolls onto target so target is now above nose (+5 deg, then overshoots to -5 deg) while still ata ~160 deg.
            inp.BodyDir = new Vec3(0.03f, 0.35f, -1f);
            BfmStick.Step(in inp, ref state, out float _, out float _, out float _);
            inp.BodyDir = new Vec3(-0.03f, 0.35f, -1f);
            BfmStick.Step(in inp, ref state, out float pAligned, out float rAligned, out float _);

            Assert.True(pAligned < -0.9f, "Must command full pull once lift vector aligns, not wrap to 178 deg barrel roll");
            Assert.InRange(rAligned, -0.4f, 0.4f);
        }
    }

    public class ThrottleControllerTests
    {
        [Fact]
        public void AnticipatesDecelerationWithBurner()
        {
            var state = new ThrottleState();
            var inp = new ThrottleInput
            {
                Speed = 175f,
                VtDot = -20f, // bleeding speed fast in a 9G turn
                SpeedTarget = 180f,
                PitchStick = -1f,
                HasAirbrake = true,
                Dt = 0.02f,
            };
            float thr = ThrottleController.Step(in inp, ref state);
            Assert.Equal(1f, thr, 3);
        }

        [Fact]
        public void SeparatesIdleWithoutAirbrakeFromAirbrake()
        {
            var s1 = new ThrottleState();
            var moderateOver = new ThrottleInput
            {
                Speed = 205f, // -25 m/s error: idle without airbrake
                VtDot = 0f,
                SpeedTarget = 180f,
                HasAirbrake = true,
                Dt = 0.02f,
            };
            float thrIdle = ThrottleController.Step(in moderateOver, ref s1);
            Assert.Equal(ThrottleController.IdleNoBrake, thrIdle, 3);

            var s2 = new ThrottleState();
            var heavyOver = moderateOver;
            heavyOver.Speed = 240f; // -60 m/s error: idle + airbrake
            float thrBrake = ThrottleController.Step(in heavyOver, ref s2);
            Assert.Equal(0f, thrBrake, 3);
        }

        [Fact]
        public void ExplicitAirbrakeCommandsZeroThrottle()
        {
            var state = new ThrottleState();
            var inp = new ThrottleInput
            {
                Speed = 150f,
                SpeedTarget = 180f,
                WantAirbrake = true,
                HasAirbrake = true,
                Dt = 0.02f,
            };
            Assert.Equal(0f, ThrottleController.Step(in inp, ref state), 3);
        }

        [Fact]
        public void SuppressesAirbrakeDuringHardTurnButBrakesWingsLevelWhenOverspeed()
        {
            var state = new ThrottleState();
            var hardTurn = new ThrottleInput
            {
                Speed = 225f, // +45 m/s over corner
                VtDot = -20f, // bleeding hard in a turn
                SpeedTarget = 180f,
                PitchStick = -1f,
                HasAirbrake = true,
                Dt = 0.02f,
            };
            // Hard pull uses IdleNoBrake instead of popping airbrake mid-turn.
            Assert.Equal(ThrottleController.IdleNoBrake, ThrottleController.Step(in hardTurn, ref state), 3);

            // Wings-level overspeed still deploys airbrake.
            hardTurn.PitchStick = -0.1f;
            Assert.Equal(0f, ThrottleController.Step(in hardTurn, ref state), 3);
        }
    }

    public class TvcControllerTests
    {
        [Fact]
        public void StaysForwardAtHighSpeed()
        {
            var state = new TvcState();
            var inp = new TvcInput
            {
                HasDuctedThrust = true,
                SwivelLimitDeg = 120f,
                MaxReverseSpeed = 100f,
                Speed = 190f,
                CornerSpeed = 180f,
                RadarAlt = 1000f,
                MinAlt = 150f,
                PitchStick = -1f,
                AtaDeg = 50f,
                Skill = 1.5f,
                WantVectorAssist = true,
                Dt = 0.02f,
            };
            Assert.Equal(1f, TvcController.Step(in inp, ref state), 3);
        }

        [Fact]
        public void VectorsDownwardDuringLowSpeedPull()
        {
            var state = new TvcState();
            var inp = new TvcInput
            {
                HasDuctedThrust = true,
                SwivelLimitDeg = 120f,
                MaxReverseSpeed = 100f,
                Speed = 90f,
                CornerSpeed = 180f,
                RadarAlt = 1000f,
                MinAlt = 150f,
                PitchStick = -1f,
                AtaDeg = 45f,
                Skill = 2f,
                WantVectorAssist = true,
                Dt = 0.1f,
            };
            float axis = 1f;
            for (int i = 0; i < 10; i++)
            {
                axis = TvcController.Step(in inp, ref state);
            }
            Assert.True(axis < 0.78f && axis > 0.55f, "Nozzle swivels ~30-50° down for VIFFing at half corner speed");
        }

        [Fact]
        public void CommandsReverseBrakingOnOvershootDefence()
        {
            var state = new TvcState();
            var inp = new TvcInput
            {
                HasDuctedThrust = true,
                SwivelLimitDeg = 120f,
                MaxReverseSpeed = 120f,
                Speed = 95f,
                CornerSpeed = 180f,
                RadarAlt = 800f,
                MinAlt = 150f,
                Skill = 1f,
                WantReverse = true,
                Dt = 0.1f,
            };
            float axis = 1f;
            for (int i = 0; i < 10; i++)
            {
                axis = TvcController.Step(in inp, ref state);
            }
            Assert.Equal(0f, axis, 3);
        }
    }

    public class GroundAvoidAndAoaTests
    {
        [Fact]
        public void GroundAvoidOverridesInSteepLowDive()
        {
            var inp = new GroundAvoidInput
            {
                RadarAlt = 250f,
                MinAlt = 150f,
                Speed = 220f,
                VelY = -120f,
                BodyUp = new Vec3(0f, 1f, 0f),
                RollRateRight = 0f,
                GLimit = 9f,
            };
            float p = 0.5f, r = 0.5f, y = 0.2f, t = 0.2f;
            bool fired = GroundAvoid.Apply(in inp, ref p, ref r, ref y, ref t);
            Assert.True(fired);
            Assert.True(p < -0.5f, "Pulls up strongly when upright");
            Assert.True(t >= 0.9f);
        }

        [Fact]
        public void GroundAvoidDoesNotPullIntoGroundWhenInverted()
        {
            var inp = new GroundAvoidInput
            {
                RadarAlt = 250f,
                MinAlt = 150f,
                Speed = 200f,
                VelY = -100f,
                BodyUp = new Vec3(0.2f, -0.98f, 0f), // nearly inverted
                RollRateRight = 0f,
                GLimit = 9f,
            };
            float p = -1f, r = 0f, y = 0f, t = 0.5f;
            bool fired = GroundAvoid.Apply(in inp, ref p, ref r, ref y, ref t);
            Assert.True(fired);
            Assert.Equal(0f, p, 3);
            Assert.True(r > 0.5f, "Rolls upright before pulling");
        }

        private static GroundAvoidInput Dive(float ralt, float speed, float vy, float ay, float bankDeg)
        {
            float b = bankDeg * (float)Math.PI / 180f;
            return new GroundAvoidInput
            {
                RadarAlt = ralt,
                MinAlt = 60f,
                Speed = speed,
                VelY = vy,
                AccelY = ay,
                BodyUp = new Vec3((float)Math.Sin(b), (float)Math.Cos(b), 0f),
                RollRateRight = 0f,
                GLimit = 9f,
            };
        }

        [Fact]
        public void GroundAvoidFiresEarlyWhenTheDescentSteepens()
        {
            // Run 20261122_120952 #541 at 544.15 s: 500 m, 158 m/s, -63 m/s and steepening at -45 m/s² in a 6 G nose-low turn.
            Assert.True(GroundAvoid.Check(Dive(500f, 158f, -63f, -45f, 90f)).Fire);
            // The same state without the vertical acceleration (the 0.16.1 check) does not fire yet.
            Assert.False(GroundAvoid.Check(Dive(500f, 158f, -63f, 0f, 90f)).Fire);
            // #498 at 126.73 s: 318 m, 132 m/s, -70 m/s, steepening.
            Assert.True(GroundAvoid.Check(Dive(318f, 132f, -70f, -40f, 45f)).Fire);
        }

        [Fact]
        public void GroundAvoidQuietInLevelFlightAndHighDescent()
        {
            Assert.False(GroundAvoid.Check(Dive(300f, 150f, 0f, 0f, 0f)).Fire);
            Assert.False(GroundAvoid.Check(Dive(300f, 150f, 5f, -10f, 60f)).Fire);
            Assert.False(GroundAvoid.Check(Dive(2500f, 200f, -60f, -20f, 80f)).Fire);
        }

        private static GroundAvoidInput Level(float obstacleDist, float facing)
        {
            GroundAvoidInput inp = Dive(400f, 150f, 0f, 0f, 0f);
            inp.ObstacleDist = obstacleDist;
            inp.ObstacleFacing = facing;
            return inp;
        }

        [Fact]
        public void GroundAvoidPullsUpForAHillAhead()
        {
            GroundAvoidCheck near = GroundAvoid.Check(Level(600f, 1f));
            Assert.True(near.Fire);
            Assert.Equal(GroundAvoidTrigger.Terrain, near.Trigger);
            Assert.False(GroundAvoid.Check(Level(3000f, 1f)).Fire);
            Assert.False(GroundAvoid.Check(Level(float.PositiveInfinity, 0f)).Fire);

            var inp = Level(600f, 1f);
            float p = 0f, r = 0f, y = 0f, t = 0.5f;
            Assert.True(GroundAvoid.Apply(in inp, ref p, ref r, ref y, ref t));
            Assert.True(p <= -0.99f, "Full pull for a surface ahead when upright");
        }

        [Fact]
        public void GroundAvoidNeedsLessRoomForAGlancingSlope()
        {
            Assert.True(GroundAvoid.Check(Level(400f, 1f)).Fire);
            Assert.False(GroundAvoid.Check(Level(400f, 0.25f)).Fire);
        }

        [Fact]
        public void GroundAvoidKeepsPullingWhileRollingOutOfAModerateBank()
        {
            var inp = Dive(250f, 150f, -100f, -30f, 70f);
            float p = 0f, r = 0f, y = 0f, t = 0.5f;
            Assert.True(GroundAvoid.Apply(in inp, ref p, ref r, ref y, ref t));
            Assert.True(p < -0.3f, "Pulls during the roll while the lift vector is above the horizon");
            Assert.True(r > 0.5f, "Rolls back to upright");
        }

        [Fact]
        public void AutoAimRecovery_ReleasesWhenSafeAboveFloor_NoWingsLevelDeadlock()
        {
            // Reproduces 21.12 Bookmark #1 (VT-7 Vagrant #1676): ralt=322 m, vy=-41 m/s, GroundAvoidOn=true.
            // GroundAvoid.Check does not fire (AltPred ~301 m vs Needed ~180 m); holdRecovery must release immediately
            // instead of trapping the aircraft wings-level at near-zero pitch for 7+ seconds.
            var autoIn = new GroundAvoid.AutoAimInput
            {
                Base = Dive(322f, 263f, -41f, 0f, -5f),
                NosePitchDeg = -8f,
                PitchRateUp = 0.05f,
                MaxPitchRate = 0.9f,
                GroundAvoidOn = true,
            };
            GroundAvoid.AutoAimResult res = GroundAvoid.ComputeAutoAimRecovery(in autoIn);
            Assert.False(res.Override);
        }

        [Fact]
        public void AutoAimRecovery_LowAltHoldRecoveryPullsCleanlyWithoutDecay()
        {
            // Below hardFloor + 80 m while still descending: holdRecovery stays active and commands real pull-up (pdPull),
            // never decaying toward zero when GroundAvoid.Check is false.
            var baseIn = Dive(85f, 160f, -6f, 0f, 10f);
            baseIn.MinAlt = 45f;
            var autoIn = new GroundAvoid.AutoAimInput
            {
                Base = baseIn,
                NosePitchDeg = -4f,
                PitchRateUp = 0f,
                MaxPitchRate = 1.0f,
                GroundAvoidOn = true,
            };
            GroundAvoid.AutoAimResult res = GroundAvoid.ComputeAutoAimRecovery(in autoIn);
            Assert.True(res.Override);
            Assert.True(res.Pitch <= -0.5f, $"Expected strong pull-up in low-alt holdRecovery, got {res.Pitch}");
        }

        [Fact]
        public void AutoAimRecovery_EmergencyLowAltDoesNotChokeHighGJet()
        {
            // Reproduces 21.12 CFITs (Q-4D Hammerhead #1764 / FS-12 Revoker #1831): 12-G jet diving at 78 m AGL, vy=-33 m/s.
            // Must command strong emergency pull (>= 0.75) instead of being choked to 0.28 by gScale * rateScale.
            var baseIn = Dive(78f, 130f, -33f, -5f, 3f);
            baseIn.GLimit = 12f;
            baseIn.MinAlt = 45f;
            var autoIn = new GroundAvoid.AutoAimInput
            {
                Base = baseIn,
                NosePitchDeg = -6.5f,
                PitchRateUp = 0.15f,
                MaxPitchRate = 1.1f,
                GroundAvoidOn = true,
            };
            GroundAvoid.AutoAimResult res = GroundAvoid.ComputeAutoAimRecovery(in autoIn);
            Assert.True(res.Override);
            Assert.True(res.Pitch <= -0.75f, $"Expected emergency pull <= -0.75, got {res.Pitch}");
        }

        [Fact]
        public void AutoAimRecovery_MildHighAltDiveKeepsAntiPioScaling()
        {
            // High-G UCAV at 260 m AGL entering a steep dive (Check fires, but well above emergency floor 145 m):
            // anti-PIO scaling keeps initial pull moderate (not slammed to -1.0).
            var baseIn = Dive(260f, 195f, -65f, -35f, 0f);
            baseIn.GLimit = 12f;
            baseIn.MinAlt = 45f;
            var autoIn = new GroundAvoid.AutoAimInput
            {
                Base = baseIn,
                NosePitchDeg = -18f,
                PitchRateUp = 0.2f,
                MaxPitchRate = 1.1f,
                GroundAvoidOn = false,
            };
            GroundAvoid.AutoAimResult res = GroundAvoid.ComputeAutoAimRecovery(in autoIn);
            Assert.True(res.Override);
            Assert.True(res.Pitch < -0.15f && res.Pitch > -0.6f, $"Expected damped mild pull, got {res.Pitch}");
        }

        [Fact]
        public void PitchTvcGetsDeeperAlphaCeilingAtLowSpeed()
        {
            float std = AssistLimiter.AlphaCeiling(25f, 6f, false, true, 110f, 180f);
            float tvc = AssistLimiter.AlphaCeiling(25f, 6f, true, true, 110f, 180f);
            Assert.True(tvc >= std + 5f);
        }

        [Fact]
        public void BfmSelectsLagWhenFastAndHighYoYoWithExcessEnergy()
        {
            var s = new BfmSituation
            {
                Range = 900f,
                Ata = 25f,
                HisAta = 100f,
                OwnSpeed = 230f,
                HisSpeed = 160f,
                Corner = 180f,
                TurnRadius = 1200f,
                Closure = 50f,
                RadarAlt = 2000f,
                HasTvc = true,
            };
            Assert.Equal(PursuitMode.Lag, Bfm.SelectPursuit(BfmBranch.OffensiveClose, in s));
            Assert.True(Bfm.YoYoOffset(BfmBranch.OffensiveClose, in s) > 200f);
        }

        [Fact]
        public void HighEnergyDefensiveJetTurnsInsteadOfExtending()
        {
            var fast = new BfmSituation
            {
                Range = 3000f,
                Ata = 160f,
                HisAta = 15f,
                OwnSpeed = 280f, // 1.55x corner (Ifrit at 550 kt)
                HisSpeed = 230f,
                Corner = 180f,
                TurnRadius = 1700f,
            };
            Assert.False(Bfm.NotImmediatelyThreatened(in fast));

            BfmSituation slowFar = fast;
            slowFar.OwnSpeed = 120f; // 0.67x corner: genuinely low energy
            slowFar.Range = 4500f;   // > 2.5x TurnRadius (4250 m)
            Assert.True(Bfm.NotImmediatelyThreatened(in slowFar));

            // Inside 2.5x turn radius with attacker pointing at us (HisAta <= 95°): keep turning, do NOT extend straight away.
            slowFar.Range = 3500f;
            slowFar.HisAta = 50f;
            Assert.False(Bfm.NotImmediatelyThreatened(in slowFar));
        }

        [Fact]
        public void DetectsOneCircleVsTwoCircleByYawRateSign()
        {
            var s = new BfmSituation
            {
                Range = 1400f,
                HeadingDelta = 80f, // < 120 deg so yaw-rate sign decides
                OwnSpeed = 180f,
                HisSpeed = 180f,
                Corner = 200f,
                TurnRadius = 1000f,
                OwnYawRate = 0.25f,  // turning right
                HisYawRate = -0.25f, // turning left (nose-to-nose 1-circle)
            };
            Assert.True(Bfm.IsOneCircle(in s));
            Assert.Equal(176f, Bfm.SpeedTarget(BfmBranch.Neutral, in s, 400f), 1);

            s.HisYawRate = 0.25f; // same turn direction (nose-to-tail 2-circle)
            Assert.False(Bfm.IsOneCircle(in s));
            Assert.Equal(216f, Bfm.SpeedTarget(BfmBranch.Neutral, in s, 400f), 1);
        }

        [Fact]
        public void VerticalEggSpeedTargetsAndStallRecovery()
        {
            var s = new BfmSituation
            {
                Range = 1200f,
                Corner = 200f,
                TurnRadius = 1000f,
                OwnSpeed = 180f,
                HisSpeed = 180f,
                OwnPitch = 65f, // over the top apex
            };
            Assert.Equal(180f, Bfm.SpeedTarget(BfmBranch.OffensiveClose, in s, 400f), 1);

            s.OwnPitch = -35f;
            s.OwnPitchRate = 0.2f; // bottom of egg pitching up
            Assert.Equal(224f, Bfm.SpeedTarget(BfmBranch.OffensiveClose, in s, 400f), 1);

            s.OwnPitchRate = -0.1f; // backside diving
            Assert.Equal(210f, Bfm.SpeedTarget(BfmBranch.OffensiveClose, in s, 400f), 1);

            // Low-energy recovery: < 0.55x corner triggers Accel when not facing a close hot threat,
            // or when critically stalled (< 0.42x corner).
            s.OwnPitch = 15f;
            s.OwnSpeed = 105f;
            s.Ata = 90f;
            s.HisAta = 120f; // bandit not pointing at us
            Assert.Equal(BfmBranch.Accel, Bfm.Branch(in s));

            // Close hot bandit (HisAta < 70°, Range < 2.5 km) must NOT cause a mid-speed Accel unload that hands over our six.
            s.HisAta = 30f;
            Assert.NotEqual(BfmBranch.Accel, Bfm.Branch(in s));

            // Imminent kill pull (close, offensive, safe altitude) must NOT abort into Accel.
            s.Range = 700f;
            s.Ata = 25f;
            s.RadarAlt = 1500f;
            Assert.NotEqual(BfmBranch.Accel, Bfm.Branch(in s));
        }

        [Fact]
        public void JinksVaryInLengthBankAndSide()
        {
            Assert.Equal(1.6f, GunsLogic.JinkSeconds(0.0), 3);
            Assert.InRange(GunsLogic.JinkSeconds(0.999), 3.1f, 3.2f);

            var rng = new Random(7);
            int flipped = 0;
            float min = 999f, max = 0f;
            for (int i = 0; i < 4000; i++)
            {
                float roll = GunsLogic.RandomJinkRoll(i % 2 == 0, 40f, 200f, 180f, rng.NextDouble(), rng.NextDouble());
                flipped += roll > 0f ? 1 : 0; // the geometry says left (negative) here
                min = Math.Min(min, Math.Abs(roll));
                max = Math.Max(max, Math.Abs(roll));
            }
            Assert.InRange(flipped / 4000f, 0.16f, 0.24f);
            Assert.InRange(min, 60f, 66f);
            Assert.InRange(max, 119f, 125f);
        }

        [Fact]
        public void AceMergeChoiceIsMixedWhenCloseAndFirmWhenClear()
        {
            var rng = new Random(11);
            int Count(BfmSituation s, MergeChoice want)
            {
                int n = 0;
                for (int i = 0; i < 4000; i++)
                {
                    n += Bfm.Merge(in s, PilotSkill.MergeNoise.At(3.5f), rng.NextDouble(), rng.NextDouble(), rng.NextDouble(), rng.NextDouble(), out _) == want ? 1 : 0;
                }
                return n;
            }
            var near = new BfmSituation { OwnSpeed = 189f, HisSpeed = 189f, Corner = 180f, TurnRadius = 1000f, RadarAlt = 800f, ThrustToWeight = 0.9f };
            Assert.InRange(Count(near, MergeChoice.TwoCircle) / 4000f, 0.55f, 0.75f);
            Assert.InRange(Count(near, MergeChoice.Slice) / 4000f, 0.25f, 0.45f);
            BfmSituation fast = near;
            fast.OwnSpeed = 225f; // 1.25 × corner: the slice no longer pays
            fast.HisSpeed = 225f;
            Assert.True(Count(fast, MergeChoice.TwoCircle) / 4000f > 0.95f);
        }

        [Fact]
        public void OutOfPlaneJinkRollsAwayFromAttackerLiftVectorAndBiasesDownWhenSlow()
        {
            // Attacker on our right (+droll): roll left (-95 deg, level/slightly nose-low) away from his lift plane.
            float fastRoll = GunsLogic.OutOfPlaneJinkRoll(false, 40f, 180f, 180f, 0f);
            Assert.Equal(-95f, fastRoll, 1);

            // Slow (< 0.8x corner): bias downward by +20 deg -> -115 deg.
            float slowRoll = GunsLogic.OutOfPlaneJinkRoll(false, 40f, 130f, 180f, 0f);
            Assert.Equal(-115f, slowRoll, 1);

            // Front hemisphere: wing plane onto attacker (±90 deg).
            Assert.Equal(-90f, GunsLogic.OutOfPlaneJinkRoll(true, 30f, 180f, 180f, 0f), 1);
            Assert.Equal(90f, GunsLogic.OutOfPlaneJinkRoll(true, -30f, 180f, 180f, 0f), 1);
        }

        [Fact]
        public void AlphaCeilingAllowsDeepPostStallOnKillPull()
        {
            float stdKill = AssistLimiter.AlphaCeiling(25f, 6f, false, true, 120f, 180f, wantKillPull: true);
            float tvcKill = AssistLimiter.AlphaCeiling(25f, 6f, true, true, 120f, 180f, wantKillPull: true);
            Assert.Equal(39f, stdKill, 1);
            Assert.Equal(49f, tvcKill, 1);
        }

        [Fact]
        public void MatchesSlowOneCircleOpponentRadiusAndRequiresSpeedAdvForVerticalMerge()
        {
            var s = new BfmSituation
            {
                Range = 800f,
                Ata = 50f,
                HisAta = 50f,
                HeadingDelta = 110f,
                OwnSpeed = 160f,
                HisSpeed = 90f, // player slowed to 0.45x corner in a 1-circle Vortex fight
                Corner = 200f,
                TurnRadius = 1000f,
                OwnYawRate = 0.25f,
                HisYawRate = -0.25f,
                HasTvc = true,
                ThrustToWeight = 1.1f,
                RadarAlt = 4000f,
            };
            // Close 1-circle TVC radius matching stays above the 0.78x corner energy floor instead of stalling to 90 m/s.
            Assert.Equal(156f, Bfm.SpeedTarget(BfmBranch.Neutral, in s, 400f), 1);

            // Equal-energy merge should not score Vertical highest.
            BfmSituation equal = s;
            equal.OwnSpeed = 250f;
            equal.HisSpeed = 250f;
            Bfm.Merge(in equal, 0f, 0.5, 0.5, 0.5, 0.5, out float[] scores);
            Assert.True(scores[3] < scores[1], "Equal-energy merge must not favour Vertical over TwoCircle");
        }
    }
}
