using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class StrikeSalvoPlannerTests
    {
        private static SalvoShooterInput Shooter(
            uint id, XZ pos, float weaponRange, float munSpeed = 400f, float acSpeed = 220f,
            bool isArad = false, bool overHorizon = false, int rounds = 2, float alr = 0.45f,
            bool alive = true, bool shouldRtb = false, float evadingSec = 0f)
        {
            return new SalvoShooterInput
            {
                BotId = id,
                Pos = pos,
                Speed = acSpeed,
                WeaponRange = weaponRange,
                MunitionSpeed = munSpeed,
                EffectiveFlightSpeed = munSpeed,
                MunitionRcs = 0.05f,
                IsArad = isArad,
                OverHorizon = overHorizon,
                Nuclear = false,
                HasMotor = true,
                GlideBomb = false,
                IsSubmunition = false,
                SalvoRounds = rounds,
                Alr = alr,
                Alive = alive,
                ShouldRtb = shouldRtb,
                EvadingSeconds = evadingSec,
            };
        }

        [Fact]
        public void SimultaneousImpact_FromDifferentRanges_StaggersLaunchTimes()
        {
            var targetPos = new XZ(0, 0);
            var shooters = new[]
            {
                // Long-range shooter (30 km weapon, 300 m/s missile -> longer flight time)
                Shooter(1, new XZ(-35000, 0), weaponRange: 30000f, munSpeed: 300f),
                // Shorter-range shooter (15 km weapon, 500 m/s missile -> shorter flight time)
                Shooter(2, new XZ(0, -20000), weaponRange: 15000f, munSpeed: 500f),
            };
            var res = new SalvoPlanResult();

            StrikeSalvoPlanner.Plan(
                shooters, Array.Empty<SalvoAdSite>(),
                mainTargetId: 100, mainTargetPos: targetPos,
                targetMobile: false, targetHardened: false, targetIsAd: false,
                now: 100.0, minPk: 0.25f, riskAt: (_, __) => 0f, result: res,
                useReadyNowTiming: true);

            Assert.True(res.Feasible);
            Assert.Equal(2, res.Shooters.Count);
            SalvoShooterPlan s1 = res.Shooters[0];
            SalvoShooterPlan s2 = res.Shooters[1];

            // Both missiles impact at the exact same time T.
            Assert.Equal(s1.ImpactAt, s2.ImpactAt, precision: 3);
            Assert.Equal(res.ImpactTime, s1.ImpactAt, precision: 3);
            // Slower/longer-flight shooter launches earlier than faster/shorter-flight shooter.
            Assert.True(s1.FlightTime > s2.FlightTime + 20f);
            Assert.True(s1.LaunchAt < s2.LaunchAt - 20.0);
            // Each LaunchAt + FlightTime == ImpactAt.
            Assert.Equal(s1.ImpactAt, s1.LaunchAt + s1.FlightTime, precision: 3);
            Assert.Equal(s2.ImpactAt, s2.LaunchAt + s2.FlightTime, precision: 3);
        }

        [Fact]
        public void CorridorRadarSam_TargetedByArad_ImpactsEarlierThanMainTarget()
        {
            var mainTarget = new XZ(0, 0);
            var corridorSam = new XZ(-12000, 1000);
            var ads = new[]
            {
                new SalvoAdSite
                {
                    Id = 200,
                    Pos = corridorSam,
                    Range = 18000f,
                    Class = SalvoAdClass.RadarSam,
                    Jammed = true,
                },
            };
            var shooters = new[]
            {
                Shooter(1, new XZ(-45000, 0), weaponRange: 35000f, munSpeed: 650f, isArad: true),
                Shooter(2, new XZ(-45000, 2000), weaponRange: 30000f, munSpeed: 320f, isArad: false, overHorizon: true, rounds: 4),
            };
            var res = new SalvoPlanResult();

            StrikeSalvoPlanner.Plan(
                shooters, ads,
                mainTargetId: 100, mainTargetPos: mainTarget,
                targetMobile: false, targetHardened: true, targetIsAd: false,
                now: 200.0, minPk: 0.25f, riskAt: (_, __) => 0.1f, result: res,
                useReadyNowTiming: true);

            Assert.True(res.Feasible);
            Assert.Equal(2, res.Shooters.Count);
            SalvoShooterPlan arad = res.Shooters[0];
            SalvoShooterPlan striker = res.Shooters[1];

            Assert.Equal(200u, arad.FireTargetId);
            Assert.True(arad.TargetsCorridorAd);
            Assert.Equal(100u, striker.FireTargetId);
            Assert.False(striker.TargetsCorridorAd);

            // Corridor radar SAM is hit 3-5 s earlier than the main target.
            double lead = striker.ImpactAt - arad.ImpactAt;
            Assert.InRange(lead, 3.0, 5.0);
        }

        private static SalvoAdSite RadarSam(uint id, XZ pos)
        {
            return new SalvoAdSite { Id = id, Pos = pos, Range = 18000f, Class = SalvoAdClass.RadarSam, Jammed = true };
        }

        private static SalvoPlanResult PlanAgainstSam(SalvoShooterInput[] shooters, SalvoAdSite[] ads, Func<XZ, uint, float> risk = null)
        {
            var res = new SalvoPlanResult();
            StrikeSalvoPlanner.Plan(
                shooters, ads, mainTargetId: 100, mainTargetPos: new XZ(0, 0),
                targetMobile: false, targetHardened: false, targetIsAd: true,
                now: 0.0, minPk: 0f, riskAt: risk ?? ((_, __) => 0f), result: res, useReadyNowTiming: true);
            return res;
        }

        [Fact]
        public void SeadPair_FirstAradTakesThePackageTarget_SecondTheCorridorSam()
        {
            SalvoPlanResult res = PlanAgainstSam(
                new[]
                {
                    Shooter(1, new XZ(-45000, 0), 35000f, 650f, isArad: true),
                    Shooter(2, new XZ(-45000, 2000), 35000f, 650f, isArad: true),
                },
                new[] { RadarSam(100, new XZ(0, 0)), RadarSam(200, new XZ(-12000, 1000)) });

            Assert.True(res.Feasible, res.AbortReason);
            Assert.Equal(100u, res.Shooters[0].FireTargetId);
            Assert.False(res.Shooters[0].TargetsCorridorAd);
            Assert.Equal(200u, res.Shooters[1].FireTargetId);
            Assert.True(res.Shooters[1].TargetsCorridorAd);
        }

        [Fact]
        public void LostFirstArad_LeavesThePackageTargetToTheOther()
        {
            SalvoPlanResult res = PlanAgainstSam(
                new[]
                {
                    Shooter(1, new XZ(-45000, 0), 35000f, 650f, isArad: true, alive: false),
                    Shooter(2, new XZ(-45000, 2000), 35000f, 650f, isArad: true),
                },
                new[] { RadarSam(100, new XZ(0, 0)), RadarSam(200, new XZ(-12000, 1000)) });

            Assert.True(res.Feasible, res.AbortReason);
            Assert.Equal(2u, Assert.Single(res.Shooters).BotId);
            Assert.Equal(100u, res.Shooters[0].FireTargetId);
        }

        [Fact]
        public void RiskIsSampledPerShooter_AndTransitCoversTheSlowest()
        {
            var seen = new HashSet<uint>();
            SalvoPlanResult res = PlanAgainstSam(
                new[]
                {
                    Shooter(1, new XZ(-45000, 0), 35000f, 650f, isArad: true),
                    Shooter(2, new XZ(-90000, 0), 35000f, 650f, isArad: true),
                },
                new[] { RadarSam(100, new XZ(0, 0)) },
                (_, id) => { seen.Add(id); return 0f; });

            Assert.True(res.Feasible, res.AbortReason);
            Assert.Equal(new HashSet<uint> { 1u, 2u }, seen);
            double slowest = XZ.Distance(new XZ(-90000, 0), res.Shooters[1].HoldPoint) / 220.0;
            Assert.Equal(slowest * StrikeSalvoPlanner.TransitMargin, res.MaxTransitSeconds, precision: 1);
        }

        [Fact]
        public void Jamming_OnlyWeakensRadarSam_NotIrGunOrLaser()
        {
            var mainTarget = new XZ(0, 0);
            var shooters = new[]
            {
                Shooter(1, new XZ(-30000, 0), weaponRange: 25000f, munSpeed: 280f, overHorizon: true, rounds: 1),
            };

            // 1) Radar SAM: jammed improves Pk over unjammed.
            var radarUnjammed = new[] { new SalvoAdSite { Id = 10, Pos = new XZ(-3000, 0), Range = 15000f, Class = SalvoAdClass.RadarSam, Jammed = false } };
            var radarJammed = new[] { new SalvoAdSite { Id = 10, Pos = new XZ(-3000, 0), Range = 15000f, Class = SalvoAdClass.RadarSam, Jammed = true } };
            var rUnj = new SalvoPlanResult();
            var rJam = new SalvoPlanResult();
            StrikeSalvoPlanner.Plan(shooters, radarUnjammed, 100, mainTarget, false, false, false, 100, 0.05f, (_, __) => 0f, rUnj, true);
            StrikeSalvoPlanner.Plan(shooters, radarJammed, 100, mainTarget, false, false, false, 100, 0.05f, (_, __) => 0f, rJam, true);
            Assert.True(rJam.Shooters[0].Pk > rUnj.Shooters[0].Pk);

            // 2) IR SAM, PointDef (gun), Laser: Jammed=true must NOT change Pk at all.
            SalvoAdClass[] nonRadar = { SalvoAdClass.IrSam, SalvoAdClass.PointDef, SalvoAdClass.Laser };
            foreach (SalvoAdClass cls in nonRadar)
            {
                var adFalse = new[] { new SalvoAdSite { Id = 20, Pos = new XZ(-1000, 0), Range = 8000f, Class = cls, Jammed = false } };
                var adTrue = new[] { new SalvoAdSite { Id = 20, Pos = new XZ(-1000, 0), Range = 8000f, Class = cls, Jammed = true } };
                var pFalse = new SalvoPlanResult();
                var pTrue = new SalvoPlanResult();
                StrikeSalvoPlanner.Plan(shooters, adFalse, 100, mainTarget, false, false, false, 100, 0.01f, (_, __) => 0f, pFalse, true);
                StrikeSalvoPlanner.Plan(shooters, adTrue, 100, mainTarget, false, false, false, 100, 0.01f, (_, __) => 0f, pTrue, true);
                Assert.True(pFalse.Feasible && pTrue.Feasible);
                Assert.Equal(pFalse.Shooters[0].Pk, pTrue.Shooters[0].Pk, precision: 5);
            }
        }

        [Fact]
        public void ShooterLoss_DeadRtbOrEvadingOver10s_DropsShooterAndReplans()
        {
            Assert.True(StrikeSalvoPlanner.IsShooterLost(alive: false, shouldRtb: false, evadingSeconds: 0f));
            Assert.True(StrikeSalvoPlanner.IsShooterLost(alive: true, shouldRtb: true, evadingSeconds: 0f));
            Assert.True(StrikeSalvoPlanner.IsShooterLost(alive: true, shouldRtb: false, evadingSeconds: 10.5f));
            Assert.False(StrikeSalvoPlanner.IsShooterLost(alive: true, shouldRtb: false, evadingSeconds: 9.5f));

            var targetPos = new XZ(0, 0);
            var shooters = new[]
            {
                Shooter(1, new XZ(-25000, 0), weaponRange: 20000f, munSpeed: 350f),
                Shooter(2, new XZ(-25000, 2000), weaponRange: 20000f, munSpeed: 350f, evadingSec: 12f),
            };
            var res = new SalvoPlanResult();
            StrikeSalvoPlanner.Plan(shooters, Array.Empty<SalvoAdSite>(), 100, targetPos, false, false, false, 100, 0.25f, (_, __) => 0f, res, true);

            Assert.True(res.Feasible);
            Assert.Single(res.Shooters);
            Assert.Equal(1u, res.Shooters[0].BotId);
        }

        [Fact]
        public void StepState_TimeoutAfterMaxWait_AbortsWithTimeout()
        {
            var inp = new SalvoStepInput
            {
                CurrentState = SalvoState.Position,
                Now = 146.0,
                StartedAt = 100.0,
                MaxWaitSeconds = 45f,
                PlanFeasible = true,
                AllPositioned = false,
                HasSoj = true,
                SojReady = false,
                ActiveShooters = 2,
                InitialShooters = 2,
                SoloPkSufficient = true,
            };

            SalvoState next = StrikeSalvoPlanner.StepState(in inp, out string reason);
            Assert.Equal(SalvoState.Aborted, next);
            Assert.Equal("timeout", reason);
        }

        [Fact]
        public void SoloAircraft_SufficientPk_Fires_InsufficientPk_Aborts()
        {
            var targetPos = new XZ(0, 0);
            var solo = new[]
            {
                Shooter(1, new XZ(-30000, 0), weaponRange: 25000f, munSpeed: 280f, overHorizon: true, rounds: 1),
            };

            // Unprotected target -> solo Pk is high -> feasible.
            var openRes = new SalvoPlanResult();
            StrikeSalvoPlanner.Plan(solo, Array.Empty<SalvoAdSite>(), 100, targetPos, false, false, false, 100, 0.25f, (_, __) => 0f, openRes, true);
            Assert.True(openRes.Feasible);

            // Heavy unjammed AD belt -> lone 1-round cruise missile fails minPk -> infeasible ("low_pk").
            var heavyAd = new[]
            {
                new SalvoAdSite { Id = 1, Pos = new XZ(-2000, 0), Range = 15000f, Class = SalvoAdClass.RadarSam, Jammed = false },
                new SalvoAdSite { Id = 2, Pos = new XZ(-1000, 1000), Range = 15000f, Class = SalvoAdClass.RadarSam, Jammed = false },
                new SalvoAdSite { Id = 3, Pos = new XZ(0, -1000), Range = 6000f, Class = SalvoAdClass.IrSam, Jammed = false },
                new SalvoAdSite { Id = 4, Pos = new XZ(500, 500), Range = 4000f, Class = SalvoAdClass.PointDef, Jammed = false },
                new SalvoAdSite { Id = 5, Pos = new XZ(-500, -500), Range = 6000f, Class = SalvoAdClass.Laser, Jammed = false },
            };
            var heavyRes = new SalvoPlanResult();
            StrikeSalvoPlanner.Plan(solo, heavyAd, 100, targetPos, false, true, false, 100, 0.25f, (_, __) => 0f, heavyRes, true);
            Assert.False(heavyRes.Feasible);
            Assert.Equal("low_pk", heavyRes.AbortReason);

            // And StepState aborts a reduced solo shooter when SoloPkSufficient is false.
            var step = new SalvoStepInput
            {
                CurrentState = SalvoState.Position,
                Now = 110.0,
                StartedAt = 100.0,
                MaxWaitSeconds = 45f,
                PlanFeasible = false,
                ActiveShooters = 1,
                InitialShooters = 2,
                SoloPkSufficient = false,
            };
            SalvoState next = StrikeSalvoPlanner.StepState(in step, out string reason);
            Assert.Equal(SalvoState.Aborted, next);
            Assert.Equal("solo_low_pk", reason);
        }

        [Fact]
        public void StepState_FullLifecycle_PlanPositionReadyFireAssess()
        {
            var inp = new SalvoStepInput
            {
                CurrentState = SalvoState.Plan,
                Now = 100.0,
                StartedAt = 100.0,
                MaxWaitSeconds = 45f,
                PlanFeasible = true,
                AllPositioned = false,
                HasSoj = true,
                SojReady = false,
                EarliestLaunchAt = 130.0,
                LatestLaunchAt = 140.0,
                LatestImpactAt = 180.0,
                PushLeadSeconds = 15f,
                ActiveShooters = 2,
                InitialShooters = 2,
                SoloPkSufficient = true,
            };

            Assert.Equal(SalvoState.Position, StrikeSalvoPlanner.StepState(in inp, out _));

            // Positioned, but SOJ not jamming yet -> stay in Position.
            inp.CurrentState = SalvoState.Position;
            inp.AllPositioned = true;
            inp.Now = 110.0;
            Assert.Equal(SalvoState.Position, StrikeSalvoPlanner.StepState(in inp, out _));

            // SOJ active -> Ready.
            inp.SojReady = true;
            Assert.Equal(SalvoState.Ready, StrikeSalvoPlanner.StepState(in inp, out _));

            // Within 15 s of EarliestLaunchAt -> Fire.
            inp.CurrentState = SalvoState.Ready;
            inp.Now = 116.0;
            Assert.Equal(SalvoState.Fire, StrikeSalvoPlanner.StepState(in inp, out _));

            // All fired -> Assess.
            inp.CurrentState = SalvoState.Fire;
            inp.AnyFired = true;
            inp.AllFired = true;
            Assert.Equal(SalvoState.Assess, StrikeSalvoPlanner.StepState(in inp, out _));
        }

        private const double MapSize = 163840.0;

        private static SalvoPlanResult PlanOnMap(XZ target, Func<XZ, uint, float> riskAt, params SalvoShooterInput[] shooters)
        {
            var res = new SalvoPlanResult();
            StrikeSalvoPlanner.Plan(shooters, Array.Empty<SalvoAdSite>(), 100, target, false, false, false, 1000.0, 0.25f,
                riskAt, res, mapSizeX: MapSize, mapSizeZ: MapSize);
            return res;
        }

        private static SalvoShooterInput Cruise(uint id, XZ pos, float range = 250000f)
        {
            return Shooter(id, pos, range, munSpeed: 345f, acSpeed: 240f, overHorizon: true, rounds: 12);
        }

        // Tracker #169: an Alkyon with 250 km missiles, 57 km from its target, was sent to a point 136 km outside the map.
        [Fact]
        public void ShooterInsideWeaponRange_FiresFromWhereItIs()
        {
            var target = new XZ(-2000, -12000);
            var pos = new XZ(3000, -68000);
            SalvoPlanResult res = PlanOnMap(target, (_, __) => 0f, Cruise(1, pos), Cruise(2, new XZ(-8000, -62000), 100000f));

            Assert.True(res.Feasible, res.AbortReason);
            Assert.True(XZ.Distance(res.Shooters[0].LaunchPoint, pos) < 100.0);
            Assert.True(res.ImpactTime - 1000.0 < StrikeSalvoPlanner.MaxPlanSeconds);
        }

        [Fact]
        public void LaunchAndHoldPoints_StayInsideTheMap()
        {
            var target = new XZ(0, -40000);
            var pos = new XZ(0, -77900);
            SalvoPlanResult res = PlanOnMap(target, (_, __) => 0f, Cruise(1, pos), Cruise(2, new XZ(76000, -70000)));

            Assert.True(res.Feasible, res.AbortReason);
            Assert.All(res.Shooters, sp =>
            {
                Assert.True(MapBounds.Contains(sp.LaunchPoint, MapSize, MapSize, MapBounds.DefaultMarginMeters));
                Assert.True(MapBounds.Contains(sp.HoldPoint, MapSize, MapSize, MapBounds.DefaultMarginMeters));
            });
        }

        [Fact]
        public void ShooterInDanger_TakesTheNearestSafeRingFartherOut()
        {
            var target = new XZ(0, 0);
            SalvoPlanResult res = PlanOnMap(target, (p, _) => XZ.Distance(p, target) < 30000.0 ? 0.9f : 0f,
                Cruise(1, new XZ(-20000, 0), 100000f));

            Assert.True(res.Feasible, res.AbortReason);
            Assert.Equal(36000f, res.Shooters[0].LaunchRange, precision: 0);
        }

        [Fact]
        public void PlanLongerThanTheLimit_IsAbortedAsTooLong()
        {
            SalvoPlanResult res = PlanOnMap(new XZ(70000, 0), (_, __) => 0f,
                Cruise(1, new XZ(-75000, 0), 40000f), Cruise(2, new XZ(30000, 0), 100000f));

            Assert.False(res.Feasible);
            Assert.Equal("too_long", res.AbortReason);
        }

        [Fact]
        public void ShooterOutOfRange_StillGoesToTheOutermostRing()
        {
            SalvoPlanResult res = PlanOnMap(new XZ(0, 0), (_, __) => 0f, Cruise(1, new XZ(-60000, 0), 40000f));

            Assert.True(res.Feasible, res.AbortReason);
            Assert.Equal(36000f, res.Shooters[0].LaunchRange, precision: 0);
            Assert.Equal(-36000.0, res.Shooters[0].LaunchPoint.X, precision: 0);
        }
    }
}
