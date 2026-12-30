using System;
using Nucleus.Pure.Airfield;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Terrain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>TV1–TV6: the findings of the first Tacview check (18:38 Cold Front match, 22 Dec 2026).</summary>
    public class TacviewFixesTests
    {
        private static string Cause(BehaviorAuditState s, double now, string reason, float ralt, float speed, float airborne = 86f)
        {
            var card = new SortieScorecard { AirborneSeconds = airborne };
            var last = new RecorderSample { Time = now, RadarAlt = ralt, Speed = speed, BrainMode = -1 };
            BehaviorAudit.CheckDeath(s, card, now, reason, in last, true, new AuditAlert[4]);
            return card.DeathCause;
        }

        [Fact]
        public void Crash_DamageOfTheImpact_IsNoCombatHit()
        {
            // CI-22 #1905: hit the slope at 422.18 with a leak, dead at 423.6 with 91 % of the parts gone.
            var s = new BehaviorAuditState();
            s.NoteDamage(422.18, 0f, -4f, 35f, true);
            s.NoteDamage(423.6, 0f, -4f, 20f, true);
            Assert.Equal("ground_impact", Cause(s, 423.6, "pilot dead", 0f, 20.7f));
        }

        [Fact]
        public void Crash_WreckAtRest_IsGroundImpact()
        {
            // Q-4D #1899: hit at 514.4, leak at 515.6, at rest at 527, ejected at 530.9 with nothing torn off.
            var s = new BehaviorAuditState();
            s.NoteFlight(514.4, 0.5f, 56f, true);
            s.NoteDamage(515.56, 1.4f, 0f, 48f, true);
            s.NoteFlight(530.9, 0f, 0f, true);
            Assert.Equal("ground_impact", Cause(s, 530.9, "ejected", 0f, 0f));
        }

        [Fact]
        public void ShotDownLow_StaysCombat()
        {
            var hit = new BehaviorAuditState { LastHitOrDamageAt = 100 };
            hit.NoteDamage(104, 3f, -30f, 150f, true);
            hit.NoteFlight(104.2, 0f, 140f, true);
            Assert.Equal("combat", Cause(hit, 125, "ejected", 0f, 0f));

            // Damage first seen in the air, no recorded weapon: still battle damage.
            var damaged = new BehaviorAuditState();
            damaged.NoteDamage(100, 300f, -10f, 200f, true);
            damaged.NoteFlight(108, 0f, 150f, true);
            Assert.Equal("combat", Cause(damaged, 108.3, "pilot dead", 0f, 100f));
        }

        [Fact]
        public void OldDamage_IsNoReasonForALaterCrash()
        {
            var s = new BehaviorAuditState();
            s.NoteDamage(100, 300f, 0f, 200f, true);
            s.NoteFlight(200, 0f, 150f, true);
            Assert.Equal("ground_impact", Cause(s, 200.2, "pilot dead", 0f, 100f));
        }

        [Fact]
        public void Landing_And_Scrape_AreNoCrash()
        {
            var landing = new BehaviorAuditState();
            landing.NoteFlight(50, 0f, 60f, false);
            Assert.True(double.IsNaN(landing.GroundContactAt));

            var scrape = new BehaviorAuditState();
            scrape.NoteFlight(50, 1f, 200f, true);
            scrape.NoteFlight(52, 80f, 200f, true);
            scrape.NoteFlight(68, 200f, 200f, true);
            Assert.True(double.IsNaN(scrape.GroundContactAt));
        }

        [Fact]
        public void EjectedWithoutFlying_IsTakeoffFail()
        {
            Assert.Equal("takeoff_fail", Cause(new BehaviorAuditState(), 805, "ejected", 0.3f, 6f, airborne: 0f)); // VT-7 #2263
            Assert.Equal("stall_eject", Cause(new BehaviorAuditState(), 805, "ejected", 400f, 30f, airborne: 60f));
        }

        /// <summary>
        /// Closed loop: a copy of the pitch channel of ControlsFilter.FlyByWire (output at most 2 per second), a simple, slightly unstable
        /// airframe and a flight path controller with targets in 0.5 s steps. It shows the mechanism; it is not the game's aerodynamics.
        /// </summary>
        private static void Fly(bool guard, double gain, bool pull, double seconds, out double maxAoa, out double lateAoa, out double maxG, out double minG)
        {
            const double dt = 0.02, v = 165, limit = 12, corner = 170, deg = 180 / Math.PI;
            double aoa = 2, rate = 0, pitch = 2, output = 0, last = 0;
            float prev = float.NaN;
            maxAoa = lateAoa = 0;
            maxG = double.MinValue;
            minG = double.MaxValue;
            for (int k = 0; k < seconds / dt; k++)
            {
                double t = k * dt;
                int n = (int)(t / 0.5) * 7 % 5;
                double target = t < 8 ? (n == 0 || n == 3 ? 6 : -3) : 2;
                double up = pull ? 1 : Math.Clamp(gain * (target - (pitch - aoa)), -1, 1);
                if (guard)
                {
                    prev = PitchGuard.Stick((float)-up, prev, (float)aoa, (float)-rate, 90f, (float)limit, (float)dt);
                    up = -prev;
                }
                double want = up * limit * 9.81 / v * (v * v / (corner * corner));
                double err = Math.Clamp(want - rate, -0.25, 0.25);
                output = Math.Clamp(output + Math.Clamp(10 * err + (err - last) / dt, -2, 2) * dt, -1, 1);
                last = err;
                double a = Math.Abs(aoa);
                double g = 0.34 * (a < 22 ? aoa : Math.CopySign(Math.Max(8, 22 - (a - 22) * 0.6), aoa));
                rate += dt * (8 * output * (a < 40 ? 1 : 0.5) - rate + 6 * aoa / deg);
                aoa += dt * (rate - (g - 1) * 9.81 / v) * deg;
                pitch += dt * rate * deg;
                if (Math.Abs(aoa) > 180) aoa -= Math.CopySign(360, aoa);
                maxAoa = Math.Max(maxAoa, Math.Abs(aoa));
                maxG = Math.Max(maxG, g);
                minG = Math.Min(minG, g);
                if (t > 14) lateAoa = Math.Max(lateAoa, Math.Abs(aoa));
            }
        }

        [Fact]
        public void PitchGuard_StopsTheOscillation_AndKeepsTheEmergencyPull()
        {
            Fly(false, 0.3, false, 20, out double wild, out double wildLate, out _, out _);
            Assert.True(wild > 60 && wildLate > 60, "the loop must depart without the guard: " + wild);

            Fly(true, 0.3, false, 20, out double max, out double late, out _, out double minG);
            Assert.True(max < 25, "max AoA " + max);
            Assert.True(late < 8, "late AoA " + late);
            Assert.True(minG > -3, "min G " + minG);

            Fly(true, 0.3, true, 1.0, out _, out _, out double g, out _);
            Assert.True(g >= 5, "emergency pull " + g);
        }

        [Fact]
        public void PitchGuard_Limits()
        {
            Assert.Equal(-1f, PitchGuard.Stick(-1f, float.NaN, 5f, 0f, 2000f, 12f, 0.02f));
            Assert.Equal(-1f, PitchGuard.Stick(-1f, float.NaN, 5f, -0.7f, 2000f, 12f, 0.02f)); // no damping in a fight at height
            Assert.True(PitchGuard.Stick(-1f, float.NaN, 5f, -0.7f, 90f, 12f, 0.02f) > -0.7f);
            Assert.Equal(2.5f / 12f, PitchGuard.Stick(1f, float.NaN, 0f, 0f, 2000f, 12f, 0.02f), 3);
            Assert.True(PitchGuard.Stick(-1f, float.NaN, 45f, 0f, 90f, 12f, 0.02f) > 0f); // stalled: nose down, not full pull
            Assert.True(PitchGuard.Stick(1f, float.NaN, -45f, 0f, 90f, 12f, 0.02f) < 0f);
            Assert.Equal(-0.1f, PitchGuard.Stick(-1f, 0f, 0f, 0f, 2000f, 12f, 0.02f), 3);
        }

        /// <summary>Flat to x = 0, then rising along +x with the given grade.</summary>
        private static TerrainGrid Slope(float grade)
        {
            const int n = 200;
            var data = new ushort[n * n];
            for (int iz = 0; iz < n; iz++)
            {
                for (int ix = 0; ix < n; ix++)
                {
                    float x = -10000f + (ix + 0.5f) * 100f;
                    data[iz * n + ix] = TerrainGrid.EncodeHeight(100f + Math.Max(0f, x) * grade);
                }
            }
            return new TerrainGrid("slope", -10000, -10000, 100f, n, n, data);
        }

        private static SlowClimbInput Compass(float aoa, float agl) => new SlowClimbInput
        {
            Dt = 0.02f, Speed = 50f, Corner = 110f, AoaDeg = aoa, RadarAlt = agl, ClimbRate = -1f, X = -500, Y = 100 + agl, GoalX = 1f,
        };

        [Fact]
        public void SlowClimb_MushingAircraftLowersItsNose()
        {
            // CI-22 #1905: 50 m/s, AoA 17°, 150 m above the ground.
            SlowClimbState s = SlowClimbState.New;
            SlowClimbInput p = Compass(17f, 150f);
            Assert.True(SlowClimbPolicy.Step(ref s, in p, null));
            Assert.True(s.Speed);
            Assert.Equal(75f, s.Hold);

            p.Speed = 70f; // still below 0.7 of corner speed: goes on although the AoA is down
            p.AoaDeg = 4f;
            Assert.True(SlowClimbPolicy.Step(ref s, in p, null));
            p.Speed = 80f;
            Assert.False(SlowClimbPolicy.Step(ref s, in p, null));
        }

        [Fact]
        public void SlowClimb_LeavesHealthyAircraftAlone()
        {
            SlowClimbState s = SlowClimbState.New;
            SlowClimbInput p = Compass(8f, 100f); // CI-22 #1844 on its climb out
            Assert.False(SlowClimbPolicy.Step(ref s, in p, null));
            p = Compass(17f, 60f); // no height to spend
            Assert.False(SlowClimbPolicy.Step(ref s, in p, null));
            p = Compass(17f, 150f); // a fast jet at a ridge
            p.Speed = 250f;
            p.Corner = 180f;
            Assert.False(SlowClimbPolicy.Step(ref s, in p, Slope(0.2f)));
        }

        [Fact]
        public void SlowClimb_TurnsAwayFromASlopeItCannotOutclimb()
        {
            SlowClimbState s = SlowClimbState.New;
            SlowClimbInput p = Compass(8f, 100f);
            Assert.True(SlowClimbPolicy.Step(ref s, in p, Slope(0.15f)));
            Assert.True(s.Turn);
            Assert.True(s.DirX < 0.9f);

            s = SlowClimbState.New;
            p.ClimbRate = 10f; // climbs 20 %: passes over the slope
            Assert.False(SlowClimbPolicy.Step(ref s, in p, Slope(0.1f)));

            s = SlowClimbState.New;
            p.ClimbRate = 0f;
            Assert.False(SlowClimbPolicy.Step(ref s, in p, Slope(0f)));
        }

        [Fact]
        public void TakeoffDirection_ReversesOnlyAtTheWrongEnd()
        {
            Assert.True(TakeoffDirection.ShouldReverse(0, 30, 0, 2000, 0, 0)); // EW-25 #1756: stands at the end it was sent to
            Assert.False(TakeoffDirection.ShouldReverse(0, 30, 0, 0, 0, 2000));
            Assert.False(TakeoffDirection.ShouldReverse(20, 1970, 0, 2000, 0, 0));
            Assert.False(TakeoffDirection.ShouldReverse(0, 1000, 0, 0, 0, 2000)); // enters in the middle
            Assert.False(TakeoffDirection.ShouldReverse(0, 0, 0, 0, 0, 0));
        }

        /// <summary>Tracker #131, Airport3 of Cold Front: the C-75 taxied to runway 08 and was sent off along the crossing 01/19.</summary>
        [Fact]
        public void StandsAtStart_KeepsTheRunwayTaxiedTo()
        {
            Assert.True(TakeoffDirection.StandsAtStart(1500, -50280, 1540, -50261)); // C-75 #4509 at the start of 08
            Assert.False(TakeoffDirection.StandsAtStart(1500, -50280, 4458, -49747)); // the other end of the same runway
            Assert.False(TakeoffDirection.StandsAtStart(1500, -50280, 1937, -49949)); // the start the game sent it to
            Assert.False(TakeoffDirection.StandsAtStart(1500, -50280, 1667, -51477));
        }

        [Fact]
        public void ShortDeck_NeedsASkiJump()
        {
            Assert.True(TakeoffDirection.DeckTooShort(70f, false, 150f));
            Assert.False(TakeoffDirection.DeckTooShort(70f, true, 150f));
            Assert.False(TakeoffDirection.DeckTooShort(250f, false, 150f));
            // HY1: a destroyer has no runway; a rocket-launched drone leaves it, a plane does not.
            Assert.True(TakeoffDirection.CanLeaveDeck(false, 0f, false, 150f));
            Assert.False(TakeoffDirection.CanLeaveDeck(true, 0f, false, 150f));
            Assert.True(TakeoffDirection.CanLeaveDeck(true, 250f, false, 150f));
        }
    }
}
