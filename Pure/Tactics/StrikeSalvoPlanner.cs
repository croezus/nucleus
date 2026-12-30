using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Tactics
{
    /// <summary>Lifecycle state of a coordinated pair salvo (SEAD / Strike).</summary>
    public enum SalvoState : byte
    {
        None = 0,
        Plan,
        Position,
        Ready,
        Fire,
        Assess,
        Aborted,
    }

    /// <summary>Air-defence threat class relevant to salvo planning and jamming rules.</summary>
    public enum SalvoAdClass : byte
    {
        RadarSam = 0,
        IrSam,
        PointDef,
        Laser,
    }

    /// <summary>One known enemy surface air-defence site for salvo planning.</summary>
    public struct SalvoAdSite
    {
        public uint Id;
        public XZ Pos;
        public float Range;
        public SalvoAdClass Class;
        /// <summary>True when actively jammed. Honored only for <see cref="SalvoAdClass.RadarSam"/>.</summary>
        public bool Jammed;
    }

    /// <summary>Per-aircraft input to <see cref="StrikeSalvoPlanner"/>.</summary>
    public struct SalvoShooterInput
    {
        public uint BotId;
        public XZ Pos;
        public float Speed;
        public float WeaponRange;
        public float MunitionSpeed;
        /// <summary>Learned or fallback effective average missile speed (m/s) used for flight time = range / speed.</summary>
        public float EffectiveFlightSpeed;
        public float MunitionRcs;
        public float MunitionMass;
        public bool IsArad;
        public bool OverHorizon;
        public bool Ballistic;
        public bool BallisticDefence;
        public bool Nuclear;
        public bool HasMotor;
        public bool GlideBomb;
        public bool IsSubmunition;
        public int SalvoRounds;
        public float Alr;
        public bool Alive;
        public bool ShouldRtb;
        public float EvadingSeconds;
    }

    /// <summary>Per-aircraft coordinated launch plan.</summary>
    public struct SalvoShooterPlan
    {
        public uint BotId;
        public uint FireTargetId;
        public XZ FireTargetPos;
        public bool TargetsCorridorAd;
        public XZ LaunchPoint;
        public XZ HoldPoint;
        public float LaunchRange;
        public float FlightTime;
        public double LaunchAt;
        public double ImpactAt;
        public float Pk;
        public bool Valid;
    }

    /// <summary>Result of planning a coordinated salvo for a package.</summary>
    public sealed class SalvoPlanResult
    {
        public bool Feasible;
        public string AbortReason;
        public double ImpactTime;
        public double CorridorImpactTime;
        public float CombinedPk;
        /// <summary>Time the slowest shooter needs to its hold point, with <see cref="StrikeSalvoPlanner.TransitMargin"/>, s.</summary>
        public float MaxTransitSeconds;
        public readonly List<SalvoShooterPlan> Shooters = new List<SalvoShooterPlan>(4);

        public void Clear()
        {
            Feasible = false;
            AbortReason = null;
            ImpactTime = double.NaN;
            CorridorImpactTime = double.NaN;
            CombinedPk = 0f;
            MaxTransitSeconds = 0f;
            Shooters.Clear();
        }
    }

    /// <summary>Inputs for the pure salvo state transition function <see cref="StrikeSalvoPlanner.StepState"/>.</summary>
    public struct SalvoStepInput
    {
        public SalvoState CurrentState;
        public double Now;
        public double StartedAt;
        public float MaxWaitSeconds;
        public bool PlanFeasible;
        public bool AllPositioned;
        public bool HasSoj;
        public bool SojReady;
        public double EarliestLaunchAt;
        public double LatestLaunchAt;
        public double LatestImpactAt;
        public float PushLeadSeconds;
        public int ActiveShooters;
        public int InitialShooters;
        public bool SoloPkSufficient;
        public bool AnyFired;
        public bool AllFired;
    }

    /// <summary>
    /// Pure planner for coordinated pair salvos (SEAD / Strike): picks standoff launch points under ALR, inside the map, on the
    /// farthest ring not beyond the shooter itself where combined-salvo Pk passes the threshold, assigns ARADs to corridor radar SAMs (arriving 4 s earlier),
    /// computes simultaneous impact / staggered launch times, and drives the <c>Plan → Position → Ready → Fire → Assess</c>
    /// state machine. Zero Unity dependencies.
    /// </summary>
    public static class StrikeSalvoPlanner
    {
        /// <summary>Seconds earlier a corridor radar SAM is hit relative to the main target (3–5 s).</summary>
        public const double CorridorAdLeadSeconds = 4.0;

        /// <summary>Seconds before <c>LaunchAt</c> that <c>AssignmentPhase.Push</c> is granted so vanilla acquires and turns in.</summary>
        public const float DefaultPushLeadSeconds = 15f;

        /// <summary>Default combined wait timeout across positioning and jamming sync, s.</summary>
        public const float DefaultMaxWaitSeconds = 45f;

        /// <summary>Default minimum acceptable Pk for a planned salvo.</summary>
        public const float DefaultMinPk = 0.25f;

        /// <summary>Continuous defensive evasion beyond this duration drops a shooter from the salvo, s.</summary>
        public const float MaxEvadingSeconds = 10f;

        /// <summary>Hold-point standoff behind the launch point along the approach axis, m.</summary>
        public const float HoldBackMeters = 4000f;

        /// <summary>Allowance on the straight-line transit time for turns and detours.</summary>
        public const float TransitMargin = 1.25f;

        /// <summary>Longest time from the plan to the impact (flight to the launch point and of the missile), s. Longer: every shooter attacks on its own.</summary>
        public const float MaxPlanSeconds = 420f;

        private static readonly float[] RingFractions = { 0.90f, 0.76f, 0.62f, 0.48f, 0.36f };
        private static readonly double[] BearingOffsetsRad =
        {
            0.0,
            25.0 * Math.PI / 180.0, -25.0 * Math.PI / 180.0,
            55.0 * Math.PI / 180.0, -55.0 * Math.PI / 180.0,
            90.0 * Math.PI / 180.0, -90.0 * Math.PI / 180.0,
            135.0 * Math.PI / 180.0, -135.0 * Math.PI / 180.0,
            Math.PI,
        };

        /// <summary>True when a shooter can no longer participate in the salvo.</summary>
        public static bool IsShooterLost(bool alive, bool shouldRtb, float evadingSeconds)
        {
            return !alive || shouldRtb || evadingSeconds > MaxEvadingSeconds;
        }

        /// <summary>
        /// Computes launch points, targets, and coordinated launch/impact times for the active shooters.
        /// <paramref name="riskAt"/> returns the air-defence risk at a candidate launch point for a shooter (its bot id; null = 0 risk).
        /// Launch and hold points stay inside the map (<paramref name="mapSizeX"/>, <paramref name="mapSizeZ"/>; 0 = size unknown, no limit).
        /// </summary>
        public static void Plan(
            IReadOnlyList<SalvoShooterInput> shooters,
            IReadOnlyList<SalvoAdSite> adSites,
            uint mainTargetId,
            XZ mainTargetPos,
            bool targetMobile,
            bool targetHardened,
            bool targetIsAd,
            double now,
            float minPk,
            Func<XZ, uint, float> riskAt,
            SalvoPlanResult result,
            bool useReadyNowTiming = false,
            float readyMarginSeconds = DefaultPushLeadSeconds,
            double mapSizeX = 0.0,
            double mapSizeZ = 0.0)
        {
            result.Clear();
            if (shooters == null || shooters.Count == 0)
            {
                result.AbortReason = "no_shooters";
                return;
            }

            // Assign a target to each active shooter.
            int activeCount = 0;
            bool mainCovered = !IsRadarSam(adSites, mainTargetId); // only a radar SAM is a target for an ARAD
            for (int i = 0; i < shooters.Count; i++)
            {
                SalvoShooterInput sh = shooters[i];
                mainCovered |= IsActive(in sh) && !sh.IsArad;
            }
            var targets = new SalvoAdSite[shooters.Count];
            var taken = new List<uint>(shooters.Count);
            for (int i = 0; i < shooters.Count; i++)
            {
                SalvoShooterInput sh = shooters[i];
                if (!IsActive(in sh))
                {
                    continue;
                }
                activeCount++;
                targets[i] = new SalvoAdSite { Id = mainTargetId, Pos = mainTargetPos };
                if (!sh.IsArad)
                {
                    continue;
                }
                if (!mainCovered)
                {
                    mainCovered = true; // the package's own SAM comes before the others on the way
                    continue;
                }
                if (TryFindCorridorRadarSam(adSites, sh.Pos, mainTargetPos, mainTargetId, taken, out SalvoAdSite sam))
                {
                    targets[i] = sam;
                    taken.Add(sam.Id);
                }
            }
            if (activeCount == 0)
            {
                result.AbortReason = "no_shooters";
                return;
            }

            // Pick target + safest farthest launch point passing Pk for each active shooter.
            double latestImpactT = double.NegativeInfinity;
            bool anyMainTarget = false;
            float sumLogMiss = 0f;

            for (int i = 0; i < shooters.Count; i++)
            {
                SalvoShooterInput sh = shooters[i];
                if (!IsActive(in sh))
                {
                    continue;
                }

                uint fireTargetId = targets[i].Id;
                XZ fireTargetPos = targets[i].Pos;
                bool isCorridorAd = fireTargetId != mainTargetId;
                bool fireTargetIsAd = isCorridorAd || targetIsAd;

                if (!isCorridorAd)
                {
                    anyMainTarget = true;
                }

                int combinedRounds = RoundsOn(shooters, targets, fireTargetId);

                float flightSpeed = sh.EffectiveFlightSpeed > 50f
                    ? sh.EffectiveFlightSpeed
                    : (sh.MunitionSpeed > 50f ? sh.MunitionSpeed : 300f);
                float acSpeed = Math.Max(50f, sh.Speed);

                bool found = TryPickLaunchPoint(
                    in sh, adSites, fireTargetPos,
                    isCorridorAd ? false : targetMobile,
                    isCorridorAd ? false : targetHardened,
                    fireTargetIsAd,
                    combinedRounds, minPk, riskAt,
                    acSpeed, flightSpeed, readyMarginSeconds, mapSizeX, mapSizeZ,
                    out XZ launchPt, out float launchRange, out float pk, out string failReason);

                if (!found)
                {
                    result.Clear();
                    result.AbortReason = failReason;
                    return;
                }

                float tof = launchRange / flightSpeed;
                double transitSec = useReadyNowTiming
                    ? readyMarginSeconds
                    : XZ.Distance(sh.Pos, launchPt) / acSpeed + readyMarginSeconds;
                double requiredMainImpact = now + transitSec + tof + (isCorridorAd ? CorridorAdLeadSeconds : 0.0);
                if (requiredMainImpact > latestImpactT)
                {
                    latestImpactT = requiredMainImpact;
                }

                XZ holdPt = MapBounds.Clamp(ComputeHoldPoint(launchPt, fireTargetPos, HoldBackMeters), mapSizeX, mapSizeZ);
                result.MaxTransitSeconds = Math.Max(result.MaxTransitSeconds, (float)(XZ.Distance(sh.Pos, holdPt) / acSpeed) * TransitMargin);
                result.Shooters.Add(new SalvoShooterPlan
                {
                    BotId = sh.BotId,
                    FireTargetId = fireTargetId,
                    FireTargetPos = fireTargetPos,
                    TargetsCorridorAd = isCorridorAd,
                    LaunchPoint = launchPt,
                    HoldPoint = holdPt,
                    LaunchRange = launchRange,
                    FlightTime = tof,
                    Pk = pk,
                    Valid = true,
                });

                float clampedPk = Math.Max(0.01f, Math.Min(0.99f, pk));
                sumLogMiss += (float)Math.Log(1.0 - clampedPk);
            }

            if (result.Shooters.Count == 0)
            {
                result.AbortReason = "no_shooters";
                return;
            }

            // Compute individual impact and launch times from common impact time T.
            double mainImpactT = latestImpactT;
            double corridorImpactT = anyMainTarget ? mainImpactT - CorridorAdLeadSeconds : mainImpactT;
            for (int i = 0; i < result.Shooters.Count; i++)
            {
                SalvoShooterPlan sp = result.Shooters[i];
                double imp = sp.TargetsCorridorAd && anyMainTarget ? corridorImpactT : mainImpactT;
                sp.ImpactAt = imp;
                sp.LaunchAt = imp - sp.FlightTime;
                result.Shooters[i] = sp;
            }

            result.Feasible = true;
            result.ImpactTime = mainImpactT;
            result.CorridorImpactTime = corridorImpactT;
            result.CombinedPk = 1f - (float)Math.Exp(sumLogMiss);
        }

        /// <summary>Pure state transition function for <c>Plan → Position → Ready → Fire → Assess</c>.</summary>
        public static SalvoState StepState(in SalvoStepInput inp, out string abortReason)
        {
            abortReason = null;
            if (inp.CurrentState == SalvoState.None || inp.CurrentState == SalvoState.Aborted)
            {
                return inp.CurrentState;
            }
            if (inp.ActiveShooters <= 0)
            {
                abortReason = "no_shooters";
                return SalvoState.Aborted;
            }
            if (inp.ActiveShooters == 1 && inp.InitialShooters >= 2 && !inp.SoloPkSufficient)
            {
                abortReason = "solo_low_pk";
                return SalvoState.Aborted;
            }
            if (inp.CurrentState != SalvoState.Fire && inp.CurrentState != SalvoState.Assess)
            {
                float maxWait = inp.MaxWaitSeconds > 0f ? inp.MaxWaitSeconds : DefaultMaxWaitSeconds;
                if (!double.IsNaN(inp.StartedAt) && inp.Now - inp.StartedAt >= maxWait)
                {
                    abortReason = "timeout";
                    return SalvoState.Aborted;
                }
            }

            switch (inp.CurrentState)
            {
                case SalvoState.Plan:
                    if (!inp.PlanFeasible)
                    {
                        abortReason = "plan_infeasible";
                        return SalvoState.Aborted;
                    }
                    return SalvoState.Position;

                case SalvoState.Position:
                    if (inp.AllPositioned && (!inp.HasSoj || inp.SojReady))
                    {
                        return SalvoState.Ready;
                    }
                    return SalvoState.Position;

                case SalvoState.Ready:
                    if (!double.IsNaN(inp.EarliestLaunchAt) && inp.Now >= inp.EarliestLaunchAt - inp.PushLeadSeconds)
                    {
                        return SalvoState.Fire;
                    }
                    return SalvoState.Ready;

                case SalvoState.Fire:
                    if (inp.AllFired)
                    {
                        return SalvoState.Assess;
                    }
                    if (!double.IsNaN(inp.LatestLaunchAt) && inp.Now >= inp.LatestLaunchAt + 15.0)
                    {
                        return inp.AnyFired ? SalvoState.Assess : SalvoState.Aborted;
                    }
                    if (!double.IsNaN(inp.LatestImpactAt) && inp.Now >= inp.LatestImpactAt + 5.0)
                    {
                        return SalvoState.Assess;
                    }
                    return SalvoState.Fire;

                case SalvoState.Assess:
                default:
                    return SalvoState.Assess;
            }
        }

        private static bool IsActive(in SalvoShooterInput sh)
        {
            return !IsShooterLost(sh.Alive, sh.ShouldRtb, sh.EvadingSeconds) && sh.WeaponRange > 0f;
        }

        private static bool IsRadarSam(IReadOnlyList<SalvoAdSite> adSites, uint id)
        {
            for (int i = 0; adSites != null && i < adSites.Count; i++)
            {
                if (adSites[i].Id == id && adSites[i].Class == SalvoAdClass.RadarSam && adSites[i].Range > 0f)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Rounds the active shooters send at one target; ARADs count only where nothing else is fired at it.</summary>
        private static int RoundsOn(IReadOnlyList<SalvoShooterInput> shooters, SalvoAdSite[] targets, uint targetId)
        {
            int arad = 0;
            int other = 0;
            for (int i = 0; i < shooters.Count; i++)
            {
                SalvoShooterInput sh = shooters[i];
                if (!IsActive(in sh) || targets[i].Id != targetId)
                {
                    continue;
                }
                int rounds = Math.Max(1, sh.SalvoRounds);
                if (sh.IsArad) arad += rounds;
                else other += rounds;
            }
            return Math.Max(1, other > 0 ? other : arad);
        }

        /// <summary>The nearest radar SAM on the way, one nobody has taken first, the main target last.</summary>
        private static bool TryFindCorridorRadarSam(
            IReadOnlyList<SalvoAdSite> adSites, XZ shooterPos, XZ mainTargetPos, uint mainTargetId, List<uint> taken, out SalvoAdSite best)
        {
            best = default;
            bool found = false;
            if (adSites == null)
            {
                return false;
            }
            double bestDist = double.MaxValue;
            for (int i = 0; i < adSites.Count; i++)
            {
                SalvoAdSite ad = adSites[i];
                if (ad.Class != SalvoAdClass.RadarSam || ad.Range <= 0f)
                {
                    continue;
                }
                if (!AgShotPk.CoversCorridorOrTarget(ad.Pos, ad.Range, shooterPos, mainTargetPos, 5000f))
                {
                    continue;
                }
                double score = XZ.Distance(shooterPos, ad.Pos)
                    + (ad.Id == mainTargetId ? 2000000.0 : taken.Contains(ad.Id) ? 1000000.0 : 0.0);
                if (score < bestDist)
                {
                    bestDist = score;
                    best = ad;
                    found = true;
                }
            }
            return found;
        }

        private static bool TryPickLaunchPoint(
            in SalvoShooterInput sh,
            IReadOnlyList<SalvoAdSite> adSites,
            XZ fireTargetPos,
            bool targetMobile,
            bool targetHardened,
            bool targetIsAd,
            int combinedSalvoRounds,
            float minPk,
            Func<XZ, uint, float> riskAt,
            float aircraftSpeed,
            float flightSpeed,
            float readyMarginSeconds,
            double mapSizeX,
            double mapSizeZ,
            out XZ launchPoint,
            out float launchRange,
            out float bestPk,
            out string failReason)
        {
            launchPoint = default;
            launchRange = 0f;
            bestPk = 0f;
            failReason = null;
            bool anySafePoint = false;
            bool anyTooLong = false;

            double baseAngle = Math.Atan2(sh.Pos.Z - fireTargetPos.Z, sh.Pos.X - fireTargetPos.X);
            double distance = XZ.Distance(sh.Pos, fireTargetPos);
            if (distance < 1.0)
            {
                baseAngle = 0.0;
            }

            // First the rings not beyond the shooter, farthest first: one already in range fires from where it is. Farther ones only
            // when none of these will do, nearest first.
            float[] rings = RingsFor(sh.WeaponRange, (float)distance);
            for (int ri = 0; ri < rings.Length; ri++)
            {
                float r = rings[ri];
                if (r < 500f)
                {
                    continue;
                }

                bool ringHasCandidate = false;
                XZ ringBestPt = default;
                float ringBestRisk = float.MaxValue;
                float ringBestPk = 0f;
                double ringBestTransit = double.MaxValue;

                for (int bi = 0; bi < BearingOffsetsRad.Length; bi++)
                {
                    double ang = baseAngle + BearingOffsetsRad[bi];
                    var pt = new XZ(fireTargetPos.X + Math.Cos(ang) * r, fireTargetPos.Z + Math.Sin(ang) * r);
                    if (!MapBounds.Contains(pt, mapSizeX, mapSizeZ, MapBounds.DefaultMarginMeters))
                    {
                        continue; // no risk is known out there, so such a point would always look the safest
                    }
                    float risk = riskAt != null ? riskAt(pt, sh.BotId) : 0f;
                    if (risk > sh.Alr)
                    {
                        continue;
                    }
                    anySafePoint = true;

                    AgShotPkResult pkRes = EvaluateCorridorPk(
                        in sh, pt, fireTargetPos, r, targetMobile, targetHardened, targetIsAd, combinedSalvoRounds, adSites);
                    if (pkRes.Pk < minPk)
                    {
                        continue;
                    }
                    double transit = XZ.Distance(sh.Pos, pt);
                    if (transit / aircraftSpeed + readyMarginSeconds + r / flightSpeed > MaxPlanSeconds)
                    {
                        anyTooLong = true;
                        continue;
                    }
                    bool sameRisk = Math.Abs(risk - ringBestRisk) <= 0.02f;
                    bool better = pkRes.Pk > ringBestPk + 0.01f
                        || (pkRes.Pk >= ringBestPk - 0.01f && transit < ringBestTransit);
                    if (!ringHasCandidate || risk < ringBestRisk - 0.02f || (sameRisk && better))
                    {
                        ringHasCandidate = true;
                        ringBestPt = pt;
                        ringBestRisk = risk;
                        ringBestPk = pkRes.Pk;
                        ringBestTransit = transit;
                    }
                }

                if (ringHasCandidate)
                {
                    launchPoint = ringBestPt;
                    launchRange = r;
                    bestPk = ringBestPk;
                    return true;
                }
            }

            failReason = anyTooLong ? "too_long" : anySafePoint ? "low_pk" : "no_safe_point";
            return false;
        }

        /// <summary>Launch ranges to try, in order: not beyond the shooter's own distance from far to near, then the ones beyond it from near to far.</summary>
        private static float[] RingsFor(float weaponRange, float distance)
        {
            int n = RingFractions.Length;
            bool inRange = distance < weaponRange * RingFractions[0];
            var rings = new float[inRange ? n + 1 : n];
            int k = 0;
            if (inRange)
            {
                rings[k++] = distance;
            }
            for (int i = 0; i < n; i++)
            {
                float r = weaponRange * RingFractions[i];
                if (!inRange || r < distance)
                {
                    rings[k++] = r;
                }
            }
            for (int i = n - 1; i >= 0 && k < rings.Length; i--)
            {
                float r = weaponRange * RingFractions[i];
                if (r >= distance)
                {
                    rings[k++] = r;
                }
            }
            return rings;
        }

        private static AgShotPkResult EvaluateCorridorPk(
            in SalvoShooterInput sh,
            XZ launchPt,
            XZ targetPos,
            float range,
            bool targetMobile,
            bool targetHardened,
            bool targetIsAd,
            int combinedSalvoRounds,
            IReadOnlyList<SalvoAdSite> adSites)
        {
            int radarSam = 0;
            int irSam = 0;
            int pointDef = 0;
            int laserAd = 0;
            bool allRadarJammed = true;

            if (adSites != null)
            {
                for (int i = 0; i < adSites.Count; i++)
                {
                    SalvoAdSite ad = adSites[i];
                    if (ad.Range <= 0f)
                    {
                        continue;
                    }
                    if (!AgShotPk.CoversCorridorOrTarget(ad.Pos, ad.Range, launchPt, targetPos, 5000f))
                    {
                        continue;
                    }
                    switch (ad.Class)
                    {
                        case SalvoAdClass.RadarSam:
                            radarSam++;
                            // Jamming only weakens radar SAMs; IR/guns/lasers are unaffected.
                            if (!ad.Jammed)
                            {
                                allRadarJammed = false;
                            }
                            break;
                        case SalvoAdClass.IrSam:
                            irSam++;
                            break;
                        case SalvoAdClass.PointDef:
                            pointDef++;
                            break;
                        case SalvoAdClass.Laser:
                            laserAd++;
                            break;
                    }
                }
            }

            var inp = new AgShotPkInput
            {
                Range = range,
                MaxRange = sh.WeaponRange,
                MunitionSpeed = sh.MunitionSpeed,
                MunitionRcs = sh.MunitionRcs,
                MunitionMass = sh.MunitionMass,
                HasMotor = sh.HasMotor,
                GlideBomb = sh.GlideBomb,
                IsGravityBomb = false,
                IsSubmunition = sh.IsSubmunition,
                IsArad = sh.IsArad,
                OverHorizon = sh.OverHorizon,
                Ballistic = sh.Ballistic,
                BallisticDefence = sh.BallisticDefence,
                Nuclear = sh.Nuclear,
                IsGun = false,
                SalvoRounds = Math.Max(1, combinedSalvoRounds),
                TargetMobile = targetMobile,
                TargetHardened = targetHardened,
                TargetIsAd = targetIsAd,
                RadarSamCovering = radarSam,
                IrSamCovering = irSam,
                PointDefCovering = pointDef,
                LaserAdCovering = laserAd,
                SuppressedBySead = radarSam > 0 && allRadarJammed,
                ActiveMissilesOnTarget = 0,
            };
            return AgShotPk.Evaluate(in inp);
        }

        private static XZ ComputeHoldPoint(XZ launchPt, XZ targetPos, float backMeters)
        {
            double dx = launchPt.X - targetPos.X;
            double dz = launchPt.Z - targetPos.Z;
            double len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1.0)
            {
                return launchPt;
            }
            return new XZ(launchPt.X + dx / len * backMeters, launchPt.Z + dz / len * backMeters);
        }
    }
}
