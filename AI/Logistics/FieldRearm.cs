using System.Collections.Generic;
using Nucleus.AI.Brain;
using Nucleus.AI.Director;
using Nucleus.AI.Hosting;
using Nucleus.AI.Risk;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Logistics;
using UnityEngine;

namespace Nucleus.AI.Logistics
{
    /// <summary>One bot's landings at supply points (<see cref="BotState.Field"/>).</summary>
    internal sealed class FieldRearmBot
    {
        /// <summary>The point it flies to or stands at; null = none.</summary>
        public FieldSupply Point;
        public Airbase.VerticalLandingPoint Pad;
        public FieldNeed Need;
        public float SavedSeconds;
        public int Resupplies;
        public FieldReject LastReject;
        public float NextCheckAt = float.NegativeInfinity;
        public FieldRearmState State;

        /// <summary>Where it lands; a deck moves with its ship.</summary>
        public GlobalPosition Site => Pad != null && Pad.point != null ? Pad.point.position.ToGlobalPosition() : Point.Site;
    }

    /// <summary>
    /// Sends a helicopter or a VTOL jet that would go home for weapons or fuel to a supply point instead (tracker #99). The choice is
    /// <see cref="FieldRearmPolicy"/>; the landing itself <see cref="FieldRearmState"/>. Asked once a second, only by bots on their way home.
    /// </summary>
    internal static class FieldRearm
    {
        /// <summary>From here the landing state flies.</summary>
        public const float LandingMeters = 2200f;
        /// <summary>A jet needs this much to slow down.</summary>
        private const float JetLandingMeters = 8000f;
        private const float JetRouteHeight = 350f;
        private const float CheckSeconds = 1f;
        private const float FuelReserve = 0.05f;
        private const float RefuelBelow = 0.9f;
        private const float MinCruise = 40f;
        private const float HeloCruiseShare = 0.6f;

        private static readonly List<FieldPoint> Points = new List<FieldPoint>(64);
        private static readonly List<FieldSupply> Supplies = new List<FieldSupply>(64);

        public static void Reset()
        {
            Points.Clear();
            Supplies.Clear();
            FieldRearmPoints.Reset();
        }

        public static bool On => LogisticsConfig.On && LogisticsConfig.FieldRearm != null && LogisticsConfig.FieldRearm.Value;

        /// <summary>Chooses, keeps or gives up a supply point. True = the bot flies to <c>bot.Field.Site</c> and not to the airbase.</summary>
        public static bool Update(BotState bot, bool noWeapons, bool lowFuel, float lowFuelLevel, float now)
        {
            FieldRearmBot f = bot.Field;
            if (!On || bot.Aircraft == null || bot.Aircraft.NetworkHQ == null)
            {
                f.Point = null;
                f.Pad = null;
                return false;
            }
            if (now < f.NextCheckAt)
            {
                return f.Point != null;
            }
            f.NextCheckAt = now + CheckSeconds;
            Aircraft a = bot.Aircraft;
            FactionHQ hq = a.NetworkHQ;
            float fuel = a.GetFuelLevel();
            MissingAmmo(a, out float missingKg, out _);
            f.Need = FieldRearmPolicy.NeedOf(noWeapons, missingKg, lowFuel, fuel, lowFuelLevel);
            if ((f.Need & FieldNeed.Fuel) != 0 && fuel >= a.fuelLevel * RefuelBelow)
            {
                // Vanilla fills up to the level of the start and only from 90 % of it down: an aircraft that started low gets nothing.
                f.Need = lowFuel ? FieldNeed.None : f.Need & ~FieldNeed.Fuel;
            }
            FieldBot b = Describe(bot, f);
            FieldSupply before = f.Point;
            FieldReject reason = FieldRearmPolicy.CheckBot(in b);
            f.Point = null;
            f.Pad = null;
            if (reason == FieldReject.None)
            {
                reason = Pick(bot, f, in b, hq, before, now);
            }
            if (f.Point != null)
            {
                if (!ReferenceEquals(f.Point, before))
                {
                    f.LastReject = FieldReject.None;
                    Trace(bot, "choose", f.Point.Name, null, in b);
                }
                return true;
            }
            if (reason != f.LastReject || before != null)
            {
                f.LastReject = reason;
                Trace(bot, "reject", before != null ? before.Name : null, Reasons[(int)reason], in b);
            }
            return false;
        }

        /// <summary>
        /// The 1 s check of a jet that nothing threatens. True = it is on its way to a supply point: vanilla's check, which would send it to
        /// an airbase, must not run.
        /// </summary>
        public static bool TickJet(BrainContext c, Pilot pilot)
        {
            BotState bot = c.Bot;
            PilotBrain b = c.B;
            if (!c.Params.verticalLanding)
            {
                return false;
            }
            if (b.Mode != BrainMode.Delegate || !b.ShouldRtb || pilot == null)
            {
                if (!b.ShouldRtb)
                {
                    bot.Field.Point = null;
                    bot.Field.Pad = null;
                }
                return false;
            }
            if (!Update(bot, b.WinchesterRtb || b.FlaresRtb, b.Fuel.Rtb, c.Params.lowFuelThreshold, c.Now))
            {
                return false;
            }
            if (c.Aircraft.GetMissileWarningSystem().knownMissiles.Count == 0
                && FlatDistance(c.Aircraft.GlobalPosition(), bot.Field.Site) <= JetLandingMeters)
            {
                Land(bot, pilot);
            }
            return true;
        }

        /// <summary>The way of a jet to its supply point, low and around the threats.</summary>
        public static Maneuver FlyJet(BrainContext c)
        {
            GlobalPosition goal = c.Bot.Field.Site;
            if (RiskConfig.RoutingOn && RiskRoutes.Steer(c.Bot, c.Aircraft, goal, JetLandingMeters, "jet_field", out GlobalPosition wp))
            {
                goal = wp;
            }
            float hold = Mathf.Max(c.MinAlt + 180f, JetRouteHeight);
            Vec3 dir = (BrainContext.V(goal) - c.Self).Flat.Normalized;
            Maneuver m = Maneuver.To(c.Along(dir, 5000f, c.HeightForRadarAlt(hold)), 0f, 0.9f, hold, true);
            m.Throttle = c.Params.cruiseThrottle;
            return m;
        }

        /// <summary>A VTOL jet that fights; AWACS, jammers and stratobombers have rules of their own for going home.</summary>
        private static bool IsFieldJet(BotState bot)
        {
            return bot.IsPlane && !bot.IsTransportPlane && bot.IsDirectorCombatant && LogisticsConfig.FieldRearmVtol.Value
                && bot.Aircraft.GetAircraftParameters().verticalLanding && !bot.Brain.Fuel.ForcedRtb
                && !PilotProfile.Loadout(bot).IsAwacs && !AircraftSubClassifier.IsAwacs(bot.SubClass) && bot.SubClass != AircraftSubClass.EwSoj;
        }

        private static readonly string[] Reasons = System.Enum.GetNames(typeof(FieldReject));

        private static FieldReject Pick(BotState bot, FieldRearmBot f, in FieldBot b, FactionHQ hq, FieldSupply before, float now)
        {
            Aircraft a = bot.Aircraft;
            GlobalPosition self = a.GlobalPosition();
            Supplies.Clear();
            Points.Clear();
            IReadOnlyList<FieldSupply> all = FieldRearmPoints.Of(hq, now);
            for (int i = 0; i < all.Count; i++)
            {
                FieldSupply s = all[i];
                if (!s.Alive || now < s.ClosedUntil || (!s.HasSite && now < s.NoSiteUntil))
                {
                    continue;
                }
                Supplies.Add(s);
                Points.Add(new FieldPoint
                {
                    Id = s.Id,
                    Gives = s.Gives,
                    StockKg = s.Rearmer != null ? s.Rearmer.Capacity : 0f,
                    Meters = FlatDistance(self, s.Ground),
                    Risk = s.Risk,
                    EnemyNear = s.EnemyNear,
                    Moving = !FieldRearmPoints.IsStill(s),
                    Taken = IsTaken(s, bot) || (s.Ship != null && FieldRearmPoints.FreePad(s, a) == null),
                });
            }
            float min = LogisticsConfig.FieldRearmMinSavedSeconds.Value;
            FieldChoice choice = FieldRearmPolicy.Choose(in b, Points, min, before != null ? before.Id : 0u);
            if (choice.Index < 0)
            {
                return choice.Reason;
            }
            FieldSupply best = Supplies[choice.Index];
            if (best.Ship != null)
            {
                f.Pad = FieldRearmPoints.FreePad(best, a);
            }
            else if (!FieldRearmPoints.FindSite(hq, best, a, now) || (best.Gives & f.Need) != f.Need)
            {
                return FieldReject.NoPoint; // the next one is looked at in a second
            }
            f.Point = best;
            f.SavedSeconds = choice.SavedSeconds;
            return FieldReject.None;
        }

        private static FieldBot Describe(BotState bot, FieldRearmBot f)
        {
            Aircraft a = bot.Aircraft;
            MissingAmmo(a, out float kg, out float cost);
            float corner = a.GetAircraftParameters().cornerSpeed;
            float jetCruise = Mathf.Max(120f, corner * 1.1f);
            float cruise = bot.IsPlane ? jetCruise : Mathf.Max(MinCruise, a.GetAircraftParameters().maxSpeed * HeloCruiseShare);
            // SeparateMode gives the fuel for a distance at its own cruise speed; per second it is the same for this one.
            const float probe = 10000f;
            float perMeter = (SeparateMode.FuelFor(bot, probe, corner) - SeparateMode.FuelFor(bot, 0f, corner)) / probe;
            float perSecond = perMeter * jetCruise;
            return new FieldBot
            {
                Need = f.Need,
                Damaged = bot.Brain.Damage.Rtb,
                RoleAllowed = !bot.UpgradeRtb && (bot.IsCombatHelo || IsFieldJet(bot)),
                Broke = !DirectorEconomy.CanPayFieldRearm(a, cost),
                Resupplies = f.Resupplies,
                MissingKg = kg,
                Cruise = cruise,
                BaseMeters = BaseDistance(a),
                FuelMeters = perSecond > 1e-7f ? Mathf.Max(0f, a.GetFuelLevel() - FuelReserve) / perSecond * cruise : float.MaxValue,
                MaxRisk = RiskRoutes.AlrOf(bot),
                LiftToWeight = bot.IsPlane ? VtolLift.Ratio(a, kg) : float.NaN,
            };
        }

        /// <summary>To the nearest airbase with hangars: only there the bot is replaced by a new aircraft.</summary>
        private static float BaseDistance(Aircraft a)
        {
            float best = float.MaxValue;
            float any = float.MaxValue;
            GlobalPosition self = a.GlobalPosition();
            foreach (Airbase ab in a.NetworkHQ.GetAirbases())
            {
                if (ab == null || ab.disabled || ab.center == null)
                {
                    continue;
                }
                float d = FlatDistance(self, ab.center.GlobalPosition());
                any = Mathf.Min(any, d);
                if (ab.hangars != null && ab.hangars.Count > 0)
                {
                    best = Mathf.Min(best, d);
                }
            }
            return Mathf.Min(best < float.MaxValue ? best : any, 200000f);
        }

        /// <summary>What <c>Rearmer.ProcessRearmRequest</c> could add: no cargo; nuclear weapons only come from an airbase.</summary>
        public static void MissingAmmo(Aircraft a, out float kg, out float cost)
        {
            kg = 0f;
            cost = 0f;
            foreach (WeaponStation ws in a.weaponStations)
            {
                if (ws == null || ws.WeaponInfo == null || ws.WeaponInfo.cargo || ws.WeaponInfo.nuclear || ws.WeaponInfo.massPerRound <= 0f)
                {
                    continue;
                }
                int missing = Mathf.Max(0, ws.FullAmmo - ws.GetAmmoTotal());
                kg += missing * ws.WeaponInfo.massPerRound;
                cost += missing * ws.WeaponInfo.costPerRound;
            }
        }

        private static bool IsTaken(FieldSupply s, BotState self)
        {
            IReadOnlyList<BotState> all = BotRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                BotState o = all[i];
                if (!ReferenceEquals(o, self) && !o.DeathReported && o.Field.Point != null && o.Field.Point.Id == s.Id
                    && o.Aircraft != null && !o.Aircraft.disabled)
                {
                    return true;
                }
            }
            return false;
        }

        public static float FlatDistance(GlobalPosition a, GlobalPosition b)
        {
            float x = a.x - b.x;
            float z = a.z - b.z;
            return Mathf.Sqrt(x * x + z * z);
        }

        /// <summary>The landing state takes over.</summary>
        public static void Land(BotState bot, Pilot pilot)
        {
            FieldRearmState state = bot.Field.State ??= new FieldRearmState(bot);
            pilot.SwitchState(state);
        }

        /// <summary>The bot is supplied: everything that remembers "no weapons" or "low fuel" is read anew.</summary>
        public static void Refreshed(BotState bot, float now)
        {
            Aircraft a = bot.Aircraft;
            AirLoadouts.Forget(a.persistentID.Id);
            PilotProfile.Loadout(bot, force: true);
            PilotBrain b = bot.Brain;
            b.Fuel.LastFuel = a.GetFuelLevel();
            b.Fuel.LastSampleAt = now;
            b.Fuel.State = 0;
            b.Fuel.Rtb = b.Fuel.ForcedRtb;
            b.WinchesterRtb = false;
            bot.IdleSince = double.NaN;
        }

        private static void Trace(BotState bot, string action, string detail, string reason, in FieldBot b)
        {
            FieldRearmBot f = bot.Field;
            TraceEvent e = Event(bot, action, detail, reason);
            e.F3 = b.BaseMeters;
            e.F4 = f.Point != null ? f.SavedSeconds : float.NaN;
            e.F5 = b.MissingKg;
            e.F10 = b.LiftToWeight;
            TraceLog.Emit(ref e, bot);
        }

        public static TraceEvent Event(BotState bot, string action, string detail, string reason)
        {
            FieldRearmBot f = bot.Field;
            var e = TraceEvent.Of(Subsystem.Logistics, TraceKind.FieldRearm);
            e.A = action;
            e.B = detail;
            e.C = reason;
            e.I1 = (int)f.Need;
            e.F7 = bot.Aircraft.GetFuelLevel();
            if (f.Point != null)
            {
                GlobalPosition site = f.Site;
                e.I0 = f.Point.Id;
                e.I2 = (int)f.Point.Gives;
                e.F0 = site.x;
                e.F1 = site.z;
                e.F2 = FlatDistance(bot.Aircraft.GlobalPosition(), site);
                e.F6 = f.Point.Rearmer != null ? f.Point.Rearmer.Capacity : 0f;
            }
            return e;
        }
    }
}
