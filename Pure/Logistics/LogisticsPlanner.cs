using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Logistics
{
    /// <summary>
    /// Pure, deterministic planning and matching logic for AI logistics: Stratolance battery clustering,
    /// ground-vehicle eligibility (strictly excluding hold-position AD and Stratolance-serving radars),
    /// nearest ground dispatch, airlift priority selection, airbase perimeter placement, and hold-position AD replacement gating.
    /// </summary>
    public static class LogisticsPlanner
    {
        public const float BasePriorityStratolanceRadar = 120f;
        public const float BasePriorityAirbaseRepair = 100f;
        public const float BasePriorityNavalSupply = 92f;
        public const float BasePriorityLandSupply = 88f;
        public const float BasePriorityBaseGarrison = 76f;
        public const float BasePriorityForwardAd = 72f;
        public const float BasePriorityHoldAdReplace = 65f;
        public const float BasePriorityAirbaseArtillery = 60f;
        public const float BasePriorityAdOutpost = 58f;
        public const float BasePriorityAirbaseCapture = 50f;

        /// <summary>
        /// Clusters radarless Stratolance launchers within <paramref name="linkRadius"/> (300 m) into battery centroids
        /// so a multi-launcher battery requests only a single HLT-R radar truck.
        /// </summary>
        public static void ClusterLaunchers(IReadOnlyList<XZ> positions, float linkRadius, List<BatteryCluster> output)
        {
            output.Clear();
            if (positions == null || positions.Count == 0)
            {
                return;
            }
            float maxDist = Math.Max(10f, linkRadius);
            bool[] visited = new bool[positions.Count];
            for (int i = 0; i < positions.Count; i++)
            {
                if (visited[i])
                {
                    continue;
                }
                visited[i] = true;
                double sumX = positions[i].X;
                double sumZ = positions[i].Z;
                int count = 1;
                // Greedy cluster within linkRadius of the seed so every member stays within 300 m of the centroid.
                for (int j = i + 1; j < positions.Count; j++)
                {
                    if (visited[j])
                    {
                        continue;
                    }
                    if (XZ.Distance(positions[i], positions[j]) <= maxDist)
                    {
                        visited[j] = true;
                        sumX += positions[j].X;
                        sumZ += positions[j].Z;
                        count++;
                    }
                }
                output.Add(new BatteryCluster
                {
                    Center = new XZ((float)(sumX / count), (float)(sumZ / count)),
                    LauncherCount = count,
                });
            }
        }

        /// <summary>
        /// True when a ground vehicle is eligible to be dispatched for a logistics need.
        /// Strictly excludes vehicles already on hold-position, player-commanded, slung, immobile,
        /// serving a Stratolance battery, already assigned to another logistics task, or driven to ammunition by another mod (IA5).
        /// </summary>
        public static bool IsEligibleGround(in GroundCandidate c, GroundRole neededRole)
        {
            if (neededRole == GroundRole.Other || c.UnitId == 0)
            {
                return false;
            }
            if (c.Role != neededRole)
            {
                return false;
            }
            if (c.HoldPosition || c.PlayerCommanded || c.Slung || !c.Mobile || c.ServingBattery || c.AlreadyAssigned || c.OnRearmTrip)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Returns true when an auxiliary hardpoint mount (radome, point-defense laser, removable countermeasure/power pod,
        /// or offensive jammer pod) should be excluded from cargo logistics loadouts to avoid AWACS-grade economy cost.
        /// <paramref name="needsEcmPod"/>: an airframe without a built-in jammer keeps its ECM pod (tracker #70).
        /// </summary>
        public static bool ShouldSkipAuxMountForCargo(bool isRadome, bool isLaser, bool isCountermeasurePod, bool isJammerPod,
            bool needsEcmPod = false)
        {
            return isRadome || isLaser || (isCountermeasurePod && !needsEcmPod) || isJammerPod;
        }

        /// <summary>
        /// Picks the closest eligible ground vehicle within <paramref name="maxDriveMeters"/> for <paramref name="need"/>.
        /// Returns the index in <paramref name="candidates"/>, or -1 if none qualifies. With <paramref name="roadMeters"/> (infinite = no
        /// route) the limit is the length of the drive by road, and the shortest one wins (tracker #98).
        /// </summary>
        public static int PickGroundCandidate(in LogisticsNeed need, IReadOnlyList<GroundCandidate> candidates, float maxDriveMeters, out float distance,
            Func<GroundCandidate, float> roadMeters = null)
        {
            distance = float.MaxValue;
            if (need.RequiredGround == GroundRole.Other || candidates == null || candidates.Count == 0)
            {
                return -1;
            }
            int best = -1;
            float bestDist = Math.Max(0f, maxDriveMeters);
            for (int i = 0; i < candidates.Count; i++)
            {
                GroundCandidate c = candidates[i];
                if (!IsEligibleGround(in c, need.RequiredGround) || (need.Role != AdRole.None && (c.AdRoles & need.Role) == 0))
                {
                    continue;
                }
                float d = (float)XZ.Distance(c.Position, need.Position);
                if (d > bestDist)
                {
                    continue; // the road is never shorter
                }
                d = roadMeters != null ? Math.Max(d, roadMeters(c)) : d;
                if (d <= bestDist)
                {
                    bestDist = d;
                    best = i;
                }
            }
            if (best >= 0)
            {
                distance = bestDist;
            }
            return best;
        }

        /// <summary>
        /// The most urgent open need a depot can serve with a vehicle of this role: <paramref name="hasDepot"/> tells whether one is in reach.
        /// A more urgent need without a depot does not hold up the others. -1 when none.
        /// </summary>
        public static int PickDepotNeed(IReadOnlyList<LogisticsNeed> needs, GroundRole role, AdRole adRoles, Func<LogisticsNeed, bool> hasDepot)
        {
            int best = -1;
            for (int i = 0; needs != null && i < needs.Count; i++)
            {
                LogisticsNeed n = needs[i];
                if (n.Deficit <= 0 || n.HasActiveAssignment || n.RequiredGround != role || (n.Role != AdRole.None && (adRoles & n.Role) == 0)
                    || (best >= 0 && n.Priority <= needs[best].Priority) || !hasDepot(n))
                {
                    continue;
                }
                best = i;
            }
            return best;
        }

        /// <summary>
        /// True when a running delivery serves this need: same kind and the same anchor key, wherever the need's spot has
        /// moved since (an airbase AD spot can jump 700 m). Distance is the fallback for needs whose key can change
        /// (Stratolance battery centroid) and for neighbours that one ammo delivery serves together.
        /// </summary>
        public static bool AssignmentCoversNeed(LogisticsNeedKind taskKind, string taskKey, LogisticsNeedKind needKind, string needKey,
            double distanceMeters, float maxDistanceMeters)
        {
            if (taskKind != needKind)
            {
                return false;
            }
            return (!string.IsNullOrEmpty(taskKey) && string.Equals(taskKey, needKey, StringComparison.Ordinal))
                || distanceMeters <= maxDistanceMeters;
        }

        /// <summary>
        /// Unique name of the own airbase a need or delivery serves, taken from its anchor key; null for needs that are not
        /// tied to an own airbase (<see cref="LogisticsNeedKind.AirbaseCapture"/> goes to a foreign one on purpose).
        /// </summary>
        public static string AirbaseKeyOf(LogisticsNeedKind kind, string anchorKey)
        {
            string prefix;
            switch (kind)
            {
                case LogisticsNeedKind.AirbaseRepair: prefix = "rep_"; break;
                case LogisticsNeedKind.AirbaseAd: prefix = "ad_"; break;
                case LogisticsNeedKind.BaseGarrison: prefix = "garrison_"; break;
                case LogisticsNeedKind.ForwardAd: prefix = "fwdad_"; break;
                case LogisticsNeedKind.AirbaseArtillery: prefix = "arty_"; break;
                default: return null;
            }
            if (anchorKey == null || anchorKey.Length <= prefix.Length || !anchorKey.StartsWith(prefix, StringComparison.Ordinal))
            {
                return null;
            }
            int end = kind == LogisticsNeedKind.AirbaseAd ? anchorKey.LastIndexOf(RoleSeparator) : -1;
            return end > prefix.Length ? anchorKey.Substring(prefix.Length, end - prefix.Length) : anchorKey.Substring(prefix.Length);
        }

        private const char RoleSeparator = '|';

        /// <summary>Anchor key of an airbase air-defence need: one per airbase and role.</summary>
        public static string AirbaseAdKey(string airbaseKey, AdRole role, bool upgrade)
        {
            return "ad_" + airbaseKey + RoleSeparator + (upgrade ? "Upgrade" : role == AdRole.None ? "Any" : role.ToString());
        }

        private const float HeloRetaskMaxMeters = 30000f;
        private const float PlaneRetaskMaxMeters = 80000f;

        /// <summary>
        /// The open need a loaded transport should serve after its own target was lost: same cargo, on land (naval supplies: a ship), in reach, not yet
        /// assigned and accepted by <paramref name="allowed"/> (risk, owner); the best priority for the distance. -1 when none.
        /// </summary>
        public static int PickRetaskNeed(IReadOnlyList<LogisticsNeed> needs, CargoKind cargo, XZ self, bool isPlane,
            Func<LogisticsNeed, bool> allowed)
        {
            if (needs == null || cargo == CargoKind.None)
            {
                return -1;
            }
            float maxDistance = isPlane ? PlaneRetaskMaxMeters : HeloRetaskMaxMeters;
            float scale = isPlane ? 50000f : 15000f;
            int best = -1;
            float bestScore = 0f;
            for (int i = 0; i < needs.Count; i++)
            {
                LogisticsNeed n = needs[i];
                if (n.RequiredCargo != cargo || n.Deficit <= 0 || n.HasActiveAssignment || n.GroundOnly
                    || (n.OverWater && cargo != CargoKind.NavalSupply))
                {
                    continue;
                }
                float d = (float)XZ.Distance(self, n.Position);
                float score = n.Priority / (1f + d / scale);
                if (d > maxDistance || score <= bestScore || (allowed != null && !allowed(n)))
                {
                    continue;
                }
                best = i;
                bestScore = score;
            }
            return best;
        }

        public const int MaxAirdropPasses = 3;
        private const float GoAroundTurnBackMeters = 4500f;

        /// <summary>True while a plane that missed still flies away, to have room to turn back and line up again.</summary>
        public static bool KeepsGoingAround(float horizontalDistanceMeters)
        {
            return horizontalDistanceMeters < GoAroundTurnBackMeters;
        }

        public const float GarrisonRadiusMeters = 1500f;

        /// <summary>
        /// Garrison an airbase already has: vehicles sent or delivered for it (also those still on the way) plus other
        /// armor standing on hold near its centre.
        /// </summary>
        public static int CountGarrison(int ownGarrison, XZ center, IReadOnlyList<XZ> otherHeldArmor)
        {
            int n = Math.Max(0, ownGarrison);
            if (otherHeldArmor != null)
            {
                for (int i = 0; i < otherHeldArmor.Count; i++)
                {
                    if (XZ.Distance(center, otherHeldArmor[i]) <= GarrisonRadiusMeters)
                    {
                        n++;
                    }
                }
            }
            return n;
        }

        public const float GroundProgressMeters = 50f;
        public const double GroundStuckSeconds = 180.0;
        public const double GroundRetryCooldownSeconds = 300.0;
        /// <summary>Rest of a vehicle that did not move at all: it is probably wedged, and every try blocks the need for 3 min.</summary>
        public const double GroundNoMoveCooldownSeconds = 1800.0;
        /// <summary>A free vehicle this near to a need crosses open ground instead of a long detour by road; from further away it is not sent.</summary>
        public const float MaxFreeShortcutMeters = 1000f;
        /// <summary>Estimates for a drop out of a descent (tracker #82): the unit slides out for 1.3 s, the parachute opens 1 s later.</summary>
        private const float MaxSteepSink = -25f;
        public const float ChuteOpenSeconds = 4f;
        public const float ChuteOpenAltMeters = 120f;
        private const float DetourFactor = 2.5f;
        private const float DetourMarginMeters = 1000f;
        private const float GroundArrivalMeters = 120f;
        private const float GroundCloseEnoughMeters = 500f;
        private const float PostDropToleranceMeters = 150f;
        public const float MaxPostDropDriveMeters = 5000f;
        /// <summary>How often a delivered vehicle that got stuck is sent to its spot again.</summary>
        public const int MaxDeliveryRetries = 2;

        /// <summary>
        /// True when a vehicle that holds this far from its spot is only stranded there: the place is no air-defence site and must
        /// not be refilled after its loss.
        /// </summary>
        public static bool IsStrayHold(float distanceMeters)
        {
            return distanceMeters > GroundCloseEnoughMeters;
        }

        /// <summary>True when a vehicle that stands this far from its spot is not at it.</summary>
        public static bool StoppedShort(float distanceMeters) => distanceMeters > PostDropToleranceMeters;

        /// <summary>True when no road leads around the wall between a vehicle and its spot: none at all, or only the straight way.</summary>
        public static bool NoRoadAround(float straightMeters, float roadMeters) =>
            float.IsPositiveInfinity(roadMeters) || roadMeters <= straightMeters * 1.05f;

        /// <summary>Distance from the airbase centre at which air defence of this role stands, m.</summary>
        public static float AdRingMeters(AdRole roles)
        {
            return (roles & AdRole.Intercept) != 0 ? 300f : (roles & AdRole.Long) != 0 ? 500f : 400f;
        }

        /// <summary>
        /// Time a vehicle gets to drive <paramref name="startDistanceMeters"/> (by road where known). Recorded vehicles make
        /// 11-14 m/s; 8 m/s leaves room for detours, and short drives keep 600 s.
        /// </summary>
        public static double GroundTaskTimeLimit(float startDistanceMeters)
        {
            return Math.Max(600.0, 120.0 + Math.Max(0f, startDistanceMeters) / 8.0);
        }

        /// <summary>
        /// True when a delivered vehicle should drive straight across country: dry ground all the way, and no road leads to its spot or
        /// the road is a long detour. Recorded: 64 km by road to a spot 665 m away.
        /// </summary>
        public static bool DrivesCrossCountry(float straightMeters, float roadMeters, bool hasDryPath)
        {
            return hasDryPath && roadMeters > DetourFactor * Math.Max(0f, straightMeters) + DetourMarginMeters;
        }

        /// <summary>
        /// Metres a free vehicle has to drive to a need. The road counts, not the straight line (tracker #98), except for a short way over
        /// dry ground that a long detour would replace. Infinite when no road leads there.
        /// </summary>
        public static float FreeVehicleDrive(float straightMeters, float roadMeters, bool hasDryPath)
        {
            return !float.IsPositiveInfinity(roadMeters) && straightMeters <= MaxFreeShortcutMeters
                && DrivesCrossCountry(straightMeters, roadMeters, hasDryPath)
                ? straightMeters
                : roadMeters;
        }

        /// <summary>
        /// Decides whether a driving vehicle has arrived, is stuck or is out of time. One that stops for good within
        /// 500 m of its spot counts as arrived.
        /// </summary>
        public static GroundTaskStatus EvaluateGroundTask(float distanceMeters, float speedMps, float startDistanceMeters,
            double elapsedSeconds, double sinceProgressSeconds)
        {
            if (distanceMeters <= GroundArrivalMeters && Math.Abs(speedMps) < 2f)
            {
                return GroundTaskStatus.Arrived;
            }
            bool stuck = sinceProgressSeconds >= GroundStuckSeconds;
            if (!stuck && elapsedSeconds <= GroundTaskTimeLimit(startDistanceMeters))
            {
                return GroundTaskStatus.Driving;
            }
            if (distanceMeters <= GroundCloseEnoughMeters)
            {
                return GroundTaskStatus.Arrived;
            }
            return stuck ? GroundTaskStatus.Stuck : GroundTaskStatus.TimedOut;
        }

        /// <summary>
        /// Picks the highest-priority unfilled need that has no active assignment and whose required cargo is in <paramref name="carries"/>.
        /// Returns the index in <paramref name="needs"/>, or -1 if none qualifies.
        /// </summary>
        public static int PickTopAirNeed(IReadOnlyList<LogisticsNeed> needs, CargoMask carries)
        {
            if (needs == null)
            {
                return -1;
            }
            int best = -1;
            float bestPrio = float.MinValue;
            for (int i = 0; i < needs.Count; i++)
            {
                LogisticsNeed n = needs[i];
                if (n.Deficit > 0 && !n.HasActiveAssignment && !n.GroundOnly && carries.Carries(n.RequiredCargo) && n.Priority > bestPrio)
                {
                    bestPrio = n.Priority;
                    best = i;
                }
            }
            return best;
        }

        /// <summary>
        /// Score of one possible delivery: how urgent the need is, how useful the load, and the transit distance. Helicopters use a steep
        /// 15 km scale, so one that spawns at the airbase itself beats a larger transport 20–60 km away; planes (C-75) a 50 km scale.
        /// </summary>
        public static float ScoreDelivery(float priority, float loadValue, float distanceMeters, bool isPlane)
        {
            float scale = isPlane ? 50000f : 15000f;
            return priority * priority * 0.01f * Math.Max(0f, loadValue) / (1f + Math.Max(0f, distanceMeters) / scale);
        }

        /// <summary>
        /// Between two types of almost the same score the one with more in stock flies (tracker #129): the others count 10 % less.
        /// </summary>
        public static float StockFactor(int stock, int mostStocked) => stock >= mostStocked ? 1f : 1f / 1.1f;

        /// <summary>Spot of the n-th vehicle of one delivery: the first on the target, the others on a ring close around it.</summary>
        public static XZ SpreadSlot(XZ target, int index, float ringMeters = 50f)
        {
            if (index <= 0)
            {
                return target;
            }
            double angle = (index - 1) * (2.0 * Math.PI / 5.0);
            double r = ringMeters * (1 + (index - 1) / 5);
            return new XZ((float)(target.X + Math.Cos(angle) * r), (float)(target.Z + Math.Sin(angle) * r));
        }

        /// <summary>
        /// Desired number of M12 Jackknives for a damaged airbase based on damaged/destroyed building count.
        /// </summary>
        public static int DesiredJackknives(int damagedBuildings, int destroyedBuildings, int maxPerAirbase)
        {
            if (damagedBuildings <= 0 && destroyedBuildings <= 0)
            {
                return 0;
            }
            int cap = Math.Max(1, maxPerAirbase);
            int want = (destroyedBuildings >= 1 || damagedBuildings >= 3) ? 2 : 1;
            return Math.Min(want, cap);
        }

        /// <summary>
        /// Priority score for each need kind, incorporating urgency bonuses. Airbase air defence: <see cref="AirbaseAssessment.AdPriority"/>.
        /// </summary>
        public static float ComputePriority(LogisticsNeedKind kind, int urgencyCount)
        {
            int bonus = Math.Max(0, urgencyCount - 1);
            switch (kind)
            {
                case LogisticsNeedKind.StratolanceRadar:
                    return BasePriorityStratolanceRadar + bonus * 10f;
                case LogisticsNeedKind.AirbaseRepair:
                    return BasePriorityAirbaseRepair + Math.Min(bonus * 5f, 25f);
                case LogisticsNeedKind.NavalSupply:
                    return BasePriorityNavalSupply + Math.Min(bonus * 4f, 20f);
                case LogisticsNeedKind.LandSupply:
                    return BasePriorityLandSupply + Math.Min(bonus * 4f, 20f);
                case LogisticsNeedKind.BaseGarrison:
                    return BasePriorityBaseGarrison + Math.Min(bonus * 5f, 18f);
                case LogisticsNeedKind.ForwardAd:
                    return BasePriorityForwardAd + Math.Min(bonus * 4f, 16f);
                case LogisticsNeedKind.HoldAdReplace:
                    return BasePriorityHoldAdReplace;
                case LogisticsNeedKind.AirbaseArtillery:
                    return BasePriorityAirbaseArtillery;
                case LogisticsNeedKind.AdOutpost:
                    return BasePriorityAdOutpost;
                case LogisticsNeedKind.AirbaseCapture:
                    return BasePriorityAirbaseCapture;
                default:
                    return 0f;
            }
        }

        /// <summary>
        /// True when an airborne transport is high enough and not descending too fast to safely release parachute cargo
        /// (vanilla <c>CargoDeploymentSystem</c> waits 1 s before opening chutes, so low drops impact terrain before braking).
        /// </summary>
        public static bool CanSafelyAirdrop(float radarAltMeters, float verticalSpeedMps, float minAirdropAltMeters = 140f, bool steep = false)
        {
            float minAlt = Math.Max(80f, minAirdropAltMeters);
            if (radarAltMeters < minAlt)
            {
                return false;
            }
            return verticalSpeedMps >= -12f || (steep && verticalSpeedMps >= MaxSteepSink
                && radarAltMeters + verticalSpeedMps * ChuteOpenSeconds >= ChuteOpenAltMeters);
        }

        /// <summary>
        /// True when a helicopter is inside the lethal cargo-drop dead zone: above the vanilla 5 m ramp-deploy ceiling
        /// (<c>CarriedUnit.Deploy</c> triggers parachute airdrop above 5 m AGL) but below safe parachute opening altitude.
        /// </summary>
        public static bool IsInHeloDropDeadZone(float radarAltMeters, float rampMaxAltMeters = 5f, float minChuteAltMeters = 120f)
        {
            return radarAltMeters > rampMaxAltMeters && radarAltMeters < minChuteAltMeters;
        }

        /// <summary>
        /// True when a transport helicopter should use a high-altitude parachute airdrop instead of landing at the LZ.
        /// Supplies and containers never are, not even into a hot landing zone: they cannot drive and must stand beside the unit
        /// that needs them (CD3, tracker #83). Without flat ground they are dropped from a hover.
        /// </summary>
        public static bool ShouldHeloAirdrop(LogisticsNeedKind kind, bool overWater, bool hotLz, bool canAirdropAllCargo,
            bool containerAboard = false)
        {
            if (!canAirdropAllCargo)
            {
                return false;
            }
            if (overWater)
            {
                return true;
            }
            if (containerAboard || kind == LogisticsNeedKind.LandSupply)
            {
                return false;
            }
            return hotLz || kind == LogisticsNeedKind.AirbaseRepair || kind == LogisticsNeedKind.AirbaseCapture;
        }

        /// <summary>
        /// True when a transport without a logistics task may bring repair vehicles. Vanilla only asks whether anything is damaged, not how many
        /// vehicles are there or on their way, so while the logistics director plans the repairs it alone sends them (LR17, tracker #161).
        /// </summary>
        public static bool FallbackMayCarryRepair(bool logisticsOn, bool repairNeeds, bool airTransport) =>
            !(logisticsOn && repairNeeds && airTransport);

        /// <summary>
        /// True when a transport helicopter spawned at an airbase serving a local need should unload directly on its spawn pad
        /// without taking off (avoiding unnecessary climb/drop cycles and low-altitude drop deaths).
        /// </summary>
        public static bool ShouldDropOnSpawnPad(LogisticsNeedKind kind, float spawnToTargetMeters, bool cargoIsMobile, bool overWater)
        {
            if (overWater || spawnToTargetMeters < 0f)
            {
                return false;
            }
            switch (kind)
            {
                case LogisticsNeedKind.AirbaseRepair:
                case LogisticsNeedKind.AirbaseAd:
                case LogisticsNeedKind.BaseGarrison:
                case LogisticsNeedKind.AirbaseArtillery:
                    return cargoIsMobile && spawnToTargetMeters <= 1200f;
                case LogisticsNeedKind.LandSupply:
                case LogisticsNeedKind.StratolanceRadar:
                case LogisticsNeedKind.HoldAdReplace:
                case LogisticsNeedKind.ForwardAd:
                    return (cargoIsMobile && spawnToTargetMeters <= 1000f)
                        || (!cargoIsMobile && spawnToTargetMeters <= 150f);
                default:
                    return false;
            }
        }

        /// <summary>
        /// 0.22.9 (C14): true when <c>AIHeloTakeoffState.Takeoff_OnTakeDamage</c> should ignore a minor non-combat
        /// impact scrape (e.g. heavy cargo brushing the rear ramp) during an active own-airbase pad drop.
        /// Real combat hits (pierce/blast/fire), detached parts, or severe structural damage (&lt;= 25 HP) are never suppressed.
        /// </summary>
        public static bool ShouldSuppressPadDropTakeoffEject(
            bool dropOnSpawnPad,
            bool delivered,
            float pierceDamage,
            float blastDamage,
            float fireDamage,
            bool detached,
            float hitPoints)
        {
            if (!dropOnSpawnPad || delivered || detached)
            {
                return false;
            }
            if (pierceDamage > 0f || blastDamage > 0f || fireDamage > 0f)
            {
                return false;
            }
            return hitPoints > 25f;
        }

        /// <summary>
        /// 0.35: determines what a Nucleus-airdropped ground vehicle should do 5 s after touchdown when vanilla
        /// <c>CargoDeploymentSystem.LandSequence</c> finishes and resets <c>holdPosition</c>.
        /// </summary>
        /// <remarks>
        /// Vehicles leave the aircraft about 200 m apart, so the last of a load often lands 1 km or more from its spot. One that stays
        /// there covers nothing: it drives, unless it is towed, cut off by water or further away than <see cref="MaxPostDropDriveMeters"/>.
        /// </remarks>
        public static PostDropAction EvaluatePostDropAction(bool holdOnDrop, float driftMeters, bool isMobile, bool hasDryPath = true)
        {
            if (!holdOnDrop)
            {
                return PostDropAction.ReleaseToCombat;
            }
            if (!isMobile || driftMeters <= PostDropToleranceMeters || driftMeters > MaxPostDropDriveMeters || !hasDryPath)
            {
                return PostDropAction.HoldImmediately;
            }
            return PostDropAction.MoveToSlotAndHold;
        }

        /// <summary>
        /// 0.22.9: true when total electrical capacitance (base <c>PowerSupply</c> + mounted capacitor/power modules)
        /// can actually fire a self-defence laser on a transport aircraft (prevents mounting a 1.1 MW laser on C-75 Mercator
        /// when all drop bays are filled with cargo and no Power Modules are fitted).
        /// </summary>
        public static bool CanPowerLaser(float baseCapacitanceKj, float extraCapacitanceKj, float laserPowerKw, float laserMinChargeKj)
        {
            float totalCap = Math.Max(0f, baseCapacitanceKj) + Math.Max(0f, extraCapacitanceKj);
            if (laserMinChargeKj > 0f && totalCap < laserMinChargeKj * 1.25f)
            {
                return false;
            }
            // MW-class turret lasers (>= 400 kW, e.g. C-75 1.1 MW laser) require at least one dedicated power/capacitor module
            // or >= 2 s of full-power energy storage; base transport batteries alone cannot sustain them.
            if (laserPowerKw >= 400f && extraCapacitanceKj <= 0f && totalCap < laserPowerKw * 2.0f)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Evaluates whether a destroyed hold-position AD slot should generate a replacement need right now.
        /// </summary>
        public static bool ShouldReplaceHoldSlot(in HoldAdSlot slot, double now, in LogisticsTuning tuning, bool enemyTooClose, bool alreadyCovered)
        {
            if (alreadyCovered || enemyTooClose)
            {
                return false;
            }
            if (now - slot.LostAt > tuning.HoldAdSlotExpireSeconds)
            {
                return false;
            }
            // Repeatedly lost slot (>= 2 losses): require cooldown since last loss/attempt so AI does not feed a camped killzone.
            double gateTime = Math.Max(slot.LastAttemptAt, slot.LossCount >= 2 ? slot.LostAt : 0.0);
            if (gateTime > 0.0 && now - gateTime < tuning.HoldAdReplaceCooldownSeconds)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Computes a well-spaced perimeter spot around <paramref name="center"/> for deploying airbase air defences,
        /// maximizing minimum separation from <paramref name="existingAds"/>.
        /// </summary>
        public static XZ ComputePerimeterSpot(XZ center, IReadOnlyList<XZ> existingAds, float radiusMeters, int ringSamples = 12)
        {
            TryComputePerimeterSpot(center, existingAds, radiusMeters, null, out XZ best, ringSamples);
            return best;
        }

        /// <summary>
        /// Same, but only among the spots <paramref name="allowed"/> accepts (dry, off the runways). False when it accepts none.
        /// </summary>
        public static bool TryComputePerimeterSpot(XZ center, IReadOnlyList<XZ> existingAds, float radiusMeters, Func<XZ, bool> allowed,
            out XZ best, int ringSamples = 12)
        {
            int n = Math.Max(4, ringSamples);
            float r = Math.Max(50f, radiusMeters);
            best = new XZ(center.X + r, center.Z);
            float bestMinSep = -1f;
            for (int i = 0; i < n; i++)
            {
                double ang = (2.0 * Math.PI * i) / n;
                XZ candidate = new XZ(
                    center.X + (float)(Math.Cos(ang) * r),
                    center.Z + (float)(Math.Sin(ang) * r));
                if (allowed != null && !allowed(candidate))
                {
                    continue;
                }
                float minSep = float.MaxValue;
                if (existingAds != null && existingAds.Count > 0)
                {
                    for (int j = 0; j < existingAds.Count; j++)
                    {
                        float d = (float)XZ.Distance(candidate, existingAds[j]);
                        if (d < minSep)
                        {
                            minSep = d;
                        }
                    }
                }
                else
                {
                    best = candidate;
                    return true;
                }
                if (minSep > bestMinSep)
                {
                    bestMinSep = minSep;
                    best = candidate;
                }
            }
            return bestMinSep >= 0f;
        }

        /// <summary>
        /// Same, on a wider ring when every spot of the first is closer than <see cref="MinSpotSeparationMeters"/> to other air defence;
        /// when all rings are full, the spot with the most room.
        /// </summary>
        public static bool TryComputeFreePerimeterSpot(XZ center, IReadOnlyList<XZ> existingAds, float radiusMeters, Func<XZ, bool> allowed,
            out XZ best)
        {
            best = default;
            double bestSeparation = -1.0;
            for (int ring = 0; ring <= MaxWiderRings; ring++)
            {
                if (!TryComputePerimeterSpot(center, existingAds, radiusMeters + ring * WiderRingMeters, allowed, out XZ spot))
                {
                    continue;
                }
                double separation = double.MaxValue;
                for (int i = 0; existingAds != null && i < existingAds.Count; i++)
                {
                    separation = Math.Min(separation, XZ.Distance(spot, existingAds[i]));
                }
                if (separation > bestSeparation)
                {
                    bestSeparation = separation;
                    best = spot;
                }
                if (separation >= MinSpotSeparationMeters)
                {
                    break;
                }
            }
            return bestSeparation >= 0.0;
        }

        /// <summary>
        /// The allowed spot with the best <paramref name="view"/> (0..1) on all rings, at least <see cref="MinSpotSeparationMeters"/> from other
        /// air defence; among views less than <see cref="SameView"/> apart the one with the most room, then the inner one. Without a view, or
        /// when no spot is free, the same as without <paramref name="view"/>.
        /// </summary>
        public static bool TryComputeViewSpot(XZ center, IReadOnlyList<XZ> existingAds, float radiusMeters, Func<XZ, bool> allowed, Func<XZ, float> view,
            out XZ best, int ringSamples = 12)
        {
            best = default;
            if (view != null)
            {
                var spots = new List<(XZ Spot, float View, double Room)>();
                float top = 0f;
                for (int i = 0; i < (MaxWiderRings + 1) * ringSamples; i++)
                {
                    double r = Math.Max(50f, radiusMeters) + i / ringSamples * WiderRingMeters;
                    double ang = 2.0 * Math.PI * (i % ringSamples) / ringSamples;
                    var spot = new XZ(center.X + Math.Cos(ang) * r, center.Z + Math.Sin(ang) * r);
                    double room = double.MaxValue;
                    for (int j = 0; existingAds != null && j < existingAds.Count; j++)
                    {
                        room = Math.Min(room, XZ.Distance(spot, existingAds[j]));
                    }
                    if (room < MinSpotSeparationMeters || (allowed != null && !allowed(spot)))
                    {
                        continue;
                    }
                    float v = view(spot);
                    top = Math.Max(top, v);
                    spots.Add((spot, v, room));
                }
                double most = -1.0;
                foreach ((XZ spot, float v, double room) in spots)
                {
                    if (v > top - SameView && room > most)
                    {
                        most = room;
                        best = spot;
                    }
                }
                if (spots.Count > 0)
                {
                    return true;
                }
            }
            return TryComputeFreePerimeterSpot(center, existingAds, radiusMeters, allowed, out best);
        }

        private const float SameView = 0.05f;
        private const double MinSpotSeparationMeters = 60.0;
        private const float WiderRingMeters = 150f;
        private const int MaxWiderRings = 3;
    }
}
