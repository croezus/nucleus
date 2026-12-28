using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Element;
using Xunit;

namespace Nucleus.Tests
{
    // Grouping keeps static scratch lists (the game calls it from one thread): its test classes must not run in parallel.
    [Collection("Grouping")]
    public sealed class ElementTests
    {
        private static ElementCandidate Fighter(uint id, float x, float z, float skill = 1f, float maxSpeed = 600f, int pkg = 0) => new ElementCandidate
        {
            Id = id, Faction = "Boscali", PackageId = pkg, RoleKey = 0, HasAa = true, MaxSpeed = maxSpeed,
            X = x, Y = 1000f, Z = z, Skill = skill,
        };

        // ---------------------------------------------------------------- Selective Grouping

        [Fact]
        public void Grouping_AutoPairsCompatibleFightersAndSkipsStrikersOrSpeedMismatch()
        {
            var res = new List<PairResult>();
            var list = new List<ElementCandidate>
            {
                Fighter(1, 0f, 0f, skill: 1f, maxSpeed: 600f),
                Fighter(2, 4000f, 0f, skill: 2f, maxSpeed: 580f), // compatible fighter within 8 km -> pairs with #1, #2 leads
                Fighter(3, 1000f, 0f, skill: 2f, maxSpeed: 215f), // slow aircraft (speed diff > 120 m/s) -> stays solo
                new ElementCandidate { Id = 4, Faction = "Boscali", RoleKey = 1, HasAa = false, MaxSpeed = 300f, X = 0f, Z = 1000f, Skill = 1f },
                new ElementCandidate { Id = 5, Faction = "Boscali", RoleKey = 1, HasAa = false, MaxSpeed = 300f, X = 1000f, Z = 1000f, Skill = 1f },
            };

            Grouping.Form(list, PairingMode.Auto, pairRadius: 8000f, packageRadius: 35000f, maxSpeedDiff: 120f, res);
            Assert.Single(res);
            Assert.Equal(2u, res[0].Lead);
            Assert.Equal(1u, res[0].Wing);
            Assert.False(res[0].ByPackage);
        }

        [Fact]
        public void Grouping_PackageOnlyLeavesFreeFightersSoloAndPairsPackages()
        {
            var res = new List<PairResult>();
            var list = new List<ElementCandidate>
            {
                Fighter(1, 0f, 0f, skill: 1f, pkg: 0),
                Fighter(2, 2000f, 0f, skill: 2f, pkg: 0), // free -> solo in PackageOnly
                Fighter(10, 0f, 0f, skill: 1f, pkg: 42),
                Fighter(11, 15000f, 0f, skill: 3f, pkg: 42), // same package -> pairs even beyond 8 km
            };

            Grouping.Form(list, PairingMode.PackageOnly, pairRadius: 8000f, packageRadius: 35000f, maxSpeedDiff: 120f, res);
            Assert.Single(res);
            Assert.Equal(11u, res[0].Lead);
            Assert.Equal(10u, res[0].Wing);
            Assert.True(res[0].ByPackage);
        }

        // ---------------------------------------------------------------- Sort

        [Fact]
        public void Sort_SplitsTwoBanditsLeftToRight()
        {
            Bandit[] all =
            {
                new Bandit { Id = 100, X = -2000f, Z = 20000f },
                new Bandit { Id = 101, X = 2000f, Z = 20000f },
            };
            var group = new uint[8];
            Sort.Look(0f, 0f, 0f, 20000f, out float hx, out float hz);
            int n = Sort.Group(all, 2, 100, 10000f, hx, hz, group);
            Assert.Equal(2, n);
            Sort.Assign(group, n, lateral0: -1000f, lateral1: 1000f, out uint t0, out uint t1);
            Assert.Equal(100u, t0);
            Assert.Equal(101u, t1);
        }

        // ---------------------------------------------------------------- PairChoice & PairMachine

        [Fact]
        public void PairChoice_RespectsOutrangedAndSkill()
        {
            var pi = new PairInputs
            {
                LeadSkill = 1.5f, OwnBestRange = 35000f, HisBestRange = 100000f,
                Range = 40000f, Dor = 25000f, Rlaunch = 30000f,
                OffsetOn = true, PincerOn = true, GrinderOn = true,
            };
            Assert.Equal(PairProfile.Pincer, PairChoice.Choose(in pi, 0.5));

            pi.LeadSkill = 0.2f;
            Assert.Equal(PairProfile.Wall, PairChoice.Choose(in pi, 0.5));

            pi.LeadSkill = 2.5f;
            pi.HisBestRange = 35000f;
            Assert.Equal(PairProfile.Grinder, PairChoice.Choose(in pi, 0.95));
        }

        [Fact]
        public void PairMachine_GrinderSwapsShooterAndCoverMayShootWhenShooterDefends()
        {
            var plan = new PairPlan();
            var tuning = MachineTuning.Default;
            SlotInput[] slots =
            {
                new SlotInput { Alive = true, Engaged = true, Range = 30000f, Mar = 15000f, Dor = 25000f, Rlaunch = 28000f, OwnBest = 35000f, HisBest = 35000f, Speed = 300f, Skill = 2f, Supporting = true, Lateral = -500f },
                new SlotInput { Alive = true, Engaged = true, Range = 31000f, Mar = 15000f, Dor = 25000f, Rlaunch = 28000f, OwnBest = 35000f, HisBest = 35000f, Speed = 300f, Skill = 2f, Lateral = 500f },
            };
            PairMachine.Start(plan, PairProfile.Grinder, 100, slots, 10f, in tuning);
            Assert.Equal(0, plan.Shooter);

            // Shooter finishes supporting -> pumps and swaps shooter role to slot 1.
            slots[0].Supporting = false;
            MachineEvents ev = PairMachine.Step(plan, slots, 15f, in tuning);
            Assert.True(ev.Swapped);
            Assert.Equal(1, plan.Shooter);
            Assert.Equal(BvrStep.Pump, plan.Steps[0]);
            Assert.Equal(BvrStep.Commit, plan.Steps[1]);

            var tasks = new ElementTask[2];
            PairMachine.Tasks(plan, slots, 100, 101, 15f, in tuning, tasks);
            Assert.Equal(Tactic.Cover, tasks[0].Tactic);
            Assert.Equal(Tactic.Shooter, tasks[1].Tactic);
            Assert.False(tasks[0].CoverMayShoot); // shooter 1 is healthy
        }

        private static SlotInput PumpSlot(float range, float lateral) => new SlotInput
        {
            Alive = true, Engaged = true, Hot = true, Range = range, Mar = 5250f, Dor = 9000f, Rlaunch = 30000f, OwnBest = 35000f,
            HisBest = 5000f, HisRdyn = 6000f, Speed = 300f, Skill = 2f, Lateral = lateral,
        };

        [Fact]
        public void PairMachine_DefensivePumpsOnlyInsideDor()
        {
            var plan = new PairPlan();
            var tuning = MachineTuning.Default;
            SlotInput[] slots = { PumpSlot(100000f, -500f), PumpSlot(101000f, 500f) };
            PairMachine.Start(plan, PairProfile.Defensive, 100, slots, 10f, in tuning);
            PairMachine.Step(plan, slots, 40f, in tuning);
            Assert.Equal(BvrStep.Commit, plan.Steps[plan.Shooter]);
            Assert.NotEqual(BvrStep.Pump, plan.Steps[1 - plan.Shooter]);

            slots[0].Range = 8500f;
            slots[1].Range = 8800f;
            PairMachine.Step(plan, slots, 41f, in tuning);
            Assert.Equal(BvrStep.Pump, plan.Steps[0]);
            Assert.Equal(BvrStep.Pump, plan.Steps[1]);
        }

        [Theory]
        [InlineData(6000f, false)] // short IR missiles only
        [InlineData(45000f, true)]
        public void PairMachine_SkatePumpsAfterTheShotOnlyInHisReach(float hisRdyn, bool pumps)
        {
            var plan = new PairPlan();
            var tuning = MachineTuning.Default;
            SlotInput[] slots = { PumpSlot(30000f, -500f), PumpSlot(31000f, 500f) };
            slots[0].HisRdyn = slots[1].HisRdyn = hisRdyn;
            slots[0].Supporting = slots[1].Supporting = true;
            PairMachine.Start(plan, PairProfile.Skate, 100, slots, 10f, in tuning);
            slots[0].Supporting = slots[1].Supporting = false;
            PairMachine.Step(plan, slots, 15f, in tuning);
            Assert.Equal(pumps, plan.Steps[plan.Shooter] == BvrStep.Pump);
        }

        // ---------------------------------------------------------------- WvrSupport & Friendly-Fire

        [Fact]
        public void WvrSupport_ClearSixAndFriendlyFireGuard()
        {
            Assert.True(WvrSupport.ShouldClearSix(distToFriendly: 5000f, maxAssistRange: 8000f, attackerRangeToFriendly: 2500f, attackerHisAta: 20f, selfArmed: true, selfDefending: false));
            Assert.False(WvrSupport.ShouldClearSix(distToFriendly: 5000f, maxAssistRange: 8000f, attackerRangeToFriendly: 2500f, attackerHisAta: 20f, selfArmed: true, selfDefending: true));
            Assert.False(WvrSupport.ShouldClearSix(distToFriendly: 9500f, maxAssistRange: 8000f, attackerRangeToFriendly: 2500f, attackerHisAta: 20f, selfArmed: true, selfDefending: false));

            // Friendly inside 10 deg cone closer than target + 500 m -> blocked.
            Assert.True(WvrSupport.IsFriendlyInFireLine(friendlyDist: 3000f, targetDist: 5000f, angleToFriendlyDeg: 6f, friendlyToTargetDist: 2100f));
            // Friendly within 350 m of an IR target -> blocked even outside 10 deg cone.
            Assert.True(WvrSupport.IsFriendlyInFireLine(friendlyDist: 4900f, targetDist: 5000f, angleToFriendlyDeg: 15f, friendlyToTargetDist: 300f));
            // Clear shot -> allowed.
            Assert.False(WvrSupport.IsFriendlyInFireLine(friendlyDist: 4000f, targetDist: 5000f, angleToFriendlyDeg: 25f, friendlyToTargetDist: 2000f));

            var check = new LaunchCheck
            {
                Range = 5000f, Rlaunch = 10000f, MinRange = 500f, OffBoresight = 5f, BoresightLimit = 30f,
                InFlightAtTarget = 0, MaxPerTarget = 2, StationReady = true, TrackOk = true, Now = 10f, NextShotAt = 0f,
                FriendlyBlocked = true,
            };
            Assert.Equal(LaunchRules.Friendly, LaunchRules.Check(in check));
        }
    }
}
