using Nucleus.Core;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Logistics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>Runs <see cref="TerrainFollow"/> for a bot: which aircraft follow terrain on the DEM, and the waypoint for the vanilla autopilot.</summary>
    internal static class TerrainFollower
    {
        private const float AoaBlend = 0.2f;
        private const float MaxAoa = 12f;

        public static bool On => BrainConfig.TerrainFollow != null && BrainConfig.TerrainFollow.Value && Terrain.TerrainMap.IsReady;

        /// <summary>The hold followed on the DEM, or 0 when vanilla terrain following (or none) applies.</summary>
        public static float HoldFor(BotState bot, Aircraft aircraft, bool followTerrain, float hold)
        {
            if (!followTerrain || !On || bot == null || !bot.IsPlane || bot.OnFinal || aircraft == null || aircraft.rb == null)
            {
                return 0f;
            }
            return TerrainFollow.Applies(hold, aircraft.radarAlt, aircraft.speed, aircraft.GetAircraftParameters().landingSpeed)
                ? Mathf.Max(hold, TerrainFollow.MinHold) : 0f;
        }

        public static float RecoveryClearance(BotState bot, Aircraft aircraft, float react, float gLimit)
        {
            TerrainFollowInput p = Input(aircraft, Vector3.zero, 0f);
            return TerrainFollow.RecoveryClearance(Terrain.TerrainMap.Grid, in p, react, GroundAvoid.EffectiveG(gLimit));
        }

        /// <summary>The point the autopilot flies to, <paramref name="lookAhead"/> m ahead. <paramref name="aimNose"/>: it steers the nose there, not the path.
        /// <paramref name="level"/>: height above the sea to hold instead of one above the ground (drop run of a cargo plane, tracker #82), or NaN.</summary>
        public static GlobalPosition Waypoint(BotState bot, Aircraft aircraft, Vector3 direction, float hold, float lookAhead, bool aimNose, float level,
            out Vector3 normal, out float altitudeChange)
        {
            direction.y = 0f;
            Vector3 vel = aircraft.rb.linearVelocity;
            if (direction.sqrMagnitude < 1e-4f)
            {
                direction = new Vector3(vel.x, 0f, vel.z);
            }
            direction.Normalize();
            bool onLevel = !float.IsNaN(level);
            TerrainFollowInput p = Input(aircraft, direction, onLevel ? Mathf.Min(hold, AirdropRun.LevelFloorMeters) : hold);
            Count(bot, aircraft, hold);
            float deg = TerrainFollow.PathAngleDeg(Terrain.TerrainMap.Grid, in p);
            if (onLevel)
            {
                float levelDeg = AirdropRun.LevelPathDeg(level, aircraft.GlobalPosition().y, new Vector2(vel.x, vel.z).magnitude);
                onLevel = levelDeg >= deg; // else the ground needs more: follow it as usual
                deg = Mathf.Max(deg, levelDeg);
            }
            Vector3 fwd = aircraft.cockpit != null ? aircraft.cockpit.xform.forward : aircraft.transform.forward;
            float aoa = Elevation(fwd) - Elevation(vel);
            PilotBrain b = bot.Brain;
            b.FollowAoa = Mathf.Lerp(b.FollowAoa, Mathf.Clamp(aoa, 0f, MaxAoa), AoaBlend);
            if (aimNose)
            {
                deg += b.FollowAoa;
            }
            altitudeChange = Mathf.Tan(deg * Mathf.Deg2Rad) * lookAhead;
            GlobalPosition self = aircraft.GlobalPosition();
            var point = new GlobalPosition(self.x + direction.x * lookAhead, self.y + altitudeChange, self.z + direction.z * lookAhead);
            normal = Normal(point.x, point.z);
            if (onLevel)
            {
                altitudeChange = 0f; // vanilla would take the climb to the level for a slope and fly around it
                normal = Vector3.up;
            }
            return point;
        }

        /// <summary>One sample of low flight, under the part of the flight it belongs to.</summary>
        public static void Count(BotState bot, Aircraft aircraft, float hold)
        {
            bool landing = bot.Pilot != null && bot.Pilot.currentState is AIPilotLandingState;
            bool joining = landing && ReferenceEquals(Airfield.RunwayControl.JoiningAircraft, aircraft);
            bot.Scorecard.OnLowFlight(hold, aircraft.radarAlt, Risk.RiskRoutes.GradeAhead(bot, aircraft),
                LowLegs.KindOf(landing, joining, bot.Brain.HomeDist, aircraft.radarAlt));
        }

        /// <summary>LT1: the climb angle over the ground along the turn to a goal <paramref name="turnDeg"/> degrees to the right, deg.</summary>
        public static float PathAlongTurn(BotState bot, Aircraft aircraft, float turnDeg, float hold, float gLimit)
        {
            TerrainFollowInput p = Input(aircraft, Vector3.zero, hold);
            p.Push = LowTurn.CrestPush;
            p.TurnDeg = turnDeg;
            p.TurnRateDeg = LowTurn.TurnRateDeg(aircraft.speed, p.CornerSpeed, gLimit);
            return TerrainFollow.PathAngleDeg(Terrain.TerrainMap.Grid, in p);
        }

        private static float Elevation(Vector3 v) => Mathf.Atan2(v.y, Mathf.Sqrt(v.x * v.x + v.z * v.z)) * Mathf.Rad2Deg;

        /// <summary>Slope of the ground ahead: vanilla turns a slow aircraft along a steep one.</summary>
        private static Vector3 Normal(float x, float z)
        {
            var grid = Terrain.TerrainMap.Grid;
            const float d = 100f;
            float gx = (grid.SampleHeight(x + d, z) - grid.SampleHeight(x - d, z)) / (2f * d);
            float gz = (grid.SampleHeight(x, z + d) - grid.SampleHeight(x, z - d)) / (2f * d);
            return new Vector3(-gx, 1f, -gz).normalized;
        }

        private static TerrainFollowInput Input(Aircraft aircraft, Vector3 direction, float hold)
        {
            GlobalPosition g = aircraft.GlobalPosition();
            Vector3 v = aircraft.rb.linearVelocity;
            AircraftParameters ap = aircraft.GetAircraftParameters();
            return new TerrainFollowInput
            {
                X = g.x,
                Y = g.y,
                Z = g.z,
                RadarAlt = aircraft.radarAlt,
                VelX = v.x,
                VelY = v.y,
                VelZ = v.z,
                DirX = direction.x,
                DirZ = direction.z,
                Hold = hold,
                CornerSpeed = ap.cornerSpeed,
            };
        }
    }
}
