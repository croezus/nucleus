using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public class Vec3Tests
    {
        [Fact]
        public void RotateYIsClockwiseFromAbove()
        {
            Vec3 north = new Vec3(0f, 0f, 1f);
            Vec3 r = Vec3.RotateY(north, 90f);
            Assert.Equal(1f, r.X, 3); // north turned 90° clockwise = east
            Assert.Equal(0f, r.Z, 3);
        }

        [Fact]
        public void AngleAndNormalize()
        {
            Assert.Equal(90f, Vec3.Angle(new Vec3(1f, 0f, 0f), new Vec3(0f, 0f, 5f)), 3);
            Assert.Equal(0f, Vec3.Zero.Normalized.Length);
            Assert.False(new Vec3(float.NaN, 0f, 0f).IsFinite);
        }
    }

    public class ModeArbiterTests
    {
        private static readonly ArbiterTuning Tuning = new ArbiterTuning { MinDwellSeconds = 1.5f };

        [Theory]
        [InlineData(BrainMode.Bvr, "Q-4D Hammerhead", "ROUTE PAUSED: BVR > Q-4D Hammerhead")]
        [InlineData(BrainMode.MissileDefeat, null, "ROUTE PAUSED: Evading Missile")]
        [InlineData(BrainMode.Separate, "-", "ROUTE PAUSED: Disengaging")]
        [InlineData(BrainMode.Navigate, "Q-4D Hammerhead", null)]
        [InlineData(BrainMode.Delegate, "Q-4D Hammerhead", null)]
        public void RoutePauseLabel_NamesTheModeThatLeftTheRoute(BrainMode mode, string target, string expected)
        {
            Assert.Equal(expected, BrainModes.RoutePauseLabel(mode, target));
        }

        private static int Bits(params BrainMode[] modes)
        {
            int m = 0;
            foreach (BrainMode x in modes)
            {
                m |= BrainModes.Bit(x);
            }
            return m;
        }

        [Fact]
        public void WvrSurvivesAShortDropoutButNotALongOneOrARefusal()
        {
            int wvr = BrainModes.Bit(BrainMode.Wvr);
            ModeArbiter InWvr()
            {
                var x = new ModeArbiter();
                Assert.True(x.Resolve(wvr, 10.0, in Tuning, out _));
                Assert.False(x.Resolve(wvr, 20.0, in Tuning, out _));
                return x;
            }

            ModeArbiter a = InWvr();
            Assert.False(a.Resolve(0, 20.5, in Tuning, out _, holdDogfight: true));
            Assert.False(a.Resolve(wvr, 20.8, in Tuning, out _)); // back: the timer starts again
            Assert.False(a.Resolve(0, 21.7, in Tuning, out _, holdDogfight: true));
            Assert.True(a.Resolve(0, 21.9, in Tuning, out _, holdDogfight: true));
            Assert.Equal(BrainMode.Delegate, a.Current);

            a = InWvr(); // no hold: RTB, no weapons, blocked re-entry, another target
            Assert.True(a.Resolve(0, 20.25, in Tuning, out _));
            Assert.Equal(BrainMode.Delegate, a.Current);

            a = InWvr(); // a defensive mode is never delayed
            Assert.True(a.Resolve(BrainModes.Bit(BrainMode.MissileDefeat), 20.25, in Tuning, out _, holdDogfight: true));
            Assert.Equal(BrainMode.MissileDefeat, a.Current);
        }

        [Fact]
        public void HigherPriorityWinsAtOnce()
        {
            var a = new ModeArbiter();
            a.Reset(BrainMode.Wvr, 0);
            Assert.True(a.Resolve(Bits(BrainMode.Wvr, BrainMode.MissileDefeat), 0.1, in Tuning, out BrainMode prev));
            Assert.Equal(BrainMode.Wvr, prev);
            Assert.Equal(BrainMode.MissileDefeat, a.Current);
            Assert.Equal(BrainModes.Bit(BrainMode.Wvr) | BrainModes.Bit(BrainMode.Delegate), a.LastLosers);
        }

        [Fact]
        public void DefensiveModeIsNotLeftWhileStillProposed()
        {
            var a = new ModeArbiter();
            a.Reset(BrainMode.Threat, 0);
            // Threat still proposed: a lower offensive mode never pre-empts it, however long it ran.
            Assert.False(a.Resolve(Bits(BrainMode.Threat, BrainMode.Guns), 100, in Tuning, out _));
            Assert.Equal(BrainMode.Threat, a.Current);
            // Threat no longer proposed: the next mode takes over.
            Assert.True(a.Resolve(Bits(BrainMode.Guns), 101, in Tuning, out _));
            Assert.Equal(BrainMode.Guns, a.Current);
        }

        [Fact]
        public void DwellBlocksSwitchDown()
        {
            var a = new ModeArbiter();
            a.Reset(BrainMode.Guns, 0);
            Assert.False(a.Resolve(Bits(BrainMode.Guns, BrainMode.Delegate), 0.5, in Tuning, out _));
            // Wvr is below Guns: still a switch down, blocked by the dwell while Guns is proposed.
            Assert.False(a.Resolve(Bits(BrainMode.Guns, BrainMode.Wvr), 1.0, in Tuning, out _));
            Assert.Equal(BrainMode.Guns, a.Current);
        }

        [Fact]
        public void DelegateIsAlwaysAvailable()
        {
            var a = new ModeArbiter();
            a.Reset(BrainMode.Wvr, 0);
            Assert.True(a.Resolve(0, 5, in Tuning, out _));
            Assert.Equal(BrainMode.Delegate, a.Current);
        }

        [Fact]
        public void DisplayNameCoversEveryMode()
        {
            foreach (BrainMode m in Enum.GetValues(typeof(BrainMode)))
            {
                if (m == BrainMode.Delegate)
                {
                    Assert.Null(BrainModes.DisplayName(m));
                }
                else
                {
                    Assert.False(string.IsNullOrEmpty(BrainModes.DisplayName(m)), m.ToString());
                }
            }
        }

        [Fact]
        public void HysteresisHoldsBetweenThresholds()
        {
            var h = new Hysteresis();
            Assert.False(h.Below(10000f, 8000f, 12000f));
            Assert.True(h.Below(7900f, 8000f, 12000f));
            Assert.True(h.Below(11000f, 8000f, 12000f));
            Assert.False(h.Below(12500f, 8000f, 12000f));
        }
    }

    public class RangesTests
    {
        [Fact]
        public void RdynGrowsWithClosureAndIsClamped()
        {
            Assert.Equal(40000f, Ranges.Rdyn(40000f, 0f, 1000f), 1);
            Assert.True(Ranges.Rdyn(40000f, 300f, 1000f) > 40000f);
            Assert.Equal(52000f, Ranges.Rdyn(40000f, 5000f, 1000f), 1);
            Assert.Equal(20000f, Ranges.Rdyn(40000f, -5000f, 1000f), 1);
        }

        [Fact]
        public void StrongPilotsLaunchCloserThanWeak()
        {
            float r0 = Ranges.Rlaunch(40000f, 0f, false);
            float r1 = Ranges.Rlaunch(40000f, 1f, false);
            float r2 = Ranges.Rlaunch(40000f, 2f, false);
            Assert.Equal(40000f, r0, 1);
            Assert.Equal(32000f, r1, 1);
            Assert.True(r2 < r1);
            Assert.Equal(36000f, Ranges.Rlaunch(40000f, 2f, true), 1);
        }

        [Fact]
        public void LaunchRangeNeverPastStaticRmax()
        {
            // Head-on closure raises Rdyn to 1.3 × Rmax; the launch range stays within Rmax × f(skill).
            float rdyn = Ranges.Rdyn(35000f, 600f, 1000f);
            Assert.True(rdyn > 35000f);
            Assert.Equal(35000f, Ranges.Rlaunch(rdyn, 35000f, 0f, false), 1);
            Assert.True(Ranges.Rlaunch(rdyn, 35000f, 1f, false) < 35000f);
            Assert.Equal(20000f * 0.8f, Ranges.Rlaunch(20000f, 35000f, 1f, false), 1);
        }

        [Fact]
        public void WvrEntryIsClamped()
        {
            Assert.Equal(3000f, Ranges.WvrEntry(500f, 0f));
            Assert.Equal(12000f, Ranges.WvrEntry(8000f, 10000f));
            Assert.Equal(1.5f * 6000f, Ranges.WvrExit(6000f));
        }
    }

    public class DefeatPlannerTests
    {
        [Fact]
        public void DragWindowScalesWithMissileRange()
        {
            // 30 nm reference: window 3..16 nm → 0.1..0.533 of max range.
            Assert.False(DefeatPlanner.InDragWindow(2000f, 30000f));
            Assert.True(DefeatPlanner.InDragWindow(3500f, 30000f));
            Assert.True(DefeatPlanner.InDragWindow(15000f, 30000f));
            Assert.False(DefeatPlanner.InDragWindow(20000f, 30000f));
            Assert.False(DefeatPlanner.InDragWindow(10000f, 0f));
        }

        [Fact]
        public void AssumedShotBySkill()
        {
            Assert.Equal(6f, DefeatPlanner.AssumeAfter(0f));
            Assert.Equal(3f, DefeatPlanner.AssumeAfter(1f));
            Assert.Equal(2f, DefeatPlanner.AssumeAfter(2f));
            Assert.Equal(ThreatReaction.CrankDrag, DefeatPlanner.AssumedShotReaction(30000f, 35000f));
            Assert.Equal(ThreatReaction.Crank, DefeatPlanner.AssumedShotReaction(20000f, 35000f)); // short shot: no drag
        }

        [Fact]
        public void CrankDragTurnsColdBeforeTheMissileArrives()
        {
            // 34 km shot at 1000 m/s listed (800 average): 10 s later 26 km left.
            float left = DefeatPlanner.AssumedMissileRemaining(34000f, 10f, 1000f);
            Assert.Equal(26000f, left, 1);
            Assert.False(DefeatPlanner.ShouldDrag(left, 35000f, true));
            Assert.False(DefeatPlanner.ShouldDrag(left, 35000f, false)); // 26 > 0.6 x 35 km
            Assert.True(DefeatPlanner.ShouldDrag(20000f, 35000f, false)); // own missile done: go cold early
            Assert.False(DefeatPlanner.ShouldDrag(20000f, 35000f, true)); // still supporting
            Assert.True(DefeatPlanner.ShouldDrag(10000f, 35000f, true)); // survival first
            Assert.Equal(0f, DefeatPlanner.AssumedMissileRemaining(10000f, 60f, 1000f));
            Assert.InRange(DefeatPlanner.DragSeconds(15000f, 1000f, 380f), 15f, 45f);
        }

        [Fact]
        public void CounterShotUsesNearlyFullRange()
        {
            float rdyn = Ranges.Rdyn(35000f, 400f, 1000f);
            float patient = Ranges.Rlaunch(rdyn, 35000f, 1.5f, false, false);
            float counter = Ranges.Rlaunch(rdyn, 35000f, 1.5f, false, true);
            Assert.True(patient < 0.80f * 35000f);
            Assert.Equal(35000f * Ranges.CounterShotFraction, counter, 1);
            Assert.True(counter <= 35000f); // never past the static Rmax
            Assert.Equal(35000f, Ranges.Rlaunch(rdyn, 35000f, 0f, false, true), 1); // a weak pilot's range is not shortened
        }

        [Fact]
        public void AltitudeBands()
        {
            DefenceTuning t = DefenceTuning.Default;
            Assert.Equal(6000f, DefeatPlanner.Altitude(2f, 10000f, false, false, in t, 50f));
            Assert.Equal(7000f - 2400f, DefeatPlanner.Altitude(2f, 7000f, false, false, in t, 50f));
            float low = DefeatPlanner.Altitude(2f, 7000f, true, false, in t, 50f);
            Assert.True(low < 2000f); // look-down: down to the clutter floor
            Assert.True(DefeatPlanner.Altitude(2f, 200f, false, false, in t, 50f) >= 200f);
        }

        [Fact]
        public void SkillTimesFollowTheCurves()
        {
            Assert.Equal(6f, DefeatPlanner.ForgetSeconds(0f), 3);
            Assert.Equal(2f, DefeatPlanner.ForgetSeconds(2f), 3);
            Assert.Equal(4.5f, DefeatPlanner.PostLaunchHold(1f, 0.5), 3);
            Assert.True(DefeatPlanner.ReportChance > 0f && DefeatPlanner.ReportChance < 1f);
        }
    }

    public class GeometryTests
    {
        [Fact]
        public void OffsetPointTurnsRightOfBearing()
        {
            Vec3 own = Vec3.Zero;
            Vec3 tgt = new Vec3(0f, 0f, 10000f);
            Vec3 p = Geometry.OffsetPoint(own, tgt, 90f, 1000f, 500f);
            Assert.Equal(1000f, p.X, 1);
            Assert.Equal(500f, p.Y, 1);
        }

        [Fact]
        public void BeamIsPerpendicularOnOurSide()
        {
            Vec3 beam = Geometry.BeamDirection(Vec3.Zero, new Vec3(-100f, 0f, 100f), new Vec3(0f, 0f, 10000f));
            Assert.Equal(0f, Vec3.Dot(beam, new Vec3(0f, 0f, 1f)), 3);
            Assert.True(beam.X < 0f);
        }

        [Fact]
        public void ClosureAndTurn()
        {
            float c = Geometry.Closure(Vec3.Zero, new Vec3(0f, 0f, 200f), new Vec3(0f, 0f, 1000f), new Vec3(0f, 0f, -200f));
            Assert.Equal(400f, c, 1);
            Assert.True(Geometry.TurnRadius(200f, 9f) < Geometry.TurnRadius(300f, 9f));
            Assert.True(float.IsPositiveInfinity(Geometry.TimeToGo(1000f, -5f)));
        }
    }

    public class BvrTests
    {
        [Fact]
        public void LaunchRulesOrder()
        {
            var c = new LaunchCheck
            {
                Range = 30000f, Rlaunch = 32000f, MinRange = 1000f, OffBoresight = 10f, BoresightLimit = 30f,
                InFlightAtTarget = 0, MaxPerTarget = 2, StationReady = true, TrackOk = true, Now = 10f, NextShotAt = 0f,
            };
            Assert.Equal(LaunchRules.Ok, LaunchRules.Check(in c));
            c.Range = 40000f;
            Assert.Equal(LaunchRules.TooFar, LaunchRules.Check(in c));
            c.Range = 30000f;
            c.InFlightAtTarget = 2;
            Assert.Equal(LaunchRules.Saturated, LaunchRules.Check(in c));
            c.InFlightAtTarget = 0;
            c.NextShotAt = 20f;
            Assert.Equal(LaunchRules.Wait, LaunchRules.Check(in c));
        }

        [Fact]
        public void CrankAngleClamped()
        {
            Assert.Equal(55f, BvrProfile.CrankAngle(60f, 5f));
            Assert.Equal(60f, BvrProfile.CrankAngle(90f, 5f));
            Assert.Equal(25f, BvrProfile.CrankAngle(0f, 5f));
        }
    }

    public class BfmTests
    {
        private static float Cap(float speed, BfmBranch branch = BfmBranch.OffensiveMid, bool merging = false, float hisAta = 10f,
            float range = 4000f, float mil = 0.9f)
            => Bfm.HeadOnIrCap(branch, merging, hisAta, range, 6000f, speed, 200f, mil);

        [Fact]
        public void HeadOnIrCapGivesUpOnlySpeedAboveCorner()
        {
            Assert.Equal(0.75f, Cap(220f), 3);
            Assert.Equal(0.75f, Cap(300f), 3);
            Assert.Equal(0.875f, Cap(210f), 3); // fades in, no step at corner speed
            Assert.Equal(0f, Cap(200f));
            Assert.Equal(0f, Cap(80f));
            Assert.Equal(0.6f, Cap(300f, mil: 0.6f), 3); // never in afterburner
        }

        [Fact]
        public void HeadOnIrCapOnlyInAHeadOnApproachInsideHisIrRange()
        {
            Assert.Equal(0f, Cap(300f, BfmBranch.Accel));
            Assert.Equal(0f, Cap(300f, BfmBranch.Defensive));
            Assert.Equal(0f, Cap(300f, merging: true));
            Assert.Equal(0f, Cap(300f, hisAta: 40f));
            Assert.Equal(0f, Cap(300f, range: 7000f));
        }

        private static BfmSituation S(float range, float ata, float hisAta, float own = 200f, float his = 200f)
        {
            return new BfmSituation
            {
                Range = range, Ata = ata, HisAta = hisAta, OwnSpeed = own, HisSpeed = his, Corner = 200f, TurnRadius = 1000f,
                HeadingDelta = 90f, ThrustToWeight = 1f, RadarAlt = 5000f,
            };
        }

        [Fact]
        public void BranchesByGeometry()
        {
            Assert.Equal(BfmBranch.OffensiveFar, Bfm.Branch(S(9000f, 10f, 30f)));
            Assert.Equal(BfmBranch.OffensiveClose, Bfm.Branch(S(1500f, 10f, 150f)));
            Assert.Equal(BfmBranch.Defensive, Bfm.Branch(S(1500f, 160f, 20f)));
        }

        [Fact]
        public void NoseToNoseSlowDownOnlyInsideTwoTurnRadii()
        {
            // Head-on pre-merge approach (> 450 m, HisAta < 60 deg) keeps high corner energy (1.25x corner).
            BfmSituation headOn = S(1500f, 30f, 30f);
            headOn.HeadingDelta = 150f;
            Assert.Equal(250f, Bfm.SpeedTarget(BfmBranch.Neutral, in headOn, 400f), 1);

            // Close 1-circle turning fight (HisAta >= 60 deg) slows modestly to 0.88x corner, never stalling.
            BfmSituation close = S(1500f, 70f, 70f);
            close.HeadingDelta = 150f;
            Assert.Equal(176f, Bfm.SpeedTarget(BfmBranch.Neutral, in close, 400f), 1);

            // Outside two turn radii: sustained 2-circle rate speed (1.08x corner).
            BfmSituation far = S(2900f, 70f, 70f);
            far.HeadingDelta = 150f;
            Assert.Equal(216f, Bfm.SpeedTarget(BfmBranch.Neutral, in far, 400f), 1);
        }

        [Fact]
        public void TailChaseClosesAboveCornerAndGivesUpByBravery()
        {
            // 0.15.7 (author's 0.15.5 run): he flies away 3.3 km ahead at 220 m/s; the corner-speed targets held the chaser at 160 m/s.
            BfmSituation s = S(3300f, 5f, 175f, own: 190f, his: 220f);
            s.Corner = 160f;
            s.TurnRadius = 800f;
            s.Closure = -30f;
            Assert.True(Bfm.TailChase(in s));
            float v = Bfm.ChaseSpeed(in s, 300f, 400f);
            Assert.True(v > s.HisSpeed, $"chase speed {v} must exceed his {s.HisSpeed}");
            Assert.True(v <= 400f);
            // A turning fight (his nose on us) or a close target is not a chase.
            Assert.False(Bfm.TailChase(S(3300f, 5f, 40f)));
            Assert.False(Bfm.TailChase(S(1500f, 5f, 175f)));
            Assert.Equal(60f, Bfm.ChaseGiveUpSeconds);
        }

        [Fact]
        public void MergeIsNeverDeterministicWithNoise()
        {
            BfmSituation s = S(3000f, 5f, 5f);
            var seen = new System.Collections.Generic.HashSet<MergeChoice>();
            var rng = new Random(1);
            for (int i = 0; i < 200; i++)
            {
                seen.Add(Bfm.Merge(in s, 0.6f, rng.NextDouble(), rng.NextDouble(), rng.NextDouble(), rng.NextDouble(), out _));
            }
            Assert.True(seen.Count >= 3);
        }

        [Fact]
        public void ClosureLawCapsCloseIn()
        {
            Assert.True(Bfm.ClosureSpeed(600f, 300f, 0f, 200f) <= 215f);
            Assert.True(Bfm.ClosureSpeed(3000f, 300f, 0f, 200f) > 300f);
        }

        [Fact]
        public void SkillCornerDiscipline()
        {
            Assert.Equal(0f, Bfm.MinPullSpeed(0f, 200f));
            Assert.Equal(140f, Bfm.MinPullSpeed(1f, 200f), 2);
            Assert.Equal(200f, Bfm.MinPullSpeed(2f, 200f));
        }
    }

    public class GunsAndSeparationTests
    {
        [Fact]
        public void FireDisciplineBySkillReserveAndJink()
        {
            // Tracking range grows slightly with skill (0.42 / 0.42 / 0.45 / 0.48 of gun range); a snapshot stays at 0.6.
            Assert.Equal(756f, GunsLogic.FireRange(1800f, false, 0f), 1);
            Assert.Equal(756f, GunsLogic.FireRange(1800f, false, 1f), 1);
            Assert.Equal(810f, GunsLogic.FireRange(1800f, false, 2f), 1);
            Assert.Equal(864f, GunsLogic.FireRange(1800f, false, 4f), 1);
            Assert.Equal(1080f, GunsLogic.FireRange(1800f, true, 2f), 1);
            // Reserve: under 20 % of the load, only inside 400 m, and only while another enemy is near.
            Assert.True(GunsLogic.ReserveHold(100, 750, 600f, true));
            Assert.False(GunsLogic.ReserveHold(100, 750, 600f, false));
            Assert.False(GunsLogic.ReserveHold(100, 750, 350f, true));
            Assert.False(GunsLogic.ReserveHold(400, 750, 600f, true));
            Assert.False(GunsLogic.ReserveHold(100, 0, 600f, true));
            // Jinking: two samples over 2 g with the plane turned more than 60°.
            var up = new Vec3(0f, 60f, 0f);
            var side = new Vec3(60f, 0f, 0f);
            Assert.True(GunsLogic.Jinking(up, side));
            Assert.False(GunsLogic.Jinking(up, up * 0.9f));
            Assert.False(GunsLogic.Jinking(new Vec3(0f, 5f, 0f), side)); // a gentle turn is not a jink
        }

        [Fact]
        public void JinkReachFromBehindIsTheTrackingRange()
        {
            // 0.15.7: a bandit 1 km behind (tracking shot, 810 m reach for the 20 mm) no longer triggers a jink; ahead of our 3/9 he still does.
            Assert.False(GunsLogic.JinkTrigger(1000f, 1800f, 5f, 0.1f, 2f, 150f, true, heIsBehindUs: true));
            Assert.True(GunsLogic.JinkTrigger(700f, 1800f, 5f, 0.1f, 2f, 150f, true, heIsBehindUs: true));
            Assert.True(GunsLogic.JinkTrigger(1000f, 1800f, 5f, 0.1f, 2f, 150f, true, heIsBehindUs: false));
        }

        [Fact]
        public void TrackPointLeavesTheEnergyClimbRangeOnTheSameLine()
        {
            var self = new Vec3(100f, 4000f, 100f);
            var near = new Vec3(1100f, 4500f, 600f);
            Vec3 moved = Geometry.OutsideEnergyClimb(self, near);
            Assert.Equal(Geometry.EnergyClimbClear, Vec3.Distance(self, moved), 1);
            Assert.True(Vec3.Angle(near - self, moved - self) < 0.01f);
            var far = new Vec3(5000f, 4000f, 100f);
            Assert.Equal(far.X, Geometry.OutsideEnergyClimb(self, far).X);
        }

        [Fact]
        public void GunWindow()
        {
            Assert.True(GunsLogic.Entry(500f, 1000f, 20f, false));
            Assert.False(GunsLogic.Entry(500f, 1000f, 20f, true));
            Assert.True(GunsLogic.Exit(1200f, 1000f, 10f, false));
            Assert.True(GunsLogic.Exit(500f, 1000f, 60f, false));
            Assert.Equal(3.5f, GunsLogic.FireTolerance(10f, 50f));
            Assert.Equal(0.7f, GunsLogic.FireTolerance(1f, 5000f, snapshot: false)); // V12
            Assert.Equal(1.1f, GunsLogic.FireTolerance(1f, 5000f, snapshot: true));
        }

        [Fact]
        public void FineTrackFliesTheErrorWithoutBigRolls()
        {
            Assert.True(FineTrack.Want(false, 5.9f));
            Assert.False(FineTrack.Want(false, 6.1f));
            Assert.True(FineTrack.Want(true, 8.9f));
            Assert.False(FineTrack.Want(true, 9.1f));

            var ft = new FineTrack();
            ft.Begin(-0.1f, 0f, 0f);                        // the autopilot was pulling a little (game sign: negative)
            ft.Step(1f, 0f, 0.02f, out float pUp, out float rUp, out float yUp);
            Assert.True(pUp < -0.1f);                       // pull harder for an aim point above the gun axis
            Assert.Equal(0f, yUp, 3);

            ft.Begin(0f, 0f, 0f);
            ft.Step(-2f, 2f, 0.02f, out float pDown, out float rDown, out float yDown);
            Assert.True(pDown > 0f);                       // a small error below the nose is a push (game sign), not a roll to inverted
            Assert.True(yDown > 0f);                       // rudder towards the side error
            Assert.True(rDown < 0f);                       // under negative load, roll left swings it right
            Assert.True(System.Math.Abs(rDown) <= FineTrack.RollLimit);
        }

        [Fact]
        public void FireWindowLooksAheadOnlyOnAClosingError()
        {
            Assert.True(GunsLogic.InFireWindow(0.4f, 0f, 0.5f));
            Assert.False(GunsLogic.InFireWindow(2f, 0f, 0.5f));
            Assert.True(GunsLogic.InFireWindow(2f, -8f, 0.5f));    // 2 − 8 × 0.25 = 0 < 0.5
            Assert.False(GunsLogic.InFireWindow(2f, 8f, 0.5f));    // opening: no credit
            Assert.False(GunsLogic.InFireWindow(6f, -100f, 0.5f)); // rate clamped to −20 °/s: 6 − 5 = 1
        }

        [Fact]
        public void JinkTriggerAndRandomSide()
        {
            Assert.True(GunsLogic.JinkTrigger(500f, 1000f, 5f, 0.1f, 2f, 120f, true));
            Assert.False(GunsLogic.JinkTrigger(500f, 1000f, 40f, 0.1f, 2f, 120f, true));
            // Head-on: both noses on each other, we have a gun: shoot, do not jink (0.12.0 NUC_Guns1v1 deadlock).
            Assert.False(GunsLogic.JinkTrigger(500f, 1000f, 2f, 0.1f, 0.1f, 3f, true));
            // ... but with no gun of our own we still jink.
            Assert.True(GunsLogic.JinkTrigger(500f, 1000f, 2f, 0.1f, 0.1f, 3f, false));
            // Beyond the range he would fire from (0.6 x gun range): no jink, the BFM turn answers.
            Assert.False(GunsLogic.JinkTrigger(700f, 1000f, 5f, 0.1f, 2f, 120f, true));
            // Fire range: snapshot 0.6, tracking 0.45 of the gun's range.
            Assert.Equal(1080f, GunsLogic.FireRange(1800f, true), 1);
            Assert.Equal(810f, GunsLogic.FireRange(1800f, false), 1);
            // Reaction before a jink: the weak pilot late, the strong one just in time.
            Assert.Equal(1.5f, GunsLogic.JinkReactionSeconds(0f), 2);
            Assert.Equal(0.5f, GunsLogic.JinkReactionSeconds(1f), 2);
            Assert.Equal(0.2f, GunsLogic.JinkReactionSeconds(2f), 2);
        }

    }

    public class IrRampDefeatTests
    {
        [Fact]
        public void PreRampWindowTriggersEarlyDenseFlaresBeforeRampCompletes()
        {
            // Without ramp awareness, a missile at 4.2 km (TTI 6.5 s) is outside the 3.5 km flare envelope.
            Assert.True(float.IsPositiveInfinity(DefeatPlanner.FlareInterval(1f, 4200f, 10000f, 6.5f, 3.5f, 0f)));

            // With 0.35 IRSeeker ramp starting at 5 s, at age 3.5 s and 4.2 km / 6.5 s TTI we flare early at close interval.
            Assert.True(DefeatPlanner.InIrPreRampWindow(4200f, 6.5f, 3.5f, 5f));
            float earlyInterval = DefeatPlanner.FlareInterval(1f, 4200f, 10000f, 6.5f, 3.5f, 5f);
            Assert.Equal(PilotSkill.FlareIntervalClose.At(1f), earlyInterval, 3);

            // Too early (age 1.0 s < 5 - 2.5) or after ramp window (age 7.0 s > 5 + 1.0) does not trigger pre-ramp.
            Assert.False(DefeatPlanner.InIrPreRampWindow(4200f, 6.5f, 1.0f, 5f));
            Assert.False(DefeatPlanner.InIrPreRampWindow(4200f, 6.5f, 7.0f, 5f));

            // Too far (> 4.5 km and TTI > 8.5 s) does not waste flares.
            Assert.False(DefeatPlanner.InIrPreRampWindow(6000f, 12f, 4.0f, 5f));
        }

        [Fact]
        public void FlareProgram_SustainsBurstsInCloseAndPreRampAndScalesByAirframeAndSkill()
        {
            // Outside envelope (> 3.5 km, TTI > 4.5 s, not in pre-ramp) -> inactive.
            FlareProgram far = DefeatPlanner.ComputeFlareProgram(1f, 4200f, 10000f, 6.5f, 1.0f, 5f, coldAirframe: false);
            Assert.False(far.Active);

            // Pre-ramp window (4.2 km, TTI 6.5 s, age 3.5 s, ramp 5 s) -> active sustained burst.
            FlareProgram preRampHot = DefeatPlanner.ComputeFlareProgram(1f, 4200f, 10000f, 6.5f, 3.5f, 5f, coldAirframe: false);
            Assert.True(preRampHot.Active);
            Assert.Equal(PilotSkill.FlareBurstHoldHot.At(1f), preRampHot.BurstHoldSeconds, 3);
            Assert.Equal(PilotSkill.FlareGapClose.At(1f), preRampHot.BurstGapSeconds, 3);

            // Close hot vs cold: hot holds longer and has tighter gap than cold.
            FlareProgram closeHot = DefeatPlanner.ComputeFlareProgram(2f, 2000f, 10000f, 2.5f, 2.0f, 5f, coldAirframe: false);
            FlareProgram closeCold = DefeatPlanner.ComputeFlareProgram(2f, 2000f, 10000f, 2.5f, 2.0f, 5f, coldAirframe: true);
            Assert.True(closeHot.Active && closeCold.Active);
            Assert.True(closeHot.BurstHoldSeconds > closeCold.BurstHoldSeconds);
            Assert.True(closeHot.BurstGapSeconds < closeCold.BurstGapSeconds);
            Assert.True(closeHot.BurstHoldSeconds >= 1.5f);
            Assert.True(closeHot.BurstGapSeconds <= 0.3f);

            // Medium band (3.1 km, TTI 5.0 s, outside pre-ramp) -> moderate burst & 1.6 s gap (not 7.67 s).
            FlareProgram med = DefeatPlanner.ComputeFlareProgram(1f, 3100f, 10000f, 5.0f, 7.0f, 5f, coldAirframe: false);
            Assert.True(med.Active);
            Assert.Equal(0.60f, med.BurstHoldSeconds, 3);
            Assert.Equal(1.60f, med.BurstGapSeconds, 3);

            // Interval scale multiplies gap cleanly.
            FlareProgram scaled = DefeatPlanner.ComputeFlareProgram(1f, 2000f, 10000f, 2.5f, 2.0f, 5f, coldAirframe: false, intervalScale: 2f);
            Assert.Equal(PilotSkill.FlareGapClose.At(1f) * 2f, scaled.BurstGapSeconds, 3);
        }

        [Fact]
        public void PreemptiveFlareProgram_PopulatesBubbleAndTightensWithSkill()
        {
            FlareProgram weakHot = DefeatPlanner.ComputePreemptiveFlare(0f, coldAirframe: false);
            FlareProgram strongHot = DefeatPlanner.ComputePreemptiveFlare(2f, coldAirframe: false);
            FlareProgram strongCold = DefeatPlanner.ComputePreemptiveFlare(2f, coldAirframe: true);

            Assert.True(weakHot.Active && strongHot.Active && strongCold.Active);
            Assert.Equal(0.55f, strongHot.BurstHoldSeconds, 3);
            Assert.Equal(0.30f, strongCold.BurstHoldSeconds, 3);
            Assert.True(weakHot.BurstGapSeconds > strongHot.BurstGapSeconds);
            Assert.Equal(PilotSkill.PreemptiveFlareGap.At(2f), strongHot.BurstGapSeconds, 3);
        }
    }

    public class TacticalPlanAndBvrOrderTests
    {
        [Fact]
        public void BvrProfileChooseIsMonotonicWithThreatScore()
        {
            var p = new ProfileInputs
            {
                Skill = 4f,
                OwnBestRange = 40000f,
                HisBestRange = 30000f, // we outrange him so Skate stays Skate
            };
            // Roll = 0.99 gives max cap (tier 3) so the raw score->tier mapping is observed directly.
            Assert.Equal(BvrProfileKind.Wall, BvrProfile.Choose(in p, 5, 0.99));
            Assert.Equal(BvrProfileKind.Skate, BvrProfile.Choose(in p, 15, 0.99));
            Assert.Equal(BvrProfileKind.Offset, BvrProfile.Choose(in p, 25, 0.99));
            Assert.Equal(BvrProfileKind.CrankNotch, BvrProfile.Choose(in p, 35, 0.99));
        }

        [Fact]
        public void TacticalPlannerPrioritizesRtbSamEscapeAndClearSix()
        {
            var rtb = new TacticalSnapshot { ShouldRtb = true, HomeTurnSign = -1f, ArmedAa = true, HasTarget = true };
            TacticalIntent r1 = TacticalPlanner.Evaluate(in rtb);
            Assert.Equal(NextIntent.Rtb, r1.Next);
            Assert.Equal(-1f, r1.PreferTurnSign);

            var sam = new TacticalSnapshot
            {
                ArmedAa = true, HasTarget = true, TargetInWvr = true,
                SamBoundaryAhead = true, SamEscapeTurnSign = 1f, TargetTurnSign = -1f,
            };
            TacticalIntent r2 = TacticalPlanner.Evaluate(in sam);
            Assert.Equal(NextIntent.RecommitWvr, r2.Next);
            Assert.Equal(1f, r2.PreferTurnSign);
            Assert.True(r2.SamBoundaryAhead);

            var ally = new TacticalSnapshot
            {
                ArmedAa = true, HasTarget = true, TargetInWvr = true,
                ClearSixTargetId = 77, ClearSixTurnSign = -1f,
            };
            TacticalIntent r3 = TacticalPlanner.Evaluate(in ally);
            Assert.Equal(NextIntent.ClearSixAlly, r3.Next);
            Assert.Equal(77u, r3.SecondaryTargetId);
            Assert.Equal(-1f, r3.PreferTurnSign);

            // TurnSign: forward +Z, goal +X (right) -> +1; goal -X (left) -> -1.
            Assert.Equal(1f, TacticalPlanner.TurnSign(new Vec3(0f, 0f, 1f), new Vec3(10f, 0f, 0f)));
            Assert.Equal(-1f, TacticalPlanner.TurnSign(new Vec3(0f, 0f, 1f), new Vec3(-10f, 0f, 0f)));
        }
    }

}
