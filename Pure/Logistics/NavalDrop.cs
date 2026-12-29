using System;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Logistics
{
    /// <summary>
    /// Where supplies for a ship have to come down (NS1, tracker #93). A ship at sea takes only what is within the reach of the supply, looks
    /// once in 5 s and sails on at 16–20 m/s. A pallet (100 m) is lost as soon as it touches the water, so it goes onto the ship; a container
    /// (200 m) floats and goes in front of the bow. Fall times from the Tacview recording of 2026-12-23.
    /// </summary>
    public static class NavalDrop
    {
        public const float PalletReachMeters = 100f;
        public const float ContainerReachMeters = 200f;
        private const float PalletFallSpeed = 7f;
        private const float ContainerFallSpeed = 6.2f;
        private const float AheadMeters = 80f;
        /// <summary>A slower aircraft is still taking off or turning; it will be about this fast on the run.</summary>
        private const float MinRunSpeed = 40f;
        private const float MovingShipSpeed = 1f;
        private const float MinReleaseAlt = 140f;
        private const float MaxReleaseAlt = 240f;
        private const float SettleSeconds = 3f;
        private const float TurnBackRoomMeters = 800f;

        public static bool IsPallet(float reachMeters) => reachMeters < (PalletReachMeters + ContainerReachMeters) / 2f;

        /// <summary>From the ramp to the water.</summary>
        public static float FallSeconds(float altitudeMeters, float reachMeters)
        {
            return Math.Max(0f, altitudeMeters) / (IsPallet(reachMeters) ? PalletFallSpeed : ContainerFallSpeed);
        }

        /// <summary>Accepted distance of the landing point from the line through the target.</summary>
        public static float SideMeters(float reachMeters) => IsPallet(reachMeters) ? 40f : 80f;

        /// <summary>Accepted delay of the first release.</summary>
        public static float LateMeters(float reachMeters) => IsPallet(reachMeters) ? 60f : 120f;

        /// <summary>
        /// The point the supplies have to hit: where the ship is when they reach the water, a little further on for a container. It stands still
        /// while the ship keeps its course.
        /// </summary>
        public static XZ Aim(XZ aircraft, float speed, float altitudeMeters, XZ ship, XZ shipVelocity, float reachMeters)
        {
            double shipSpeed = Math.Sqrt(shipVelocity.X * shipVelocity.X + shipVelocity.Z * shipVelocity.Z);
            double ahead = shipSpeed > MovingShipSpeed && !IsPallet(reachMeters) ? AheadMeters / shipSpeed : 0.0;
            double falls = AirdropRun.ExitSeconds
                + FallSeconds(Math.Max(MinReleaseAlt, Math.Min(MaxReleaseAlt, altitudeMeters)), reachMeters);
            float run = Math.Max(MinRunSpeed, speed);
            XZ aim = ship;
            // The way to the point depends on the point; the aircraft is at least twice as fast as the ship, so this settles quickly.
            for (int i = 0; i < 8; i++)
            {
                double toRelease = Math.Max(0.0, XZ.Distance(aircraft, aim) - AirdropRun.Lead(run)) / run;
                double t = toRelease + falls + ahead;
                aim = new XZ(ship.X + shipVelocity.X * t, ship.Z + shipVelocity.Z * t);
            }
            return aim;
        }

        /// <summary>True while the run may still be turned towards a target that moved, before the first release.</summary>
        public static bool KeepAiming(float distanceMeters, float speed, float aimIndex)
        {
            return distanceMeters - AirdropRun.Lead(speed) - Math.Max(0f, aimIndex) * AirdropRun.SpacingSeconds * speed > SettleSeconds * speed;
        }

        /// <summary>True while an aircraft that missed still flies away, to have room for a new straight run.</summary>
        public static bool KeepsGoingAround(float distanceMeters, float runInMeters)
        {
            return distanceMeters < runInMeters + TurnBackRoomMeters;
        }
    }
}
