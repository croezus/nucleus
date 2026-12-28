using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>What the pilot wants now; exactly one, in this order of precedence.</summary>
    public enum DogfightIntent : byte
    {
        None,
        /// <summary>He is behind us and can bring his gun on.</summary>
        Survive,
        /// <summary>The nose can be brought on him inside gun range.</summary>
        Shoot,
        /// <summary>The nose can be brought on him, he is out of gun range.</summary>
        Chase,
        /// <summary>He is inside our turning circle or behind the wing line: turn first.</summary>
        Manoeuvre,
        /// <summary>Past a slow target: distance and height for the next attack.</summary>
        Extend,
    }

    /// <summary>How the intent is flown.</summary>
    public enum DogfightMove : byte
    {
        None,
        Pursuit,
        Break,
        DiveTurn,
        RegainSpeed,
        OneCircle,
        TwoCircle,
        Slice,
        Vertical,
        YoYo,
        Away,
        /// <summary>V56: brake in front of an attacker who comes in too fast (<see cref="OvershootTrap"/>).</summary>
        ForceOvershoot,
    }

    public static class DogfightNames
    {
        private static readonly string[] Intents = { "none", "survive", "shoot", "chase", "manoeuvre", "extend" };
        private static readonly string[] Moves =
        {
            "none", "pursuit", "break", "dive_turn", "regain_speed", "one_circle", "two_circle", "slice", "vertical", "yo_yo", "away", "force_overshoot",
        };

        public static string Intent(DogfightIntent i) => (int)i < Intents.Length ? Intents[(int)i] : "?";

        public static string Move(DogfightMove m) => (int)m < Moves.Length ? Moves[(int)m] : "?";
    }

    public struct DogfightInput
    {
        public float Now;
        public Vec3 Self;
        public Vec3 Vel;
        public Vec3 Fwd;
        public float Speed;
        public float RadarAlt;
        public float MinAlt;
        public float Corner;
        public float MaxSpeed;
        public float GLimit;
        public bool HasTvc;

        public Vec3 HisPos;
        public Vec3 HisVel;
        public Vec3 HisFwd;

        /// <summary>Our gun's range and muzzle speed; range 0 = no gun or no rounds.</summary>
        public float GunRange;
        public float GunMuzzle;
        public float HisGunRange;
        /// <summary>His height over the ground under him, m; 0 = unknown, then taken over the ground under us.</summary>
        public float HisRadarAlt;
        /// <summary>Distance to the ground along the flight path, m; 0 or infinite = none in sight.</summary>
        public float ObstacleDist;
        /// <summary>V50: <see cref="LowRoom.Sink"/> of the terrain map ahead; used when <see cref="MapKnown"/>.</summary>
        public float MapSink;
        public bool MapKnown;

        /// <summary>The pass at a slow target (<see cref="Bfm.NextSlow"/>).</summary>
        public SlowPhase Slow;
        /// <summary>V54: speed he is about to lose (<see cref="BrakeWatch.Loss"/>), m/s.</summary>
        public float HisLoss;
        /// <summary>V56: the pilot, a roll in [0, 1) and no other enemy near (default: never), for <see cref="OvershootTrap"/>.</summary>
        public float Skill;
        public float Dice;
        public bool Alone;
    }

    public struct DogfightState
    {
        public DogfightIntent Intent;
        public DogfightMove Move;
        public float MoveSince;
        /// <summary>No yo-yo before this time.</summary>
        public float YoYoAfter;
        /// <summary>The passivity guard: best angle to the aim point, since when, and pure pursuit is forced until.</summary>
        public float GuardAngle;
        public float GuardSince;
        public float PursueUntil;
        public bool Started;
        /// <summary>V41: too slow to turn: speed first.</summary>
        public bool Regain;
        /// <summary>V56.</summary>
        public OvershootTrap Trap;
    }

    public struct DogfightPlan
    {
        public DogfightIntent Intent;
        public DogfightMove Move;
        public Vec3 Point;
        /// <summary>Lowest global height the point was allowed, m.</summary>
        public float FloorY;
        public float SpeedTarget;
        public float Effort;
        public bool HighAoa;
        public bool KillPull;
        public bool Airbrake;
        public bool LeadRate;
        public bool Unload;
        /// <summary>A shallow gun pass at a low target: the ground override uses <see cref="GroundAvoid.LowPassFloor"/>.</summary>
        public bool LowPass;
    }

    /// <summary>
    /// V38: the decisions of a dogfight, attack first. Replaces the branches of <see cref="Bfm"/>, whose distances were multiples of a fixed
    /// 1700 m turn radius: on 2026-12-25 (152315) a KR-67 flew 35 s level above a slow player with the throttle closed.
    /// </summary>
    public static class Dogfight
    {
        /// <summary>Share of the gun's range the bot fires from (vanilla <c>UseFixedGuns</c>: 0.7).</summary>
        public const float FireShare = 0.7f;

        /// <summary>He is slow below this share of his corner speed: passes instead of matching his speed (was 0.5: 75 m/s).</summary>
        public const float SlowEnter = 0.75f;
        public const float SlowExit = 0.9f;

        /// <summary>Share of the G limit a held turn has.</summary>
        private const float GShare = 0.9f;

        /// <summary>Longest yo-yo, and the pause after one, s.</summary>
        private const float YoYoSeconds = 4f;
        private const float YoYoPause = 6f;

        /// <summary>V55: a yo-yo only when he would be passed within this time, s: at 620 m and 22 m/s it only took the nose from 16 to 51 deg off him
        /// (195559 t 99.6).</summary>
        private const float YoYoTime = 5f, YoYoClosure = 20f;

        /// <summary>Behind him with no gain of <see cref="GuardGain"/> degrees for this long: straight at him, s.</summary>
        private const float GuardSeconds = 5f;
        private const float GuardGain = 3f;

        /// <summary>V43: behind him inside this range the pursuit goes down to his height, m.</summary>
        private const float FollowRange = 2500f;

        /// <summary>Height over him from which the bot does not go up any more, m.</summary>
        private const float MaxAbove = 350f;

        /// <summary>A manoeuvre is held at least this long, s.</summary>
        private const float HoldSeconds = 2f;

        /// <summary>The turn radius that can be flown now, m: below corner speed the lift, above it the G limit.</summary>
        public static float RadiusNow(float speed, float corner, float gLimit)
        {
            float v = Math.Max(speed, corner);
            return Math.Max(200f, v * v / (GShare * Math.Max(3f, gLimit) * 9.81f));
        }

        /// <summary>Distance held behind him, m. V48: 800 m (V43) gave the bullets a second of flight, in which a jinking player is somewhere else: 302 rounds
        /// past him at 870-1355 m (192316).</summary>
        public const float StandOff = 450f;
        /// <summary>Low over hills without a terrain map (V43): close behind him the bot does not keep him in sight over the crests.</summary>
        private const float BlindStandOff = 800f, BlindBelow = 400f;

        /// <summary>The distance to hold; <paramref name="hisRadarAlt"/> 0 = not known.</summary>
        public static float HoldRange(bool mapKnown, float hisRadarAlt) => mapKnown || hisRadarAlt > BlindBelow ? StandOff : BlindStandOff;

        /// <summary>
        /// Speed for an attack: full power far away, about 80 m/s of closure at the edge of gun range (12 s of shooting), none at <see cref="StandOff"/>.
        /// Never below corner speed: a slower target gets passes, not a slow bot beside it.
        /// </summary>
        /// <remarks>V54: <paramref name="hisLoss"/> = speed he is about to lose: the throttle goes back with his, not 3 s later.</remarks>
        public static float AttackSpeed(float range, float hisSpeed, float corner, float maxSpeed, float hold, float hisLoss = 0f)
        {
            return Math.Min(maxSpeed, Math.Max(corner, hisSpeed - hisLoss + Math.Max(-30f, (range - hold) / (range < hold ? 6f : 12f))));
        }

        /// <summary>Speed of a break or a jink, share of corner speed (V45, V20).</summary>
        public const float BreakSpeedShare = 1.4f;

        /// <summary>V21: beyond this range, or with the range opening faster than this, he runs: speed, not the turn, m and m/s.</summary>
        private const float CircleRange = 1500f, CircleOpening = 60f;

        /// <summary>
        /// V21: the point is inside our turning circle: no faster than the speed whose circle reaches it (chord = 2 R sin), and 1.1 of corner at least.
        /// 172826 t 34-44: 235-260 m/s behind a turning target, 7 G, the nose 37 to 53 deg off for 10 s.
        /// </summary>
        public static float CircleSpeed(float wanted, float range, float leadOffDeg, float closure, float corner, float gLimit)
        {
            if (corner <= 1f || range > CircleRange || closure < -CircleOpening || leadOffDeg < ShotOff)
            {
                return wanted;
            }
            float radius = range / (2f * Sin(Math.Min(90f, leadOffDeg)));
            float speed = (float)Math.Sqrt(GShare * Math.Max(3f, gLimit) * 9.81f * radius);
            return Math.Min(wanted, Math.Max(1.1f * corner, speed));
        }

        /// <summary>May a new jink begin? Below 0.8 of corner speed each one costs speed that does not come back.</summary>
        public static bool JinkAllowed(float speed, float corner, float sinceLast) => corner <= 1f || speed >= 0.8f * corner || sinceLast >= 6f;

        public static DogfightPlan Step(in DogfightInput inp, ref DogfightState st)
        {
            var g = new Look(in inp);
            if (!st.Started)
            {
                st = new DogfightState { Started = true, GuardAngle = float.MaxValue, GuardSince = inp.Now };
            }
            DogfightPlan p;
            st.Regain = TooSlow(inp.Speed, inp.Corner, st.Regain);
            bool trap = st.Trap.Step(new OvershootInput
            {
                Now = inp.Now, Range = g.Range, Closure = g.Closure, Ata = g.OffNose, HisAta = g.HisAta, Speed = inp.Speed, HisSpeed = g.HisSpeed, Corner = inp.Corner,
                RadarAlt = inp.RadarAlt, MinAlt = inp.MinAlt, Alone = inp.Alone, Skill = inp.Skill, Dice = inp.Dice,
            });
            if (g.OffNose > 90f && g.HisAta < 45f && g.Range < Math.Max(2000f, inp.HisGunRange))
            {
                p = Survive(in inp, in g, trap);
            }
            else if (st.Regain && g.LeadOff >= ShotOff)
            {
                p = Regain(in inp);
            }
            else if (inp.Slow == SlowPhase.Extend)
            {
                p = Extend(in inp, in g);
            }
            else if (g.LeadOff < 90f && g.Range > 2f * g.Radius * Sin(g.LeadOff))
            {
                p = Attack(in inp, in g);
            }
            else
            {
                p = Turn(in inp, in g, ref st);
            }
            Guard(in inp, in g, ref st, ref p);
            ClimbLimit(in inp, in g, ref p);
            if (p.Move != st.Move)
            {
                if (st.Move == DogfightMove.YoYo)
                {
                    st.YoYoAfter = inp.Now + YoYoPause;
                }
                st.Move = p.Move;
                st.MoveSince = inp.Now;
            }
            st.Intent = p.Intent;
            Floor(in inp, in g, ref p);
            return p;
        }

        /// <summary>The point the nose goes to: in gun range the bullet's lead, outside it the way we fly (also for <c>leadOff</c> in the trace).</summary>
        public static Vec3 LeadTo(Vec3 self, Vec3 vel, Vec3 hisPos, Vec3 hisVel, float gunRange, float gunMuzzle) =>
            gunRange > 0f && Vec3.Distance(self, hisPos) <= FireShare * gunRange
                ? Geometry.Lead(self, hisPos, hisVel - vel, Math.Max(300f, gunMuzzle), 4f)
                : Geometry.Lead(self, hisPos, hisVel, Math.Max(vel.Length, 150f), 8f);

        /// <summary>The geometry the choices read.</summary>
        private readonly struct Look
        {
            public readonly float Range, OffNose, HisAta, HisSpeed, Closure, Radius, LeadOff, Hold;
            public readonly Vec3 LeadPoint;

            public Look(in DogfightInput inp)
            {
                Range = Vec3.Distance(inp.Self, inp.HisPos);
                Hold = HoldRange(inp.MapKnown, inp.HisRadarAlt);
                OffNose = Geometry.OffNose(inp.Self, inp.Fwd, inp.HisPos);
                HisAta = Geometry.HisNoseOnUs(inp.HisPos, inp.HisFwd, inp.Self);
                HisSpeed = inp.HisVel.Length;
                Closure = Geometry.Closure(inp.Self, inp.Vel, inp.HisPos, inp.HisVel);
                Radius = RadiusNow(inp.Speed, inp.Corner, inp.GLimit);
                // In gun range the bullet's lead (it inherits our speed), outside it the way we fly.
                LeadPoint = LeadTo(inp.Self, inp.Vel, inp.HisPos, inp.HisVel, inp.GunRange, inp.GunMuzzle);
                LeadOff = Geometry.OffNose(inp.Self, inp.Fwd, LeadPoint);
            }
        }

        /// <summary>V41: turn into him with speed, come down for speed without it.</summary>
        private static DogfightPlan Survive(in DogfightInput inp, in Look g, bool trap)
        {
            Vec3 flat = FlatDir(in inp);
            Vec3 right = Vec3.Cross(Vec3.Up, flat).Normalized;
            float side = Vec3.Dot(right, inp.HisPos - inp.Self) >= 0f ? 1f : -1f;
            if (trap)
            {
                return new DogfightPlan
                {
                    Intent = DogfightIntent.Survive, Move = DogfightMove.ForceOvershoot, Point = inp.Self + Vec3.RotateY(flat, side * 110f) * (1.5f * g.Radius),
                    SpeedTarget = 0.8f * inp.Corner, Effort = 2f, HighAoa = true, Airbrake = true,
                };
            }
            if (inp.Speed >= 0.8f * inp.Corner)
            {
                return new DogfightPlan
                {
                    Intent = DogfightIntent.Survive, Move = DogfightMove.Break, Point = inp.Self + Vec3.RotateY(flat, side * 110f) * (1.5f * g.Radius),
                    SpeedTarget = BreakSpeedShare * inp.Corner, Effort = 2f, HighAoa = true, // V45: 1.1 cut the throttle from 330 to 204 m/s (160002 t 21-28)
                };
            }
            return new DogfightPlan
            {
                // Still a turn: straight and level in front of his gun is the worst of all.
                Intent = DogfightIntent.Survive, Move = DogfightMove.DiveTurn,
                Point = inp.Self + Vec3.RotateY(flat, side * 60f) * 1000f + Vec3.Up * -400f,
                SpeedTarget = 1.3f * inp.Corner, Effort = 1f,
            };
        }

        /// <summary>
        /// V41: below 0.7 of corner speed thrust does not cover a hard turn (154543: 129 to 67 m/s at full throttle), so speed comes first, up to 0.85.
        /// </summary>
        public static bool TooSlow(float speed, float corner, bool before) => corner > 1f && speed < (before ? 0.85f : 0.7f) * corner;

        private static DogfightPlan Regain(in DogfightInput inp)
        {
            bool room = inp.RadarAlt > inp.MinAlt + GroundAvoid.ChaseFloor + 500f;
            return new DogfightPlan
            {
                Intent = DogfightIntent.Manoeuvre, Move = DogfightMove.RegainSpeed, Point = inp.Self + FlatDir(in inp) * 2500f + Vec3.Up * -500f,
                SpeedTarget = inp.MaxSpeed, Effort = 1f, Unload = room,
            };
        }

        /// <summary>V39: past a slow target.</summary>
        private static DogfightPlan Extend(in DogfightInput inp, in Look g)
        {
            Vec3 flat = FlatDir(in inp);
            Vec3 toHim = (inp.HisPos - inp.Self).Flat.Normalized;
            // Not far above a low target: the next pass would be a dive that the pull-out ends early.
            // V25: under one out of reach speed comes first (173751 t 94-113: 1050 m of climb at 1.05-1.16 of corner, then his nose was on the bot).
            float climbFrom = Bfm.ExtendClimbShare(inp.Speed, inp.Corner, inp.HisPos.Y - inp.Self.Y) * inp.Corner;
            float up = inp.Speed > climbFrom && inp.Self.Y < inp.HisPos.Y + MaxAbove ? 500f : 0f;
            Vec3 dir = toHim * -1f;
            if (Vec3.Dot(flat, toHim) > -0.3f)
            {
                // Still going his way: past him on the side the nose is on already.
                Vec3 right = Vec3.Cross(Vec3.Up, toHim).Normalized;
                float side = Vec3.Dot(right, flat), nose = Vec3.Dot(right, inp.HisFwd);
                if (g.HisAta < 60f && Math.Abs(side) < 0.35f && Math.Abs(nose) > 0.05f)
                {
                    side = -nose; // V53: not across his nose
                }
                dir = flat + right * (side >= 0f ? 0.5f : -0.5f);
            }
            return new DogfightPlan
            {
                Intent = DogfightIntent.Extend, Move = DogfightMove.Away,
                Point = inp.Self + dir.Normalized * 2500f + Vec3.Up * up, SpeedTarget = 1.5f * inp.Corner, Effort = 1f,
            };
        }

        /// <summary>V38: at the lead point, whatever else could be flown.</summary>
        private static DogfightPlan Attack(in DogfightInput inp, in Look g)
        {
            bool shoot = inp.GunRange > 0f && g.Range <= FireShare * inp.GunRange;
            bool behind = g.HisAta > 90f;
            return new DogfightPlan
            {
                Intent = shoot ? DogfightIntent.Shoot : DogfightIntent.Chase,
                Move = DogfightMove.Pursuit,
                Point = g.LeadPoint,
                SpeedTarget = behind ? AttackSpeed(g.Range, g.HisSpeed, inp.Corner, inp.MaxSpeed, g.Hold, inp.HisLoss) : 1.4f * inp.Corner,
                Effort = shoot ? 2f : 1.5f,
                KillPull = shoot && g.LeadOff > 12f && inp.Speed > 0.7f * inp.Corner,
                HighAoa = shoot && g.LeadOff > 12f && inp.Speed > 0.7f * inp.Corner,
                Airbrake = Overtaking(g.Range, g.Closure, inp.Speed, inp.Corner, g.Hold, inp.HisLoss) && behind,
                LeadRate = true,
                LowPass = shoot,
            };
        }

        /// <summary>Speed a fighter loses with the throttle closed and the brake out, m/s².</summary>
        private const float BrakeDecel = 12f;

        /// <summary>The only reasons to brake: about to fly past him, or drifting in under <see cref="StandOff"/> (V43), with speed to spare. V54: he
        /// brakes: also when the closure that comes cannot be taken off in the room left.</summary>
        public static bool Overtaking(float range, float closure, float speed, float corner, float hold, float hisLoss = 0f) =>
            (hisLoss > 0f && speed > 1.15f * corner && closure + hisLoss > 0f
                && (closure + hisLoss) * (closure + hisLoss) > 2f * BrakeDecel * Math.Max(1f, range - 0.6f * hold))
            || (range < 450f && closure > 60f && speed > 1.15f * corner) || (range < 0.8f * hold && closure > 5f && speed > 1.05f * corner);

        /// <summary>V40: the nose cannot be brought on: which turn.</summary>
        private static DogfightPlan Turn(in DogfightInput inp, in Look g, ref DogfightState st)
        {
            float e = inp.Corner > 1f ? inp.Speed / inp.Corner : 1f;
            bool behind = g.HisAta > 90f && g.OffNose < 90f;
            DogfightMove move;
            bool held = st.Intent == DogfightIntent.Manoeuvre && inp.Now - st.MoveSince < HoldSeconds;
            bool yoyo = st.Move == DogfightMove.YoYo && held || (st.Move == DogfightMove.YoYo ? inp.Now - st.MoveSince < YoYoSeconds : inp.Now >= st.YoYoAfter);
            float drop = 0.35f * g.Radius;
            bool room = inp.RadarAlt > inp.MinAlt + GroundAvoid.ChaseFloor + drop + 100f;
            if (behind)
            {
                // V45: only to stay behind him: not while he draws away, not from above him (160002 t 78, 91: throttle closed at -103 m/s).
                move = yoyo && g.Closure > YoYoClosure && g.Range < YoYoTime * g.Closure && inp.Self.Y < inp.HisPos.Y + 50f && e > 1.15f && inp.Speed > g.HisSpeed + 15f && g.Range < 2f * g.Radius ? DogfightMove.YoYo : DogfightMove.Pursuit;
            }
            else if (held && st.Move >= DogfightMove.OneCircle && st.Move <= DogfightMove.Vertical)
            {
                move = st.Move;
            }
            else if (e > 1.3f && inp.Speed > g.HisSpeed + 25f && inp.Self.Y < inp.HisPos.Y + MaxAbove)
            {
                move = DogfightMove.Vertical;
            }
            else if (g.Range < 2f * g.Radius && e < 1.05f && g.HisSpeed <= inp.Speed + 25f)
            {
                move = DogfightMove.OneCircle;
            }
            else if (e < 0.95f && room)
            {
                move = DogfightMove.Slice;
            }
            else
            {
                move = DogfightMove.TwoCircle;
            }
            var p = new DogfightPlan { Intent = DogfightIntent.Manoeuvre, Move = move, Point = inp.HisPos, Effort = 1.5f, LeadRate = true };
            switch (move)
            {
                case DogfightMove.YoYo:
                    p.Point = inp.HisPos - inp.HisFwd.Flat.Normalized * (0.4f * g.Radius) + Vec3.Up * (0.35f * g.Radius);
                    p.SpeedTarget = Math.Max(inp.Corner, g.HisSpeed);
                    p.LeadRate = false;
                    break;
                case DogfightMove.Pursuit:
                    p.SpeedTarget = CircleSpeed(AttackSpeed(g.Range, g.HisSpeed, inp.Corner, inp.MaxSpeed, g.Hold, inp.HisLoss),
                        g.Range, g.LeadOff, g.Closure, inp.Corner, inp.GLimit);
                    p.Effort = g.Range < 1200f ? 2f : 1.5f;
                    p.KillPull = g.Range < 1200f && g.OffNose > 12f && g.OffNose < 55f && e > 0.7f;
                    p.HighAoa = p.KillPull;
                    p.Airbrake = Overtaking(g.Range, g.Closure, inp.Speed, inp.Corner, g.Hold, inp.HisLoss);
                    break;
                case DogfightMove.OneCircle:
                    p.SpeedTarget = 0.9f * inp.Corner;
                    p.Effort = 2f;
                    p.HighAoa = g.Range < 900f && e > 0.7f;
                    break;
                case DogfightMove.Slice:
                    p.Point = p.Point + Vec3.Up * -drop;
                    p.SpeedTarget = 1.2f * inp.Corner;
                    break;
                case DogfightMove.Vertical:
                    p.Point = inp.Self + (inp.HisPos - inp.Self).Flat.Normalized * (0.6f * g.Radius) + Vec3.Up * (1.2f * g.Radius);
                    p.SpeedTarget = 1.3f * inp.Corner;
                    p.Effort = 2f;
                    p.LeadRate = false;
                    break;
                default:
                    p.SpeedTarget = 1.25f * inp.Corner; // 1.15 closed the throttle for 41 % of the turn
                    break;
            }
            return p;
        }

        /// <summary>Behind him and the nose does not come on: no curve any more, straight at him.</summary>
        private static void Guard(in DogfightInput inp, in Look g, ref DogfightState st, ref DogfightPlan p)
        {
            bool watch = g.HisAta > 90f && g.OffNose > 10f && (p.Intent == DogfightIntent.Manoeuvre || p.Intent == DogfightIntent.Chase);
            if (!watch || g.OffNose < st.GuardAngle - GuardGain)
            {
                st.GuardAngle = watch ? g.OffNose : float.MaxValue;
                st.GuardSince = inp.Now;
            }
            else if (inp.Now - st.GuardSince > GuardSeconds)
            {
                st.PursueUntil = inp.Now + GuardSeconds;
                st.GuardAngle = g.OffNose;
                st.GuardSince = inp.Now;
            }
            if (watch && inp.Now < st.PursueUntil && p.Move != DogfightMove.RegainSpeed)
            {
                p.Move = DogfightMove.Pursuit;
                p.Point = inp.HisPos;
                p.SpeedTarget = CircleSpeed(AttackSpeed(g.Range, g.HisSpeed, inp.Corner, inp.MaxSpeed, g.Hold, inp.HisLoss),
                    g.Range, g.LeadOff, g.Closure, inp.Corner, inp.GLimit);
                p.Effort = 2f;
                p.LeadRate = true;
            }
        }

        /// <summary>
        /// V41: without speed the bot does not pull up after him: any climb from corner speed, none at 0.8 of it. A shot that is nearly on is
        /// worth the speed.
        /// </summary>
        private static void ClimbLimit(in DogfightInput inp, in Look g, ref DogfightPlan p)
        {
            if (p.Intent != DogfightIntent.Shoot || g.LeadOff >= ShotOff)
            {
                p.Point.Y = Math.Min(p.Point.Y, ClimbTop(inp.Self, p.Point, inp.Speed, inp.Corner));
            }
        }

        /// <summary>Off the lead point by less than this the shot is worth a climb without speed, deg.</summary>
        public const float ShotOff = 15f;

        /// <summary>Highest global height of a point the bot may pull to at this speed, m.</summary>
        public static float ClimbTop(Vec3 self, Vec3 point, float speed, float corner)
        {
            if (corner <= 1f || speed >= corner)
            {
                return float.MaxValue;
            }
            return self.Y + Clamp((speed / corner - 0.8f) / 0.2f, 0f, 1f) * (point - self).Flat.Length;
        }

        /// <summary>V39: how low the point may lie: near gun range down to the aircraft's minimum, in a shot the ground override alone decides.</summary>
        private static void Floor(in DogfightInput inp, in Look g, ref DogfightPlan p)
        {
            bool shoot = p.Intent == DogfightIntent.Shoot;
            if (shoot || (p.Move == DogfightMove.Pursuit && g.HisAta > 90f && g.Range < FollowRange && g.OffNose < 90f))
            {
                // V43: behind him down to his height (155619 t 43-54: level 250 m above him, nose 9 deg off, for 12 s). V44: no steeper than the
                // ground override lets it.
                float his = inp.HisRadarAlt > 0f ? inp.HisRadarAlt : inp.RadarAlt + inp.HisPos.Y - inp.Self.Y;
                Vec3 raised = GroundAvoid.LowPassAim(inp.Self, p.Point, inp.RadarAlt, inp.Speed, inp.GLimit,
                    shoot ? GroundAvoid.LowPassFloor : GroundAvoid.FollowFloor(his, inp.MinAlt), inp.ObstacleDist, inp.MapKnown ? inp.MapSink : float.NaN);
                p.FloorY = raised.Y;
                p.Point = raised;
                p.LowPass = true;
                return;
            }
            Vec3 to = p.Point - inp.Self;
            p.FloorY = inp.Self.Y + GroundAvoid.LowestAim(inp.RadarAlt, inp.MinAlt, inp.Speed, inp.GLimit, to.Flat.Length,
                Geometry.OffNose(inp.Self, inp.Fwd, p.Point));
            if (p.Point.Y < p.FloorY)
            {
                // Below the floor without speed: a shallow climb, the pull to the floor would stall.
                p.Point.Y = Math.Min(p.FloorY, Math.Max(ClimbTop(inp.Self, p.Point, inp.Speed, inp.Corner), inp.Self.Y + 0.08f * to.Flat.Length));
            }
        }

        private static Vec3 FlatDir(in DogfightInput inp)
        {
            Vec3 d = inp.Vel.Flat.Normalized;
            return d.SqrLength < 0.5f ? inp.Fwd.Flat.Normalized : d;
        }

        private static float Sin(float deg) => (float)Math.Sin(deg * Math.PI / 180.0);

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
