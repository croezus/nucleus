using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>V52: flies <see cref="LowEvade"/> for a bot with an enemy gun behind it near the ground, from the guns defence and from the dogfight core.</summary>
    internal static class LowDefence
    {
        /// <summary>A pause longer than this begins a new defence, s.</summary>
        private const float Pause = 1f;
        private const string Ridge = "ridge", Open = "open";

        /// <summary>False = not the place, the aircraft or the attacker for it: the jink and the break turn stay.</summary>
        public static bool TryFly(BrainContext c, uint fromId, Vec3 attacker, Vec3 attackerFwd, out Maneuver m)
        {
            m = default;
            PilotBrain b = c.B;
            if (c.Now - b.EvadeAt > Pause)
            {
                b.Evade = default;
            }
            float range = Vec3.Distance(attacker, c.Self);
            bool behind = Geometry.OffNose(c.Self, c.Fwd, attacker) > 90f && Geometry.HisNoseOnUs(attacker, attackerFwd, c.Self) < 45f;
            if (!BrainConfig.DogfightCore || BrainConfig.LowTurns == null || !BrainConfig.LowTurns.Value || !b.Fbw.Known || c.Aircraft.rb == null
                || !LowEvade.Applies(b.Evade.On, TerrainFollower.On, c.RadarAlt, c.Speed, c.Corner, b.Fbw.GLimit, range, behind))
            {
                b.Evade.On = false;
                return false;
            }
            b.EvadeAt = c.Now;
            LowTerrain.Update(c, attacker); // the ground check reads the map
            var inp = new LowEvadeInput
            {
                Now = c.Now,
                Map = Terrain.TerrainMap.Grid,
                Self = c.Self,
                Vel = c.Vel,
                RadarAlt = c.RadarAlt,
                Range = range,
                Corner = c.Corner,
                GLimit = b.Fbw.GLimit,
                Skill = c.Skill,
            };
            Transform t = c.Aircraft.transform;
            Vector3 up = t.InverseTransformDirection(Vector3.up);
            float rollRate = -t.InverseTransformDirection(c.Aircraft.rb.angularVelocity).z;
            int turns = b.Evade.Turns, masked = b.Evade.Masked;
            LowEvade.Step(in inp, new Vec3(up.x, up.y, up.z), rollRate, ref b.Evade, Rng.Main, out float pitch, out float roll);
            m = Maneuver.To(c.Along(c.Vel, 2000f, c.Self.Y), 0f, 2f, c.RadarAlt, false);
            m.Steer = SteerMode.Stick;
            m.OwnRoll = true;
            m.LowPass = true;
            m.Pitch = pitch;
            m.Roll = roll;
            m.Yaw = 0f;
            m.Throttle = 1f;
            m.SpeedTarget = c.MaxSpeed;
            if (b.Evade.Turns != turns)
            {
                var e = TraceEvent.Of(Subsystem.Brain, TraceKind.LowEvade);
                e.A = b.Evade.Masked != masked ? Ridge : Open;
                e.I0 = fromId;
                e.F0 = range;
                e.F1 = c.RadarAlt;
                e.F2 = c.Speed;
                e.F3 = b.Evade.Side * b.Evade.Load;
                e.F4 = b.Evade.Until - c.Now;
                TraceLog.Emit(ref e, c.Bot);
            }
            return true;
        }
    }
}
