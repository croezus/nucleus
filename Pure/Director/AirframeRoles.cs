using System;
using System.Collections.Generic;

namespace Nucleus.Pure.Director
{
    /// <summary>Roles an aircraft type can be good at (phase 11, community item 4).</summary>
    public enum AirframeRole : byte
    {
        AirSuperiority,
        Interceptor,
        StrikeFighter,
        Attacker,
        StrategicBomber,
        Sead,
        Ew,
        Awacs,
        DeepStrike,
        AntiShip,
    }

    /// <summary>What a type can carry and how it flies, read once per scene from its prefab and loadouts (game side: AirframeCatalog).</summary>
    public struct AirframeFacts
    {
        public string Name;
        /// <summary>Most A-G stores one legal loadout carries (standard loadouts and the per-set best A-G mount), e.g. Scythes.</summary>
        public int MaxAg;
        public float AgRange;
        public int MaxAa;
        public float AaRange;
        public float ArmRange;
        public bool Jammer;
        public bool Radome;
        /// <summary>0.22.0: true when the aircraft can carry over-horizon / standoff A-G munitions (AShM-300, AGM-99, ALM-C450, Tusko-B, glide bombs).</summary>
        public bool HasStandoffAg;
        /// <summary>Most conventional long-range missiles one legal loadout carries (<see cref="Capability.VolleyStores"/>).</summary>
        public int MaxVolley;
        /// <summary>0.22.0: true when the aircraft has no internal gun (e.g. Alkyon AB-4, Darkreach) — discourages frontline CAP/Escort.</summary>
        public bool NoGun;
        /// <summary>0.22.0: clean prefab RCS (0 = unknown; &lt; 0.20 = stealth).</summary>
        public float CleanRcs;
        /// <summary>Corner speed / turning radius, rad/s: the sustained turn proxy.</summary>
        public float TurnRate;
        public float ThrustWeight;
        public float MaxSpeed;
        /// <summary>Unit value (<c>UnitDefinition.value</c>): the cost.</summary>
        public float Cost;
        /// <summary>Range on internal fuel at MIL, m (0 = unknown).</summary>
        public float RangeMil;
    }

    /// <summary>Role weights (0..1) of one type.</summary>
    public struct RoleWeights
    {
        public float AirSuperiority;
        public float Interceptor;
        public float StrikeFighter;
        public float Attacker;
        public float StrategicBomber;
        public float Sead;
        public float Ew;
        public float Awacs;
        public float DeepStrike;
        public float AntiShip;
        /// <summary>Cost relative to the median type (1 = median).</summary>
        public float RelativeCost;
        /// <summary>Long-range missiles it carries against the type that carries the most (SV7; 0 = none or unknown).</summary>
        public float Volley;
        /// <summary><see cref="StrategicBomber"/> for a loadout of long-range missiles: load and <see cref="Volley"/>, not price or slow turns (0 = unknown).</summary>
        public float VolleyBomber;

        public float Get(AirframeRole r)
        {
            switch (r)
            {
                case AirframeRole.AirSuperiority: return AirSuperiority;
                case AirframeRole.Interceptor: return Interceptor;
                case AirframeRole.StrikeFighter: return StrikeFighter;
                case AirframeRole.Attacker: return Attacker;
                case AirframeRole.StrategicBomber: return StrategicBomber;
                case AirframeRole.Sead: return Sead;
                case AirframeRole.Ew: return Ew;
                case AirframeRole.Awacs: return Awacs;
                case AirframeRole.DeepStrike: return DeepStrike;
                case AirframeRole.AntiShip: return AntiShip;
                default: return 0f;
            }
        }

        public void Set(AirframeRole r, float v)
        {
            switch (r)
            {
                case AirframeRole.AirSuperiority: AirSuperiority = v; break;
                case AirframeRole.Interceptor: Interceptor = v; break;
                case AirframeRole.StrikeFighter: StrikeFighter = v; break;
                case AirframeRole.Attacker: Attacker = v; break;
                case AirframeRole.StrategicBomber: StrategicBomber = v; VolleyBomber = 0f; break; // an override counts for missiles too
                case AirframeRole.Sead: Sead = v; break;
                case AirframeRole.Ew: Ew = v; break;
                case AirframeRole.Awacs: Awacs = v; break;
                case AirframeRole.DeepStrike: DeepStrike = v; break;
                case AirframeRole.AntiShip: AntiShip = v; break;
            }
        }

        /// <summary>The strongest role (for the startup table).</summary>
        public AirframeRole Best(out float weight)
        {
            AirframeRole best = AirframeRole.AirSuperiority;
            weight = -1f;
            for (int i = 0; i <= (int)AirframeRole.AntiShip; i++)
            {
                float w = Get((AirframeRole)i);
                if (w > weight)
                {
                    weight = w;
                    best = (AirframeRole)i;
                }
            }
            return best;
        }
    }

    /// <summary>Tuning of the role suitability in the sortie choice (config <c>Director.Roles</c>).</summary>
    public struct RoleTuning
    {
        /// <summary>Suitability multiplier of a strategic bomber on a contested strike (enemy air or radar SAMs at the target).</summary>
        public float BomberContested;
        /// <summary>Weight of the cost: score × 1 / (1 + weight · (relative cost − 1)) above the median.</summary>
        public float CostWeight;
        /// <summary>Lowest suitability a fitting type keeps (a poor type still flies when nothing better is in stock).</summary>
        public float Floor;

        public static RoleTuning Default => new RoleTuning { BomberContested = 0.15f, CostWeight = 0.3f, Floor = 0.1f };
    }

    /// <summary>
    /// Phase 11 (community item 4): roles per aircraft type from what it carries and how it flies, normalised against the other types in
    /// the mission (percentiles, so modded aircraft fit), and the suitability of a type for a mission.
    /// </summary>
    public static class AirframeRoles
    {
        public static string Name(AirframeRole r)
        {
            switch (r)
            {
                case AirframeRole.AirSuperiority: return "air_superiority";
                case AirframeRole.Interceptor: return "interceptor";
                case AirframeRole.StrikeFighter: return "strike_fighter";
                case AirframeRole.Attacker: return "attacker";
                case AirframeRole.StrategicBomber: return "strategic_bomber";
                case AirframeRole.Sead: return "sead";
                case AirframeRole.Ew: return "ew";
                case AirframeRole.Awacs: return "awacs";
                case AirframeRole.DeepStrike: return "deep_strike";
                case AirframeRole.AntiShip: return "anti_ship";
                default: return "?";
            }
        }

        public static bool TryParse(string s, out AirframeRole role)
        {
            for (int i = 0; i <= (int)AirframeRole.AntiShip; i++)
            {
                if (string.Equals(Name((AirframeRole)i), s, StringComparison.OrdinalIgnoreCase))
                {
                    role = (AirframeRole)i;
                    return true;
                }
            }
            role = AirframeRole.AirSuperiority;
            return false;
        }

        /// <summary>Role weights of every type in <paramref name="facts"/> (same order).</summary>
        public static void Score(IReadOnlyList<AirframeFacts> facts, List<RoleWeights> result)
        {
            result.Clear();
            int n = facts.Count;
            var ag = new float[n];
            var agRange = new float[n];
            var aa = new float[n];
            var aaRange = new float[n];
            var turn = new float[n];
            var tw = new float[n];
            var speed = new float[n];
            var cost = new float[n];
            var arm = new float[n];
            int maxVolley = 0;
            for (int i = 0; i < n; i++)
            {
                AirframeFacts f = facts[i];
                ag[i] = f.MaxAg;
                agRange[i] = f.AgRange;
                aa[i] = f.MaxAa;
                aaRange[i] = f.AaRange;
                turn[i] = f.TurnRate;
                tw[i] = f.ThrustWeight;
                speed[i] = f.MaxSpeed;
                cost[i] = f.Cost;
                arm[i] = f.ArmRange;
                maxVolley = Math.Max(maxVolley, f.MaxVolley);
            }
            float medianCost = Median(cost);
            for (int i = 0; i < n; i++)
            {
                AirframeFacts f = facts[i];
                float pAg = Percentile(ag, ag[i]);
                float pAgRange = Percentile(agRange, agRange[i]);
                float pAa = Percentile(aa, aa[i]);
                float pAaRange = Percentile(aaRange, aaRange[i]);
                float pTurn = Percentile(turn, turn[i]);
                float pTw = Percentile(tw, tw[i]);
                float pSpeed = Percentile(speed, speed[i]);
                float pCost = Percentile(cost, cost[i]);
                bool hasAg = f.MaxAg > 0;
                bool hasAa = f.MaxAa > 0;
                var w = new RoleWeights
                {
                    RelativeCost = medianCost > 0f ? f.Cost / medianCost : 1f,
                };
                // Fights aircraft: missiles, thrust, agility + speed (keeps heavy supersonic fighters like KR-67 Ifrit competitive).
                // Heavy gunless bombers (e.g. Alkyon AB-4) remain penalized for frontline CAP/Escort.
                float asBase = hasAa ? Mean(pAa, pAaRange, pTw, 0.5f * (pTurn + pSpeed)) : 0f;
                if (f.NoGun)
                {
                    asBase *= 0.35f;
                }
                else if (f.AaRange < Capability.AirRoleMinRange && f.MaxSpeed > 0f && f.MaxSpeed < 230f)
                {
                    asBase *= 0.25f;
                }
                else if (pTurn < 0.25f && pSpeed < 0.70f)
                {
                    asBase *= 0.65f;
                }
                w.AirSuperiority = asBase;
                // Catches aircraft: speed, missile reach, thrust (Alkyon AB-4 with Mach 2.5 + 16x Scimitar remains a potent long-range interceptor).
                w.Interceptor = hasAa && f.AaRange >= Capability.AirRoleMinRange ? Mean(pSpeed, pAaRange, pTw) : 0f;
                // Both: some A-G, strong A-A, agile and fast (survives a contested strike).
                float sfBase = hasAg && hasAa ? Mean(pAg, pAa, pTurn, pSpeed) * (f.NoGun ? 0.6f : 1f) : 0f;
                if (f.AaRange < Capability.AirRoleMinRange && f.MaxSpeed > 0f && f.MaxSpeed < 230f)
                {
                    sfBase *= 0.25f;
                }
                w.StrikeFighter = sfBase;
                // Many A-G stores, cheap, balanced with speed so slow turboprops do not outscore jets everywhere.
                w.Attacker = hasAg ? Mean(pAg, pAgRange, 0.5f * (1f - pCost) + 0.5f * pSpeed) : 0f;
                // The heaviest A-G load on a big, slow-turning, costly airframe: kept away from the front unless using standoff munitions.
                w.StrategicBomber = hasAg ? Mean(pAg, 1f - pTurn, pCost) * (pAg >= 0.5f ? 1f : 0.5f) : 0f;
                // SV7: with long-range missiles the number of them counts, not a high price and slow turns.
                w.Volley = maxVolley > 0 ? f.MaxVolley / (float)maxVolley : 0f;
                w.VolleyBomber = hasAg && w.Volley > 0f ? Mean(pAg, w.Volley) : 0f;
                w.Sead = f.ArmRange > 0f ? Mean(Percentile(arm, arm[i]), pSpeed) : 0f;
                // A jammer carrier; a heavy striker that can also hang a pod (Alkyon) is less of a dedicated jammer.
                w.Ew = f.Jammer ? 1f - 0.5f * pAg : 0f;
                // AWACS radar dome carrier (e.g. EW-25 Medusa with radome).
                w.Awacs = f.Radome ? 1f : 0f;
                // 0.22.0: Supersonic / stealth deep-strike interdictor (Alkyon AB-4, KR-67, FS-20, Darkreach with standoff).
                float stealthBonus = SortieChoice.IsStealthRcs(f.CleanRcs) ? 1f : 0.45f;
                w.DeepStrike = hasAg && (f.HasStandoffAg || f.AgRange >= 35000f) ? Mean(pSpeed, pAgRange, stealthBonus) : 0f;
                // 0.22.0: Anti-ship standoff missile carrier (Darkreach, Alkyon, Vortex, Ifrit, Medusa).
                w.AntiShip = hasAg && (f.HasStandoffAg || f.AgRange >= 35000f) ? Mean(pAg, pAgRange) : 0f;
                result.Add(w);
            }
        }

        public static float Suitability(in RoleWeights w, MissionType mission, bool contested, in RoleTuning t)
            => Suitability(in w, mission, contested, in t, StrikeKind.General, false);

        /// <summary>
        /// Suitability (0..1) of a type with <paramref name="w"/> for <paramref name="mission"/>. <paramref name="contested"/>: enemy air or
        /// radar SAMs at the target. <paramref name="standoffLoadout"/>: true when the loadout outranges the SAMs (lifts the BomberContested penalty).
        /// <paramref name="volleyLoadout"/>: it carries long-range missiles, so <see cref="RoleWeights.VolleyBomber"/> takes the place of the bomber weight.
        /// </summary>
        public static float Suitability(in RoleWeights w, MissionType mission, bool contested, in RoleTuning t, StrikeKind kind, bool standoffLoadout,
            bool volleyLoadout = false)
        {
            float s;
            float bomber = volleyLoadout && w.VolleyBomber > 0f ? w.VolleyBomber : w.StrategicBomber;
            switch (mission)
            {
                case MissionType.Cap:
                case MissionType.Escort:
                    s = Max(w.AirSuperiority, 0.8f * w.StrikeFighter, 0.55f * w.Interceptor);
                    break;
                case MissionType.Intercept:
                    s = Max(w.Interceptor, 0.9f * w.AirSuperiority, 0.7f * w.StrikeFighter);
                    break;
                case MissionType.Strike:
                    switch (kind)
                    {
                        case StrikeKind.AntiShip:
                            s = Max(w.AntiShip, w.DeepStrike, 0.85f * bomber);
                            break;
                        case StrikeKind.Fortified:
                        case StrikeKind.Standoff:
                            s = Max(w.DeepStrike, bomber, w.StrikeFighter);
                            break;
                        case StrikeKind.AntiArmor:
                            s = Max(w.Attacker, w.StrikeFighter, 0.4f * bomber);
                            break;
                        default:
                            s = Math.Max(Max(w.StrikeFighter, contested ? 0.55f * w.Attacker : w.Attacker, bomber), w.DeepStrike);
                            break;
                    }
                    if (contested && !standoffLoadout)
                    {
                        // A bomber also scores as an attacker (many stores), so the penalty follows how much of a bomber the type is,
                        // not which role wins: none below BomberFrom, full from BomberFull (smoothstep between).
                        // 0.22.0: lifted when the bomber carries standoff cruise missiles / glide bombs that outrange the air defence.
                        float x = Math.Max(0f, Math.Min(1f, (w.StrategicBomber - BomberFrom) / (BomberFull - BomberFrom)));
                        s *= 1f - (1f - t.BomberContested) * x * x * (3f - 2f * x);
                    }
                    break;
                case MissionType.Sead:
                    s = Max(w.Sead, 0.7f * w.StrikeFighter, 0f);
                    break;
                case MissionType.Soj:
                    s = Max(w.Ew, 0f, 0f);
                    break;
                case MissionType.Awacs:
                    s = Max(w.Awacs, 0f, 0f);
                    break;
                default:
                    return 1f;
            }
            s = Math.Max(s, t.Floor);
            return s / CostDivisor(w.RelativeCost, t.CostWeight);
        }

        /// <summary>
        /// An AWACS / jammer airframe (Medusa, Mercator), which never flies a strike (MS1). The Darkreach is a support airframe without a radome
        /// and stays a bomber; a modded fighter with a radar pod stays a fighter.
        /// </summary>
        public static bool NeverStrikes(in RoleWeights w, in AirframeKinematics k) => k.IsSupportAirframe && w.Awacs > 0f;

        /// <summary>What the price divides the suitability by: 1 up to the median price.</summary>
        public static float CostDivisor(float relativeCost, float costWeight)
            => relativeCost > 1f && costWeight > 0f ? 1f + costWeight * (relativeCost - 1f) : 1f;

        /// <summary>Share of values at or below <paramref name="v"/>, with the lowest value at 0 and the highest at 1 (one type → 1).</summary>
        public static float Percentile(float[] values, float v)
        {
            int n = values.Length;
            if (n <= 1)
            {
                return 1f;
            }
            int below = 0;
            int equal = 0;
            for (int i = 0; i < n; i++)
            {
                if (values[i] < v)
                {
                    below++;
                }
                else if (values[i] == v)
                {
                    equal++;
                }
            }
            // Ties share the midpoint of their rank range.
            float rank = below + (equal - 1) * 0.5f;
            return rank / (n - 1);
        }

        private static float Median(float[] values)
        {
            if (values.Length == 0)
            {
                return 0f;
            }
            var copy = (float[])values.Clone();
            Array.Sort(copy);
            int m = copy.Length / 2;
            return copy.Length % 2 == 1 ? copy[m] : 0.5f * (copy[m - 1] + copy[m]);
        }

        /// <summary>Bomber weight from which the contested-strike penalty starts, and at which it is full.</summary>
        public const float BomberFrom = 0.4f;
        public const float BomberFull = 0.75f;

        private static float Mean(float a, float b, float c) => (a + b + c) / 3f;

        private static float Mean(float a, float b, float c, float d) => (a + b + c + d) / 4f;

        private static float Mean(float a, float b) => (a + b) / 2f;

        private static float Max(float a, float b, float c) => Math.Max(a, Math.Max(b, c));
    }
}
