using System.Collections.Generic;
using System.Linq;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class PackageSlotsTests
    {
        private static Capability Striker()
        {
            var c = default(Capability);
            c.Add(new WeaponFacts { AntiSurface = 1f, MaxRange = 15000f, Rounds = 4 });
            return c;
        }

        private static Capability Weasel()
        {
            var c = default(Capability);
            c.Add(new WeaponFacts { AntiRadar = 1f, MaxRange = 60000f, Rounds = 2 });
            return c;
        }

        private static Capability Jammer()
        {
            var c = default(Capability);
            c.Add(new WeaponFacts { AntiRadar = 0.3f, MaxRange = 50000f, Rounds = 1, Jammer = true });
            return c;
        }

        private static PlanCandidate C(uint id, double x, Capability cap) => new PlanCandidate { Id = id, Pos = new XZ(x, 0), Speed = 200f, Cap = cap };

        private static List<SlotNeed> Needs(CheckVerdict verdict, bool cover, bool pair = false)
        {
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Strike, verdict, 2, false, 0, 0, needs, false, pair, cover);
            return needs;
        }

        private static List<PackageSlot> Plan(List<SlotNeed> needs, out bool ok, params PlanCandidate[] cands)
        {
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();
            ok = PackagePlanner.Fill(needs, cands, new XZ(0, 0), 15000f, 50000f, picks, unfilled);
            var slots = new List<PackageSlot>();
            PackageSlots.Build(needs, picks, unfilled, slots);
            return slots;
        }

        [Fact]
        public void AcceptedStrikeUnderARadarSamOpensSeadAndJammerSlots()
        {
            List<SlotNeed> needs = Needs(CheckVerdict.Accept, cover: true);
            Assert.Contains(needs, n => n.Role == MissionType.Sead && n.Count == 1 && n.MinCount == 0);
            Assert.Contains(needs, n => n.Role == MissionType.Soj && n.Count == 1 && n.MinCount == 0);
            Assert.DoesNotContain(Needs(CheckVerdict.Accept, cover: false), n => n.Role != MissionType.Strike);
        }

        [Fact]
        public void StartsWithStrikersOnlyAndKeepsTheOtherSlotsFree()
        {
            List<PackageSlot> slots = Plan(Needs(CheckVerdict.Accept, true), out bool ok, C(1, 40000, Striker()));
            Assert.True(ok);
            Assert.Equal(1, slots.Count(s => s.State == SlotState.Filled));
            Assert.NotNull(PackageSlots.FreeOf(slots, MissionType.Strike));
            Assert.NotNull(PackageSlots.FreeOf(slots, MissionType.Sead));
            Assert.NotNull(PackageSlots.FreeOf(slots, MissionType.Soj));
        }

        [Fact]
        public void BookmarkedSortie_SeadTakesTheSlotOfTheStrikePackage()
        {
            // 20261222_153722, package 52: Medusa jams, two strikers; the Revoker with ARADs came 20 s later as a package of its own.
            List<PackageSlot> slots = Plan(Needs(CheckVerdict.NeedSead, true, pair: true), out bool ok,
                C(1750, 34500, Jammer()), C(2086, 51000, Striker()), C(1881, 8000, Striker()));
            Assert.True(ok);
            Assert.Single(slots, s => s.Role == MissionType.Soj);
            Assert.Equal(1750u, slots.Single(s => s.Role == MissionType.Soj).BotId);

            var needs = new List<SlotNeed>();
            PackageSlots.FreeNeeds(slots, false, needs);
            var picks = new List<SlotPick>();
            PackagePlanner.Fill(needs, new[] { C(2196, 53900, Weasel()) }, new XZ(0, 0), 15000f, 50000f, picks, new List<SlotNeed>());
            Assert.Equal(MissionType.Sead, Assert.Single(picks).Role);
            Assert.True(PackageSlots.CanJoin(669, picks[0].Eta, false, 955, 180f));
            PackageSlots.Take(PackageSlots.FreeOf(slots, MissionType.Sead), picks[0].Id);
            Assert.StartsWith("STRIKE 2/2 · SEAD 1/2 · SOJ 1/1", PackageSlots.Describe(slots));
        }

        [Fact]
        public void SelfJammingSeadNeedsNoJammerSlot()
        {
            Capability both = Weasel();
            both.Add(new WeaponFacts { AntiRadar = 0.3f, MaxRange = 50000f, Rounds = 1, Jammer = true });
            List<PackageSlot> slots = Plan(Needs(CheckVerdict.Accept, true), out _, C(1, 40000, Striker()), C(2, 41000, Striker()), C(3, 42000, both));
            Assert.DoesNotContain(slots, s => s.Role == MissionType.Soj);
            Assert.False(PackageSlots.AnyFree(slots));
        }

        [Fact]
        public void NobodyJoinsAfterThePushOrTooLate()
        {
            Assert.True(PackageSlots.CanJoin(100, 200f, false, 150, 180f));
            Assert.False(PackageSlots.CanJoin(100, 200f, true, 150, 180f));
            Assert.False(PackageSlots.CanJoin(100, 300f, false, 150, 180f));
        }

        [Fact]
        public void JoiningMovesThePushButNotPastTheLongestWait()
        {
            Assert.Equal(400, PackageSlots.PushAfterJoin(100, 50f, 400, 400, 30f, 180f)); // arrives early
            Assert.Equal(530, PackageSlots.PushAfterJoin(100, 400f, 400, 400, 30f, 180f));
            Assert.Equal(580, PackageSlots.PushAfterJoin(100, 475f, 400, 400, 30f, 180f));
        }

        [Fact]
        public void GateWaitsOnlyForSomebodyWhoComes()
        {
            var i = new SlotGateInput { Now = 200, BasePush = 100, MaxWait = 180f, OrderedAt = double.NaN };
            Assert.Equal(SlotGateVerdict.Go, PackageSlots.Gate(in i)); // open slots alone hold nobody
            i.OrderedAt = 190;
            Assert.Equal(SlotGateVerdict.Wait, PackageSlots.Gate(in i)); // just ordered
            i.OrderedAt = 100;
            Assert.Equal(SlotGateVerdict.Go, PackageSlots.Gate(in i)); // ordered, nothing launched
            i.OnTheWay = true;
            Assert.Equal(SlotGateVerdict.Wait, PackageSlots.Gate(in i));
            i.Now = 280;
            Assert.Equal(SlotGateVerdict.Go, PackageSlots.Gate(in i)); // the longest wait is over
            i.NeedsSuppressor = true;
            Assert.Equal(SlotGateVerdict.Wait, PackageSlots.Gate(in i)); // never in without SEAD when it is required
            i.HasSuppressor = true;
            Assert.Equal(SlotGateVerdict.Go, PackageSlots.Gate(in i));
        }

        [Fact]
        public void LostMemberReopensItsSlotOnce()
        {
            var slots = new List<PackageSlot> { new PackageSlot { Role = MissionType.Sead } };
            PackageSlots.Take(slots[0], 7);
            PackageSlots.Sync(slots, id => true, false);
            Assert.Equal(SlotState.Filled, slots[0].State);
            PackageSlots.Sync(slots, id => false, false);
            Assert.Equal(SlotState.Open, slots[0].State);
            PackageSlots.Take(slots[0], 8);
            PackageSlots.Sync(slots, id => false, false);
            Assert.Equal(SlotState.Closed, slots[0].State);

            var pushed = new List<PackageSlot> { new PackageSlot { Role = MissionType.Sead } };
            PackageSlots.Take(pushed[0], 7);
            PackageSlots.Sync(pushed, id => false, true);
            Assert.Equal(SlotState.Closed, pushed[0].State);
        }

        [Fact]
        public void EnsureAddsARoleOnlyOnce()
        {
            var slots = new List<PackageSlot>();
            Assert.True(PackageSlots.Ensure(slots, MissionType.Soj));
            Assert.False(PackageSlots.Ensure(slots, MissionType.Soj));
            Assert.Equal(1, PackageSlots.Close(slots));
            Assert.True(PackageSlots.Ensure(slots, MissionType.Soj));
        }

        [Fact]
        public void AFlyingRequestTakesAircraftOnlyWithAFreeSlot()
        {
            var q = new RequestQueue();
            MissionRequest r = q.Upsert(MissionType.Strike, 5, null, new XZ(0, 0), 10f, RequestSource.Director, 0, out _);
            Assert.True(q.TakesAircraft(r.Id));
            r.State = RequestState.Flying;
            Assert.False(q.TakesAircraft(r.Id));
            r.OpenSlots = true;
            Assert.True(q.TakesAircraft(r.Id));
        }
    }
}
