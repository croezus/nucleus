using System;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// What an aircraft launched for a raid carries (BZ3) and which aircraft that is. The weapons have to leave in one pass at close range,
    /// so standoff weapons and full pylons are worth nothing here, while an ECM pod is.
    /// </summary>
    public static class RaidLoadout
    {
        /// <summary>Between a main weapon and the self-defence missiles.</summary>
        public const float EcmPodScore = 13f;
        /// <summary>With so many weapons aboard further external pylons stay empty.</summary>
        public const int EnoughArads = 4;
        public const int EnoughAg = 8;
        public const int EnoughRadarAa = 6;
        public const int IrMissiles = 2;
        /// <summary>A slower aircraft that is not stealthy does not get through, m/s.</summary>
        public const float MinSpeed = 245f;

        public static bool IsRaid(LoadoutArchetype a) => a == LoadoutArchetype.RaidLow || a == LoadoutArchetype.RaidAir;

        public static LoadoutArchetype For(RaidKind kind) => RaidPolicy.IsAir(kind) ? LoadoutArchetype.RaidAir : LoadoutArchetype.RaidLow;

        /// <summary>Factor on the ordinary score of a mount, 0 = the pylon is better empty.</summary>
        public static float Factor(in WeaponFacts w, in Capability mount, LoadoutArchetype archetype, StrikeKind kind, in Capability current)
        {
            if (mount.Radome || w.IsExternalGunpod)
            {
                return 0f;
            }
            if (w.Gun)
            {
                return 1f;
            }
            return archetype == LoadoutArchetype.RaidAir ? AirFactor(in w, in mount, in current) : LowFactor(in w, in mount, kind, in current);
        }

        private static float AirFactor(in WeaponFacts w, in Capability mount, in Capability current)
        {
            if (mount.AgStores > 0 || mount.ArmStores > 0 || mount.AaStores <= 0)
            {
                return 0f;
            }
            if (mount.IrAaStores > 0)
            {
                // The second shot, close in: two are enough, and they come before further radar missiles.
                return current.IrAaStores >= IrMissiles ? 0f : current.MedAaStores + current.LongAaStores >= 2 ? 6f : 1f;
            }
            if (!w.IsInternalBay && current.MedAaStores + current.LongAaStores >= EnoughRadarAa)
            {
                return 0f;
            }
            return mount.MedAaStores > 0 ? 1.6f : 0.8f;
        }

        private static float LowFactor(in WeaponFacts w, in Capability mount, StrikeKind kind, in Capability current)
        {
            if (mount.ArmStores > 0)
            {
                return !w.IsInternalBay && current.ArmStores >= EnoughArads ? 0f : 1.2f;
            }
            if (mount.AgStores <= 0)
            {
                return mount.AaStores > 0 && current.AaStores >= IrMissiles ? 0f : 1f;
            }
            if (!w.IsInternalBay && current.AgStores + current.ArmStores >= EnoughAg)
            {
                return 0f;
            }
            if (w.OverHorizon)
            {
                return 0.3f; // it would not need a raid
            }
            if (w.IsGravityBomb)
            {
                // The ordinary score takes a bomb run over a SAM for suicide; here the bombs have to be heavy enough for the target.
                return w.HeavyYield && (kind == StrikeKind.Fortified || kind == StrikeKind.AntiShip) ? 4f : 0.5f;
            }
            if (w.GlideBomb)
            {
                return 0.35f; // no range from low level
            }
            return w.HasMotor && !w.LaserGuided ? (w.Speed >= 420f ? 1.9f : 1.6f) : 0.6f;
        }

        /// <summary>
        /// How well the aircraft suits a raid whose target pays for one of up to <paramref name="maxHull"/> $M; 0 = not at all. The cheaper one,
        /// a drone above all, goes first.
        /// </summary>
        public static float AircraftFactor(float hull, float maxHull, in AirframeKinematics k)
        {
            if (hull <= 0f || hull > maxHull || k.IsHelo || k.IsSupportAirframe || (k.Known && k.MaxSpeed < MinSpeed && !k.IsStealth))
            {
                return 0f;
            }
            return (float)Math.Sqrt(Math.Min(4f, maxHull / hull)) * (k.IsStealth ? 1.25f : 1f);
        }
    }
}
