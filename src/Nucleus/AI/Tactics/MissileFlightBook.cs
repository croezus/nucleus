using System;
using System.Collections.Generic;
using Nucleus.AI.Director;
using Nucleus.Pure.Director;
using UnityEngine;

namespace Nucleus.AI.Tactics
{
    /// <summary>
    /// Tracks air-to-ground missile flight times per weapon type: starts from <see cref="WeaponFacts.Speed"/> and refines
    /// with a running average of own launches that terminate near their surface target. Cleared in <c>NucleusPlugin.ResetAll()</c>.
    /// </summary>
    internal static class MissileFlightBook
    {
        private struct LaunchRecord
        {
            public string WeaponKey;
            public float LaunchDist;
            public uint TargetId;
        }

        private struct SpeedStats
        {
            public float SumSpeed;
            public int Count;
        }

        private const int MaxActiveRecords = 256;
        private const int MaxSamplesPerWeapon = 32;
        private const float NearTargetMeters = 150f;
        private const float MinValidFlightSeconds = 1.0f;

        private static readonly Dictionary<uint, LaunchRecord> Active = new Dictionary<uint, LaunchRecord>(64);
        private static readonly Dictionary<string, SpeedStats> Learned = new Dictionary<string, SpeedStats>(16, StringComparer.Ordinal);

        public static void Reset()
        {
            Active.Clear();
            Learned.Clear();
        }

        public static void OnLaunch(Aircraft shooter, Missile missile)
        {
            if (shooter == null || missile == null || missile.definition == null)
            {
                return;
            }
            if (!UnitRegistry.TryGetUnit(missile.targetID, out Unit target) || target == null
                || target is Aircraft || target is Missile)
            {
                return;
            }
            float dist = FastMath.Distance(shooter.GlobalPosition(), target.GlobalPosition());
            if (dist < 500f)
            {
                return;
            }
            string key = missile.definition.unitName;
            if (string.IsNullOrEmpty(key))
            {
                return;
            }
            if (Active.Count >= MaxActiveRecords)
            {
                Active.Clear();
            }
            Active[missile.persistentID.Id] = new LaunchRecord
            {
                WeaponKey = key,
                LaunchDist = dist,
                TargetId = target.persistentID.Id,
            };
        }

        public static void OnDeregister(Missile missile)
        {
            if (missile == null)
            {
                return;
            }
            uint mslId = missile.persistentID.Id;
            if (!Active.TryGetValue(mslId, out LaunchRecord rec))
            {
                return;
            }
            Active.Remove(mslId);
            float flightSec = missile.timeSinceSpawn;
            if (flightSec < MinValidFlightSeconds)
            {
                return;
            }
            bool endedNearTarget = false;
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = rec.TargetId }, out Unit target)
                || (object)target == null || target == null || target.disabled)
            {
                endedNearTarget = true;
            }
            else if (Vector3.Distance(missile.transform.position, target.transform.position) <= NearTargetMeters)
            {
                endedNearTarget = true;
            }
            if (!endedNearTarget)
            {
                return;
            }
            float effSpeed = Mathf.Clamp(rec.LaunchDist / flightSec, 50f, 3000f);
            if (!Learned.TryGetValue(rec.WeaponKey, out SpeedStats st))
            {
                st = new SpeedStats { SumSpeed = effSpeed, Count = 1 };
            }
            else if (st.Count < MaxSamplesPerWeapon)
            {
                st.SumSpeed += effSpeed;
                st.Count++;
            }
            else
            {
                float avg = st.SumSpeed / st.Count;
                st.SumSpeed = avg * (MaxSamplesPerWeapon - 1) + effSpeed;
                st.Count = MaxSamplesPerWeapon;
            }
            Learned[rec.WeaponKey] = st;
        }

        public static float EffectiveSpeed(WeaponInfo wi)
        {
            if (wi == null)
            {
                return 300f;
            }
            if (!string.IsNullOrEmpty(wi.weaponName) && Learned.TryGetValue(wi.weaponName, out SpeedStats st) && st.Count > 0)
            {
                return st.SumSpeed / st.Count;
            }
            if (wi.weaponPrefab != null && !string.IsNullOrEmpty(wi.weaponPrefab.name)
                && Learned.TryGetValue(wi.weaponPrefab.name, out SpeedStats pst) && pst.Count > 0)
            {
                return pst.SumSpeed / pst.Count;
            }
            WeaponFacts facts = CapabilityReader.Facts(wi, 1);
            return facts.Speed > 50f ? facts.Speed : 300f;
        }

        public static float EstimateFlightTime(WeaponInfo wi, float range)
        {
            if (range <= 0f)
            {
                return 0f;
            }
            return range / EffectiveSpeed(wi);
        }
    }
}
