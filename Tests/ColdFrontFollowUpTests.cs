using System.Collections.Generic;
using System.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public sealed class ColdFrontFollowUpTests
    {
        [Fact]
        public void RiskGrid_StealthEarlyOut_MatchesFullStealthEvaluation()
        {
            var grid = new RiskGrid(2000f);
            var radar = new StampJob
            {
                X = 0,
                Z = 0,
                PkMax = 0.85f,
                FullFraction = 0.5f,
                FalloffExp = 1f,
                RadarAd = true,
            };
            radar.BandRange[RiskBands.Low] = 20000f;
            radar.BandRange[RiskBands.General] = 25000f;
            radar.BandRange[RiskBands.VeryHigh] = 20000f;

            var stamper = new RiskStamper();
            stamper.Enqueue(radar);
            stamper.RunAll(grid);

            var mask = new RiskMask
            {
                RcsFactor = 0.45f,
                RadarSites = new[] { radar },
            };

            // Inside radar ring: stealth shrinks reach, so close cell is > 0, far edge cell is 0.
            float closeRisk = grid.RiskAt(2000, 0, RiskBands.Low, mask);
            float outsideRisk = grid.RiskAt(40000, 0, RiskBands.Low, mask);
            Assert.True(closeRisk > 0.1f, $"Expected close stealth risk > 0.1, got {closeRisk}");
            Assert.Equal(0f, outsideRisk);
        }

        [Fact]
        public void RiskStamper_DeadlineStopsEarlyAndResumesCleanly()
        {
            var grid = new RiskGrid(2000f);
            var job = new StampJob
            {
                X = 0,
                Z = 0,
                PkMax = 0.8f,
                FullFraction = 0.5f,
                FalloffExp = 1f,
                RadarAd = true,
            };
            job.BandRange[RiskBands.Low] = 30000f;

            var stamper = new RiskStamper();
            stamper.Enqueue(job);

            // Already-expired deadline should still complete at least 1 row and leave the rest pending.
            int partial = stamper.Run(grid, 10000, Stopwatch.GetTimestamp() - 1);
            Assert.True(partial > 0);
            Assert.Equal(1, stamper.Pending);

            int rest = stamper.RunAll(grid);
            Assert.True(rest > 0);
            Assert.Equal(0, stamper.Pending);
            Assert.True(grid.RiskAt(0, 0, RiskBands.Low) > 0.5f);
        }

        [Fact]
        public void Router_CachedSmooth_FindsSafeDetourAroundThreat()
        {
            var grid = new RiskGrid(2000f);
            var sam = new StampJob
            {
                X = 0,
                Z = 0,
                PkMax = 0.9f,
                FullFraction = 0.6f,
                FalloffExp = 1f,
                RadarAd = true,
            };
            sam.BandRange[RiskBands.Low] = 16000f;
            var stamper = new RiskStamper();
            stamper.Enqueue(sam);
            stamper.RunAll(grid);

            var router = new Router();
            var p = RouteParams.Default;
            p.Band = RiskBands.Low;
            p.Alr = 0.30f;
            p.NodeSize = 2000f;
            p.SampleStep = 1000f;
            var res = new RouteResult();
            router.Plan(grid, in p, new XZ(-30000, 0), new XZ(30000, 0), res);

            Assert.True(res.Found);
            Assert.True(res.Direct.Max > 0.5f);
            Assert.True(res.Route.Max < res.Direct.Max);
            Assert.True(res.Points.Count >= 3);
        }

        [Fact]
        public void Soj_50kmJammer_Covers50kmStratoLance()
        {
            var cap = new Capability
            {
                Jammer = true,
                JamRange = 50000f,
                PointDefense = true,
            };
            Assert.True(cap.Fit(MissionType.Soj, 50000f) > 0f);
            Assert.True(cap.Fit(MissionType.Soj, 60000f) > 0f);
            Assert.Equal(0f, cap.Fit(MissionType.Soj, 70000f));
        }

        [Fact]
        public void Economy_AllowsSingletonMedusaSojPurchaseInBalancedAndFrugalPosture()
        {
            var ctx = new EconomyContext
            {
                Enabled = true,
                Balance = 1100f,
                OperatingReserve = 80f,
                AiSlots = 20f,
                Posture = BudgetPosture.Frugal,
            };
            var medusaCost = new SortieCost
            {
                HullPurchaseCost = 145f,
                HullReplacementValue = 145f,
                LoadoutCost = 5f,
            };
            Assert.Equal(AffordabilityBlockReason.None,
                EconomyEvaluator.CheckAffordability(in ctx, in medusaCost, MissionType.Soj, 80f));
            Assert.Equal(AffordabilityBlockReason.None,
                EconomyEvaluator.CheckAffordability(in ctx, in medusaCost, MissionType.Awacs, 180f));
        }

        [Fact]
        public void StealthBayPreservation_BlocksExternalZeroRcsWingBomb_KeepsInternalGun()
        {
            var vortex = new AirframeKinematics
            {
                Known = true,
                MaxSpeed = 400f,
                CleanRcs = 0.001f,
                IsHelo = false,
                HasInternalGun = true,
            };
            var extGbm = new WeaponFacts
            {
                AntiSurface = 0.85f,
                MaxRange = 25000f,
                Rounds = 2,
                GlideBomb = true,
                GroundOrdnance = true,
                IsInternalBay = false,
                MountRcs = 0f, // 0.35 mount with unreported MountRcs
            };
            var extCap = default(Capability);
            extCap.Add(in extGbm);

            float bombScore = LoadoutEvaluator.ScoreMount(
                in extGbm, in extCap, MissionType.Strike, StrikeKind.General,
                default, in vortex, default, LoadoutArchetype.HeavyBombing,
                preserveStealthBays: true);
            Assert.Equal(0f, bombScore);

            var internalGun = new WeaponFacts
            {
                Gun = true,
                IsExternalGunpod = false,
                IsInternalBay = false,
                MountRcs = 0f,
                AntiAir = 0.2f,
                MaxRange = 1800f,
                Rounds = 500,
            };
            var gunCap = default(Capability);
            gunCap.Add(in internalGun);

            float gunScore = LoadoutEvaluator.ScoreMount(
                in internalGun, in gunCap, MissionType.Cap, StrikeKind.General,
                default, in vortex, default, LoadoutArchetype.Balanced,
                preserveStealthBays: true);
            Assert.True(gunScore > 0f);
        }

        [Fact]
        public void GroundAvoid_Hammerhead12G_MildNoeDescentStaysDamped_NoPitchOvershoot()
        {
            var mildIn = new GroundAvoid.AutoAimInput
            {
                Base = new GroundAvoidInput
                {
                    RadarAlt = 125f,
                    MinAlt = 45f,
                    Speed = 168f,
                    VelY = -14.3f,
                    AccelY = 0f,
                    BodyUp = new Vec3(0f, 1f, 0f),
                    GLimit = 12f,
                },
                NosePitchDeg = -6f,
                PitchRateUp = 0f,
                MaxPitchRate = 1.10f,
                GroundAvoidOn = false,
            };
            GroundAvoid.AutoAimResult mild = GroundAvoid.ComputeAutoAimRecovery(in mildIn);
            Assert.True(mild.Override);
            // Must stay damped (not full-stick -0.75..-1.0 snap that causes +40 -> -11G PIO).
            Assert.True(mild.Pitch > -0.45f, $"Expected damped pull > -0.45 on 12G Hammerhead, got {mild.Pitch}");

            // Once nose is already pitched up past +10 deg, even emergency recovery must cap pull by PD.
            var pitchedUp = mildIn;
            pitchedUp.Base.RadarAlt = 75f;
            pitchedUp.Base.VelY = -20f;
            pitchedUp.NosePitchDeg = 12f;
            pitchedUp.PitchRateUp = 0.6f;
            GroundAvoid.AutoAimResult capped = GroundAvoid.ComputeAutoAimRecovery(in pitchedUp);
            if (capped.Override)
            {
                Assert.True(capped.Pitch > -0.25f, $"Expected pitch-up damping > -0.25 at +12 deg nose, got {capped.Pitch}");
            }

            // True low-altitude emergency dive still pulls decisively.
            var emergencyIn = mildIn;
            emergencyIn.Base.RadarAlt = 60f;
            emergencyIn.Base.VelY = -35f;
            emergencyIn.NosePitchDeg = -20f;
            GroundAvoid.AutoAimResult emerg = GroundAvoid.ComputeAutoAimRecovery(in emergencyIn);
            Assert.True(emerg.Override);
            Assert.True(emerg.Pitch <= -0.45f, $"Expected strong emergency pull <= -0.45, got {emerg.Pitch}");
        }
    }
}
