using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>Why a stealth jet keeps its pylons empty or not (SX1).</summary>
    public enum StealthLoadoutReason : byte
    {
        /// <summary>The bays carry all the task needs, or the pylons would add nothing.</summary>
        BaysSuffice,
        /// <summary>No risk map: the price of the pylons is unknown.</summary>
        NoMap,
        /// <summary>The pylons add more than <see cref="StealthLoadoutPolicy.MaxExtraRisk"/>.</summary>
        TooRisky,
        /// <summary>The extra weapons do not outweigh the extra risk.</summary>
        NoGain,
        /// <summary>External stores: more weapons are worth the risk.</summary>
        MoreWeapons,
        /// <summary>A heavy bomber, and another type carries the big volleys (SV7): this one flies clean.</summary>
        BetterCarrier,
    }

    /// <summary>The clean and the full variant of one stealth jet for one task.</summary>
    public struct StealthLoadoutCase
    {
        /// <summary>Weapons the task needs (<see cref="StealthLoadoutPolicy.Need"/>).</summary>
        public float Need;
        /// <summary>Weapons for the role in the bays only, and with the pylons used.</summary>
        public int CleanStores;
        public int FullStores;
        public bool HasMap;
        /// <summary><see cref="StealthLoadoutPolicy.HasBetterVolleyCarrier"/>.</summary>
        public bool BetterCarrier;
        /// <summary>Highest kill probability on the way and at the launch point, with the radar cross-section of each variant.</summary>
        public float CleanRisk;
        public float FullRisk;
    }

    public struct StealthLoadoutVerdict
    {
        public bool External;
        public StealthLoadoutReason Reason;
        /// <summary>Chance to do the job times chance to survive.</summary>
        public float CleanScore;
        public float FullScore;
    }

    /// <summary>
    /// Bays only, or external stores as well, for a stealth jet (SX1, tracker #88): the chance to do the job (weapons carried against
    /// weapons needed) times the chance to survive (risk map with the radar cross-section of each variant). Clean wins ties.
    /// </summary>
    public static class StealthLoadoutPolicy
    {
        /// <summary>External stores must score this many times the clean variant.</summary>
        public const float MinGain = 1.10f;
        /// <summary>Kill probability the pylons may add at most, whatever they carry.</summary>
        public const float MaxExtraRisk = 0.25f;
        /// <summary>Points looked at between the airbase and the launch point.</summary>
        public const int RouteSamples = 8;
        private const float MissilesPerAircraft = 2f;
        private const float RoundsPerPointDefence = 2f;

        /// <summary>Roles the policy decides; the others keep their own rules for pods and anti-radar missiles.</summary>
        public static bool Covers(MissionType role) =>
            role == MissionType.Strike || role == MissionType.Cap || role == MissionType.Escort || role == MissionType.Intercept;

        public static int Stores(in Capability cap, MissionType role) => role == MissionType.Strike ? cap.AgStores : cap.AaStores;

        /// <summary>Weapons the task needs: one per target of the group (two if hardened) and those point defence shoots down, or two per enemy aircraft.</summary>
        public static float Need(MissionType role, in TargetProfile target, int enemyAircraft)
        {
            if (role != MissionType.Strike)
            {
                return MissilesPerAircraft * Math.Max(1, enemyAircraft);
            }
            return Math.Max(1, target.ClusterSize) * (target.TargetHardened ? 2f : 1f)
                + RoundsPerPointDefence * (target.PointDefCount + target.LaserAdCount);
        }

        /// <summary>Share of the missiles of the best carrier below which a heavy bomber leaves the big volleys to that type.</summary>
        public const float VolleyCarrierFrom = 0.75f;

        /// <summary>
        /// A heavy bomber on a strike, while another type carries many more long-range missiles (SV7, tracker #170): hanging missiles outside
        /// gives up its stealth for a load that type beats anyway. Also true while none of that type is available.
        /// </summary>
        public static bool HasBetterVolleyCarrier(MissionType role, in RoleWeights w) =>
            role == MissionType.Strike && w.StrategicBomber >= AirframeRoles.BomberFull && w.Volley > 0f && w.Volley < VolleyCarrierFrom;

        public static StealthLoadoutVerdict Decide(in StealthLoadoutCase c)
        {
            var v = new StealthLoadoutVerdict
            {
                CleanScore = Score(c.CleanStores, c.Need, c.CleanRisk),
                FullScore = Score(c.FullStores, c.Need, c.FullRisk),
            };
            if (c.CleanStores >= c.Need || c.FullStores <= c.CleanStores)
            {
                v.Reason = StealthLoadoutReason.BaysSuffice;
            }
            else if (c.BetterCarrier)
            {
                v.Reason = StealthLoadoutReason.BetterCarrier;
            }
            else if (!c.HasMap)
            {
                v.Reason = StealthLoadoutReason.NoMap;
            }
            else if (c.FullRisk - c.CleanRisk > MaxExtraRisk)
            {
                v.Reason = StealthLoadoutReason.TooRisky;
            }
            else if (v.FullScore < v.CleanScore * MinGain)
            {
                v.Reason = StealthLoadoutReason.NoGain;
            }
            else
            {
                v.External = true;
                v.Reason = StealthLoadoutReason.MoreWeapons;
            }
            return v;
        }

        private static float Score(int stores, float need, float risk)
        {
            float job = need > 0f ? Math.Min(1f, stores / need) : 1f;
            return job * (1f - Math.Max(0f, Math.Min(1f, risk)));
        }

        /// <summary>Highest risk on the straight way to the point <paramref name="standoff"/> m before the target.</summary>
        public static float RouteRisk(RiskGrid grid, XZ from, XZ target, float standoff, int band, RiskMask mask)
        {
            double dist = XZ.Distance(from, target);
            double end = dist > 1.0 ? Math.Max(0.0, dist - Math.Max(0f, standoff)) / dist : 0.0;
            float worst = 0f;
            for (int i = 1; i <= RouteSamples; i++)
            {
                double t = end * i / RouteSamples;
                worst = Math.Max(worst, grid.RiskAt(from.X + (target.X - from.X) * t, from.Z + (target.Z - from.Z) * t, band, mask));
            }
            return worst;
        }
    }
}
