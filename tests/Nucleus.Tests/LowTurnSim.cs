using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Terrain;

namespace Nucleus.Tests
{
    /// <summary>
    /// A rigid aircraft that turns low over the ground, steered by the game's <c>AutopilotPlane.AutoAim</c> (IL 0.35, with the mod's
    /// <see cref="TerrainFollow"/> waypoint) or by <see cref="LowTurn"/>. The fly-by-wire is the game's integrator on the pitch rate.
    /// The prefab's PID factors are not known: <see cref="PitchP"/> gives full stick at the 20 deg the game clamps the error at.
    /// </summary>
    public sealed class LowTurnSim
    {
        private const float Dt = 0.02f;
        private const float Deg = 57.29578f;
        /// <summary>Side force of the body, share of the wing's lift: more would carry the weight in a steep bank.</summary>
        private const float BodyLift = 0.25f;

        public bool Game;
        public float Corner = 161f;
        public float GLimit = 9f;
        public float Hold = 60f;
        public float PitchP = 0.05f;
        public float RollP = 1f / 34f;
        /// <summary>Error of the lift: the wing gives this share of the load the stick asks for.</summary>
        public float LiftShare = 1f;
        public float LiftTau = 0.4f;
        public float RollRate = 200f;
        public float Thrust = 22f;
        /// <summary>LT2: the push over a crest asked of <see cref="TerrainFollow"/>.</summary>
        public float Push;
        /// <summary>The ground override of the executor has the last word.</summary>
        public bool Guard;
        /// <summary>LT5: the override climbs as steeply as the terrain path asks. Off = the build before 0.22.59, for comparison.</summary>
        public bool RecoverAlongPath = true;
        public bool Arc = true;
        public TerrainGrid Grid;
        /// <summary>LT4: what stands on the ground of the terrain map or is wrong in it, m: seen by the radar altimeter and the probe, not by the follower.</summary>
        public Func<double, double, float> Unmapped;
        public Action<string> Log;

        public Vec3 Pos;
        public Vec3 Vel;
        public Vec3 Fwd;
        public Vec3 Up = Vec3.Up;
        /// <summary>Course to fly, deg.</summary>
        public float Course;

        public float Now;
        public float Highest = float.MinValue;
        public float Lowest = float.MaxValue;
        public float Override;
        public float MeanAgl;
        public float MaxBank;
        public float Bank;
        public float SettledAgl;
        public float SettledBank;
        /// <summary>Time at which the course came within 10 deg.</summary>
        public float Turned = float.NaN;

        private float _p, _q, _adjust, _next, _path, _log, _pitchPrev;
        private Vec3 _waypoint;
        private bool _guard;
        private float _probeAt, _obst = float.PositiveInfinity, _facing;

        public LowTurnSim(TerrainGrid grid, float speed, float hold)
        {
            Grid = grid;
            Hold = hold;
            Pos = new Vec3(0f, grid.SampleHeight(0, 0) + hold, 0f);
            Vel = new Vec3(0f, 0f, speed);
            Fwd = new Vec3(0f, 0.04f, 1f).Normalized;
            Up = (Vec3.Up - Fwd * Fwd.Y).Normalized;
        }

        public float Agl => Pos.Y - Ground(Pos.X, Pos.Z);

        private float Ground(double x, double z) => Grid.SampleHeight(x, z) + (Unmapped != null ? Unmapped(x, z) : 0f);

        /// <summary>Flies for a time; <paramref name="ahead"/> &gt; 0 keeps the goal this many degrees to the right of the course: a turn without an end.</summary>
        public LowTurnSim Run(float seconds, float ahead = 0f)
        {
            float end = Now + seconds;
            while (Now < end)
            {
                if (ahead != 0f)
                {
                    Course = Heading() + ahead;
                }
                Step();
                Now += Dt;
            }
            return this;
        }

        private float Heading() => (float)Math.Atan2(Vel.X, Vel.Z) * Deg;

        private static float Wrap(float d) => d - 360f * (float)Math.Floor((d + 180f) / 360f);

        private void Step()
        {
            Vec3 right = Vec3.Cross(Up, Fwd).Normalized;
            float speed = Vel.Length;
            float flat = Vel.Flat.Length;
            float agl = Agl;
            float turn = Wrap(Course - Heading());
            float bank = (float)Math.Atan2(-right.Y, Up.Y) * Deg;
            float climb = (float)Math.Atan2(Vel.Y, flat) * Deg;
            Bank = bank;
            if (Now >= _next)
            {
                _next = Now + (Game ? 0.5f : LowTurn.PathSeconds);
                float k = Math.Min(1f, speed / Corner);
                float to = Math.Max(-0.5f * k * k * Deg, Math.Min(0.5f * k * k * Deg, turn));
                Vec3 dir = Vec3.RotateY(Vel.Flat.Normalized, to);
                var p = new TerrainFollowInput
                {
                    X = Pos.X, Y = Pos.Y, Z = Pos.Z, RadarAlt = agl, VelX = Vel.X, VelY = Vel.Y, VelZ = Vel.Z, DirX = dir.X, DirZ = dir.Z,
                    Hold = Hold, CornerSpeed = Corner, Push = Push,
                };
                if (!Game && Arc)
                {
                    p.TurnDeg = turn;
                    p.TurnRateDeg = LowTurn.TurnRateDeg(speed, Corner, GLimit);
                }
                _path = TerrainFollow.PathAngleDeg(Grid, in p);
                float look = Math.Max(speed, 100f) * 6f * 9f / GLimit;
                _waypoint = Pos + dir * look + Vec3.Up * (look * (float)Math.Tan(_path / Deg));
            }
            float pitch, roll;
            if (Game)
            {
                AutoAim(turn, agl, speed, right, out pitch, out roll);
            }
            else
            {
                var i = new LowTurnInput
                {
                    BodyUp = new Vec3(right.Y, Up.Y, Fwd.Y), RollRateRight = _p, Speed = speed, ClimbDeg = climb, PathDeg = _path, TurnDeg = turn,
                    CornerSpeed = Corner, GLimit = GLimit,
                };
                LowTurn.Step(in i, out pitch, out roll);
            }
            if (Guard)
            {
                Recover(agl, speed, right, bank, ref pitch, ref roll);
            }
            Highest = Math.Max(Highest, agl);
            Lowest = Math.Min(Lowest, agl);
            MeanAgl += (agl - MeanAgl) * Dt / (Now + Dt);
            MaxBank = Math.Max(MaxBank, Math.Abs(bank));
            SettledAgl += (agl - SettledAgl) * Dt / 3f;
            SettledBank += (Math.Abs(bank) - SettledBank) * Dt / 3f;
            if (float.IsNaN(Turned) && Math.Abs(turn) < 10f)
            {
                Turned = Now;
            }
            if (Log != null && Now >= _log)
            {
                _log += 0.5f;
                Log($"{Now:0.0} agl {agl:0} climb {climb:0.0} path {_path:0.0} turn {turn:0} bank {bank:0} v {speed:0} stick {pitch:0.00} {roll:0.00}");
            }
            Fly(pitch, roll, speed, right);
        }

        /// <summary>As <c>Executor.TryAutoAimGroundAvoid</c> with terrain followed.</summary>
        private void Recover(float agl, float speed, Vec3 right, float bank, ref float pitch, ref float roll)
        {
            var p = new TerrainFollowInput
            {
                X = Pos.X, Y = Pos.Y, Z = Pos.Z, RadarAlt = agl, VelX = Vel.X, VelY = Vel.Y, VelZ = Vel.Z, CornerSpeed = Corner,
            };
            Probe(speed);
            float react = Math.Abs(bank) / GroundAvoid.RollRateDeg + GroundAvoid.GOnset;
            var i = new GroundAvoid.AutoAimInput
            {
                Base = new GroundAvoidInput
                {
                    RadarAlt = agl, MinAlt = 62f, Speed = speed, VelY = Vel.Y, BodyUp = new Vec3(right.Y, Up.Y, Fwd.Y), RollRateRight = _p, GLimit = GLimit,
                    ObstacleDist = _obst, ObstacleFacing = _facing, FollowHold = Hold,
                    FollowClearance = TerrainFollow.RecoveryClearance(Grid, in p, react, GroundAvoid.EffectiveG(GLimit)),
                },
                NosePitchDeg = (float)Math.Asin(Math.Max(-1f, Math.Min(1f, Fwd.Y))) * Deg, PitchRateUp = _q, GroundAvoidOn = _guard,
                PathDeg = RecoverAlongPath ? StraightPath(in p) : 0f,
            };
            GroundAvoid.AutoAimResult r = GroundAvoid.ComputeAutoAimRecovery(in i);
            _guard = r.Override;
            if (r.Override)
            {
                pitch = r.Pitch;
                roll = r.Roll;
                Override += Dt;
            }
        }

        private float StraightPath(in TerrainFollowInput p)
        {
            TerrainFollowInput s = p;
            s.Hold = Hold;
            return TerrainFollow.PathAngleDeg(Grid, in s);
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
            for (float d = 10f; d < 6f * speed; d += 20f)
            {
                Vec3 p = Pos + dir * d;
                if (p.Y - 7f < Ground(p.X, p.Z))
                {
                    float gx = (Grid.SampleHeight(p.X + 50f, p.Z) - Grid.SampleHeight(p.X - 50f, p.Z)) / 100f;
                    float gz = (Grid.SampleHeight(p.X, p.Z + 50f) - Grid.SampleHeight(p.X, p.Z - 50f)) / 100f;
                    _obst = d;
                    _facing = Math.Max(0.25f, Math.Min(1f, -Vec3.Dot(dir, new Vec3(-gx, 1f, -gz).Normalized)));
                    return;
                }
            }
        }

        /// <summary><c>AutopilotPlane.AutoAim</c> with followTerrain, aimVelocity and no moving target.</summary>
        private void AutoAim(float turn, float agl, float speed, Vec3 right, out float pitch, out float roll)
        {
            Vec3 want = (_waypoint - Pos).Normalized;
            float num = Math.Abs(turn);
            Vec3 lift = want + Vec3.Up * (1f / Math.Max(num, 5f)) + Vec3.Up * (0.001f * Math.Max(0f, Math.Min(1f, num - 15f)));
            float t = Math.Max(0f, Math.Min(1f, (agl + Vel.Y * 3f - 50f) / 250f));
            float k = Math.Min(1f, speed / Corner);
            float cap = Math.Min(180f, Math.Min(45f + 135f * t, 30f + 150f * k * k));
            Vec3 back = Vel * -1f;
            float err;
            if (cap < 180f)
            {
                float wantBank = Math.Max(-cap, Math.Min(cap, OnAxis(lift, Vec3.Up, back)));
                err = OnAxis(Up, Vec3.Up, back) - wantBank;
            }
            else
            {
                err = OnAxis(Up, lift, back);
            }
            float up = OnAxis(Vel, want, right) * (1f + (0.1f - 1f) * Math.Min(1f, Math.Abs(err) * 0.015f));
            pitch = Math.Max(-1f, Math.Min(1f, Math.Max(-20f, Math.Min(20f, up)) * PitchP + 0.03f * PitchP * (up - _pitchPrev) / Dt));
            roll = Math.Max(-1f, Math.Min(1f, Math.Max(-60f, Math.Min(60f, err)) * RollP - 0.22f * _p));
            _pitchPrev = up;
        }

        /// <summary><c>TargetCalc.GetAngleOnAxis</c>.</summary>
        private static float OnAxis(Vec3 self, Vec3 other, Vec3 axis)
        {
            Vec3 a = Vec3.Cross(axis, self);
            Vec3 b = Vec3.Cross(axis, other);
            float angle = (float)Math.Acos(Math.Max(-1f, Math.Min(1f, Vec3.Dot(a.Normalized, b.Normalized)))) * Deg;
            return Vec3.Dot(axis, Vec3.Cross(a, b)) < 0f ? -angle : angle;
        }

        private void Fly(float pitch, float roll, float speed, Vec3 right)
        {
            float full = BfmStick.MaxPitchRateDeg(speed, Corner, GLimit) / Deg;
            // The game's fly-by-wire: the surface moves at most 2 units per second towards the wanted pitch rate.
            float error = Math.Max(-0.25f, Math.Min(0.25f, -pitch * full - _q));
            _adjust += Math.Max(-2f, Math.Min(2f, error * 10f)) * Dt;
            _adjust = Math.Max(-1f, Math.Min(1f, _adjust));
            _q += (_adjust * 1.2f * full - _q) * (Dt / 0.15f);
            _p += (Math.Max(-1f, Math.Min(1f, roll)) * RollRate / Deg - _p) * (Dt / 0.15f);
            Vec3 f = Fwd + Up * (_q * Dt);
            Vec3 u = Up + (right * _p - Fwd * _q) * Dt;
            Vec3 v = Vel / speed;
            float alpha = -Vec3.Dot(v, Up);
            float beta = -Vec3.Dot(v, right);
            Vec3 lift = Up * (alpha * speed / LiftTau * LiftShare) + right * (beta * speed / LiftTau * BodyLift);
            float n = lift.Length / 9.81f;
            float drag = 7f * (speed / 340f) * (speed / 340f) + 0.16f * n * n * (Corner * Corner) / Math.Max(2500f, speed * speed);
            Vel += (lift + v * (Math.Min(Thrust, drag + (speed < 280f ? 5f : 0f)) - drag) - Vec3.Up * 9.81f) * Dt;
            Pos += Vel * Dt;
            // The tail turns the nose into the wind sideways.
            f += right * (-beta * Dt / 0.5f);
            Fwd = f.Normalized;
            Up = (u - Fwd * Vec3.Dot(u, Fwd)).Normalized;
        }
    }
}
