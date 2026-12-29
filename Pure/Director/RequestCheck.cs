namespace Nucleus.Pure.Director
{
    /// <summary>Inputs of the request check: risks read from the faction's risk map by the game side.</summary>
    public struct CheckInput
    {
        /// <summary>Worst cell on the planned route to the attack ring (outside the target area).</summary>
        public float RouteMax;

        /// <summary>Lowest risk on the attack ring around the target (the attack point).</summary>
        public float RingRisk;

        /// <summary>The same two with every suppressible (radar-guided) threat left out.</summary>
        public float RouteMaxSuppressed;
        public float RingRiskSuppressed;

        /// <summary>ALR of the mission's main role (<c>DirectorConfig.AlrOf</c>; defaults strike 0.42, SEAD / escort / CAP 0.65, intercept 1,
        /// transport 0.02, AWACS 0.08).</summary>
        public float Alr;

        /// <summary>The faction can field a SEAD (anti-radar missile) or SOJ (jammer) aircraft for the threats now or by a sortie.</summary>
        public bool SuppressionAvailable;
    }

    /// <summary>
    /// ROADMAP phase 5 item 3: risk over the target and along the route against the role's ALR. Under it — accept; over it but under
    /// it once the radar threats are suppressed, and suppression is available — SEAD first; otherwise reject. (F4 / BMS
    /// <c>MaxFlymissionThreat</c> / SEAD request, with NO's real constraint: only radar SAMs can be suppressed, IR SAMs cannot.)
    /// </summary>
    public static class RequestCheck
    {
        public const string ReasonUnderAlr = "under_alr";
        public const string ReasonSuppressible = "suppressible";
        public const string ReasonNoSuppression = "no_sead_aircraft";
        public const string ReasonUnsuppressible = "unsuppressible";

        public static CheckVerdict Check(in CheckInput c, out float risk, out float residual, out string reason)
        {
            risk = c.RouteMax > c.RingRisk ? c.RouteMax : c.RingRisk;
            residual = c.RouteMaxSuppressed > c.RingRiskSuppressed ? c.RouteMaxSuppressed : c.RingRiskSuppressed;
            if (residual > risk)
            {
                residual = risk;
            }
            if (risk <= c.Alr)
            {
                reason = ReasonUnderAlr;
                return CheckVerdict.Accept;
            }
            if (residual <= c.Alr)
            {
                if (c.SuppressionAvailable)
                {
                    reason = ReasonSuppressible;
                    return CheckVerdict.NeedSead;
                }
                reason = ReasonNoSuppression;
                return CheckVerdict.Reject;
            }
            reason = ReasonUnsuppressible;
            return CheckVerdict.Reject;
        }
    }
}
