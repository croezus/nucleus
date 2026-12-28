using System.Collections.Generic;
using Nucleus.AI.Risk;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// The faction tracking database sorted once per <see cref="RefreshSeconds"/> for all bots of a side: enemy aircraft, missiles, surface
    /// air defence and everything with a radar. Holds references only: whether a unit still lives, where it is and what it does is read by
    /// the caller at the moment of use, so an answer is never older than the database itself; a contact spotted since the last pass joins
    /// with the next one. The lists keep the database's order. Neutral units (no HQ) are in, as the readers differ about them.
    /// </summary>
    internal sealed class FactionPicture
    {
        public const float RefreshSeconds = 0.25f;

        internal struct Entry<T> where T : Unit
        {
            public T Unit;
            public TrackingInfo Info;
        }

        private static readonly Dictionary<FactionHQ, FactionPicture> Pictures = new Dictionary<FactionHQ, FactionPicture>(4);
        private static readonly FactionPicture Empty = new FactionPicture();

        public readonly List<Entry<Aircraft>> Aircraft = new List<Entry<Aircraft>>(64);
        public readonly List<Entry<Missile>> Missiles = new List<Entry<Missile>>(64);

        /// <summary>Surface units that can shoot at aircraft or missiles (SAM, gun, laser).</summary>
        public readonly List<Entry<Unit>> AirDefence = new List<Entry<Unit>>(64);

        /// <summary>Aircraft, missiles and surface units with a radar, all in the database's order: what a jammer or a laser may care about.</summary>
        public readonly List<Entry<Unit>> AirAndRadars = new List<Entry<Unit>>(128);

        private float _at = float.NegativeInfinity;

        public static void ResetScene() => Pictures.Clear();

        /// <summary>The side's picture, at most <see cref="RefreshSeconds"/> old. Never null.</summary>
        public static FactionPicture Of(FactionHQ hq)
        {
            if (hq == null || hq.trackingDatabase == null)
            {
                return Empty;
            }
            if (!Pictures.TryGetValue(hq, out FactionPicture p))
            {
                p = new FactionPicture();
                Pictures[hq] = p;
            }
            float now = Time.timeSinceLevelLoad;
            if (now - p._at >= RefreshSeconds || now < p._at)
            {
                p._at = now;
                p.Rebuild(hq);
            }
            return p;
        }

        private void Rebuild(FactionHQ hq)
        {
            Aircraft.Clear();
            Missiles.Clear();
            AirDefence.Clear();
            AirAndRadars.Clear();
            foreach (KeyValuePair<PersistentID, TrackingInfo> item in hq.trackingDatabase)
            {
                TrackingInfo info = item.Value;
                if (info == null || !info.TryGetUnit(out Unit unit) || unit == null || unit.disabled || unit.NetworkHQ == hq)
                {
                    continue;
                }
                if (unit is Aircraft aircraft)
                {
                    Aircraft.Add(new Entry<Aircraft> { Unit = aircraft, Info = info });
                }
                else if (unit is Missile missile)
                {
                    Missiles.Add(new Entry<Missile> { Unit = missile, Info = info });
                }
                else
                {
                    if (AirDefenceTypes.Of(unit).Length > 0 || HasLaser(unit))
                    {
                        AirDefence.Add(new Entry<Unit> { Unit = unit, Info = info });
                    }
                    if (unit.radar == null)
                    {
                        continue;
                    }
                }
                AirAndRadars.Add(new Entry<Unit> { Unit = unit, Info = info });
            }
        }

        private static bool HasLaser(Unit unit)
        {
            List<WeaponStation> stations = unit.weaponStations;
            for (int i = 0; stations != null && i < stations.Count; i++)
            {
                WeaponInfo w = stations[i] != null ? stations[i].WeaponInfo : null;
                if (w != null && w.energy && !w.jammer)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
