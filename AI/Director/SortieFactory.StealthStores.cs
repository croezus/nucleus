using System;
using System.Collections.Generic;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using NuclearOption.SavedMission;

namespace Nucleus.AI.Director
{
    /// <summary>External stores of stealth jets (SX1): composes the full variant next to the clean one and lets <see cref="StealthLoadoutPolicy"/> choose.</summary>
    internal static partial class SortieFactory
    {
        /// <summary>One decision of the launch being prepared, kept for the trace.</summary>
        private struct StoresChoice
        {
            public int Type;
            public int Airbase;
            public int RequestId;
            public MissionType Role;
            public float CleanRcs;
            public float FullRcs;
            public StealthLoadoutCase Case;
            public StealthLoadoutVerdict Verdict;
        }

        private static readonly List<StoresChoice> StoresChoices = new List<StoresChoice>(16);
        private static readonly RiskMask StoresMask = new RiskMask();

        /// <summary>Trace names of <see cref="StealthLoadoutReason"/>.</summary>
        private static readonly string[] StoresReasons = { "bays_suffice", "no_map", "too_risky", "no_gain", "more_weapons", "better_carrier" };

        /// <summary>For each open demand a stealth type can fly clean: whether it should hang weapons outside as well, and that option if so.</summary>
        private static void AddExternalStores(FactionHQ hq, AircraftDefinition def, Aircraft prefab, WeaponManager wm, Airbase ab,
            int typeIndex, int abIndex, Loadout fallback, LoadoutTuning lt, in EconomyContext eco)
        {
            if (!lt.PreserveStealthBays || DirectorConfig.StealthExternalStores.Value == StealthStores.Never)
            {
                return;
            }
            float stealthMax = lt.StealthRcsMax > 0f ? lt.StealthRcsMax : SortieChoice.StealthRcsMax;
            LoadoutTuning open = lt;
            open.PreserveStealthBays = false;
            for (int d = 0; d < Work.Count; d++)
            {
                SortieDemand wd = Work[d];
                if (wd.Stratobomb || wd.LaserBmd || wd.Raid != RaidKind.None || !StealthLoadoutPolicy.Covers(wd.Role)
                    || !TryCleanOption(typeIndex, abIndex, in wd, stealthMax, out SortieOption clean))
                {
                    continue;
                }
                var c = new StealthLoadoutCase
                {
                    Need = StealthLoadoutPolicy.Need(wd.Role, in wd.TargetProfile,
                        wd.Role == MissionType.Strike ? 0 : FactionDirector.EnemyAirNear(hq, wd.Target, DirectorConfig.EscortThreatRadius.Value)),
                    CleanStores = StealthLoadoutPolicy.Stores(in clean.Cap, wd.Role),
                    BetterCarrier = clean.HasRoles && StealthLoadoutPolicy.HasBetterVolleyCarrier(wd.Role, in clean.Roles),
                };
                var choice = new StoresChoice
                {
                    Type = typeIndex, Airbase = abIndex, RequestId = wd.RequestId, Role = wd.Role, CleanRcs = clean.CleanRcs + clean.Cap.LoadoutRcs,
                };
                Loadout full = null;
                Capability cap = default;
                if (c.CleanStores < c.Need) // composing and the risk queries only where the bays are too small
                {
                    full = EcmPods.Ensure(Compose(wm, ab, hq, wd.Role, wd.Kind, in wd.TargetProfile, in clean.Kinematics, clean.Archetype, fallback,
                        open, null, false, false, in eco), def, wm, hq);
                    if (full != null)
                    {
                        cap = CapabilityReader.Of(full, wm);
                        c.FullStores = StealthLoadoutPolicy.Stores(in cap, wd.Role);
                        choice.FullRcs = clean.CleanRcs + cap.LoadoutRcs;
                        ReadRisk(hq, in wd, clean.AirbasePos, prefab.maxRadius, choice.CleanRcs, in clean.Cap, choice.FullRcs, in cap, ref c);
                    }
                }
                choice.Case = c;
                choice.Verdict = StealthLoadoutPolicy.Decide(in c);
                StoresChoices.Add(choice);
                if (!choice.Verdict.External)
                {
                    continue;
                }
                SortieOption o = clean;
                o.Loadout = AddLoadout(full, OptionFuel[clean.Loadout], "composed:external");
                o.Cap = cap;
                o.ExternalForRequest = true;
                o.RequestId = wd.RequestId;
                o.RecentFactor = RecentFactorOf(hq, PrimaryWeaponKey(full), lt.RecentPenalty);
                if (eco.Enabled)
                {
                    o.Cost.LoadoutCost = DirectorEconomy.ComputeLoadoutCost(def, full);
                }
                Options.Add(o);
            }
        }

        /// <summary>The first composed loadout of the type for the demand that keeps it stealthy.</summary>
        private static bool TryCleanOption(int typeIndex, int abIndex, in SortieDemand wd, float stealthMax, out SortieOption clean)
        {
            for (int i = _pairStart; i < Options.Count; i++)
            {
                clean = Options[i];
                if (clean.Type == typeIndex && clean.Airbase == abIndex && clean.Composed && !clean.ExternalForRequest && !clean.Kinematics.IsHelo
                    && clean.Archetype != LoadoutArchetype.Stratobomb && !RaidLoadout.IsRaid(clean.Archetype) && clean.ComposedFor == wd.Role
                    && (wd.Role != MissionType.Strike || clean.ComposedKind == wd.Kind)
                    && SortieChoice.IsStealthRcs(clean.CleanRcs, stealthMax)
                    && SortieChoice.IsStealthRcs(clean.CleanRcs + clean.Cap.LoadoutRcs, stealthMax))
                {
                    return true;
                }
            }
            clean = default;
            return false;
        }

        /// <summary>Air-defence risk of both variants on the way to the launch point; a SAM the package suppresses does not count.</summary>
        private static void ReadRisk(FactionHQ hq, in SortieDemand wd, XZ from, float radius, float cleanRcs, in Capability cleanCap,
            float fullRcs, in Capability fullCap, ref StealthLoadoutCase c)
        {
            RiskMap.FactionMap fm = RiskConfig.On ? RiskMap.MapOf(hq) : null;
            if (fm == null || fm.Grid == null)
            {
                return;
            }
            c.HasMap = true;
            bool strike = wd.Role == MissionType.Strike;
            int band = strike ? RiskBands.Low : RiskBands.General;
            float commit = strike ? DirectorConfig.CommitFraction.Value : 0f; // fighters may have to go all the way
            float cleanOff = cleanCap.AgRange * commit;
            float fullOff = fullCap.AgRange * commit;
            RiskMask m = StoresMask;
            m.Clear();
            m.IgnoreAir = true;
            m.RadarSites = fm.RadarStamps;
            m.SurfaceRadars = fm.SurfaceRadars;
            m.AirRadars = fm.AirRadars;
            m.Terrain = Terrain.TerrainMap.Grid;
            m.BandRefAlt = fm.BandRefAlt;
            m.AircraftRadius = radius;
            m.EarthCurvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
            if (strike && wd.TargetProfile.SuppressedBySead)
            {
                RiskMap.AddSuppressible(hq, wd.Target.X, wd.Target.Z, Math.Max(cleanOff, fullOff) + 5000f, m, out _, out _);
            }
            // CE4: as in RiskRoutes, one aspect factor for the airframe (1 with the vanilla profile).
            float aspect = Pure.Compat.BalanceProfile.Current.RcsFactor(cleanRcs, false, 2f * radius, 2f * radius);
            c.CleanRisk = RiskFor(fm.Grid, from, wd.Target, cleanOff, band, cleanRcs * aspect);
            c.FullRisk = RiskFor(fm.Grid, from, wd.Target, fullOff, band, fullRcs * aspect);
        }

        private static float RiskFor(RiskGrid grid, XZ from, XZ target, float standoff, int band, float rcs)
        {
            StoresMask.AircraftRcs = rcs;
            StoresMask.RcsFactor = RiskConfig.StealthRcs != null && RiskConfig.StealthRcs.Value
                ? ThreatModel.RcsRangeFactor(rcs, RiskConfig.StealthRefRcs.Value, RiskConfig.StealthMinFactor.Value) : 1f;
            return StealthLoadoutPolicy.RouteRisk(grid, from, target, standoff, band, StoresMask);
        }

        /// <summary>Writes the stores decision behind a launch, if its type had one.</summary>
        private static void TraceStores(string faction, in SortieOption option, in SortieDemand demand, string type)
        {
            for (int i = 0; i < StoresChoices.Count; i++)
            {
                StoresChoice c = StoresChoices[i];
                if (c.Type != option.Type || c.Airbase != option.Airbase || c.RequestId != demand.RequestId || c.Role != demand.Role)
                {
                    continue;
                }
                var e = TraceEvent.Of(Subsystem.Director, TraceKind.StealthLoadout);
                e.Faction = faction;
                e.A = option.ExternalForRequest ? "external" : "clean";
                e.B = type;
                e.C = StoresReasons[(int)c.Verdict.Reason];
                e.I0 = c.RequestId;
                e.I1 = (int)c.Role;
                e.F0 = c.Case.Need;
                e.F1 = c.Case.CleanStores;
                e.F2 = c.Case.FullStores;
                e.F3 = c.Case.CleanRisk;
                e.F4 = c.Case.FullRisk;
                e.F5 = c.Verdict.CleanScore;
                e.F6 = c.Verdict.FullScore;
                e.F7 = c.CleanRcs;
                e.F8 = c.FullRcs;
                TraceLog.Emit(ref e, null);
                return;
            }
        }
    }
}
