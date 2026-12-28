using System.Collections.Generic;
using Nucleus.AI.Element;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>The heading of <see cref="MaskSteer"/> one pilot flies.</summary>
    internal sealed class MaskSteerState
    {
        /// <summary>Index in <see cref="MaskSteer.Offsets"/>; 0 = straight.</summary>
        public int Choice;
        public float NextAt;
        public float FlownAt = float.NegativeInfinity;
    }

    /// <summary>
    /// Bends a low leg into ground that hides the aircraft (<see cref="MaskSteer"/>, once a second). Uses only radars its faction tracks;
    /// a wing takes the choice of its lead.
    /// </summary>
    internal static class MaskSteering
    {
        private const float Period = 1f;
        private const float WingMeters = 6000f;
        private const float MapMargin = 3000f;

        private static readonly MaskEye[] Eyes = new MaskEye[MaskSteer.MaxEyes];
        private static readonly float[] EyeDist = new float[MaskSteer.MaxEyes];
        private static readonly float[] Risk = new float[MaskSteer.Offsets.Length];

        /// <summary>The point to fly to instead of <paramref name="goal"/>; the goal itself when there is nothing to gain.</summary>
        public static GlobalPosition Bend(BrainContext c, GlobalPosition goal, float hold, bool followTerrain)
        {
            MaskSteerState s = c.B.Mask;
            float dx = goal.x - c.Self.X;
            float dz = goal.z - c.Self.Z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            if (BrainConfig.MaskSteer == null || !BrainConfig.MaskSteer.Value || dist < MaskSteer.MinGoalMeters
                || TerrainFollower.HoldFor(c.Bot, c.Aircraft, followTerrain, hold) <= 0f || HasOwnPath(c.Bot))
            {
                s.Choice = 0;
                return goal;
            }
            if (c.Now - s.FlownAt > 3f)
            {
                s.Choice = 0; // back from another mode
                s.NextAt = c.Now + (c.Bot.Id % 10) * 0.1f * Period;
            }
            s.FlownAt = c.Now;
            dx /= dist;
            dz /= dist;
            if (c.Now >= s.NextAt)
            {
                s.NextAt = c.Now + Period;
                int next = LeadChoice(c, out int lead) ? lead : Choose(c, dx, dz, hold, s.Choice);
                if (next != s.Choice)
                {
                    Trace(c, s.Choice, next, dist);
                    s.Choice = next;
                }
            }
            if (s.Choice == 0)
            {
                return goal;
            }
            MaskSteer.Rotate(dx, dz, MaskSteer.Offsets[s.Choice], out float rx, out float rz);
            return new GlobalPosition(c.Self.X + rx * dist, goal.y, c.Self.Z + rz * dist);
        }

        /// <summary>Support aircraft hold stations, a stratobomber and an interceptor have no time for valleys.</summary>
        private static bool HasOwnPath(BotState bot)
        {
            Assignment a = bot.Assignment;
            return bot.Scorecard.IsSupportAirframe
                || (a != null && (a.Stratobomb || a.LaserBmd || a.Role == MissionType.Awacs || a.Role == MissionType.Soj || a.Role == MissionType.Intercept));
        }

        private static bool LeadChoice(BrainContext c, out int choice)
        {
            choice = 0;
            ElementSlot slot = c.Bot.Element;
            if (slot == null || slot.Slot != 1)
            {
                return false;
            }
            BotState lead = slot.Partner;
            Aircraft a = lead != null ? lead.Aircraft : null;
            if (a == null || a.disabled || c.Now - lead.Brain.Mask.FlownAt > 2f
                || Vec3.Distance(BrainContext.V(a.GlobalPosition()), c.Self) > WingMeters)
            {
                return false;
            }
            choice = lead.Brain.Mask.Choice;
            return true;
        }

        private static int Choose(BrainContext c, float dx, float dz, float hold, int current)
        {
            TerrainGrid terrain = Terrain.TerrainMap.Grid;
            RiskGrid grid = RiskMap.GridOf(c.Hq);
            float half = MaskSteer.LookMeters * 0.5f;
            for (int i = 0; i < Risk.Length; i++)
            {
                Risk[i] = 0f;
                MaskSteer.Rotate(dx, dz, MaskSteer.Offsets[i], out float rx, out float rz);
                for (int k = 1; k <= 2; k++)
                {
                    var p = new XZ(c.Self.X + rx * half * k, c.Self.Z + rz * half * k);
                    float r = !MapBounds.Contains(p, MapInfo.SizeX - 2f * MapMargin, MapInfo.SizeZ - 2f * MapMargin) ? 1f
                        : grid != null ? SamCover.AdRisk(c.Bot, grid, p.X, p.Z, hold) : 0f;
                    Risk[i] = Mathf.Max(Risk[i], r);
                }
            }
            return MaskSteer.Choose(terrain, c.Self.X, c.Self.Z, dx, dz, hold, Eyes, NearestEyes(c), Risk, current);
        }

        /// <summary>The nearest tracked surface radars that reach the next kilometres.</summary>
        private static int NearestEyes(BrainContext c)
        {
            RiskMap.FactionMap fm = RiskMap.MapOf(c.Hq);
            int n = 0;
            if (fm == null)
            {
                return 0;
            }
            List<SurfaceRadarSite> radars = fm.SurfaceRadars;
            for (int i = 0; i < radars.Count; i++)
            {
                SurfaceRadarSite r = radars[i];
                float ex = (float)(r.X - c.Self.X);
                float ez = (float)(r.Z - c.Self.Z);
                float d = Mathf.Sqrt(ex * ex + ez * ez);
                if (d > r.MaxRange + MaskSteer.LookMeters)
                {
                    continue;
                }
                int at = n;
                while (at > 0 && EyeDist[at - 1] > d)
                {
                    at--;
                }
                if (at >= MaskSteer.MaxEyes)
                {
                    continue;
                }
                n = Mathf.Min(n + 1, MaskSteer.MaxEyes);
                for (int k = n - 1; k > at; k--)
                {
                    Eyes[k] = Eyes[k - 1];
                    EyeDist[k] = EyeDist[k - 1];
                }
                Eyes[at] = new MaskEye { X = r.X, Y = r.Y, Z = r.Z, Range = r.MaxRange };
                EyeDist[at] = d;
            }
            return n;
        }

        private static void Trace(BrainContext c, int from, int to, float dist)
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.MaskSteer);
            e.F0 = MaskSteer.Offsets[to];
            e.F1 = MaskSteer.Offsets[from];
            e.F2 = c.RadarAlt;
            e.F3 = dist;
            TraceLog.Emit(ref e, c.Bot);
        }
    }
}
