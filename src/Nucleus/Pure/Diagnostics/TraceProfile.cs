namespace Nucleus.Pure.Diagnostics
{
    /// <summary>
    /// Trace verbosity profile:
    /// <list type="bullet">
    /// <item><c>Audit</c>: default for full matches. Captures all lifecycle, Director, RiskMap, missile, mode/profile
    /// transitions, sortie scorecards, anomalies, bookmarks, and anomaly/bookmark recorder dumps while suppressing
    /// high-frequency perception. V8: <c>brain_fight</c> and <c>flight_assist</c> stay in, so a fight against a player can be read from
    /// a normal match (<c>FightTrace</c> writes only close fights and fights against a player in this profile).</item>
    /// <item><c>Dogfight</c>: adds own-eyes perception (<c>see</c>/<c>lost</c>/<c>memory</c>/<c>gaze</c>) and
    /// every <c>brain_fight</c> / <c>ground_avoid</c> for 1v1/2v2 BFM tuning and headless test runs.</item>
    /// <item><c>Full</c>: emits every event uncapped.</item>
    /// </list>
    /// </summary>
    public enum TraceProfile
    {
        Audit = 0,
        Dogfight = 1,
        Full = 2,
    }

    public static class TraceEventFilter
    {
        public static bool Allows(TraceProfile profile, TraceKind kind)
        {
            if (profile == TraceProfile.Full)
            {
                return true;
            }
            if (profile == TraceProfile.Audit)
            {
                switch (kind)
                {
                    case TraceKind.See:
                    case TraceKind.Lost:
                    case TraceKind.Memory:
                    case TraceKind.Visual:
                    case TraceKind.Gaze:
                    case TraceKind.BrainAim:
                    case TraceKind.BrainRoll:
                    case TraceKind.GroundAvoid:
                    case TraceKind.Power:
                    case TraceKind.DirRequest:
                        return false;
                    default:
                        return true;
                }
            }
            // Dogfight profile: keep perception & BFM telemetry, drop only micro-aim and director request spam.
            switch (kind)
            {
                case TraceKind.BrainAim:
                    return false;
                default:
                    return true;
            }
        }
    }
}
