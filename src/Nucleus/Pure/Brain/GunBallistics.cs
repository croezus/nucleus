using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Gun lead on the game's bullet model (0.15.6; IL 0.34.6 <c>Gun.Fire</c> / <c>BulletSim.Bullet.TrajectoryTrace</c>): the bullet leaves with the
    /// shooter's whole velocity plus <c>muzzleVelocity</c> along the barrel, then <c>v.y -= 9.81 · gravMult · dt</c> and
    /// <c>v -= |v| · v · dragCoef · dt / muzzleVelocity</c>. Without gravity the path is straight along the launch velocity with
    /// <c>|v|(t) = U / (1 + c U t)</c>, <c>c = dragCoef / muzzleVelocity</c>, so the distance after t is <c>ln(1 + c U t) / c</c>.
    /// Before 0.15.6 the brain led with the muzzle speed plus half its own speed, no drag and a tenth of its own velocity.
    /// </summary>
    public static class GunBallistics
    {
        /// <summary>Time for a bullet launched at <paramref name="speed0"/> to travel <paramref name="distance"/> (vanilla <c>TargetLeadTime</c> shape).</summary>
        public static float TimeOfFlight(float distance, float speed0, float dragCoef, float muzzleVelocity)
        {
            float u = Math.Max(1f, speed0);
            float c = muzzleVelocity > 0f ? Math.Max(0f, dragCoef) / muzzleVelocity : 0f;
            if (c < 1e-7f)
            {
                return distance / u;
            }
            float x = c * distance;
            if (x > 20f)
            {
                return 120f;
            }
            return (float)((Math.Exp(x) - 1.0) / (c * u));
        }

        /// <summary>
        /// The barrel direction (unit) that puts a bullet on the target: the launch velocity <c>U·ê</c> must point at the target's position at
        /// the time of flight (raised by the bullet's drop), and <c>U·ê − ownVel</c> must have the muzzle speed. Target motion is
        /// <c>p + v t + a t² / 2</c>. Iterates on the time of flight.
        /// </summary>
        public static Vec3 Solve(Vec3 muzzlePos, Vec3 ownVel, Vec3 tgtPos, Vec3 tgtVel, Vec3 tgtAcc, float muzzleVelocity, float dragCoef,
            float gravMult, int iterations, out float tof, out Vec3 hitPoint)
        {
            float vm = Math.Max(1f, muzzleVelocity);
            tof = 0f;
            Vec3 e = (tgtPos - muzzlePos).Normalized;
            float u = vm;
            hitPoint = tgtPos;
            for (int i = 0; i < Math.Max(1, iterations); i++)
            {
                hitPoint = tgtPos + tgtVel * tof + tgtAcc * (0.5f * tof * tof);
                Vec3 lift = Vec3.Up * (DropAt(tof, gravMult, dragCoef, vm, u));
                Vec3 los = hitPoint + lift - muzzlePos;
                float d = los.Length;
                if (d < 1f)
                {
                    break;
                }
                e = los / d;
                float ev = Vec3.Dot(e, ownVel);
                float disc = ev * ev - Vec3.Dot(ownVel, ownVel) + vm * vm;
                u = ev + (float)Math.Sqrt(Math.Max(0f, disc));
                tof = TimeOfFlight(d, u, dragCoef, vm);
            }
            Vec3 dir = e * u - ownVel;
            float len = dir.Length;
            return len > 1e-3f ? dir / len : e;
        }

        /// <summary>
        /// <see cref="Solve"/>, then <paramref name="refine"/> corrections on the game's integration: the bullet is flown at the physics step
        /// (<see cref="Simulate"/>), and the miss vector at its closest approach is added to the target offset for the next solve. Takes the
        /// drop under drag and the straight-path approximation out (a 7 g target at 800 m: 4.4 m miss before, under 1 m after).
        /// </summary>
        public static Vec3 SolveRefined(Vec3 muzzlePos, Vec3 ownVel, Vec3 tgtPos, Vec3 tgtVel, Vec3 tgtAcc, float muzzleVelocity, float dragCoef,
            float gravMult, int refine, out float tof, out float miss)
        {
            Vec3 offset = Vec3.Zero;
            Vec3 dir = Solve(muzzlePos, ownVel, tgtPos, tgtVel, tgtAcc, muzzleVelocity, dragCoef, gravMult, 4, out tof, out _);
            miss = Simulate(muzzlePos, ownVel, dir, muzzleVelocity, dragCoef, gravMult, tgtPos, tgtVel, tgtAcc, tof * 2f + 0.2f, out Vec3 missVec, out float tClose);
            Vec3 lastVec = missVec;
            for (int i = 0; i < refine && miss > 0.05f; i++)
            {
                offset = offset + lastVec;
                Vec3 d2 = Solve(muzzlePos, ownVel, tgtPos + offset, tgtVel, tgtAcc, muzzleVelocity, dragCoef, gravMult, 3, out float t2, out _);
                float m2 = Simulate(muzzlePos, ownVel, d2, muzzleVelocity, dragCoef, gravMult, tgtPos, tgtVel, tgtAcc, t2 * 2f + 0.2f, out Vec3 mv2, out float tc2);
                lastVec = mv2;
                if (m2 < miss)
                {
                    dir = d2;
                    miss = m2;
                    tof = tc2;
                }
            }
            return dir;
        }

        /// <summary>
        /// Flies one bullet as <c>BulletSim</c> does (step <see cref="Step"/> s) for up to <paramref name="maxTime"/> s and returns its closest approach
        /// to the moving target, the vector from the bullet to the target at that moment, and the time.
        /// </summary>
        public static float Simulate(Vec3 muzzlePos, Vec3 ownVel, Vec3 dir, float muzzleVelocity, float dragCoef, float gravMult,
            Vec3 tgtPos, Vec3 tgtVel, Vec3 tgtAcc, float maxTime, out Vec3 missVec, out float tClose)
        {
            float vm = Math.Max(1f, muzzleVelocity);
            Vec3 p = muzzlePos;
            Vec3 v = ownVel + dir * vm;
            float best = float.MaxValue;
            missVec = Vec3.Zero;
            tClose = 0f;
            int steps = (int)Math.Min(400f, Math.Max(1f, maxTime / Step));
            for (int i = 1; i <= steps; i++)
            {
                v = new Vec3(v.X, v.Y - Geometry.G * gravMult * Step, v.Z);
                v = v - v * (v.Length * Math.Max(0f, dragCoef) * Step / vm);
                Vec3 next = p + v * Step;
                float t = i * Step;
                Vec3 target = tgtPos + tgtVel * t + tgtAcc * (0.5f * t * t);
                Vec3 seg = next - p;
                float s = Math.Max(0f, Math.Min(1f, Vec3.Dot(target - p, seg) / Math.Max(1e-6f, Vec3.Dot(seg, seg))));
                Vec3 m = target - (p + seg * s);
                float len = m.Length;
                if (len < best)
                {
                    best = len;
                    missVec = m;
                    tClose = t - Step * (1f - s);
                }
                else if (len > best + 50f)
                {
                    break; // past the target and opening
                }
                p = next;
            }
            return best;
        }

        /// <summary>The physics step the simulation uses (the game's fixed step).</summary>
        public const float Step = 0.02f;

        /// <summary>
        /// The bullet's drop below its straight path after t: <c>g · gravMult · t² / 2</c>, increased for drag (the drop's own speed also decays):
        /// with <c>k = c U</c>, the drop of a gravity term under linearised drag ≈ <c>g t² / 2 · (1 + k t / 3)</c>.
        /// </summary>
        public static float DropAt(float t, float gravMult, float dragCoef, float muzzleVelocity, float speed0)
        {
            float k = muzzleVelocity > 0f ? Math.Max(0f, dragCoef) / muzzleVelocity * speed0 : 0f;
            return 0.5f * Geometry.G * gravMult * t * t * (1f + k * t / 3f);
        }
    }
}
