using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Element;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V32: who flies defensively, when it is too late to turn cold, and a pair that keeps guiding its missile.</summary>
    public class DefensiveRoleTests
    {
        [Theory]
        [InlineData(false, MissionType.Strike, false, true, false)] // nothing for the ground on board
        [InlineData(true, MissionType.Intercept, false, true, false)] // an air task fights
        [InlineData(true, MissionType.Cap, true, true, false)]
        [InlineData(true, MissionType.Escort, false, false, false)]
        [InlineData(true, MissionType.Strike, true, false, false)] // radar missiles, not outranged
        [InlineData(true, MissionType.None, true, false, false)]
        [InlineData(true, MissionType.Strike, true, true, true)]
        [InlineData(true, MissionType.Strike, false, false, true)] // short missiles only
        [InlineData(true, MissionType.None, false, false, true)]
        public void TaskAndMissilesDecideNotTheBombs(bool stores, MissionType task, bool radar, bool outranged, bool defensive)
        {
            Assert.Equal(defensive, BvrProfile.DefensiveRole(stores, task, radar, outranged));
        }

        [Theory]
        [InlineData(9500f, 100f, 4000f, 3000f, false)] // slow closure, short missiles: there is time to turn
        [InlineData(9500f, 700f, 4000f, 3000f, true)]
        [InlineData(5000f, 100f, 4000f, 3000f, true)]
        [InlineData(11000f, 300f, 6000f, 10000f, true)] // his short missile reaches the tail
        [InlineData(5000f, -50f, 4000f, 3000f, false)] // he is not closing
        public void HisReachDecidesWhenItIsTooLateToTurn(float range, float closure, float wvrEntry, float hisIr, bool tooClose)
        {
            Assert.Equal(tooClose, BvrProfile.TooCloseToTurn(range, closure, wvrEntry, hisIr));
        }

        /// <summary>Tracker #118: a Revoker 55 km from its own intercept target scored 72 and flew the defensive profile.</summary>
        [Theory]
        [InlineData(true, 2f, false, false, BvrProfileKind.CrankNotch)]
        [InlineData(false, 2f, false, false, BvrProfileKind.Defensive)] // strike or no task: the score decides
        [InlineData(true, 2f, true, false, BvrProfileKind.Defensive)] // no radar missile, cannot turn
        [InlineData(true, 0.5f, false, false, BvrProfileKind.Defensive)] // weak pilot
        [InlineData(true, 2f, false, true, BvrProfileKind.Wall)] // the target cannot fight back
        public void HighScoreDoesNotTurnAnAirTaskAway(bool airTask, float skill, bool ownNonFighter, bool targetNonFighter, BvrProfileKind expected)
        {
            var p = new ProfileInputs
            {
                Skill = skill, OwnBestRange = 15000f, HisBestRange = 15000f, AirTask = airTask, OwnNonFighter = ownNonFighter,
                TargetNonFighter = targetNonFighter,
            };
            foreach (double roll in new[] { 0.0, 0.5, 0.99 })
            {
                Assert.Equal(expected, BvrProfile.Choose(in p, 72, roll));
            }
        }

        [Theory]
        [InlineData(true, false, false)]
        [InlineData(false, false, true)]
        [InlineData(true, true, true)]
        public void HighScoreDoesNotTurnAPairOnAnAirTaskAway(bool airTask, bool ownNonFighter, bool defensive)
        {
            var p = new PairInputs
            {
                LeadSkill = 2f, OwnBestRange = 15000f, HisBestRange = 15000f, Score = 60, AirTask = airTask, OwnNonFighter = ownNonFighter,
                Range = 30000f, Dor = 10000f, Rlaunch = 12000f,
            };
            Assert.Equal(defensive, PairChoice.Choose(in p, 0.5) == PairProfile.Defensive);
        }

        private static SlotInput Slot(float range, float lateral, bool supporting) => new SlotInput
        {
            Alive = true, Engaged = true, Hot = true, Range = range, Mar = 5250f, Dor = 9000f, Rlaunch = 30000f, OwnBest = 35000f,
            HisBest = 5000f, HisRdyn = 6000f, Speed = 300f, Skill = 2f, Lateral = lateral, Supporting = supporting, InFlight = supporting ? 1 : 0,
        };

        [Theory]
        [InlineData(8000f, true, false)] // outside MAR: guide it to the end
        [InlineData(8000f, false, true)]
        [InlineData(5000f, true, true)] // inside MAR the own skin comes first
        public void PairKeepsGuidingItsMissile(float range, bool supporting, bool pumps)
        {
            var plan = new PairPlan();
            MachineTuning tuning = MachineTuning.Default;
            SlotInput[] slots = { Slot(range, -500f, false), Slot(range, 500f, false) };
            PairMachine.Start(plan, PairProfile.Defensive, 100, slots, 10f, in tuning);
            slots[plan.Shooter] = Slot(range, slots[plan.Shooter].Lateral, supporting);
            PairMachine.Step(plan, slots, 40f, in tuning);
            Assert.Equal(pumps, plan.Steps[plan.Shooter] == BvrStep.Pump);
        }
    }
}
