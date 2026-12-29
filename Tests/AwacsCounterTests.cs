using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class AwacsCounterTests
    {
        [Fact]
        public void BearingSeparation_MatchesGeometry()
        {
            var awacs = new XZ(0, 0);
            Assert.InRange(AwacsCounterPolicy.BearingSeparationDeg(awacs, new XZ(0, 50000), new XZ(0, 80000)), 0f, 0.1f);
            Assert.InRange(AwacsCounterPolicy.BearingSeparationDeg(awacs, new XZ(0, 50000), new XZ(50000, 0)), 89.5f, 90.5f);
            Assert.InRange(AwacsCounterPolicy.BearingSeparationDeg(awacs, new XZ(0, 50000), new XZ(0, -50000)), 179.5f, 180.0f);
        }

        [Fact]
        public void AxisSeparationFactor_RewardsDifferentBearings()
        {
            var awacs = new XZ(0, 0);
            var north = new XZ(0, 60000);
            var sameNorth = new XZ(500, 60000);
            var east = new XZ(60000, 0);

            float same = AwacsCounterPolicy.AxisSeparationFactor(awacs, north, sameNorth);
            float wide = AwacsCounterPolicy.AxisSeparationFactor(awacs, north, east);

            Assert.True(same < 0.5f);
            Assert.True(wide >= 1.75f);
            Assert.True(wide > same * 3f);
        }

        [Fact]
        public void DesiredHuntAltitude_RespectsTargetAndFlameout()
        {
            Assert.Equal(8500f, AwacsCounterPolicy.DesiredHuntAltitude(6500f, 8500f, 0f));
            Assert.Equal(9500f, AwacsCounterPolicy.DesiredHuntAltitude(8000f, 8500f, 0f));
            // Clamps below flameout ceiling - 1000 m.
            Assert.Equal(7200f, AwacsCounterPolicy.DesiredHuntAltitude(7500f, 8500f, 8200f));
        }

        [Fact]
        public void ReadyForHighAltSalvo_HoldsWhileClimbingFar_AllowsCloseOrHigh()
        {
            // Far (> 45 km) and low (2000 m) -> hold fire while climbing.
            Assert.False(AwacsCounterPolicy.ReadyForHighAltSalvo(2000f, 7000f, 65000f, 5500f));
            // Far (> 45 km) and climbed (>= 5500 m) -> ready.
            Assert.True(AwacsCounterPolicy.ReadyForHighAltSalvo(5600f, 7000f, 65000f, 5500f));
            // Close (<= 45 km) -> ready even at low altitude.
            Assert.True(AwacsCounterPolicy.ReadyForHighAltSalvo(2000f, 7000f, 40000f, 5500f));
        }

        [Theory]
        [InlineData(45000f, 100f, true)]
        [InlineData(57000f, 2500f, false)]
        [InlineData(57000f, 2700f, true)]
        [InlineData(70000f, 5400f, false)]
        [InlineData(70000f, 5500f, true)]
        [InlineData(90000f, 5500f, true)]
        public void ReadyForHighAltSalvo_AltitudeGrowsWithRange(float range, float ownAlt, bool ready)
        {
            Assert.Equal(ready, AwacsCounterPolicy.ReadyForHighAltSalvo(ownAlt, 7000f, range, 5500f));
        }

        [Fact]
        public void ReadyForHighAltSalvo_BlockedClimbFiresFromHere()
        {
            Assert.True(AwacsCounterPolicy.ReadyForHighAltSalvo(500f, 7000f, 68000f, 5500f, climbBlocked: true));
        }

        [Theory]
        [InlineData(4, 30000f, false, false)]
        [InlineData(4, 30000f, true, true)]
        [InlineData(2, 30000f, true, false)]
        [InlineData(2, 14000f, true, true)]
        [InlineData(2, 14000f, false, true)] // NI1: close enough, the AWACS waits
        [InlineData(12, 8200f, false, true)] // NI1: FS-20EX #372, 20261229_120518
        [InlineData(1, 8200f, false, true)]
        [InlineData(4, 15100f, false, false)]
        public void MayUseLongAaOnOther_KeepsScimitarsForTheAwacs(int left, float range, bool threatened, bool allowed)
        {
            Assert.Equal(allowed, AwacsCounterPolicy.MayUseLongAaOnOther(left, range, threatened));
        }

        private static AaWeaponSpec Radar(float maxRange) => new AaWeaponSpec
        {
            Seeker = AaSeekerKind.Arh, MinRange = 500f, MaxRange = maxRange, MaxSpeed = 1300f, BoresightDeg = 30f, Ammo = 2, Ready = true,
        };

        [Fact]
        public void WeaponChoice_ReserveLongAa_LeavesOnlyTheShorterMissile()
        {
            var inp = new WeaponSelectionInput
            {
                Range = 20000f, Closure = 300f, OwnTrack = true, FactionTrack = true, Skill = 3.5f, OwnAlt = 3000f, MapSizeKm = 164f,
                ReserveLongAa = true,
            };
            var both = new[] { Radar(100000f), Radar(35000f) };
            Assert.Equal(1, WeaponChoice.Pick(both, 2, in inp).SpecIndex);

            WeaponPick none = WeaponChoice.Pick(both, 1, in inp);
            Assert.False(none.Found);
            Assert.Equal(LaunchRules.Reserved, none.RejectReason);

            inp.ReserveLongAa = false;
            Assert.True(WeaponChoice.Pick(both, 1, in inp).Found);
        }

        [Fact]
        public void ColdMedusa_IsInRangeAndWorthTheShotOnlyAsNonFighter()
        {
            // Run 20261222_183815: Medusa #1641 flying away at 57 km, launch range 35 km while it counted as a fighter.
            WeaponPick Shot(bool nonFighter)
            {
                var inp = new WeaponSelectionInput
                {
                    Range = 57000f, Closure = 80f, HisAta = 143f, FactionTrack = true, Skill = 3.33f, OwnAlt = 3000f, MapSizeKm = 164f,
                    NonFighter = nonFighter, PreferLongAa = true, UseShotPk = true, PkThresholdScale = 1f,
                    PkInput = new ShotPkInput
                    {
                        Range = 57000f, Closure = 80f, HisAta = 143f, OwnSpeed = 280f, OwnAlt = 3000f, TargetSpeed = 170f,
                        TargetCornerSpeed = 180f, TargetGLimit = 5f, TargetAlt = 7600f, TargetRadarAlt = 7000f, TargetRcs = 10f,
                        EstCapacitor = 0.9f, EstFlares = 86, NonFighter = nonFighter, Skill = 3.33f, TotalAaAmmo = 10,
                    },
                };
                return WeaponChoice.Pick(new[] { Radar(100000f) }, 1, in inp);
            }

            Assert.False(Shot(false).Found);
            WeaponPick heavy = Shot(true);
            Assert.True(heavy.Found);
            Assert.False(heavy.LowPk, "pk " + heavy.Pk + " min " + heavy.MinPk);
        }

        [Fact]
        public void SalvoDelaySeconds_DesynchronizesSlots()
        {
            float s0 = AwacsCounterPolicy.SalvoDelaySeconds(7f, 0);
            float s1 = AwacsCounterPolicy.SalvoDelaySeconds(7f, 1);
            Assert.Equal(7f, s0);
            Assert.Equal(8.5f, s1);
        }

        [Fact]
        public void Ranges_HighAltAwacsHunt_ExtendsScimitarReach()
        {
            float normal = Ranges.EffectiveMaxLaunchRange(100000f, 7000f, 80f, vsNonFighter: true, highAltAwacsHunt: false);
            float hunt = Ranges.EffectiveMaxLaunchRange(100000f, 7000f, 80f, vsNonFighter: true, highAltAwacsHunt: true);
            Assert.True(hunt > normal);
            Assert.InRange(hunt, 73000f, 75000f);
        }

        [Fact]
        public void SortieChoice_RequireLongAa_RejectsScytheAndPicksDifferentAirbaseForFlight2()
        {
            var awacs = new XZ(0, 0);
            var baseA = new XZ(0, 60000);
            var baseB = new XZ(65000, 0); // slightly farther than baseA, but 90 deg separated

            var scimitarCap = new Capability { AaStores = 4, AaRange = 100000f, LongAaStores = 4, LongAaRange = 100000f };
            var scytheCap = new Capability { AaStores = 6, AaRange = 45000f, MedAaStores = 6, MedAaRange = 45000f };

            var options = new List<SortieOption>
            {
                new SortieOption { Type = 1, Loadout = 0, Airbase = 0, AirbasePos = baseA, Cap = scytheCap },
                new SortieOption { Type = 1, Loadout = 1, Airbase = 0, AirbasePos = baseA, Cap = scimitarCap },
                new SortieOption { Type = 1, Loadout = 1, Airbase = 1, AirbasePos = baseB, Cap = scimitarCap },
            };

            // Flight #1: no avoid origin -> picks closer baseA with Scimitar loadout (index 1), never Scythe (index 0).
            var demand1 = new List<SortieDemand>
            {
                new SortieDemand { RequestId = 10, Role = MissionType.Intercept, Count = 1, Target = awacs, Priority = 150f, RequireLongAa = true },
            };
            Assert.True(SortieChoice.Choose(demand1, options, 50000f, out _, out int opt1, out _));
            Assert.Equal(1, opt1);

            // Flight #2: avoids baseA -> picks separated baseB (index 2) despite being 5 km farther.
            var demand2 = new List<SortieDemand>
            {
                new SortieDemand
                {
                    RequestId = 11,
                    Role = MissionType.Intercept,
                    Count = 1,
                    Target = awacs,
                    Priority = 150f,
                    RequireLongAa = true,
                    HasAvoidOrigin = true,
                    AvoidOriginPos = baseA,
                },
            };
            Assert.True(SortieChoice.Choose(demand2, options, 50000f, out _, out int opt2, out _));
            Assert.Equal(2, opt2);
        }

        [Fact]
        public void SortieChoice_RequireLongAa_FallsBackToSingleAirbaseWhenOnlyOneExists()
        {
            var awacs = new XZ(0, 0);
            var baseA = new XZ(0, 60000);
            var scimitarCap = new Capability { AaStores = 4, AaRange = 100000f, LongAaStores = 4, LongAaRange = 100000f };

            var options = new List<SortieOption>
            {
                new SortieOption { Type = 1, Loadout = 1, Airbase = 0, AirbasePos = baseA, Cap = scimitarCap },
            };
            var demands = new List<SortieDemand>
            {
                new SortieDemand
                {
                    RequestId = 11,
                    Role = MissionType.Intercept,
                    Count = 1,
                    Target = awacs,
                    Priority = 150f,
                    RequireLongAa = true,
                    HasAvoidOrigin = true,
                    AvoidOriginPos = baseA,
                },
            };
            Assert.True(SortieChoice.Choose(demands, options, 50000f, out _, out int opt, out _));
            Assert.Equal(0, opt);
        }

        [Fact]
        public void PackagePlanner_AwacsHunt_ReusesScimitarAirborneFromDifferentBearingAndSkipsNonScimitar()
        {
            var awacs = new XZ(0, 0);
            var flight1Pos = new XZ(0, 50000);
            var sameBearingPos = new XZ(1000, 48000);
            var flankPos = new XZ(55000, 0);

            var scimitarCap = new Capability { AaStores = 4, AaRange = 100000f, LongAaStores = 4, LongAaRange = 100000f };
            var scytheCap = new Capability { AaStores = 6, AaRange = 45000f, MedAaStores = 6, MedAaRange = 45000f };

            var needs = new List<SlotNeed> { new SlotNeed(MissionType.Intercept, 1, 1) };
            var candidates = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 1, Pos = flankPos, Speed = 280f, Cap = scytheCap },
                new PlanCandidate { Id = 2, Pos = sameBearingPos, Speed = 280f, Cap = scimitarCap },
                new PlanCandidate { Id = 3, Pos = flankPos, Speed = 280f, Cap = scimitarCap },
            };
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();

            bool ok = PackagePlanner.Fill(needs, candidates, awacs, 0f, 50000f, picks, unfilled,
                requireLongAa: true, hasAvoidOrigin: true, avoidOrigin: flight1Pos);

            Assert.True(ok);
            Assert.Single(picks);
            // Skips Id=1 (no Scimitars) and prefers Id=3 (90 deg flank) over Id=2 (same bearing as Flight #1).
            Assert.Equal(3u, picks[0].Id);
        }
    }
}
