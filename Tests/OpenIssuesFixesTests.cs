using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Element;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    [Collection("Grouping")] // not in parallel with ElementTests: shared static scratch lists
    public sealed class OpenIssuesFixesTests
    {
        [Fact]
        public void M4_LowAltPolicy_SlowTurbopropAndWideBodyStayAbove50m()
        {
            float slowCricket = LowAltPolicy.TargetRadarAlt(
                speed: 45f, gLimit: 6f, minAlt: 35f, maxRadius: 7f,
                isHelo: false, isAwacsOrSoj: false, hasGlideBomb: false, popUp: false);
            Assert.True(slowCricket >= 95f, $"Expected near-stall turboprop alt >= 95 m, got {slowCricket}");

            float medusaSead = LowAltPolicy.TargetRadarAlt(
                speed: 170f, gLimit: 5f, minAlt: 40f, maxRadius: 15f,
                isHelo: false, isAwacsOrSoj: false, hasGlideBomb: false, popUp: false);
            Assert.True(medusaSead >= 100f, $"Expected wide-body SEAD alt >= 100 m, got {medusaSead}");
        }

        [Fact]
        public void M5_ReassignPolicy_RespectsAssignedAtDwellEvenWhenNeverPreemptedBefore()
        {
            var inp = new ReassignCheckInput
            {
                CurrentRole = MissionType.Strike,
                CurrentIsStanding = false,
                CurrentPriority = 100f,
                NewPriority = 300f,
                NewIsStanding = false,
                Now = 105.0,
                LastReassignedAt = double.NegativeInfinity,
                AssignedAt = 100.0,
                DwellSeconds = 25f,
                PriorityRatio = 1.35f,
            };
            Assert.False(ReassignPolicy.CanPreempt(in inp));

            inp.Now = 130.0;
            Assert.True(ReassignPolicy.CanPreempt(in inp));
        }

        [Fact]
        public void M8_Grouping_DirectorRoleKeyOffsetDoesNotCollideWithUnassignedStriker()
        {
            var candidates = new List<ElementCandidate>
            {
                // Unassigned striker (RoleKey = 1) vs Director Strike package member (RoleKey = 100 + Strike = 101).
                new ElementCandidate { Id = 1, Faction = "B", PackageId = 0, RoleKey = 1, HasAa = true, MaxSpeed = 250f, X = 0, Z = 0 },
                new ElementCandidate { Id = 2, Faction = "B", PackageId = 7, RoleKey = 100 + (int)MissionType.Strike, HasAa = true, MaxSpeed = 250f, X = 1000, Z = 0 },
                new ElementCandidate { Id = 3, Faction = "B", PackageId = 7, RoleKey = 100 + (int)MissionType.Strike, HasAa = true, MaxSpeed = 250f, X = 1500, Z = 0 },
            };
            var pairs = new List<PairResult>();
            Grouping.Form(candidates, PairingMode.Auto, 8000f, 12000f, 120f, pairs);
            Assert.Single(pairs);
            Assert.True(pairs[0].ByPackage);
            Assert.Contains(pairs[0].Lead, new uint[] { 2, 3 });
            Assert.Contains(pairs[0].Wing, new uint[] { 2, 3 });
        }

        [Fact]
        public void M9_ShotPk_ShortEtaFlaringTargetRetainsFlareDefeatPenalty()
        {
            var ir = new AaWeaponSpec
            {
                Seeker = AaSeekerKind.Ir,
                MaxRange = 8000f,
                MinRange = 400f,
                MaxSpeed = 900f,
                Ammo = 2,
                Ready = true,
            };
            var clean = new ShotPkInput
            {
                Range = 1200f,
                Closure = 200f,
                Ata = 5f,
                HisAta = 120f,
                TargetSpeed = 180f,
                TargetCornerSpeed = 180f,
                TargetIrIntensity = 1.4f,
                EstFlares = 16,
                TargetFlaring = false,
            };
            var flaring = clean;
            flaring.TargetFlaring = true;

            float pkClean = ShotPk.Evaluate(in ir, 6000f, in clean).Pk;
            float pkFlaring = ShotPk.Evaluate(in ir, 6000f, in flaring).Pk;
            Assert.True(pkFlaring < pkClean * 0.65f, $"Expected short-ETA flaring Pk ({pkFlaring}) << clean ({pkClean})");
        }

        [Fact]
        public void A4_SortieChoice_CombatHeloSkipsFixedWingShortRangeFuelPenalty()
        {
            var fuelSpec = new FuelSpec { Capacity = 800f, MilBurn = 1f, MaxBurn = 1f, Cruise = 80f };
            var helo = new SortieOption
            {
                Type = 0,
                AirbasePos = new XZ(0, 0),
                Cap = new Capability { AgStores = 4, AgRange = 6000f },
                Kinematics = new AirframeKinematics { Known = true, IsHelo = true, MaxSpeed = 90f },
                Fuel = fuelSpec,
            };
            var demand = new SortieDemand { Role = MissionType.Strike, Target = new XZ(20000, 0) };
            float factor = SortieChoice.Factor(in helo, in demand, 20000.0, null, FuelTuning.Default);
            Assert.Equal(1f, factor);
        }

        [Fact]
        public void MunitionSpam_ClusterSalvos_GroupsTenAgm99sIntoOneSalvoAndPrioritizesStrategic()
        {
            var inputs = new System.Collections.Generic.List<TbmSalvoInput>();
            for (uint i = 1; i <= 10; i++)
            {
                inputs.Add(new TbmSalvoInput
                {
                    Id = 100 + i,
                    Pos = new XZ(10000 + i * 500, 0),
                    Vel = new Vec3(-250f, 0f, 0f),
                    IsStrategic = MissileIntercept.IsStrategicMissile("AGM-99", "AGM-99", isMissile: true, strategic: false, nuclear: false),
                    MinTti = 40f + i * 2f,
                });
            }
            var salvos = new System.Collections.Generic.List<TbmSalvo>();
            MissileIntercept.ClusterSalvos(inputs, MissileIntercept.DefaultSalvoRadiusMeters, MissileIntercept.DefaultMaxSalvoRequests, salvos);

            Assert.Single(salvos);
            Assert.Equal(10, salvos[0].Count);
            Assert.Equal(101u, salvos[0].LeadId);
            Assert.False(salvos[0].IsStrategic);

            // Add a distant strategic Piledriver + a second distant conventional salvo -> capped at 2, strategic first.
            inputs.Add(new TbmSalvoInput
            {
                Id = 500,
                Pos = new XZ(60000, 40000),
                Vel = new Vec3(-600f, -100f, 0f),
                IsStrategic = MissileIntercept.IsStrategicMissile("Piledriver", "TBM", isMissile: true, strategic: true, nuclear: false),
                MinTti = 110f,
            });
            inputs.Add(new TbmSalvoInput
            {
                Id = 600,
                Pos = new XZ(-40000, 30000),
                Vel = new Vec3(250f, 0f, 0f),
                IsStrategic = false,
                MinTti = 80f,
            });
            MissileIntercept.ClusterSalvos(inputs, MissileIntercept.DefaultSalvoRadiusMeters, 2, salvos);

            Assert.Equal(2, salvos.Count);
            Assert.Equal(500u, salvos[0].LeadId);
            Assert.True(salvos[0].IsStrategic);
            Assert.Equal(101u, salvos[1].LeadId);
        }

        [Fact]
        public void RequestQueue_UpsertMatchByTaskId_UpdatesTargetInPlaceWithoutChurn()
        {
            var q = new RequestQueue();
            MissionRequest first = q.Upsert(MissionType.Soj, 1001, "support:ew", new XZ(1000, 2000), 80f, RequestSource.Director, 10.0, out bool created1, matchByTaskId: true);
            Assert.True(created1);
            Assert.Equal(1001u, first.TargetId);

            q.BeginRefresh();
            MissionRequest second = q.Upsert(MissionType.Soj, 2002, "support:ew", new XZ(3000, 4000), 85f, RequestSource.Director, 20.0, out bool created2, matchByTaskId: true);
            Assert.False(created2);
            Assert.Same(first, second);
            Assert.Equal(2002u, second.TargetId);
            Assert.True(second.Seen);
            Assert.Equal(1, q.Count);
        }

        [Fact]
        public void Capability_SojFit_AcceptsLongRangeSamWithinStandoffReach()
        {
            var medusa = new Capability { Jammer = true, JamRange = 50000f, Radome = true, PointDefense = true };
            // 0.35 StratoLance R9 (50 km) must be accepted by a 50 km jamming pod (up to 1.25 * 50 km = 62.5 km).
            Assert.True(medusa.Fit(MissionType.Soj, 35000f) > 0f);
            Assert.True(medusa.Fit(MissionType.Soj, 50000f) > 0f);
            // Out-of-reach 70 km SAM is still rejected.
            Assert.Equal(0f, medusa.Fit(MissionType.Soj, 70000f));
        }
    }
}
