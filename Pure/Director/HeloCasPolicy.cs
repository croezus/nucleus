namespace Nucleus.Pure.Director
{
    /// <summary>Why a strike is or is not close support for an attack helicopter.</summary>
    public enum CloseCas : byte
    {
        /// <summary>An attack helicopter from this airbase should fly it.</summary>
        Close,
        Off,
        /// <summary>Not a strike on ground units: another role, a stratobombing, a ship, a building, a stand-off target.</summary>
        Task,
        RadarSam,
        Risk,
        Far,
    }

    /// <summary>
    /// CH1 (tracker #145): light ground targets near an own helibase belong to attack helicopters. The general score never gives them one:
    /// jets are worth several times more per sortie and lose little for distance.
    /// </summary>
    public static class HeloCasPolicy
    {
        public const float DefaultRange = 15000f;

        /// <summary>Highest <see cref="SortieDemand.EstimatedLossProb"/>: two IR SAMs, or one and enemy aircraft.</summary>
        public const float MaxLossProb = 0.30f;

        /// <summary>
        /// Free AI slots from which a helicopter may take off for such a target. It counts as a whole aircraft, so the limit is exceeded by
        /// half a slot at most, and nothing else starts until that is made up. Else every freed half slot goes to a UCAV.
        /// </summary>
        public const float MinFreeSlots = 0.5f;

        public static CloseCas Judge(in SortieDemand d, double distance, float range)
        {
            if (!(range > 0f))
            {
                return CloseCas.Off;
            }
            if (d.Role != MissionType.Strike || d.Stratobomb || (d.Kind != StrikeKind.AntiArmor && d.Kind != StrikeKind.General))
            {
                return CloseCas.Task;
            }
            if (d.TargetProfile.HasRadarSam && !d.TargetProfile.SuppressedBySead)
            {
                return CloseCas.RadarSam;
            }
            if (d.EstimatedLossProb > MaxLossProb)
            {
                return CloseCas.Risk;
            }
            return distance <= range ? CloseCas.Close : CloseCas.Far;
        }
    }
}
