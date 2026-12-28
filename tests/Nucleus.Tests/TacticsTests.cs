using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public class PilotSkillTests
    {
        [Theory]
        [InlineData(1f, 1f)]
        [InlineData(0f, 0f)]
        [InlineData(2f, 2f)]
        [InlineData(4f, 4f)]
        [InlineData(5f, 4f)]
        [InlineData(-1f, 0f)]
        [InlineData(float.NaN, 1f)]
        public void Clamp_KeepsTheGameRange(float skill, float expected)
        {
            Assert.Equal(expected, PilotSkill.Clamp(skill), 4);
        }

        [Fact]
        public void At_IsPiecewiseLinearThroughTheAnchors()
        {
            Assert.Equal(10f, PilotSkill.At(0f, 10f, 4f, 3f), 4);
            Assert.Equal(7f, PilotSkill.At(0.5f, 10f, 4f, 3f), 4);
            Assert.Equal(4f, PilotSkill.At(1f, 10f, 4f, 3f), 4);
            Assert.Equal(3.5f, PilotSkill.At(1.5f, 10f, 4f, 3f), 4);
            Assert.Equal(3f, PilotSkill.At(2f, 10f, 4f, 3f), 4);
            Assert.Equal(3f, PilotSkill.At(9f, 10f, 4f, 3f), 4);
        }

        [Fact]
        public void AtGeo_SpansOrdersOfMagnitude()
        {
            Assert.Equal(0.5f, PilotSkill.AtGeo(0f, 0.5f, 0.2f, 0.01f), 4);
            Assert.Equal(0.2f, PilotSkill.AtGeo(1f, 0.5f, 0.2f, 0.01f), 4);
            Assert.Equal(0.01f, PilotSkill.AtGeo(2f, 0.5f, 0.2f, 0.01f), 4);
            Assert.Equal(Math.Sqrt(0.2 * 0.01), PilotSkill.AtGeo(1.5f, 0.5f, 0.2f, 0.01f), 4);
        }

        [Theory]
        [InlineData(-1f, 3.5f, 0.25f, 1f, 0f, 3.5f)]    // HQ-spawned bot
        [InlineData(-1f, 3.5f, 0.25f, 1f, 1f, 3.75f)]
        [InlineData(-1f, 3.5f, 0.25f, 1f, -1f, 3.25f)]
        [InlineData(-1f, 3.5f, 0.25f, 1f, 9f, 3.75f)]   // the roll is bounded
        [InlineData(-1f, 3.5f, 0.25f, 0.5f, 0f, 3f)]    // the mission's multiplier still counts
        [InlineData(-1f, 3.5f, 0.25f, 2f, 1f, 4f)]      // clamped
        [InlineData(-1f, -1f, 0.25f, 1.3f, 1f, 1.3f)]   // base off: the game's skill, no spread
        [InlineData(2f, 3.5f, 0.25f, 0f, -1f, 2f)]      // the override wins
        [InlineData(0f, 3.5f, 0.25f, 2f, 1f, 0f)]
        [InlineData(-1f, 3.5f, 0.25f, float.NaN, 0f, 3.5f)]
        public void Resolve_OverrideThenBaseThenGame(float over, float baseSkill, float spread, float game, float roll, float expected)
        {
            Assert.Equal(expected, PilotSkill.Resolve(over, baseSkill, spread, game, roll), 4);
        }

        [Fact]
        public void Curves_HitTheirAnchors()
        {
            SkillCurve[] curves =
            {
                PilotSkill.PerceiveSeconds, PilotSkill.GeometrySeconds, PilotSkill.RadarNoticeSeconds, PilotSkill.IrNoticeSeconds,
                PilotSkill.RearIrPenaltySeconds, PilotSkill.LookoutHalfAngle, PilotSkill.AimSigmaDeg, PilotSkill.TrackingFireFraction, PilotSkill.JinkReactionSeconds,
                PilotSkill.DefenceErrorChance, PilotSkill.BeamErrorDeg, PilotSkill.LastDitchSeconds, PilotSkill.FlareIntervalClose,
                PilotSkill.NotchFloor, PilotSkill.DefenceBandMin, PilotSkill.ForgetSeconds, PilotSkill.PostLaunchHoldSeconds,
                PilotSkill.AssumeShotSeconds, PilotSkill.VisualRetentionSeconds, PilotSkill.BlindPullSeconds, PilotSkill.CornerDeficit,
                PilotSkill.MergeNoise, PilotSkill.LaunchFraction, PilotSkill.SpoofSeconds,
            };
            foreach (SkillCurve c in curves)
            {
                Assert.Equal(c.Weak, c.At(0f), 4);
                Assert.Equal(c.Normal, c.At(1f), 4);
                Assert.Equal(c.Strong, c.At(2f), 4);
                Assert.Equal(c.Elite, c.At(4f), 4);
            }
            Assert.Equal(0f, PilotSkill.DefenceErrorChance.At(4f), 4);
            Assert.Equal(180f, PilotSkill.LookoutHalfAngle.At(4f), 4);
        }

        [Fact]
        public void Curves_ImproveMonotonicallyTowardStrong()
        {
            // Smaller is better for times, errors and floors; larger for the lookout, retention and blind pull.
            Assert.True(PilotSkill.PerceiveSeconds.At(0f) > PilotSkill.PerceiveSeconds.At(1f) && PilotSkill.PerceiveSeconds.At(1f) > PilotSkill.PerceiveSeconds.At(2f));
            Assert.True(PilotSkill.DefenceErrorChance.At(0f) > PilotSkill.DefenceErrorChance.At(2f));
            Assert.True(PilotSkill.AimSigmaDeg.At(0f) > PilotSkill.AimSigmaDeg.At(1f) && PilotSkill.AimSigmaDeg.At(1f) > PilotSkill.AimSigmaDeg.At(2f));
            Assert.True(PilotSkill.LookoutHalfAngle.At(2f) > PilotSkill.LookoutHalfAngle.At(0f));
            Assert.True(PilotSkill.VisualRetentionSeconds.At(2f) > PilotSkill.VisualRetentionSeconds.At(0f));
        }

        [Fact]
        public void FlareInterval_MatchesSkillAnchorsAtTheEnds()
        {
            Assert.Equal(2.8f, PilotSkill.FlareIntervalClose.At(0f), 3);
            Assert.Equal(1.5f, PilotSkill.FlareIntervalClose.At(2f), 3);
            Assert.Equal(1.4f, PilotSkill.FlareIntervalClose.At(4f), 3);

            // Sustained flare burst curves improve monotonically with skill.
            Assert.True(PilotSkill.FlareBurstHoldHot.At(0f) < PilotSkill.FlareBurstHoldHot.At(1f)
                && PilotSkill.FlareBurstHoldHot.At(1f) < PilotSkill.FlareBurstHoldHot.At(2f));
            Assert.True(PilotSkill.FlareBurstHoldCold.At(0f) < PilotSkill.FlareBurstHoldCold.At(1f)
                && PilotSkill.FlareBurstHoldCold.At(1f) < PilotSkill.FlareBurstHoldCold.At(2f));
            Assert.True(PilotSkill.FlareGapClose.At(0f) > PilotSkill.FlareGapClose.At(1f)
                && PilotSkill.FlareGapClose.At(1f) > PilotSkill.FlareGapClose.At(2f));
            Assert.True(PilotSkill.PreemptiveFlareGap.At(0f) > PilotSkill.PreemptiveFlareGap.At(1f)
                && PilotSkill.PreemptiveFlareGap.At(1f) > PilotSkill.PreemptiveFlareGap.At(2f));
        }
    }

    public class DefencePlannerTests
    {
        private static readonly DefenceTuning T = DefenceTuning.Default;

        private static DefenceSituation Situation(float tti, float missileSpeed, bool motor, float turn) => new DefenceSituation
        {
            TimeToImpact = tti,
            MissileSpeed = missileSpeed,
            OwnSpeed = 300f,
            MotorOn = motor,
            TurnToDragSeconds = turn,
        };

        [Fact]
        public void TurnSeconds_MatchesTurnRate()
        {
            // 180 deg at 300 m/s and 8 g: pi * 300 / (9.81 * 8) = 12.0 s.
            Assert.Equal(12.01f, DefencePlanner.TurnSeconds(180f, 300f, 8f), 1);
            Assert.Equal(6.0f, DefencePlanner.TurnSeconds(90f, 300f, 8f), 1);
            Assert.Equal(0f, DefencePlanner.TurnSeconds(0f, 300f, 8f));
        }

        [Fact]
        public void Best_BeamsAgainstAPoweredOrFastMissile()
        {
            Assert.Equal(DefenceManeuver.Beam, DefencePlanner.Best(Situation(30f, 400f, true, 6f), T));   // motor on
            Assert.Equal(DefenceManeuver.Beam, DefencePlanner.Best(Situation(30f, 900f, false, 6f), T));  // 3x our speed
        }

        [Fact]
        public void Best_BeamsWithoutTimeToTurnAway()
        {
            // Seen in 0.2.0 traces: drag chosen with ~10 s to impact and a 10 s turn — the bot died mid-turn.
            Assert.Equal(DefenceManeuver.Beam, DefencePlanner.Best(Situation(10f, 400f, false, 10f), T));
        }

        [Fact]
        public void Best_DragsASlowBurntOutMissileWithTime()
        {
            Assert.Equal(DefenceManeuver.Drag, DefencePlanner.Best(Situation(20f, 400f, false, 10f), T));
        }

        [Fact]
        public void Best_BeamsAMissileThatHasNotLitItsMotorYet()
        {
            // Tracker #87: a SARH missile 1 s after a ship's vertical launch, 22 m/s, 465 s to impact. The bot ran and was hit after 14 s.
            Assert.Equal(DefenceManeuver.Beam, DefencePlanner.Best(Situation(465f, 22f, DefencePlanner.MotorOn(false, 1.05f), 6f), T));
            Assert.Equal(DefenceManeuver.Drag, DefencePlanner.Best(Situation(20f, 400f, DefencePlanner.MotorOn(false, 25f), 10f), T));
            Assert.True(DefencePlanner.MotorOn(true, 10f));
        }

        [Fact]
        public void Best_UnknownImpactTimeBeams()
        {
            Assert.Equal(DefenceManeuver.Beam, DefencePlanner.Best(Situation(float.NaN, 300f, false, 1f), T));
        }

        [Fact]
        public void Wrong_NeverReturnsTheBest()
        {
            foreach (DefenceManeuver best in new[] { DefenceManeuver.Beam, DefenceManeuver.Drag, DefenceManeuver.Break })
            {
                Assert.NotEqual(best, DefencePlanner.Wrong(best, 0.1));
                Assert.NotEqual(best, DefencePlanner.Wrong(best, 0.9));
                Assert.NotEqual(DefencePlanner.Wrong(best, 0.1), DefencePlanner.Wrong(best, 0.9));
            }
        }

        [Fact]
        public void EvadeAltitude_DivesOnlyUnderALookDownMissile()
        {
            // Look-down missile: down to the skill floor (weak 150 m, normal/strong 90 m, but not below the aircraft minimum).
            Assert.Equal(150f, DefencePlanner.EvadeAltitude(0f, true, false, 5000f, 20f), 2);
            Assert.Equal(90f, DefencePlanner.EvadeAltitude(1f, true, false, 5000f, 20f), 2);
            Assert.Equal(90f, DefencePlanner.EvadeAltitude(2f, true, false, 5000f, 20f), 2);
            Assert.Equal(100f, DefencePlanner.EvadeAltitude(2f, true, false, 5000f, 100f), 2);
            // Ground launcher: down as well.
            Assert.Equal(90f, DefencePlanner.EvadeAltitude(1f, false, true, 5000f, 20f), 2);
            // Missile below us: hold the altitude.
            Assert.Equal(5000f, DefencePlanner.EvadeAltitude(1f, false, false, 5000f, 20f), 2);
        }

        [Fact]
        public void LookDown_UsesTheMargin()
        {
            Assert.True(DefencePlanner.LookDown(5300f, 5000f, T));
            Assert.False(DefencePlanner.LookDown(5100f, 5000f, T));
            Assert.False(DefencePlanner.LookDown(3000f, 5000f, T));
        }

        [Fact]
        public void LastDitch_StrongBreaksLate()
        {
            Assert.Equal(1.15f, DefencePlanner.LastDitchSeconds(0f), 3);
            Assert.Equal(0.95f, DefencePlanner.LastDitchSeconds(1f), 3);
            Assert.Equal(0.85f, DefencePlanner.LastDitchSeconds(2f), 3);
            Assert.Equal(0.75f, DefencePlanner.LastDitchSeconds(4f), 3);
        }

        [Fact]
        public void ShouldLastDitch_BlocksRadarNotchClutterCoverAndHeavyAirframes()
        {
            // Opt-in disabled -> false.
            Assert.False(DefeatPlanner.ShouldLastDitch(false, false, false, false, false, false, false, 0.8f, 0.95f, 5f, 1500f, 1500f, 0f, 9f, 250f, 180f));
            // Turning onto radar notch -> false.
            Assert.False(DefeatPlanner.ShouldLastDitch(true, true, false, false, false, true, false, 0.8f, 0.95f, 5f, 1500f, 1500f, 0f, 9f, 250f, 180f));
            // Low-alt radar clutter (<= 600 m) -> false.
            Assert.False(DefeatPlanner.ShouldLastDitch(true, true, false, false, false, false, false, 0.8f, 0.95f, 5f, 550f, 90f, 0f, 9f, 250f, 180f));
            // Actively diving to clutter floor -> false.
            Assert.False(DefeatPlanner.ShouldLastDitch(true, true, false, false, false, false, false, 0.8f, 0.95f, 5f, 900f, 90f, -25f, 9f, 250f, 180f));
            // Terrain cover / cold IR / AWACS / non-agile / off-axis missile -> false.
            Assert.False(DefeatPlanner.ShouldLastDitch(true, false, false, true, false, false, false, 0.8f, 0.95f, 5f, 1500f, 1500f, 0f, 9f, 250f, 180f));
            Assert.False(DefeatPlanner.ShouldLastDitch(true, false, false, false, true, false, false, 0.8f, 0.95f, 5f, 1500f, 1500f, 0f, 9f, 250f, 180f));
            Assert.False(DefeatPlanner.ShouldLastDitch(true, true, true, false, false, false, false, 0.8f, 0.95f, 5f, 5000f, 5000f, 0f, 9f, 250f, 180f));
            Assert.False(DefeatPlanner.ShouldLastDitch(true, false, false, false, false, false, false, 0.8f, 0.95f, 5f, 1500f, 1500f, 0f, 5.5f, 250f, 180f));
            Assert.False(DefeatPlanner.ShouldLastDitch(true, false, false, false, false, false, false, 0.8f, 0.95f, 35f, 1500f, 1500f, 0f, 9f, 250f, 180f));

            // Allowed: agile fighter, high-alt radar already beamed, on-axis, inside TTI.
            Assert.True(DefeatPlanner.ShouldLastDitch(true, true, false, false, false, false, false, 0.8f, 0.95f, 10f, 2000f, 1500f, 0f, 9f, 250f, 180f));
            // Allowed: agile fighter, flare-dry IR gets +0.35 s extension.
            Assert.True(DefeatPlanner.ShouldLastDitch(true, false, false, false, false, false, true, 1.2f, 0.95f, 10f, 400f, 400f, 0f, 9f, 250f, 180f));
            Assert.False(DefeatPlanner.ShouldLastDitch(true, false, false, false, false, false, false, 1.2f, 0.95f, 10f, 400f, 400f, 0f, 9f, 250f, 180f));
        }

        [Fact]
        public void LastDitchDirection_BeamingSnapsOrthogonallyNotStraightAhead()
        {
            // Aircraft flying East (beaming), missile flying South: snap must be vertical (orthogonal to both), NOT East.
            var ownPos = new Vec3(0f, 500f, 0f);
            var ownVel = new Vec3(250f, 0f, 0f);
            var mPos = new Vec3(0f, 500f, 800f);
            var mVel = new Vec3(0f, 0f, -700f);

            // Below 900 m AGL: snaps UP (never into ground).
            Vec3 lowSnap = Geometry.LastDitchDirection(ownPos, ownVel, mPos, mVel, 400f, 1f);
            Assert.True(lowSnap.Y > 0.95f);
            Assert.True(System.Math.Abs(Vec3.Dot(lowSnap, ownVel.Normalized)) < 0.1f);

            // Above 900 m AGL and level: snaps DOWN to reverse vertical trend / gain energy.
            Vec3 highLevelSnap = Geometry.LastDitchDirection(ownPos, ownVel, mPos, mVel, 2000f, 1f);
            Assert.True(highLevelSnap.Y < -0.95f);

            // Above 900 m AGL and already diving steeply: snaps UP to maximize acceleration reversal.
            Vec3 highDiveSnap = Geometry.LastDitchDirection(ownPos, new Vec3(250f, -40f, 0f), mPos, mVel, 2000f, 1f);
            Assert.True(highDiveSnap.Y > 0.9f);

            // Head-on (v parallel to mv): breaks 90 deg horizontally on beamSide.
            Vec3 headOnSnap = Geometry.LastDitchDirection(ownPos, new Vec3(0f, 0f, 250f), mPos, mVel, 2000f, 1f);
            Assert.True(System.Math.Abs(headOnSnap.X) > 0.9f);
            Assert.True(System.Math.Abs(headOnSnap.Z) < 0.1f);
        }

        [Fact]
        public void TimeToImpact_GuardsAgainstOpening()
        {
            Assert.Equal(10f, DefencePlanner.TimeToImpact(8000f, 800f), 3);
            Assert.Equal(8000f, DefencePlanner.TimeToImpact(8000f, -50f), 3); // opening: closure clamped to 1 m/s
        }

        [Fact]
        public void IsMoreUrgentThreat_PrioritizesLowerTtiOverRawDistance()
        {
            // Reproduces 21.12 Bookmark #1 (Vagrant #1676): fast head-on Scythe (11.4 km, TTI 8.9 s)
            // must beat slower off-axis Scimitar (8.9 km, TTI 13.0 s).
            Assert.True(DefeatPlanner.IsMoreUrgentThreat(8.9f, 11432f, 13.0f, 8915f));
            Assert.False(DefeatPlanner.IsMoreUrgentThreat(13.0f, 8915f, 8.9f, 11432f));

            // Within 0.5 s TTI tie-break band: shorter distance wins (prevents salvo ping-pong).
            Assert.True(DefeatPlanner.IsMoreUrgentThreat(8.9f, 11362f, 8.8f, 11432f));
            Assert.False(DefeatPlanner.IsMoreUrgentThreat(8.8f, 11432f, 8.9f, 11362f));

            // Finite TTI always beats non-closing (+Infinity).
            Assert.True(DefeatPlanner.IsMoreUrgentThreat(12.0f, 15000f, float.PositiveInfinity, 5000f));
        }

        [Fact]
        public void ComputeIrNoticeDelay_RearMawsNoticedWithSkillPenaltyAndTtiCap()
        {
            // Reproduces 21.12 Bookmark #2 (A-19 Brawler #1839, skill 1): IR launch at 4518 m, 160 deg off-nose (rear-6).
            // Must be noticed immediately with rear penalty (~1.30 s), never left unseen (NaN) down to 800 m.
            float rearDelay = DefeatPlanner.ComputeIrNoticeDelay(1f, 4518f, 160f, 9.5f, preWarned: false, 0.35f, 800f);
            Assert.False(float.IsNaN(rearDelay));
            Assert.Equal(0.35f + 0.50f + 0.45f, rearDelay, 3);

            // Front-hemisphere or datalink-promoted IR missile skips rear penalty.
            float frontDelay = DefeatPlanner.ComputeIrNoticeDelay(1f, 4518f, 60f, 9.5f, preWarned: false, 0.35f, 800f);
            float dlDelay = DefeatPlanner.ComputeIrNoticeDelay(1f, 4518f, 160f, 9.5f, preWarned: true, 0.35f, 800f);
            Assert.Equal(0.35f + 0.50f, frontDelay, 3);
            Assert.Equal(frontDelay, dlDelay, 3);

            // Close ambush (TTI 1.2 s) caps notice delay so flares deploy before impact.
            float ambushDelay = DefeatPlanner.ComputeIrNoticeDelay(1f, 487f, 151f, 1.2f, preWarned: false, 0.35f, 800f);
            Assert.True(ambushDelay <= 0.31f, $"Expected urgent TTI cap <= 0.30 s, got {ambushDelay}");
        }

        [Fact]
        public void SelfDefencePolicy_BvrRespectsOffMissionCapForStrike()
        {
            // Reproduces 21.12 VT-7 Vagrant #1969 (mission_abandon): Strike bot with 9 AG stores must exit BVR at >= 15 s.
            var inp = new SelfDefenceInput
            {
                IsAgMission = true,
                HasPrimaryAg = true,
                HasAaMissile = true,
                Range = 8000f,
                SelfDefRadius = 15000f,
                HisAtaDeg = 20f,
                HisSpeedMps = 220f,
                TargetIsHelo = false,
                BanditLockedUs = true,
                LocalRisk = 0.1f,
                Alr = 0.42f,
                TargetInSamCover = false,
                OffMissionSeconds = 5f,
            };
            Assert.True(SelfDefencePolicy.AllowAirEngagement(in inp, isWvr: false));

            inp.OffMissionSeconds = SelfDefencePolicy.MaxOffMissionSeconds;
            Assert.False(SelfDefencePolicy.AllowAirEngagement(in inp, isWvr: false));
        }

    }

    public class TacticsTraceSchemaTests
    {
        [Fact]
        public void EveryKindHasItsOwnSchema()
        {
            foreach (Nucleus.Pure.Diagnostics.TraceKind kind in Enum.GetValues(typeof(Nucleus.Pure.Diagnostics.TraceKind)))
            {
                var schema = Nucleus.Pure.Diagnostics.TraceSchema.For(kind);
                if (kind != Nucleus.Pure.Diagnostics.TraceKind.Raw)
                {
                    Assert.NotEqual("raw", schema.Event);
                }
            }
            Assert.Equal("brain_defeat", Nucleus.Pure.Diagnostics.TraceSchema.For(Nucleus.Pure.Diagnostics.TraceKind.BrainDefeat).Event);
            Assert.Equal("skill", Nucleus.Pure.Diagnostics.TraceSchema.For(Nucleus.Pure.Diagnostics.TraceKind.BotSpawn).F[0]);
            Assert.Equal("msl_launch", Nucleus.Pure.Diagnostics.TraceSchema.For(Nucleus.Pure.Diagnostics.TraceKind.MissileLaunch).Event);
            Assert.Equal("msl_end", Nucleus.Pure.Diagnostics.TraceSchema.For(Nucleus.Pure.Diagnostics.TraceKind.MissileEnd).Event);
            Assert.Equal("tti", Nucleus.Pure.Diagnostics.TraceSchema.For(Nucleus.Pure.Diagnostics.TraceKind.BrainDefeat).F[1]);
        }
    }
}
