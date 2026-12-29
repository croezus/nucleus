using Nucleus.Pure.Brain;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>0.14.0: flight assist policy with the player's G-LOC model, MIL power policy, datalink missile geometry.</summary>
    public class CommunityTests
    {
        private static AssistInput Fight(bool off, float now = 10f, float lastSwitch = 0f) => new AssistInput
        {
            Requested = true,
            QRatio = 0.6f,
            SpeedRatio = 0.8f,
            RadarAlt = 3000f,
            MinAltitude = 300f,
            BloodPressure = 1f,
            CurrentlyOff = off,
            Now = now,
            LastSwitchAt = lastSwitch,
        };

        [Fact]
        public void Gloc_NineGForSecondsDrainsLikeAPlayer()
        {
            var g = new GlocModel();
            for (int i = 0; i < 250; i++)
            {
                g.Step(9f, 0.02f); // 5 s
            }
            Assert.True(g.BloodPressure < 0.8f && g.BloodPressure > 0.3f, "bp " + g.BloodPressure);
            var easy = new GlocModel();
            for (int i = 0; i < 500; i++)
            {
                easy.Step(4f, 0.02f);
            }
            Assert.Equal(1f, easy.BloodPressure);
        }

        [Fact]
        public void Assist_OffInAHardPullBelowCorner()
        {
            AssistTuning t = AssistTuning.Default;
            AssistInput i = Fight(false);
            Assert.True(AssistPolicy.Decide(in i, in t));
        }

        [Fact]
        public void Assist_StaysOnFastOrNotRequested()
        {
            AssistTuning t = AssistTuning.Default;
            AssistInput fast = Fight(false);
            fast.QRatio = 1.3f;
            Assert.False(AssistPolicy.Decide(in fast, in t));
            AssistInput calm = Fight(false);
            calm.Requested = false;
            Assert.False(AssistPolicy.Decide(in calm, in t));
        }

        [Fact]
        public void Assist_RespectsDwellButSafetyIsImmediate()
        {
            AssistTuning t = AssistTuning.Default;
            AssistInput done = Fight(true, 10f, 9.8f);
            done.Requested = false;
            Assert.True(AssistPolicy.Decide(in done, in t)); // within the shortest off period: stays off
            done.Now = 10.2f;
            Assert.False(AssistPolicy.Decide(in done, in t)); // then on
            AssistInput again = Fight(false, 10f, 9f);
            Assert.False(AssistPolicy.Decide(in again, in t)); // on for less than MinDwell (2.0 s): no new snapshot
            again.Now = 11.1f;
            Assert.True(AssistPolicy.Decide(in again, in t));
            AssistInput longPull = Fight(true, 13.1f, 10f);
            Assert.False(AssistPolicy.Decide(in longPull, in t)); // capped at MaxOff (3.0 s)
            AssistInput postStall = Fight(true, 10f, 9.5f);
            postStall.SpeedRatio = 0.56f;
            postStall.AllowPostStall = true;
            Assert.True(AssistPolicy.Decide(in postStall, in t)); // post-stall kill pull holds assist off down to 0.52x corner
            AssistInput slow = Fight(true, 10f, 9.5f);
            slow.SpeedRatio = 0.65f;
            Assert.False(AssistPolicy.Decide(in slow, in t)); // energy floor (0.68): on at once
            AssistInput gloc = Fight(true, 10f, 9.5f);
            gloc.BloodPressure = 0.6f;
            Assert.False(AssistPolicy.Decide(in gloc, in t));
            AssistInput low = Fight(true, 10f, 9.5f);
            low.RadarAlt = 200f;
            Assert.False(AssistPolicy.Decide(in low, in t));
        }

        [Fact]
        public void Assist_NeedsBloodToComeBackBeforeOffAgain()
        {
            AssistTuning t = AssistTuning.Default;
            AssistInput i = Fight(false);
            i.BloodPressure = 0.7f; // above the floor, below the resume level
            Assert.False(AssistPolicy.Decide(in i, in t));
        }

        [Fact]
        public void Power_AfterburnerInFightsAndDefence()
        {
            foreach (BrainMode m in new[] { BrainMode.GunsDefence, BrainMode.MissileDefeat, BrainMode.Threat, BrainMode.Merge, BrainMode.Guns, BrainMode.Wvr })
            {
                var i = new PowerInput { Mode = m, Urgent = true };
                Assert.True(PowerPolicy.AfterburnerAllowed(in i));
            }
        }

        [Fact]
        public void Power_EfficientTypeKeepsTheBurner()
        {
            var alkyon = new PowerInput { Mode = BrainMode.Delegate, EfficientAfterburner = true };
            Assert.True(PowerPolicy.AfterburnerAllowed(in alkyon));
        }

        [Theory]
        [InlineData(BrainMode.Navigate)]
        [InlineData(BrainMode.Delegate)]
        [InlineData(BrainMode.Bvr)]
        [InlineData(BrainMode.MissileEngage)]
        [InlineData(BrainMode.Threat)]
        public void Power_ClimbInAfterburnerAboveJoker(BrainMode mode)
        {
            Assert.False(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = mode }));
            Assert.True(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = mode, Climb = true }));
            Assert.False(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = mode, Climb = true, LowFuel = true }));
        }

        [Fact]
        public void Power_SlowTransitAndStratobomberGoingHome()
        {
            Assert.True(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = BrainMode.Navigate, Slow = true, LowFuel = true }));
            Assert.True(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = BrainMode.Separate, StratoReturn = true, LowFuel = true }));
            Assert.True(PowerPolicy.AfterburnerAllowed(new PowerInput { Mode = BrainMode.Delegate, StratoReturn = true, LowFuel = true }));
        }

        [Fact]
        public void Power_ClimbingHasHysteresisAndIgnoresTerrainFollowing()
        {
            Assert.False(PowerPolicy.Climbing(300f, false, 500f));
            Assert.True(PowerPolicy.Climbing(600f, false, 500f));
            Assert.True(PowerPolicy.Climbing(300f, true, 500f));
            Assert.False(PowerPolicy.Climbing(150f, true, 500f));
            Assert.False(PowerPolicy.Climbing(0f, true, 500f));
        }

        [Fact]
        public void Power_ApplyCapsOnlyAboveMil()
        {
            Assert.Equal(0.9f, PowerPolicy.Apply(1f, false, 0.9f));
            Assert.Equal(0.5f, PowerPolicy.Apply(0.5f, false, 0.9f));
            Assert.Equal(1f, PowerPolicy.Apply(1f, true, 0.9f));
            Assert.Equal(1f, PowerPolicy.Apply(1f, false, 1f));
        }

        [Fact]
        public void Power_Efficiency()
        {
            // 50 kN for 1 kg/s dry, 80 kN for 3 kg/s wet: 26.7 vs 50 N per g/s → 0.53.
            Assert.Equal(0.533f, PowerPolicy.Efficiency(50000f, 1f, 80000f, 3f), 3);
            Assert.True(float.IsNaN(PowerPolicy.Efficiency(50000f, 1f, 50000f, 1f)));
        }

        [Fact]
        public void Datalink_MissileOnPursuitIsAThreat()
        {
            MissileThreatTuning t = MissileThreatTuning.Default;
            var me = new Vec3(0f, 5000f, 0f);
            var myVel = new Vec3(250f, 0f, 0f);
            var m = new Vec3(-8000f, 5000f, 0f);
            var mv = new Vec3(900f, 0f, 0f);
            Assert.True(ThreatGeometry.IsThreat(m, mv, me, myVel, in t, out float tgo));
            Assert.InRange(tgo, 11f, 13f);
        }

        [Fact]
        public void Datalink_MissileForSomeoneElseOrSlowIsNot()
        {
            MissileThreatTuning t = MissileThreatTuning.Default;
            var me = new Vec3(0f, 5000f, 0f);
            var myVel = new Vec3(250f, 0f, 0f);
            var away = new Vec3(-8000f, 5000f, 0f);
            Assert.False(ThreatGeometry.IsThreat(away, new Vec3(0f, 0f, 900f), me, myVel, in t, out _)); // flying across, far off our line
            Assert.False(ThreatGeometry.IsThreat(away, new Vec3(280f, 0f, 0f), me, myVel, in t, out _)); // burnt out, barely faster
            var far = new Vec3(-60000f, 5000f, 0f);
            Assert.False(ThreatGeometry.IsThreat(far, new Vec3(900f, 0f, 0f), me, myVel, in t, out _)); // beyond the horizon
        }

        [Fact]
        public void Datalink_LeadPursuitCounts()
        {
            MissileThreatTuning t = MissileThreatTuning.Default;
            var me = new Vec3(0f, 5000f, 0f);
            var myVel = new Vec3(0f, 0f, 300f); // crossing north
            var m = new Vec3(-9000f, 5000f, 0f);
            // Aimed at the intercept point ~3.3 km ahead of us.
            Vec3 aim = (new Vec3(0f, 5000f, 3300f) - m).Normalized * 900f;
            Assert.True(ThreatGeometry.IsThreat(m, aim, me, myVel, in t, out _));
        }

        [Fact]
        public void Datalink_LoftingMissileDetectedIn10To12sWindowAndRejectedBeyondHorizon()
        {
            MissileThreatTuning t = MissileThreatTuning.Default;
            Assert.InRange(t.HorizonSeconds, 10f, 13f);
            var me = new Vec3(0f, 500f, 0f);
            var myVel = new Vec3(200f, 0f, 0f);
            // Lofting ARH/SAM missile 8 km behind climbing at ~35° upward pitch (3D cone > 30°, 3D miss > 4 km, but 2D horizontal path straight at us!).
            var m = new Vec3(-8000f, 500f, 0f);
            var mvLoft = new Vec3(950f, 665f, 0f); // ~35 deg climb, 750 m/s horizontal closure -> ~10.7 s TTI
            Assert.True(ThreatGeometry.IsThreat(m, mvLoft, me, myVel, in t, out float tgo));
            Assert.InRange(tgo, 10f, 12.5f);

            // Same lofting missile at 18 km (~24 s TTI): outside the 12.5 s datalink reaction horizon.
            var mFar = new Vec3(-18000f, 500f, 0f);
            Assert.False(ThreatGeometry.IsThreat(mFar, mvLoft, me, myVel, in t, out _));
        }

        [Fact]
        public void Assist_OffOnlyFromAboveEnterSpeedButHeldDownToTheFloor()
        {
            var t = AssistTuning.Default;
            var i = Fight(false);
            i.SpeedRatio = 0.72f; // between EnergyFloor (0.68) and EnterSpeed (0.78)
            Assert.False(AssistPolicy.WantOff(in i, in t));
            i.CurrentlyOff = true;
            Assert.True(AssistPolicy.WantOff(in i, in t));
            i.SpeedRatio = 0.66f;
            Assert.False(AssistPolicy.WantOff(in i, in t));
        }

        [Fact]
        public void Limiter_CapsRateAndEasesAboveAlpha()
        {
            // 1.45x headroom on 9 g at 200 m/s with 1 rad/s raw stick: 0.64 rad/s, stick 0.64.
            float stick = AssistLimiter.Stick(1f, 10f, 200f, 170f, 9f, 1f, 31f);
            Assert.InRange(stick, 0.63f, 0.65f);
            // Below half corner the cap holds at half corner: full stick.
            Assert.Equal(1f, AssistLimiter.Stick(1f, 10f, 60f, 170f, 9f, 1f, 31f));
            // Smooth ramp to 0 over the last 3 deg into alphaMax (no negative-G reversal oscillation).
            Assert.InRange(AssistLimiter.Stick(1f, 29.5f, 60f, 170f, 9f, 1f, 31f), 0.49f, 0.51f);
            Assert.Equal(0f, AssistLimiter.Stick(1f, 31f, 60f, 170f, 9f, 1f, 31f), 3);
            Assert.Equal(0f, AssistLimiter.Stick(1f, 40f, 60f, 170f, 9f, 1f, 31f), 3);
            // A push to unload stays.
            Assert.Equal(-1f, AssistLimiter.Stick(-1f, 40f, 60f, 170f, 9f, 1f, 31f));
        }
    }
}
