using System;

namespace Nucleus.Pure.Risk
{
    public enum SeadPopUpPhase : byte
    {
        /// <summary>No pop-up: another profile, or this one was given up.</summary>
        Off,
        /// <summary>Low, on the way to the launch point.</summary>
        Approach,
        /// <summary>Up to the height that sees the radar.</summary>
        Climb,
        /// <summary>At that height, toward the radar until the salvo is out.</summary>
        Shoot,
        /// <summary>The salvo is out: down and away.</summary>
        Leave,
    }

    public struct SeadPopUpInput
    {
        /// <summary>Distances to the launch point, to the radar, and between the two, m.</summary>
        public float ToPoint;
        public float ToRadar;
        public float PointDistance;
        public float SelfMsl;
        public float NeedMsl;
        /// <summary>The radar is in line of sight and within the missile's range.</summary>
        public bool Seen;
        public double Now;
    }

    /// <summary>
    /// SP1: how a fighter launches its anti-radar missiles. It stays low on the way in and climbs just before its launch point
    /// (<see cref="SeadLaunchPoint"/>), so that it has the height that sees the radar when it gets there; no waiting at the point.
    /// </summary>
    public sealed class SeadPopUp
    {
        /// <summary>Climb of a loaded fighter at full power as height over distance.</summary>
        public const float ClimbSlope = 0.3f;
        /// <summary>The steepest climb ordered, deg; above <see cref="ClimbSlope"/>, so that the height is reached before the point.</summary>
        public const float MaxClimbDeg = 20f;
        private const float ClimbMargin = 2000f;
        /// <summary>Longest time up without seeing the radar, s.</summary>
        public const float MaxBlindSeconds = 90f;

        /// <summary>A bot that still does not see the radar at this share of the point's distance turns away: its missiles are near.</summary>
        public const float BlindCloseShare = 0.75f;

        private double _climbSince;

        public SeadPopUpPhase Phase { get; private set; }
        public bool GaveUp { get; private set; }
        /// <summary>The launch height is held (or climbed to) now.</summary>
        public bool HoldsHeight => Phase == SeadPopUpPhase.Climb || Phase == SeadPopUpPhase.Shoot;

        /// <summary>A fighter on SEAD with long-range anti-radar missiles; a big aircraft has <see cref="AltBandPolicy.IsHighSead"/>.</summary>
        public static bool Applies(bool isPlane, bool seadRole, int aradStores, float weaponRange, float maxRadius)
            => isPlane && seadRole && aradStores > 0 && maxRadius < AltBandPolicy.HeavyMinRadius && AttackCommit.IsStandoffArad(weaponRange, true);

        /// <summary>How far before the point the climb of <paramref name="gain"/> metres starts, m.</summary>
        public static float ClimbDistance(float gain) => Math.Max(0f, gain) / ClimbSlope + ClimbMargin;

        public SeadPopUpPhase Next(in SeadPopUpInput i)
        {
            if (GaveUp)
            {
                return Phase = SeadPopUpPhase.Off;
            }
            if (!HoldsHeight)
            {
                if (!i.Seen && i.ToRadar > i.PointDistance && i.ToPoint > ClimbDistance(i.NeedMsl - i.SelfMsl))
                {
                    return Phase = SeadPopUpPhase.Approach;
                }
                _climbSince = i.Now;
                Phase = SeadPopUpPhase.Climb;
            }
            if (i.Seen)
            {
                return Phase = SeadPopUpPhase.Shoot;
            }
            if (i.Now - _climbSince > MaxBlindSeconds || (Phase == SeadPopUpPhase.Shoot && i.ToRadar < i.PointDistance * BlindCloseShare))
            {
                GaveUp = true;
                return Phase = SeadPopUpPhase.Off;
            }
            return Phase = SeadLaunchPoint.HighEnough(i.SelfMsl, i.NeedMsl, Phase == SeadPopUpPhase.Shoot) ? SeadPopUpPhase.Shoot : SeadPopUpPhase.Climb;
        }

        public void Leave() => Phase = SeadPopUpPhase.Leave;

        public void Reset()
        {
            Phase = SeadPopUpPhase.Off;
            GaveUp = false;
            _climbSince = 0.0;
        }
    }
}
