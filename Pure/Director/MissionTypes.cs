using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>Mission (and package role) types of the faction director (ROADMAP phase 5).</summary>
    public enum MissionType : byte
    {
        None,
        /// <summary>Attack a ground target.</summary>
        Strike,
        /// <summary>Anti-radar missiles at the radar threats over a strike (ARAD-116 / ARAD-45).</summary>
        Sead,
        /// <summary>Stand-off jamming of the radar threats over a strike (Radar Jamming Pod; vanilla <c>UseJammer</c> flies it).</summary>
        Soj,
        /// <summary>Air cover that stays with a strike.</summary>
        Escort,
        /// <summary>Combat air patrol over a point.</summary>
        Cap,
        /// <summary>Engage one known enemy aircraft.</summary>
        Intercept,
        /// <summary>Airborne Early Warning &amp; Control orbit behind the front (EW-25 Medusa with radome).</summary>
        Awacs,
    }

    /// <summary>0.22.0: tactical sub-kind of a Strike mission, derived from target class and air-defence threat.</summary>
    public enum StrikeKind : byte
    {
        General,
        /// <summary>Armored vehicles / convoys / short-range AD (CAS platforms: Brawler, Chicane, Compass, Cricket).</summary>
        AntiArmor,
        /// <summary>Hardened strategic structures / buildings / bunkers (HeavyYield / Standoff).</summary>
        Fortified,
        /// <summary>Naval vessels with CIWS / RAM-45 (AShM-300, AGM-99, GBM-500LR, Tusko-B; 2+ ship salvo).</summary>
        AntiShip,
        /// <summary>Target under heavy air defence (&gt; 15 km threat): requires standoff / over-horizon / glide munitions.</summary>
        Standoff,
    }

    /// <summary>Who created a mission request (ROADMAP §2 "Groundwork for phase 9").</summary>
    public enum RequestSource : byte
    {
        /// <summary>A mission objective (the editor's script).</summary>
        Editor,
        /// <summary>The director itself (worthy targets, defence; pilot reports are not wired up).</summary>
        Director,
        /// <summary>The phase 9 task generator.</summary>
        Generator,
    }

    public enum RequestState : byte
    {
        /// <summary>Waiting to be checked and planned.</summary>
        Open,
        /// <summary>Checked, but not enough suitable aircraft yet (a sortie demand is open).</summary>
        Waiting,
        /// <summary>A package flies it.</summary>
        Flying,
        /// <summary>Finished (target dead, objective complete, no longer needed).</summary>
        Done,
        /// <summary>Refused (too dangerous, impossible); may be tried again after its cooldown.</summary>
        Rejected,
    }

    /// <summary>What an assigned bot is doing within its mission.</summary>
    public enum AssignmentPhase : byte
    {
        /// <summary>Flying to the rendezvous / station.</summary>
        Ingress,
        /// <summary>Orbiting at the rendezvous until the push time.</summary>
        Hold,
        /// <summary>Pushed: attacking (strike, SEAD, SOJ) or following the strike (escort).</summary>
        Push,
        /// <summary>On a CAP station or chasing an intercept.</summary>
        Station,
    }

    public enum CheckVerdict : byte
    {
        Accept,
        /// <summary>Too dangerous as is, but acceptable once the radar threats are suppressed: SEAD / SOJ first.</summary>
        NeedSead,
        Reject,
    }

    public static class MissionTypes
    {
        private static readonly string[] Names = { "none", "strike", "sead", "soj", "escort", "cap", "intercept", "awacs" };
        private static readonly string[] States = { "open", "waiting", "flying", "done", "rejected" };
        private static readonly string[] Phases = { "ingress", "hold", "push", "station" };
        private static readonly string[] Verdicts = { "accept", "need_sead", "reject" };
        private static readonly string[] Sources = { "editor", "director", "generator" };

        public static string Name(MissionType t) => Pick(Names, (int)t);

        public static string Name(RequestState s) => Pick(States, (int)s);

        public static string Name(AssignmentPhase p) => Pick(Phases, (int)p);

        public static string Name(CheckVerdict v) => Pick(Verdicts, (int)v);

        public static string Name(RequestSource s) => Pick(Sources, (int)s);

        /// <summary>Roles that attack ground targets (they hold at the rendezvous until the push).</summary>
        public static bool IsAttack(MissionType t) => t == MissionType.Strike || t == MissionType.Sead || t == MissionType.Soj;

        /// <summary>Roles that fight aircraft.</summary>
        public static bool IsAir(MissionType t) => t == MissionType.Escort || t == MissionType.Cap || t == MissionType.Intercept;

        private static string Pick(string[] names, int i) => i >= 0 && i < names.Length ? names[i] : i.ToString();
    }

    /// <summary>
    /// The director → bot contract (ROADMAP §2 <c>Assignment</c>). Positions are global x / z; the route waypoints stay in the
    /// bot's phase 4 route state.
    /// </summary>
    public sealed class Assignment
    {
        public MissionType Role;
        /// <summary>Guard of an own AWACS or transport (<see cref="HvtPolicy.IsEscort"/>), not the escort of a strike.</summary>
        public bool HvtEscort;
        public int RequestId;
        public int PackageId;
        public AssignmentPhase Phase;

        /// <summary>Target unit (strike / SEAD / SOJ: the ground target or emitter; intercept: the aircraft), 0 = none.</summary>
        public uint TargetId;
        public XZ TargetPos;

        /// <summary>Where to fly when there is nothing to shoot: rendezvous, CAP station, escort follow point, target area.</summary>
        public XZ Anchor;
        public bool HasAnchor;

        /// <summary>Mission time at which this bot may attack (attack roles), s.</summary>
        public double PushTime;

        /// <summary>Air targets are taken only within this distance (CAP station, escort tether, attack-role self-defence), m.</summary>
        public float EngageRadius;

        /// <summary>Ground targets within this distance of <see cref="TargetPos"/> count as part of the target (cluster), m.</summary>
        public float TargetRadius;

        /// <summary>Acceptable level of risk for routes and the attack-point check.</summary>
        public float Alr;

        /// <summary>Escort: the bot it follows (0 = none).</summary>
        public uint LeadId;

        /// <summary>Threats this bot's package suppresses (left out of its risk queries), or null.</summary>
        public RiskMask Mask;

        /// <summary>High-altitude stealth stratobombing assignment (solo internal-bay strike).</summary>
        public bool Stratobomb;

        /// <summary>A deliberately risky attack on <see cref="TargetId"/> (<see cref="RaidPolicy"/>), <see cref="RaidKind.None"/> = an ordinary task.</summary>
        public RaidKind Raid;
        /// <summary>When it first released a weapon at the target of its raid, NaN = not yet.</summary>
        public double RaidReleasedAt = double.NaN;

        /// <summary>Dedicated high-altitude Scimitar hunter assignment against an enemy AWACS.</summary>
        public bool AwacsHunt;

        /// <summary>Flight slot index (0 or 1) for multi-axis AWACS hunt staggering.</summary>
        public byte AwacsHuntSlot;

        /// <summary>Dedicated high-altitude laser BMD intercept assignment against incoming Piledriver TBMs (e.g. C-75 Mercator).</summary>
        public bool LaserBmd;

        /// <summary>An AWACS whose orbit was moved to defend against Piledrivers with its laser (<see cref="Director.LaserDuty"/>).</summary>
        public bool LaserDuty;

        /// <summary>Waits at <see cref="Anchor"/> for incoming missiles and takes one only within reach (<c>MissileIntercept.InReach</c>).</summary>
        public bool SalvoDefence;

        /// <summary>Reference point of known enemy threats/frontline used to pick the safe perpendicular climb side.</summary>
        public XZ ClimbRef;
        public bool HasClimbRef;

        /// <summary>Coordinated pair salvo launch point, scheduled fire time (NaN = no active salvo), assigned fire target, and salvo id.</summary>
        public XZ LaunchPoint;
        public bool HasLaunchPoint;
        public double LaunchAt = double.NaN;
        public double PlannedImpactAt = double.NaN;
        public uint FireTargetId;
        public int SalvoId;

        public double IssuedAt;
    }
}
