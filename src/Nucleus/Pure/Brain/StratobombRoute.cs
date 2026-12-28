using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;
using Nucleus.Pure.Terrain;

namespace Nucleus.Pure.Brain
{
    /// <summary>The enemy radars a stratobomber hides from, and the ground between them.</summary>
    public struct StratobombRadars
    {
        /// <summary>Ground and ship radars.</summary>
        public IReadOnlyList<SurfaceRadarSite> Surface;
        /// <summary>Airborne radars that look all round.</summary>
        public IReadOnlyList<SurfaceRadarSite> Awacs;
        /// <summary>Nose radars: they move and turn, so they count only over the airfield (<see cref="StratobombRoute.TakeoffMeters"/>).</summary>
        public IReadOnlyList<SurfaceRadarSite> Fighters;
        public TerrainGrid Dem;
    }

    /// <summary>Where the flight starts and what flies it.</summary>
    public struct StratobombStart
    {
        public XZ Pos;
        /// <summary>Altitude MSL, m.</summary>
        public float Alt;
        public XZ Target;
        /// <summary>Altitude of the target MSL, m.</summary>
        public float TargetAlt;
        public float CruiseAlt;
        /// <summary>The way ends at the distance of this dive: <see cref="StratobombLogic.CommitAngle"/>, deg.</summary>
        public float DiveAngleDeg;
        public float Rcs;
        /// <summary>The preferred climb heading (<see cref="StratobombLogic.ChooseClimbBearing"/>); the other side is its opposite.</summary>
        public Vec3 ClimbDir;
        /// <summary>The heading now; zero = along the climb heading.</summary>
        public Vec3 Heading;
        /// <summary>Distance to the target when the climb began, m; 0 = it begins here.</summary>
        public float InitialDist;
        /// <summary>The climb has already turned in, or the aircraft cruises.</summary>
        public bool Inbound;
        /// <summary>Still on the airfield: fighter radars near it count.</summary>
        public bool Grounded;
        /// <summary>Detection within this distance of the start is accepted, m: an aircraft in the air needs time to leave a new zone.</summary>
        public float Grace;
    }

    /// <summary>A way to the dive point.</summary>
    public struct StratobombPlan
    {
        /// <summary>No known radar sees the aircraft before its dive.</summary>
        public bool Hidden;
        public Vec3 ClimbDir;
        /// <summary>The way leads over <see cref="Via"/>.</summary>
        public bool HasVia;
        public XZ Via;
        /// <summary>Distance to the target over <see cref="Via"/>, m, without the sideways climb.</summary>
        public float Length;
        /// <summary>When not hidden: the first radar that sees the straight way, and where.</summary>
        public uint RadarId;
        public string RadarName;
        public XZ SeenAt;
        public float SeenAlt;
    }

    /// <summary>
    /// Looks for a way to the dive point that no known radar sees (tracker #106). It flies the climb and the cruise ahead with the rules
    /// of <see cref="StratobombLogic"/>. The dive does not count: a radar at the target always sees it.
    /// Nor does the last part of the cruise, from which a seen aircraft dives at once (<see cref="StratobombLogic.ShouldDiveEarly"/>, tracker #130).
    /// </summary>
    public static class StratobombRoute
    {
        /// <summary>Distance from the airfield within which fighter radars count, m.</summary>
        public const float TakeoffMeters = 10000f;

        /// <summary>The via point counts as reached this close to it, m.</summary>
        public const float ViaReachedMeters = 5000f;

        private const float StepMeters = 2000f;
        private const float MaxPathMeters = 400000f;
        private const float PlanSpeed = 320f;
        private const float PlanClimbDeg = 20f;
        private const float AircraftRadius = 9f;

        /// <summary>Sideways offsets of the via point from the middle of the way, m; 0 = straight.</summary>
        private static readonly float[] Offsets = { 0f, 15000f, -15000f, 30000f, -30000f };

        /// <summary>The shortest hidden way; when there is none, <c>Hidden</c> is false and the radar that sees the straight way is named.</summary>
        public static StratobombPlan Find(in StratobombStart s, in StratobombRadars radars)
        {
            var first = default(StratobombPlan);
            bool climbs = !s.Inbound && s.Alt < s.CruiseAlt - 300f;
            int sides = climbs ? 2 : 1;
            for (int o = 0; o < Offsets.Length; o++)
            {
                for (int side = 0; side < sides; side++)
                {
                    StratobombPlan plan = Plan(in s, side == 0 ? s.ClimbDir : -s.ClimbDir, Offsets[o]);
                    Check(in s, ref plan, in radars);
                    if (plan.Hidden)
                    {
                        return plan;
                    }
                    if (o == 0 && side == 0)
                    {
                        first = plan;
                    }
                }
            }
            return first;
        }

        /// <summary>Whether <paramref name="plan"/>, flown on from <paramref name="s"/>, is still hidden.</summary>
        public static bool IsHidden(in StratobombStart s, in StratobombPlan plan, in StratobombRadars radars)
        {
            StratobombPlan p = plan;
            Check(in s, ref p, in radars);
            return p.Hidden;
        }

        /// <summary>Whether a known radar sees the aircraft where it is now; <paramref name="seen"/> then names the radar and the place.</summary>
        public static bool SeenNow(in StratobombStart s, in StratobombRadars radars, out StratobombPlan seen)
        {
            seen = default;
            if (!Seen(s.Pos, s.Alt, s.Rcs, s.Grounded, in radars, out SurfaceRadarSite by))
            {
                return false;
            }
            seen.RadarId = by.Id;
            seen.RadarName = by.Name;
            seen.SeenAt = s.Pos;
            seen.SeenAlt = s.Alt;
            return true;
        }

        /// <summary>The via point is behind: reached, or the target is already nearer than from there.</summary>
        public static bool ViaDone(XZ self, XZ via, XZ target)
            => XZ.Distance(self, via) <= ViaReachedMeters || XZ.Distance(self, target) <= XZ.Distance(via, target);

        private static StratobombPlan Plan(in StratobombStart s, Vec3 climbDir, float offset)
        {
            double dx = s.Target.X - s.Pos.X;
            double dz = s.Target.Z - s.Pos.Z;
            double dist = Math.Sqrt(dx * dx + dz * dz);
            var plan = new StratobombPlan { ClimbDir = climbDir, Length = (float)dist };
            if (offset != 0f && dist > 1.0)
            {
                plan.HasVia = true;
                plan.Via = new XZ(s.Pos.X + 0.5 * dx - dz / dist * offset, s.Pos.Z + 0.5 * dz + dx / dist * offset);
                plan.Length = (float)(XZ.Distance(s.Pos, plan.Via) + XZ.Distance(plan.Via, s.Target));
            }
            return plan;
        }

        /// <summary>Flies the plan ahead and fills <c>Hidden</c> or the first detection.</summary>
        private static void Check(in StratobombStart s, ref StratobombPlan plan, in StratobombRadars radars)
        {
            plan.Hidden = false;
            XZ pos = s.Pos;
            float alt = s.Alt;
            bool inbound = s.Inbound || alt >= s.CruiseAlt - 300f;
            bool via = plan.HasVia;
            float initial = s.InitialDist > 0f ? s.InitialDist : (float)XZ.Distance(pos, s.Target);
            float commit = StratobombLogic.CommitAngle(s.DiveAngleDeg);
            float fullTrigger = StratobombLogic.DiveTriggerDistance(s.CruiseAlt - s.TargetAlt, PlanSpeed, commit);
            Vec3 heading = s.Heading.Flat.SqrLength > 0.01f ? s.Heading.Flat.Normalized : plan.ClimbDir;
            float climbPerStep = StepMeters * (float)Math.Tan(PlanClimbDeg * Math.PI / 180.0);
            for (float path = 0f; path <= MaxPathMeters; path += StepMeters)
            {
                float dist = (float)XZ.Distance(pos, s.Target);
                if (inbound && dist <= StratobombLogic.DiveTriggerDistance(alt - s.TargetAlt, PlanSpeed, commit))
                {
                    plan.Hidden = true;
                    return;
                }
                if (path >= s.Grace && Seen(pos, alt, s.Rcs, s.Grounded && path <= TakeoffMeters, in radars, out SurfaceRadarSite by))
                {
                    plan.RadarId = by.Id;
                    plan.RadarName = by.Name;
                    plan.SeenAt = pos;
                    plan.SeenAlt = alt;
                    return;
                }
                inbound = inbound || StratobombLogic.ShouldTurnIn(dist, alt, s.CruiseAlt, initial, fullTrigger);
                via = via && !ViaDone(pos, plan.Via, s.Target);
                Vec3 wanted = inbound ? Toward(pos, via ? plan.Via : s.Target, heading) : plan.ClimbDir;
                heading = StratobombLogic.StepClimbHeading(heading, wanted, StepMeters / PlanSpeed);
                pos = new XZ(pos.X + heading.X * StepMeters, pos.Z + heading.Z * StepMeters);
                alt = Math.Max(alt, Math.Min(s.CruiseAlt, alt + climbPerStep));
            }
        }

        private static Vec3 Toward(XZ from, XZ to, Vec3 fallback)
        {
            var d = new Vec3((float)(to.X - from.X), 0f, (float)(to.Z - from.Z));
            return d.SqrLength > 1f ? d.Normalized : fallback;
        }

        private static bool Seen(XZ pos, float alt, float rcs, bool fighters, in StratobombRadars radars, out SurfaceRadarSite by)
        {
            float ground = radars.Dem != null ? radars.Dem.SampleHeight(pos.X, pos.Z) : 0f;
            float y = Math.Max(alt, ground + 100f);
            return SeenBy(radars.Surface, pos, y, y - ground, rcs, radars.Dem, out by)
                || SeenBy(radars.Awacs, pos, y, y - ground, rcs, radars.Dem, out by)
                || (fighters && SeenBy(radars.Fighters, pos, y, y - ground, rcs, radars.Dem, out by));
        }

        private static bool SeenBy(IReadOnlyList<SurfaceRadarSite> sites, XZ pos, float y, float agl, float rcs, TerrainGrid dem,
            out SurfaceRadarSite by)
        {
            by = default;
            if (!(RadarDetection.NetworkDetection(sites, pos.X, y, pos.Z, agl, rcs, AircraftRadius, dem) > 0f))
            {
                return false;
            }
            for (int i = 0; i < sites.Count; i++)
            {
                by = sites[i];
                if (RadarDetection.SiteDetection(in by, pos.X, y, pos.Z, agl, rcs, AircraftRadius, dem) > 0f)
                {
                    break;
                }
            }
            return true;
        }
    }
}
