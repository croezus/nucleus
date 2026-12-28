using System;
using System.Collections.Generic;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Random;

namespace Nucleus.Tests
{
    /// <summary>The same aircraft as the hunted one: the jink of <c>DefeatMode</c> or <see cref="LowEvade"/>, and a gun behind it that never errs.</summary>
    public sealed partial class LowChaseSim
    {
        public enum Defence
        {
            Jink,
            Evade,
        }

        public LowEvadeState EvadeState;
        public ModRandom Dice = new ModRandom(1);
        /// <summary>Distance of the attacker, who flies along our track, m.</summary>
        public float Behind = 600f;
        public readonly List<Vec3> Track = new List<Vec3>();
        public readonly List<float> Agls = new List<float>();

        private PullPlane _pull;
        private float _jinkUntil = -1f, _gapUntil = -1f, _lastJink = -100f;

        public LowChaseSim Defend(Defence kind, float seconds)
        {
            for (int i = 0; i < (int)(seconds / Dt); i++)
            {
                DefendStep(kind);
                Now += Dt;
                Seconds += Dt;
            }
            return this;
        }

        private void DefendStep(Defence kind)
        {
            Vec3 right = Vec3.Cross(Up, Fwd).Normalized;
            float speed = Vel.Length;
            float agl = Pos.Y - Ground(Pos);
            float bank = (float)Math.Atan2(-right.Y, Up.Y) * Deg;
            Vec3 bodyUp = new Vec3(right.Y, Up.Y, Fwd.Y);
            Track.Add(Pos);
            Agls.Add(agl);
            LowestAgl = Math.Min(LowestAgl, agl);
            Inverted += Math.Abs(bank) > 110f ? Dt : 0f;
            float pitch, roll, yaw = 0f, throttle = 1f;
            bool evade = kind == Defence.Evade && LowEvade.Applies(EvadeState.On, Map != null, agl, speed, Corner, GLimit, Behind, true);
            if (evade)
            {
                var inp = new LowEvadeInput { Now = Now, Map = Map, Self = Pos, Vel = Vel, RadarAlt = agl, Range = Behind, Corner = Corner, GLimit = GLimit, Skill = Skill };
                LowEvade.Step(in inp, in bodyUp, _p, ref EvadeState, Dice, out pitch, out roll);
            }
            else
            {
                EvadeState.On = false;
                Vec3 point = JinkPoint(agl, speed, right);
                Vec3 to = point - Pos;
                var stick = new BfmStickInput
                {
                    BodyDir = new Vec3(Vec3.Dot(to, right), Vec3.Dot(to, Up), Vec3.Dot(to, Fwd)), BodyUp = bodyUp, LocalAngVel = new Vec3(-_q, _r, -_p),
                    Speed = speed, CornerSpeed = Corner, GLimit = GLimit, Skill = Skill, Effort = 2f, Dt = Dt,
                };
                BfmStick.Step(in stick, ref _stick, out pitch, out roll, out yaw);
            }
            Probe(speed);
            var ga = new GroundAvoidInput
            {
                RadarAlt = agl, MinAlt = MinAlt, Speed = speed, VelY = Vel.Y, AccelY = _ay, BodyUp = bodyUp, RollRateRight = _p, GLimit = GLimit,
                ObstacleDist = _obst, ObstacleFacing = _facing, LowPass = evade, MapKnown = evade,
                MapClear = LowRoom.Clearance(Map, Pos, agl, Vel, speed, Vel.Y / speed, _ay, LowRoom.CheckReact(Math.Abs(bank)), GroundAvoid.EffectiveG(GLimit)),
            };
            bool over = GroundAvoid.Apply(in ga, ref pitch, ref roll, ref yaw, ref throttle);
            Override += over ? Dt : 0f;
            if (Log != null && Now >= _log)
            {
                _log += 0.5f;
                Log($"{Now:0.0}{(over ? " GND" : "")} agl {agl:0} v {speed:0} bank {bank:0} climb {Math.Asin(Vel.Y / speed) * Deg:0} path {EvadeState.PathDeg:0} side {EvadeState.Side} load {EvadeState.Load:0.0} pull {-pitch:0.00} q {_q * speed / 9.81f:0.0} n {(Track.Count > 40 ? ((Track[Track.Count - 1] - Track[Track.Count - 11] * 2f + Track[Track.Count - 21]) / (100 * Dt * Dt) + Vec3.Up * 9.81f).Length / 9.81f : 1f):0.0}");
            }
            Fly(pitch, roll, yaw, throttle, false, speed, right);
        }

        /// <summary>As <c>DefeatMode.FlyGunsDefence</c>: a pull out of his plane, the reaction, the break of <see cref="Dogfight"/> in between.</summary>
        private Vec3 JinkPoint(float agl, float speed, Vec3 right)
        {
            Vec3 his = Track[Math.Max(0, Track.Count - 1 - (int)(Behind / speed / Dt))];
            bool room = GroundAvoid.RoomToPullDown(agl, MinAlt, speed, Vel.Y, GLimit);
            if (Now >= _jinkUntil && Now >= _gapUntil && Dogfight.JinkAllowed(speed, Corner, Now - _lastJink))
            {
                Vec3 to = his - Pos;
                float droll = (float)Math.Atan2(Vec3.Dot(to, right), Vec3.Dot(to, Up)) * Deg;
                float r = GunsLogic.RandomJinkRoll(false, droll, speed, Corner, Dice.NextDouble(), Dice.NextDouble()) / Deg;
                Vec3 los = to.Length > 1f ? to.Normalized * -1f : Fwd;
                Vec3 up = (Vec3.Up - los * Vec3.Dot(Vec3.Up, los)).Normalized;
                Vec3 dir = (up * (float)Math.Cos(r) + Vec3.Cross(los, up).Normalized * (float)Math.Sin(r)).Normalized;
                if (!room && dir.Y < 0f)
                {
                    dir.Y = -dir.Y;
                }
                dir = GunsLogic.SlowJinkDir(dir, speed, Corner, agl);
                _pull.Begin(Vel, dir, Vec3.Up);
                _lastJink = Now;
                _jinkUntil = Now + GunsLogic.JinkSeconds(Dice.NextDouble());
                _gapUntil = _jinkUntil + GunsLogic.JinkReactionSeconds(Skill);
            }
            if (Now < _jinkUntil)
            {
                Vec3 dir = _pull.Dir(Vel);
                if (dir.Y < 0f && !room)
                {
                    dir = dir.Flat.Length > 0.2f ? dir.Flat.Normalized : Vec3.Up;
                }
                return Pos + (Vel.Normalized * 0.3f + dir) * 1500f;
            }
            float side = Vec3.Dot(right.Flat, his - Pos) >= 0f ? 1f : -1f;
            return Pos + Vec3.RotateY(Vel.Flat.Normalized, side * 110f) * 1500f;
        }

        /// <summary>Share of the time a gun on our track, this far behind, with a perfect lead (constant acceleration, as the bots') hits within 7 m.</summary>
        public float Hits(float range, bool terrain = true)
        {
            int n = 0, hit = 0;
            float tof = range / 950f;
            int lead = (int)(tof / Dt);
            for (int i = 150; i + lead + 13 < Track.Count; i += 5)
            {
                Vec3 v = (Track[i + 1] - Track[i - 1]) / (2 * Dt); // his velocity is known, the acceleration lags by 0.2 s as in GunsMode
                Vec3 a = (Track[i] - Track[i - 10] * 2f + Track[i - 20]) / (10 * Dt * 10 * Dt);
                float speed = v.Length;
                Vec3 p = Track[i] + v * tof + a * (0.5f * tof * tof);
                n++;
                Vec3 gun = Track[Math.Max(0, i - (int)(range / speed / Dt))];
                bool sees = !terrain || Map.HasLineOfSight(gun.X, gun.Y, gun.Z, Track[i].X, Track[i].Y, Track[i].Z);
                hit += sees && Vec3.Distance(p, Track[i + lead]) < 7f ? 1 : 0;
            }
            return (float)hit / Math.Max(1, n);
        }
    }
}
