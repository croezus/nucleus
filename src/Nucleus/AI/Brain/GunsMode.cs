using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// Guns attack (ROADMAP 3b.5): entry window as a fraction of the gun range and ATA &lt; 35°, snapshot ahead of his 3/9 line or
    /// tracking with the closure law behind it, "wait for the shot" (relax the pull inside 2°), bursts, and a constant Gaussian aim error per
    /// attack (BMS sigma by skill) instead of perfect lead.
    /// </summary>
    internal static class GunsMode
    {
        /// <summary>The ammunition reserve holds only while another enemy aircraft is this close (was the winchester range, 0.15.7).</summary>
        private const float OtherEnemyRange = 10000f;

        private const string Attack = "attack";
        private const string Ended = "end";
        private const string Snapshot = "snapshot";
        private const string Tracking = "tracking";
        private const string Aim = "aim";
        private const string Break = "break";
        private const string HeadOnPass = "head_on";
        private const string OffAim = "off_aim";

        public static int Candidates(BrainContext c)
        {
            PilotBrain b = c.B;
            GunsState g = b.Guns;
            WeaponStation gun = c.Own.GunStation;
            if (!BrainConfig.OnFeature(BrainConfig.Guns) || gun == null || gun.Ammo <= 0 || !b.Geo.Seen || b.Target == null)
            {
                return 0;
            }
            if (Repositioning(c) || b.Wvr.Slow == SlowPhase.Extend)
            {
                return 0;
            }
            if (BrainConfig.DogfightCore && Dogfight.TooSlow(c.Speed, c.Corner, b.Wvr.Core.Regain) && LeadOff(c) >= Dogfight.ShotOff)
            {
                return 0; // V41: no speed to bring the gun on: the core regains it first
            }
            float entry = BrainConfig.DogfightCore ? Dogfight.FireShare : GunsLogic.EntryFraction;
            // V11: the entry looks at the lead point: a target 30° off that crosses fast needs the nose 60° away.
            bool inside = g.Attacking && g.AttackTarget == b.Target.persistentID.Id
                ? !GunsLogic.Exit(b.Geo.Range, c.Own.GunRange, b.Geo.Ata, false)
                : GunsLogic.Entry(b.Geo.Range, c.Own.GunRange, b.Geo.Ata, false, entry)
                    && GunsLogic.Entry(b.Geo.Range, c.Own.GunRange, LeadOff(c), false, entry);
            if (!inside)
            {
                return 0;
            }
            b.Reasons[(int)BrainMode.Guns] = GunsLogic.Snapshot(b.Geo.BehindHim) ? Snapshot : Tracking;
            return BrainModes.Bit(BrainMode.Guns);
        }

        /// <summary>V11: the last attack on this target did not come on aim: the turn is flown for a moment instead.</summary>
        public static bool Repositioning(BrainContext c)
        {
            GunsState g = c.B.Guns;
            return c.Now < g.RepositionUntil && c.B.Target != null && g.RepositionTarget == c.B.Target.persistentID.Id;
        }

        /// <summary>The gun axis to the lead point, deg.</summary>
        private static float LeadOff(BrainContext c)
        {
            Vec3 dir = GunBallistics.SolveRefined(c.Self, c.Vel, BrainContext.V(c.B.Geo.Pos), BrainContext.V(c.B.Geo.Vel), Vec3.Zero,
                Mathf.Max(300f, c.Own.GunMuzzle), c.Own.GunDrag, c.Own.GunGravMult, 1, out _, out _);
            return Vec3.Angle(GunAxis(c), dir);
        }

        /// <summary>V10: the head-on pass is close enough to put the gun on him.</summary>
        public static bool CanShootHeadOn(BrainContext c)
        {
            PilotBrain b = c.B;
            return BrainConfig.OnFeature(BrainConfig.Guns) && c.Own.GunStation != null && c.Own.HasGunAmmo && b.Geo.Seen && b.Target != null
                && b.Geo.Range <= c.Own.GunRange && b.Geo.Ata < GunsLogic.HeadOnShotDeg;
        }

        /// <summary>V10: a head-on pass with his gun on us: pull out of its line (<see cref="GunsLogic.BreakHeadOn"/>).</summary>
        public static bool TryHeadOnBreak(BrainContext c, out Maneuver m)
        {
            m = default;
            PilotBrain b = c.B;
            GunsState g = b.Guns;
            if (!(b.Target is Aircraft his) || !b.Geo.Valid || b.Geo.Closure <= 0f)
            {
                return false;
            }
            if (c.Now >= g.HeadOnUntil)
            {
                AirLoadout load = AirLoadouts.Get(his, c.Now);
                float aimOff = g.Attacking && c.Now - g.LastAimAt < 0.5f ? g.LastAimOff : b.Geo.Ata;
                bool ready = c.Own.GunStation != null && c.Own.HasGunAmmo;
                if (!GunsLogic.BreakHeadOn(b.Geo.Range, b.Geo.Closure, b.Geo.HisAta, load.GunStation != null ? load.GunRange : 0f, aimOff, ready, c.Skill))
                {
                    return false;
                }
                Vector3 to = c.Aircraft.transform.InverseTransformDirection(b.Geo.Pos - c.Aircraft.GlobalPosition());
                g.HeadOnRoll = GunsLogic.RandomJinkRoll(true, Mathf.Atan2(to.x, to.y) * Mathf.Rad2Deg, c.Speed, c.Corner,
                    Rng.Main.NextDouble(), Rng.Main.NextDouble());
                DefeatMode.BeginPull(c, BrainContext.V(b.Geo.Pos), g.HeadOnRoll);
                g.HeadOnUntil = c.Now + Mathf.Clamp(b.Geo.Range / b.Geo.Closure, 0.8f, 2.5f);
                g.Trigger.BurstUntil = 0f;
                var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainGuns);
                e.A = Break;
                e.B = HeadOnPass;
                e.I0 = his.persistentID.Id;
                e.F0 = b.Geo.Range;
                e.F1 = aimOff;
                e.F3 = g.HeadOnRoll;
                TraceLog.Emit(ref e, c.Bot);
            }
            m = DefeatMode.FlyPull(c);
            BfmSituation s = WvrMode.Situation(c);
            m.SpeedTarget = Bfm.KeepEnergy(c.Corner, in s, c.MaxSpeed, true); // V17: no idle in the pass
            m.WantHighAoa = false; // keep the speed for the turn after the pass
            return true;
        }

        public static Maneuver Fly(BrainContext c)
        {
            if (TryHeadOnBreak(c, out Maneuver away))
            {
                return away;
            }
            PilotBrain b = c.B;
            GunsState g = b.Guns;
            Unit target = b.Target;
            uint id = target.persistentID.Id;
            WeaponStation gun = c.Own.GunStation;
            if (!g.Attacking || g.AttackTarget != id)
            {
                Begin(c, id);
            }
            Executor.SelectGun(c);

            // Lead (0.15.6): the barrel direction on the game's bullet model (whole own velocity inherited, quadratic drag, gravity),
            // refined on the game's step; then the attack's constant aim error. 0.12.0: his acceleration too (a 7 g jink moves him ~12 m
            // in a 0.6 s time of flight), from his velocity change, smoothed over ~0.2 s, capped at 12 g.
            Vec3 p = BrainContext.V(b.Geo.Pos);
            Vec3 v = BrainContext.V(b.Geo.Vel);
            Vec3 acc = TargetAcceleration(g, v, c.Now);
            if (c.Now - g.AccRefAt >= 0.5f)
            {
                g.AccPrev = g.AccRef;
                g.AccRef = acc;
                g.AccRefAt = c.Now;
            }
            Vec3 muzzlePos = MuzzlePosition(c);
            Vec3 dir = GunBallistics.SolveRefined(muzzlePos, c.Vel, p, v, acc, Mathf.Max(300f, c.Own.GunMuzzle), c.Own.GunDrag,
                c.Own.GunGravMult, 2, out _, out _);
            // A far point along the barrel direction: AutoAim points the gun axis at it from the aircraft, so the parallax to the muzzle is gone.
            float range = Mathf.Max(3000f, b.Geo.Range);
            Vec3 aim = c.Self + dir * range;
            Vec3 right = Vec3.Cross(Vec3.Up, dir).Normalized;
            Vec3 up = Vec3.Cross(dir, right).Normalized;
            aim += (right * Mathf.Tan(g.YawErr * Mathf.Deg2Rad) + up * Mathf.Tan(g.PitchErr * Mathf.Deg2Rad)) * range;

            // From the gun axis, not the nose: AutoAim with the gun selected points the sum of the guns' forward vectors (IL 0.34.6).
            float aimOff = Geometry.OffNose(c.Self, GunAxis(c), aim);
            float dtAim = c.Now - g.LastAimAt;
            if (dtAim > 0f && dtAim < 0.5f)
            {
                g.AimRate = (aimOff - g.LastAimOff) / dtAim;
            }
            else if (!(dtAim == 0f))
            {
                g.AimRate = 0f; // first frame of the attack or a gap: no look-ahead credit
            }
            g.LastAimOff = aimOff;
            g.LastAimAt = c.Now;
            if (GunsLogic.Hopeless(ref g.OffAimSince, aimOff, c.Now, BrainConfig.DogfightCore && b.Geo.BehindHim && b.Wvr.Brake.Braking) && b.Mode == BrainMode.Guns)
            {
                g.OffAimSince = float.NaN;
                g.RepositionTarget = id;
                g.RepositionUntil = c.Now + GunsLogic.RepositionSeconds;
                Trace(c, Break, OffAim);
            }
            bool snapshot = GunsLogic.Snapshot(b.Geo.BehindHim);
            float effort = aimOff < GunsLogic.WaitForShotDeg ? 0.8f : 2f; // wait for the shot: let him fly into the pipper
            Maneuver m = Maneuver.To(aim, 0f, effort, 0f, false);
            if (BrainConfig.BfmStick != null && BrainConfig.BfmStick.Value)
            {
                m.Steer = SteerMode.BfmStick; // keep aggressive direct-stick lead pull until FineTrack takes over (FineTrack.EnterDeg)
                m.LeadRate = true;
            }
            m.AimVelocity = false;
            m.TargetVelocity = v;
            if (snapshot)
            {
                m.Throttle = 1f;
                m.WantHighAoa = b.Geo.Range < 900f && aimOff > 12f && c.Speed > 0.65f * c.Corner;
            }
            else
            {
                // Close to 0.7 of the tracking fire range, keeping corner energy unless close with high closure
                // or tracking a slow turboprop/helo target (e.g. CI-22 Cricket) where 0.85x corner causes repeated overshoots.
                float hold = 0.7f * GunsLogic.FireRange(c.Own.GunRange, false, c.Skill);
                float closureSpd = Bfm.ClosureSpeed(b.Geo.Range, hold, b.Geo.Closure, v.Length);
                bool slash = b.Wvr.Slow == SlowPhase.Slash; // V13: the pass is flown with speed
                bool slowTarget = !slash && v.Length < 0.62f * c.Corner;
                float minPull = Bfm.MinPullSpeed(c.Skill, c.Corner);
                float floor;
                if (slash)
                {
                    floor = c.Corner;
                }
                else if (b.Geo.Range < 400f && b.Geo.Closure > 25f)
                {
                    floor = minPull;
                }
                else if (slowTarget && b.Geo.Range < 1000f)
                {
                    floor = Mathf.Max(0.62f * c.Corner, Mathf.Max(v.Length * 1.15f, minPull));
                }
                else
                {
                    floor = Mathf.Max(0.85f * c.Corner, minPull);
                }
                m.SpeedTarget = Mathf.Max(closureSpd, floor);
                m.WantHighAoa = b.Geo.Range < 900f && aimOff > 8f && aimOff < 30f && c.Speed > 0.7f * c.Corner; // V12: bring the nose on
                // FreeFalcon GunsEngage (gengage.cpp:146): pop airbrake when close behind 3/9 with high closure,
                // or earlier (< 900 m) against slow turboprops so supersonic fighters decelerate before overshooting.
                if (slash)
                {
                    m.WantAirbrake = false;
                }
                else if ((b.Geo.Range < 400f && b.Geo.Closure > 35f) || (b.Geo.Range < 600f && b.Geo.Closure > 60f && c.Speed > c.Corner)
                    || (slowTarget && b.Geo.Range < 900f && b.Geo.Closure > 45f && c.Speed > 0.68f * c.Corner))
                {
                    m.WantAirbrake = true;
                }
            }

            float hisAlt = target is Aircraft low ? low.radarAlt : 0f;
            if (BrainConfig.DogfightCore && !snapshot)
            {
                // V39: speed of the attack from the core: never slower than corner speed, brakes only before a real overshoot.
                m.Throttle = 1f;
                float hold = Dogfight.HoldRange(TerrainFollower.On, hisAlt);
                float loss = b.Wvr.Brake.Loss(c.Skill); // V54
                // V38: the lead point inside our turning circle: no faster than the speed that reaches it, as the core outside a gun attack (V21).
                m.SpeedTarget = Dogfight.CircleSpeed(Dogfight.AttackSpeed(b.Geo.Range, v.Length, c.Corner, c.MaxSpeed, hold, loss),
                    b.Geo.Range, aimOff, b.Geo.Closure, c.Corner, c.GLimit);
                m.WantAirbrake = Dogfight.Overtaking(b.Geo.Range, b.Geo.Closure, c.Speed, c.Corner, hold, loss);
            }
            m.LowPass = BrainConfig.DogfightCore;
            if (BrainConfig.DogfightCore && aimOff >= Dogfight.ShotOff)
            {
                m.TrackPoint.Y = Mathf.Min(m.TrackPoint.Y, Dogfight.ClimbTop(c.Self, m.TrackPoint, c.Speed, c.Corner)); // V41
            }
            float mapSink = LowTerrain.Update(c, p) ? b.MapSink : float.NaN;
            Vec3 steer = aim;
            float steerOff = aimOff;
            if (BrainConfig.DogfightCore)
            {
                // V44: no height for the dive to the shot: the nose stays on his bearing as low as the ground override lets it. A climb for the
                // next pass (V39) took it from 1 to 43 deg off him (155619 t 62-68).
                steer = GroundAvoid.LowPassAim(c.Self, aim, c.RadarAlt, c.Speed, c.GLimit, obstacle: b.ObstacleDist, mapSink: mapSink);
                steerOff = Geometry.OffNose(c.Self, GunAxis(c), steer);
                m.TrackPoint = GroundAvoid.LowPassAim(c.Self, m.TrackPoint, c.RadarAlt, c.Speed, c.GLimit, obstacle: b.ObstacleDist, mapSink: mapSink);
            }

            float tolerance = GunTrigger.Tolerance(target.maxRadius, b.Geo.Range, snapshot);
            float fireRange = GunsLogic.FireRange(c.Own.GunRange, snapshot, c.Skill);
            if (BrainConfig.DogfightCore)
            {
                fireRange = Mathf.Max(fireRange, Dogfight.FireShare * c.Own.GunRange); // V39, as vanilla
            }
            if (snapshot && b.Geo.HisAta < GunsLogic.HeadOnShotDeg)
            {
                fireRange = GunsLogic.ClosingFireRange(fireRange, c.Own.GunRange, b.Geo.Closure, c.Own.GunMuzzle); // V27
            }
            bool over = !snapshot && b.Wvr.Slow == SlowPhase.None && GunsLogic.Overshooting(b.Geo.Range, b.Geo.Closure, aimOff, tolerance);
            if (over)
            {
                // V12: up and over, still behind him.
                m.TrackPoint = c.Self + c.Vel.Normalized * 500f + Vec3.Up * 400f;
                m.AimVelocity = true;
                m.LeadRate = false;
                m.WantAirbrake = true;
                m.WantHighAoa = false;
            }
            if (b.Geo.Range <= fireRange)
            {
                g.MinAimOff = Mathf.Min(g.MinAimOff, aimOff);
            }
            if (c.Now >= g.NextAimTraceAt)
            {
                // Every 2 s of an attack: the best aim error inside the fire range (MaxValue = never inside), the tolerance and the range.
                g.NextAimTraceAt = c.Now + 2f;
                var ae = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainGuns);
                ae.A = Aim;
                ae.B = GunsLogic.Snapshot(b.Geo.BehindHim) ? Snapshot : Tracking;
                ae.I0 = id;
                ae.F0 = b.Geo.Range;
                ae.F1 = aimOff;
                ae.F5 = g.MinAimOff < float.MaxValue ? g.MinAimOff : -1f;
                ae.F6 = tolerance;
                ae.F7 = fireRange;
                ae.F8 = g.Bore;
                ae.F9 = g.Trigger.Bursts;
                ae.I1 = g.Trigger.Harasses;
                TraceLog.Emit(ref ae, c.Bot);
                g.MinAimOff = float.MaxValue;
                g.Trigger.Bursts = 0;
                g.Trigger.Harasses = 0;
            }
            if (gun != null)
            {
                g.AmmoMax = Mathf.Max(g.AmmoMax, gun.Ammo);
            }
            bool reserve = gun != null && GunsLogic.ReserveHold(gun.Ammo, g.AmmoMax, b.Geo.Range, Perception.CountWithin(b, OtherEnemyRange) >= 2);
            var trigger = new GunTriggerInput
            {
                Now = c.Now,
                AimOff = aimOff,
                AimRate = g.AimRate,
                TargetRadius = target.maxRadius,
                Range = b.Geo.Range,
                FireRange = fireRange,
                Closure = b.Geo.Closure,
                Snapshot = snapshot,
                Jinking = GunsLogic.Jinking(g.AccRef, g.AccPrev),
                Reserve = reserve,
                BurstSeconds = BrainConfig.BurstSeconds.Value,
                AmmoShare = gun != null ? (float)gun.Ammo / Mathf.Max(1, g.AmmoMax) : 0f,
                Skill = c.Skill,
                RollA = (float)Rng.Main.NextDouble(),
                RollB = (float)Rng.Main.NextDouble(),
            };
            m.FireGun = g.Trigger.Step(in trigger) && c.Own.HasGunAmmo; // the station is null once the loadout is re-read with an empty gun
            // 0.15.4: inside a few degrees fly the error on the stick (AutoAim rolls hard on a small error and cuts the pitch).
            // V58: he braked or hangs: the nose has to move with him, which the fine stick does not.
            // V38: also when the gun stays behind the lead point of a turning target; not near the ground, where the upright turn (V42) and the fine stick follow him better.
            bool lags = g.Lag.Step(b.Geo.BehindHim && !over && !b.Upright, steerOff, c.Now);
            m.Follow = !over && BrainConfig.DogfightCore && m.Steer == SteerMode.BfmStick && (b.Wvr.Slow != SlowPhase.None || b.Wvr.Brake.Lately(c.Now) || lags);
            if (m.Follow)
            {
                BodyError(c, steer, out m.FollowUp, out m.FollowRight);
            }
            if (!over && !m.Follow && BrainConfig.FineTrack.Value && FineTrack.Want(g.Fine.Active, steerOff))
            {
                BodyError(c, steer, out float errUp, out float errRight);
                if (!g.Fine.Active)
                {
                    g.Fine.Begin(c.State.Controls != null ? c.State.Controls.pitch : 0.1f, errUp, errRight);
                    g.FineAt = c.Now;
                }
                g.Fine.Step(errUp, errRight, c.Now - g.FineAt, out float sp, out float sr, out float sy);
                g.FineAt = c.Now;
                m.Steer = SteerMode.Stick;
                m.Pitch = sp;
                m.Roll = sr;
                m.Yaw = sy;
            }
            else
            {
                g.Fine.Active = false;
            }
            if (!BrainConfig.DogfightCore && m.TrackPoint.Y < c.Self.Y && !c.RoomToPull)
            {
                // V30: no height to go down after him; a burst that still bears goes on.
                m.TrackPoint.Y = c.Self.Y;
                m.Steer = BrainConfig.BfmStick != null && BrainConfig.BfmStick.Value ? SteerMode.BfmStick : SteerMode.AutoAim;
                g.Fine.Active = false;
            }
            float hz = BrainConfig.AimTraceHz.Value;
            if (hz > 0f && c.Now >= g.NextAimDetailAt)
            {
                g.NextAimDetailAt = c.Now + 1f / hz;
                AimDetail(c, id, aim, aimOff, m.Steer == SteerMode.Stick ? -1f : effort, m.FireGun);
            }
            return m;
        }

        /// <summary>Diagnostics (0.15.4): the aim error split into the body's right / up axes and last frame's stick.</summary>
        private static void AimDetail(BrainContext c, uint id, Vec3 aim, float aimOff, float effort, bool firing)
        {
            BodyError(c, aim, out float errUp, out float errRight);
            ControlInputs ci = c.State.Controls;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainAim);
            e.A = GunsLogic.Snapshot(c.B.Geo.BehindHim) ? Snapshot : Tracking;
            e.I0 = id;
            e.I1 = firing ? 1 : 0;
            e.F0 = c.B.Geo.Range;
            e.F1 = aimOff;
            e.F2 = errRight;
            e.F3 = errUp;
            e.F4 = c.B.Guns.AimRate;
            e.B = c.B.StickBy ?? "-";
            e.F5 = c.B.StickOut; // before the fly-by-wire; ci.pitch is what it made of it
            e.F6 = ci != null ? ci.roll : 0f;
            e.F7 = ci != null ? ci.yaw : 0f;
            e.F8 = c.Speed / Mathf.Max(1f, c.Corner);
            e.F9 = effort;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>The mean position of the gun station's muzzles (weapons), else the aircraft.</summary>
        private static Vec3 MuzzlePosition(BrainContext c)
        {
            WeaponStation gun = c.Own.GunStation;
            Vector3 sum = Vector3.zero;
            int n = 0;
            if (gun != null && gun.Weapons != null)
            {
                foreach (Weapon w in gun.Weapons)
                {
                    if (w != null)
                    {
                        sum += w.transform.position;
                        n++;
                    }
                }
            }
            return n > 0 ? BrainContext.V((sum / n).ToGlobalPosition()) : c.Self;
        }

        /// <summary>The aim point's angle above and right of the gun axis in body axes, deg.</summary>
        private static void BodyError(BrainContext c, Vec3 aim, out float up, out float right)
        {
            Transform t = c.Aircraft.transform;
            Vec3 d = (aim - c.Self).Normalized;
            Vec3 fwd = GunAxis(c);
            Vec3 bodyUp = BrainContext.V(t.up);
            Vec3 bodyRight = Vec3.Cross(bodyUp, fwd).Normalized; // Unity is left-handed: up x forward = right
            bodyUp = Vec3.Cross(fwd, bodyRight).Normalized;
            float f = Vec3.Dot(d, fwd);
            up = Mathf.Atan2(Vec3.Dot(d, bodyUp), f) * Mathf.Rad2Deg;
            right = Mathf.Atan2(Vec3.Dot(d, bodyRight), f) * Mathf.Rad2Deg;
        }

        /// <summary>The gun axis: the normalised sum of the gun station's weapons' forward vectors (vanilla AutoAim / UseFixedGuns), else the nose.</summary>
        private static Vec3 GunAxis(BrainContext c)
        {
            WeaponStation gun = c.Own.GunStation;
            Vector3 sum = Vector3.zero;
            if (gun != null && gun.Weapons != null)
            {
                foreach (Weapon w in gun.Weapons)
                {
                    if (w != null)
                    {
                        sum += w.transform.forward;
                    }
                }
            }
            return sum.sqrMagnitude > 1e-6f ? BrainContext.V(sum.normalized) : c.Fwd;
        }

        private static Vec3 TargetAcceleration(GunsState g, Vec3 v, float now)
        {
            float dt = now - g.PrevTgtAt;
            if (dt > 0f && dt < 0.5f)
            {
                Vec3 raw = (v - g.PrevTgtVel) / dt;
                float k = Mathf.Min(1f, dt / 0.2f);
                g.TgtAcc = g.TgtAcc + (raw - g.TgtAcc) * k;
                float len = g.TgtAcc.Length;
                if (len > 12f * Geometry.G)
                {
                    g.TgtAcc = g.TgtAcc * (12f * Geometry.G / len);
                }
            }
            else if (dt == 0f)
            {
                return g.TgtAcc; // same frame: keep the estimate
            }
            else
            {
                g.TgtAcc = Vec3.Zero;
            }
            g.PrevTgtVel = v;
            g.PrevTgtAt = now;
            return g.TgtAcc;
        }

        private static void Begin(BrainContext c, uint id)
        {
            PilotBrain b = c.B;
            GunsState g = b.Guns;
            g.Attacking = true;
            g.AttackTarget = id;
            g.Sigma = GunsLogic.AimSigma(c.Skill, BrainConfig.GunSigmaScale.Value);
            g.YawErr = Gauss() * g.Sigma;
            g.PitchErr = Gauss() * g.Sigma;
            g.Station = c.Own.GunStation;
            g.AmmoAtStart = g.Station != null ? g.Station.Ammo : 0;
            g.Trigger.Begin(c.Now);
            g.Lag = default;
            g.LastAimAt = float.NaN;
            g.OffAimSince = float.NaN;
            g.AimRate = 0f;
            g.Bore = Vec3.Angle(GunAxis(c), c.Fwd);
            g.Fine.Active = false;
            Trace(c, Attack, GunsLogic.Snapshot(b.Geo.BehindHim) ? Snapshot : Tracking);
        }

        /// <summary>The guns mode lost: write the attack's end with the rounds used.</summary>
        public static void End(BrainContext c)
        {
            GunsState g = c.B.Guns;
            if (!g.Attacking)
            {
                return;
            }
            g.Attacking = false;
            g.Trigger.BurstUntil = 0f;
            int used = g.Station != null ? g.AmmoAtStart - g.Station.Ammo : 0;
            g.Station = null;
            Trace(c, Ended, used.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Held(c, "jink", g.Trigger.HeldJink);
            Held(c, "reserve", g.Trigger.HeldReserve);
        }

        /// <summary>0.15.7: bursts the discipline rules held in the attack (bursts = the count).</summary>
        private static void Held(BrainContext c, string why, int count)
        {
            if (count <= 0)
            {
                return;
            }
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainGuns);
            e.A = "held";
            e.B = why;
            e.I0 = c.B.Guns.AttackTarget;
            e.F0 = c.B.Geo.Range;
            e.F9 = count;
            TraceLog.Emit(ref e, c.Bot);
        }

        private static void Trace(BrainContext c, string action, string kind)
        {
            PilotBrain b = c.B;
            GunsState g = b.Guns;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainGuns);
            e.A = action;
            e.B = kind;
            e.I0 = g.AttackTarget;
            e.F0 = b.Geo.Range;
            e.F1 = b.Geo.Ata;
            e.F2 = g.Sigma;
            e.F3 = g.YawErr;
            e.F4 = g.PitchErr;
            e.F8 = g.Bore;
            TraceLog.Emit(ref e, c.Bot);
        }

        /// <summary>Standard normal (Box-Muller) from the mission generator.</summary>
        private static float Gauss()
        {
            double u1 = 1.0 - Rng.Main.NextDouble();
            double u2 = Rng.Main.NextDouble();
            return (float)(System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * System.Math.Cos(2.0 * System.Math.PI * u2));
        }
    }
}
