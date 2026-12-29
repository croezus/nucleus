using System;
using System.Collections.Generic;
using Nucleus.Pure.Brain;

namespace Nucleus.Tests
{
    /// <summary>
    /// A duel near the ground with a bot that has a bank angle: the real <see cref="Dogfight"/>, <see cref="BfmStick"/>, <see cref="FineTrack"/> and
    /// <see cref="GroundAvoid"/> fly a rigid aircraft with roll, pitch and yaw rates. <see cref="DuelSim"/> is a point mass and cannot show a
    /// bot that rolls inverted over a low target (V42). The rates are those of the Tacview recording of 160002, not a model of the KR-67.
    /// </summary>
    public sealed partial class LowChaseSim
    {
        public const float Dt = 0.02f;
        public const float Corner = 161f;
        public const float GLimit = 9f;
        public const float MinAlt = 62f;
        public const float GunRange = 2000f;
        private const float Deg = 57.29578f;
        private const float LiftTau = 0.4f;

        public Vec3 Pos;
        public Vec3 Vel;
        public Vec3 Fwd;
        public Vec3 Up;
        /// <summary>Opponent's position at a time, and the ground height at a place.</summary>
        public Func<float, Vec3> Path;
        public Func<Vec3, float> Ground = p => 0f;
        /// <summary>V50: the terrain map the bot has; null = the rules without it.</summary>
        public Nucleus.Pure.Terrain.TerrainGrid Map;
        /// <summary>V53: his nose when it is not the way he flies; null = it is.</summary>
        public Func<float, Vec3> Nose;
        /// <summary>V58: how the airframe answers the stick: lag, s, and rate over the computed one.</summary>
        public float Lag = 0.15f, Gain = 1f;
        public Action<string> Log;
        /// <summary>V38: false = without <see cref="GunLag"/>.</summary>
        public bool HoldLag = true;

        /// <summary>V38: the speed that reaches the lead point, also in the gun attack.</summary>
        public bool CircleInGuns = true;
        /// <summary>Seconds with the gun more than 5 deg off the lead point.</summary>
        public float Lagging;
        private GunLag _lag;
        /// <summary>V53: the gun attack is on.</summary>
        public bool Attacking => _guns;
        /// <summary>V54: every step: angle to him, throttle (0 = closed), range.</summary>
        public Action<float, float, float> Each;

        public float Now;
        public float Seconds;
        public float NoseOn;
        public float OnAim;
        public float FirstShot = float.NaN;
        public float Inverted;
        public float Override;
        public float LowestAgl = float.MaxValue;
        public float MaxRange;

        /// <summary>V48: the lead and the trigger of <c>GunsMode</c>, and bullets that fly (speed and drag from the tracers of 192316).</summary>
        public bool RealGun;
        public float Skill = 3.56f;
        public int Rounds = 540;
        public readonly List<Shot> Shots = new List<Shot>();
        /// <summary>Seconds in front of him after a pass.</summary>
        public float Passed;

        public struct Shot
        {
            public float At;
            public float Range;
            public float Miss;
            public bool Harass;
        }

        private const float Muzzle = 1080f, Drag = 0.4f, RoundsPerSecond = 30f;
        private readonly Random _rng = new Random(7);
        private GunTrigger _trigger;
        private Vec3 _acc, _accRef, _accPrev, _hisVelBefore;
        private float _roomAt = -1f, _room = float.NaN;
        private float _accRefAt = -1f, _nextRound;

        private float _p, _q, _r, _ay, _prevVy;
        private bool _guns, _upright;
        private SlowPhase _slow;
        private BrakeWatch _brake;
        private DogfightState _core;
        private BfmStickState _stick;
        private DirectionRate _rate;
        private FineTrack _fine;
        private float _hopeless = float.NaN, _reposUntil = -1f;
        private float _probeAt = -1f, _obst = float.PositiveInfinity, _facing;
        private float _log;
        private float _aimBefore;

        public static LowChaseSim Start(Vec3 pos, Vec3 vel, float rollRightDeg)
        {
            Vec3 f = vel.Normalized;
            Vec3 right = Vec3.Cross(Vec3.Up, f).Normalized;
            Vec3 up = Vec3.Cross(f, right).Normalized;
            float a = rollRightDeg / Deg;
            return new LowChaseSim { Pos = pos, Vel = vel, Fwd = f, Up = up * (float)Math.Cos(a) + right * (float)Math.Sin(a), _prevVy = vel.Y };
        }

        public LowChaseSim Run(float seconds)
        {
            for (int i = 0; i < (int)(seconds / Dt); i++)
            {
                Step();
                Now += Dt;
                Seconds += Dt;
            }
            return this;
        }

        private void Step()
        {
            Vec3 his = Path(Now);
            Vec3 hisVel = (Path(Now + 0.25f) - Path(Now - 0.25f)) * 2f;
            Vec3 hisFwd = Nose != null ? Nose(Now) : hisVel.Normalized;
            Vec3 right = Vec3.Cross(Up, Fwd).Normalized;
            float speed = Vel.Length;
            float agl = Pos.Y - Ground(Pos);
            float range = Vec3.Distance(Pos, his);
            float ata = Geometry.OffNose(Pos, Fwd, his);
            float hisAta = Geometry.HisNoseOnUs(his, hisFwd, Pos);
            _upright = GroundAvoid.Upright(_upright, agl, MinAlt, speed, Vel.Y, GLimit);
            float closure = Geometry.Closure(Pos, Vel, his, hisVel);
            var s = new BfmSituation
            {
                Range = range, Ata = ata, HisAta = hisAta, OwnSpeed = speed, HisSpeed = hisVel.Length, Corner = Corner, Closure = closure,
                HeightDiff = his.Y - Pos.Y, RadarAlt = agl, TurnRadius = Dogfight.RadiusNow(speed, Corner, GLimit),
            };
            _brake.Step(hisVel.Length, Now);
            float loss = _brake.Loss(Skill);
            _slow = Bfm.NextSlow(_slow, in s, 150f, Dogfight.SlowEnter, Dogfight.SlowExit);
            Vec3 lead = Geometry.Lead(Pos, his, hisVel - Vel, 1000f, 4f);
            if (RealGun)
            {
                lead = RealLead(his, hisVel);
            }
            float aimOff = Geometry.OffNose(Pos, Fwd, lead);
            bool repos = Now < _reposUntil;
            bool guns = !repos && _slow != SlowPhase.Extend && (_guns
                ? !GunsLogic.Exit(range, GunRange, ata, false)
                : GunsLogic.Entry(range, GunRange, ata, false, Dogfight.FireShare) && GunsLogic.Entry(range, GunRange, aimOff, false, Dogfight.FireShare));
            if (guns && !_guns)
            {
                _hopeless = float.NaN;
                _fine.Active = false;
                _trigger.Begin(Now);
            }
            _guns = guns;

            if (Map != null && Now >= _roomAt)
            {
                _roomAt = Now + 0.1f;
                _room = LowRoom.Sink(Map, Pos, agl, Vel, his - Pos, GLimit, LowRoom.Floor);
            }
            Vec3 point;
            float speedTarget, effort;
            bool leadRate, lowPass, brake, unload = false, fine = false, follow = false;
            string what;
            if (guns)
            {
                what = "guns";
                point = lead;
                effort = aimOff < GunsLogic.WaitForShotDeg ? 0.8f : 2f;
                leadRate = lowPass = true;
                speedTarget = Dogfight.AttackSpeed(range, hisVel.Length, Corner, 420f, Dogfight.HoldRange(Map != null, his.Y - Ground(his)), loss);
                if (CircleInGuns)
                {
                    speedTarget = Dogfight.CircleSpeed(speedTarget, range, aimOff, closure, Corner, GLimit);
                }
                brake = Dogfight.Overtaking(range, closure, speed, Corner, Dogfight.HoldRange(Map != null, his.Y - Ground(his)), loss);
                if (GunsLogic.Hopeless(ref _hopeless, aimOff, Now, hisAta > 90f && _brake.Braking))
                {
                    _hopeless = float.NaN;
                    _reposUntil = Now + GunsLogic.RepositionSeconds;
                }
                point = GroundAvoid.LowPassAim(Pos, lead, agl, speed, GLimit, obstacle: _obst, mapSink: _room);
                fine = FineTrack.Want(_fine.Active, Geometry.OffNose(Pos, Fwd, point));
                bool lags = _lag.Step(hisAta > 90f && !_upright, Geometry.OffNose(Pos, Fwd, point), Now) && HoldLag;
                follow = _slow != SlowPhase.None || _brake.Lately(Now) || lags;
                fine &= !follow;
            }
            else
            {
                _lag = default;
                var inp = new DogfightInput
                {
                    Now = Now, Self = Pos, Vel = Vel, Fwd = Fwd, Speed = speed, RadarAlt = agl, MinAlt = MinAlt, Corner = Corner, MaxSpeed = 420f,
                    GLimit = GLimit, HisPos = his, HisVel = hisVel, HisFwd = hisFwd, GunRange = GunRange, GunMuzzle = 1000f, HisGunRange = 1800f,
                    Slow = _slow, HisLoss = loss, HisRadarAlt = his.Y - Ground(his), ObstacleDist = _obst,
                    MapKnown = Map != null, MapSink = _room,
                };
                DogfightPlan p = Dogfight.Step(in inp, ref _core);
                what = DogfightNames.Intent(p.Intent) + "/" + DogfightNames.Move(p.Move);
                point = p.Point;
                effort = p.Effort;
                leadRate = p.LeadRate;
                lowPass = p.LowPass;
                speedTarget = p.SpeedTarget;
                brake = p.Airbrake;
                unload = p.Unload;
            }

            float rateUp = 0f, rateYaw = 0f, rateRight = 0f;
            if (leadRate)
            {
                Vec3 w = _rate.Step(point - Pos, 1u, Dt);
                rateUp = -Vec3.Dot(w, right) * Deg;
                rateYaw = w.Y;
                rateRight = Vec3.Dot(w, Up) * Deg;
            }
            else
            {
                _rate.Reset();
            }
            Vec3 bodyUp = new Vec3(right.Y, Up.Y, Fwd.Y);
            Vec3 omega = new Vec3(-_q, _r, -_p);
            float alpha = (float)Math.Atan2(-Vec3.Dot(Vel, Up), Vec3.Dot(Vel, Fwd)) * Deg;
            float pitch, roll, yaw;
            float bank = (float)Math.Atan2(-right.Y, Up.Y) * Deg;
            Vec3 to = point - Pos;
            var stick = new BfmStickInput
            {
                BodyDir = new Vec3(Vec3.Dot(to, right), Vec3.Dot(to, Up), Vec3.Dot(to, Fwd)), BodyUp = bodyUp, LocalAngVel = omega, Speed = speed,
                CornerSpeed = Corner, GLimit = GLimit, Skill = 3.5f, Effort = effort, Unload = unload, LeadRate = leadRate, TrackRateUp = rateUp, TrackYawRate = rateYaw, Follow = follow, TrackRateRight = rateRight,
                Alpha = alpha, AlphaCap = BfmStick.AlphaCapFor(20f, effort, false, speed / Corner, 3.5f), Upright = _upright,
                DownBankDeg = !lowPass ? 0f : Map != null ? LowRoom.DownBankDeg(_room, speed, Vel.Y) : GroundAvoid.DownBankDeg(agl, speed, Vel.Y, GLimit), Dt = Dt,
            };
            if (fine)
            {
                Vec3 d = (point - Pos).Normalized;
                float f = Vec3.Dot(d, Fwd);
                float eu = (float)Math.Atan2(Vec3.Dot(d, Up), f) * Deg;
                float er = (float)Math.Atan2(Vec3.Dot(d, right), f) * Deg;
                if (!_fine.Active)
                {
                    _fine.Begin(_stick.PrevPitch, eu, er);
                }
                _fine.Step(eu, er, Dt, out pitch, out roll, out yaw);
                roll = _upright ? BfmStick.UprightRoll(in stick) : roll;
            }
            else
            {
                _fine.Active = false;
                BfmStick.Step(in stick, ref _stick, out pitch, out roll, out yaw);
            }
            float vtTarget = speed < speedTarget ? 1f : speed > speedTarget + 10f ? 0f : 0.5f;
            Probe(speed);
            var ga = new GroundAvoidInput
            {
                RadarAlt = agl, MinAlt = MinAlt, Speed = speed, VelY = Vel.Y, AccelY = _ay, BodyUp = bodyUp, RollRateRight = _p, GLimit = GLimit,
                ObstacleDist = _obst, ObstacleFacing = _facing, LowPass = lowPass, MapKnown = Map != null,
                MapClear = LowRoom.Clearance(Map, Pos, agl, Vel, speed, Vel.Y / speed, _ay, LowRoom.CheckReact(Math.Abs(bank)), GroundAvoid.EffectiveG(GLimit)),
            };
            bool over = GroundAvoid.Apply(in ga, ref pitch, ref roll, ref yaw, ref vtTarget);

            Each?.Invoke(ata, vtTarget, range);
            Override += over ? Dt : 0f;
            Inverted += Math.Abs(bank) > 110f ? Dt : 0f;
            NoseOn += ata < 5f ? Dt : 0f;
            Lagging += aimOff > 5f ? Dt : 0f;
            float aimRate = (aimOff - _aimBefore) / Dt; // the fire window looks ahead, as GunsMode
            _aimBefore = aimOff;
            if (RealGun)
            {
                Passed += ata > 90f && hisAta < 90f ? Dt : 0f;
                Shoot(guns, his, range, aimOff, guns ? aimRate : 0f, closure, hisAta <= 90f);
            }
            if (guns && GunsLogic.InFireWindow(aimOff, aimRate, GunsLogic.FireTolerance(7f, range)))
            {
                OnAim += Dt;
                FirstShot = float.IsNaN(FirstShot) ? Now : FirstShot;
            }
            LowestAgl = Math.Min(LowestAgl, agl);
            MaxRange = Math.Max(MaxRange, range);
            if (Log != null && Now >= _log)
            {
                _log += 0.5f;
                Log($"{Now:0.0} {what}{(over ? " GND" : "")}{(_upright ? " up" : "")}{(fine ? " fine" : "")} r {range:0} cl {closure:0} ata {ata:0} aim {aimOff:0.0} hisAta {hisAta:0} dAlt {his.Y - Pos.Y:0} agl {agl:0} v {speed:0} bank {bank:0} pit {Math.Asin(Fwd.Y) * Deg:0}");
            }
            Fly(pitch, roll, yaw, vtTarget, brake && !over, speed, right);
        }

        private Vec3 RealLead(Vec3 his, Vec3 hisVel)
        {
            Vec3 raw = Seconds > 0f ? (hisVel - _hisVelBefore) / Dt : Vec3.Zero;
            _hisVelBefore = hisVel;
            _acc += (raw - _acc) * (Dt / 0.2f);
            if (Now - _accRefAt >= 0.5f)
            {
                _accPrev = _accRef;
                _accRef = _acc;
                _accRefAt = Now;
            }
            return Pos + GunBallistics.SolveRefined(Pos, Vel, his, hisVel, _acc, Muzzle, Drag, 1f, 2, out _, out _) * 3000f;
        }

        private void Shoot(bool guns, Vec3 his, float range, float aimOff, float aimRate, float closure, bool snapshot)
        {
            var inp = new GunTriggerInput
            {
                Now = Now, AimOff = aimOff, AimRate = aimRate, TargetRadius = 7f, Range = range, FireRange = Dogfight.FireShare * GunRange,
                Closure = closure, Snapshot = snapshot, Jinking = GunsLogic.Jinking(_accRef, _accPrev), BurstSeconds = 0.6f, AmmoShare = Rounds / 540f, Skill = Skill,
                RollA = (float)_rng.NextDouble(), RollB = (float)_rng.NextDouble(),
            };
            if (!guns || !_trigger.Step(in inp) || Rounds <= 0 || Now < _nextRound)
            {
                return;
            }
            _nextRound = Now + 1f / RoundsPerSecond;
            Rounds--;
            Vec3 p = Pos, v = Vel + Fwd * Muzzle;
            float miss = float.MaxValue;
            for (float t = 0f; t < 2.5f; t += Dt)
            {
                v = v - Vec3.Up * (9.81f * Dt) - v * (v.Length * Drag * Dt / Muzzle);
                Vec3 seg = v * Dt, to = Path(Now + t) - p;
                float s = Math.Max(0f, Math.Min(1f, Vec3.Dot(to, seg) / Vec3.Dot(seg, seg)));
                miss = Math.Min(miss, (to - seg * s).Length);
                p += seg;
            }
            Shots.Add(new Shot { At = Now, Range = range, Miss = miss, Harass = _trigger.Harassing });
        }

        /// <summary>As <c>TerrainProbe</c>.</summary>
        private void Probe(float speed)
        {
            if (Now < _probeAt)
            {
                return;
            }
            _probeAt = Now + 0.1f;
            _obst = float.PositiveInfinity;
            Vec3 dir = Vel / speed;
            for (float d = 10f; d < 6f * speed; d += 10f)
            {
                Vec3 p = Pos + dir * d;
                if (p.Y - 7f < Ground(p))
                {
                    Vec3 along = dir.Flat.Normalized;
                    float slope = (Ground(p + along * 20f) - Ground(p - along * 20f)) / 40f;
                    Vec3 normal = (Vec3.Up - along * slope).Normalized;
                    _obst = d;
                    _facing = Math.Max(0.25f, Math.Min(1f, -Vec3.Dot(dir, normal)));
                    return;
                }
            }
        }

        private void Fly(float pitch, float roll, float yaw, float throttle, bool brake, float speed, Vec3 right)
        {
            // Rate-command fly-by-wire with a G limit; the lift follows the angle of attack.
            float full = BfmStick.MaxPitchRateDeg(speed, Corner, GLimit) / Deg;
            float hold = 9.81f * Up.Y / speed;
            float q = Math.Max(-3f * 9.81f / speed, Math.Min(full, -pitch * full * Gain));
            q = Math.Max(-2f * 9.81f / speed - hold, q);
            float k = Dt / Lag;
            _q += (q - _q) * k;
            _p += (Math.Max(-1f, Math.Min(1f, roll)) * 200f / Deg - _p) * k;
            _r += (yaw * 5f / Deg - _r) * k;
            Vec3 f = Fwd + (Up * _q + right * _r) * Dt;
            Vec3 u = Up + (right * _p - Fwd * _q) * Dt;
            Vec3 v = Vel / speed;
            float alpha = -Vec3.Dot(v, Up);
            float beta = -Vec3.Dot(v, right);
            Vec3 lift = Up * (alpha * speed / LiftTau) + right * (beta * speed / LiftTau);
            float n = lift.Length / 9.81f;
            float drag = 7f * (speed / 340f) * (speed / 340f) + 0.16f * n * n * (Corner * Corner) / Math.Max(2500f, speed * speed) + (brake ? 8f : 0f);
            Vec3 acc = lift + v * (13f * throttle - drag) - Vec3.Up * 9.81f;
            Vel += acc * Dt;
            Pos += Vel * Dt;
            Fwd = f.Normalized;
            Up = (u - Fwd * Vec3.Dot(u, Fwd)).Normalized;
            _ay += ((Vel.Y - _prevVy) / Dt - _ay) * (Dt / 0.25f);
            _prevVy = Vel.Y;
        }
    }
}
