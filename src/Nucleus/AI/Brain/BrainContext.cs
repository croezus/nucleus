using Nucleus.AI.Hosting;
using Nucleus.Core;
using Nucleus.Pure.Brain;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>Per-frame view of one brain bot, built once per call (no allocation: a reused instance per bot).</summary>
    internal sealed class BrainContext
    {
        public BotState Bot;
        public NucleusCombatState State;
        public PilotBrain B;
        public Aircraft Aircraft;
        public Pilot Pilot;
        public AircraftParameters Params;
        public FactionHQ Hq;

        public float Now;
        public Vec3 Self;
        public Vec3 Vel;
        public Vec3 Fwd;
        public float Speed;
        public float RadarAlt;
        /// <summary>Density-adjusted True Airspeed corner speed at current altitude, m/s.</summary>
        public float Corner;
        /// <summary>Sea-level indicated corner speed (FBW/prefab), m/s (used for dynamic pressure QRatio).</summary>
        public float IasCorner;
        public float MaxSpeed;
        public float TurnRadius;
        public float GLimit;
        public float MinAlt;
        public float Skill;
        public float Bravery;

        public AirLoadout Own;

        public bool Fill(BotState bot, NucleusCombatState state, float now)
        {
            Bot = bot;
            State = state;
            B = bot.Brain;
            Aircraft = bot.Aircraft;
            Pilot = bot.Pilot;
            if (Aircraft == null || Pilot == null)
            {
                return false;
            }
            Params = Aircraft.GetAircraftParameters();
            Hq = Aircraft.NetworkHQ;
            Now = now;
            Self = V(Aircraft.GlobalPosition());
            Rigidbody rb = Aircraft.rb;
            Vel = rb != null ? V(rb.linearVelocity) : V(Aircraft.transform.forward) * Aircraft.speed;
            Fwd = V(Aircraft.transform.forward);
            FlightAssistControl.EnsureFbw(Aircraft, B);
            Speed = Aircraft.speed;
            RadarAlt = Aircraft.radarAlt;
            // Nuclear Option's FlyByWire cornerSpeed is sea-level IAS (q = v² · rho / (corner² · 1.225)); convert to TAS for current altitude.
            float rho = Mathf.Clamp(Aircraft.airDensity, 0.25f, 1.225f);
            IasCorner = B.Fbw.Known && B.Fbw.Corner > 10f ? B.Fbw.Corner : (Params.cornerSpeed > 10f ? Params.cornerSpeed : 180f);
            Corner = IasCorner * Mathf.Sqrt(1.225f / rho);
            MaxSpeed = Params.maxSpeed > 50f ? Params.maxSpeed : 2.5f * Corner;
            GLimit = Params.aircraftGLimit > 1f ? Params.aircraftGLimit : 9f;
            TurnRadius = Params.turningRadius > 50f ? Params.turningRadius : Geometry.TurnRadius(Corner, GLimit);
            MinAlt = Mathf.Max(Params.minimumRadarAlt, 60f);
            Skill = AI.Tactics.PilotProfile.SyncSkill(bot);
            Bravery = Mathf.Clamp01(Aircraft.bravery);
            Own = AirLoadouts.Get(Aircraft, now);
            return true;
        }

        /// <summary>V38: the radius of a hard turn at the present speed; <see cref="TurnRadius"/> is one fixed value of the type (KR-67: 1700 m).</summary>
        public float TurnRadiusNow => Dogfight.RadiusNow(Speed, Corner, GLimit);

        /// <summary>V30: height for a hard pull (<see cref="GroundAvoid.RoomToPull"/>).</summary>
        public bool RoomToPull => GroundAvoid.RoomToPull(RadarAlt, MinAlt, Speed, Vel.Y, GLimit);

        /// <summary>V30: height for a pull downwards (<see cref="GroundAvoid.RoomToPullDown"/>).</summary>
        public bool RoomToPullDown => GroundAvoid.RoomToPullDown(RadarAlt, MinAlt, Speed, Vel.Y, GLimit);

        public static Vec3 V(GlobalPosition g) => new Vec3(g.x, g.y, g.z);

        public static Vec3 V(Vector3 v) => new Vec3(v.x, v.y, v.z);

        public static GlobalPosition G(Vec3 v) => new GlobalPosition(v.X, v.Y, v.Z);

        public static Vector3 U(Vec3 v) => new Vector3(v.X, v.Y, v.Z);

        /// <summary>A point straight along a horizontal direction at a given global height.</summary>
        public Vec3 Along(Vec3 dir, float distance, float height)
        {
            Vec3 d = dir.Flat.Normalized;
            if (d.SqrLength < 0.5f)
            {
                d = Fwd.Flat.Normalized;
            }
            Vec3 p = Self + d * distance;
            p.Y = height;
            return p;
        }

        /// <summary>Global height that is <paramref name="radarAlt"/> above the ground under us (approximation: ground height under us).</summary>
        public float HeightForRadarAlt(float radarAlt) => Self.Y - RadarAlt + radarAlt;
    }
}
