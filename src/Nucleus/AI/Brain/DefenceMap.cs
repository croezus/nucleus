using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>The held defensive heading (<see cref="DefenceMap"/>).</summary>
    internal sealed class DefenceMapState
    {
        public uint ThreatId;
        public DefenceTurn Turn;
        /// <summary>Degrees clockwise from the reference; NaN = none.</summary>
        public float Angle = float.NaN;
        public float NextAt = float.NegativeInfinity;
        public float LastAt = float.NegativeInfinity;
    }

    /// <summary>
    /// The risk map in the defensive turns (<see cref="DefensiveHeading"/>): of two equal beams the bot takes the one outside enemy air
    /// defence and nearer to its route. Main thread only; re-evaluated at 1 Hz per bot, in between the held angle is flown.
    /// </summary>
    internal static class DefenceMap
    {
        private const float PeriodSeconds = 1f;
        /// <summary>A heading not asked for during this time is forgotten.</summary>
        private const float ForgetSeconds = 3f;
        private static readonly float[] SampleSeconds = { 5f, 10f, 15f };
        private static readonly float[] AngleBuffer = new float[DefensiveHeading.MaxCandidates];
        private static readonly float[] RiskBuffer = new float[DefensiveHeading.MaxCandidates];
        private static readonly string[] TurnNames = { "beam", "drag", "crank", "escape" };

        /// <summary>
        /// The angle to fly, degrees clockwise from <paramref name="reference"/> (bearing of the threat, or the wanted escape heading).
        /// False when switched off or without a risk map: the caller keeps its own choice.
        /// </summary>
        public static bool TryAngle(BrainContext c, DefenceTurn turn, uint threatId, Vec3 reference, float crankDeg, float timeToImpact,
            float radarAlt, out float angle)
        {
            angle = 0f;
            if (!RiskConfig.MapDefenceOn || reference.Flat.SqrLength < 1e-4f)
            {
                return false;
            }
            RiskGrid grid = RiskMap.GridOf(c.Hq);
            if (grid == null)
            {
                return false;
            }
            DefenceMapState s = c.B.DefenceMap;
            if (s.Turn != turn || s.ThreatId != threatId || c.Now - s.LastAt > ForgetSeconds || c.Now < s.LastAt)
            {
                s.Turn = turn;
                s.ThreatId = threatId;
                s.Angle = float.NaN;
                s.NextAt = float.NegativeInfinity;
            }
            s.LastAt = c.Now;
            if (!float.IsNaN(s.Angle) && c.Now < s.NextAt)
            {
                angle = s.Angle;
                return true;
            }
            int count = DefensiveHeading.Angles(turn, crankDeg, AngleBuffer);
            Vec3 r = reference.Flat.Normalized;
            float speed = Mathf.Max(c.Speed, 150f);
            for (int i = 0; i < count; i++)
            {
                RiskBuffer[i] = RiskAlong(c, grid, Vec3.RotateY(r, AngleBuffer[i]), speed, radarAlt);
            }
            float held = s.Angle;
            if (!float.IsNaN(held) && turn == DefenceTurn.Crank)
            {
                held = Mathf.Sign(held) * crankDeg;
            }
            int best = DefensiveHeading.Choose(turn, AngleBuffer, RiskBuffer, count, r, c.Vel, ToRoute(c), timeToImpact, held);
            if (best < 0)
            {
                return false;
            }
            angle = AngleBuffer[best];
            if (float.IsNaN(s.Angle) || Mathf.Abs(s.Angle - angle) > 0.5f)
            {
                Trace(c, turn, threatId, angle, RiskBuffer[best], RiskBuffer[0], timeToImpact, held);
            }
            s.Angle = angle;
            s.NextAt = c.Now + PeriodSeconds;
            return true;
        }

        /// <summary>The worst air-defence risk 5…15 s ahead on a heading; outside the map counts as full risk.</summary>
        private static float RiskAlong(BrainContext c, RiskGrid grid, Vec3 dir, float speed, float radarAlt)
        {
            float worst = 0f;
            for (int i = 0; i < SampleSeconds.Length; i++)
            {
                Vec3 p = c.Self + dir * (speed * SampleSeconds[i]);
                if (!MapBounds.Contains(new XZ(p.X, p.Z), MapInfo.SizeX, MapInfo.SizeZ))
                {
                    return 1f;
                }
                worst = Mathf.Max(worst, SamCover.AdRisk(c.Bot, grid, p.X, p.Z, radarAlt));
            }
            return worst;
        }

        /// <summary>The way to the next checkpoint, else to the task's hold point; zero without either.</summary>
        private static Vec3 ToRoute(BrainContext c)
        {
            RouteState route = c.Bot.Route;
            XZ goal;
            if (RiskConfig.CheckpointsOn && route.Planned && route.Plan.HasCurrent)
            {
                goal = route.Plan.Current.Pos;
            }
            else if (c.Bot.Assignment != null && c.Bot.Assignment.HasAnchor)
            {
                goal = RiskRoutes.EffectiveAnchor(c.Bot, c.Bot.Assignment.Anchor);
            }
            else
            {
                return Vec3.Zero;
            }
            return new Vec3((float)goal.X - c.Self.X, 0f, (float)goal.Z - c.Self.Z);
        }

        private static void Trace(BrainContext c, DefenceTurn turn, uint threatId, float angle, float risk, float firstRisk, float tti, float held)
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.DefenceHeading);
            e.A = TurnNames[(int)turn];
            e.I0 = threatId;
            e.F0 = angle;
            e.F1 = risk;
            e.F2 = firstRisk;
            e.F3 = float.IsInfinity(tti) || float.IsNaN(tti) ? -1f : tti;
            e.F4 = float.IsNaN(held) ? 0f : held;
            TraceLog.Emit(ref e, c.Bot);
        }
    }
}
