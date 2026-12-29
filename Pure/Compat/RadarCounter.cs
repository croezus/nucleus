namespace Nucleus.Pure.Compat
{
    public enum RadarCounterAction : byte
    {
        None,
        Ecm,
        Chaff,
        Decoy,
    }

    /// <summary>One radar missile and what the aircraft has against it.</summary>
    public struct RadarCounterInput
    {
        /// <summary>The mod's usual ECM window for this missile (<c>DefeatPlanner.ShouldJam</c>).</summary>
        public bool EcmWindow;
        public bool InNotch;
        public bool HasEcm;
        /// <summary>Charge of the power supply, 0…1; NaN = unknown, taken as full.</summary>
        public float Charge;
        /// <summary>Time to impact, s; not above 0 or infinite = it does not close.</summary>
        public float Tti;
        /// <summary>Angle between the nose and the missile, deg.</summary>
        public float OffNoseDeg;
        public int ChaffAmmo;
        public int DecoyAmmo;
        public int ChaffUsed;
        public int DecoysUsed;
        public float SinceLastEject;
    }

    /// <summary>
    /// CE2: the countermeasure against a radar missile while CNO-EVIL runs: a decoy once, the ECM in the notch, else chaff. With the vanilla
    /// profile it is never asked. Pure.
    /// </summary>
    public static class RadarCounter
    {
        public static bool EcmAllowed(BalanceProfile p, bool inNotch, float charge)
            => (inNotch || !p.JamOnlyInNotch) && !(charge < p.EcmMinCharge);

        public static RadarCounterAction Choose(in RadarCounterInput i, BalanceProfile p)
        {
            bool closing = i.Tti > 0f && i.Tti <= p.ChaffFromSeconds;
            bool mayEject = closing && i.SinceLastEject >= p.ChaffGapSeconds;
            if (mayEject && i.DecoyAmmo > 0 && i.DecoysUsed < p.DecoysPerMissile && i.OffNoseDeg > p.DecoyMinAngleDeg)
            {
                return RadarCounterAction.Decoy;
            }
            if (i.EcmWindow && i.HasEcm && EcmAllowed(p, i.InNotch, i.Charge))
            {
                return RadarCounterAction.Ecm;
            }
            if (mayEject && i.ChaffAmmo > 0 && i.ChaffUsed < p.ChaffPerMissile)
            {
                return RadarCounterAction.Chaff;
            }
            return RadarCounterAction.None;
        }
    }
}
