using System;
using Nucleus.Pure.Brain;

namespace Nucleus.Tests
{
    /// <summary>
    /// A coarse duel for <see cref="Dogfight"/>: the bot is a point mass with a lift limit, thrust, drag and the ground override; the
    /// opponent follows a script. It shows a bot that does not attack or hits the ground, not how strong it is.
    /// </summary>
    public sealed class DuelSim
    {
        public const float Dt = 0.05f;
        public const float Corner = 165f;
        public const float GLimit = 9f;
        public const float MinAlt = 62f;
        public const float GunRange = 1965f;

        public Vec3 Pos;
        public Vec3 Vel;
        public Vec3 HisPos;
        public Vec3 HisVel;
        public float HisCorner = 150f;
        /// <summary>V56: roll 1 = no braking in front of him.</summary>
        public float Skill = 3.5f;
        public float Dice = 1f;
        /// <summary>One line per second, to read a failed duel.</summary>
        public Action<string> Log;

        public float Now;
        public float FirstShot = float.NaN;
        public float ShotSeconds;
        public float LowestAlt = float.MaxValue;
        public float SlowSeconds;
        /// <summary>Longest time behind him with the nose more than 10° off and not coming on, s.</summary>
        public float LongestPassive;
        public bool SawIntent(DogfightIntent i) => (_intents & (1 << (int)i)) != 0;
        public bool SawMove(DogfightMove m) => (_moves & (1 << (int)m)) != 0;

        private int _intents;
        private int _moves;
        private DogfightState _state;
        private SlowPhase _slow;
        private float _passiveSince = float.NaN;
        private float _passiveBest;
        private Vec3 _wantBefore;

        /// <summary>Runs the duel; <paramref name="script"/> returns the opponent's new velocity from (time, position, velocity).</summary>
        public DuelSim Run(float seconds, Func<float, Vec3, Vec3, Vec3> script)
        {
            int n = (int)(seconds / Dt);
            for (int i = 0; i < n; i++)
            {
                HisVel = script(Now, HisPos, HisVel);
                HisPos += HisVel * Dt;
                StepBot();
                Now += Dt;
            }
            return this;
        }

        private void StepBot()
        {
            float speed = Vel.Length;
            Vec3 fwd = Vel.Normalized;
            Vec3 hisFwd = HisVel.Normalized;
            float range = Vec3.Distance(Pos, HisPos);
            float ata = Geometry.OffNose(Pos, fwd, HisPos);
            float hisAta = Geometry.HisNoseOnUs(HisPos, hisFwd, Pos);
            float closure = Geometry.Closure(Pos, Vel, HisPos, HisVel);
            var s = new BfmSituation
            {
                Range = range, Ata = ata, HisAta = hisAta, OwnSpeed = speed, HisSpeed = HisVel.Length, Corner = Corner, Closure = closure,
                HeightDiff = HisPos.Y - Pos.Y, RadarAlt = Pos.Y, TurnRadius = Dogfight.RadiusNow(speed, Corner, GLimit),
            };
            _slow = Bfm.NextSlow(_slow, in s, HisCorner, Dogfight.SlowEnter, Dogfight.SlowExit);
            var inp = new DogfightInput
            {
                Now = Now, Self = Pos, Vel = Vel, Fwd = fwd, Speed = speed, RadarAlt = Pos.Y, MinAlt = MinAlt, Corner = Corner, MaxSpeed = 420f,
                GLimit = GLimit, HisPos = HisPos, HisVel = HisVel, HisFwd = hisFwd, GunRange = GunRange, GunMuzzle = 1000f, HisGunRange = 1800f,
                Slow = _slow, Skill = Skill, Dice = Dice, Alone = true,
            };
            DogfightPlan p = Dogfight.Step(in inp, ref _state);
            _intents |= 1 << (int)p.Intent;
            _moves |= 1 << (int)p.Move;

            Vec3 lead = Geometry.Lead(Pos, HisPos, HisVel - Vel, 1000f, 4f);
            float off = Vec3.Angle(fwd, lead - Pos);
            if (range <= Dogfight.FireShare * GunRange && range > 100f && off < 1.5f)
            {
                ShotSeconds += Dt;
                if (float.IsNaN(FirstShot))
                {
                    FirstShot = Now;
                }
            }
            if (Log != null && (int)Now != (int)(Now - Dt))
            {
                Log($"{Now:0} {DogfightNames.Intent(p.Intent)}/{DogfightNames.Move(p.Move)} slow {_slow} r {range:0} cl {closure:0} ata {ata:0} off {off:0.0} hisAta {hisAta:0} v {speed:0} alt {Pos.Y:0} floor {p.FloorY:0} his {HisVel.Length:0}");
            }
            LowestAlt = Math.Min(LowestAlt, Pos.Y);
            SlowSeconds += speed < 0.7f * Corner ? Dt : 0f;
            Passive(hisAta > 100f && ata < 90f && ata > 10f && p.Intent != DogfightIntent.Extend, ata);
            Fly(in p, speed, fwd);
        }

        private void Passive(bool behind, float ata)
        {
            if (!behind || float.IsNaN(_passiveSince) || ata < _passiveBest - 3f)
            {
                _passiveSince = behind ? Now : float.NaN;
                _passiveBest = ata;
                return;
            }
            LongestPassive = Math.Max(LongestPassive, Now - _passiveSince);
        }

        private void Fly(in DogfightPlan p, float speed, Vec3 fwd)
        {
            float lift = GLimit * Math.Min(1f, speed * speed / (Corner * Corner));
            Vec3 want = (p.Point - Pos).Normalized;
            float ang = Vec3.Angle(fwd, want);
            // The lead rate of the game's stick (V2): the pull that keeps up with the moving point.
            float rate = p.LeadRate && _wantBefore.SqrLength > 0.5f ? Math.Min(60f, Vec3.Angle(_wantBefore, want) / Dt) : 0f;
            _wantBefore = want;
            float n = p.Unload ? 0.3f : Math.Min(lift * Math.Min(1f, p.Effort), lift * ang / 12f + rate / 57.3f * speed / 9.81f);
            float recovery = GroundAvoid.RecoveryAltitude(MinAlt, speed, Vel.Y, GLimit, p.LowPass);
            if (Vel.Y < -1f && Pos.Y + Vel.Y * 0.7f < recovery)
            {
                want = (Vel.Flat.Normalized + Vec3.Up * 0.3f).Normalized;
                ang = Vec3.Angle(fwd, want);
                n = Math.Min(5f, lift);
            }
            float turn = Math.Min(ang, n * 9.81f / Math.Max(30f, speed) * 57.3f * Dt);
            Vec3 dir = ang < 0.01f ? want : (fwd + (want - fwd * Vec3.Dot(fwd, want)).Normalized * (float)Math.Tan(turn / 57.3f)).Normalized;
            float throttle = p.SpeedTarget <= 0f || speed < p.SpeedTarget ? 1f : speed > p.SpeedTarget + 10f ? 0f : 0.5f;
            float drag = 7f * (speed / 340f) * (speed / 340f) + 0.16f * n * n * (Corner * Corner) / Math.Max(2500f, speed * speed)
                + (p.Airbrake ? 8f : 0f);
            speed = Math.Max(40f, speed + (13f * throttle - drag - 9.81f * dir.Y) * Dt);
            Vel = dir * speed;
            Pos += Vel * Dt;
        }
    }
}
