using System.Collections.Generic;

namespace Nucleus.Pure.Tactics
{
    /// <summary>
    /// Caps excessive vanilla laser-guided rocket salvos (e.g. AGR-18 Lynchpin, AGR-24 Kingpin) against soft/armored
    /// ground targets while preserving full salvos against air-defence units (SPAAG / IR SAM / radar SAM) and ships.
    /// Pure logic, zero game references.
    /// </summary>
    public static class RocketSalvo
    {
        public const float AirDefenceAntiAirThreshold = 0.30f;
        public const float HeavyTargetDamageTolerance = 1.5f;
        public const int SoftTargetMaxRockets = 2;
        public const int HeavyTargetMaxRockets = 3;
        public const int AirDefenceMaxRockets = 8;

        /// <summary>
        /// Returns the capped number of rockets to allocate to one target in a single laser-guided salvo.
        /// </summary>
        public static int CapAttacks(bool isLaserRocket, float targetAntiAir, float targetDamageTolerance, bool isShip, int rawAttacks)
        {
            if (!isLaserRocket || rawAttacks <= 1)
            {
                return rawAttacks;
            }
            if (isShip || targetAntiAir >= AirDefenceAntiAirThreshold)
            {
                return rawAttacks > AirDefenceMaxRockets ? AirDefenceMaxRockets : rawAttacks;
            }
            int cap = targetDamageTolerance >= HeavyTargetDamageTolerance ? HeavyTargetMaxRockets : SoftTargetMaxRockets;
            return rawAttacks > cap ? cap : rawAttacks;
        }

        /// <summary>
        /// Over-horizon missiles one target should get (tracker #108): one for a soft target nobody defends, so a volley hits many of them;
        /// two to four where air defence covers it or the target is hard.
        /// </summary>
        public static int CruiseRounds(int coveringAdCount, bool hardOrValuable)
        {
            int n = 1 + (hardOrValuable ? 1 : 0) + (coveringAdCount >= 3 ? 2 : coveringAdCount > 0 ? 1 : 0);
            return n > 4 ? 4 : n;
        }

        /// <summary>Strike missiles that reach at least this far (m) are shared out like over-horizon ones: the game does not mark the Tusko-B (60 km) as one.</summary>
        public const float VolleyMinRange = 40000f;

        /// <summary>Does <see cref="ShareCruise"/> share out this weapon? Anti-radar and nuclear missiles keep the vanilla salvo.</summary>
        public static bool IsVolleyMissile(bool overHorizon, bool missile, bool nuclear, float antiSurface, float antiRadar, float maxRange)
            => missile && !nuclear && (overHorizon || (maxRange >= VolleyMinRange && antiSurface >= 0.5f && antiRadar <= 0.25f));

        /// <summary>From this value ($M) a target gets the missiles of a hard one.</summary>
        public const float ValuableTarget = 30f;

        /// <summary>
        /// Missiles still to be fired at one target: <paramref name="rounds"/> less those on their way, but never fewer than the (capped)
        /// vanilla count, so the second shooter of a joint salvo adds its share.
        /// </summary>
        public static int CruiseNeed(int rounds, int vanillaCount, int onTheWay)
        {
            int left = rounds - onTheWay;
            return left > vanillaCount ? left : vanillaCount;
        }

        /// <summary>
        /// Shares <paramref name="ammo"/> missiles among targets listed by importance: each gets all it needs before the next one gets any.
        /// A target that needs two or more never gets a single missile while another one can be spared: the target before it gives one of three or
        /// more, or takes the single one; one missile left over at the end goes along with the last of them instead of being fired alone later.
        /// The result is written into <paramref name="wanted"/>.
        /// </summary>
        public static void ShareCruise(List<int> wanted, int ammo)
        {
            int several = -1; // the last target with two or more
            int single = -1;  // the target that needs more than the one missile left for it
            for (int i = 0; i < wanted.Count; i++)
            {
                int need = wanted[i];
                wanted[i] = need < ammo ? need : ammo;
                ammo -= wanted[i];
                if (wanted[i] >= 2)
                {
                    several = i;
                }
                else if (wanted[i] == 1 && need >= 2)
                {
                    single = i;
                }
            }
            if (several < 0)
            {
                return;
            }
            if (single >= 0)
            {
                bool spare = wanted[several] >= 3;
                wanted[several] += spare ? -1 : 1;
                wanted[single] = spare ? 2 : 0;
            }
            else if (ammo == 1)
            {
                wanted[several]++;
            }
        }

        public const int UndefendedSoftCruiseMax = 1;
        public const int UndefendedHardCruiseMax = 2;
        public const int UndefendedShipCruiseMax = 3;
        public const int DefendedCruiseHardCap = 10;

        /// <summary>
        /// Caps excessive vanilla over-horizon cruise missile salvos against undefended soft/static targets while
        /// preserving full saturation salvos against AD-defended targets and warships.
        /// </summary>
        public static int CapCruiseSalvo(
            bool isOverHorizon,
            bool isNuclear,
            bool isShip,
            bool isHardened,
            float targetDamageTolerance,
            int coveringAdCount,
            int rawAttacks)
        {
            if (!isOverHorizon || isNuclear || rawAttacks <= 1)
            {
                return rawAttacks;
            }
            int baseCap = isShip
                ? UndefendedShipCruiseMax
                : (isHardened || targetDamageTolerance >= HeavyTargetDamageTolerance
                    ? UndefendedHardCruiseMax
                    : UndefendedSoftCruiseMax);
            int cap = coveringAdCount > 0
                ? baseCap + 2 * coveringAdCount
                : baseCap;
            if (cap > DefendedCruiseHardCap)
            {
                cap = DefendedCruiseHardCap;
            }
            return rawAttacks > cap ? cap : rawAttacks;
        }

        /// <summary>One glide bomb is enough when its chance to get past the covering air defence is at least this.</summary>
        public const float GlideSingleShotSurvive = 0.70f;

        /// <summary>
        /// Glide bombs per ground vehicle in one release: one when no point defence or laser covers the target or the way to it
        /// (<paramref name="closeDefenceCount"/>) and a single bomb is likely to arrive; otherwise, and for air defence, the vanilla count.
        /// </summary>
        public static int CapGlideBombs(int rawAttacks, bool isAirDefence, int closeDefenceCount, float surviveAd)
        {
            if (rawAttacks <= 1 || isAirDefence || closeDefenceCount > 0 || surviveAd < GlideSingleShotSurvive)
            {
                return rawAttacks;
            }
            return 1;
        }
    }
}
