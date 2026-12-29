using System;
using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    /// <summary>0.22.4: evasion weave, nearest-airbase sortie dedup, CAS/CAP proximity urgency, and damaged RTB.</summary>
    public class FeedbackPassTests
    {
        // ------------------------------------------------------------------ 2) Missile evasion weave

        [Fact]
        public void EvasionWeave_ZeroOutsideWindowOrDuringBreak()
        {
            DefeatPlanner.EvasionWeave(10f, 0.5f, 20000f, 20f, true, DefenceManeuver.Beam, out float hdg, out float alt);
            Assert.Equal(0f, hdg);
            Assert.Equal(0f, alt);

            DefeatPlanner.EvasionWeave(10f, 0.5f, 3000f, 4f, true, DefenceManeuver.Break, out hdg, out alt);
            Assert.Equal(0f, hdg);
            Assert.Equal(0f, alt);
        }

        [Fact]
        public void EvasionWeave_ProducesNonZeroBoundedOscillationInWindow()
        {
            float maxRadarBeamHdg = 0f;
            float maxRadarBeamAlt = 0f;
            float maxDragHdg = 0f;
            for (float t = 0f; t < 6f; t += 0.1f)
            {
                DefeatPlanner.EvasionWeave(t, 0.7f, 8000f, 9f, true, DefenceManeuver.Beam, out float h, out float a);
                maxRadarBeamHdg = Math.Max(maxRadarBeamHdg, Math.Abs(h));
                maxRadarBeamAlt = Math.Max(maxRadarBeamAlt, Math.Abs(a));

                DefeatPlanner.EvasionWeave(t, 0.7f, 8000f, 9f, true, DefenceManeuver.Drag, out float dh, out _);
                maxDragHdg = Math.Max(maxDragHdg, Math.Abs(dh));
            }
            Assert.InRange(maxRadarBeamHdg, 7f, 11f); // notch-safe horizontal oscillation outside terminal
            Assert.InRange(maxRadarBeamAlt, 80f, 120f);
            Assert.InRange(maxDragHdg, 15f, 21f);
        }

        [Fact]
        public void HoldWeave_StepsOffStraightPath()
        {
            DefeatPlanner.HoldWeave(2.0f, 0.3f, out float hdg, out float alt);
            Assert.Equal(20f, Math.Abs(hdg));
            Assert.True(alt > 0f);
        }

        // ------------------------------------------------------------------ 3) Nearest airbase spawn dedup

        [Fact]
        public void SortieChoice_AlwaysPicksNearestAirbaseForSameTypeEvenWithDiversityRoll()
        {
            var cap = new Capability { AgStores = 6, AgRange = 12000f, AntiArmorAgStores = 6 };
            var brawlerKin = new AirframeKinematics { Known = true, MaxSpeed = 205f, ThrustWeight = 0.55f };
            var demands = new List<SortieDemand>
            {
                new SortieDemand { RequestId = 1, Role = MissionType.Strike, Count = 1, Target = new XZ(10000, 0), Priority = 100f },
            };
            var options = new List<SortieOption>
            {
                // Same aircraft type (0), different loadout indices (as SortieFactory emits per airbase), near vs far base.
                new SortieOption { Type = 0, Loadout = 0, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = cap, Kinematics = brawlerKin },
                new SortieOption { Type = 0, Loadout = 1, Airbase = 1, AirbasePos = new XZ(-40000, 0), Cap = cap, Kinematics = brawlerKin },
                new SortieOption { Type = 0, Loadout = 2, Airbase = 2, AirbasePos = new XZ(-70000, 0), Cap = cap, Kinematics = brawlerKin },
            };

            // Sweep diversityRoll across [0, 1) — must NEVER pick airbase 1 or 2 when airbase 0 can spawn type 0.
            for (double roll = 0.0; roll < 1.0; roll += 0.05)
            {
                bool ok = SortieChoice.Choose(demands, options, 50000f, out _, out int oi, out _, out _, diversityRoll: roll);
                Assert.True(ok);
                Assert.Equal(0, options[oi].Airbase);
            }
        }

        [Fact]
        public void SortieChoice_SlowAttackerPenalizesDistanceMoreThanFastJet()
        {
            var cap = new Capability { AgStores = 6, AgRange = 12000f };
            var slow = new AirframeKinematics { Known = true, MaxSpeed = 200f, ThrustWeight = 0.5f };
            var fast = new AirframeKinematics { Known = true, MaxSpeed = 460f, ThrustWeight = 1.0f };
            var demands = new List<SortieDemand>
            {
                new SortieDemand { RequestId = 1, Role = MissionType.Strike, Count = 1, Target = new XZ(60000, 0), Priority = 100f },
            };
            var options = new List<SortieOption>
            {
                new SortieOption { Type = 0, Loadout = 0, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = cap, Kinematics = slow },
                new SortieOption { Type = 1, Loadout = 1, Airbase = 0, AirbasePos = new XZ(0, 0), Cap = cap, Kinematics = fast },
            };
            bool ok = SortieChoice.Choose(demands, options, 50000f, out _, out int oi, out _, out _, diversityRoll: null);
            Assert.True(ok);
            Assert.Equal(1, options[oi].Type);
        }

        // ------------------------------------------------------------------ 4) CAS / CAP proximity urgency

        [Fact]
        public void ProximityUrgency_PrioritizesEnemyNearFriendlyHvtOverFrontlineOverRear()
        {
            float nearHvt = ProximityUrgency.GroundBonus(2000.0, 2000.0);
            float nearFriendly = ProximityUrgency.GroundBonus(30000.0, 2000.0);
            float rear = ProximityUrgency.GroundBonus(40000.0, 25000.0);

            Assert.True(nearHvt > nearFriendly);
            Assert.True(nearFriendly > rear);
            Assert.Equal(0f, rear);
            Assert.True(nearHvt > 70f);
        }

        [Fact]
        public void ProximityUrgency_InterceptScalesHigherAsEnemyApproaches()
        {
            float close = ProximityUrgency.InterceptBonus(8000.0, 50000f);
            float far = ProximityUrgency.InterceptBonus(42000.0, 50000f);
            float outside = ProximityUrgency.InterceptBonus(55000.0, 50000f);

            Assert.True(close > far);
            Assert.True(far > 0f);
            Assert.Equal(0f, outside);
        }

        // ------------------------------------------------------------------ 5) Damaged RTB

        [Fact]
        public void DamageModel_HealthyAircraftDoesNotRtb()
        {
            var healthy = new DamageSnapshot
            {
                TotalEngines = 2,
                DeadEngines = 0,
                ThrustRatio = 1f,
                MinEngineCondition = 1f,
                FuelLevel = 0.8f,
                DetachedRatio = 0f,
                TotalControlSurfaces = 6,
                DamagedControlSurfaces = 0,
                MinCriticalHpRatio = 1f,
                DamagedPartsRatio = 0f,
            };
            Assert.False(DamageModel.ShouldRtb(in healthy, out string reason));
            Assert.Null(reason);

            // Thrust-less RotorShaft/PropFan aircraft (TotalEngines = 0, ThrustRatio = 1, MinEngineCondition = 1) never false-RTB.
            var rotorCraft = new DamageSnapshot
            {
                TotalEngines = 0,
                DeadEngines = 0,
                ThrustRatio = 1f,
                MinEngineCondition = 1f,
                FuelLevel = 0.9f,
                MinCriticalHpRatio = 1f,
            };
            Assert.False(DamageModel.ShouldRtb(in rotorCraft, out _));

            // Minor fuel leak at high fuel or 1 of 8 control surfaces stays in the fight.
            var minorDamage = new DamageSnapshot
            {
                TotalEngines = 2,
                ThrustRatio = 0.9f,
                MinEngineCondition = 0.85f,
                AnyTankLeaking = true,
                FuelLevel = 0.80f,
                TotalControlSurfaces = 8,
                DamagedControlSurfaces = 1,
                DetachedRatio = 0.05f,
                MinCriticalHpRatio = 0.8f,
                DamagedPartsRatio = 0.1f,
            };
            Assert.False(DamageModel.ShouldRtb(in minorDamage, out _));
        }

        [Fact]
        public void DamageModel_TriggersOnFireLeakEngineControlsOrStructure()
        {
            var fire = new DamageSnapshot { AnyTankOnFire = true, ThrustRatio = 1f, MinEngineCondition = 1f, FuelLevel = 0.9f, MinCriticalHpRatio = 1f };
            Assert.True(DamageModel.ShouldRtb(in fire, out string rFire));
            Assert.Equal("fire", rFire);

            var leakLowFuel = new DamageSnapshot { AnyTankLeaking = true, ThrustRatio = 1f, MinEngineCondition = 1f, FuelLevel = 0.45f, MinCriticalHpRatio = 1f };
            Assert.True(DamageModel.ShouldRtb(in leakLowFuel, out string rLeak));
            Assert.Equal("fuel_leak", rLeak);

            var ruptured = new DamageSnapshot { AnyTankRuptured = true, ThrustRatio = 1f, MinEngineCondition = 1f, FuelLevel = 0.95f, MinCriticalHpRatio = 1f };
            Assert.True(DamageModel.ShouldRtb(in ruptured, out string rRupt));
            Assert.Equal("fuel_leak", rRupt);

            var eng = new DamageSnapshot { TotalEngines = 2, DeadEngines = 1, ThrustRatio = 0.5f, MinEngineCondition = 1f, FuelLevel = 0.9f, MinCriticalHpRatio = 1f };
            Assert.True(DamageModel.ShouldRtb(in eng, out string rEng));
            Assert.Equal("engine", rEng);

            var turbineCond = new DamageSnapshot { TotalEngines = 0, ThrustRatio = 1f, MinEngineCondition = 0.40f, FuelLevel = 0.9f, MinCriticalHpRatio = 1f };
            Assert.True(DamageModel.ShouldRtb(in turbineCond, out string rTurb));
            Assert.Equal("engine", rTurb);

            var ctrl = new DamageSnapshot { TotalControlSurfaces = 6, DamagedControlSurfaces = 2, ThrustRatio = 1f, MinEngineCondition = 1f, FuelLevel = 0.9f, MinCriticalHpRatio = 1f };
            Assert.True(DamageModel.ShouldRtb(in ctrl, out string rCtrl));
            Assert.Equal("controls", rCtrl);

            var struc = new DamageSnapshot { DetachedRatio = 0.14f, ThrustRatio = 1f, MinEngineCondition = 1f, FuelLevel = 0.9f, MinCriticalHpRatio = 1f };
            Assert.True(DamageModel.ShouldRtb(in struc, out string rStruc));
            Assert.Equal("structure", rStruc);
        }

        [Fact]
        public void RocketSalvo_CapsSoftAndHeavyGroundTargetsButKeepsAirDefenceAndShips()
        {
            // Soft vehicle / building: capped at 2 rockets.
            Assert.Equal(2, RocketSalvo.CapAttacks(true, targetAntiAir: 0f, targetDamageTolerance: 0.8f, isShip: false, rawAttacks: 10));
            // Heavy armor / MBT: capped at 3 rockets.
            Assert.Equal(3, RocketSalvo.CapAttacks(true, targetAntiAir: 0f, targetDamageTolerance: 2.0f, isShip: false, rawAttacks: 10));
            // SPAAG / IR SAM: keeps generous salvo up to 8.
            Assert.Equal(6, RocketSalvo.CapAttacks(true, targetAntiAir: 0.6f, targetDamageTolerance: 1.0f, isShip: false, rawAttacks: 6));
            Assert.Equal(8, RocketSalvo.CapAttacks(true, targetAntiAir: 0.9f, targetDamageTolerance: 1.0f, isShip: false, rawAttacks: 14));
            // Ship (CIWS): keeps generous salvo up to 8.
            Assert.Equal(8, RocketSalvo.CapAttacks(true, targetAntiAir: 0.1f, targetDamageTolerance: 10f, isShip: true, rawAttacks: 12));
            // Non-rocket weapons untouched.
            Assert.Equal(12, RocketSalvo.CapAttacks(false, targetAntiAir: 0f, targetDamageTolerance: 0.5f, isShip: false, rawAttacks: 12));
        }

        // ------------------------------------------------------------------ 6) SEAD standoff & winchester_standoff guard

        [Fact]
        public void SeadStandoff_AdvancesIntoEffectiveRangeInsteadOfOrbitingAt60kmArmCap()
        {
            // Unarmed radar truck (threatRange = 0) with 60 km ARAD-116 -> closes to 12 km.
            Assert.Equal(12000f, PushTiming.SeadStandoff(60000f, 0f));

            // 15 km Boltstrike with 60 km ARAD-116 -> holds at 19 km (outside SAM, well inside ARM).
            Assert.Equal(19000f, PushTiming.SeadStandoff(60000f, 15000f));

            // 40 km StratoLance with 60 km ARAD-116 -> holds at 44 km (capped at 45 km = 75% of 60 km).
            Assert.Equal(44000f, PushTiming.SeadStandoff(60000f, 40000f));

            // 20 km ARAD-45 against 40 km threat -> capped at 15 km (75% of 20 km).
            Assert.Equal(15000f, PushTiming.SeadStandoff(20000f, 40000f));
        }

        [Fact]
        public void PackagePlanner_RejectsStandoffWinchesterBomberOnDefendedOrAntiShipStrike()
        {
            // Darkreach after expending Tusko-B cruise missiles: only 6x 5 km penetrator bombs left.
            var bombsOnly = new Capability { AgStores = 6, AgRange = 5000f, StandoffAgStores = 0, HeavyAgStores = 6 };
            Assert.False(bombsOnly.CanFlyStrike(15000f, StrikeKind.General));
            Assert.False(bombsOnly.CanFlyStrike(0f, StrikeKind.AntiShip));
            Assert.False(bombsOnly.CanFlyStrike(0f, StrikeKind.Standoff));
            Assert.True(bombsOnly.CanFlyStrike(0f, StrikeKind.General));

            var needs = new List<SlotNeed> { new SlotNeed(MissionType.Strike, 1, 1) };
            var candidates = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 206, Pos = new XZ(0, 0), Speed = 180f, Cap = bombsOnly },
            };
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();

            bool okAntiShip = PackagePlanner.Fill(needs, candidates, new XZ(30000, 0), 15000f, 50000f, picks, unfilled,
                strikeKind: StrikeKind.AntiShip);
            Assert.False(okAntiShip);
            Assert.Empty(picks);

            bool okUndefended = PackagePlanner.Fill(needs, candidates, new XZ(30000, 0), 0f, 50000f, picks, unfilled,
                strikeKind: StrikeKind.General);
            Assert.True(okUndefended);
            Assert.Single(picks);
        }
    }
}
