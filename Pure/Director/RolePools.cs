using System;

namespace Nucleus.Pure.Director
{
    /// <summary>Pools the AI aircraft limit is split into (phase 11, community item 6).</summary>
    public enum Pool : byte
    {
        Defence,
        Offence,
        Flex,
    }

    /// <summary>Base split and posture shift of <see cref="RolePools"/> (config <c>Director.Pools</c>).</summary>
    public struct PoolTuning
    {
        public float Defence;
        public float Offence;
        public float Flex;
        /// <summary>Added to Defence (taken from Offence) in the defense posture; the reverse in offense.</summary>
        public float PostureShift;

        public static PoolTuning Default => new PoolTuning { Defence = 0.25f, Offence = 0.5f, Flex = 0.25f, PostureShift = 0.15f };
    }

    /// <summary>Slots per pool for one faction tick.</summary>
    public struct PoolCaps
    {
        public int Defence;
        public int Offence;
        public int Flex;
        /// <summary>Which pool the flex slots back (the one with the more urgent unmet demand).</summary>
        public Pool FlexTo;

        public int Of(Pool p) => p == Pool.Defence ? Defence : p == Pool.Offence ? Offence : Flex;
    }

    /// <summary>
    /// Phase 11 (community item 6): the AI limit is a budget split into defence / offence / flex by the faction's needs, not a fixed
    /// ratio. The posture shifts the base split; flex slots go to the pool whose unmet demand is more urgent. A pool counts the aircraft
    /// flying its missions plus pending sorties; a full pool spawns nothing more, but its aircraft in the air may still be diverted.
    /// </summary>
    public static class RolePools
    {
        public static Pool PoolOf(MissionType role)
        {
            switch (role)
            {
                case MissionType.Cap:
                case MissionType.Intercept:
                    return Pool.Defence;
                case MissionType.Strike:
                case MissionType.Sead:
                case MissionType.Soj:
                case MissionType.Escort:
                    return Pool.Offence;
                case MissionType.Awacs:
                default:
                    return Pool.Flex;
            }
        }

        /// <summary>
        /// As <see cref="PoolOf(MissionType)"/>, but the guard of an own AWACS or transport (<see cref="HvtPolicy.IsEscort"/>) is defence: it is
        /// launched against enemy fighters and mostly ends as an interceptor. Only the escort of a strike is offence.
        /// </summary>
        public static Pool PoolOf(MissionType role, bool hvtEscort)
        {
            return hvtEscort && role == MissionType.Escort ? Pool.Defence : PoolOf(role);
        }

        /// <summary>Up to this AI limit there is no split, only slots kept free for strikes, SEAD and AWACS.</summary>
        public const float SmallLimit = 6f;

        /// <summary>
        /// Small AI limit: whether defence (CAP, intercepts, guards of own HVTs) has all the slots it may take while a strike, SEAD or AWACS
        /// sortie waits.
        /// </summary>
        public static bool SmallLimitDefenceFull(float limit, int inDefence, bool othersWaiting)
        {
            return othersWaiting && inDefence >= Math.Max(2, (int)Math.Floor(limit) - 2);
        }

        /// <summary>
        /// The split of <paramref name="limit"/> AI slots. <paramref name="posture"/>: offense / defense / attrition.
        /// <paramref name="defenceUrgency"/> / <paramref name="offenceUrgency"/>: highest aged priority of each pool's unmet demand (0 = none).
        /// <paramref name="playerDefenceShift"/>: optional complementary fraction shifted from Offence toward Defence (70%) and Flex (30%)
        /// when human players are already covering offensive roles.
        /// </summary>
        public static PoolCaps Split(float limit, string posture, float defenceUrgency, float offenceUrgency, in PoolTuning t, float playerDefenceShift = 0f)
        {
            float d = Math.Max(0f, t.Defence);
            float o = Math.Max(0f, t.Offence);
            float f = Math.Max(0f, t.Flex);
            if (string.Equals(posture, "defense", StringComparison.OrdinalIgnoreCase))
            {
                float shift = Math.Min(o, t.PostureShift);
                d += shift;
                o -= shift;
            }
            else if (string.Equals(posture, "offense", StringComparison.OrdinalIgnoreCase))
            {
                float shift = Math.Min(d, t.PostureShift);
                o += shift;
                d -= shift;
            }
            if (playerDefenceShift > 0f && o > 0f)
            {
                float shift = Math.Min(o, playerDefenceShift);
                o -= shift;
                d += shift * 0.70f;
                f += shift * 0.30f;
            }
            float sum = d + o + f;
            if (sum <= 0f || limit <= 0f)
            {
                return default;
            }
            int total = (int)Math.Floor(limit);
            var caps = new PoolCaps
            {
                Defence = (int)Math.Floor(total * d / sum),
                Offence = (int)Math.Floor(total * o / sum),
            };
            // A small limit (TC: 4) would round a shifted pool to 0; from 3 slots each of defence / offence keeps one, taken from flex.
            if (total >= 3)
            {
                caps.Defence = Math.Max(caps.Defence, d > 0f ? 1 : 0);
                caps.Offence = Math.Max(caps.Offence, o > 0f ? 1 : 0);
            }
            caps.Flex = Math.Max(0, total - caps.Defence - caps.Offence);
            // Rounding down leaves the remainder in flex, so a side with a small AI limit still has slots for whichever pool needs them.
            caps.FlexTo = defenceUrgency > offenceUrgency ? Pool.Defence : Pool.Offence;
            return caps;
        }

        /// <summary>Whether a sortie for <paramref name="role"/> fits: its own pool has room, or the flex slots back it and have room.</summary>
        public static bool HasRoom(in PoolCaps caps, MissionType role, int inDefence, int inOffence, int inFlex) =>
            HasRoom(in caps, PoolOf(role), inDefence, inOffence, inFlex);

        /// <inheritdoc cref="HasRoom(in PoolCaps, MissionType, int, int, int)"/>
        public static bool HasRoom(in PoolCaps caps, Pool p, int inDefence, int inOffence, int inFlex)
        {
            int used = p == Pool.Defence ? inDefence : p == Pool.Offence ? inOffence : inFlex;
            if (used < caps.Of(p))
            {
                return true;
            }
            if (p == Pool.Flex)
            {
                return false;
            }
            // Overflow into flex: what both pools already overflowed counts against it (without its own, a pool grew past the flex slots).
            int over = Math.Max(0, inOffence - caps.Offence) + Math.Max(0, inDefence - caps.Defence);
            int flexFree = caps.Flex - inFlex - over;
            if (flexFree <= 0)
            {
                return false;
            }
            // The flex slots back the more urgent pool first; the other gets them only when that one has nothing waiting.
            return caps.FlexTo == p || flexFree > 1;
        }

        /// <summary>
        /// 0.22.5: <see cref="HasRoom(in PoolCaps, MissionType, int, int, int)"/>, then work-conserving: a full pool may borrow the
        /// unused slots of another pool that has no sortie waiting (<paramref name="defWaiting"/> / <paramref name="offWaiting"/>:
        /// open demand per pool), never above the total. A rigid split left 6 of 16 slots empty while an intercept waited
        /// (Domination 2026-11-26: Def 2/1, Off 3/10, Flex 5/5).
        /// </summary>
        public static bool HasRoom(in PoolCaps caps, MissionType role, int inDefence, int inOffence, int inFlex, int defWaiting, int offWaiting) =>
            HasRoom(in caps, PoolOf(role), inDefence, inOffence, inFlex, defWaiting, offWaiting);

        /// <inheritdoc cref="HasRoom(in PoolCaps, MissionType, int, int, int, int, int)"/>
        public static bool HasRoom(in PoolCaps caps, Pool p, int inDefence, int inOffence, int inFlex, int defWaiting, int offWaiting)
        {
            if (HasRoom(in caps, p, inDefence, inOffence, inFlex))
            {
                return true;
            }
            int total = caps.Defence + caps.Offence + caps.Flex;
            if (inDefence + inOffence + inFlex >= total)
            {
                return false;
            }
            bool fromOffence = p != Pool.Offence && offWaiting <= 0 && caps.Offence - inOffence > 0;
            bool fromDefence = p != Pool.Defence && defWaiting <= 0 && caps.Defence - inDefence > 0;
            return fromOffence || fromDefence;
        }
    }
}
