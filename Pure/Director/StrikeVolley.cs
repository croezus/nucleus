using System;
using Nucleus.Pure.Tactics;

namespace Nucleus.Pure.Director
{
    /// <summary>
    /// What a load of over-horizon missiles does in one sortie: how many targets it covers and how many it is expected to destroy, given the
    /// air defence there (tracker #108). The director used to value 20 cruise missiles about the same as two.
    /// </summary>
    public static class StrikeVolley
    {
        /// <summary>Vanilla gives one salvo at most 16 targets.</summary>
        public const int MaxTargets = 16;

        /// <summary>Known targets this near to the strike's target count for the volley, m.</summary>
        public const float Radius = 20000f;

        /// <summary>From this many known targets a full load of cruise missiles is worth taking against soft targets too.</summary>
        public const int ManyTargets = 6;

        /// <summary>Best multiplier of a strike loadout, reached at <see cref="FullKills"/> expected kills.</summary>
        public const float MaxFactor = 1.40f;
        private const float FullKills = 6f;

        /// <summary>With this many aircraft of the type up the volley earns it no extra score, so bombers do not crowd out the other strikers.</summary>
        public const int FavouredPerType = 2;

        private const float ShotRange = 0.4f; // share of the maximum range a typical shot is fired at

        public static int RoundsPerTarget(in TargetProfile target)
            => RocketSalvo.CruiseRounds(target.RadarSamCount + target.IrSamCount + target.PointDefCount + target.LaserAdCount, target.TargetHardened);

        public static int Targets(in TargetProfile target)
            => Math.Max(1, Math.Min(MaxTargets, Math.Max(target.TargetsInReach, target.ClusterSize)));

        /// <summary>Missiles that find a target there.</summary>
        public static int UsefulRounds(in TargetProfile target) => Targets(in target) * RoundsPerTarget(in target);

        /// <summary>Targets the missiles of <paramref name="cap"/> can be shared among (0 without over-horizon missiles).</summary>
        public static int Engaged(in Capability cap, in TargetProfile target)
            => cap.OverHorizonStores <= 0 ? 0
                : Math.Max(1, Math.Min(Targets(in target), cap.OverHorizonStores / RoundsPerTarget(in target)));

        public static float ExpectedKills(in Capability cap, in TargetProfile target)
        {
            int engaged = Engaged(in cap, in target);
            if (engaged == 0)
            {
                return 0f;
            }
            int rounds = cap.OverHorizonStores;
            var shot = new AgShotPkInput
            {
                Range = ShotRange,
                MaxRange = 1f,
                MunitionSpeed = cap.OverHorizonSpeedSum / rounds,
                MunitionRcs = cap.OverHorizonRcsSum / rounds,
                HasMotor = true,
                OverHorizon = true,
                Ballistic = cap.BallisticStores * 2 > rounds,
                BallisticDefence = target.BallisticDefence,
                SalvoRounds = rounds,
                TargetMobile = target.TargetMobile,
                RadarSamCovering = target.RadarSamCount,
                IrSamCovering = target.IrSamCount,
                PointDefCovering = target.PointDefCount,
                LaserAdCovering = target.LaserAdCount,
                SuppressedBySead = target.SuppressedBySead,
            };
            float pk = AgShotPk.Evaluate(in shot).Pk;
            return engaged * (1f - (float)Math.Pow(1f - pk, rounds / (float)engaged));
        }

        /// <summary>Multiplier of a strike loadout for its volley: 1 for up to one expected kill, <see cref="MaxFactor"/> at most.</summary>
        public static float Factor(float expectedKills)
        {
            float x = (expectedKills - 1f) / (FullKills - 1f);
            return 1f + (MaxFactor - 1f) * Math.Max(0f, Math.Min(1f, x));
        }

        /// <summary>The missiles are fired from outside every known air defence of the target.</summary>
        public static bool OutrangesDefence(in Capability cap, in TargetProfile target, float threatRange)
            => cap.OverHorizonStores > 0
                && cap.StandoffAgRange >= 1.1f * Math.Max(threatRange, Math.Max(target.MaxRadarSamRange, target.MaxIrSamRange));
    }
}
