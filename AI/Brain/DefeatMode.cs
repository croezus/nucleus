using System.Collections.Generic;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// The defensive modes (ROADMAP 3b.5 guns defence, 3b.6 missile defeat; pilot-behaviour M2 / B4 pre-warning reactions).
    /// Missile awareness (alerts, notice times, IR lookout, msl_end) is phase 2's <see cref="MissileDefence"/>; the choice and the flying
    /// are the brain's.
    /// </summary>
    internal static class DefeatMode
    {
        private const string Beam = "beam";
        private const string Drag = "drag";
        private const string BreakName = "break";
        private const string FlaresOnly = "flares";
        private const string LastDitch = "last_ditch";
        private const string Best = "best";
        private const string Error = "error";
        private const string AssumedShot = "assumed_shot";
        private const string Spike = "spike";
        private const string Ended = "end";
        private const string Crank = "crank";
        private const string CrankDragName = "crank_drag";
        private const string DragPhase = "drag";
        private const string SpikeBeam = "spike_beam";
        private const string BeamCover = "beam_cover";
        private const string CoverOnly = "cover";
        private const string CoverFailed = "cover_failed";
        private const string LockHeld = "lock_held";

        /// <summary>Cover this far off the beam (degrees), or nearer than this (m), does not pull the aircraft off the beam.</summary>
        private const float CoverOffBeamDeg = 25f;
        private const float CoverMinDistance = 400f;
        private const string SpikeDrag = "spike_drag";
        private const string Jink = "jink";
        private const string TurretLeg = "turret_leg";
        private const string KindTurret = "turret";
        /// <summary>TU1: a pause longer than this begins a new defence against a turret, s.</summary>
        private const float TurretPause = 3f;
        private const string Sead = "sead";
        private const string Reported = "reported";
        private const string NotReported = "not_reported";
        private const string ReasonMissile = "missile";
        private const string ReasonLaserIntercept = "laser_intercept";
        private const string ReasonHold = "hold";
        private const string ReasonGun = "gun";
        private const float ReactionCooldown = 10f;

        /// <summary>A spike from farther than this many of the emitter's best missile ranges is not a shot threat (no reaction).</summary>
        private const float SpikeRangeFactor = 1.3f;

        // ---------------------------------------------------------------- candidates

        public static int Candidates(BrainContext c)
        {
            int mask = 0;
            PilotBrain b = c.B;
            bool pullOut = StratobombMode.IsPullingOut(c);
            bool stratoDive = StratobombMode.IsInDive(b) || pullOut;
            bool attackRun = RaidControl.InAttackRun(c.Bot); // BZ2: nothing turns a raid away from its release
            bool noBreak = pullOut || StratobombMode.IsReleasing(b) || attackRun;
            if (BrainConfig.GunDefence.Value && BrainConfig.Guns.Value && !stratoDive && !attackRun && GunThreat(c))
            {
                mask |= BrainModes.Bit(BrainMode.GunsDefence);
                b.Reasons[(int)BrainMode.GunsDefence] = ReasonGun;
            }
            if (BrainConfig.MissileDefeat.Value)
            {
                MissileThreat t = NearestNoticed(c);
                // Stratobombing dive commitment: never attempt to notch radar missiles mid-dive (parallel ECM/flares remain active),
                // nor any missile in the last seconds before the release and during the pull-out.
                if (t != null && !noBreak && !(stratoDive && t.Radar) && !HoldForOwnLaunch(c, t))
                {
                    LaserInterceptDecision laserDec = EvaluateLaserInterceptForThreat(c, t);
                    if (laserDec == LaserInterceptDecision.HoldAndIntercept)
                    {
                        // 0.35: the missile is inside the laser's cone (Mercator turret 90°, Medusa nose 30°): intercept without breaking orbit/course.
                        // Immediate fallback to MissileDefeat occurs automatically if charge drops, salvo grows, or TTI nears last-ditch.
                    }
                    else
                    {
                        mask |= BrainModes.Bit(BrainMode.MissileDefeat);
                        b.Reasons[(int)BrainMode.MissileDefeat] = laserDec == LaserInterceptDecision.TurnToIntercept
                            ? ReasonLaserIntercept
                            : ReasonMissile;
                    }
                }
                else if (!stratoDive && !RaidControl.Pressing(c.Bot) && c.Now < b.DefeatHoldUntil)
                {
                    mask |= BrainModes.Bit(BrainMode.MissileDefeat);
                    b.Reasons[(int)BrainMode.MissileDefeat] = ReasonHold;
                }
            }
            if (!stratoDive && !RaidControl.Pressing(c.Bot) && (BrainConfig.AssumedShot.Value || BrainConfig.SpikeReaction.Value) && CheckReaction(c))
            {
                mask |= BrainModes.Bit(BrainMode.Threat);
                b.Reasons[(int)BrainMode.Threat] = b.Reaction == Pure.Brain.ThreatReaction.SpikeBeam ? Spike : AssumedShot;
            }
            return mask;
        }

        /// <summary>The most urgent, undefeated missile the pilot has noticed (lowest TTI first, distance tie-break).
        /// <paramref name="counterableOnly"/>: only missiles that the jammer or flares work on.</summary>
        internal static MissileThreat NearestNoticed(BrainContext c, bool counterableOnly = false)
        {
            List<MissileThreat> threats = c.Bot.Tactics.Threats;
            MissileThreat best = null;
            float bestTti = float.PositiveInfinity;
            float bestDist = float.MaxValue;
            Vector3 self = c.Aircraft.transform.position;
            Vector3 ownVel = c.Aircraft.rb != null ? c.Aircraft.rb.linearVelocity : Vector3.zero;
            PersistentID me = c.Aircraft.persistentID;
            for (int i = 0; i < threats.Count; i++)
            {
                MissileThreat t = threats[i];
                Missile m = t.Missile;
                if (m == null || m.disabled || m.targetID != me || float.IsNaN(t.NoticeAt) || c.Now < t.NoticeAt)
                {
                    continue;
                }
                if (counterableOnly && t.Counter == MissileCounter.None)
                {
                    continue;
                }
                Vector3 toMe = self - m.transform.position;
                float sq = toMe.sqrMagnitude;
                float dist = Mathf.Sqrt(sq);
                Vector3 mv = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
                Vector3 dirToMe = dist > 1f ? toMe / dist : Vector3.forward;
                float closure = Vector3.Dot(dirToMe, mv - ownVel);
                if (closure < -15f)
                {
                    if (float.IsNaN(t.OpeningSince))
                    {
                        t.OpeningSince = c.Now;
                    }
                }
                else
                {
                    t.OpeningSince = float.NaN;
                }
                float openingSec = float.IsNaN(t.OpeningSince) ? 0f : c.Now - t.OpeningSince;
                float mslOffAxis = mv.sqrMagnitude > 25f ? Vector3.Angle(mv, dirToMe) : 0f;
                // The missile still has us as its target here, so the RWR shows it: a defence that has begun goes on.
                bool warned = t.Defending
                    && DefeatPlanner.StillWarned(t.Counter == MissileCounter.Jammer, m.seekerMode != Missile.SeekerMode.passive);
                if (!warned && DefeatPlanner.IsThreatDefeated(dist, closure, mslOffAxis, m.timeSinceSpawn, openingSec))
                {
                    continue;
                }
                float tti = DefencePlanner.TimeToImpact(dist, closure);
                bool arhPassive = t.Seeker == "ARH" && m.seekerMode == Missile.SeekerMode.passive;
                if (!warned && !DefeatPlanner.IsUrgentThreat(t.Radar, arhPassive, dist, tti, t.Defending))
                {
                    continue;
                }
                if (best == null || DefeatPlanner.IsMoreUrgentThreat(tti, dist, bestTti, bestDist))
                {
                    bestTti = tti;
                    bestDist = dist;
                    best = t;
                }
            }
            return best;
        }

        private static int CountIncomingMissiles(BrainContext c)
        {
            List<MissileThreat> threats = c.Bot.Tactics.Threats;
            PersistentID me = c.Aircraft.persistentID;
            int count = 0;
            for (int i = 0; i < threats.Count; i++)
            {
                MissileThreat t = threats[i];
                Missile m = t.Missile;
                if (m != null && !m.disabled && m.targetID == me && !float.IsNaN(t.NoticeAt) && c.Now >= t.NoticeAt)
                {
                    count++;
                }
            }
            return count;
        }

        private static LaserInterceptDecision EvaluateLaserInterceptForThreat(BrainContext c, MissileThreat t)
        {
            Missile m = t.Missile;
            if (m == null || m.disabled)
            {
                return LaserInterceptDecision.Evade;
            }
            Vector3 toMe = c.Aircraft.transform.position - m.transform.position;
            float dist = toMe.magnitude;
            Vector3 mv = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
            Vector3 ownVel = c.Aircraft.rb != null ? c.Aircraft.rb.linearVelocity : Vector3.zero;
            float closure = dist > 1f ? Vector3.Dot(toMe / dist, mv - ownVel) : 0f;
            float tti = DefencePlanner.TimeToImpact(dist, closure);
            float lastDitchSec = DefencePlanner.LastDitchSeconds(c.Skill);
            int incoming = CountIncomingMissiles(c);
            return AuxSystems.EvaluateLaserIntercept(c, t, incoming, dist, tti, lastDitchSec);
        }

        /// <summary>After an own radar-missile launch the pilot lets it come off the rail first (BMS: (skill + 1) s + a random fraction).</summary>
        private static bool HoldForOwnLaunch(BrainContext c, MissileThreat t)
        {
            if (t.Defending || c.Now >= c.B.PostLaunchHoldUntil)
            {
                return false;
            }
            Missile m = t.Missile;
            Vector3 to = m.transform.position - c.Aircraft.transform.position;
            float closure = Vector3.Dot(-to.normalized, m.rb.linearVelocity - c.Aircraft.rb.linearVelocity);
            return DefencePlanner.TimeToImpact(to.magnitude, closure) > 15f;
        }

        // ---------------------------------------------------------------- missile defeat

        public static Maneuver FlyMissileDefeat(BrainContext c)
        {
            PilotBrain b = c.B;
            MissileThreat t = NearestNoticed(c);
            if (t == null)
            {
                // Hold the last manoeuvre for "forget" seconds after the missile is gone (FreeFalcon 6 − skill).
                Executor.ReleaseFlares(c);
                Executor.Jam(c, false);
                return Hold(c);
            }
            if (!t.Defending)
            {
                React(c, t);
            }
            Missile m = t.Missile;
            Vec3 mp = BrainContext.V(m.GlobalPosition());
            Vec3 mv = BrainContext.V(m.rb.linearVelocity);
            float dist = Vec3.Distance(mp, c.Self);
            float closure = Vec3.Dot((c.Self - mp).Normalized, mv - c.Vel);
            float tti = DefencePlanner.TimeToImpact(dist, closure);
            if (dist < 3500f)
            {
                b.DefeatHoldUntil = c.Now + Mathf.Min(1.5f, DefeatPlanner.ForgetSeconds(c.Skill));
            }
            if (RaidControl.Pressing(c.Bot))
            {
                t.LastDitch = false;
                t.InCover = false;
                float ramp = 0f;
                if (!t.Radar)
                {
                    PilotProfile.TryGetIrRamp(m.GetWeaponInfo(), out ramp, out _);
                }
                ApplyDefeatCountermeasures(c, t, dist, tti, ramp);
                return RaidControl.Press(c, mp, t.Radar);
            }
            DefenceTuning tuning = TacticsConfig.DefenceTuning;

            var man = Maneuver.To(c.Self, 0f, 1.2f, b.DefeatAltitude, true);
            man.Throttle = 1f;
            bool coldIrEvade = false;
            bool flareDryIr = false;
            bool irPreRamp = false;
            float irRampStart = 0f;
            if (!t.Radar)
            {
                WeaponInfo irInfo = m.GetWeaponInfo();
                PilotProfile.TryGetIrRamp(irInfo, out irRampStart, out _);
                irPreRamp = DefeatPlanner.InIrPreRampWindow(dist, tti, m.timeSinceSpawn, irRampStart);
                byte flareSt = PilotProfile.Loadout(c.Bot).FlareStation;
                int flaresLeft = flareSt != Vanilla.CountermeasureAccess.None
                    ? Vanilla.CountermeasureAccess.Ammo(c.Aircraft.countermeasureManager, flareSt) : 0;
                flareDryIr = flaresLeft <= 0;
                // 0.20.6/0.20.8/0.35: cut throttle to idle when an IR missile is inside flare range, during flare dump,
                // or in the 0.35 pre-ramp flare window (before IRSeeker ramps flareRejectionExtra at 5 s).
                man.Throttle = flareDryIr
                    ? (dist <= 1500f ? 0.0f : 0.40f)
                    : ((dist <= 3000f || irPreRamp || b.FlareOwned) ? 0.0f : 0.30f);
                coldIrEvade = !flareDryIr && VisionTick.CombatIrIntensity(c.Aircraft) < 0.85f;
            }

            float lastDitchSec = DefencePlanner.LastDitchSeconds(c.Skill);
            LaserInterceptDecision laserDec = AuxSystems.EvaluateLaserIntercept(c, t, CountIncomingMissiles(c), dist, tti, lastDitchSec);
            bool wantMask = laserDec == LaserInterceptDecision.Evade && !coldIrEvade && (t.Radar || flareDryIr || dist > 1000f);
            Vec3 coverPt = default;
            bool alreadyMasked = false;
            // A radar missile is beamed until its warning ends; terrain only adds to the beam (tracker #87).
            bool radarBeam = t.Radar && t.Maneuver == DefenceManeuver.Beam;
            bool hasCover = wantMask && !t.CoverFailed
                && TerrainMask.TryFindCover(c, m, t.Radar, tti, out coverPt, out alreadyMasked, radarBeam, t.BeamSide);
            t.MaskedLockSeconds = alreadyMasked && m.seekerMode == Missile.SeekerMode.activeLock ? t.MaskedLockSeconds + Time.fixedDeltaTime : 0f;
            if (TerrainEvasion.CoverDisproved(t.Counter == MissileCounter.Jammer, m.seekerMode == Missile.SeekerMode.activeLock, t.MaskedLockSeconds))
            {
                t.CoverFailed = true;
                hasCover = false;
                alreadyMasked = false;
                TraceDefeat(c, t, CoverFailed, LockHeld, dist, tti, b.DefeatAltitude, false, false, 0f, false);
            }
            t.InCover = laserDec == LaserInterceptDecision.Evade && (hasCover || (alreadyMasked && t.Radar));
            if (t.InCover && !t.CoverTraced)
            {
                t.CoverTraced = true;
                TraceDefeat(c, t, radarBeam ? BeamCover : CoverOnly, Best, dist, tti, b.DefeatAltitude, false, false, 0f, false);
            }
            bool isAwacs = AI.Tactics.PilotProfile.Loadout(c.Bot).IsAwacs
                || (c.Bot.Assignment != null && c.Bot.Assignment.Role == Pure.Director.MissionType.Awacs);

            if (laserDec == LaserInterceptDecision.TurnToIntercept)
            {
                t.LastDitch = false;
                // 0.35: outside the laser's cone with enough turn + aim + burn + last-ditch margin: point the nose (or turret cone) at the missile and shoot it down.
                float safeAgl = isAwacs
                    ? Mathf.Max(c.MinAlt + 500f, Mathf.Min(c.RadarAlt, DirectorConfig.AwacsMinAltitude != null ? DirectorConfig.AwacsMinAltitude.Value : 5000f))
                    : Mathf.Max(c.MinAlt + 120f, 200f);
                Vec3 toMsl = (mp - c.Self).Flat;
                Vec3 aimDir = toMsl.SqrLength > 1f ? toMsl.Normalized : c.Fwd.Flat.Normalized;
                float targetY = Mathf.Max(c.HeightForRadarAlt(safeAgl), Mathf.Clamp(mp.Y, c.Self.Y - 1200f, c.Self.Y + 1200f));
                man.TrackPoint = c.Along(aimDir, 3000f, targetY);
                man.FollowTerrain = !isAwacs && c.RadarAlt < 400f;
                man.AltitudeHold = safeAgl;
                man.Effort = 1.25f;
                man.Throttle = t.Radar ? 0.9f : 0.35f;
            }
            else if (laserDec == LaserInterceptDecision.HoldAndIntercept)
            {
                t.LastDitch = false;
                // Missile is already inside laser coverage — fly steady so the beam stays on target.
                Vec3 holdDir = c.Vel.Flat.SqrLength > 1f ? c.Vel.Flat.Normalized : c.Fwd.Flat.Normalized;
                float holdAgl = Mathf.Max(c.MinAlt + 120f, c.RadarAlt);
                man.TrackPoint = c.Along(holdDir, 3000f, c.Self.Y);
                man.FollowTerrain = c.RadarAlt < 300f;
                man.AltitudeHold = holdAgl;
                man.Effort = 0.7f;
                man.Throttle = t.Radar ? 0.85f : 0.35f;
            }
            else if (alreadyMasked && t.Radar && !radarBeam)
            {
                t.LastDitch = false;
                // 0.22.5: already shadowed behind a ridge from the radar missile / SARH launcher — stay low in the leeward shadow
                // instead of popping back up into the seeker or letting LastDitch yank us over the crest.
                float maskAlt = Mathf.Max(c.MinAlt + 30f, 80f);
                Vec3 beam = Geometry.BeamDirection(c.Self, c.Vel, mp);
                man.TrackPoint = hasCover ? coverPt : c.Along(beam, 2500f, c.HeightForRadarAlt(maskAlt));
                man.FollowTerrain = true;
                man.AltitudeHold = maskAlt;
                man.Effort = 1.6f;
                man.Throttle = 1f;
            }
            else if (coldIrEvade)
            {
                t.LastDitch = false;
                // 0.20.8: low-IR aircraft with flares stays on a gentle course at idle throttle and flares cleanly without breaking 90 deg off its run.
                Vec3 beam = Geometry.BeamDirection(c.Self, c.Vel, mp);
                Vec3 gentle = (c.Vel.Flat.Normalized * 2.5f + beam).Normalized;
                man.TrackPoint = c.Along(gentle, 3000f, c.HeightForRadarAlt(b.DefeatAltitude));
                man.FollowTerrain = true;
                man.AltitudeHold = b.DefeatAltitude;
                man.Effort = 0.8f;
            }
            else if (hasCover && !radarBeam)
            {
                t.LastDitch = false;
                // 0.17.3 / 0.22.5: dive aggressively behind a reachable ridge / valley to break missile or SAM radar LOS before impact.
                float maskAlt = Mathf.Max(c.MinAlt + 30f, 80f);
                man.TrackPoint = coverPt;
                man.FollowTerrain = true;
                man.AltitudeHold = maskAlt;
                man.Effort = flareDryIr ? 1.8f : 1.7f;
            }
            else
            {
                // The point of the HUD's notch box: the antenna of the guiding radar, not the origin of its unit.
                Vec3 radarPos = t.Radar ? BrainContext.V(m.GetEvasionPoint()) : mp;
                bool holdNotch = radarBeam && DefeatPlanner.HoldsNotch(HasJammer(c), m.seekerMode != Missile.SeekerMode.passive, dist, tti);
                Vec3 beam = Geometry.BeamDirection(c.Self, c.Vel, radarPos);
                Vec3 line = (mp - c.Self).Flat.Normalized;
                Vec3 dir;
                switch (t.Maneuver)
                {
                    case DefenceManeuver.Drag:
                        dir = DefenceMap.TryAngle(c, DefenceTurn.Drag, t.Id, line, 0f, tti, b.DefeatAltitude, out float dragAngle)
                            ? Vec3.RotateY(line, dragAngle)
                            : -line;
                        break;
                    case DefenceManeuver.Break:
                        // 0.21.1: hard perpendicular break turn (never fly straight head-on along `line` into the missile).
                        dir = MapBeam(c, t, radarPos, tti, beam);
                        man.Effort = 2f;
                        man.WantHighAoa = true;
                        break;
                    case DefenceManeuver.Beam:
                        if (t.Radar)
                        {
                            // 0.35 parallel intent: when picking initial beam side, bias toward the planned next-step side
                            // (away from SAM boundary, toward home on RTB/Separate, or toward recommit/ally) instead of blind ShorterSide.
                            float side = t.BeamSide != 0f ? t.BeamSide
                                : (b.Intent.PreferTurnSign != 0f ? b.Intent.PreferTurnSign : Geometry.ShorterSide(c.Self, c.Vel, radarPos));
                            float beamAngle = side * 90f;
                            if (DefenceMap.TryAngle(c, DefenceTurn.Beam, t.Id, radarPos - c.Self, 0f, tti, b.DefeatAltitude, out float mapAngle))
                            {
                                beamAngle = mapAngle;
                                side = Mathf.Sign(mapAngle);
                            }
                            t.BeamSide = side;
                            if (holdNotch)
                            {
                                dir = Geometry.NotchDirection(c.Self, radarPos, side, c.Vel.Y, c.Vel.Length, 0f);
                                break;
                            }
                            dir = (Geometry.OffsetPoint(c.Self, radarPos, beamAngle, 1000f, c.Self.Y) - c.Self).Flat.Normalized;
                            Vec3 toCover = (coverPt - c.Self).Flat;
                            if (hasCover && toCover.Length > CoverMinDistance && Vec3.Angle(toCover, dir) <= CoverOffBeamDeg)
                            {
                                dir = toCover.Normalized;
                            }
                        }
                        else
                        {
                            dir = MapBeam(c, t, radarPos, tti, beam);
                            if (flareDryIr)
                            {
                                man.Effort = 1.6f;
                            }
                        }
                        break;
                    default:
                        // 0.35 IRSeeker: perpendicular flare separation (angleCoef) doubles dazzle and avoids tail-on aspectCoef (2.0).
                        dir = irPreRamp ? beam : (beam + c.Vel.Flat.Normalized).Normalized;
                        if (irPreRamp)
                        {
                            man.Effort = Mathf.Max(man.Effort, 1.6f);
                            man.WantHighAoa = true;
                        }
                        break;
                }
                bool turningToNotch = t.Radar && t.Maneuver == DefenceManeuver.Beam
                    && c.Vel.Flat.SqrLength > 25f && Vec3.Angle(c.Vel.Flat, dir) > 15f;
                Vec3 toMe = c.Self - mp;
                float missileOffAxis = mv.SqrLength > 25f && toMe.SqrLength > 1f ? Vec3.Angle(mv, toMe) : 0f;

                if (DefeatPlanner.ShouldLastDitch(
                    TacticsConfig.LastDitch.Value, t.Radar, isAwacs, t.InCover, coldIrEvade,
                    turningToNotch, flareDryIr, tti, lastDitchSec, missileOffAxis,
                    c.RadarAlt, b.DefeatAltitude, c.Vel.Y, c.GLimit, c.Speed, c.Corner))
                {
                    if (!t.LastDitch)
                    {
                        t.LastDitch = true;
                        TraceDefeat(c, t, LastDitch, Best, dist, tti, float.NaN, false, false, 0f, false);
                    }
                    Vec3 snapDir = Geometry.LastDitchDirection(c.Self, c.Vel, mp, mv, c.RadarAlt, t.BeamSide);
                    man.TrackPoint = c.Self + snapDir * 1500f;
                    man.Steer = c.RadarAlt > 250f ? SteerMode.BfmStick : SteerMode.AutoAim;
                    man.FollowTerrain = c.RadarAlt < 250f;
                    man.Effort = 2f;
                    man.WantHighAoa = true;
                    // 0.20.6: never light afterburner in LastDitch against an IR missile (keep idle so flares decoy cleanly).
                    man.Throttle = t.Radar ? 1f : 0.0f;
                }
                else
                {
                    t.LastDitch = false;
                    // 0.22.4: maneuver during missile evasion so inertial guidance / missile memory misses after ECM or flares
                    // (skipped while the notch is held: 10..16 deg off the beam the ECM does not break the lock).
                    // In or near terrain cover the beam is flown low, in the shadow, without the climbs of the weave.
                    float targetAgl = t.InCover && !isAwacs ? Mathf.Min(b.DefeatAltitude, Mathf.Max(c.MinAlt + 30f, 80f)) : b.DefeatAltitude;
                    DefeatPlanner.EvasionWeave(c.Now, c.Bot.Id * 0.73f, dist, tti, t.Radar, t.Maneuver, out float weaveHdg, out float weaveAlt, notchActive: holdNotch);
                    if (weaveHdg != 0f)
                    {
                        dir = Vec3.RotateY(dir, weaveHdg);
                    }
                    if (t.InCover)
                    {
                        weaveAlt = 0f;
                    }
                    if (weaveAlt != 0f)
                    {
                        if (c.RadarAlt < 300f && weaveAlt < 0f)
                        {
                            weaveAlt = -weaveAlt; // never weave downward near terrain
                        }
                        targetAgl = Mathf.Max(c.MinAlt + 40f, targetAgl + weaveAlt);
                    }
                    if ((weaveHdg != 0f || weaveAlt != 0f) && tti > 0f && tti <= 8f)
                    {
                        man.Effort = Mathf.Max(man.Effort, 1.35f);
                    }
                    if (turningToNotch)
                    {
                        man.WantHighAoa = true;
                    }
                    if (t.Radar && t.Maneuver == DefenceManeuver.Beam)
                    {
                        // Pull hard onto the notch (Effort 2.0) and stay down in look-down clutter without AutoAim's
                        // followTerrain climbing back to 300-500 m AGL or choking bank authority.
                        man.Effort = turningToNotch ? 2.0f : 1.4f;
                        man.FollowTerrain = !turningToNotch || c.RadarAlt <= 250f;
                    }
                    else
                    {
                        man.FollowTerrain = true;
                    }
                    man.TrackPoint = c.Along(dir, 3000f, c.HeightForRadarAlt(targetAgl));
                    man.AltitudeHold = targetAgl;
                }
            }

            // 0.22.9: evaluate countermeasures across ALL noticed threats so a closer radar missile never suppresses
            // flares for a simultaneous IR missile (and vice versa).
            ApplyDefeatCountermeasures(c, t, dist, tti, irRampStart);
            return man;
        }

        /// <summary>The beam (or near-beam) heading the risk map prefers; <paramref name="fallback"/> without the map.</summary>
        private static Vec3 MapBeam(BrainContext c, MissileThreat t, Vec3 from, float tti, Vec3 fallback)
        {
            Vec3 bearing = (from - c.Self).Flat.Normalized;
            if (!DefenceMap.TryAngle(c, DefenceTurn.Beam, t.Id, bearing, 0f, tti, c.B.DefeatAltitude, out float angle))
            {
                return fallback;
            }
            t.BeamSide = Mathf.Sign(angle);
            return Vec3.RotateY(bearing, angle);
        }

        /// <summary>Angle off <paramref name="threat"/> for a pre-warning reaction: the risk map's choice, else <paramref name="fallback"/>.</summary>
        private static float ReactionAngle(BrainContext c, DefenceTurn turn, Vec3 threat, float crankDeg, float fallback)
        {
            if (!DefenceMap.TryAngle(c, turn, c.B.ReactionId, threat - c.Self, crankDeg, float.PositiveInfinity, c.B.DefeatAltitude, out float angle))
            {
                return fallback;
            }
            if (turn != DefenceTurn.Drag)
            {
                c.B.ReactionSide = Mathf.Sign(angle);
            }
            return angle;
        }

        private static void ApplyDefeatCountermeasures(BrainContext c, MissileThreat primary, float primaryDist, float primaryTti, float primaryIrRamp)
        {
            PilotBrain b = c.B;
            bool coldAirframe = VisionTick.CombatIrIntensity(c.Aircraft) < 0.85f;
            float intervalScale = TacticsConfig.FlareIntervalScale.Value;
            FlareProgram bestFlare = FlareProgram.None;
            MissileThreat bestJamThreat = null;

            List<MissileThreat> threats = c.Bot.Tactics.Threats;
            PersistentID me = c.Aircraft.persistentID;
            for (int i = 0; i < threats.Count; i++)
            {
                MissileThreat th = threats[i];
                Missile tm = th.Missile;
                if (tm == null || tm.disabled || tm.targetID != me || float.IsNaN(th.NoticeAt) || c.Now < th.NoticeAt)
                {
                    continue;
                }
                float d;
                float tgo;
                if (ReferenceEquals(th, primary))
                {
                    d = primaryDist;
                    tgo = primaryTti;
                }
                else
                {
                    Vec3 tp = BrainContext.V(tm.GlobalPosition());
                    Vec3 tv = tm.rb != null ? BrainContext.V(tm.rb.linearVelocity) : default;
                    d = Vec3.Distance(tp, c.Self);
                    float cl = Vec3.Dot((c.Self - tp).Normalized, tv - c.Vel);
                    tgo = DefencePlanner.TimeToImpact(d, cl);
                }
                if (th.Counter == MissileCounter.None)
                {
                    continue; // Optical and laser seekers ignore ECM and flares; so does ARMSeeker, defeated by RadarControl EMCON.
                }
                if (th.Counter == MissileCounter.Jammer)
                {
                    bool arhPassive = th.Seeker == "ARH" && tm.seekerMode == Missile.SeekerMode.passive;
                    WeaponInfo rInfo = tm.GetWeaponInfo();
                    // 0.22.0: AAM-36 Scimitar has Home-on-Jam (HoJ) since NO 0.33 — avoid illuminating it with ECM outside terminal 6 km.
                    bool hojHold = AirLoadouts.HomeOnJam(rInfo) && d > 6000f;
                    bool wantJam = TacticsConfig.Ecm.Value && !hojHold && DefeatPlanner.ShouldJam(arhPassive, d, tgo);
                    th.InNotch = DefeatPlanner.InNotch(c.Self, c.Vel, BrainContext.V(tm.GetEvasionPoint()), b.JamOwned);
                    if (ReferenceEquals(th, primary) && th.Maneuver == DefenceManeuver.Beam && !RaidControl.Pressing(c.Bot))
                    {
                        wantJam = DefeatPlanner.JamOnBeam(wantJam, th.InNotch, tgo);
                    }
                    if (CnoEvilCompat.Active)
                    {
                        wantJam = RadarDefence.WantEcm(c.Bot, c.Aircraft, tm, d, tgo,
                            TacticsConfig.Ecm.Value && DefeatPlanner.ShouldJam(arhPassive, d, tgo), th.InNotch, !b.FlareOwned);
                    }
                    if (wantJam)
                    {
                        if (bestJamThreat == null || ReferenceEquals(th, primary))
                        {
                            bestJamThreat = th;
                        }
                    }
                }
                else
                {
                    WeaponInfo info = tm.GetWeaponInfo();
                    float maxRange = info != null ? info.targetRequirements.maxRange : 0f;
                    float rampStart = ReferenceEquals(th, primary) ? primaryIrRamp : 0f;
                    if (!ReferenceEquals(th, primary))
                    {
                        PilotProfile.TryGetIrRamp(info, out rampStart, out _);
                    }
                    FlareProgram prog = DefeatPlanner.ComputeFlareProgram(
                        c.Skill, d, maxRange, tgo, tm.timeSinceSpawn, rampStart, coldAirframe, intervalScale);
                    if (prog.Active && (!bestFlare.Active || prog.BurstGapSeconds < bestFlare.BurstGapSeconds
                        || (prog.BurstGapSeconds == bestFlare.BurstGapSeconds && prog.BurstHoldSeconds > bestFlare.BurstHoldSeconds)))
                    {
                        bestFlare = prog;
                    }
                }
            }

            if (bestFlare.Active)
            {
                Executor.Flares(c, in bestFlare);
                if (!b.FlareOwned && bestJamThreat != null)
                {
                    Executor.Jam(c, true);
                    if (b.JamOwned)
                    {
                        bestJamThreat.JamSeconds += Time.fixedDeltaTime;
                        bestJamThreat.JamNotchSeconds += bestJamThreat.InNotch ? Time.fixedDeltaTime : 0f;
                    }
                }
            }
            else
            {
                Executor.ReleaseFlares(c);
                bool jam = bestJamThreat != null;
                Executor.Jam(c, jam);
                if (jam && b.JamOwned)
                {
                    bestJamThreat.JamSeconds += Time.fixedDeltaTime;
                    bestJamThreat.JamNotchSeconds += bestJamThreat.InNotch ? Time.fixedDeltaTime : 0f;
                }
            }
        }

        private static bool HasJammer(BrainContext c)
            => TacticsConfig.Ecm.Value && AI.Tactics.PilotProfile.Loadout(c.Bot).JammerStation != Vanilla.CountermeasureAccess.None;

        /// <summary>The pilot reacts to one missile: manoeuvre and altitude band chosen once and latched (BMS).</summary>
        private static void React(BrainContext c, MissileThreat t)
        {
            PilotBrain b = c.B;
            Missile m = t.Missile;
            Vector3 to = m.transform.position - c.Aircraft.transform.position;
            float dist = to.magnitude;
            float closure = Vector3.Dot(-to.normalized, m.rb.linearVelocity - c.Aircraft.rb.linearVelocity);
            WeaponInfo info = m.GetWeaponInfo();
            float maxRange = info != null ? info.targetRequirements.maxRange : 0f;
            DefenceTuning tuning = TacticsConfig.DefenceTuning;
            bool lookDown = DefencePlanner.LookDown(m.transform.position.y, c.Aircraft.transform.position.y, in tuning);
            bool groundLauncher = m.owner != null && !(m.owner is Aircraft);

            var s = new DefenceSituation
            {
                TimeToImpact = DefencePlanner.TimeToImpact(dist, closure),
                MissileSpeed = m.rb.linearVelocity.magnitude,
                OwnSpeed = c.Speed,
                MotorOn = DefencePlanner.MotorOn(m.EngineOn(), m.timeSinceSpawn),
            };
            Vector3 away = -to;
            away.y = 0f;
            Vector3 heading = c.Aircraft.rb.linearVelocity;
            heading.y = 0f;
            s.TurnToDragSeconds = DefencePlanner.TurnSeconds(Vector3.Angle(heading, away), c.Speed, Mathf.Max(2f, c.GLimit * TacticsConfig.TurnGFraction.Value));

            DefenceManeuver choice;
            bool inWindow = DefeatPlanner.InDragWindow(dist, maxRange);
            if (t.Radar)
            {
                choice = TacticsConfig.AllowDrag.Value ? DefeatPlanner.ChooseRadar(dist, maxRange, in s, in tuning) : DefenceManeuver.Beam;
            }
            else
            {
                choice = DefenceManeuver.Beam;
            }
            if (t.Radar && b.Reaction == Pure.Brain.ThreatReaction.CrankDrag && b.ReactionDrag && c.Now < b.ReactionUntil)
            {
                choice = DefenceManeuver.Drag; // already cold before the warning: stay cold
            }
            bool error = false;
            if (t.Radar && BrainConfig.DefenceErrors.Value)
            {
                float p = PilotSkill.DefenceErrorChance.At(c.Skill);
                double roll = Rng.Main.NextDouble();
                if (roll < p)
                {
                    choice = DefencePlanner.Wrong(choice, Rng.Main.NextDouble());
                    error = true;
                }
                BrainLoop.TraceRoll(c, "defence_error", error ? Error : Best, p, (float)roll);
            }
            bool notchDive = false;
            Vec3 radarRef = BrainContext.V(t.Radar ? m.GetEvasionPoint() : m.GlobalPosition());
            t.BeamSide = Geometry.ShorterSide(c.Self, c.Vel, radarRef);
            b.DefeatAltitude = DefeatPlanner.Altitude(c.Skill, c.RadarAlt, lookDown || notchDive, groundLauncher, in tuning, c.MinAlt);
            if (AI.Tactics.PilotProfile.Loadout(c.Bot).IsAwacs
                || (c.Bot.Assignment != null && c.Bot.Assignment.Role == Pure.Director.MissionType.Awacs))
            {
                // 0.22.9+: an AWACS beams at altitude (radar horizon, out of the IR-SAM / AAA belt) instead of the notch dive.
                float awacsMin = DirectorConfig.AwacsMinAltitude != null ? DirectorConfig.AwacsMinAltitude.Value : 5000f;
                b.DefeatAltitude = DefeatPlanner.AwacsAltitude(b.DefeatAltitude, c.RadarAlt, awacsMin);
            }
            MissileDefence.MarkDefending(c.Bot, t, choice, error);
            string name = t.Radar ? (choice == DefenceManeuver.Drag ? Drag : choice == DefenceManeuver.Break ? BreakName : Beam)
                : choice == DefenceManeuver.Beam ? Beam : FlaresOnly;
            TraceDefeat(c, t, name, error ? Error : Best, dist, s.TimeToImpact, b.DefeatAltitude, inWindow, lookDown, 0f, notchDive);
        }

        private static void TraceDefeat(BrainContext c, MissileThreat t, string maneuver, string choice, float dist, float tti, float band, bool inWindow,
            bool lookDown, float beamError, bool notchDive)
        {
            Missile m = t.Missile;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainDefeat);
            e.A = maneuver;
            e.B = choice;
            e.I0 = t.Id;
            e.F0 = dist;
            e.F1 = tti;
            e.F2 = m != null && m.rb != null ? m.rb.linearVelocity.magnitude : 0f;
            e.F3 = c.Speed;
            e.F4 = float.IsNaN(band) ? 0f : band;
            e.F5 = c.Now - t.AlertAt;
            e.F6 = inWindow ? 1f : 0f;
            e.F7 = lookDown ? 1f : 0f;
            e.F8 = beamError;
            e.F9 = notchDive ? 1f : 0f;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>Keeps defending with a gentle off-axis jink during the forget time so coasting missiles miss.</summary>
        private static Maneuver Hold(BrainContext c)
        {
            DefeatPlanner.HoldWeave(c.Now, c.Bot.Id * 0.73f, out float weaveHdg, out float weaveAlt);
            Vec3 dir = c.Vel.Flat.SqrLength > 1f ? Vec3.RotateY(c.Vel.Flat.Normalized, weaveHdg) : c.Fwd.Flat.Normalized;
            float holdAgl = Mathf.Max(c.RadarAlt + weaveAlt, c.MinAlt + 40f);
            var man = Maneuver.To(c.Along(dir, 3000f, c.HeightForRadarAlt(holdAgl)), 0f, 1.0f, holdAgl, true);
            man.Throttle = 1f;
            return man;
        }

        // ---------------------------------------------------------------- pre-warning reactions (Threat mode)

        /// <summary>Starts or keeps a reaction; false when there is none now.</summary>
        private static bool CheckReaction(BrainContext c)
        {
            PilotBrain b = c.B;
            if (b.Reaction != Pure.Brain.ThreatReaction.None)
            {
                if (c.Now < b.ReactionUntil && !ReactionStale(c))
                {
                    return true;
                }
                EndReaction(c);
                return false;
            }
            if (c.Now < b.ReactionCooldownUntil)
            {
                return false;
            }
            if (BrainConfig.AssumedShot.Value)
            {
                float after = DefeatPlanner.AssumeAfter(c.Skill);
                for (int i = 0; i < b.ContactCount; i++)
                {
                    ContactView v = b.Contacts[i];
                    if (v.Unit == null || float.IsNaN(v.DangerSince) || c.Now - v.DangerSince < after)
                    {
                        continue;
                    }
                    ThreatReaction r = DefeatPlanner.AssumedShotReaction(v.Range, v.HisBest);
                    StartReaction(c, r, v.Id, v.PosAt(c.Now), DefeatPlanner.AssumedShotSeconds(v.Range), AssumedShot, v.Range, c.Now - v.DangerSince, v.HisBest);
                    return true;
                }
            }
            if (BrainConfig.SpikeReaction.Value && b.LastSpiker != null && c.Now - b.LastSpikeAt <= Perception.SpikeMemory
                && b.SpikeCount > 0 && b.LastSpiker is Aircraft && !b.LastSpiker.disabled)
            {
                // BMS: "spiked with no track" - an emitter we know nothing about. A known contact is handled by the assumed-shot rule.
                if (b.FindContact(b.SpikeEmitterId) < 0)
                {
                    GlobalPosition at = b.LastSpiker.GlobalPosition();
                    float range = Vec3.Distance(BrainContext.V(at), c.Self);
                    float hisRange = AirLoadouts.Get((Aircraft)b.LastSpiker, c.Now).BestRange;
                    if (hisRange > 0f && range <= hisRange * SpikeRangeFactor)
                    {
                        StartReaction(c, Pure.Brain.ThreatReaction.SpikeBeam, b.SpikeEmitterId, at, DefeatPlanner.SpikeBeamSeconds, Spike, range, 0f,
                            hisRange);
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>The reaction lost its reason: the contact is gone, or cold and silent for 3 s.</summary>
        private static bool ReactionStale(BrainContext c)
        {
            PilotBrain b = c.B;
            if (b.Reaction == Pure.Brain.ThreatReaction.SpikeBeam)
            {
                // "Spiked with no track" is over once the emitter is a known contact: the assumed-shot rule and BVR take it from there
                // (beaming on, the bot loses its own track and never shoots: 0.4.5 Skill1v1).
                return c.Now - b.LastSpikeAt > 8f || b.FindContact(b.ReactionId) >= 0;
            }
            int i = b.FindContact(b.ReactionId);
            if (b.Reaction == Pure.Brain.ThreatReaction.CrankDrag && b.ReactionDrag)
            {
                // Cold: he is behind us and off our radar, which is the point; only his death ends the drag early.
                return i >= 0 && b.Contacts[i].Unit != null && b.Contacts[i].Unit.disabled;
            }
            if (i < 0)
            {
                return true;
            }
            ContactView v = b.Contacts[i];
            if (v.Hot || v.Spiked)
            {
                b.ReactionQuietSince = float.NaN;
                return false;
            }
            if (float.IsNaN(b.ReactionQuietSince))
            {
                b.ReactionQuietSince = c.Now;
            }
            return c.Now - b.ReactionQuietSince > 3f;
        }

        private static void StartReaction(BrainContext c, ThreatReaction r, uint id, GlobalPosition at, float seconds, string trigger, float dist, float hotFor,
            float hisRange)
        {
            PilotBrain b = c.B;
            b.Reaction = r;
            b.ReactionId = id;
            b.ReactionRef = at;
            b.ReactionUntil = c.Now + seconds;
            b.ReactionQuietSince = float.NaN;
            b.ReactionSide = Geometry.ShorterSide(c.Self, c.Vel, BrainContext.V(at));
            b.ReactionDrag = false; // 0.16.1: a spike is always beamed (the doctrine drag rule is shelved)
            b.ReactionStartAt = c.Now;
            b.ReactionHisRange = hisRange;
            int ci = b.FindContact(id);
            b.ReactionHisSpeed = ci >= 0 && b.Contacts[ci].Unit is Aircraft his ? AirLoadouts.Get(his, c.Now).BestSpeed : 0f;
            if (b.ReactionHisSpeed <= 1f)
            {
                b.ReactionHisSpeed = c.Own.BestSpeed > 1f ? c.Own.BestSpeed : 1000f;
            }
            DefenceTuning tuning = TacticsConfig.DefenceTuning;
            b.DefeatAltitude = r != Pure.Brain.ThreatReaction.SpikeBeam ? Mathf.Max(c.RadarAlt, c.MinAlt)
                : DefeatPlanner.Altitude(c.Skill, c.RadarAlt, false, false, in tuning, c.MinAlt);
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.ThreatReact);
            e.A = ReactionName(b);
            e.B = trigger;
            e.I0 = id;
            e.F0 = dist;
            e.F1 = hotFor;
            e.F2 = seconds;
            e.F3 = hisRange;
            e.F4 = c.Skill;
            TraceLog.Emit(ref e, c.Bot);
        }

        public static void EndReaction(BrainContext c)
        {
            PilotBrain b = c.B;
            if (b.Reaction == Pure.Brain.ThreatReaction.None)
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.ThreatReact);
            e.A = ReactionName(b);
            e.B = Ended;
            e.I0 = b.ReactionId;
            e.F4 = c.Skill;
            TraceLog.Emit(ref e, c.Bot);
            b.Reaction = Pure.Brain.ThreatReaction.None;
            b.ReactionCooldownUntil = c.Now + ReactionCooldown;
            b.SpikeCount = 0;
            Executor.Jam(c, false);
        }

        private static string ReactionName(PilotBrain b)
        {
            switch (b.Reaction)
            {
                case Pure.Brain.ThreatReaction.Crank:
                    return Crank;
                case Pure.Brain.ThreatReaction.CrankDrag:
                    return CrankDragName;
                default:
                    return b.ReactionDrag ? SpikeDrag : SpikeBeam;
            }
        }

        public static Maneuver FlyThreat(BrainContext c)
        {
            PilotBrain b = c.B;
            Vec3 threat = BrainContext.V(b.ReactionRef);
            int i = b.FindContact(b.ReactionId);
            bool painted = c.Now - b.LastSpikeAt <= Perception.SpikeMemory;
            if (i >= 0)
            {
                threat = BrainContext.V(b.Contacts[i].PosAt(c.Now));
                painted = b.Contacts[i].Spiked;
            }
            float height = c.HeightForRadarAlt(b.DefeatAltitude);
            Vec3 point;
            float speed = c.MaxSpeed * 0.9f;
            switch (b.Reaction)
            {
                case Pure.Brain.ThreatReaction.Crank:
                {
                    float cone = BrainAccess.RadarCone(c.Aircraft);
                    float angle = BvrProfile.CrankAngle(cone, BrainConfig.CrankMargin.Value);
                    point = Geometry.OffsetPoint(c.Self, threat, ReactionAngle(c, DefenceTurn.Crank, threat, angle, b.ReactionSide * angle), 5000f, c.Self.Y);
                    Executor.Jam(c, false);
                    MissileLaunch.MaybeLaunch(c); // the crank keeps the target in the radar: the pilot may still shoot
                    break;
                }
                case Pure.Brain.ThreatReaction.CrankDrag:
                {
                    if (!b.ReactionDrag)
                    {
                        float left = DefeatPlanner.AssumedMissileRemaining(Vec3.Distance(c.Self, BrainContext.V(b.ReactionRef)), c.Now - b.ReactionStartAt,
                            b.ReactionHisSpeed);
                        if (DefeatPlanner.ShouldDrag(left, b.ReactionHisRange, MissileLaunch.Supporting(c)))
                        {
                            b.ReactionDrag = true;
                            b.ReactionUntil = c.Now + DefeatPlanner.DragSeconds(left, b.ReactionHisSpeed, c.Speed);
                            TraceReaction(c, DragPhase, left, b.ReactionUntil - c.Now);
                        }
                    }
                    if (!b.ReactionDrag)
                    {
                        float cone = BrainAccess.RadarCone(c.Aircraft);
                        float angle = BvrProfile.CrankAngle(cone, BrainConfig.CrankMargin.Value);
                        point = Geometry.OffsetPoint(c.Self, threat, ReactionAngle(c, DefenceTurn.Crank, threat, angle, b.ReactionSide * angle), 5000f, c.Self.Y);
                        Executor.Jam(c, false);
                        MissileLaunch.MaybeLaunch(c);
                        break;
                    }
                    // Cold at full power, level: a long shot chasing us runs out of energy.
                    float dragAlt = Mathf.Max(c.MinAlt + 120f, 250f);
                    var drag = Maneuver.To(Geometry.OffsetPoint(c.Self, threat, ReactionAngle(c, DefenceTurn.Drag, threat, 0f, 180f), 5000f, Mathf.Max(c.Self.Y, c.HeightForRadarAlt(dragAlt))), 0f, 1f, dragAlt, true);
                    drag.Throttle = 1f;
                    Executor.Jam(c, painted && RadarDefence.EcmAgainstRadar(c, threat));
                    return drag;
                }
                default:
                    if (TerrainMask.TryFindRadarCover(c, BrainContext.G(threat), out Vec3 radarCover))
                    {
                        float maskAlt = Mathf.Max(c.MinAlt + 40f, 100f);
                        var maskMan = Maneuver.To(radarCover, speed, 1.4f, maskAlt, true);
                        Executor.Jam(c, painted && RadarDefence.EcmAgainstRadar(c, threat));
                        return maskMan;
                    }
                    point = Geometry.OffsetPoint(c.Self, threat, b.ReactionDrag
                        ? ReactionAngle(c, DefenceTurn.Drag, threat, 0f, 180f)
                        : ReactionAngle(c, DefenceTurn.Beam, threat, 0f, b.ReactionSide * 90f), 4000f, height);
                    Executor.Jam(c, painted && RadarDefence.EcmAgainstRadar(c, threat));
                    break;
            }
            bool level = b.Reaction == Pure.Brain.ThreatReaction.Crank || b.Reaction == Pure.Brain.ThreatReaction.CrankDrag;
            var man = Maneuver.To(point, speed, 1f, b.DefeatAltitude, !level);
            return man;
        }

        /// <summary>A phase change inside a running reaction (threat_react with trigger = phase).</summary>
        private static void TraceReaction(BrainContext c, string phase, float dist, float seconds)
        {
            PilotBrain b = c.B;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.ThreatReact);
            e.A = ReactionName(b);
            e.B = phase;
            e.I0 = b.ReactionId;
            e.F0 = dist;
            e.F2 = seconds;
            e.F3 = b.ReactionHisRange;
            e.F4 = c.Skill;
            TraceLog.Emit(ref e, c.Bot);
        }

        // ---------------------------------------------------------------- guns defence

        /// <summary>
        /// FreeFalcon <c>gunsjink</c> trigger: a seen bandit inside his gun range with his nose on us, faster to point than we are.
        /// A running jink keeps the mode until it ends; a new jink starts only on a real threat (<see cref="GunThreatNow"/>).
        /// </summary>
        private static bool GunThreat(BrainContext c)
        {
            GunsState g = c.B.Guns;
            if (c.Now < g.JinkUntil)
            {
                return true;
            }
            if (!GunThreatNow(c, out _))
            {
                g.ThreatSince = float.NaN;
                return false;
            }
            if (c.B.Mode == BrainMode.GunsDefence)
            {
                return true; // the reaction gap between jinks is flown inside the mode
            }
            if (float.IsNaN(g.ThreatSince))
            {
                g.ThreatSince = c.Now;
            }
            return c.Now - g.ThreatSince >= GunsLogic.JinkReactionSeconds(c.Skill);
        }

        /// <summary>
        /// The threat as it is now. 0.12.0 fixes (NUC_Guns1v1): no jink when our own nose is on him too (the head-on pass is a shot
        /// for both, Guns / Merge take it), and the threat is re-checked before every new jink, not only at the decide tick.
        /// </summary>
        private static bool GunThreatNow(BrainContext c, out uint from) => NoseGunNow(c, out from) || TurretNow(c, out from);

        /// <summary>
        /// TU1 (tracker #167): a gun turret on a seen aircraft fires at us. Its nose does not matter, its limits do (<see cref="TurretThreat"/>).
        /// Not while our own gun bears on it: that is our shot.
        /// </summary>
        private static bool TurretNow(BrainContext c, out uint from)
        {
            from = 0;
            if (!BrainConfig.TurretDefence.Value)
            {
                return false;
            }
            PilotBrain b = c.B;
            for (int i = 0; i < b.ContactCount; i++)
            {
                ContactView v = b.Contacts[i];
                if (v.Unit == null || !v.SeenByMe || v.Range > 5000f)
                {
                    continue;
                }
                AirLoadout his = AirLoadouts.Get(v.Unit, c.Now);
                Turret turret = his.TurretStation != null ? his.TurretStation.GetTurret() : null;
                if (turret == null || v.Range > his.TurretGun.Range)
                {
                    continue;
                }
                Transform body = v.Unit.transform;
                Vec3 at = BrainContext.V(v.PosAt(c.Now));
                if (b.Target == v.Unit && c.Own.HasGunAmmo && v.Range <= c.Own.GunRange && Geometry.OffNose(c.Self, c.Fwd, at) < GunsLogic.HeadOnShotDeg)
                {
                    continue;
                }
                Vec3 barrel = BrainContext.V(turret.GetDirection() - turret.transform.position);
                if (TurretThreat.Trigger(in his.TurretGun, at, BrainContext.V(body.forward), BrainContext.V(body.up), barrel,
                    c.Now - his.TurretStation.LastFiredTime, v.Unit.Player != null, c.Self, c.Speed))
                {
                    from = v.Id;
                    return true;
                }
            }
            return false;
        }

        private static bool NoseGunNow(BrainContext c, out uint from)
        {
            from = 0;
            PilotBrain b = c.B;
            for (int i = 0; i < b.ContactCount; i++)
            {
                ContactView v = b.Contacts[i];
                if (v.Unit == null || !v.SeenByMe || v.Range > 3000f)
                {
                    continue;
                }
                AirLoadout his = AirLoadouts.Get(v.Unit, c.Now);
                if (his.GunStation == null)
                {
                    continue;
                }
                Vec3 p = BrainContext.V(v.PosAt(c.Now));
                float hisAta = Geometry.HisNoseOnUs(p, BrainContext.V(v.Fwd), c.Self);
                float ourAta = Geometry.OffNose(c.Self, c.Fwd, p);
                float hisT = Geometry.TimeToPoint(hisAta, v.HisSpeed, 7f);
                float ourT = Geometry.TimeToPoint(ourAta, c.Speed, Mathf.Min(7f, c.GLimit));
                bool behindUs = Geometry.BehindHis39(p, c.Self, c.Fwd);
                if (GunsLogic.JinkTrigger(v.Range, his.GunRange, hisAta, hisT, ourT, ourAta, c.Own.GunStation != null && c.Own.GunStation.Ammo > 0, behindUs))
                {
                    from = v.Id;
                    return true;
                }
            }
            return false;
        }

        public static Maneuver FlyGunsDefence(BrainContext c)
        {
            PilotBrain b = c.B;
            GunsState g = b.Guns;
            bool nose = NoseGunNow(c, out _);
            if (!nose && (g.AgainstTurret || TurretNow(c, out _)))
            {
                g.AgainstTurret = true;
                return FlyTurretDefence(c);
            }
            g.AgainstTurret = false;
            int i = b.FindContact(g.JinkFrom);
            Vec3 attacker = i >= 0 ? BrainContext.V(b.Contacts[i].PosAt(c.Now)) : c.Self - c.Fwd * 500f;
            if (LowThreat(c, i, out int gun) && LowDefence.TryFly(c, b.Contacts[gun].Id, BrainContext.V(b.Contacts[gun].PosAt(c.Now)), BrainContext.V(b.Contacts[gun].Fwd), out Maneuver low))
            {
                g.JinkUntil = 0f;
                g.JinkFrom = b.Contacts[gun].Id;
                return low; // V52
            }
            if (WvrMode.TryFlip(c, out Maneuver flip))
            {
                return flip; // V59
            }
            if (gun >= 0 && WvrMode.TryOvershoot(c, b.Contacts[gun].Id, out Maneuver brake))
            {
                g.JinkUntil = 0f;
                g.JinkFrom = b.Contacts[gun].Id;
                return brake; // V56
            }
            if (c.Now >= g.JinkUntil)
            {
                if (!GunThreatNow(c, out uint from))
                {
                    // The jink is over and the threat is gone: hold the flight path until the next decide tick switches the mode.
                    g.JinkUntil = 0f;
                    g.ThreatSince = float.NaN;
                    return Maneuver.To(c.Along(c.Vel, 2000f, c.Self.Y), 0f, 1f, c.RadarAlt, false);
                }
                if (float.IsNaN(g.ThreatSince) || g.ThreatSince < g.JinkUntil)
                {
                    g.ThreatSince = Mathf.Max(c.Now, g.JinkUntil);
                }
                if (c.Now - g.ThreatSince < GunsLogic.JinkReactionSeconds(c.Skill))
                {
                    // Not reacted yet: keep fighting (the WVR turn) or hold the flight path.
                    return WvrMode.Handles(c) ? WvrMode.Fly(c) : Maneuver.To(c.Along(c.Vel, 2000f, c.Self.Y), 0f, 1f, c.RadarAlt, false);
                }
                if (BrainConfig.DogfightCore && !Dogfight.JinkAllowed(c.Speed, c.Corner, c.Now - g.LastJinkAt) && WvrMode.Handles(c))
                {
                    return WvrMode.Fly(c); // V41: ten jinks in a row at 115-170 m/s (152315, t 90-120) only burned the speed
                }
                StartJink(c, from, attacker, null);
            }
            return FlyPull(c);
        }

        /// <summary>A new jink away from the gun of contact <paramref name="from"/>. <paramref name="kind"/> for the trace, null = front / rear.</summary>
        private static void StartJink(BrainContext c, uint from, Vec3 attacker, string kind)
        {
            PilotBrain b = c.B;
            GunsState g = b.Guns;
            g.LastJinkAt = c.Now;
            g.ThreatSince = float.NaN;
            g.JinkFrom = from;
            int i = b.FindContact(from);
            attacker = i >= 0 ? BrainContext.V(b.Contacts[i].PosAt(c.Now)) : attacker;
            bool front = i >= 0 && Geometry.OffNose(c.Self, c.Fwd, attacker) < 90f;
            Vector3 toAtt = c.Aircraft.transform.InverseTransformDirection(BrainContext.G(attacker) - c.Aircraft.GlobalPosition());
            float attDrollDeg = Mathf.Atan2(toAtt.x, toAtt.y) * Mathf.Rad2Deg;
            if (c.Now - g.HeadOnUntil < 0.5f && b.Target != null && b.Target.persistentID.Id == from)
            {
                // V20: the head-on break is still being flown: go on with it, no roll to a new plane in front of his gun.
                g.JinkRoll = g.HeadOnRoll;
                g.HeadOnUntil = float.NegativeInfinity;
            }
            else
            {
                g.JinkRoll = GunsLogic.RandomJinkRoll(front, attDrollDeg, c.Speed, c.Corner, Rng.Main.NextDouble(), Rng.Main.NextDouble());
                BeginPull(c, attacker, g.JinkRoll);
            }
            g.JinkPushUntil = 0f; // FreeFalcon GunsJink: immediate out-of-plane roll + max-G pull (no 0.6 s straight negative-G float)
            g.JinkUntil = c.Now + GunsLogic.JinkSeconds(Rng.Main.NextDouble());
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainGuns);
            e.A = Jink;
            e.B = kind ?? (front ? "front" : "rear");
            e.I0 = g.JinkFrom;
            e.F0 = Vec3.Distance(attacker, c.Self);
            e.F1 = Geometry.OffNose(c.Self, c.Fwd, attacker);
            e.F3 = g.JinkRoll;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>
        /// TU1: a jink, then a short leg out of the reach of the turret, and again. The low defence, the flip and the brake of
        /// <see cref="FlyGunsDefence"/> are made for a gun in the nose of a fighter behind us.
        /// </summary>
        private static Maneuver FlyTurretDefence(BrainContext c)
        {
            GunsState g = c.B.Guns;
            if (c.Now - Mathf.Max(g.JinkUntil, g.TurretLegUntil) > TurretPause)
            {
                g.JinkUntil = 0f; // a new defence begins with a jink
                g.TurretLegUntil = 0f;
            }
            if (c.Now < g.JinkUntil)
            {
                return FlyPull(c);
            }
            if (!TurretNow(c, out uint from))
            {
                g.JinkUntil = 0f;
                g.TurretLegUntil = 0f;
                g.ThreatSince = float.NaN;
                g.AgainstTurret = false;
                return Maneuver.To(c.Along(c.Vel, 2000f, c.Self.Y), 0f, 1f, c.RadarAlt, false);
            }
            int i = c.B.FindContact(from);
            if (c.Now >= g.TurretLegUntil)
            {
                bool legNext = g.TurretLegUntil < g.JinkUntil;
                if (!legNext && Dogfight.JinkAllowed(c.Speed, c.Corner, c.Now - g.LastJinkAt))
                {
                    StartJink(c, from, BrainContext.V(c.B.Contacts[i].PosAt(c.Now)), KindTurret);
                    return FlyPull(c);
                }
                g.TurretLegUntil = c.Now + Mathf.Lerp(TurretThreat.LegMinSeconds, TurretThreat.LegMaxSeconds, (float)Rng.Main.NextDouble());
                var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainGuns);
                e.A = TurretLeg;
                e.B = KindTurret;
                e.I0 = from;
                e.F0 = c.B.Contacts[i].Range;
                TraceLog.Emit(ref e, c.Bot);
            }
            ContactView v = c.B.Contacts[i];
            TurretGun gun = AirLoadouts.Get(v.Unit, c.Now).TurretGun;
            Transform body = v.Unit.transform;
            bool canClimb = c.Speed > 0.9f * c.Corner;
            Vec3 dir = TurretThreat.EscapeDir(in gun, BrainContext.V(v.PosAt(c.Now)), BrainContext.V(body.forward), BrainContext.V(body.up), c.Self, c.Vel, canClimb);
            Maneuver leg = Maneuver.To(c.Self + dir * 2000f, 0f, 2f, c.RadarAlt, false);
            leg.SpeedTarget = c.MaxSpeed;
            leg.Throttle = 1f;
            return leg;
        }

        /// <summary>The contact whose gun threatens now, else the one of the last jink (<paramref name="last"/>).</summary>
        private static bool LowThreat(BrainContext c, int last, out int gun)
        {
            gun = GunThreatNow(c, out uint from) ? c.B.FindContact(from) : last;
            return gun >= 0;
        }

        /// <summary>Starts a pull out of his plane: "up" (perpendicular to his line of sight) rotated by <paramref name="rollDeg"/>.</summary>
        public static void BeginPull(BrainContext c, Vec3 attacker, float rollDeg)
        {
            Vec3 los = (c.Self - attacker).Normalized;
            Vec3 up = (Vec3.Up - los * Vec3.Dot(Vec3.Up, los)).Normalized;
            Vec3 side = Vec3.Cross(los, up).Normalized;
            float r = rollDeg * Mathf.Deg2Rad;
            Vec3 dir = (up * Mathf.Cos(r) + side * Mathf.Sin(r)).Normalized;
            bool downFits = c.RoomToPullDown; // V30: was 800 m; three of four guns defences are flown below that
            if (!downFits && dir.Y < 0f)
            {
                dir.Y = -dir.Y;
            }
            dir = GunsLogic.SlowJinkDir(dir, c.Speed, c.Corner, c.RadarAlt);
            c.B.Guns.Pull.Begin(c.Vel, dir, r > -0.5f * Mathf.PI && r < 0.5f * Mathf.PI || !downFits ? Vec3.Up : Vec3.Up * -1f);
        }

        /// <summary>Flies the pull started by <see cref="BeginPull"/>: hard, in the same plane until it ends (V20). The speed is that of the break: corner speed closed the throttle in 210 of 470 samples.</summary>
        public static Maneuver FlyPull(BrainContext c)
        {
            Vec3 dir = c.B.Guns.Pull.Dir(c.Vel);
            if (dir.Y < 0f && !c.RoomToPullDown)
            {
                Vec3 level = new Vec3(dir.X, 0f, dir.Z);
                dir = level.Length > 0.2f ? level.Normalized : Vec3.Up;
            }
            var pull = Maneuver.To(c.Self + (c.Vel.Normalized * 0.3f + dir) * 1500f, Dogfight.BreakSpeedShare * c.Corner, 2f, c.RadarAlt, false);
            if (BrainConfig.BfmStick != null && BrainConfig.BfmStick.Value)
            {
                pull.Steer = SteerMode.BfmStick;
            }
            pull.WantHighAoa = true;
            pull.ThroughRoll = true;
            pull.Throttle = 1f;
            return pull;
        }
    }
}
