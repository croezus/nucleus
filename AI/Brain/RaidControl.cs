using Nucleus.AI.Director;
using Nucleus.AI.Hosting;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>Where a bot is in its raid; refreshed with each decision.</summary>
    internal sealed class RaidState
    {
        /// <summary>The final attack: no turning away any more.</summary>
        public bool Pressing;
        /// <summary>The last seconds before the release at a surface target and the release itself: vanilla flies.</summary>
        public bool AttackRun;
        public Vec3 Target;
        public float Distance;
        public float Release;
        /// <summary>The countermeasures were driven beside the attack run and have to be let go.</summary>
        public bool Countermeasures;
        public uint TracedTarget;

        public void Clear()
        {
            Pressing = false;
            AttackRun = false;
            TracedTarget = 0;
        }
    }

    /// <summary>
    /// The one place that says whether a bot flies a raid (<see cref="RaidPolicy"/>) and how far it is (BZ2). The refusals to go near a
    /// dangerous target ask here; the route search does not, so a raid still takes the least dangerous way.
    /// </summary>
    internal static class RaidControl
    {
        /// <summary>A surface raid is one pass: so long after its first release it is over, s.</summary>
        public const double OnePassSeconds = 12.0;
        private const float PressHysteresis = 1.15f;
        private const float MinRelease = 3000f;
        /// <summary>Share of the weapon's range it is released at when it does not reach the planned distance.</summary>
        private const float WeaponRangeShare = 0.7f;

        /// <summary>On a raid that is not over yet.</summary>
        public static bool Active(BotState bot)
        {
            Assignment a = bot != null && DirectorConfig.On ? bot.Assignment : null;
            return a != null && a.Raid != RaidKind.None && a.TargetId != 0
                && (RaidPolicy.IsAir(a.Raid) || !PassOver(a, Time.timeSinceLevelLoad));
        }

        /// <summary>The one pass of a surface raid is flown: out now.</summary>
        public static bool PassOver(Assignment a, double now) => !double.IsNaN(a.RaidReleasedAt) && now - a.RaidReleasedAt > OnePassSeconds;

        public static bool OnAirRaid(BotState bot) => Active(bot) && RaidPolicy.IsAir(bot.Assignment.Raid);

        public static bool OnSurfaceRaid(BotState bot) => Active(bot) && !RaidPolicy.IsAir(bot.Assignment.Raid);

        /// <summary>Whether <paramref name="target"/> is what this bot's raid is for; with a SAM battery also another vehicle of its site.</summary>
        public static bool IsRaidTarget(BotState bot, Unit target)
        {
            if ((object)target == null || !Active(bot))
            {
                return false;
            }
            Assignment a = bot.Assignment;
            uint id = target.persistentID.Id;
            if (id == a.TargetId)
            {
                return true;
            }
            if (a.Raid != RaidKind.AirDefence || target is Aircraft || target is Missile || target == null)
            {
                return false;
            }
            GlobalPosition p = target.GlobalPosition();
            return SamBattery.SameSite(a.TargetId, a.TargetPos, id, new XZ(p.x, p.z));
        }

        public static bool Pressing(BotState bot) => bot != null && bot.Brain.Raid.Pressing && Active(bot);

        public static bool InAttackRun(BotState bot) => Pressing(bot) && bot.Brain.Raid.AttackRun;

        /// <summary>Once per decision, before the modes are chosen.</summary>
        public static void Update(BrainContext c)
        {
            RaidState s = c.B.Raid;
            Assignment a = c.Bot.Assignment;
            if (!Active(c.Bot) || c.B.Fuel.Rtb || c.B.Damage.Rtb || !HasWeapons(c, a.Raid)
                || (a.Phase != AssignmentPhase.Push && !RaidPolicy.IsAir(a.Raid)) // on the way to its entry point (RaidPair)
                || !UnitRegistry.TryGetUnit(new PersistentID { Id = a.TargetId }, out Unit target) || target == null || target.disabled)
            {
                s.Clear();
                return;
            }
            s.Target = c.Hq != null && c.Hq.TryGetKnownPosition(target, out GlobalPosition p)
                ? BrainContext.V(p) : new Vec3((float)a.TargetPos.X, c.Self.Y, (float)a.TargetPos.Z);
            s.Distance = (s.Target - c.Self).Flat.Length;
            s.Release = ReleaseDistance(c, a.Raid);
            s.Pressing = s.Distance <= RaidPolicy.CommitDistance(s.Release) * (s.Pressing ? PressHysteresis : 1f);
            s.AttackRun = s.Pressing && !RaidPolicy.IsAir(a.Raid)
                && (RiskRoutes.IsPoppedUp(c.Bot) || PressDefence.InAttackRun(s.Distance, s.Release, c.Speed));
            if (s.Pressing && s.TracedTarget != a.TargetId)
            {
                s.TracedTarget = a.TargetId;
                FactionDirector.OnRaidPress(c.Bot);
            }
        }

        private static bool HasWeapons(BrainContext c, RaidKind kind)
        {
            if (RaidPolicy.IsAir(kind))
            {
                return c.Own.Armed;
            }
            Capability cap = CapabilityReader.Of(c.Aircraft);
            return cap.AgStores > 0 || cap.ArmStores > 0;
        }

        /// <summary>The planned release distance, less for a short weapon, more for an anti-radar missile with a launch point farther out.</summary>
        private static float ReleaseDistance(BrainContext c, RaidKind kind)
        {
            float plan = RaidPolicy.ReleaseDistance(kind);
            float point = RaidPolicy.IsAir(kind) ? 0f : RiskRoutes.LaunchPointDistance(c.Bot);
            if (point > 0f)
            {
                return Mathf.Max(plan, point);
            }
            Capability cap = CapabilityReader.Of(c.Aircraft);
            float range = RaidPolicy.IsAir(kind) ? cap.AaRange : Mathf.Max(cap.AgRange, cap.ArmRange);
            return Mathf.Max(MinRelease, Mathf.Min(plan, range * WeaponRangeShare));
        }

        /// <summary>
        /// The weaving course of the final attack while a missile is on its way (<see cref="PressDefence"/>): low at a surface target, at the
        /// target's height at an aircraft.
        /// </summary>
        public static Maneuver Press(BrainContext c, Vec3 missile, bool radar)
        {
            RaidState s = c.B.Raid;
            bool air = RaidPolicy.IsAir(c.Bot.Assignment.Raid);
            float offset = PressDefence.Offset(c.Self, s.Target, missile, radar, c.Now, c.Bot.Id * 0.73f % (2f * PressDefence.SideSeconds),
                PressDefence.SecondsToRelease((s.Target - c.Self).Flat.Length, s.Release, c.Speed));
            Vec3 course = Vec3.RotateY((s.Target - c.Self).Flat.Normalized, offset);
            float low = Mathf.Max(LowAltPolicy.AbsoluteFloorMeters, RiskRoutes.LowRadarAlt(c.Bot, c.Aircraft));
            float height = c.HeightForRadarAlt(low);
            if (air && s.Distance <= FactionDirector.RaidClimbDistance)
            {
                height = Mathf.Max(height, c.Self.Y + Mathf.Clamp(s.Target.Y - c.Self.Y, -600f, 600f));
            }
            bool follow = height <= c.HeightForRadarAlt(low) + 1f;
            Maneuver m = Maneuver.To(c.Along(course, 3000f, height), 0f, 1.2f, follow ? low : 0f, follow);
            // No afterburner in front of an infrared seeker.
            m.Throttle = radar ? 1f : 0.7f;
            return m;
        }
    }
}
