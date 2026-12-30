using System;
using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Logistics;

namespace Nucleus.Pure.Net
{
    [Flags]
    public enum DebugSubFlags : ushort
    {
        None = 0,
        Director = 1 << 0,
        Economy = 1 << 1,
        Bots = 1 << 2,
        BotDetail = 1 << 3,
        System = 1 << 4,
        DirectorMap = 1 << 5,
        RiskMap = 1 << 6,
        /// <summary>The risk map without enemy aircraft.</summary>
        RiskHideAircraft = 1 << 7,
        /// <summary>The risk map without the assumed danger around airbases and clusters.</summary>
        RiskHideHazards = 1 << 8,
        Logistics = 1 << 9,
        /// <summary>The logistics layer of the tactical map.</summary>
        LogisticsMap = 1 << 10,
        /// <summary>The risk map in the altitude band of the selected bot; <see cref="DebugSubPayload.RiskBand"/> without one.</summary>
        RiskAutoBand = 1 << 11,
    }

    /// <summary>What the enemy's shared picture knows of an aircraft now.</summary>
    public enum DatalinkSight : byte
    {
        NotDetected = 0,
        /// <summary>A record exists, but nobody sees the aircraft now: only its last position is known.</summary>
        LastKnown = 1,
        /// <summary>Detected within vanilla's 4 s: the enemy has the real position.</summary>
        Tracked = 2,
    }

    public enum DebugCmdKind : byte
    {
        None = 0,
        Bookmark = 1,
        DumpRecorder = 2,
    }

    public sealed class DebugSubPayload
    {
        public DebugSubFlags Flags;
        /// <summary>Faction of the open Director / Economy tab.</summary>
        public string Faction = "";
        /// <summary>Faction of the map overlays (director map, routes, risk map).</summary>
        public string MapFaction = "";
        public uint SelectedBotId;
        public byte RiskBand;
        public byte RiskLayer;
        public bool AllRoutes;
    }

    public sealed class DebugCmdPayload
    {
        public DebugCmdKind Kind;
        public uint SelectedBotId;
    }

    public sealed class DebugAckPayload
    {
        public string Message = "";
    }

    // ------------------------------------------------------------------ Director + DirectorMap

    public sealed class DebugDirectorSnap
    {
        /// <summary>For the debug tabs.</summary>
        public bool ForTab;
        /// <summary>For the director map overlay.</summary>
        public bool ForMap;
        public string ActiveFaction = "";
        public List<string> Factions = new List<string>();
        public float MissionTime;
        public int Ticks;
        public float LastMs;
        public int Objectives;
        public int Candidates;
        public int KnownGround;
        public int EnemyAir;
        public int FriendlyPlayers;
        public bool PlayerAwacs;
        public int StockSpawnable;
        public int StockTotal;
        public int StockKeepPerType;

        // Compact economy summary for DirectorTab
        public bool EconomyOn;
        public float Treasury;
        public string Posture = "";
        public float Net5m;
        public float Burn5m;
        public float Earn5m;
        public string SpendCapText = "";

        public List<DebugPoolRow> Pools = new List<DebugPoolRow>();
        /// <summary>One line per active operation (<c>OperationPlanner.Describe</c>).</summary>
        public List<string> Operations = new List<string>();
        public List<DebugPackageRow> Packages = new List<DebugPackageRow>();
        /// <summary>One line; the details are in <see cref="DebugLogisticsSnap"/>.</summary>
        public string LogiSummary = "";
        public List<DebugRequestRow> Requests = new List<DebugRequestRow>();
        public List<DebugPendingSortieRow> PendingSorties = new List<DebugPendingSortieRow>();
        public List<DebugDecisionRow> Decisions = new List<DebugDecisionRow>();
    }

    public sealed class DebugPoolRow
    {
        public string Role = "";
        public float Active;
        public float Cap;
        public int Demand;
    }

    public sealed class DebugPackageMemberRow
    {
        public uint BotId;
        public string Label = "";
        public MissionType Role;
        public float PosX;
        public float PosZ;
        public string PairText = "";
    }

    public sealed class DebugPackageRow
    {
        public int Id;
        public MissionType Type;
        public string TaskId = "";
        public float TargetX;
        public float TargetZ;
        public float RvX;
        public float RvZ;
        public bool HasRv;
        public bool Pushed;
        public float PushRemaining;
        public bool Suppressing;
        public bool WaitingForEscort;
        /// <summary><c>PackageSlots.Describe</c>, empty without slots.</summary>
        public string Slots = "";
        public bool WaitingForSlots;
        public float RingRadius;
        public List<DebugPackageMemberRow> Members = new List<DebugPackageMemberRow>();
    }

    public sealed class DebugRequestRow
    {
        public int Id;
        public MissionType Type;
        public string TaskId = "";
        public RequestState State;
        public float Priority;
        public float Age;
        public float Risk;
        public string Reason = "";
        public float TargetX;
        public float TargetZ;
    }

    public sealed class DebugPendingSortieRow
    {
        public string Role = "";
        public string Airframe = "";
        public string Airbase = "";
        public float Age;
    }

    public sealed class DebugDecisionRow
    {
        public float Time;
        public string Kind = "";
        public string Summary = "";
    }

    // ------------------------------------------------------------------ Economy

    public sealed class DebugEconomySnap
    {
        public string ActiveFaction = "";
        public List<string> Factions = new List<string>();
        public bool DirectorOn;
        public bool EconomyOn;
        public float Treasury;
        public float Balance;
        public string Posture = "";
        public string PostureDetail = "";
        public string CapsSummary = "";
        public float Earn5m;
        public float Burn5m;
        public float Net5m;
        public float TotalEarned;
        public float TotalSpent;
        public float SortieKillsRev;
        public float SurfaceKillsRev;
        public string LastAudit = "";

        public List<DebugSortieEconRow> Sorties = new List<DebugSortieEconRow>();
        public List<DebugRoleEconRow> Roles = new List<DebugRoleEconRow>();
        public List<DebugAirframeEconRow> Airframes = new List<DebugAirframeEconRow>();
        public List<DebugEconEventRow> Ledger = new List<DebugEconEventRow>();
    }

    public sealed class DebugSortieEconRow
    {
        public uint BotId;
        public string Label = "";
        public string Role = "";
        public bool Active;
        public bool IsNewHull;
        public bool IsSupport;
        public float Cost;
        public float Revenue;
        public float Net;
        public float Duration;
        public int Kills;
    }

    public sealed class DebugRoleEconRow
    {
        public string Role = "";
        public int Count;
        public float Cost;
        public float Revenue;
        public float Net;
        public float AvgDuration;
    }

    public sealed class DebugAirframeEconRow
    {
        public string Airframe = "";
        public int Count;
        public float Cost;
        public float Revenue;
        public float Net;
        public float AvgDuration;
    }

    public sealed class DebugEconEventRow
    {
        public float Time;
        public string Category = "";
        public float Amount;
        public string Detail = "";
    }

    // ------------------------------------------------------------------ Logistics

    /// <summary>The Logistics tab. The host draws the same object without the network.</summary>
    public sealed class DebugLogisticsSnap
    {
        /// <summary>For the Logistics tab / for the map layer; both when they show one faction.</summary>
        public bool ForTab;
        public bool ForMap;
        public string ActiveFaction = "";
        public List<string> Factions = new List<string>();
        public bool On;
        /// <summary>The first survey is done.</summary>
        public bool Surveyed;
        public LogisticsStance Stance;
        public float StanceScore;
        public StanceInput StanceFrom;
        public int GroundDeliveries;
        /// <summary>Rows left out because of the size limit of a message.</summary>
        public int Hidden;
        public List<DebugAirbaseRow> Bases = new List<DebugAirbaseRow>();
        public List<DebugNeedRow> Needs = new List<DebugNeedRow>();
        public List<DebugDeliveryRow> Air = new List<DebugDeliveryRow>();
        public List<DebugGroundRow> Ground = new List<DebugGroundRow>();
    }

    /// <summary>A vehicle that drives to its logistics spot.</summary>
    public sealed class DebugGroundRow
    {
        public uint VehicleId;
        public LogisticsNeedKind Kind;
        public float PosX;
        public float PosZ;
        public float TargetX;
        public float TargetZ;
    }

    public sealed class DebugAirbaseRow
    {
        public string Key = "";
        public float PosX;
        public float PosZ;
        public BaseImportance Importance;
        public float RunwayMeters;
        public bool MainBase;
        public bool Falling;
        public bool Barren;
        public float Pressure;
        public PressureInput Seen;
        public AdCounts Standing;
        /// <summary>Within the airbase's radius, but still driving to its spot.</summary>
        public AdCounts Near;
        /// <summary>All that is on its way, <see cref="Near"/> included.</summary>
        public AdCounts Inbound;
        public AdCounts Wanted;
        public AdCounts Missing;
        public int RadarlessLaunchers;
        public bool HasRadar;
        public bool HasAmmo;
        public bool HasRepair;
        public bool HasArtillery;
        public int InboundHelos;
        public int InboundPlanes;
        public bool GroundOnTheWay;
        /// <summary>How long something has been missing; negative = nothing is.</summary>
        public float GapSeconds = -1f;
    }

    public sealed class DebugNeedRow
    {
        public int Id;
        /// <summary>The own airbase it belongs to; empty = none.</summary>
        public string Base = "";
        public float PosX;
        public float PosZ;
        public LogisticsNeedKind Kind;
        public CargoKind Cargo;
        /// <summary>Air-defence role, "upgrade", or where it is when it has no airbase.</summary>
        public string Detail = "";
        public float BasePriority;
        public float Priority;
        /// <summary><c>NeedWeight.Describe</c>; empty = not weighed.</summary>
        public string Weight = "";
        public int Covered;
        public int Desired;
        public bool Assigned;
        public bool GroundOnly;
    }

    public sealed class DebugDeliveryRow
    {
        /// <summary>0 = still queued.</summary>
        public uint AircraftId;
        public string Airframe = "";
        public int NeedId;
        public LogisticsNeedKind Kind;
        public string Destination = "";
        public string Method = "";
        public DeliveryStage Stage;
        /// <summary>NaN = no aircraft yet.</summary>
        public float DistanceMeters = float.NaN;
        /// <summary>The aircraft; NaN = none yet.</summary>
        public float PosX = float.NaN;
        public float PosZ = float.NaN;
        public float TargetX;
        public float TargetZ;
        public float AgeSeconds;
        public int MissedPasses;
        public int LandAborts;
        /// <summary>What it was loaded with.</summary>
        public string Load = "";
        /// <summary>Units aboard now and at the start; -1 = unknown.</summary>
        public int Left = -1;
        public int Full = -1;
    }

    public sealed class DebugCargoBay
    {
        public int Left;
        public int Full;
        public float Mass;
        /// <summary>0 = no limit known.</summary>
        public float MassLimit;
        public bool Troops;
        public List<DebugCargoItem> Items = new List<DebugCargoItem>();

        public void Add(string name, bool mustLand)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                if (string.Equals(Items[i].Name, name, StringComparison.Ordinal))
                {
                    Items[i].Count++;
                    return;
                }
            }
            Items.Add(new DebugCargoItem { Name = name, Count = 1, MustLand = mustLand });
        }
    }

    public sealed class DebugCargoItem
    {
        public string Name = "";
        public int Count;
        /// <summary>Has no parachute.</summary>
        public bool MustLand;
    }

    // ------------------------------------------------------------------ Bots Roster + Routes

    public sealed class DebugBotsSnap
    {
        public List<DebugBotRow> Rows = new List<DebugBotRow>();
        public List<DebugRouteSnap> Routes = new List<DebugRouteSnap>();
    }

    public sealed class DebugBotRow
    {
        public uint Id;
        public string Label = "";
        public string Faction = "";
        public AircraftSubClass SubClass;
        public bool IsHosted;
        public string OrderTag = "";
        public MissionType OrderRole;
        public int PackageId;
        public BrainMode BrainMode;
        public string StateLabel = "";
        public string TargetLabel = "";
        public float Speed;
        public float Alt;
        public float Fuel;
        public bool ShouldRtb;
        public string RtbTag = "";
    }

    public sealed class DebugRouteSnap
    {
        public uint BotId;
        public string Faction = "";
        public bool BrainOverriding;
        public float PosX;
        public float PosZ;
        public List<float> PointXs = new List<float>();
        public List<float> PointZs = new List<float>();
    }

    // ------------------------------------------------------------------ Bot Deep Inspector

    public sealed class DebugBotDetailSnap
    {
        public uint Id;
        public string Label = "";
        public string Faction = "";
        public AircraftSubClass SubClass;
        public float Skill;
        public bool IsHosted;
        public int RecorderCount;

        // Director order
        public bool HasAssignment;
        public MissionType OrderRole;
        public string OrderTaskId = "";
        public int PackageId;
        public string OrderSummary = "";
        public bool ShouldRtb;
        public bool DamageRtb;

        // Sortie economy
        public bool HasEconomy;
        public string EconSummary = "";

        // Element & Route
        public string ElementSummary = "";
        public string RouteSummary = "";

        // Brain & Aux
        public BrainMode BrainMode;
        public string BrainSummary = "";
        public string AuxSummary = "";

        // Telemetry
        public float Speed;
        public float Alt;
        public float RadarAlt;
        public float Fuel;
        public float Damage;
        public float Throttle;
        public bool FlightAssist;
        public bool HasRadar;
        public bool RadarOn;
        public DatalinkSight EnemySight;
        /// <summary>Seconds since the enemy last detected the aircraft; NaN = never.</summary>
        public float EnemySightAge = float.NaN;
        /// <summary>What the director spawned the aircraft for; None = not a director sortie.</summary>
        public MissionType OriginalRole;
        public int OriginalRequestId;
        /// <summary>Flares left and full load; -1 = no flares / unknown.</summary>
        public int Flares = -1;
        public int FlaresMax = -1;
        /// <summary>Capacitor charge (0..1) and energy (kJ); NaN = no power supply.</summary>
        public float Charge = float.NaN;
        public float ChargeKj = float.NaN;
        /// <summary><c>GlocView.Reserve</c>; NaN = no G-LOC model (unmanned, helicopter, switched off).</summary>
        public float GReserve = float.NaN;
        /// <summary>Seconds until the pilot wakes; 0 = conscious.</summary>
        public float GlocOutLeft;
        public float GForce;
        public string TargetSummary = "";

        // Cargo & Logistics
        /// <summary>Its delivery for the mod's logistics; null = none.</summary>
        public DebugDeliveryRow Delivery;
        /// <summary>Gave up a delivery and brings the cargo home.</summary>
        public bool CargoHomeBound;
        public List<DebugCargoBay> Cargo = new List<DebugCargoBay>();

        // Threats & Recent
        public List<string> Threats = new List<string>();
        public List<string> RecentEvents = new List<string>();
    }

    // ------------------------------------------------------------------ RiskMap Tile

    public sealed class DebugRiskGridSnap
    {
        public const int GridSize = 128;

        public string ActiveFaction = "";
        public List<string> Factions = new List<string>();
        public byte Band;
        public byte Layer;
        public byte ServerKnowledge;
        public int SurfaceRadarCount;
        public int AirRadarCount;
        public int AirThreatCount;
        public float MinX;
        public float MaxX;
        public float MinZ;
        public float MaxZ;
        public int Version;
        public byte[] Cells = Array.Empty<byte>();
    }

    // ------------------------------------------------------------------ Server System Diagnostics

    public sealed class DebugSystemSnap
    {
        public string Mission = "";
        public string MapDesc = "";
        public int BotCount;
        public int HostedCount;
        public string NetRole = "";
        public int PeerCount;
        public int PatchGuardErrors;
        public bool TraceEnabled;
        public long TraceWritten;
        public long TraceDropped;
        public string TraceLastError = "";
        public string ClientDebugMode = "";
        public float BudgetMs;
        public List<DebugPerfRow> Perf = new List<DebugPerfRow>();
        /// <summary>All bookmarks of the match; <see cref="Bookmarks"/> holds only the latest, newest first.</summary>
        public int BookmarkCount;
        public List<BookmarkRow> Bookmarks = new List<BookmarkRow>();
    }

    public sealed class DebugPerfRow
    {
        public string Name = "";
        public float AvgMs;
        public float MaxMs;
    }
}
