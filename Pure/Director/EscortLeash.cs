namespace Nucleus.Pure.Director
{
    public struct EscortLeashInput
    {
        /// <summary>Still on the way to the rendezvous; the ward is then only the live lead.</summary>
        public bool Ingress;
        /// <summary>Distance from the escort to the bandit, m.</summary>
        public float ToSelf;
        /// <summary>The bandit's nose is on the escort.</summary>
        public bool Hot;
        /// <summary>The bandit locks the escort or has a missile on it.</summary>
        public bool Attacks;
        public bool HasWard;
        /// <summary>Distance from the bandit to the ward, m, and how fast it closes on it, m/s.</summary>
        public float ToWard;
        public float WardClosure;
        /// <summary>Distance from the escort to the ward, m.</summary>
        public float SelfToWard;
        /// <summary>The escort fights this bandit already.</summary>
        public bool InFight;
        /// <summary>An own missile at this bandit still needs the escort's radar.</summary>
        public bool SupportsMissile;

        public float SelfDefence;
        public float Tether;
        /// <summary>No new bandit is taken farther than this from the ward, m.</summary>
        public float NewFightLeash;
        /// <summary>A fight is broken off farther than this from the ward, m.</summary>
        public float FightLeash;
    }

    /// <summary>
    /// EL1: which bandits an escort may fight. The ward is the aircraft it protects (strike lead or HVT), without a live one its anchor.
    /// </summary>
    public static class EscortLeash
    {
        public const float DefaultNewFightLeash = 15000f;
        public const float DefaultFightLeash = 20000f;
        /// <summary>A bandit this close to the ward threatens it whatever its course, m.</summary>
        public const float WardThreatRadius = 20000f;
        /// <summary>Farther away it must close on the ward at least this fast, m/s.</summary>
        public const float ClosingSpeed = 40f;
        /// <summary>A bandit this close is fought wherever the escort is: turning away would show it the tail, m.</summary>
        public const float CloseFight = 8000f;

        public static bool Allows(in EscortLeashInput inp)
        {
            if (inp.Ingress)
            {
                return inp.ToSelf <= inp.SelfDefence || (inp.HasWard && inp.ToWard <= WardThreatRadius);
            }
            if (!inp.HasWard || inp.ToSelf <= CloseFight || (inp.InFight && inp.SupportsMissile))
            {
                return true;
            }
            if (inp.SelfToWard > (inp.InFight ? inp.FightLeash : inp.NewFightLeash))
            {
                return false;
            }
            return inp.Attacks
                || (inp.Hot && inp.ToSelf <= inp.SelfDefence)
                || inp.ToWard <= WardThreatRadius
                || (inp.ToWard <= inp.Tether && inp.WardClosure >= ClosingSpeed);
        }
    }
}
