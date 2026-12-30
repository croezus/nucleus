using System.Collections.Generic;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Xunit;

namespace Nucleus.Tests
{
    public class RiskMaskTests
    {
        private static StampJob Sam(double x, double z, float range, float pk = 0.5f)
        {
            var j = new StampJob { X = x, Z = z, PkMax = pk, FullFraction = 0.6f };
            for (int b = 0; b < RiskBands.Count; b++)
            {
                j.BandRange[b] = range;
            }
            return j;
        }

        [Fact]
        public void Mask_RemovesExactlyOneThreat()
        {
            StampJob radar = Sam(0, 0, 15000f, 0.5f);
            StampJob ir = Sam(4000, 0, 10000f, 0.35f);
            var both = new RiskGrid(2000f);
            var s = new RiskStamper();
            s.Enqueue(radar);
            s.Enqueue(ir);
            s.RunAll(both);
            var onlyIr = new RiskGrid(2000f);
            var s2 = new RiskStamper();
            s2.Enqueue(Sam(4000, 0, 10000f, 0.35f));
            s2.RunAll(onlyIr);

            var mask = new RiskMask();
            mask.Add(radar);
            for (double x = -20000; x <= 20000; x += 1500)
            {
                for (double z = -20000; z <= 20000; z += 1500)
                {
                    Assert.Equal(onlyIr.RiskAt(x, z, 1), both.RiskAt(x, z, 1, mask), 3);
                }
            }
            Assert.True(both.RiskAt(0, 0, 1) > both.RiskAt(0, 0, 1, mask));
        }

        [Fact]
        public void Mask_NullOrEmpty_IsTheGrid()
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            s.Enqueue(Sam(0, 0, 15000f));
            s.RunAll(g);
            Assert.Equal(g.RiskAt(1000, 1000, 1), g.RiskAt(1000, 1000, 1, null));
            Assert.Equal(g.RiskAt(1000, 1000, 1), g.RiskAt(1000, 1000, 1, new RiskMask()));
        }

        [Fact]
        public void Mask_IgnoreAir_LeavesOnlyAirDefence()
        {
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            s.Enqueue(Sam(0, 0, 15000f, 0.5f));
            s.RunAll(g);
            float adOnly = g.RiskAt(30000, 0, 1);
            Assert.Equal(0f, adOnly, 3);
            g.AddAirNext(g.CellX(30000), g.CellZ(0), 1, 0.4f);
            g.AddAirNext(g.CellX(1000), g.CellZ(1000), 1, 0.4f);
            g.BlendAir(0f);
            Assert.True(g.RiskAt(30000, 0, 1) > 0.3f);
            var air = new RiskMask { IgnoreAir = true };
            Assert.Equal(0f, g.RiskAt(30000, 0, 1, air), 3);
            var noAir = new RiskGrid(2000f);
            var s2 = new RiskStamper();
            s2.Enqueue(Sam(0, 0, 15000f, 0.5f));
            s2.RunAll(noAir);
            Assert.Equal(noAir.RiskAt(1000, 1000, 1), g.RiskAt(1000, 1000, 1, air), 3);
        }

        [Fact]
        public void Mask_LetsTheRingAndRouteThrough()
        {
            StampJob sam = Sam(0, 0, 15000f, 0.5f);
            var g = new RiskGrid(2000f);
            var s = new RiskStamper();
            s.Enqueue(sam);
            s.RunAll(g);
            var mask = new RiskMask();
            mask.Add(sam);
            var target = new XZ(2000, 0);
            var self = new XZ(-60000, 0);
            Assert.True(AttackRisk.TooHot(g, target, self, 9000f, 0.9f, 1, 0.2f, 12, out _));
            Assert.False(AttackRisk.TooHot(g, target, self, 9000f, 0.9f, 1, 0.2f, 12, out float ring, mask));
            Assert.Equal(0f, ring, 3);
            Assert.Equal(0f, PathRisk.Along(g, self, target, 1, 1000f, mask).Max, 3);
        }
    }

    public class RequestCheckTests
    {
        private static CheckInput Input(float route, float ring, float routeS, float ringS, float alr, bool sead) => new CheckInput
        {
            RouteMax = route, RingRisk = ring, RouteMaxSuppressed = routeS, RingRiskSuppressed = ringS, Alr = alr, SuppressionAvailable = sead,
        };

        [Fact]
        public void UnderAlr_Accepts()
        {
            Assert.Equal(CheckVerdict.Accept, RequestCheck.Check(Input(0.1f, 0.2f, 0f, 0f, 0.2f, false), out float risk, out _, out _));
            Assert.Equal(0.2f, risk);
        }

        [Fact]
        public void Suppressible_NeedsSead_OrRejectsWithoutAircraft()
        {
            Assert.Equal(CheckVerdict.NeedSead, RequestCheck.Check(Input(0.1f, 0.79f, 0.05f, 0.1f, 0.2f, true), out _, out float res, out _));
            Assert.Equal(0.1f, res);
            Assert.Equal(CheckVerdict.Reject, RequestCheck.Check(Input(0.1f, 0.79f, 0.05f, 0.1f, 0.2f, false), out _, out _, out string why));
            Assert.Equal(RequestCheck.ReasonNoSuppression, why);
        }

        [Fact]
        public void IrSamLeft_Rejects()
        {
            // The residual (IR SAM, not suppressible) stays over the ALR.
            Assert.Equal(CheckVerdict.Reject, RequestCheck.Check(Input(0.1f, 0.79f, 0.1f, 0.35f, 0.2f, true), out _, out _, out string why));
            Assert.Equal(RequestCheck.ReasonUnsuppressible, why);
        }
    }

    public class CapabilityTests
    {
        private static WeaponFacts W(float aa, float ag, float arm, float range, int rounds, bool jammer = false) => new WeaponFacts
        {
            AntiAir = aa, AntiSurface = ag, AntiRadar = arm, MaxRange = range, Rounds = rounds, Jammer = jammer,
        };

        [Fact]
        public void Arad116_OutrangesRadarSam_ButNotIfShort()
        {
            var c = default(Capability);
            c.Add(W(0, 0, 1f, 60000f, 2));
            Assert.True(c.Fit(MissionType.Sead, 15000f) > 0f);
            Assert.True(c.Fit(MissionType.Sead, 50000f) > 0f); // R9
            Assert.Equal(0f, c.Fit(MissionType.Strike, 0f));
            var short45 = default(Capability);
            short45.Add(W(0, 0, 1f, 25000f, 1));
            Assert.Equal(0f, short45.Fit(MissionType.Sead, 50000f));
        }

        [Fact]
        public void Jammer_OrbitMustStayOutsideTheThreat()
        {
            var c = default(Capability);
            c.Add(W(0, 0, 0.3f, 50000f, 1, jammer: true));
            Assert.True(c.Fit(MissionType.Soj, 15000f) > 0f); // 25 km orbit vs 15 km SAM
            Assert.True(c.Fit(MissionType.Soj, 50000f) > 0f); // 50 km jammer covers 50 km R9 from 42-46 km standoff/NOE
            Assert.Equal(0f, c.Fit(MissionType.Soj, 70000f)); // well beyond 1.25x jammer reach
        }

        [Fact]
        public void Classifies_AaAgArm()
        {
            var c = default(Capability);
            c.Add(W(0.94f, 0, 0, 35000f, 4)); // AAM-29
            c.Add(W(0.5f, 0.64f, 0, 10000f, 2)); // AGM-48: A-G (antiAir < antiSurface)
            c.Add(W(0, 0.73f, 0.53f, 10000f, 2)); // Eyeball: anti-radar 0.53
            Assert.Equal(4, c.AaStores);
            Assert.Equal(2, c.AgStores);
            Assert.Equal(2, c.ArmStores);
            Assert.True(c.Fit(MissionType.Escort, 0f) < 1f + 35000f / 50000f); // not a clean fighter
        }
    }

    public class AirRoleFitTests
    {
        [Fact]
        public void CasWithTwoIrMissiles_IsNotAFighter()
        {
            var cas = default(Capability);
            cas.Add(new WeaponFacts { AntiAir = 0.9f, MaxRange = 6000f, Rounds = 2 }); // AAM3 pair
            cas.Add(new WeaponFacts { AntiSurface = 0.8f, MaxRange = 8000f, Rounds = 2 });
            Assert.Equal(0f, cas.Fit(MissionType.Intercept, 0f));
            Assert.Equal(0f, cas.Fit(MissionType.Cap, 0f));
            Assert.True(cas.Fit(MissionType.Strike, 0f) > 0f);
            var irRack = default(Capability);
            irRack.Add(new WeaponFacts { AntiAir = 0.9f, MaxRange = 15000f, Rounds = 4 });
            Assert.True(irRack.Fit(MissionType.Cap, 0f) > 0f);
            var bvr = default(Capability);
            bvr.Add(new WeaponFacts { AntiAir = 0.94f, MaxRange = 35000f, Rounds = 1 });
            Assert.True(bvr.Fit(MissionType.Intercept, 0f) > 0f);
        }
    }

    public class PackagePlannerTests
    {
        private static PlanCandidate C(uint id, double x, Capability cap) => new PlanCandidate { Id = id, Pos = new XZ(x, 0), Speed = 250f, Cap = cap };

        private static Capability Striker()
        {
            var c = default(Capability);
            c.Add(new WeaponFacts { AntiSurface = 0.8f, MaxRange = 9000f, Rounds = 4 });
            return c;
        }

        private static Capability Fighter()
        {
            var c = default(Capability);
            c.Add(new WeaponFacts { AntiAir = 0.94f, MaxRange = 35000f, Rounds = 4 });
            return c;
        }

        private static Capability Weasel()
        {
            var c = default(Capability);
            c.Add(new WeaponFacts { AntiRadar = 1f, MaxRange = 60000f, Rounds = 2 });
            c.Add(new WeaponFacts { AntiRadar = 0.3f, MaxRange = 50000f, Rounds = 1, Jammer = true });
            return c;
        }

        [Fact]
        public void NeedSead_FillsSeadEscortAndStrike()
        {
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Strike, CheckVerdict.NeedSead, 2, true, 1, 0, needs);
            var cands = new List<PlanCandidate> { C(1, 10000, Striker()), C(2, 20000, Striker()), C(3, 15000, Fighter()), C(4, 30000, Weasel()) };
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();
            Assert.True(PackagePlanner.Fill(needs, cands, new XZ(0, 0), 15000f, 50000f, picks, unfilled));
            Assert.True(PackagePlanner.Has(picks, MissionType.Sead));
            Assert.True(PackagePlanner.Has(picks, MissionType.Escort));
            Assert.Equal(2, picks.FindAll(p => p.Role == MissionType.Strike).Count);
            Assert.Empty(unfilled); // Weasel carries its own jammer, so no separate SOJ slot is left unfilled
        }

        [Fact]
        public void NoSeadAircraft_IsNotSatisfied()
        {
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Strike, CheckVerdict.NeedSead, 1, false, 0, 0, needs);
            var cands = new List<PlanCandidate> { C(1, 10000, Striker()) };
            var picks = new List<SlotPick>();
            var unfilled = new List<SlotNeed>();
            Assert.False(PackagePlanner.Fill(needs, cands, new XZ(0, 0), 15000f, 50000f, picks, unfilled));
            Assert.Contains(unfilled, u => u.Role == MissionType.Sead && u.MinCount == 1);
        }

        [Fact]
        public void PrefersTheNearerOfEqualFits()
        {
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Cap, CheckVerdict.Accept, 0, false, 0, 1, needs);
            var cands = new List<PlanCandidate> { C(1, 80000, Fighter()), C(2, 10000, Fighter()) };
            var picks = new List<SlotPick>();
            Assert.True(PackagePlanner.Fill(needs, cands, new XZ(0, 0), 0f, 50000f, picks, new List<SlotNeed>()));
            Assert.Equal(2u, picks[0].Id);
        }
    }

    public class PushTimingTests
    {
        [Fact]
        public void Rendezvous_OnTheLineAtStandoff()
        {
            XZ r = PushTiming.Rendezvous(new XZ(-100000, 0), new XZ(0, 0), 30000f);
            Assert.Equal(-30000, r.X, 3);
            Assert.Equal(0, r.Z, 3);
            XZ close = PushTiming.Rendezvous(new XZ(-10000, 0), new XZ(0, 0), 30000f);
            Assert.Equal(-10000, close.X, 3);
        }

        private static readonly XZ Target = new XZ(0, 0);

        private static float Standoff(System.Func<XZ, float> risk, double fromX = -100000, float min = 25000f, float max = 75000f)
            => PushTiming.SafeStandoff(new XZ(fromX, 0), Target, min, max, 6000f, 0.05f, risk);

        [Fact]
        public void SafeStandoff_NoRisk_IsTheMinimum() => Assert.Equal(25000f, Standoff(p => 0f), 0);

        [Fact]
        public void SafeStandoff_WholeOrbitOutsideTheHotZone()
        {
            // Hot up to 40 km: a point at 40 km is cold, but the inner side of its orbit is not.
            float d = Standoff(p => XZ.Distance(p, Target) < 40000 ? 0.5f : 0f);
            Assert.InRange(d, 46000f, 49000f);
        }

        [Fact]
        public void SafeStandoff_NoColdPlace_IsTheOldDistance() => Assert.Equal(75000f, Standoff(p => 0.5f), 0);

        [Fact]
        public void SafeStandoff_NeverBeyondTheMaximum() => Assert.Equal(25000f, Standoff(p => 0f, min: 30000f, max: 25000f), 0);

        /// <summary>Tracker #165, pkg 14: 24.4 km from the target at a risk of 0.03, sent back to 75 km.</summary>
        [Fact]
        public void SafeStandoff_CloseStriker_IsNotSentAway()
        {
            float d = Standoff(p => 0.03f, fromX: -24400);
            XZ hold = PushTiming.Holding(new XZ(-24400, 0), Target, d);
            Assert.InRange(XZ.Distance(hold, new XZ(-24400, 0)), 0.0, 5000.0);
        }

        [Fact]
        public void Push_SlowestPlusMargin_CappedAndImmediate()
        {
            Assert.Equal(100 + 300 + 30, PushTiming.Push(100, new List<float> { 120f, 300f }, 30f, 900f, 20f), 3);
            Assert.Equal(100 + 900, PushTiming.Push(100, new List<float> { 2000f }, 30f, 900f, 20f), 3);
            Assert.Equal(100, PushTiming.Push(100, new List<float> { 10f, 15f }, 30f, 900f, 20f), 3);
        }
    }

    public class QueueAndClusterTests
    {
        [Fact]
        public void Upsert_Dedupes_AndRetriesAfterCooldown()
        {
            var q = new RequestQueue();
            MissionRequest a = q.Upsert(MissionType.Strike, 7, "obj", new XZ(0, 0), 50f, RequestSource.Editor, 0, out bool c1);
            MissionRequest b = q.Upsert(MissionType.Strike, 7, "obj", new XZ(10, 0), 60f, RequestSource.Editor, 5, out bool c2);
            Assert.True(c1);
            Assert.False(c2);
            Assert.Same(a, b);
            a.State = RequestState.Rejected;
            a.CooldownUntil = 100;
            q.Upsert(MissionType.Strike, 7, "obj", new XZ(0, 0), 60f, RequestSource.Editor, 50, out _);
            Assert.Equal(RequestState.Rejected, a.State);
            q.Upsert(MissionType.Strike, 7, "obj", new XZ(0, 0), 60f, RequestSource.Editor, 101, out _);
            Assert.Equal(RequestState.Open, a.State);
        }

        [Fact]
        public void Ordered_ByAgedPriority()
        {
            var q = new RequestQueue { AgeDoubleSeconds = 100f };
            MissionRequest old = q.Upsert(MissionType.Cap, 1, null, default, 40f, RequestSource.Director, 0, out _);
            MissionRequest young = q.Upsert(MissionType.Cap, 2, null, default, 60f, RequestSource.Director, 100, out _);
            var list = new List<MissionRequest>();
            q.Ordered(100, list); // old: 40 * 2 = 80 > 60
            Assert.Same(old, list[0]);
            Assert.Same(young, list[1]);
        }

        [Fact]
        public void Ordered_InterceptThenObjectiveThenWorthy()
        {
            var q = new RequestQueue { AgeDoubleSeconds = 100f };
            MissionRequest worthy = q.Upsert(MissionType.Strike, 9, null, default, 1200f, RequestSource.Director, 0, out _);
            MissionRequest objective = q.Upsert(MissionType.Strike, 124, "obj", default, 375f, RequestSource.Editor, 100, out _);
            MissionRequest intercept = q.Upsert(MissionType.Intercept, 5, null, default, 50f, RequestSource.Director, 100, out _);
            var list = new List<MissionRequest>();
            q.Ordered(100, list);
            Assert.Same(intercept, list[0]);
            Assert.Same(objective, list[1]);
            Assert.Same(worthy, list[2]);
        }

        [Fact]
        public void Clusters_GroupByDistance_SeedIsTheBest()
        {
            var contacts = new List<GroundContact>
            {
                new GroundContact(1, new XZ(0, 0), 25f),
                new GroundContact(2, new XZ(500, 0), 50f),
                new GroundContact(3, new XZ(900, 300), 25f),
                new GroundContact(4, new XZ(20000, 0), 25f),
            };
            var result = new List<Cluster>();
            new Clusterer().Build(contacts, 2000f, result);
            Assert.Equal(2, result.Count);
            Assert.Equal(2u, result[0].SeedId);
            Assert.Equal(100f, result[0].Value);
            Assert.Equal(3, result[0].Count);
            Assert.Equal(4u, result[1].SeedId);
        }

        [Fact]
        public void PriorityTable_TypeOverridesClass()
        {
            PriorityTable t = PriorityTable.Default();
            Assert.Equal(100f, t.Of("offense", TargetClass.Strategic, "x", "y"));
            t.Sets["offense"].Types["RadarSAM1"] = 90f;
            Assert.Equal(90f, t.Of("offense", TargetClass.AirDefence, "RadarSAM1", null));
            Assert.Equal(75f, t.Of("unknown-set", TargetClass.AirDefence, "AFV8_SAM", null));
        }

        [Fact]
        public void StrikeFit_PrefersStandoffWeaponsWhenTargetHasAirDefence()
        {
            var shortBomb = default(Capability);
            shortBomb.Add(new WeaponFacts { AntiSurface = 0.8f, MaxRange = 4000f, Rounds = 8 });
            var standoff = default(Capability);
            standoff.Add(new WeaponFacts { AntiSurface = 0.8f, MaxRange = 30000f, Rounds = 4 });

            // Against a target protected by a 20 km SAM, standoff beats short-range bombs decisively.
            float sShort = shortBomb.Fit(MissionType.Strike, 20000f);
            float sStandoff = standoff.Fit(MissionType.Strike, 20000f);
            Assert.True(sStandoff > sShort * 10f, $"standoff={sStandoff}, short={sShort}");
        }

        [Fact]
        public void AwacsCapability_NeverFitsFighterRoles()
        {
            var medusa = new Capability { Radome = true };
            medusa.Add(new WeaponFacts { AntiAir = 0.93f, MaxRange = 15000f, Rounds = 4 });
            medusa.Add(new WeaponFacts { AntiRadar = 0.3f, MaxRange = 50000f, Rounds = 2, Jammer = true });

            Assert.True(medusa.Fit(MissionType.Awacs, 0f) > 0f);
            Assert.Equal(0f, medusa.Fit(MissionType.Cap, 0f));
            Assert.Equal(0f, medusa.Fit(MissionType.Escort, 0f));
            Assert.Equal(0f, medusa.Fit(MissionType.Intercept, 0f));
        }

        [Fact]
        public void UnknownZeroRcs_IsNeverTreatedAsStealth()
        {
            Assert.False(SortieChoice.IsStealthRcs(0f));
            Assert.False(SortieChoice.IsStealthRcs(-1f));
            Assert.False(SortieChoice.IsStealthRcs(0.50f));
            // Non-stealth airframes: Ibis (0.03), Revoker (0.08), Compass/Vagrant (0.12)
            Assert.False(SortieChoice.IsStealthRcs(0.03f));
            Assert.False(SortieChoice.IsStealthRcs(0.08f));
            Assert.False(SortieChoice.IsStealthRcs(0.12f));
            Assert.False(SortieChoice.IsStealthRcs(0.19f));
            // True stealth airframes: Vortex (0.001), Ifrit (0.0015), Alkyon (0.0025), Medusa (0.006), Darkreach (0.01), Chicane (0.02)
            Assert.True(SortieChoice.IsStealthRcs(0.001f));
            Assert.True(SortieChoice.IsStealthRcs(0.0025f));
            Assert.True(SortieChoice.IsStealthRcs(0.01f));
            Assert.True(SortieChoice.IsStealthRcs(0.02f));
        }
    }
    public class SortieTests
    {
        private static Capability Cap(float aa = 0, float ag = 0, float arm = 0, float range = 10000f, int rounds = 2, bool jammer = false)
        {
            var c = default(Capability);
            if (jammer)
            {
                c.Add(new WeaponFacts { AntiRadar = 0.3f, MaxRange = 50000f, Rounds = 1, Jammer = true });
            }
            if (aa > 0 || ag > 0 || arm > 0)
            {
                c.Add(new WeaponFacts { AntiAir = aa, AntiSurface = ag, AntiRadar = arm, MaxRange = range, Rounds = rounds });
            }
            return c;
        }

        [Fact]
        public void Gates_MatchVanilla()
        {
            // 6 + 2 enemy players * 1 - 1 own player * 1 = 7
            Assert.Equal(7f, SortieGates.AiLimit(6, 2, 1f, 1, 1f));
            Assert.True(SortieGates.UnderLimit(6, 7f));
            Assert.False(SortieGates.UnderLimit(7, 7f));
            Assert.Equal(3, SortieGates.Reserve(1, 2, 1));
            Assert.False(SortieGates.HasStock(3, 3));
            Assert.True(SortieGates.HasStock(4, 3));
        }

        [Fact]
        public void PendingOver_LostAircraftFreesItsSlotAtOnce()
        {
            Assert.False(SortieGates.PendingOver(10.0, 300.0, bound: false, alive: false)); // still behind the hangar doors
            Assert.False(SortieGates.PendingOver(10.0, 300.0, bound: true, alive: true));
            Assert.True(SortieGates.PendingOver(10.0, 300.0, bound: true, alive: false)); // lost on the taxiway
            Assert.True(SortieGates.PendingOver(301.0, 300.0, bound: false, alive: false));
            Assert.True(SortieGates.PendingOver(301.0, 300.0, bound: true, alive: true));
        }

        [Fact]
        public void FractionalUcavSlots_AllowSwarmAndRespectPhysicalCap()
        {
            // Limit 5, 4 manned (4.0) + 3 UCAVs @ 0.25 (0.75) -> 0.25 remaining:
            // manned (1.0) does not fit, but a 4th UCAV (0.25) fits into the fractional slot.
            float rem = SortieGates.RemainingSlots(5f, 4.75f, 0f);
            int maxPhys = SortieGates.MaxPhysical(5f, 2.0f);
            Assert.Equal(10, maxPhys);
            Assert.False(SortieGates.CanFitSlot(rem, 1.0f, 7, maxPhys));
            Assert.True(SortieGates.CanFitSlot(rem, 0.25f, 7, maxPhys));

            // Hard physical FPS cap blocks spawning even when weighted slots remain.
            Assert.False(SortieGates.CanFitSlot(2.0f, 0.25f, 10, maxPhys));
        }

        [Fact]
        public void DefaultUcavWeight_TwoHammerheadsPerSlot()
        {
            const float w = SortieGates.DefaultUcavSlotWeight;
            int maxPhys = SortieGates.MaxPhysical(4f, 2.0f);
            // 3 manned aircraft of a limit of 4: one slot left, room for two UCAVs and not for a third.
            Assert.True(SortieGates.CanFitSlot(SortieGates.RemainingSlots(4f, 3f, 0f), w, 3, maxPhys));
            Assert.True(SortieGates.CanFitSlot(SortieGates.RemainingSlots(4f, 3f + w, 0f), w, 4, maxPhys));
            Assert.False(SortieGates.CanFitSlot(SortieGates.RemainingSlots(4f, 3f + 2f * w, 0f), w, 5, maxPhys));
        }

        [Fact]
        public void Choose_HighestDemandWithAFit_NearestAirbase()
        {
            var demands = new List<SortieDemand>
            {
                new SortieDemand { RequestId = 1, Role = MissionType.Sead, Count = 1, ThreatRange = 15000f, Target = new XZ(0, 0) },
                new SortieDemand { RequestId = 1, Role = MissionType.Strike, Count = 2, Target = new XZ(0, 0) },
            };
            var options = new List<SortieOption>
            {
                new SortieOption { Type = 0, Airbase = 0, AirbasePos = new XZ(80000, 0), Cap = Cap(ag: 0.8f) },
                new SortieOption { Type = 1, Airbase = 0, AirbasePos = new XZ(80000, 0), Cap = Cap(arm: 1f, range: 60000f) },
                new SortieOption { Type = 1, Airbase = 1, AirbasePos = new XZ(20000, 0), Cap = Cap(arm: 1f, range: 60000f) },
            };
            Assert.True(SortieChoice.Choose(demands, options, 50000f, out int d, out int o, out float fit));
            Assert.Equal(0, d); // SEAD first (priority order)
            Assert.Equal(2, o); // the nearer airbase
            Assert.True(fit > 0f);
            options.RemoveRange(1, 2);
            Assert.True(SortieChoice.Choose(demands, options, 50000f, out d, out o, out _));
            Assert.Equal(1, d); // no SEAD option: the strike demand
        }

        [Fact]
        public void Choose_LastReserveAirframeOnlyForSupportRoles()
        {
            var options = new List<SortieOption> { new SortieOption { Cap = Cap(aa: 0.9f, range: 30000f), LastReserve = true } };
            var cap = new List<SortieDemand> { new SortieDemand { Role = MissionType.Cap, Count = 1 } };
            Assert.False(SortieChoice.Choose(cap, options, 50000f, out _, out _, out _)); // kept for the players
            options[0] = new SortieOption { Cap = Cap(aa: 0.9f, range: 30000f) };
            Assert.True(SortieChoice.Choose(cap, options, 50000f, out _, out _, out _));

            options[0] = new SortieOption { Cap = Cap(jammer: true, range: 60000f), LastReserve = true };
            var soj = new List<SortieDemand> { new SortieDemand { Role = MissionType.Soj, Count = 1, ThreatRange = 30000f } };
            Assert.True(SortieChoice.Choose(soj, options, 50000f, out _, out _, out _));

            Assert.True(SortieGates.MayTakeLastReserve(MissionType.Awacs, false));
            Assert.True(SortieGates.MayTakeLastReserve(MissionType.Intercept, laserBmd: true));
            Assert.False(SortieGates.MayTakeLastReserve(MissionType.Intercept, laserBmd: false));
            Assert.False(SortieGates.MayTakeLastReserve(MissionType.Strike, false));
        }

        [Fact]
        public void Choose_NothingFits_Vanilla()
        {
            var demands = new List<SortieDemand> { new SortieDemand { Role = MissionType.Sead, Count = 1, ThreatRange = 50000f } };
            var options = new List<SortieOption> { new SortieOption { Cap = Cap(arm: 1f, range: 25000f) } }; // ARAD-45 vs R9
            Assert.False(SortieChoice.Choose(demands, options, 50000f, out _, out _, out _));
        }

        [Fact]
        public void Choose_ComposedOnlyForItsRole_StandardPreferred()
        {
            var demands = new List<SortieDemand> { new SortieDemand { Role = MissionType.Strike, Count = 1 } };
            var options = new List<SortieOption>
            {
                new SortieOption { Cap = Cap(arm: 1f, range: 60000f), Composed = true, ComposedFor = MissionType.Sead },
            };
            Assert.False(SortieChoice.Choose(demands, options, 50000f, out _, out _, out _));
            options.Add(new SortieOption { Cap = Cap(ag: 0.8f), Composed = true, ComposedFor = MissionType.Strike });
            options.Add(new SortieOption { Cap = Cap(ag: 0.8f) });
            Assert.True(SortieChoice.Choose(demands, options, 50000f, out _, out int o, out _));
            Assert.Equal(2, o);
        }

        [Fact]
        public void MountScore_RoleStoreThenSelfDefence()
        {
            Capability arm = Cap(arm: 1f, range: 60000f);
            Capability aa = Cap(aa: 0.9f, range: 15000f);
            Capability pod = Cap(jammer: true);
            Capability bomb = Cap(ag: 0.8f, range: 3000f, rounds: 4);
            Assert.True(SortieChoice.MountScore(pod, MissionType.Sead) > SortieChoice.MountScore(arm, MissionType.Sead));
            Assert.True(SortieChoice.MountScore(arm, MissionType.Sead, StrikeKind.General, in pod) > SortieChoice.MountScore(pod, MissionType.Sead, StrikeKind.General, in pod));
            Assert.True(SortieChoice.MountScore(pod, MissionType.Sead, StrikeKind.General, in pod) > SortieChoice.MountScore(aa, MissionType.Sead));
            Assert.True(SortieChoice.MountScore(aa, MissionType.Sead) > 0f);
            Assert.Equal(0f, SortieChoice.MountScore(bomb, MissionType.Sead));
            Assert.True(SortieChoice.MountScore(bomb, MissionType.Strike) > SortieChoice.MountScore(aa, MissionType.Strike));
            Assert.True(SortieChoice.MountScore(aa, MissionType.Cap) >= 10f);
        }

        [Fact]
        public void AirframeRoles_ScoresAwacsAndEwSeparately()
        {
            var facts = new List<AirframeFacts>
            {
                new AirframeFacts { Name = "EW-25 Medusa", Jammer = true, Radome = true, ArmRange = 60000f, MaxAg = 2, Cost = 100f },
                new AirframeFacts { Name = "FS-12 Revoker", MaxAa = 8, AaRange = 60000f, MaxAg = 4, TurnRate = 0.3f, ThrustWeight = 1.1f, MaxSpeed = 500f, Cost = 80f },
                new AirframeFacts { Name = "SAH-46 Chicane", MaxAg = 8, AgRange = 8000f, TurnRate = 0.25f, MaxSpeed = 95f, Cost = 35f },
            };
            var weights = new List<RoleWeights>();
            AirframeRoles.Score(facts, weights);

            Assert.Equal(1f, weights[0].Awacs, 3);
            Assert.Equal(0f, weights[1].Awacs, 3);
            Assert.True(weights[0].Ew > 0.5f);
            Assert.Equal(0f, weights[1].Ew, 3);

            RoleTuning rt = RoleTuning.Default;
            RoleWeights w0 = weights[0];
            RoleWeights w1 = weights[1];
            float medusaAwacs = AirframeRoles.Suitability(in w0, MissionType.Awacs, false, in rt);
            float fighterAwacs = AirframeRoles.Suitability(in w1, MissionType.Awacs, false, in rt);
            Assert.True(medusaAwacs > fighterAwacs * 5f, $"medusa={medusaAwacs} fighter={fighterAwacs}");
        }

        [Fact]
        public void Capability_FitAwacsSeadSojAndMountScore()
        {
            var radome = new Capability { Radome = true };
            var jammer = new Capability { Jammer = true, JamRange = 80000f };
            var arad = Cap(arm: 1f, range: 60000f);

            Assert.True(radome.Any);
            Assert.True(radome.Fit(MissionType.Awacs, 0f) > 1.5f);
            Assert.Equal(0f, jammer.Fit(MissionType.Awacs, 0f));
            Assert.True(arad.Fit(MissionType.Sead, 45000f) > 1f);
            Assert.Equal(0f, arad.Fit(MissionType.Sead, 65000f));
            Assert.True(jammer.Fit(MissionType.Soj, 30000f) > 1f);
            Assert.True(SortieChoice.MountScore(radome, MissionType.Awacs) > SortieChoice.MountScore(jammer, MissionType.Awacs));
        }

        [Fact]
        public void RequestCheck_NeedSeadWhenSuppressionAvailable()
        {
            var input = new CheckInput
            {
                RouteMax = 0.2f,
                RingRisk = 0.65f,
                RouteMaxSuppressed = 0.15f,
                RingRiskSuppressed = 0.25f,
                Alr = 0.42f,
                SuppressionAvailable = true,
            };
            CheckVerdict v = RequestCheck.Check(in input, out _, out _, out string reason);
            Assert.Equal(CheckVerdict.NeedSead, v);
            Assert.Equal(RequestCheck.ReasonSuppressible, reason);
        }

        [Fact]
        public void SortieChoice_CapPrefersScytheOverScimitar_StrikeNeverTakesScimitar()
        {
            var scythe = default(Capability);
            scythe.Add(new WeaponFacts { AntiAir = 1f, MinRange = 1500f, MaxRange = 40000f, Rounds = 4 });
            var scimitar = default(Capability);
            scimitar.Add(new WeaponFacts { AntiAir = 1f, MinRange = 8000f, MaxRange = 100000f, Rounds = 2 });
            var ir = default(Capability);
            ir.Add(new WeaponFacts { AntiAir = 1f, MinRange = 500f, MaxRange = 12000f, Rounds = 4, IsIr = true });

            // Frontline CAP / Escort prefers Scythe over Scimitar.
            Assert.True(scythe.Fit(MissionType.Cap, 0f) > scimitar.Fit(MissionType.Cap, 0f));
            Assert.True(SortieChoice.MountScore(in scythe, MissionType.Cap) > SortieChoice.MountScore(in scimitar, MissionType.Cap));
            // Intercept still values Scimitar reach.
            Assert.True(scimitar.Fit(MissionType.Intercept, 0f) > scythe.Fit(MissionType.Intercept, 0f));
            // Self-defence pylons on Strike / Sead never mount Scimitar, only IR or Scythe.
            Assert.Equal(0f, SortieChoice.MountScore(in scimitar, MissionType.Strike));
            Assert.True(SortieChoice.MountScore(in ir, MissionType.Strike) > 0f);
            Assert.True(SortieChoice.MountScore(in scythe, MissionType.Strike) > 0f);
            // Dual AWACS + Jammer outscores bare Radome.
            var dualMedusa = new Capability { Radome = true, Jammer = true, JamRange = 80000f };
            var bareAwacs = new Capability { Radome = true };
            Assert.True(dualMedusa.Fit(MissionType.Awacs, 0f) > bareAwacs.Fit(MissionType.Awacs, 0f));
        }

        [Fact]
        public void Ranges_PumpAndMarCappedAgainstScimitar()
        {
            float marScimitar = Pure.Brain.Ranges.Mar(100000f, 12000f, 2f);
            float marScythe = Pure.Brain.Ranges.Mar(60000f, 12000f, 2f);
            Assert.Equal(marScythe, marScimitar, 3);
            Assert.True(Pure.Brain.Ranges.PumpOpen(100000f) <= 14000f);
            Assert.True(Pure.Brain.Ranges.PumpSeconds(14000f, 400f) <= 25f);
        }

        [Fact]
        public void StrikeKind_MatchesMunitionsToShipFortifiedAndArmor()
        {
            var ashm = default(Capability);
            ashm.Add(new WeaponFacts { AntiSurface = 1f, MaxRange = 100000f, Rounds = 4, OverHorizon = true, HeavyYield = true });
            var cas = default(Capability);
            cas.Add(new WeaponFacts { AntiSurface = 1f, MaxRange = 10000f, Rounds = 8 });
            var auger = default(Capability);
            auger.Add(new WeaponFacts { AntiSurface = 1f, MaxRange = 6000f, Rounds = 4, GroundOrdnance = true, HeavyYield = true });

            // AntiShip prefers OverHorizon AShM over CAS rockets.
            Assert.True(ashm.Fit(MissionType.Strike, 0f, StrikeKind.AntiShip) > cas.Fit(MissionType.Strike, 0f, StrikeKind.AntiShip));
            Assert.True(SortieChoice.MountScore(in ashm, MissionType.Strike, StrikeKind.AntiShip) > SortieChoice.MountScore(in cas, MissionType.Strike, StrikeKind.AntiShip));
            // AntiArmor prefers CAS rockets over expensive OverHorizon cruise missiles.
            Assert.True(cas.Fit(MissionType.Strike, 0f, StrikeKind.AntiArmor) > ashm.Fit(MissionType.Strike, 0f, StrikeKind.AntiArmor) * 0.8f);
            // Fortified prefers HeavyYield over light CAS.
            Assert.True(auger.Fit(MissionType.Strike, 0f, StrikeKind.Fortified) > cas.Fit(MissionType.Strike, 0f, StrikeKind.Fortified));
        }

        [Fact]
        public void AirframeRoles_AlkyonNotCap_StandoffBomberNotPenalized_StealthNuclearAllowed()
        {
            var facts = new List<AirframeFacts>
            {
                new AirframeFacts { Name = "Alkyon AB-4", MaxAg = 16, AgRange = 100000f, MaxAa = 16, AaRange = 100000f, TurnRate = 0.14f, ThrustWeight = 0.7f, MaxSpeed = 480f, Cost = 390f, NoGun = true, CleanRcs = 0.0025f, HasStandoffAg = true },
                new AirframeFacts { Name = "FS-12 Revoker", MaxAg = 6, AgRange = 20000f, MaxAa = 10, AaRange = 60000f, TurnRate = 0.32f, ThrustWeight = 1.15f, MaxSpeed = 440f, Cost = 80f, NoGun = false, CleanRcs = 0.45f },
                new AirframeFacts { Name = "SFB-81 Darkreach", MaxAg = 32, AgRange = 100000f, MaxAa = 0, TurnRate = 0.10f, ThrustWeight = 0.55f, MaxSpeed = 360f, Cost = 225f, NoGun = true, CleanRcs = 0.010f, HasStandoffAg = true },
            };
            var weights = new List<RoleWeights>();
            AirframeRoles.Score(facts, weights);
            RoleWeights alkyon = weights[0];
            RoleWeights revoker = weights[1];
            RoleWeights darkreach = weights[2];
            RoleTuning rt = RoleTuning.Default;

            // Alkyon (gunless) is not frontline CAP/Escort compared to Revoker, but dominates DeepStrike.
            Assert.True(AirframeRoles.Suitability(in revoker, MissionType.Cap, false, in rt) > AirframeRoles.Suitability(in alkyon, MissionType.Cap, false, in rt));
            Assert.True(alkyon.DeepStrike > revoker.DeepStrike);

            // Standoff Darkreach is NOT penalized by BomberContested when carrying standoff cruise missiles.
            float shortBomb = AirframeRoles.Suitability(in darkreach, MissionType.Strike, true, in rt, StrikeKind.Fortified, standoffLoadout: false);
            float standoffCruise = AirframeRoles.Suitability(in darkreach, MissionType.Strike, true, in rt, StrikeKind.Fortified, standoffLoadout: true);
            Assert.True(standoffCruise > shortBomb * 2.5f, $"standoff={standoffCruise} short={shortBomb}");

            // Nuclear delivery allowed only for stealth RCS (< 0.20) aircraft.
            var demands = new List<SortieDemand> { new SortieDemand { Role = MissionType.Strike, Count = 1, AllowNuclear = true, Kind = StrikeKind.Fortified } };
            var nonStealthNuke = new SortieOption { Cap = Cap(ag: 1f, range: 20000f), Nuclear = true, CleanRcs = 0.45f };
            var stealthNuke = new SortieOption { Cap = Cap(ag: 1f, range: 20000f), Nuclear = true, CleanRcs = 0.010f };
            Assert.False(SortieChoice.Choose(demands, new List<SortieOption> { nonStealthNuke }, 50000f, out _, out _, out _));
            Assert.True(SortieChoice.Choose(demands, new List<SortieOption> { nonStealthNuke, stealthNuke }, 50000f, out _, out int chosen, out _));
            Assert.Equal(1, chosen);
        }

        [Fact]
        public void WeaponChoice_PenalizesScimitarUnder10Km()
        {
            var specs = new[]
            {
                new Pure.Brain.AaWeaponSpec { StationIndex = 0, Seeker = Pure.Brain.AaSeekerKind.Arh, MinRange = 2000f, MaxRange = 100000f, MaxSpeed = 1200f, BoresightDeg = 30f, Ammo = 4, Ready = true },
                new Pure.Brain.AaWeaponSpec { StationIndex = 1, Seeker = Pure.Brain.AaSeekerKind.Arh, MinRange = 1500f, MaxRange = 40000f, MaxSpeed = 1000f, BoresightDeg = 30f, Ammo = 4, Ready = true },
            };
            var inp = new Pure.Brain.WeaponSelectionInput { Range = 7500f, Closure = 200f, Ata = 5f, HisAta = 20f, OwnTrack = true, FactionTrack = true, Skill = 3f };
            Pure.Brain.WeaponPick pick = Pure.Brain.WeaponChoice.Pick(specs, specs.Length, in inp);
            Assert.True(pick.Found);
            Assert.Equal(1, pick.SpecIndex); // picks Scythe (index 1) over Scimitar (index 0) inside 10 km
        }

        [Fact]
        public void SortieGates_SeparateLogisticsPool_AlwaysOnAtAnyCombatLimit()
        {
            // Disabled or 0 bonus slots => 0 dedicated logistics slots.
            Assert.False(SortieGates.UseSeparateLogisticsPool(16f, 5, false));
            Assert.False(SortieGates.UseSeparateLogisticsPool(16f, 0, true));
            Assert.Equal(0, SortieGates.LogisticsLimit(16f, 5, false));
            Assert.Equal(0, SortieGates.LogisticsLimit(16f, 0, true));
            Assert.Equal(0, SortieGates.LogisticsLimit(0f, -1, true));

            // Enabled with bonus > 0 => always grants exact BonusLogisticsSlots at any combat limit (including 0 or negative after player scaling).
            Assert.True(SortieGates.UseSeparateLogisticsPool(-2f, 5, true));
            Assert.True(SortieGates.UseSeparateLogisticsPool(0f, 5, true));
            Assert.True(SortieGates.UseSeparateLogisticsPool(2f, 5, true));
            Assert.True(SortieGates.UseSeparateLogisticsPool(4f, 5, true));
            Assert.Equal(5, SortieGates.LogisticsLimit(-2f, 5, true));
            Assert.Equal(5, SortieGates.LogisticsLimit(0f, 5, true));
            Assert.Equal(5, SortieGates.LogisticsLimit(3f, 5, true));
            Assert.Equal(5, SortieGates.LogisticsLimit(4f, 5, true));
            Assert.Equal(5, SortieGates.LogisticsLimit(16f, 5, true));
            Assert.Equal(10, SortieGates.LogisticsLimit(20f, 10, true));

            // Free logistics slots subtract both active and pending (queued hangar) transports and clamp at 0.
            Assert.Equal(5, SortieGates.LogisticsFreeSlots(5, 0, 0));
            Assert.Equal(2, SortieGates.LogisticsFreeSlots(5, 2, 1));
            Assert.Equal(0, SortieGates.LogisticsFreeSlots(5, 4, 2));
            Assert.Equal(0, SortieGates.LogisticsFreeSlots(0, 0, 0));
        }

        [Fact]
        public void PackageFormUp_HoldsUntilEscortJoinsPushesEarlyOrTimesOut()
        {
            // No live escort -> NoEscort.
            Assert.Equal(FormUpVerdict.NoEscort, PackageFormUp.Evaluate(
                false, 5000, 1000, 1000, now: 100, pushTime: 120, 12000f, 10000f, 120f));

            // Past PushTime (130 > 120), but Escort is still 30 km away -> Hold!
            Assert.Equal(FormUpVerdict.Hold, PackageFormUp.Evaluate(
                true, 30000, 2000, 28000, now: 130, pushTime: 120, 12000f, 10000f, 120f));

            // Before PushTime (90 < 120), Escort is within 12 km of Lead -> immediate ReadyPush!
            Assert.Equal(FormUpVerdict.ReadyPush, PackageFormUp.Evaluate(
                true, 9500, 20000, 22000, now: 90, pushTime: 120, 12000f, 10000f, 120f));

            // Both within AtRendezvous (10 km) even if 14 km apart across the ring -> ReadyPush!
            Assert.Equal(FormUpVerdict.ReadyPush, PackageFormUp.Evaluate(
                true, 14000, 8000, 7500, now: 110, pushTime: 120, 12000f, 10000f, 120f));

            // Formed up, but SEAD lead time not yet satisfied -> Hold!
            Assert.Equal(FormUpVerdict.Hold, PackageFormUp.Evaluate(
                true, 5000, 2000, 3000, now: 90, pushTime: 120, 12000f, 10000f, 120f, seadLeadSatisfied: false));

            // Timeout past PushTime + MaxWait (240 >= 120 + 120) -> TimeoutPush!
            Assert.Equal(FormUpVerdict.TimeoutPush, PackageFormUp.Evaluate(
                true, 35000, 2000, 35000, now: 245, pushTime: 120, 12000f, 10000f, 120f));
        }

        [Fact]
        public void PackageFormUp_ForwardEscortPointAndWeaveGeometry()
        {
            var lead = new XZ(0, 0);
            var target = new XZ(40000, 0);
            XZ sweep = PackageFormUp.ForwardEscortPoint(lead, target, 6000f, 1500f);
            Assert.Equal(6000.0, sweep.X, 1);
            Assert.Equal(-1500.0, sweep.Z, 1); // right-hand perpendicular to +X is -Z

            // Near target (4 km away): clamps ahead to 75% (3 km) so Escort never overshoots past target.
            XZ nearSweep = PackageFormUp.ForwardEscortPoint(new XZ(36000, 0), target, 6000f, 0f);
            Assert.Equal(39000.0, nearSweep.X, 1);

            // Behind, abreast, or 6 km ahead -> fly directly (no backward orbiting!).
            Assert.False(PackageFormUp.ShouldEscortWeave(new XZ(-5000, 0), lead, target, 6000f));
            Assert.False(PackageFormUp.ShouldEscortWeave(new XZ(6000, 1000), lead, target, 6000f));
            // 10 km ahead (> 6 km + 3 km margin) -> weave gently so fast escort doesn't outrun slow striker.
            Assert.True(PackageFormUp.ShouldEscortWeave(new XZ(10000, 0), lead, target, 6000f));
        }

        [Fact]
        public void PackagePlanner_StandaloneSead_AddsOptionalEscortWhenEnemyAirNear()
        {
            var needs = new List<SlotNeed>();
            PackagePlanner.Needs(MissionType.Sead, CheckVerdict.Accept, 1, escort: true, escortCount: 2, capCount: 1, needs, needSojForSead: true);
            Assert.Equal(3, needs.Count);
            Assert.Equal(MissionType.Sead, needs[0].Role);
            Assert.Equal(1, needs[0].MinCount);
            Assert.Equal(MissionType.Soj, needs[1].Role);
            Assert.Equal(0, needs[1].MinCount);
            Assert.Equal(MissionType.Escort, needs[2].Role);
            Assert.Equal(2, needs[2].Count);
            Assert.Equal(0, needs[2].MinCount);
        }

        [Fact]
        public void SortieChoice_PrefersBetterJetFromRearBaseOverWeakerForwardJet()
        {
            var compassCap = new Capability { AaStores = 4, MedAaStores = 4, AaRange = 30000f, MedAaRange = 30000f };
            var ifritCap = new Capability { AaStores = 8, MedAaStores = 6, IrAaStores = 2, AaRange = 55000f, MedAaRange = 55000f, IrAaRange = 15000f };
            var compassKin = new AirframeKinematics { Known = true, MaxSpeed = 290f, ThrustWeight = 0.72f };
            var ifritKin = new AirframeKinematics { Known = true, MaxSpeed = 600f, ThrustWeight = 1.25f };
            var compassRoles = new RoleWeights { AirSuperiority = 0.45f, StrikeFighter = 0.50f, RelativeCost = 0.7f };
            var ifritRoles = new RoleWeights { AirSuperiority = 0.95f, StrikeFighter = 0.90f, RelativeCost = 1.3f };

            var demands = new List<SortieDemand>
            {
                new SortieDemand { RequestId = 1, Role = MissionType.Cap, Count = 1, Target = new XZ(0, 0), Priority = 100f },
            };
            var options = new List<SortieOption>
            {
                // Compass at 15 km forward strip
                new SortieOption { Type = 0, Loadout = 0, Airbase = 0, AirbasePos = new XZ(15000, 0), Cap = compassCap, Kinematics = compassKin, HasRoles = true, Roles = compassRoles },
                // Ifrit at 90 km rear main airbase
                new SortieOption { Type = 1, Loadout = 1, Airbase = 1, AirbasePos = new XZ(90000, 0), Cap = ifritCap, Kinematics = ifritKin, HasRoles = true, Roles = ifritRoles },
            };

            Assert.True(SortieChoice.Choose(demands, options, 50000f, out _, out int chosen, out _, out _,
                out _, out _, out _, roles: RoleTuning.Default, diversityRoll: null, preferBetterAirframes: true));
            Assert.Equal(1, options[chosen].Type); // Ifrit from rear main airbase wins

            // Equal-tier jets: nearer airbase still wins cleanly.
            var equalOptions = new List<SortieOption>
            {
                new SortieOption { Type = 0, Loadout = 0, Airbase = 0, AirbasePos = new XZ(15000, 0), Cap = ifritCap, Kinematics = ifritKin, HasRoles = true, Roles = ifritRoles },
                new SortieOption { Type = 1, Loadout = 1, Airbase = 1, AirbasePos = new XZ(90000, 0), Cap = ifritCap, Kinematics = ifritKin, HasRoles = true, Roles = ifritRoles },
            };
            Assert.True(SortieChoice.Choose(demands, equalOptions, 50000f, out _, out int equalChosen, out _, out _,
                out _, out _, out _, roles: RoleTuning.Default, diversityRoll: null, preferBetterAirframes: true));
            Assert.Equal(0, equalOptions[equalChosen].Type);
        }

        [Fact]
        public void TransitDistanceFactor_PreservesSteepPenaltyForHelosAndSlowAttackersAndRoleWeightsForJets()
        {
            var capDemand = new SortieDemand { Role = MissionType.Cap };
            var interceptDemand = new SortieDemand { Role = MissionType.Intercept };
            var awacsDemand = new SortieDemand { Role = MissionType.Awacs };

            var heloOpt = new SortieOption { Kinematics = new AirframeKinematics { Known = true, IsHelo = true, MaxSpeed = 95f } };
            var slowOpt = new SortieOption { Kinematics = new AirframeKinematics { Known = true, MaxSpeed = 200f, ThrustWeight = 0.5f } };
            var fastJetOpt = new SortieOption { Kinematics = new AirframeKinematics { Known = true, MaxSpeed = 600f, ThrustWeight = 1.25f } };

            // Helos and slow attackers remain heavily penalized at distance regardless of preferBetterAirframes.
            Assert.Equal(
                SortieChoice.TransitDistanceFactor(25000, 50000f, in heloOpt, in capDemand, true),
                SortieChoice.TransitDistanceFactor(25000, 50000f, in heloOpt, in capDemand, false), 4);
            Assert.Equal(
                SortieChoice.TransitDistanceFactor(90000, 50000f, in slowOpt, in capDemand, true),
                SortieChoice.TransitDistanceFactor(90000, 50000f, in slowOpt, in capDemand, false), 4);

            // Fast jet at 90 km: AWACS > CAP > Intercept > legacy unbounded decay, and strictly monotonic with distance.
            float fAwacs = SortieChoice.TransitDistanceFactor(90000, 50000f, in fastJetOpt, in awacsDemand, true);
            float fCap90 = SortieChoice.TransitDistanceFactor(90000, 50000f, in fastJetOpt, in capDemand, true);
            float fCap120 = SortieChoice.TransitDistanceFactor(120000, 50000f, in fastJetOpt, in capDemand, true);
            float fIntercept = SortieChoice.TransitDistanceFactor(90000, 50000f, in fastJetOpt, in interceptDemand, true);
            float fLegacy = SortieChoice.TransitDistanceFactor(90000, 50000f, in fastJetOpt, in capDemand, false);

            Assert.True(fAwacs > fCap90);
            Assert.True(fCap90 > fCap120);
            Assert.True(fCap90 > fIntercept);
            Assert.True(fIntercept > fLegacy);
            Assert.True(fCap90 > 0.85f);
            Assert.True(fLegacy < 0.45f);
        }
    }
}
