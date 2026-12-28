using System;

namespace Nucleus.Pure.Tactics
{
    /// <summary>Why a shot at a target is held back (battle-damage assessment, ROADMAP phase 2 "BDA hold").</summary>
    public enum BdaVerdict : byte
    {
        /// <summary>Free to shoot.</summary>
        Clear = 0,
        /// <summary>Our own missile detonated next to it a moment ago: look before shooting again.</summary>
        Hold = 1,
        /// <summary>Its pilot is out or the airframe is falling apart: do not shoot it.</summary>
        Out = 2,
    }

    /// <summary>
    /// One shooter's BDA holds: target id → time until which it does not shoot that target again. A few slots are enough (a bot
    /// has one target at a time; old holds expire on their own). Not shared between shooters: a wingman's hit is not our look.
    /// </summary>
    public sealed class BdaBook
    {
        public const int Slots = 8;

        private readonly uint[] _ids = new uint[Slots];
        private readonly float[] _until = new float[Slots];

        /// <summary>Starts (or extends) a hold on <paramref name="id"/> until <paramref name="until"/>.</summary>
        public void Hold(uint id, float until)
        {
            if (id == 0)
            {
                return;
            }
            int slot = 0;
            for (int i = 0; i < Slots; i++)
            {
                if (_ids[i] == id)
                {
                    _until[i] = Math.Max(_until[i], until);
                    return;
                }
                if (_until[i] < _until[slot])
                {
                    slot = i;
                }
            }
            _ids[slot] = id;
            _until[slot] = until;
        }

        public bool IsHeld(uint id, float now)
        {
            return HeldUntil(id) > now;
        }

        /// <summary>End of the hold on <paramref name="id"/>; negative infinity when none.</summary>
        public float HeldUntil(uint id)
        {
            if (id == 0)
            {
                return float.NegativeInfinity;
            }
            for (int i = 0; i < Slots; i++)
            {
                if (_ids[i] == id)
                {
                    return _until[i];
                }
            }
            return float.NegativeInfinity;
        }

        public void Release(uint id)
        {
            for (int i = 0; i < Slots; i++)
            {
                if (_ids[i] == id)
                {
                    _ids[i] = 0;
                    _until[i] = 0f;
                }
            }
        }

        public void Clear()
        {
            Array.Clear(_ids, 0, Slots);
            Array.Clear(_until, 0, Slots);
        }
    }

    /// <summary>The rules of the BDA hold (pure; the game side feeds the facts).</summary>
    public static class BdaRules
    {
        /// <summary>
        /// Does an own missile that ended at <paramref name="missDistance"/> from a still-flying target start a hold? NaN (no target,
        /// unknown) does not. A missile that detonated inside the hit radius probably damaged the target; vanilla only learns it when the
        /// pilot ejects (the AI checks every 5 s) or the unit is disabled, 1–3 s after the ejection starts.
        /// </summary>
        public static bool StartsHold(float missDistance, float hitRadius)
        {
            return !float.IsNaN(missDistance) && missDistance <= hitRadius;
        }

        /// <summary>V15: how long a look in a dogfight takes, s.</summary>
        public const float DogfightLookSeconds = 2.5f;

        /// <summary>
        /// V15: the look is over early in a dogfight: after <see cref="DogfightLookSeconds"/> nothing has come off the target
        /// (<paramref name="detachedThen"/> at the detonation, <paramref name="detachedNow"/>) and it still turns or drops flares. The full
        /// 8 s after a near miss at 17 m gave a player in ticket #80 the rest of the fight.
        /// </summary>
        public static bool StillFighting(bool inWvr, float seconds, float detachedThen, float detachedNow, bool manoeuvring)
        {
            return inWvr && manoeuvring && seconds >= DogfightLookSeconds && detachedNow <= detachedThen + 0.001f;
        }

        /// <summary>
        /// Out of the fight: the pilot has ejected (vanilla <c>Aircraft.HasEjected</c>; the unit stays enabled until the ejection
        /// sequence ends), more than <paramref name="wreckLimit"/> of the airframe is gone, or more than <paramref name="detachedLimit"/>
        /// (the vanilla AI's own ejection rule, 0.12) is gone for less than <paramref name="graceSeconds"/>. A vanilla AI pilot ejects
        /// within that time; an aircraft that still flies after it (a player, a bot below 40 m) is a target again (tracker #69).
        /// </summary>
        public static bool IsOut(bool ejected, float detachedRatio, float detachedLimit, float brokenSeconds, float graceSeconds, float wreckLimit)
        {
            if (ejected)
            {
                return true;
            }
            return IsBroken(detachedRatio, detachedLimit) && (detachedRatio > wreckLimit || brokenSeconds < graceSeconds);
        }

        /// <summary>More of the airframe is gone than the limit allows (0 = the parts do not count).</summary>
        public static bool IsBroken(float detachedRatio, float detachedLimit)
        {
            return detachedLimit > 0f && detachedRatio > detachedLimit;
        }

        public static BdaVerdict Judge(bool outOfFight, bool held)
        {
            return outOfFight ? BdaVerdict.Out : held ? BdaVerdict.Hold : BdaVerdict.Clear;
        }
    }
}
