using Nucleus.Pure.Brain;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>V50: runs <see cref="LowRoom"/> on the terrain map for a bot in a dogfight: how steeply it may go down ahead.</summary>
    internal static class LowTerrain
    {
        private const float Interval = 0.1f;

        /// <summary>Refreshes <see cref="PilotBrain.MapSink"/> for a target at <paramref name="his"/>; false = no map, the rules by radar altitude apply.</summary>
        public static bool Update(BrainContext c, Vec3 his)
        {
            PilotBrain b = c.B;
            b.MapKnown = TerrainFollower.On;
            if (b.MapKnown && c.Now - b.MapSinkAt >= Interval)
            {
                b.MapSinkAt = c.Now;
                b.MapSink = LowRoom.Sink(Terrain.TerrainMap.Grid, c.Self, c.RadarAlt, c.Vel, his - c.Self, c.GLimit, LowRoom.Floor);
            }
            return b.MapKnown;
        }

        /// <summary>For <see cref="GroundAvoid.Check"/>: the clearance of a pull-out begun now with this bank.</summary>
        public static float Clearance(BrainContext c, Vec3 bodyUp, float gLimit)
        {
            float bank = Mathf.Abs(Mathf.Atan2(bodyUp.X, bodyUp.Y)) * Mathf.Rad2Deg;
            return LowRoom.Clearance(Terrain.TerrainMap.Grid, c.Self, c.RadarAlt, c.Vel, c.Speed, c.Vel.Y / Mathf.Max(1f, c.Speed), c.B.AccelY,
                LowRoom.CheckReact(bank), GroundAvoid.EffectiveG(gLimit));
        }

        public static float DownBankDeg(BrainContext c, float gLimit) => c.B.MapKnown
            ? LowRoom.DownBankDeg(c.B.MapSink, c.Speed, c.Vel.Y) : GroundAvoid.DownBankDeg(c.RadarAlt, c.Speed, c.Vel.Y, gLimit);
    }
}
