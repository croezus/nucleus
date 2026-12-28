using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class AirRoleWorthTests
    {
        private const float AlkyonCost = 6f;
        private const float HammerheadCost = 0.28f;

        private static AirframeKinematics Kin(float turn, float tw, float speed, bool gun)
            => new AirframeKinematics { Known = true, TurnRate = turn, ThrustWeight = tw, MaxSpeed = speed, HasInternalGun = gun };

        private static readonly AirframeKinematics Alkyon = Kin(0.06f, 0.71f, 479f, false);
        private static readonly AirframeKinematics Hammerhead = Kin(0.12f, 0.82f, 300f, false);
        private static readonly AirframeKinematics CheapWithGun = Kin(0.12f, 0.82f, 300f, true);
        private static readonly AirframeKinematics Revoker = Kin(0.12f, 1.44f, 500f, true);

        private static Capability Load(int s2, int scimitar = 0, int scythe = 0)
        {
            var c = default(Capability);
            c.Add(new WeaponFacts { AntiAir = 1f, IsIr = true, MaxRange = 12000f, Rounds = s2 });
            c.Add(new WeaponFacts { AntiAir = 1f, MinRange = 5000f, MaxRange = 100000f, Rounds = scimitar });
            c.Add(new WeaponFacts { AntiAir = 1f, MinRange = 1000f, MaxRange = 40000f, Rounds = scythe });
            return c;
        }

        private static PlanCandidate C(uint id, double x, Capability cap, AirframeKinematics kin, float cost)
            => new PlanCandidate { Id = id, Pos = new XZ(x, 0), Speed = 250f, Cap = cap, Kinematics = kin, WorthCost = cost };

        private static uint CapPick(params PlanCandidate[] cands)
        {
            var needs = new List<SlotNeed> { new SlotNeed(MissionType.Cap, 1, 1) };
            var picks = new List<SlotPick>();
            PackagePlanner.Fill(needs, cands, new XZ(0, 0), 0f, 50000f, picks, new List<SlotNeed>());
            return picks.Count > 0 ? picks[0].Id : 0;
        }

        [Fact]
        public void CheapAircraftWithTwoShortMissilesFillsAFreeCapSlot()
        {
            PlanCandidate cheap = C(1, 5000, Load(2), CheapWithGun, HammerheadCost);
            Assert.Equal(1u, CapPick(cheap));
            Assert.Equal(2u, CapPick(cheap, C(2, 20000, Load(2, scythe: 4), Revoker, 1f)));
        }

        [Fact]
        public void GunlessAircraftWithShortMissilesOnlyGetsNoAirTask()
        {
            Capability two = Load(2);
            Assert.Equal(0u, CapPick(C(1, 5000, two, Hammerhead, HammerheadCost)));
            Assert.Equal(0f, AirRoleWorth.FallbackFit(MissionType.Intercept, in two, in Hammerhead, HammerheadCost));
            Assert.Equal(AirRoleWorth.DisposableFit,
                AirRoleWorth.FallbackFit(MissionType.Intercept, in two, in Hammerhead, HammerheadCost, shortMissilesRtb: false));
        }

        [Fact]
        public void ExpensiveOrUnknownAircraftDoesNot()
        {
            Assert.Equal(0u, CapPick(C(1, 5000, Load(2), Alkyon, AlkyonCost)));
            Assert.Equal(0u, CapPick(C(1, 5000, Load(2), Hammerhead, 0f)));
        }

        [Fact]
        public void OneMissileOrSurfaceWeaponsAreNotEnoughForTheFallback()
        {
            Capability one = Load(1);
            Capability mixed = Load(2);
            mixed.Add(new WeaponFacts { AntiSurface = 1f, MaxRange = 10000f, Rounds = 2 });
            Assert.Equal(0f, AirRoleWorth.FallbackFit(MissionType.Cap, in one, in Hammerhead, HammerheadCost));
            Assert.Equal(0f, AirRoleWorth.FallbackFit(MissionType.Cap, in mixed, in Hammerhead, HammerheadCost));
            Capability two = Load(2);
            Assert.Equal(0f, AirRoleWorth.FallbackFit(MissionType.Strike, in two, in Hammerhead, HammerheadCost));
        }

        [Fact]
        public void HeavyFighterKeepsTheLongIntercept()
        {
            Capability longLoad = Load(2, scimitar: 6);
            Capability shortLoad = Load(4);
            Assert.Equal(1f, AirRoleWorth.Factor(MissionType.Intercept, in longLoad, in Alkyon, AlkyonCost));
            Assert.True(AirRoleWorth.Factor(MissionType.Cap, in longLoad, in Alkyon, AlkyonCost) < 0.9f);
            Assert.True(AirRoleWorth.Factor(MissionType.Cap, in shortLoad, in Alkyon, AlkyonCost) < 0.5f);
            Capability normal = Load(2, scythe: 4);
            Assert.Equal(1f, AirRoleWorth.Factor(MissionType.Cap, in normal, in Revoker, 1f));
            Assert.Equal(1f, AirRoleWorth.Factor(MissionType.Strike, in shortLoad, in Alkyon, AlkyonCost));
        }

        [Fact]
        public void HullPriceMovesTheAcceptedRisk()
        {
            Assert.Equal(0.80f, AirRoleWorth.HullAlrMultiplier(MissionType.Cap, AlkyonCost), 3);
            Assert.Equal(1f, AirRoleWorth.HullAlrMultiplier(MissionType.Strike, 1f), 3);
            Assert.InRange(AirRoleWorth.HullAlrMultiplier(MissionType.Strike, HammerheadCost), 1.05f, 1.10f);
            Assert.Equal(1f, AirRoleWorth.HullAlrMultiplier(MissionType.Sead, AlkyonCost));
            Assert.Equal(1f, AirRoleWorth.HullAlrMultiplier(MissionType.Cap, 0f));
        }
    }
}
