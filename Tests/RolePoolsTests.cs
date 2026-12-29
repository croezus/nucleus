using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>0.22.5: work-conserving role pools (Domination 2026-11-26: an intercept waited with 6 of 16 slots free).</summary>
    public class RolePoolsTests
    {
        private static PoolCaps Offense16() => RolePools.Split(16f, "offense", 50f, 0f, PoolTuning.Default);

        [Fact]
        public void Split_Offense16_IsOneTenFive()
        {
            PoolCaps c = Offense16();
            Assert.Equal(1, c.Defence);
            Assert.Equal(10, c.Offence);
            Assert.Equal(5, c.Flex);
        }

        [Fact]
        public void Intercept_BorrowsIdleOffenceSlots()
        {
            PoolCaps c = Offense16();
            // The run's state: Def 2/1, Off 3/10, Flex 5/5.
            Assert.False(RolePools.HasRoom(in c, MissionType.Intercept, 2, 3, 5));
            Assert.True(RolePools.HasRoom(in c, MissionType.Intercept, 2, 3, 5, defWaiting: 1, offWaiting: 0));
        }

        [Fact]
        public void NoBorrow_WhenOtherPoolHasWaitingDemand()
        {
            PoolCaps c = Offense16();
            Assert.False(RolePools.HasRoom(in c, MissionType.Intercept, 2, 3, 5, defWaiting: 1, offWaiting: 1));
        }

        [Fact]
        public void NoBorrow_AboveTotal()
        {
            PoolCaps c = Offense16();
            Assert.False(RolePools.HasRoom(in c, MissionType.Cap, 6, 5, 5, defWaiting: 1, offWaiting: 0));
        }

        [Fact]
        public void Awacs_BorrowsFromIdlePool()
        {
            PoolCaps c = Offense16();
            Assert.False(RolePools.HasRoom(in c, MissionType.Awacs, 1, 3, 5));
            Assert.True(RolePools.HasRoom(in c, MissionType.Awacs, 1, 3, 5, defWaiting: 0, offWaiting: 0));
        }

        [Fact]
        public void GuardOfOwnHvt_IsDefence_EscortOfAStrikeIsOffence()
        {
            // Tracker #148: 163 of 163 escorts of two matches guarded an AWACS or a transport, 126 of them went on as interceptors.
            Assert.Equal(Pool.Defence, RolePools.PoolOf(MissionType.Escort, hvtEscort: true));
            Assert.Equal(Pool.Offence, RolePools.PoolOf(MissionType.Escort, hvtEscort: false));
            Assert.Equal(Pool.Offence, RolePools.PoolOf(MissionType.Strike, hvtEscort: false));
            Assert.Equal(Pool.Defence, RolePools.PoolOf(MissionType.Intercept, hvtEscort: false));
        }

        [Fact]
        public void GuardOfOwnHvt_LeavesOffenceSlotsToAWaitingStrike()
        {
            PoolCaps c = RolePools.Split(16f, "offense", 120f, 60f, PoolTuning.Default);
            Pool guard = RolePools.PoolOf(MissionType.Escort, hvtEscort: true);
            // Four fighters in defence and two aircraft in flex fill 1 + 5 slots; ten slots are for strikes.
            Assert.False(RolePools.HasRoom(in c, guard, 4, 3, 2, defWaiting: 1, offWaiting: 1));
            Assert.True(RolePools.HasRoom(in c, MissionType.Strike, 4, 3, 2, defWaiting: 1, offWaiting: 1));
            Assert.True(RolePools.HasRoom(in c, guard, 4, 3, 2, defWaiting: 1, offWaiting: 0));
        }

        [Fact]
        public void SmallLimit_KeepsSlotsForAWaitingStrike()
        {
            // 20261226_220405, Boscali, limit 5: 21 guards, 20 fighters, no strike in 73 minutes.
            Assert.True(RolePools.SmallLimitDefenceFull(5f, 3, othersWaiting: true));
            Assert.False(RolePools.SmallLimitDefenceFull(5f, 2, othersWaiting: true));
            Assert.False(RolePools.SmallLimitDefenceFull(5f, 4, othersWaiting: false));
            Assert.False(RolePools.SmallLimitDefenceFull(2f, 1, othersWaiting: true));
        }

        [Fact]
        public void Explain_ShowsSpawnBlockAndYoungRequest()
        {
            var r = new MissionRequest { Id = 24, Type = MissionType.Intercept, State = RequestState.Waiting, Reason = "no_aircraft", CreatedAt = 100.0 };
            DirectorExplain.ExplainRequest(r, 105.0, 3, out _, out string young, out _);
            Assert.Contains("15 s", young);
            r.SpawnBlock = "role pool full";
            DirectorExplain.ExplainRequest(r, 130.0, 3, out _, out string blocked, out _);
            Assert.Contains("role pool full", blocked);
        }
    }
}
