using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class EwAndTbmTests
    {
        [Fact]
        public void PickJamTargets_PrioritizesRequestedAndSamOverSearchRadar()
        {
            var candidates = new List<JamCandidate>
            {
                new JamCandidate { Id = 1, Kind = JamCandidateKind.EnemyAircraft, Range = 10000f },
                new JamCandidate { Id = 2, Kind = JamCandidateKind.EnemyRadar, Range = 12000f },
                new JamCandidate { Id = 3, Kind = JamCandidateKind.EnemySamRadar, Range = 22000f },
                new JamCandidate { Id = 4, Kind = JamCandidateKind.RequestedRadar, Range = 28000f, Priority = 95f },
            };
            var picked = new uint[2];
            int count = AuxWeaponPlanner.PickJamTargets(candidates, 2, 50000f, picked);

            Assert.Equal(2, count);
            Assert.Equal(4u, picked[0]); // RequestedRadar first
            Assert.Equal(3u, picked[1]); // EnemySamRadar second
        }

        [Fact]
        public void PickJamTargets_StickyDwellHoldsCurrentTarget_UnlessOwnEmergencyAppears()
        {
            var candidates = new List<JamCandidate>
            {
                new JamCandidate { Id = 10, Kind = JamCandidateKind.EnemySamRadar, Range = 24000f },
                new JamCandidate { Id = 20, Kind = JamCandidateKind.RequestedRadar, Range = 20000f, Priority = 90f },
            };
            var prev = new uint[] { 10u };
            var picked = new uint[1];

            // Inside 2.5 s dwell window: holds #10 instead of flip-flopping.
            int c1 = AuxWeaponPlanner.PickJamTargets(candidates, 1, 50000f, picked, prev, 1, lastSwitchAt: 10.0, now: 11.2, minDwellSeconds: 2.5f);
            Assert.Equal(1, c1);
            Assert.Equal(10u, picked[0]);

            // After dwell expires: switches cleanly to higher-priority #20.
            int c2 = AuxWeaponPlanner.PickJamTargets(candidates, 1, 50000f, picked, prev, 1, lastSwitchAt: 10.0, now: 13.0, minDwellSeconds: 2.5f);
            Assert.Equal(1, c2);
            Assert.Equal(20u, picked[0]);

            // Own emergency (incoming SARH launcher) breaks dwell immediately.
            candidates.Add(new JamCandidate { Id = 99, Kind = JamCandidateKind.OwnSarhLauncher, Range = 25000f });
            int c3 = AuxWeaponPlanner.PickJamTargets(candidates, 1, 50000f, picked, prev, 1, lastSwitchAt: 10.0, now: 10.5, minDwellSeconds: 2.5f);
            Assert.Equal(1, c3);
            Assert.Equal(99u, picked[0]);
        }

        [Fact]
        public void PickJamTargets_DoublesPodsOnLongRangePrimarySam()
        {
            var candidates = new List<JamCandidate>
            {
                new JamCandidate { Id = 42, Kind = JamCandidateKind.RequestedRadar, Range = 40000f, Priority = 100f }, // > 65% of 50 km
                new JamCandidate { Id = 43, Kind = JamCandidateKind.EnemyRadar, Range = 20000f },
            };
            var picked = new uint[2];
            int count = AuxWeaponPlanner.PickJamTargets(candidates, 2, 50000f, picked);

            // Returns 1 unique target so both pods double up on #42 to overcome jamTolerance at 40 km.
            Assert.Equal(1, count);
            Assert.Equal(42u, picked[0]);

            // Regression (0.22.9): 0.25 s later inside sticky dwell window, pod doubling must stay at count=1 (no 1 <-> 2 flip-flop).
            var prev = new uint[] { 42u };
            int dwellCount = AuxWeaponPlanner.PickJamTargets(candidates, 2, 50000f, picked, prev, 1, lastSwitchAt: 100.0, now: 100.25, minDwellSeconds: 2.5f);
            Assert.Equal(1, dwellCount);
            Assert.Equal(42u, picked[0]);
        }

        [Fact]
        public void JamRadarOffHoldAndAcquireDelay_ScaleBySkillAndJitter_AndDisableAtZero()
        {
            Assert.Equal(0f, AuxWeaponPlanner.ComputeJamRadarOffHoldSeconds(0f, skill: 2f, jitter01: 0.5f));
            Assert.Equal(0f, AuxWeaponPlanner.ComputeJamAcquireDelaySeconds(0f, skill: 2f, jitter01: 0.5f));

            // Neutral jitter (0.5): skill 0 -> 1.25x, skill 2 -> 1.0x, skill 4 -> 0.75x.
            float holdWeak = AuxWeaponPlanner.ComputeJamRadarOffHoldSeconds(4.0f, skill: 0f, jitter01: 0.5f);
            float holdStrong = AuxWeaponPlanner.ComputeJamRadarOffHoldSeconds(4.0f, skill: 2f, jitter01: 0.5f);
            float holdElite = AuxWeaponPlanner.ComputeJamRadarOffHoldSeconds(4.0f, skill: 4f, jitter01: 0.5f);
            Assert.Equal(5.0f, holdWeak, precision: 3);
            Assert.Equal(4.0f, holdStrong, precision: 3);
            Assert.Equal(3.0f, holdElite, precision: 3);

            // Jitter +/-20% bounds.
            float holdLow = AuxWeaponPlanner.ComputeJamRadarOffHoldSeconds(4.0f, skill: 2f, jitter01: 0f);
            float holdHigh = AuxWeaponPlanner.ComputeJamRadarOffHoldSeconds(4.0f, skill: 2f, jitter01: 1f);
            Assert.Equal(3.2f, holdLow, precision: 3);
            Assert.Equal(4.8f, holdHigh, precision: 3);

            // Acquire delay scales identically.
            float acqWeak = AuxWeaponPlanner.ComputeJamAcquireDelaySeconds(1.2f, skill: 0f, jitter01: 0.5f);
            float acqElite = AuxWeaponPlanner.ComputeJamAcquireDelaySeconds(1.2f, skill: 4f, jitter01: 0.5f);
            Assert.Equal(1.5f, acqWeak, precision: 3);
            Assert.Equal(0.9f, acqElite, precision: 3);

            // Minimum floors clamp small non-zero bases.
            Assert.Equal(0.5f, AuxWeaponPlanner.ComputeJamRadarOffHoldSeconds(0.1f, skill: 4f, jitter01: 0f), precision: 3);
            Assert.Equal(0.25f, AuxWeaponPlanner.ComputeJamAcquireDelaySeconds(0.05f, skill: 4f, jitter01: 0f), precision: 3);
        }

        [Fact]
        public void ClassifyDarkHold_TransitionsFromNoticeToTailToExpired()
        {
            // hold = 4.0 s -> notice = min(1.5, 4.0 * 0.35) = 1.4 s.
            Assert.True(AuxWeaponPlanner.ClassifyDarkHold(now: 100.5, darkSince: 100.0, holdSeconds: 4.0f, out bool notice1));
            Assert.True(notice1);

            Assert.True(AuxWeaponPlanner.ClassifyDarkHold(now: 102.0, darkSince: 100.0, holdSeconds: 4.0f, out bool notice2));
            Assert.False(notice2);

            Assert.False(AuxWeaponPlanner.ClassifyDarkHold(now: 104.0, darkSince: 100.0, holdSeconds: 4.0f, out bool notice3));
            Assert.False(notice3);
        }

        [Fact]
        public void PickJamTargets_HeldRadarOffHoldsIdlePod_YieldsToActiveEmitterAndEmergency()
        {
            var picked = new uint[2];
            var prev = new uint[] { 77u };

            // 1. No other candidates: holds dark target #77.
            var alone = new List<JamCandidate>
            {
                new JamCandidate { Id = 77, Kind = JamCandidateKind.HeldRadarOff, Range = 22000f },
            };
            int c1 = AuxWeaponPlanner.PickJamTargets(alone, 1, 50000f, picked, prev, 1, lastSwitchAt: 90.0, now: 100.0, minDwellSeconds: 2.5f);
            Assert.Equal(1, c1);
            Assert.Equal(77u, picked[0]);

            // 2. Active emitting fighter appears after dwell: single pod switches to active emitter #88.
            var withActive = new List<JamCandidate>
            {
                new JamCandidate { Id = 77, Kind = JamCandidateKind.HeldRadarOff, Range = 22000f },
                new JamCandidate { Id = 88, Kind = JamCandidateKind.EnemyAircraft, Range = 25000f },
            };
            int c2 = AuxWeaponPlanner.PickJamTargets(withActive, 1, 50000f, picked, prev, 1, lastSwitchAt: 90.0, now: 100.0, minDwellSeconds: 2.5f);
            Assert.Equal(1, c2);
            Assert.Equal(88u, picked[0]);

            // 3. With 2 pods: Pod 1 jams active emitter #88, Pod 2 keeps holding #77.
            int c3 = AuxWeaponPlanner.PickJamTargets(withActive, 2, 50000f, picked, prev, 1, lastSwitchAt: 90.0, now: 100.0, minDwellSeconds: 2.5f);
            Assert.Equal(2, c3);
            Assert.Equal(88u, picked[0]);
            Assert.Equal(77u, picked[1]);

            // 4. Own missile emergency preempts even during active dwell window.
            withActive.Add(new JamCandidate { Id = 99, Kind = JamCandidateKind.OwnActiveArh, Range = 14000f });
            int c4 = AuxWeaponPlanner.PickJamTargets(withActive, 1, 50000f, picked, prev, 1, lastSwitchAt: 99.5, now: 100.0, minDwellSeconds: 2.5f);
            Assert.Equal(1, c4);
            Assert.Equal(99u, picked[0]);
        }

        [Fact]
        public void JamRequestBoard_PostUpsertServiceAndPrune()
        {
            var board = new JamRequestBoard();
            Assert.True(board.Post(100, new XZ(1000, 2000), 75f, JamRequestReason.StrikeBlocked, 1, now: 10.0, ttlSeconds: 20.0));
            Assert.False(board.Post(100, new XZ(1100, 2100), 95f, JamRequestReason.DirectorStrike, 0, now: 12.0, ttlSeconds: 25.0));
            Assert.Equal(1, board.Count);

            Assert.True(board.TryGet(100, out JamRequest req));
            Assert.Equal(95f, req.Priority);
            Assert.Equal(JamRequestReason.DirectorStrike, req.Reason);

            Assert.True(board.TryGetHighest(15.0, unservicedOnly: true, out JamRequest highest));
            Assert.Equal(100u, highest.TargetId);

            board.MarkServiced(100, jammerBotId: 7, now: 15.0);
            Assert.False(board.TryGetHighest(16.0, unservicedOnly: true, out _));
            Assert.True(board.TryGetHighest(18.5, unservicedOnly: true, out _)); // service grace expired

            board.Prune(40.0);
            Assert.Equal(0, board.Count);
        }

        [Fact]
        public void MissileIntercept_ClassifiesPiledriverAndCruiseSalvos_ExcludesHighSpeedAndA2a()
        {
            // Piledriver TBMs remain interceptable at any speed (boost or reentry).
            Assert.True(MissileIntercept.IsInterceptableMissile("Piledriver TBM", "Piledriver", true, true, true, false, 250000f, true, speed: 1400f, isAntiAir: false));
            Assert.True(MissileIntercept.IsInterceptableMissile("Piledriver 20kt", "Piledriver-N", true, true, true, true, 250000f, true, speed: 1400f, isAntiAir: false));
            // Cruise missile salvos (nuclear and conventional) within cruise speed threshold remain interceptable.
            Assert.True(MissileIntercept.IsInterceptableMissile("ALND-4", "ALND-4", true, true, true, true, 1000000f, includeNuclearCruise: true, speed: 310f, isAntiAir: false));
            Assert.False(MissileIntercept.IsInterceptableMissile("ALND-4", "ALND-4", true, true, true, true, 1000000f, includeNuclearCruise: false, speed: 310f, isAntiAir: false));
            Assert.True(MissileIntercept.IsInterceptableMissile("ALM-C450", "ALM-C450", true, true, false, false, 1000000f, true, speed: 345f, isAntiAir: false));
            Assert.True(MissileIntercept.IsInterceptableMissile("AGM-99", "AGM-99", true, true, false, false, 100000f, true, speed: 360f, isAntiAir: false));
            // High-speed non-Piledriver missiles, non-overHorizon tactical missiles (e.g. ARAD-116 at launch), and A2A/SAM missiles are excluded.
            Assert.False(MissileIntercept.IsInterceptableMissile("Tusko-B", "Tusko-B", true, true, false, false, 60000f, true, speed: 908f, isAntiAir: false));
            Assert.False(MissileIntercept.IsInterceptableMissile("ARAD-116", "ARAD-116", true, false, false, false, 30000f, true, speed: 350f, isAntiAir: false));
            Assert.False(MissileIntercept.IsInterceptableMissile("AAM-29 Scythe", "Scythe", true, false, false, false, 35000f, true, speed: 1100f, isAntiAir: true));
            Assert.False(MissileIntercept.IsInterceptableMissile("AAM-36 Scimitar", "Scimitar", true, true, false, false, 120000f, true, speed: 1600f, isAntiAir: true));
            Assert.False(MissileIntercept.IsInterceptableMissile("AGM-48", "AGM-48", true, false, false, false, 10000f, true, speed: 400f, isAntiAir: false));
            Assert.False(MissileIntercept.IsInterceptableMissile("GPO-N", "GPO-N", isMissile: false, false, true, true, 15000f, true));
        }

        [Fact]
        public void WeaponChoice_PiledriverExemptsTargetMaxSpeed_WhileEnforcingMinIr()
        {
            var specs = new[]
            {
                new AaWeaponSpec
                {
                    StationIndex = 0,
                    Seeker = AaSeekerKind.Ir,
                    MinRange = 400f,
                    MaxRange = 12000f,
                    MaxSpeed = 850f,
                    BoresightDeg = 35f,
                    TargetMaxSpeed = 700f,
                    MinIr = 0.5f,
                    Ammo = 2,
                    Ready = true,
                },
                new AaWeaponSpec
                {
                    StationIndex = 1,
                    Seeker = AaSeekerKind.Arh,
                    MinRange = 1500f,
                    MaxRange = 45000f,
                    MaxSpeed = 1200f,
                    BoresightDeg = 30f,
                    TargetMaxSpeed = 700f,
                    MinIr = 0f,
                    Ammo = 4,
                    Ready = true,
                },
            };

            // Fast non-Piledriver missile (> TargetMaxSpeed): rejected by both stations.
            var fastMissileInp = new WeaponSelectionInput
            {
                Range = 10000f,
                Closure = 1200f,
                Ata = 5f,
                TargetIsMissile = true,
                TargetIsPiledriver = false,
                TargetSpeed = 1100f,
                TargetHasIr = true,
                OwnTrack = true,
                FactionTrack = true,
                Skill = 3f,
            };
            Assert.False(WeaponChoice.Pick(specs, specs.Length, in fastMissileInp).Found);

            // Fast Piledriver during reentry (TargetHasIr = false): ARH station selected despite TargetSpeed > TargetMaxSpeed.
            var piledriverReentryInp = fastMissileInp;
            piledriverReentryInp.TargetIsPiledriver = true;
            piledriverReentryInp.TargetSpeed = 1350f;
            piledriverReentryInp.TargetHasIr = false;
            WeaponPick reentryPick = WeaponChoice.Pick(specs, specs.Length, in piledriverReentryInp);
            Assert.True(reentryPick.Found);
            Assert.Equal(1, reentryPick.SpecIndex);

            // Fast Piledriver during boost (TargetHasIr = true): IR or ARH valid.
            var piledriverBoostInp = piledriverReentryInp;
            piledriverBoostInp.Range = 6000f;
            piledriverBoostInp.TargetHasIr = true;
            Assert.True(WeaponChoice.Pick(specs, specs.Length, in piledriverBoostInp).Found);
        }

        [Fact]
        public void MissileIntercept_SkillAndClosingGates_WorkAsExpected()
        {
            var basePos = new XZ(0, 0);
            var incomingPos = new XZ(60000, 0);
            var closingVel = new Vec3(-700f, -200f, 0f);
            var recedingVel = new Vec3(700f, 200f, 0f);

            Assert.True(MissileIntercept.IsThreateningPoint(incomingPos, closingVel, basePos, 120000f));
            Assert.False(MissileIntercept.IsThreateningPoint(incomingPos, recedingVel, basePos, 120000f));

            // Skill 1.0 (Good) is below Strong/Ace (2.0); skill 2.0 (Strong/Ace) passes.
            Assert.False(MissileIntercept.CanCapSelfIntercept(0.9f, MissileIntercept.DefaultMinSkill, 25000f, 45000f, true, 0));
            Assert.True(MissileIntercept.CanCapSelfIntercept(1.0f, MissileIntercept.DefaultMinSkill, 25000f, 45000f, true, 0)); // the game's normal skill
            Assert.True(MissileIntercept.CanCapSelfIntercept(2.0f, MissileIntercept.DefaultMinSkill, 25000f, 45000f, true, 0));
            Assert.True(MissileIntercept.CanCapSelfIntercept(2.0f, MissileIntercept.DefaultMinSkill, 25000f, 45000f, true, 1));
            Assert.False(MissileIntercept.CanCapSelfIntercept(2.0f, MissileIntercept.DefaultMinSkill, 25000f, 45000f, true, 2)); // anti-overkill cap
            Assert.False(MissileIntercept.CanCapSelfIntercept(2.0f, MissileIntercept.DefaultMinSkill, 50000f, 45000f, true, 0)); // out of CAP range
        }

        [Fact]
        public void MissileIntercept_ShotPk_RewardsInRangeHighClosureShots()
        {
            float pkGood = MissileIntercept.ShotPk(range: 18000f, rdyn: 40000f, minRange: 2000f, offBoresightDeg: 8f, boresightLimitDeg: 30f, closure: 600f);
            float pkOutOfRange = MissileIntercept.ShotPk(range: 50000f, rdyn: 40000f, minRange: 2000f, offBoresightDeg: 5f, boresightLimitDeg: 30f, closure: 600f);
            float pkOffBore = MissileIntercept.ShotPk(range: 18000f, rdyn: 40000f, minRange: 2000f, offBoresightDeg: 40f, boresightLimitDeg: 30f, closure: 600f);

            Assert.True(pkGood > 0.70f);
            Assert.Equal(0f, pkOutOfRange);
            Assert.Equal(0f, pkOffBore);
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(4, 1)]
        [InlineData(5, 2)]
        [InlineData(34, 4)]
        public void InterceptorsFollowTheSizeOfTheSalvo(int missiles, int expected)
        {
            Assert.Equal(expected, MissileIntercept.InterceptorsFor(missiles));
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Intercept, CheckVerdict.Accept, 0, false, 0, 0, needs, false, interceptCount: expected);
            Assert.Single(needs);
            Assert.Equal(expected, needs[0].Count);
            Assert.Equal(1, needs[0].MinCount); // one is enough to start
        }

        [Fact]
        public void SalvoAimIsTheDefendedPointOnItsCourse()
        {
            var points = new List<XZ> { new XZ(20000, 25000), new XZ(0, 2000), new XZ(150000, 0) };
            Assert.True(MissileIntercept.AimPoint(new XZ(100000, 0), new Vec3(-900f, -100f, 0f), points, 120000f, true, out XZ aim));
            Assert.Equal(2000, aim.Z); // not the nearer one off the course, not the one behind
            Assert.False(MissileIntercept.AimPoint(new XZ(100000, 0), new Vec3(900f, -100f, 0f), new List<XZ> { new XZ(0, 0) }, 120000f, true, out _));

            XZ station = MissileIntercept.StationPoint(new XZ(0, 0), new XZ(100000, 0));
            Assert.Equal(10000, station.X, 0);
            Assert.Equal(4000, MissileIntercept.StationPoint(new XZ(0, 0), new XZ(8000, 0)).X, 0);
        }

        [Fact]
        public void AClimbingPiledriverIsAThreatAlready()
        {
            var pos = new XZ(100000, 0);
            var up = new Vec3(-20f, 600f, 0f);
            var home = new XZ(0, 0);
            Assert.False(MissileIntercept.IsThreateningPoint(pos, up, home, 120000f));
            Assert.True(MissileIntercept.Threatens(pos, up, home, 120000f, isPiledriver: true));
            Assert.False(MissileIntercept.Threatens(pos, up, home, 120000f, isPiledriver: false));
            Assert.False(MissileIntercept.Threatens(pos, up, home, 80000f, isPiledriver: true));
            Assert.InRange(MissileIntercept.TtiSeconds(pos, up, home, true), 100f, 150f);
        }

        [Fact]
        public void EveryInterceptorGetsItsOwnMissile()
        {
            var salvo = new List<uint> { 1, 2, 3 };
            Assert.Equal(2u, MissileIntercept.PickMissile(2, salvo, new List<uint> { 1 })); // keeps its own
            Assert.Equal(2u, MissileIntercept.PickMissile(1, salvo, new List<uint> { 1 })); // somebody else has it
            Assert.Equal(3u, MissileIntercept.PickMissile(9, salvo, new List<uint> { 1, 2 })); // its own was destroyed
            Assert.Equal(1u, MissileIntercept.PickMissile(9, new List<uint> { 1 }, new List<uint> { 1 })); // more fighters than missiles
            Assert.Equal(9u, MissileIntercept.PickMissile(9, new List<uint>(), new List<uint>()));
        }

        [Fact]
        public void ClusteredSalvoCarriesItsMissilesAndAim()
        {
            var contacts = new List<TbmSalvoInput>
            {
                new TbmSalvoInput { Id = 5, Pos = new XZ(1000, 0), IsStrategic = true, MinTti = 90f, Aim = new XZ(7, 7) },
                new TbmSalvoInput { Id = 6, Pos = new XZ(2000, 0), IsStrategic = true, MinTti = 60f, Aim = new XZ(8, 8) },
            };
            var salvos = new List<TbmSalvo>();
            MissileIntercept.ClusterSalvos(contacts, 15000f, 2, salvos);
            Assert.Single(salvos);
            Assert.Equal(new uint[] { 6, 5 }, salvos[0].Ids);
            Assert.Equal(8, salvos[0].Aim.X);
        }

        [Fact]
        public void AnInterceptorWaitsForAMissileOutOfReach()
        {
            Assert.True(MissileIntercept.InReach(40000f, 32000f, held: false));
            Assert.False(MissileIntercept.InReach(45000f, 32000f, held: false));
            Assert.True(MissileIntercept.InReach(45000f, 32000f, held: true));
            Assert.False(MissileIntercept.InReach(1000f, 0f, held: true)); // no missiles left
        }

        [Fact]
        public void AStrikerShootsAtAPiledriverOnlyInPassing()
        {
            Assert.True(MissileIntercept.MayShootInPassing(20000f, 1500f, 28000f, 30f, 25000f, float.PositiveInfinity, 0));
            Assert.False(MissileIntercept.MayShootInPassing(30000f, 1500f, 28000f, 30f, 25000f, float.PositiveInfinity, 0)); // out of range
            Assert.False(MissileIntercept.MayShootInPassing(20000f, 1500f, 28000f, 50f, 25000f, float.PositiveInfinity, 0)); // it would have to turn
            Assert.False(MissileIntercept.MayShootInPassing(20000f, 1500f, 28000f, 30f, 45000f, float.PositiveInfinity, 0)); // another airbase
            Assert.False(MissileIntercept.MayShootInPassing(20000f, 1500f, 28000f, 30f, 25000f, 12000f, 0)); // on its attack run
            Assert.False(MissileIntercept.MayShootInPassing(20000f, 1500f, 28000f, 30f, 25000f, 60000f, 2)); // two missiles are on the way
        }
    }
}
