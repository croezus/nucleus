using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using Xunit;

namespace Nucleus.Tests
{
    public class SubClassLaserSeadTests
    {
        // --- 1. AircraftSubClassifier ---

        [Fact]
        public void SubClassifier_Distinguishes_Mercator_AwacsLaser_And_LogiLaser()
        {
            var kin = new AirframeKinematics { Known = true, MaxSpeed = 230f, IsSupportAirframe = true };
            var awacsLaserCap = new Capability { Radome = true, PointDefense = true };
            var logiLaserCap = new Capability { PointDefense = true };
            var logiPlainCap = default(Capability);

            Assert.Equal(AircraftSubClass.AwacsLaser,
                AircraftSubClassifier.Classify(false, false, in awacsLaserCap, in kin));
            Assert.Equal(AircraftSubClass.TransportLogiLaser,
                AircraftSubClassifier.Classify(false, true, in logiLaserCap, in kin));
            Assert.Equal(AircraftSubClass.TransportLogi,
                AircraftSubClassifier.Classify(false, true, in logiPlainCap, in kin));
            Assert.True(AircraftSubClassifier.IsAwacs(AircraftSubClass.AwacsLaser));
            Assert.True(AircraftSubClassifier.IsLogistics(AircraftSubClass.TransportLogiLaser));
            Assert.Equal("AWACS+LASER", AircraftSubClassifier.ShortTag(AircraftSubClass.AwacsLaser));
            Assert.Equal("LOGI+LASER", AircraftSubClassifier.ShortTag(AircraftSubClass.TransportLogiLaser));
        }

        [Fact]
        public void SubClassifier_Distinguishes_Medusa_Awacs_Soj_And_Sead()
        {
            var kin = new AirframeKinematics { Known = true, MaxSpeed = 260f, CleanRcs = 0.006f, IsSupportAirframe = true };
            var awacsCap = new Capability { Radome = true, Jammer = true };
            var sojCap = new Capability { Jammer = true, JamRange = 50000f };
            var seadCap = new Capability { ArmStores = 4, ArmRange = 60000f, Jammer = true };

            Assert.Equal(AircraftSubClass.Awacs,
                AircraftSubClassifier.Classify(false, false, in awacsCap, in kin, MissionType.Awacs));
            Assert.Equal(AircraftSubClass.EwSoj,
                AircraftSubClassifier.Classify(false, false, in sojCap, in kin, MissionType.Soj));
            Assert.Equal(AircraftSubClass.Sead,
                AircraftSubClassifier.Classify(false, false, in seadCap, in kin, MissionType.Sead));
        }

        [Fact]
        public void SubClassifier_Distinguishes_Tarantula_Gunship_And_Logi()
        {
            var kin = new AirframeKinematics { Known = true, IsHelo = true, MaxSpeed = 140f };
            var gunshipCap = new Capability { GunshipCannonRange = 18000f, AgStores = 8 };
            var logiCap = default(Capability);

            Assert.Equal(AircraftSubClass.HeloGunship,
                AircraftSubClassifier.Classify(true, false, in gunshipCap, in kin));
            Assert.Equal(AircraftSubClass.HeloLogi,
                AircraftSubClassifier.Classify(true, true, in logiCap, in kin));
        }

        // --- 2. Multi-Target Laser Queue, Ineffectiveness & High-Alt Aircraft ---

        [Fact]
        public void PickLaserTargets_Returns_Prioritized_Batch_And_Filters_Low_Effectiveness()
        {
            var cands = new List<LaserCandidate>
            {
                new LaserCandidate { Id = 10, Range = 6000f, OffNoseDeg = 10f, TargetingMe = false, Effectiveness = 0.8f },
                new LaserCandidate { Id = 20, Range = 4000f, OffNoseDeg = 5f, TargetingMe = true, Effectiveness = 0.9f },
                new LaserCandidate { Id = 30, Range = 2500f, OffNoseDeg = 12f, TargetingMe = true, Effectiveness = 0.95f },
                new LaserCandidate { Id = 40, Range = 9000f, OffNoseDeg = 0f, TargetingMe = false, Effectiveness = 0.05f }, // too weak
                new LaserCandidate { Id = 50, Range = 15000f, OffNoseDeg = 0f, IsNonMissile = true, Effectiveness = 0.7f, AltitudeMsl = 7500f },
            };
            var outIds = new uint[8];
            int n = AuxWeaponPlanner.PickLaserTargets(cands, 25000f, 30f, outIds, 8, minEffectiveness: 0.15f);

            Assert.Equal(4, n);
            Assert.Equal(30u, outIds[0]); // closest own missile
            Assert.Equal(20u, outIds[1]); // second own missile
            Assert.Equal(10u, outIds[2]); // allied missile
            Assert.Equal(50u, outIds[3]); // high-alt aircraft last
        }

        [Fact]
        public void LaserIneffective_And_HighAltAircraft_Rules()
        {
            Assert.False(AuxWeaponPlanner.IsLaserIneffective(false, 2.5f, 3.0f, 5.5f));
            Assert.True(AuxWeaponPlanner.IsLaserIneffective(false, 3.1f, 3.0f, 5.5f));
            Assert.False(AuxWeaponPlanner.IsLaserIneffective(true, 4.0f, 3.0f, 5.5f));
            Assert.True(AuxWeaponPlanner.IsLaserIneffective(true, 5.6f, 3.0f, 5.5f));

            // High-alt AWACS at 7500 m with good effectiveness is allowed for Mercator turret when enabled
            Assert.True(AuxWeaponPlanner.AllowHighAltAircraftLase(true, true, 7500f, 3500f, 0.45f, 0.15f));
            // Low-alt aircraft at 1200 m is rejected
            Assert.False(AuxWeaponPlanner.AllowHighAltAircraftLase(true, true, 1200f, 3500f, 0.45f, 0.15f));
            // Disabled toggle rejects all aircraft
            Assert.False(AuxWeaponPlanner.AllowHighAltAircraftLase(false, true, 7500f, 3500f, 0.45f, 0.15f));
            // Non-turret nose laser rejects high-alt aircraft
            Assert.False(AuxWeaponPlanner.AllowHighAltAircraftLase(true, false, 7500f, 3500f, 0.45f, 0.15f));
        }

        // --- 3. Medusa SEAD Loadout Rules (Always Jammer, Never Radome) ---

        [Fact]
        public void SeadLoadout_RejectsRadome_And_PrioritizesFirstJammerOverArm()
        {
            var carrier = new AirframeKinematics { Known = true, CleanRcs = 0.006f, IsSupportAirframe = true };
            var target = new TargetProfile { RadarSamCount = 1, MaxRadarSamRange = 35000f };
            var empty = default(Capability);

            var radomeCap = new Capability { Radome = true };
            var radomeFacts = default(WeaponFacts);
            Assert.Equal(0f, LoadoutEvaluator.ScoreMount(in radomeFacts, in radomeCap, MissionType.Sead, StrikeKind.General, in target, in carrier, in empty, LoadoutArchetype.Balanced));

            var jamCap = new Capability { Jammer = true, JamRange = 50000f };
            var armCap = new Capability { ArmStores = 2, ArmRange = 60000f };

            // First jammer beats ARM on SEAD
            float jamFirst = SortieChoice.MountScore(in jamCap, MissionType.Sead, StrikeKind.General, in empty);
            float armFirst = SortieChoice.MountScore(in armCap, MissionType.Sead, StrikeKind.General, in empty);
            Assert.True(jamFirst > armFirst, $"Expected first jammer ({jamFirst}) > ARM ({armFirst}) on SEAD");

            // Once jammer is mounted, ARM beats a second jammer
            float jamSecond = SortieChoice.MountScore(in jamCap, MissionType.Sead, StrikeKind.General, in jamCap);
            float armAfterJam = SortieChoice.MountScore(in armCap, MissionType.Sead, StrikeKind.General, in jamCap);
            Assert.True(armAfterJam > jamSecond, $"Expected ARM ({armAfterJam}) > second jammer ({jamSecond}) on SEAD");

            // Capability.Fit(Sead) prefers Jammer+ARM without radome over Radome+ARM or jammerless Medusa
            var medusaSeadGood = new Capability { ArmStores = 4, ArmRange = 60000f, Jammer = true, JamRange = 50000f };
            var medusaSeadRadome = new Capability { ArmStores = 4, ArmRange = 60000f, Jammer = true, Radome = true };
            var medusaSeadNoJam = new Capability { ArmStores = 4, ArmRange = 60000f };

            float fitGood = medusaSeadGood.Fit(MissionType.Sead, 35000f, StrikeKind.General, in target, in carrier);
            float fitRadome = medusaSeadRadome.Fit(MissionType.Sead, 35000f, StrikeKind.General, in target, in carrier);
            float fitNoJam = medusaSeadNoJam.Fit(MissionType.Sead, 35000f, StrikeKind.General, in target, in carrier);

            Assert.True(fitGood > fitRadome, $"Expected clean Jammer+ARM ({fitGood}) > Radome+ARM ({fitRadome})");
            Assert.True(fitGood > fitNoJam, $"Expected Jammer+ARM ({fitGood}) > jammerless Medusa ({fitNoJam})");
        }

        private static float SeadScore(WeaponFacts w, AirframeKinematics carrier, Capability current)
        {
            var target = new TargetProfile { RadarSamCount = 1, MaxRadarSamRange = 35000f };
            var cap = default(Capability);
            cap.Add(in w);
            return LoadoutEvaluator.ScoreMount(in w, in cap, MissionType.Sead, StrikeKind.General, in target, in carrier, in current,
                LoadoutArchetype.Balanced, preserveStealthBays: true, allowExternalSeadJammer: true);
        }

        [Fact]
        public void SeadLoadout_MedusaWithJammer_TakesExternalArads()
        {
            var medusa = new AirframeKinematics { Known = true, CleanRcs = 0.006f, IsSupportAirframe = true };
            var alkyon = new AirframeKinematics { Known = true, CleanRcs = 0.0025f };
            var single = new WeaponFacts { AntiRadar = 1f, HasMotor = true, MaxRange = 60000f, Rounds = 2, MountRcs = 0.04f };
            var twin = new WeaponFacts { AntiRadar = 1f, HasMotor = true, MaxRange = 60000f, Rounds = 4, MountRcs = 0.08f };
            var pod = new WeaponFacts { Jammer = true, MaxRange = 50000f, Rounds = 2, MountRcs = 0.05f };
            var scythe = new WeaponFacts { AntiAir = 1f, MaxRange = 35000f, Rounds = 2, MountRcs = 0.03f };
            var withPod = default(Capability);
            withPod.Add(in pod);

            // The pod already breaks the stealth of the Medusa, so the free pylons carry ARADs, the full rack first.
            Assert.True(SeadScore(single, medusa, withPod) > 0f);
            Assert.True(SeadScore(twin, medusa, withPod) > SeadScore(single, medusa, withPod));

            // Only ARADs: no second pod and no external A-A; nothing outside before the pod hangs.
            Assert.Equal(0f, SeadScore(pod, medusa, withPod));
            Assert.Equal(0f, SeadScore(scythe, medusa, withPod));
            Assert.Equal(0f, SeadScore(twin, medusa, default));

            // Combat stealth jets keep their pylons empty.
            Assert.Equal(0f, SeadScore(twin, alkyon, withPod));
        }

        // --- 4. Combined SOJ+SEAD Packages & SuppressionGate ---

        [Fact]
        public void PackagePlanner_Combines_Soj_With_Vortex_Sead_But_Skips_Extra_Soj_For_Medusa_Sead()
        {
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Sead, CheckVerdict.Accept, 1, false, 0, 1, needs, needSojForSead: true);
            Assert.Equal(2, needs.Count);
            Assert.Equal(MissionType.Sead, needs[0].Role);
            Assert.Equal(MissionType.Soj, needs[1].Role);

            // Case A: Vortex SEAD (no jammer) + Medusa SOJ -> both picked!
            var candsVortex = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 1, Pos = new XZ(0, 0), Speed = 350f, Cap = new Capability { ArmStores = 2, ArmRange = 60000f } },
                new PlanCandidate { Id = 2, Pos = new XZ(1000, 0), Speed = 250f, Cap = new Capability { Jammer = true, JamRange = 50000f } },
            };
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();
            Assert.True(PackagePlanner.Fill(needs, candsVortex, new XZ(40000, 0), 30000f, 50000f, picks, unfilled));
            Assert.Equal(2, picks.Count);
            Assert.True(PackagePlanner.Has(picks, MissionType.Sead));
            Assert.True(PackagePlanner.Has(picks, MissionType.Soj));

            // Case B: Medusa SEAD+Jammer (self-sufficient) + another Medusa SOJ -> skips extra SOJ!
            var candsMedusa = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 10, Pos = new XZ(0, 0), Speed = 260f, Cap = new Capability { ArmStores = 4, ArmRange = 60000f, Jammer = true, JamRange = 50000f } },
                new PlanCandidate { Id = 20, Pos = new XZ(1000, 0), Speed = 250f, Cap = new Capability { Jammer = true, JamRange = 50000f } },
            };
            Assert.True(PackagePlanner.Fill(needs, candsMedusa, new XZ(40000, 0), 30000f, 50000f, picks, unfilled));
            Assert.Single(picks);
            Assert.Equal(10u, picks[0].Id);
        }

        [Fact]
        public void PackagePlanner_SeadPair_IsOptional_And_Takes_A_Free_Jammer()
        {
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Sead, CheckVerdict.Accept, 1, false, 0, 1, needs, needSojForSead: true, seadPair: true);
            Assert.Equal(2, needs[0].Count);
            Assert.Equal(1, needs[0].MinCount);

            var arm = new Capability { ArmStores = 2, ArmRange = 60000f };
            var armAndJammer = new Capability { ArmStores = 4, ArmRange = 60000f, Jammer = true, JamRange = 50000f };
            var jammer = new Capability { Jammer = true, JamRange = 50000f };
            var cands = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 1, Pos = new XZ(0, 0), Speed = 260f, Cap = armAndJammer },
                new PlanCandidate { Id = 2, Pos = new XZ(500, 0), Speed = 350f, Cap = arm },
                new PlanCandidate { Id = 3, Pos = new XZ(1000, 0), Speed = 250f, Cap = jammer },
            };
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();
            Assert.True(PackagePlanner.Fill(needs, cands, new XZ(40000, 0), 30000f, 50000f, picks, unfilled));
            Assert.Equal(3, picks.Count);
            Assert.Equal(MissionType.Soj, picks[2].Role);

            // One aircraft is enough, and what is missing asks for no spawn (MinCount 0).
            cands.RemoveRange(1, 2);
            Assert.True(PackagePlanner.Fill(needs, cands, new XZ(40000, 0), 30000f, 50000f, picks, unfilled));
            Assert.Single(picks);
            Assert.All(unfilled, u => Assert.Equal(0, u.MinCount));

            PackagePlanner.Needs(MissionType.Strike, CheckVerdict.NeedSead, 1, false, 0, 1, needs, needSojForSead: false, seadPair: true);
            Assert.Equal(2, needs[0].Count);
            // An undefended or short-range site needs no pair.
            PackagePlanner.Needs(MissionType.Sead, CheckVerdict.Accept, 1, false, 0, 1, needs, needSojForSead: false, seadPair: true);
            Assert.Equal(1, needs[0].Count);
        }

        [Fact]
        public void PackagePlanner_Never_Takes_A_Second_Soj_Jammer()
        {
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Strike, CheckVerdict.NeedSead, 1, false, 0, 1, needs, needSojForSead: false, seadPair: true);
            var jammer = new Capability { Jammer = true, JamRange = 50000f };
            var cands = new List<PlanCandidate>
            {
                new PlanCandidate { Id = 1, Pos = new XZ(0, 0), Speed = 250f, Cap = jammer },
                new PlanCandidate { Id = 2, Pos = new XZ(500, 0), Speed = 250f, Cap = jammer },
                new PlanCandidate { Id = 3, Pos = new XZ(1000, 0), Speed = 250f, Cap = jammer },
                new PlanCandidate { Id = 4, Pos = new XZ(0, 500), Speed = 300f, Cap = new Capability { AgStores = 4, AgRange = 40000f } },
            };
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();
            Assert.True(PackagePlanner.Fill(needs, cands, new XZ(40000, 0), 30000f, 50000f, picks, unfilled));
            Assert.Equal(2, picks.Count);
            Assert.Single(picks, p => p.Role == MissionType.Soj);
            Assert.Single(picks, p => p.Role == MissionType.Strike);
            Assert.All(unfilled, u => Assert.Equal(0, u.MinCount)); // no spawn for the empty SEAD slot

            // A real shooter still joins the one jammer.
            cands.Add(new PlanCandidate { Id = 5, Pos = new XZ(0, 1000), Speed = 350f, Cap = new Capability { ArmStores = 2, ArmRange = 60000f } });
            Assert.True(PackagePlanner.Fill(needs, cands, new XZ(40000, 0), 30000f, 50000f, picks, unfilled));
            Assert.Single(picks, p => p.Role == MissionType.Soj);
            Assert.Single(picks, p => p.Role == MissionType.Sead);
        }

        [Fact]
        public void SuppressionGate_Holds_Arad_And_LongRangeAgm_Until_Jammed_Or_FailOpen()
        {
            var aradUnjammed = new SuppressionGateInput
            {
                IsArad = true,
                WeaponMaxRange = 60000f,
                CoveringRadarSams = 1,
                CoveringSamJammed = false,
                EwAssetAvailable = true,
                RiskHere = 0.1f,
                Alr = 0.42f,
                HoldElapsedSeconds = 5f,
                MaxHoldSeconds = 25f,
            };
            Assert.True(SuppressionGate.ShouldHoldForJam(in aradUnjammed));

            // Once jammed -> allow fire
            var aradJammed = aradUnjammed;
            aradJammed.CoveringSamJammed = true;
            Assert.False(SuppressionGate.ShouldHoldForJam(in aradJammed));

            // No EW asset available -> fail open
            var noEw = aradUnjammed;
            noEw.EwAssetAvailable = false;
            Assert.False(SuppressionGate.ShouldHoldForJam(in noEw));

            // Shooter in immediate danger (RiskHere > Alr) -> do not hold
            var inDanger = aradUnjammed;
            inDanger.RiskHere = 0.65f;
            Assert.False(SuppressionGate.ShouldHoldForJam(in inDanger));

            // Hold timeout elapsed -> fail open
            var timedOut = aradUnjammed;
            timedOut.HoldElapsedSeconds = 26f;
            Assert.False(SuppressionGate.ShouldHoldForJam(in timedOut));

            // Long-range AGM (>= 20 km) is gated; short-range gravity bomb is not
            var longAgm = aradUnjammed;
            longAgm.IsArad = false;
            longAgm.WeaponMaxRange = 35000f;
            Assert.True(SuppressionGate.ShouldHoldForJam(in longAgm));

            var gravBomb = longAgm;
            gravBomb.IsGravityBomb = true;
            Assert.False(SuppressionGate.ShouldHoldForJam(in gravBomb));
        }

        /// <summary>Tracker #52: a held heavy SEAD aircraft flew from 48 to 36 km while it waited for jamming.</summary>
        [Theory]
        [InlineData(55000f, 51000f, true)]
        [InlineData(48000f, 51000f, false)]
        [InlineData(48000f, 0f, true)]
        public void SuppressionGate_DoesNotHold_InsideTheLaunchDistance(float range, float noHoldInside, bool holds)
        {
            var inp = new SuppressionGateInput
            {
                IsArad = true,
                WeaponMaxRange = 60000f,
                CoveringRadarSams = 1,
                EwAssetAvailable = true,
                RiskHere = 0.1f,
                Alr = 0.6f,
                HoldElapsedSeconds = 2f,
                MaxHoldSeconds = 25f,
                Range = range,
                NoHoldInside = noHoldInside,
            };
            Assert.Equal(holds, SuppressionGate.ShouldHoldForJam(in inp));
        }

        /// <summary>One frame of the fire path: the suppression gate, then the small-salvo guard, on the shared timer (N-01).</summary>
        private static bool HeldByEitherRule(JamHoldTimer timer, uint target, float now, bool ewAvailable)
        {
            if (ewAvailable)
            {
                var inp = new SuppressionGateInput
                {
                    IsOverHorizon = true,
                    WeaponMaxRange = 60000f,
                    CoveringRadarSams = 1,
                    EwAssetAvailable = true,
                    RiskHere = 0.1f,
                    Alr = 0.42f,
                    HoldElapsedSeconds = timer.Elapsed(target, now),
                    MaxHoldSeconds = 25f,
                };
                if (SuppressionGate.ShouldHoldForJam(in inp))
                {
                    timer.Start(target, now);
                    return true;
                }
            }
            return timer.ShouldHold(target, now, 25f);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void JamHold_Expires_Once_For_Both_Rules(bool ewAvailable)
        {
            var timer = new JamHoldTimer();
            for (float t = 100f; t < 125f; t += 0.5f)
            {
                Assert.True(HeldByEitherRule(timer, 7, t, ewAvailable));
            }
            for (float t = 125f; t < 300f; t += 0.5f)
            {
                Assert.False(HeldByEitherRule(timer, 7, t, ewAvailable));
            }
        }

        [Fact]
        public void JamHold_Survives_A_Switch_To_Another_Target_And_Back()
        {
            var timer = new JamHoldTimer();
            Assert.True(timer.ShouldHold(1, 0f, 25f));
            Assert.True(timer.ShouldHold(2, 15f, 25f));
            Assert.Equal(20f, timer.Elapsed(1, 20f));
            Assert.False(timer.ShouldHold(1, 25f, 25f));
            Assert.True(timer.ShouldHold(2, 30f, 25f));
        }

        [Fact]
        public void JamHold_Starts_Again_Only_After_The_Target_Was_Left_Alone()
        {
            var timer = new JamHoldTimer();
            Assert.True(timer.ShouldHold(1, 0f, 25f));
            Assert.False(timer.ShouldHold(1, 30f, 25f));
            Assert.False(timer.ShouldHold(1, 30f + JamHoldTimer.ForgetSeconds, 25f));
            Assert.True(timer.ShouldHold(1, 31f + 2f * JamHoldTimer.ForgetSeconds, 25f));
        }

        [Fact]
        public void JamHold_Drops_The_Target_Asked_About_Longest_Ago()
        {
            var timer = new JamHoldTimer();
            for (uint id = 1; id <= JamHoldTimer.Slots; id++)
            {
                timer.Start(id, id);
            }
            timer.Elapsed(1, 10f);
            timer.Start(99, 11f);
            Assert.Equal(11f, timer.Elapsed(1, 12f));
            Assert.Equal(0f, timer.Elapsed(2, 12f));
            Assert.Equal(1f, timer.Elapsed(99, 12f));
            Assert.False(timer.ShouldHold(0, 12f, 25f));
        }
    }
}
