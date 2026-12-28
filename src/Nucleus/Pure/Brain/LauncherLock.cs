namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Whether a radar-guided missile in flight still needs its launcher's radar support:
    /// an ARH missile flies mid-course on datalink with its seeker passive (<c>Missile.SeekerMode.passive</c> = 3)
    /// until terminal pitbull; a SARH missile rides the launcher's illumination for the whole flight. Pure: no Unity types.
    /// </summary>
    public static class LauncherLock
    {
        /// <summary><c>Missile.SeekerMode.passive</c>.</summary>
        public const byte Passive = 3;

        public static bool Holds(string seekerType, byte seekerMode)
        {
            if (seekerType == "SARH")
            {
                return true;
            }
            return seekerType == "ARH" && seekerMode == Passive;
        }
    }
}
