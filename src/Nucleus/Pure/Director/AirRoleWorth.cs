using System;
using Nucleus.Pure.Brain;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// <see cref="FightWorth"/> for the director: which aircraft may be sent to an air fight, and how much risk its price allows.
    /// Prices are relative to the median combat type; 0 = unknown or switched off, then nothing changes.
    /// </summary>
    public static class AirRoleWorth
    {
        /// <summary>Fit of a cheap aircraft whose only weapons are a few short missiles: it fills a free slot, any real fighter goes first.</summary>
        public const float DisposableFit = 0.5f;
        public const float MinFactor = 0.2f;
        public const float MinHullAlrMultiplier = 0.80f;
        public const float MaxHullAlrMultiplier = 1.10f;

        public static bool IsAirRole(MissionType role) => role == MissionType.Cap || role == MissionType.Escort || role == MissionType.Intercept;

        /// <summary>
        /// Fit of an aircraft <see cref="Capability.Fit(MissionType, float)"/> refuses for an air role: no more expensive than the median
        /// type, nothing but A-A missiles aboard, and those worth a fight against a typical fighter. 0 = refused, also with
        /// <paramref name="shortMissilesRtb"/> for an aircraft that goes home with these missiles (<see cref="FightWorth.ShortMissilesOnly"/>).
        /// </summary>
        public static float FallbackFit(MissionType role, in Capability cap, in AirframeKinematics kin, float relativeCost,
            bool shortMissilesRtb = true)
        {
            if (!IsAirRole(role) || relativeCost <= 0f || relativeCost > 1f || !kin.Known || kin.IsHelo || kin.IsSupportAirframe
                || cap.AaStores <= 0 || cap.AgStores > 0 || cap.ArmStores > 0 || cap.Jammer || cap.Radome)
            {
                return 0f;
            }
            FightSide own = SideOf(in cap, in kin, relativeCost);
            if (shortMissilesRtb && FightWorth.ShortMissilesOnly(in own))
            {
                return 0f;
            }
            return FightWorth.BestAgainstTypical(in own, PriceScale) >= FightWorth.DefaultMinRatio ? DisposableFit : 0f;
        }

        /// <summary>
        /// 0.2…1: how well the price and the airframe go with the missiles aboard. An intercept may be fought from far, a CAP or an escort
        /// also ends in visual range.
        /// </summary>
        public static float Factor(MissionType role, in Capability cap, in AirframeKinematics kin, float relativeCost)
        {
            if (!IsAirRole(role) || relativeCost <= 0f || !kin.Known || cap.AaStores <= 0)
            {
                return 1f;
            }
            FightSide own = SideOf(in cap, in kin, relativeCost);
            float best = Scale(FightWorth.BestAgainstTypical(in own, PriceScale));
            return role == MissionType.Intercept ? best : 0.5f * (best + Scale(FightWorth.AgainstTypical(in own, PriceScale, false)));
        }

        /// <summary>ALR multiplier for the price of the hull: 1.10 for a very cheap one, 1 at the median, 0.80 from about 5.7 times the median.</summary>
        public static float HullAlrMultiplier(MissionType role, float relativeCost)
        {
            if (relativeCost <= 0f || (role != MissionType.Strike && !IsAirRole(role)))
            {
                return 1f;
            }
            if (relativeCost <= 1f)
            {
                return 1f + (MaxHullAlrMultiplier - 1f) * (1f - relativeCost);
            }
            float t = Math.Min(1f, (float)Math.Log(relativeCost, 2.0) / 2.5f);
            return 1f - (1f - MinHullAlrMultiplier) * t;
        }

        // Relative prices times this stay clear of the lower price limit in FightWorth.
        private const float PriceScale = 100f;

        private static float Scale(float ratio) => MinFactor + (1f - MinFactor) * Math.Max(0f, Math.Min(1f, ratio));

        private static FightSide SideOf(in Capability cap, in AirframeKinematics kin, float relativeCost)
        {
            bool gun = kin.HasInternalGun || cap.GunRange > 0f;
            return new FightSide
            {
                Agility = FightWorth.Agility(kin.TurnRate, kin.ThrustWeight, kin.MaxSpeed, gun),
                Missiles = cap.AaStores,
                BvrMissiles = cap.MedAaStores + cap.LongAaStores,
                Reach = cap.AaRange,
                Gun = gun,
                Value = relativeCost * PriceScale,
            };
        }
    }
}
