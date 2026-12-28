using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Element;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>V33: pairs across packages, the cover inside MAR, when a pair is fighting, and help by the attacker's reach.</summary>
    [Collection("Grouping")]
    public class PairLimitsTests
    {
        private static ElementCandidate OnTask(uint id, float x, float taskX, int pkg, int role = 106, bool air = true) => new ElementCandidate
        {
            Id = id, Faction = "Boscali", PackageId = pkg, RoleKey = role, HasAa = true, MaxSpeed = 600f, X = x, Y = 1000f, Skill = 1f,
            AirTask = air, TaskX = taskX,
        };

        private static int Pairs(ElementCandidate a, ElementCandidate b, PairingMode mode = PairingMode.Auto)
        {
            var res = new List<PairResult>();
            Grouping.Form(new List<ElementCandidate> { a, b }, mode, 8000f, 35000f, 120f, res);
            return res.Count;
        }

        [Fact]
        public void InterceptorsOfTwoPackagesPairWhenTheirTargetsAreClose()
        {
            Assert.Equal(1, Pairs(OnTask(1, 0f, 50000f, 7), OnTask(2, 4000f, 56000f, 8)));
            Assert.Equal(0, Pairs(OnTask(1, 0f, 50000f, 7), OnTask(2, 4000f, 75000f, 8))); // different fights
            Assert.Equal(0, Pairs(OnTask(1, 0f, 50000f, 7), OnTask(2, 9000f, 50000f, 8))); // too far from each other
            Assert.Equal(0, Pairs(OnTask(1, 0f, 50000f, 7), OnTask(2, 4000f, 50000f, 8, role: 105)));
            Assert.Equal(0, Pairs(OnTask(1, 0f, 50000f, 7, 101, false), OnTask(2, 4000f, 50000f, 8, 101, false))); // strikes stay in their package
            Assert.Equal(0, Pairs(OnTask(1, 0f, 50000f, 7), OnTask(2, 4000f, 50000f, 8), PairingMode.PackageOnly));
        }

        [Fact]
        public void APairAcrossPackagesEndsWhenTheTargetsPart()
        {
            ElementCandidate a = OnTask(1, 0f, 50000f, 7);
            Assert.True(Grouping.Keep(in a, OnTask(2, 4000f, 56000f, 8), 35000f));
            Assert.False(Grouping.Keep(in a, OnTask(2, 4000f, 90000f, 8), 35000f));
            Assert.True(Grouping.Keep(in a, OnTask(2, 4000f, 90000f, 7), 35000f)); // one package
        }

        private static SlotInput Slot(float lateral, float bravery) => new SlotInput
        {
            Alive = true, Engaged = true, Hot = true, Range = 8000f, Mar = 10000f, Dor = 14000f, Rlaunch = 30000f, OwnBest = 35000f,
            HisBest = 35000f, HisRdyn = 40000f, Speed = 300f, Skill = 2f, Bravery = bravery, Lateral = lateral,
        };

        [Theory]
        [InlineData(PairProfile.Skate, 0.8f, BvrStep.Press)]
        [InlineData(PairProfile.Skate, 0.1f, BvrStep.Pump)]
        [InlineData(PairProfile.Defensive, 0.8f, BvrStep.Pump)]
        public void ABraveCoverPressesInsideMar(PairProfile profile, float bravery, BvrStep expected)
        {
            var plan = new PairPlan();
            MachineTuning tuning = MachineTuning.Default;
            SlotInput[] slots = { Slot(-500f, bravery), Slot(500f, bravery) };
            PairMachine.Start(plan, profile, 100, slots, 10f, in tuning);
            PairMachine.Step(plan, slots, 11f, in tuning);
            Assert.Equal(expected, plan.Steps[1 - plan.Shooter]);
        }

        [Theory]
        [InlineData(200000f, 35000f, 40000f, false, false)]
        [InlineData(45000f, 35000f, 40000f, false, true)]
        [InlineData(100000f, 110000f, 0f, false, true)]
        [InlineData(200000f, 35000f, 40000f, true, true)] // own missile still flies
        public void OnlyAFightWithinReachKeepsThePairBusy(float range, float own, float his, bool missileOut, bool fighting)
        {
            Assert.Equal(fighting, ElementMath.InFight(true, range, own, his, missileOut));
            Assert.False(ElementMath.InFight(false, range, own, his, missileOut));
        }

        [Theory]
        [InlineData(6000f, 0f, false)]
        [InlineData(6000f, 10000f, true)] // his missile reaches the partner from there
        [InlineData(3500f, 1000f, true)] // guns and a merge at any weapon
        public void HelpDependsOnTheReachOfTheAttacker(float attackerRange, float reach, bool help)
        {
            Assert.Equal(help, WvrSupport.ShouldClearSix(5000f, 8000f, attackerRange, 20f, true, false, reach));
        }
    }
}
