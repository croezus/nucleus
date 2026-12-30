using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Logistics
{
    public enum LogisticsNeedKind : byte
    {
        AirbaseRepair,
        StratolanceRadar,
        AirbaseAd,
        HoldAdReplace,
        LandSupply,
        NavalSupply,
        ForwardAd,
        BaseGarrison,
        /// <summary>Infantry (or armour) flown to an enemy or neutral airbase to take it.</summary>
        AirbaseCapture,
        AirbaseArtillery,
        /// <summary>A new air-defence position away from airbases; only a C-75 on a strip of its own brings it.</summary>
        AdOutpost,
    }

    public enum CargoKind : byte
    {
        None,
        Repair,
        Radar,
        AirDefence,
        LandSupply,
        NavalSupply,
        Armor,
        Artillery,
        /// <summary>Infantry in a cabin mount; it captures from inside the landed helicopter.</summary>
        Troops,
    }

    public enum GroundRole : byte
    {
        Other,
        AirDefence,
        Radar,
        Repair,
        LandRearm,
        NavalRearm,
        Armor,
        Artillery,
    }

    /// <summary>Action to take 5 s after a Nucleus-airdropped ground vehicle touches down and sheds its parachute.</summary>
    public enum PostDropAction : byte
    {
        /// <summary>Leave free to engage / push toward objectives (e.g. armour without a post).</summary>
        ReleaseToCombat = 0,
        /// <summary>Lock <c>holdPosition = true</c> immediately at touchdown (within slot tolerance or immobile).</summary>
        HoldImmediately = 1,
        /// <summary>Drive to exact tactical slot then lock <c>holdPosition = true</c> on arrival (drifted 150–900 m).</summary>
        MoveToSlotAndHold = 2,
    }

    /// <summary>State of a vehicle driving to its logistics spot.</summary>
    public enum GroundTaskStatus : byte
    {
        Driving = 0,
        Arrived = 1,
        Stuck = 2,
        TimedOut = 3,
    }

    public struct LogisticsTuning
    {
        public int MaxJackknivesPerAirbase;
        public int TargetAirbaseAdCount;
        public float AirbaseAdRadiusMeters;
        public float HoldAdReplaceCooldownSeconds;
        public float HoldAdSlotExpireSeconds;
        public float HoldAdEnemyClearMeters;
        public float MaxGroundDriveMeters;
        public float RadarLinkRadiusMeters;
        public float RadarServeExclusionMeters;
        public float HoldSlotCoverRadiusMeters;

        /// <summary>
        /// Length of the drive by road. Recorded in 11 matches: 186 of 232 vehicles sent up to 3 km (straight, about 4 km by road) arrived,
        /// mostly within 200 s; further away 82 of 248, after 8-16 min (tracker #98). An assigned vehicle keeps transports away from the
        /// need, so everything further is left to them.
        /// </summary>
        public const float DefaultMaxGroundDriveMeters = 4000f;

        public static LogisticsTuning Defaults => new LogisticsTuning
        {
            MaxJackknivesPerAirbase = 2,
            TargetAirbaseAdCount = 2,
            AirbaseAdRadiusMeters = 1500f,
            HoldAdReplaceCooldownSeconds = 180f,
            HoldAdSlotExpireSeconds = 600f,
            HoldAdEnemyClearMeters = 1500f,
            MaxGroundDriveMeters = DefaultMaxGroundDriveMeters,
            RadarLinkRadiusMeters = 300f,
            RadarServeExclusionMeters = 350f,
            HoldSlotCoverRadiusMeters = 250f,
        };
    }

    public struct LogisticsNeed
    {
        public int Id;
        public LogisticsNeedKind Kind;
        public CargoKind RequiredCargo;
        public GroundRole RequiredGround;
        public XZ Position;
        public float Priority;
        public int DesiredCount;
        public int CoveredCount;
        public uint AssignedGroundId;
        public uint AssignedHeloId;
        public string AnchorKey;
        public double CreatedAt;
        public bool HoldOnDrop;
        /// <summary>Optional live unit ID for moving-target logistics (e.g. warship on <see cref="LogisticsNeedKind.NavalSupply"/>).</summary>
        public uint TargetUnitId;
        /// <summary>True when this need prefers/allows an over-water drop (buoyant naval containers).</summary>
        public bool OverWater;
        /// <summary>Optional rally/objective point for assault vehicles after landing (when <see cref="HoldOnDrop"/> is false).</summary>
        public XZ RallyPoint;
        public bool HasRallyPoint;
        /// <summary>Air-defence role asked for; none = any (an airbase without air defence, or a kind without roles).</summary>
        public AdRole Role;
        /// <summary>A better vehicle for a role that is already covered.</summary>
        public bool Upgrade;
        /// <summary>Only vehicles that drive there by themselves.</summary>
        public bool GroundOnly;
        /// <summary>Capture strength that takes the airbase in time.</summary>
        public float MinStrength;
        /// <summary>The airbase is near, safe and without known air defence (<see cref="CaptureMath.IsEasy"/>).</summary>
        public bool EasyCapture;
        /// <summary>Weapon range artillery needs to reach a known target from there, m.</summary>
        public float MinRange;
        /// <summary><see cref="Priority"/> before <see cref="Weight"/>.</summary>
        public float BasePriority;
        /// <summary>What the director's situation made of <see cref="Priority"/> (already applied).</summary>
        public NeedWeight Weight;

        public int Deficit => DesiredCount > CoveredCount ? DesiredCount - CoveredCount : 0;

        public bool HasActiveAssignment => AssignedGroundId != 0 || AssignedHeloId != 0;
    }

    public struct GroundCandidate
    {
        public uint UnitId;
        public GroundRole Role;
        public XZ Position;
        public bool HoldPosition;
        public bool PlayerCommanded;
        public bool Slung;
        public bool Mobile;
        public bool ServingBattery;
        /// <summary>IA5: another mod drives it to ammunition now.</summary>
        public bool OnRearmTrip;
        public bool AlreadyAssigned;
        public AdRole AdRoles;
    }

    public struct HoldAdSlot
    {
        public int SlotId;
        public XZ Position;
        public double LostAt;
        public int LossCount;
        public double LastAttemptAt;
    }

    public struct BatteryCluster
    {
        public XZ Center;
        public int LauncherCount;
    }
}
