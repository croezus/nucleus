namespace Nucleus.Pure.Tactics
{
    /// <summary>
    /// Tracker #92: vanilla <c>UseMissiles</c> compares a stored nose angle with the weapon's limit. The stored angle is refreshed by the
    /// 1 s check only, which does not run while the brain flies, so the first frame back in vanilla fired at a target behind the aircraft.
    /// Pure C#, zero Unity dependencies.
    /// </summary>
    public static class LaunchAngle
    {
        /// <summary>
        /// True when vanilla would fire on its stored angle although the target is outside the weapon's limit now.
        /// </summary>
        /// <param name="storedDeg">Vanilla's <c>targetAngle</c>.</param>
        /// <param name="liveDeg">Angle from the nose to the target's known position in this frame.</param>
        /// <param name="limitDeg">The weapon's <c>minAlignment</c>.</param>
        /// <param name="vanillaRefreshes">Vanilla computes the angle itself in the firing frame (weapon with a muzzle velocity).</param>
        public static bool IsStaleShot(float storedDeg, float liveDeg, float limitDeg, bool vanillaRefreshes)
        {
            return !vanillaRefreshes && storedDeg < limitDeg && liveDeg >= limitDeg;
        }
    }
}
