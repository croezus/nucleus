using System.Collections.Generic;
using Nucleus.AI.Tactics;
using Nucleus.AI.Terrain;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Tactics;
using Nucleus.Pure.Terrain;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// Full-spectrum air-to-air missile launches (0.17.0): picks the best missile across every live A-A station (IR, ARH, SARH) via
    /// <see cref="WeaponChoice"/>, respects flare-dumping discipline, WVR/BVR shoot-look reset, BDA hold, and max missiles in flight.
    /// Called from BVR, MissileEngage, WVR, Merge, and the pre-warning crank.
    /// </summary>
    internal static class MissileLaunch
    {
        /// <summary>Internal-bay launch delay is 0.6–1.7 s (IL); after this the missile is either in flight or failed.</summary>
        private const float LaunchSettleSeconds = 3f;

        /// <summary>Seconds between two <c>brain_launch_hold</c> events of one bot.</summary>
        private const float HoldTraceSeconds = 5f;

        /// <summary>Height above the ground a target is expected to drop to when it hides, and the margin over the altitude that clears the ridge, m.</summary>
        private const float DuckedAgl = 30f;
        private const float ClimbMargin = 120f;

        /// <summary>Longer side of the map, km (the long-range launch cap depends on it).</summary>
        internal static float MapSizeKm => Mathf.Max(MapInfo.SizeX, MapInfo.SizeZ) * 0.001f;

        /// <summary>
        /// The bot's launch range with its longest missile against an enemy with no closure (V4), for the BVR commit range. The cap is the same
        /// as at launch, so the bot commits just outside the range it will really shoot from.
        /// </summary>
        internal static float LaunchReach(BrainContext c, bool nonFighter) =>
            Ranges.Rlaunch(c.Own.BestRange, c.Own.BestRange, c.Skill, nonFighter, false, c.Self.Y, MapSizeKm, false, c.Own.HasRadarMissile);

        /// <summary>Fires one missile at the current target when the weapon selection and launch rules allow it.</summary>
        public static void MaybeLaunch(BrainContext c)
        {
            PilotBrain b = c.B;
            LaunchState s = b.Launch;
            Unit target = b.Target;
            if (!BrainConfig.OnFeature(BrainConfig.Launch) || target == null || target.disabled || !b.Geo.Valid || c.Now < s.NextLaunchCheckAt)
            {
                return;
            }
            using var perf = Perf.Stage(PerfStage.BrainLaunch);
            s.NextLaunchCheckAt = c.Now + 0.25f;
            s.InFlight = InFlightAt(c, target.persistentID);

            bool inWvr = b.Wvr.InWvr.On;
            // Fix 0.16.2 bug: reset shoot_look infinite gate once the previous missile has settled and left the air.
            if (s.InFlight == 0 && float.IsPositiveInfinity(s.NextShotAt) && c.Now - s.LastLaunchAt > LaunchSettleSeconds)
            {
                s.NextShotAt = c.Now + LaunchRules.ShootLookDelay(inWvr);
            }

            // V4: a long shot flies for up to a minute; do not wait for its result once the range has closed.
            if (s.InFlight > 0 && float.IsPositiveInfinity(s.NextShotAt) && s.LongShotTargetId == target.persistentID.Id
                && LaunchRules.FollowUpOpen(b.Geo.Range, s.LongShotRange))
            {
                s.NextShotAt = c.Now;
                s.LongShotRange = 0f;
            }

            if (c.Own.AaStationCount <= 0 || c.Own.AaStations == null || c.Own.AaSpecs == null)
            {
                s.LastCheck = LaunchRules.NotReady;
                s.LastWeapon = "-";
                return;
            }

            RefreshSpecs(c);

            Aircraft tgtAircraft = target as Aircraft;
            Missile tgtMissile = target as Missile;
            bool isMissileTarget = tgtMissile != null;
            WeaponInfo tgtMissileWi = isMissileTarget ? tgtMissile.GetWeaponInfo() : null;
            bool isPiledriver = tgtMissileWi != null
                && MissileIntercept.IsPiledriver(tgtMissileWi.weaponName, tgtMissileWi.shortName);
            bool awacsHunt = BvrMode.IsAwacsHuntTarget(c, target);
            // An AWACS with self-defence IR missiles still flies like a transport: no fighter's launch range or notch.
            bool nonFighter = awacsHunt || tgtAircraft == null || !AirLoadouts.Get(tgtAircraft, c.Now).HasAnyAirWeapon;
            bool targetFlaring = tgtAircraft != null && VisionTick.DroppingFlares(tgtAircraft);
            bool targetAb = tgtAircraft != null && VisionTick.InAfterburner(tgtAircraft);
            bool factionTrack = c.Hq != null && c.Hq.IsTargetPositionAccurate(target, 2000f);
            bool threatened = Threatened(c);

            int totalAaAmmo = 0;
            int longAaAmmo = 0;
            int irAmmo = 0;
            for (int i = 0; i < c.Own.AaStationCount; i++)
            {
                totalAaAmmo += c.Own.AaSpecs[i].Ammo;
                if (c.Own.AaSpecs[i].IsRadar && Ranges.IsLongMissile(c.Own.AaSpecs[i].MaxRange))
                {
                    longAaAmmo += c.Own.AaSpecs[i].Ammo;
                }
                irAmmo += c.Own.AaSpecs[i].Seeker == AaSeekerKind.Ir ? c.Own.AaSpecs[i].Ammo : 0;
            }
            bool lowAmmo = totalAaAmmo <= 2;
            bool useShotPk = !isMissileTarget && (BrainConfig.ShotPk == null || BrainConfig.ShotPk.Value);

            uint tgtId = target.persistentID.Id;
            if (CnoEvilCompat.Active && s.Doctrine.SkipRadar(tgtId, c.Now))
            {
                PreferIr(c);
            }
            if (s.FlareRollTargetId != tgtId || c.Now >= s.FlareRollUntil)
            {
                s.FlareRollTargetId = tgtId;
                s.FlareRollUntil = c.Now + 2.0f;
                s.FlareRollValue = Rng.Main.NextDouble();
            }

            bool reserveLongAa = !awacsHunt && !isMissileTarget && c.Bot.Assignment != null && c.Bot.Assignment.AwacsHunt
                && !Pure.Director.AwacsCounterPolicy.MayUseLongAaOnOther(longAaAmmo, b.Geo.Range, threatened);
            if (!useShotPk)
            {
                s.PkFlares = -1;
                s.PkIrHeat = float.NaN;
                s.PkIrIdle = float.NaN;
            }
            var selInput = new WeaponSelectionInput
            {
                Range = b.Geo.Range,
                Closure = b.Geo.Closure,
                Ata = b.Geo.Ata,
                HisAta = b.Geo.HisAta,
                InWvr = inWvr,
                TargetFlaring = targetFlaring,
                TargetAfterburner = targetAb,
                TargetIsMissile = isMissileTarget,
                TargetIsPiledriver = isPiledriver,
                TargetSpeed = target.speed,
                TargetHasIr = target.HasIRSignature(),
                OwnTrack = b.Geo.Seen,
                FactionTrack = factionTrack,
                NonFighter = nonFighter,
                Threatened = threatened,
                Skill = c.Skill,
                FlareHoldEnabled = !isMissileTarget && (BrainConfig.FlareHold == null || BrainConfig.FlareHold.Value),
                FlareRoll = s.FlareRollValue,
                UseShotPk = useShotPk,
                PkThresholdScale = BrainConfig.ShotPkScale != null ? BrainConfig.ShotPkScale.Value : 1f,
                OwnAlt = c.Self.Y,
                MapSizeKm = MapSizeKm,
                PreferLongAa = awacsHunt,
                ReserveLongAa = reserveLongAa,
                NoIrLeft = irAmmo <= 0,
                PkInput = useShotPk ? BuildPkInput(c, target, tgtAircraft, inWvr, nonFighter, threatened, targetFlaring, targetAb, lowAmmo, totalAaAmmo) : default,
            };

            WeaponPick pick = WeaponChoice.Pick(c.Own.AaSpecs, c.Own.AaStationCount, in selInput);
            if (!pick.Found)
            {
                s.LastCheck = pick.RejectReason;
                s.LastPk = 0f;
                s.LastMinPk = 0f;
                TraceHold(c, in pick, 0f);
                return;
            }

            WeaponStation station = c.Own.AaStations[pick.SpecIndex];
            AaWeaponSpec chosen = c.Own.AaSpecs[pick.SpecIndex];
            WeaponInfo info = station.WeaponInfo;
            s.LastWeapon = info != null ? (info.shortName ?? info.weaponName ?? "?") : "?";
            if (isMissileTarget)
            {
                float tbmPk = MissileIntercept.ShotPk(b.Geo.Range, pick.Rdyn, chosen.MinRange, b.Geo.Ata, chosen.BoresightDeg, b.Geo.Closure, chosen.MaxSpeed, isPiledriver);
                pick.Pk = tbmPk;
                pick.MinPk = 0.25f;
                pick.LowPk = tbmPk < 0.25f;
            }
            s.LastPk = pick.Pk;
            s.LastMinPk = pick.MinPk;
            bool pressure = false;
            if (pick.LowPk && !nonFighter && !isMissileTarget && chosen.Seeker == AaSeekerKind.Ir && c.Skill >= PressureSkill)
            {
                int irLeft = 0;
                for (int i = 0; i < c.Own.AaStationCount; i++)
                {
                    irLeft += c.Own.AaSpecs[i].Seeker == AaSeekerKind.Ir ? c.Own.AaSpecs[i].Ammo : 0;
                }
                pressure = ShotPk.Pressure(b.Geo.Range, b.Geo.HisAta, pick.Pk, s.InFlight, irLeft, c.Now - s.PressureAt);
                pick.LowPk = !pressure;
            }

            bool flip = b.Flip.Flying(c.Now);
            if (flip)
            {
                // V59: the pilot gave his speed for this shot.
                pick.LowPk = pick.BadGeometry = pick.FlareHold = false;
            }

            bool awacsScimitarSalvo = awacsHunt && chosen.IsRadar && Ranges.IsLongMissile(chosen.MaxRange);
            if (awacsScimitarSalvo)
            {
                float minLaunchAlt = BrainConfig.AwacsHuntMinLaunchAltMeters != null
                    ? BrainConfig.AwacsHuntMinLaunchAltMeters.Value
                    : Pure.Director.AwacsCounterPolicy.DefaultMinLaunchAltMeters;
                float flameout = c.Aircraft.definition != null ? EngineBook.Get(c.Aircraft.definition).FlameoutAltitude : 0f;
                if (!Pure.Director.AwacsCounterPolicy.ReadyForHighAltSalvo(c.Self.Y, target.GlobalPosition().y, b.Geo.Range, minLaunchAlt, flameout,
                    b.Bvr.HuntClimbBlocked))
                {
                    s.LastCheck = "climbing";
                    TraceHold(c, in pick, chosen.MaxRange);
                    return;
                }
            }

            bool trackOk = chosen.Seeker == AaSeekerKind.Ir ? b.Geo.Seen : (b.Geo.Seen || factionTrack);
            int maxPerTarget = isMissileTarget
                ? (lowAmmo ? 1 : MissileIntercept.MaxFriendlyMissilesPerTbm)
                : awacsScimitarSalvo
                    ? (BrainConfig.AwacsHuntMaxInFlight != null
                        ? BrainConfig.AwacsHuntMaxInFlight.Value
                        : Pure.Director.AwacsCounterPolicy.DefaultMaxInFlight)
                    : (lowAmmo ? 1 : BrainConfig.MaxMissilesPerTarget.Value);
            var check = new LaunchCheck
            {
                Range = b.Geo.Range,
                Rlaunch = pick.Rlaunch,
                MinRange = chosen.MinRange,
                OffBoresight = b.Geo.Ata,
                BoresightLimit = chosen.BoresightDeg,
                InFlightAtTarget = s.InFlight,
                MaxPerTarget = maxPerTarget,
                StationReady = chosen.Ready,
                TrackOk = trackOk,
                Now = c.Now,
                NextShotAt = s.NextShotAt,
                FlareHold = pick.FlareHold,
                BadGeometry = pick.BadGeometry,
                LowPk = pick.LowPk,
                HoldFire = b.Bvr.ElementControlled && b.Bvr.Tactic == Pure.Element.Tactic.Cover && !b.Bvr.CoverMayShoot
                    && ElementConfig.On && ElementConfig.CoverHoldsFire.Value && !inWvr && !selInput.Threatened,
            };
            if (BdaGuard.On && inWvr && tgtAircraft != null)
            {
                BdaGuard.LookAgain(c.Bot, target, c.Now, true, targetFlaring || Mathf.Abs(b.Wvr.HisYawRate) > 0.1f);
            }
            BdaVerdict bda = BdaGuard.On ? BdaGuard.Judge(c.Bot, target, c.Now) : BdaVerdict.Clear;
            check.BdaHold = bda != BdaVerdict.Clear;
            string why = LaunchRules.Check(in check);
            if (s.PathTargetId != tgtId || s.PathRadar != chosen.IsRadar || s.PathLoft != chosen.LoftAmount)
            {
                s.PathTargetId = tgtId;
                s.PathRadar = chosen.IsRadar;
                s.PathLoft = chosen.LoftAmount;
                s.NextPathAt = float.NegativeInfinity;
                s.PathTerrain = false;
                s.PathFriendly = false;
                s.PathRequiredY = 0f;
                s.PathPreferredY = 0f;
            }
            s.WithoutPath = why;
            s.MinRange = chosen.MinRange;
            if (LaunchRules.NeedsPath(why, c.Now, s.NextPathAt))
            {
                s.NextPathAt = c.Now + LaunchRules.PathRefreshSeconds;
                s.PathTerrain = !HasClearLaunchPath(c, target, chosen.IsRadar, chosen.LoftAmount, out s.PathRequiredY, out s.PathPreferredY);
                s.PathFriendly = HasFriendlyInFireLine(c, target);
            }
            if (LaunchRules.PathCounts(why))
            {
                check.TerrainBlocked = s.PathTerrain;
                check.FriendlyBlocked = s.PathFriendly;
                why = LaunchRules.Check(in check);
            }
            if (check.BdaHold && ReferenceEquals(why, LaunchRules.Bda))
            {
                BdaGuard.TraceVeto(c.Bot, target, bda, BdaGuard.ByBrain);
            }
            s.LastCheck = why;
            // M9: prevent rapid IR missile spam at close range / against flaring targets after a miss or decoy.
            if (!chosen.IsRadar && s.LastIrTargetId == tgtId && c.Now - s.LastIrShotAt < 6.5f && (targetFlaring || b.Geo.Range < 2500f))
            {
                s.LastCheck = "ir_spacing";
                TraceHold(c, in pick, chosen.MaxRange);
                return;
            }
            if (!ReferenceEquals(why, LaunchRules.Ok))
            {
                TraceHold(c, in pick, chosen.MaxRange);
                return;
            }
            if (!CnoEvilCompat.MayLaunch(c.Aircraft, target, info))
            {
                s.Doctrine.Refused(tgtId, c.Now);
                s.LastCheck = LaunchRules.CnoTrack;
                TraceHold(c, in pick, chosen.MaxRange);
                return;
            }
            if (!Executor.FireMissile(c, station, target))
            {
                return;
            }
            s.Doctrine.Fired();

            s.InFlight++;
            s.LastLaunchAt = c.Now;
            if (pressure)
            {
                s.PressureAt = c.Now;
            }
            if (!chosen.IsRadar)
            {
                s.LastIrTargetId = tgtId;
                s.LastIrShotAt = c.Now;
            }
            if (chosen.IsRadar)
            {
                b.Bvr.ClimbShotTarget = b.Bvr.Climb.Active ? tgtId : 0;
                b.Bvr.ClimbShotY = c.Self.Y;
                b.Bvr.NextClimbShotCheckAt = 0f;
                b.LastOwnRadarLaunchAt = c.Now;
                b.PostLaunchHoldUntil = c.Now + DefeatPlanner.PostLaunchHold(c.Skill, Rng.Main.NextDouble());
            }
            double roll = Rng.Main.NextDouble();
            float ssChance = BrainConfig.ShootShootChance.Value * Pure.Risk.AmmoRiskPolicy.ShootShootChanceScale(totalAaAmmo);
            bool longShot = LaunchRules.IsLongShot(chosen.IsRadar, b.Geo.Range, pick.Rlaunch);
            s.LongShotTargetId = tgtId;
            s.LongShotRange = longShot ? b.Geo.Range : 0f;
            bool shootShoot = !lowAmmo && !longShot && s.InFlight < check.MaxPerTarget && roll < ssChance;
            string doctrineTag;
            if (awacsScimitarSalvo)
            {
                float baseDelay = BrainConfig.AwacsHuntSalvoDelaySeconds != null
                    ? BrainConfig.AwacsHuntSalvoDelaySeconds.Value
                    : Pure.Director.AwacsCounterPolicy.DefaultSalvoDelaySeconds;
                float delay = Pure.Director.AwacsCounterPolicy.SalvoDelaySeconds(baseDelay, c.Bot.Assignment.AwacsHuntSlot);
                s.NextShotAt = c.Now + delay;
                doctrineTag = "awacs_salvo";
            }
            else
            {
                s.NextShotAt = shootShoot ? c.Now + LaunchRules.ShootShootGap : float.PositiveInfinity;
                doctrineTag = shootShoot ? "shoot_shoot" : "shoot_look";
            }
            doctrineTag = flip ? "flip" : pressure ? "pressure" : doctrineTag;
            AirLoadouts.Forget(c.Aircraft.persistentID.Id);

            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainLaunch);
            e.A = s.LastWeapon;
            e.B = doctrineTag;
            e.I0 = target.persistentID.Id;
            e.I1 = s.InFlight;
            e.F0 = b.Geo.Range;
            e.F1 = pick.Rdyn;
            e.F2 = pick.Rlaunch;
            e.F3 = b.Bvr.Mar;
            e.F4 = 180f - b.Geo.HisAta;
            e.F5 = b.Geo.Closure;
            e.F6 = c.Skill;
            e.F7 = chosen.MaxRange;
            e.F8 = pick.Pk;
            e.F9 = pick.Eta;
            e.F10 = s.PkFlares;
            e.F11 = s.PkIrHeat;
            e.F12 = s.PkIrIdle;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>V15: from this skill on a pilot spends a missile only to make the enemy defend.</summary>
        private const float PressureSkill = 1.5f;

        private static void RefreshSpecs(BrainContext c)
        {
            // Refresh live ammo and readiness on the cached spec array (zero allocation).
            for (int i = 0; i < c.Own.AaStationCount; i++)
            {
                WeaponStation st = c.Own.AaStations[i];
                AaWeaponSpec spec = c.Own.AaSpecs[i];
                if (st != null)
                {
                    spec.Ammo = st.Ammo;
                    spec.Ready = st.Ready() && !st.SalvoInProgress && st.Ammo > 0 && !st.SafetyIsOn(c.Aircraft);
                }
                else
                {
                    spec.Ammo = 0;
                    spec.Ready = false;
                }
                c.Own.AaSpecs[i] = spec;
            }
        }

        /// <summary>CE1: the radar missiles are refused for now; with an IR missile left the choice is made without them.</summary>
        private static void PreferIr(BrainContext c)
        {
            bool ir = false;
            for (int i = 0; i < c.Own.AaStationCount; i++)
            {
                ir |= !c.Own.AaSpecs[i].IsRadar && c.Own.AaSpecs[i].Ready;
            }
            for (int i = 0; ir && i < c.Own.AaStationCount; i++)
            {
                AaWeaponSpec spec = c.Own.AaSpecs[i];
                spec.Ready &= !spec.IsRadar; // RefreshSpecs sets it again before the next check
                c.Own.AaSpecs[i] = spec;
            }
        }

        private const float PassingInterval = 0.5f;

        /// <summary>
        /// A strike or SEAD aircraft that passes the target of a missile salvo shoots at a missile that is in its launch envelope anyway
        /// (<see cref="MissileIntercept.MayShootInPassing"/>). Its task, its way and its ground target stay as they are.
        /// </summary>
        public static void TickPassingShot(BrainContext c)
        {
            PilotBrain b = c.B;
            LaunchState s = b.Launch;
            Pure.Director.Assignment a = c.Bot.Assignment;
            if (a == null || c.Now < s.NextPassingAt || (a.Role != Pure.Director.MissionType.Strike && a.Role != Pure.Director.MissionType.Sead))
            {
                return;
            }
            s.NextPassingAt = c.Now + PassingInterval;
            if (a.Stratobomb || c.Hq == null || !c.Own.HasAaMissile || c.Own.AaStations == null || c.Own.AaSpecs == null
                || !BrainConfig.OnFeature(BrainConfig.Launch) || !BrainConfig.TbmInterceptEnabled.Value || c.Skill < BrainConfig.TbmInterceptMinSkill.Value
                || BrainModes.IsFighting(b.Mode) || b.Target != null || b.Egress.LaserOut)
            {
                return;
            }
            List<Missile> incoming = BrainLoop.GetCachedHostileTbms(c.Hq, c.Now, DirectorConfig.InterceptNuclearCruise.Value);
            if (incoming.Count == 0)
            {
                return;
            }
            var self = new Pure.Risk.XZ(c.Self.X, c.Self.Z);
            float attack = a.Phase == Pure.Director.AssignmentPhase.Push ? (float)Pure.Risk.XZ.Distance(self, a.TargetPos) : float.PositiveInfinity;
            RefreshSpecs(c);
            for (int i = 0; i < incoming.Count; i++)
            {
                Missile m = incoming[i];
                if (m == null || m.disabled || BdaGuard.OutFor(m) || !c.Hq.IsTargetPositionAccurate(m, 2000f)
                    || !c.Hq.trackingDatabase.TryGetValue(m.persistentID, out TrackingInfo info) || info == null
                    || !Director.FactionDirector.TryGetMissileAim(c.Hq, m.persistentID.Id, out Pure.Risk.XZ aim))
                {
                    continue;
                }
                Vec3 pos = BrainContext.V(info.GetPosition());
                Vec3 vel = m.rb != null ? BrainContext.V(m.rb.linearVelocity) : Vec3.Zero;
                Vec3 fwd = BrainContext.V(m.transform.forward);
                WeaponInfo wi = m.GetWeaponInfo();
                bool piledriver = wi != null && MissileIntercept.IsPiledriver(wi.weaponName, wi.shortName);
                var input = new WeaponSelectionInput
                {
                    Range = Vec3.Distance(pos, c.Self),
                    Closure = Geometry.Closure(c.Self, c.Vel, pos, vel),
                    Ata = Geometry.OffNose(c.Self, c.Fwd, pos),
                    HisAta = Geometry.HisNoseOnUs(pos, fwd, c.Self),
                    TargetIsMissile = true,
                    TargetIsPiledriver = piledriver,
                    TargetSpeed = m.speed,
                    TargetHasIr = m.HasIRSignature(),
                    OwnTrack = true,
                    FactionTrack = true,
                    NonFighter = true,
                    Skill = c.Skill,
                    PkThresholdScale = 1f,
                    OwnAlt = c.Self.Y,
                    MapSizeKm = MapSizeKm,
                };
                WeaponPick pick = WeaponChoice.Pick(c.Own.AaSpecs, c.Own.AaStationCount, in input);
                if (!pick.Found)
                {
                    continue;
                }
                AaWeaponSpec spec = c.Own.AaSpecs[pick.SpecIndex];
                if (!spec.Ready || !MissileIntercept.MayShootInPassing(input.Range, spec.MinRange, pick.Rlaunch, input.Ata,
                    (float)Pure.Risk.XZ.Distance(self, aim), attack, (int)info.missileAttacks))
                {
                    continue;
                }
                float pk = MissileIntercept.ShotPk(input.Range, pick.Rdyn, spec.MinRange, input.Ata, spec.BoresightDeg, input.Closure, spec.MaxSpeed, piledriver);
                if (pk < 0.25f || !HasClearLaunchPath(c, m, spec.IsRadar, spec.LoftAmount, out _, out _)
                    || HasFriendlyInFireLine(c, m)
                    || !CnoEvilCompat.MayLaunch(c.Aircraft, m, c.Own.AaStations[pick.SpecIndex].WeaponInfo)
                    || !Executor.FireMissileInPassing(c, c.Own.AaStations[pick.SpecIndex], m))
                {
                    continue;
                }
                s.NextPassingAt = c.Now + LaunchSettleSeconds; // the next one when this missile counts as in flight
                AirLoadouts.Forget(c.Aircraft.persistentID.Id);
                WeaponInfo own = c.Own.AaStations[pick.SpecIndex].WeaponInfo;
                var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainLaunch);
                e.A = own != null ? own.shortName ?? own.weaponName ?? "?" : "?";
                e.B = "passing";
                e.I0 = m.persistentID.Id;
                e.I1 = 1;
                e.F0 = input.Range;
                e.F1 = pick.Rdyn;
                e.F2 = pick.Rlaunch;
                e.F4 = 180f - input.HisAta;
                e.F5 = input.Closure;
                e.F6 = c.Skill;
                e.F7 = spec.MaxRange;
                e.F8 = pk;
                e.F9 = pick.Eta;
                TraceLog.Emit(ref e, c.Bot);
                return;
            }
        }

        /// <summary>Why the bot is not shooting (V4), at most one event per <see cref="HoldTraceSeconds"/>. Before it the trace had launches only.</summary>
        private static void TraceHold(BrainContext c, in WeaponPick pick, float maxRange)
        {
            PilotBrain b = c.B;
            LaunchState s = b.Launch;
            if (c.Now < s.NextHoldTraceAt)
            {
                return;
            }
            s.NextHoldTraceAt = c.Now + HoldTraceSeconds;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainLaunchHold);
            e.A = pick.Found ? s.LastWeapon : "-";
            e.B = s.LastCheck;
            e.I0 = b.Target.persistentID.Id;
            e.I1 = s.InFlight;
            e.F0 = b.Geo.Range;
            e.F1 = pick.Rlaunch;
            e.F2 = 180f - b.Geo.HisAta;
            e.F3 = b.Geo.Closure;
            e.F4 = b.Geo.Ata;
            e.F5 = c.Skill;
            e.F6 = maxRange;
            e.F7 = pick.Pk;
            e.F8 = pick.MinPk;
            e.F9 = c.Self.Y;
            e.F10 = s.PkFlares;
            e.F11 = s.PkIrHeat;
            e.F12 = s.PkIrIdle;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>
        /// True when a WVR missile is ready and in range, and only slightly off-boresight (+15°), so WVR can briefly pull nose for a shot.
        /// </summary>
        public static bool WantsHobsPull(BrainContext c)
        {
            PilotBrain b = c.B;
            if (!BrainConfig.OnFeature(BrainConfig.Launch) || !b.Geo.Valid || !b.Geo.Seen || c.Own.AaStationCount <= 0)
            {
                return false;
            }
            if (ReferenceEquals(b.Launch.LastCheck, LaunchRules.LowPk) || ReferenceEquals(b.Launch.LastCheck, LaunchRules.Flares))
            {
                return false;
            }
            if (b.Launch.InFlight >= BrainConfig.MaxMissilesPerTarget.Value || c.Now < b.Launch.NextShotAt)
            {
                return false;
            }
            float range = b.Geo.Range;
            float ata = b.Geo.Ata;
            for (int i = 0; i < c.Own.AaStationCount; i++)
            {
                AaWeaponSpec sp = c.Own.AaSpecs[i];
                WeaponStation st = c.Own.AaStations[i];
                if (st == null || st.Ammo <= 0 || !st.Ready() || st.SalvoInProgress)
                {
                    continue;
                }
                if (range >= sp.MinRange && range <= sp.MaxRange * 0.7f && ata > sp.BoresightDeg && ata <= sp.BoresightDeg + 15f)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>V59: is a missile for a shot behind ready now, and the shortest range of those (not the long ones: they cannot turn close in). He need not be seen yet: the nose comes round to him.</summary>
        public static bool ReadyForFlip(BrainContext c, out float minRange)
        {
            LaunchState s = c.B.Launch;
            minRange = float.PositiveInfinity;
            if (!BrainConfig.OnFeature(BrainConfig.Launch) || c.Own.AaStationCount <= 0 || s.InFlight > 0 || c.Now < s.NextShotAt
                || c.Now - s.LastLaunchAt < 7f)
            {
                return false;
            }
            for (int i = 0; i < c.Own.AaStationCount; i++)
            {
                AaWeaponSpec sp = c.Own.AaSpecs[i];
                WeaponStation st = c.Own.AaStations[i];
                if (st != null && st.Ammo > 0 && st.Ready() && !st.SalvoInProgress && !(sp.IsRadar && Ranges.IsLongMissile(sp.MaxRange)))
                {
                    minRange = Mathf.Min(minRange, sp.MinRange);
                }
            }
            return !float.IsInfinity(minRange);
        }

        /// <summary>An own radar missile at the current target still needs our radar (SARH all flight, ARH only on the datalink leg; <c>LauncherLock</c>).</summary>
        public static bool Supporting(BrainContext c)
        {
            PilotBrain b = c.B;
            if (b.Target == null)
            {
                return false;
            }
            PersistentID id = b.Target.persistentID;
            List<Missile> own = c.Bot.Tactics.OwnMissiles;
            for (int i = 0; i < own.Count; i++)
            {
                Missile m = own[i];
                if (m != null && !m.disabled && m.targetID == id && LauncherLock.Holds(m.GetSeekerType(), (byte)m.seekerMode))
                {
                    // 0.20.3: skip brief MissileEngage flicker for close-range ARH shots that go pitbull almost immediately.
                    if (m.GetSeekerType() == "ARH" && b.Geo.Valid && b.Geo.Range < 11500f)
                    {
                        continue;
                    }
                    return true;
                }
            }
            return false;
        }

        internal static int InFlightAt(BrainContext c, PersistentID id)
        {
            int n = 0;
            List<Missile> own = c.Bot.Tactics.OwnMissiles;
            for (int i = 0; i < own.Count; i++)
            {
                Missile m = own[i];
                if (m != null && !m.disabled && m.targetID == id)
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>
        /// 0.17.1+: prevents shooting missiles straight into hills / ridges.
        /// Uses the baked DEM (<see cref="TerrainMap"/>) to evaluate straight (IR / short ARH &lt;= 12 km) or parabolic lofted
        /// (long-range ARH &gt; 12 km, arc by the missile's own loft: <see cref="LaunchRules.LoftPeak"/>) trajectories and compute the altitude that clears the ridge (<paramref name="requiredY"/>, and
        /// <paramref name="preferredY"/> against a target ducked to <see cref="DuckedAgl"/>; 0 = unknown),
        /// combined with a short near-field <c>Physics.Linecast</c> for fine obstacles (buildings/cliffs &lt; 1.5 km).
        /// </summary>
        private static bool HasClearLaunchPath(BrainContext c, Unit target, bool isRadar, float loftAmount, out float requiredY, out float preferredY)
        {
            requiredY = 0f;
            preferredY = 0f;
            if (c.Aircraft == null || target == null)
            {
                return true;
            }
            Vector3 ownPos = c.Aircraft.transform.position;
            Vector3 tgtPos = target.transform.position;
            Vector3 toTgt = tgtPos - ownPos;
            float dist = toTgt.magnitude;
            if (dist < 50f)
            {
                return true;
            }
            float tgtTolSq = 4f * Mathf.Max(15f, target.maxRadius) * Mathf.Max(15f, target.maxRadius);

            TerrainGrid dem = TerrainMap.Grid;
            if (dem != null)
            {
                GlobalPosition ownG = c.Aircraft.GlobalPosition();
                GlobalPosition tgtG = target.GlobalPosition();
                float loftPeak = isRadar ? LaunchRules.LoftPeak(dist, loftAmount) : 0f;
                float clearance = LaunchRules.PathClearance(isRadar, dist, loftAmount);
                bool curvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
                float reqY = dem.BlockingRidgeHeight(
                    ownG.x, ownG.y, ownG.z,
                    tgtG.x, tgtG.y, tgtG.z,
                    loftPeak, clearance, 150f, curvature);
                if (reqY > 0f)
                {
                    requiredY = reqY + ClimbMargin;
                    float duckedY = Mathf.Min(tgtG.y, dem.SampleHeight(tgtG.x, tgtG.z) + DuckedAgl);
                    preferredY = ClimbMargin + dem.BlockingRidgeHeight(
                        ownG.x, ownG.y, ownG.z,
                        tgtG.x, duckedY, tgtG.z,
                        loftPeak, clearance, 150f, curvature);
                    return false;
                }
                // Near-field check for fine static obstacles (hangars, towers, steep cliffs < 100 m DEM cell).
                Vector3 nearDir = toTgt / dist;
                float nearDist = Mathf.Min(dist - 50f, 1500f);
                if (nearDist > 50f && Physics.Linecast(ownPos, ownPos + nearDir * nearDist, out RaycastHit nearHit, PhysicsLayers.StaticsMask)
                    && (nearHit.point - tgtPos).sqrMagnitude > tgtTolSq)
                {
                    return false;
                }
                return true;
            }

            if (!isRadar || dist <= 12000f)
            {
                // 0.22.1: IR and short/medium ARH (<= 12 km, where Scythe does not loft) require clear direct LOS to target.
                if (Physics.Linecast(ownPos, tgtPos, out RaycastHit hit, PhysicsLayers.StaticsMask)
                    && (hit.point - tgtPos).sqrMagnitude > tgtTolSq)
                {
                    return false;
                }
                return true;
            }
            // Long-range lofting ARH (> 12 km): check initial 6 km climb corridor (+3 deg), 2.5 km straight off the nose,
            // and final 3 km terminal approach so missiles are not fired into mountain ridges or targets masked behind hills.
            Vector3 dir = toTgt / dist;
            Vector3 loftDir = (dir + Vector3.up * 0.052f).normalized; // ~3 deg upward clearance
            float probeDist = Mathf.Min(dist - 300f, 6000f);
            if (probeDist > 100f && Physics.Linecast(ownPos, ownPos + loftDir * probeDist, out _, PhysicsLayers.StaticsMask))
            {
                return false;
            }
            Vector3 nose = c.Aircraft.transform.forward;
            if (Physics.Linecast(ownPos, ownPos + nose * Mathf.Min(dist - 300f, 2500f), out _, PhysicsLayers.StaticsMask))
            {
                return false;
            }
            Vector3 termStart = tgtPos - dir * Mathf.Min(dist * 0.5f, 3000f) + Vector3.up * 250f;
            if (Physics.Linecast(termStart, tgtPos, out RaycastHit termHit, PhysicsLayers.StaticsMask)
                && (termHit.point - tgtPos).sqrMagnitude > tgtTolSq)
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// 0.18.0: universal friendly-fire guard — checks if any live same-faction aircraft lies in the missile's line of fire
        /// or near the target (<see cref="Pure.Element.WvrSupport.IsFriendlyInFireLine"/>).
        /// </summary>
        private static bool HasFriendlyInFireLine(BrainContext c, Unit target)
        {
            if (ElementConfig.FriendlyFireGuard != null && !ElementConfig.FriendlyFireGuard.Value)
            {
                return false;
            }
            if (c.Aircraft == null || target == null || c.Hq == null)
            {
                return false;
            }
            Vector3 ownPos = c.Aircraft.transform.position;
            Vector3 tgtPos = target.transform.position;
            Vector3 toTgt = tgtPos - ownPos;
            float tgtDist = toTgt.magnitude;
            if (tgtDist < 50f)
            {
                return false;
            }
            Vector3 tgtDir = toTgt / tgtDist;
            foreach (Aircraft ally in UnitRegistry.allAircraft)
            {
                if (ally == null || ally.disabled || ReferenceEquals(ally, c.Aircraft) || ally.NetworkHQ != c.Hq)
                {
                    continue;
                }
                Vector3 toAlly = ally.transform.position - ownPos;
                float allyDist = toAlly.magnitude;
                float angle = allyDist > 1f ? Vector3.Angle(tgtDir, toAlly) : 180f;
                float allyToTgt = Vector3.Distance(ally.transform.position, tgtPos);
                if (Pure.Element.WvrSupport.IsFriendlyInFireLine(allyDist, tgtDist, angle, allyToTgt))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The target is an armed bandit, hot, with us inside his range: shoot now rather than at the patient range (counter-shot).</summary>
        private static bool Threatened(BrainContext c)
        {
            PilotBrain b = c.B;
            if (b.Target == null)
            {
                return false;
            }
            int i = b.FindContact(b.Target.persistentID.Id);
            return i >= 0 && b.Contacts[i].Fighter && b.Contacts[i].Hot && b.Contacts[i].InHisRange;
        }

        private const float BeliefRefreshSeconds = 8f;
        private const float DogfightAllyRadius = 4000f;
        private const float BracketMinAngleDeg = 35f;

        /// <summary>
        /// Builds <see cref="ShotPkInput"/> from live target kinematics, signature, altitude, task saturation,
        /// and sticky fog-of-war noisy countermeasure estimates (zero allocation).
        /// </summary>
        private static ShotPkInput BuildPkInput(
            BrainContext c, Unit target, Aircraft tgtAircraft,
            bool inWvr, bool nonFighter, bool threatened,
            bool targetFlaring, bool targetAb, bool lowAmmo, int totalAaAmmo)
        {
            PilotBrain b = c.B;
            LaunchState s = b.Launch;
            uint tgtId = target.persistentID.Id;

            // Track target's turn rate toward the 90° beam/notch across launch checks.
            float beamDist = Mathf.Abs(b.Geo.HisAta - 90f);
            float yawTowardBeam = 0f;
            float dtBeam = c.Now - s.PrevBeamAt;
            if (s.PrevBeamTargetId == tgtId && dtBeam >= 0.1f && dtBeam <= 1.5f)
            {
                yawTowardBeam = Mathf.Clamp((s.PrevBeamDist - beamDist) / dtBeam, -35f, 35f);
            }
            s.PrevBeamTargetId = tgtId;
            s.PrevBeamDist = beamDist;
            s.PrevBeamAt = c.Now;

            float tgtSpeed = b.Geo.Vel.magnitude;
            float tgtCorner = 180f;
            float tgtGLimit = nonFighter ? 4f : 9f;
            float tgtAlt = b.Geo.Pos.y;
            float tgtRadarAlt = target.radarAlt;
            float tgtRcs = target.RCS;
            float tgtIr = 1.5f;
            float tgtIrIdle = 0f;
            float estCap = float.NaN;
            int estFlares = -1;

            if (tgtAircraft != null)
            {
                tgtSpeed = tgtAircraft.speed;
                AircraftParameters tp = tgtAircraft.GetAircraftParameters();
                float rho = Mathf.Clamp(tgtAircraft.airDensity, 0.25f, 1.225f);
                float iasCorner = tp.cornerSpeed > 10f ? tp.cornerSpeed : 180f;
                tgtCorner = iasCorner * Mathf.Sqrt(1.225f / rho);
                tgtGLimit = tp.aircraftGLimit > 1.5f ? tp.aircraftGLimit : (nonFighter ? 4f : 9f);
                tgtIr = VisionTick.EngineIrIntensity(tgtAircraft);
                tgtIrIdle = VisionTick.IdleIrIntensity(tgtAircraft);

                bool estCm = BrainConfig.PkEstimateCountermeasures == null || BrainConfig.PkEstimateCountermeasures.Value;
                if (estCm)
                {
                    float amp = RefreshBelief(s, tgtId, c.Now, c.Skill);

                    PowerSupply ps = tgtAircraft.GetPowerSupply();
                    if (ps != null)
                    {
                        estCap = ShotPk.ApplyFogNoise(ps.GetCharge(), 0f, 1f, s.CapNoise, amp);
                    }
                    estFlares = EstimateFlares(s, tgtAircraft, c.Now, c.Skill);
                }
            }

            s.PkFlares = estFlares;
            s.PkIrHeat = tgtIr;
            s.PkIrIdle = tgtIrIdle;

            bool dogfightingAlly = IsTargetDogfightingAlly(c, target);
            bool bracketed = IsTargetBracketed(c, target);

            return new ShotPkInput
            {
                Range = b.Geo.Range,
                Closure = b.Geo.Closure,
                Ata = b.Geo.Ata,
                HisAta = b.Geo.HisAta,
                OwnSpeed = c.Speed,
                OwnAlt = c.Self.Y,
                TargetSpeed = tgtSpeed,
                TargetCornerSpeed = tgtCorner,
                TargetGLimit = tgtGLimit,
                TargetAlt = tgtAlt,
                TargetRadarAlt = tgtRadarAlt,
                TargetRcs = tgtRcs,
                TargetIrIntensity = tgtIr,
                TargetIrIdle = tgtIrIdle,
                TargetAfterburner = targetAb,
                TargetFlaring = targetFlaring,
                TargetYawRateTowardBeam = yawTowardBeam,
                EstCapacitor = estCap,
                EstFlares = estFlares,
                TargetBracketed = bracketed,
                TargetDogfightingAlly = dogfightingAlly,
                NonFighter = nonFighter,
                Threatened = threatened,
                InWvr = inWvr,
                LowAmmo = lowAmmo,
                TotalAaAmmo = totalAaAmmo,
                Skill = c.Skill,
            };
        }

        private const float VanillaIrRefresh = 0.25f;

        /// <summary>
        /// Tracker #71: the hit estimate for an IR missile that vanilla is about to fire at an aircraft (the brain delegates), with the bar the brain
        /// uses. True for every other weapon, and when the estimate is off.
        /// </summary>
        public static bool VanillaIrShotOk(BotState bot, Aircraft aircraft, Aircraft target, WeaponStation station)
        {
            if (aircraft == null || target == null || station == null || (BrainConfig.ShotPk != null && !BrainConfig.ShotPk.Value))
            {
                return true;
            }
            float now = Time.timeSinceLevelLoad;
            LaunchState s = bot.Brain.Launch;
            uint tgtId = target.persistentID.Id;
            if (s.VanillaIrTargetId == tgtId && ReferenceEquals(s.VanillaIrStation, station) && now < s.VanillaIrUntil)
            {
                return s.VanillaIrOk;
            }
            AirLoadout own = AirLoadouts.Get(aircraft, now);
            int index = -1;
            int ammo = 0;
            for (int i = 0; i < own.AaStationCount && own.AaStations != null && own.AaSpecs != null; i++)
            {
                WeaponStation st = own.AaStations[i];
                if (st == null)
                {
                    continue;
                }
                ammo += st.Ammo;
                if (ReferenceEquals(st, station))
                {
                    index = i;
                }
            }
            if (index < 0 || own.AaSpecs[index].Seeker != AaSeekerKind.Ir)
            {
                return true;
            }
            AaWeaponSpec spec = own.AaSpecs[index];
            float skill = PilotProfile.SyncSkill(bot);
            Vec3 self = BrainContext.V(aircraft.GlobalPosition());
            Vec3 pos = BrainContext.V(target.GlobalPosition());
            Vec3 vel = aircraft.rb != null ? BrainContext.V(aircraft.rb.linearVelocity) : Vec3.Zero;
            Vec3 tgtVel = target.rb != null ? BrainContext.V(target.rb.linearVelocity) : Vec3.Zero;
            float range = Vec3.Distance(pos, self);
            float closure = Geometry.Closure(self, vel, pos, tgtVel);
            bool nonFighter = !AirLoadouts.Get(target, now).HasAnyAirWeapon;
            AircraftParameters tp = target.GetAircraftParameters();
            var inp = new ShotPkInput
            {
                Range = range,
                Closure = closure,
                Ata = Geometry.OffNose(self, BrainContext.V(aircraft.transform.forward), pos),
                HisAta = Geometry.HisNoseOnUs(pos, BrainContext.V(target.transform.forward), self),
                OwnSpeed = aircraft.speed,
                OwnAlt = self.Y,
                TargetSpeed = target.speed,
                TargetCornerSpeed = tp != null && tp.cornerSpeed > 10f ? tp.cornerSpeed : 180f,
                TargetIrIntensity = VisionTick.EngineIrIntensity(target),
                TargetIrIdle = VisionTick.IdleIrIntensity(target),
                TargetAfterburner = VisionTick.InAfterburner(target),
                TargetFlaring = VisionTick.DroppingFlares(target),
                EstCapacitor = float.NaN,
                EstFlares = EstimateFlares(s, target, now, skill),
                NonFighter = nonFighter,
                TotalAaAmmo = ammo,
                LowAmmo = ammo <= 2,
                Skill = skill,
            };
            float rdyn = Ranges.Rdyn(spec.MaxRange, closure, spec.MaxSpeed);
            float rlaunch = Ranges.Rlaunch(rdyn, spec.MaxRange, skill, nonFighter, false, self.Y, MapSizeKm, false, false);
            s.VanillaIrTargetId = tgtId;
            s.VanillaIrStation = station;
            s.VanillaIrUntil = now + VanillaIrRefresh;
            s.VanillaIrOk = ShotPk.Evaluate(in spec, rlaunch, in inp, BrainConfig.ShotPkScale != null ? BrainConfig.ShotPkScale.Value : 1f).Pass;
            return s.VanillaIrOk;
        }

        /// <summary>Sticky fog-of-war belief offsets, new every ~8 s or on a target change (no per-tick RNG fishing). Returns the noise amplitude.</summary>
        private static float RefreshBelief(LaunchState s, uint tgtId, float now, float skill)
        {
            if (s.BeliefTargetId != tgtId || now >= s.BeliefUntil)
            {
                s.BeliefTargetId = tgtId;
                s.BeliefUntil = now + BeliefRefreshSeconds;
                s.CapNoise = (float)(Rng.Main.NextDouble() * 2.0 - 1.0);
                s.FlareNoise = (float)(Rng.Main.NextDouble() * 2.0 - 1.0);
            }
            return (BrainConfig.PkFogNoise != null ? BrainConfig.PkFogNoise.Value : 0.30f) * PilotSkill.PkFogNoiseScale.At(skill);
        }

        /// <summary>The pilot's guess at the target's flares (−1 = no estimate).</summary>
        private static int EstimateFlares(LaunchState s, Aircraft target, float now, float skill)
        {
            CountermeasureManager cm = target.countermeasureManager;
            if (cm == null || (BrainConfig.PkEstimateCountermeasures != null && !BrainConfig.PkEstimateCountermeasures.Value))
            {
                return -1;
            }
            float amp = RefreshBelief(s, target.persistentID.Id, now, skill);
            byte station = CountermeasureAccess.FindStation(cm, "IR");
            return station != CountermeasureAccess.None
                ? ShotPk.ApplyFlareFogNoise(CountermeasureAccess.Ammo(cm, station), s.FlareNoise, amp)
                : 0;
        }

        private static bool IsTargetDogfightingAlly(BrainContext c, Unit target)
        {
            if (c.Hq == null || target == null)
            {
                return false;
            }
            Vector3 tgtPos = target.transform.position;
            float maxSq = DogfightAllyRadius * DogfightAllyRadius;
            foreach (Aircraft ally in UnitRegistry.allAircraft)
            {
                if (ally == null || ally.disabled || ReferenceEquals(ally, c.Aircraft) || ally.NetworkHQ != c.Hq)
                {
                    continue;
                }
                if ((ally.transform.position - tgtPos).sqrMagnitude <= maxSq)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsTargetBracketed(BrainContext c, Unit target)
        {
            if (c.Hq == null || target == null || c.Aircraft == null)
            {
                return false;
            }
            Vector3 tgtPos = target.transform.position;
            Vector3 ownToTgt = tgtPos - c.Aircraft.transform.position;
            ownToTgt.y = 0f;
            if (ownToTgt.sqrMagnitude < 1f)
            {
                return false;
            }
            PersistentID tgtId = target.persistentID;
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState other = bots[i];
                if (other == null || ReferenceEquals(other, c.Bot) || other.Aircraft == null || other.Aircraft.NetworkHQ != c.Hq)
                {
                    continue;
                }
                List<Missile> msls = other.Tactics.OwnMissiles;
                for (int j = 0; j < msls.Count; j++)
                {
                    Missile m = msls[j];
                    if (m == null || m.disabled || m.targetID != tgtId)
                    {
                        continue;
                    }
                    Vector3 mslToTgt = tgtPos - m.transform.position;
                    mslToTgt.y = 0f;
                    if (mslToTgt.sqrMagnitude > 1f && Vector3.Angle(ownToTgt, mslToTgt) >= BracketMinAngleDeg)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
