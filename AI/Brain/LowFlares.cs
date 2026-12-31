using Nucleus.AI.Director;
using Nucleus.AI.Tactics;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// Asks <see cref="LowFlarePolicy"/> whether a combat plane low on flares goes home (<see cref="PilotBrain.FlaresRtb"/>) or finishes its
    /// close fight. While it fights the go-home flag stays off, so the fight modes work as usual. An own missile that needs support, a laser
    /// on a target and a stratobomb dive are finished first. AWACS and jammers have their own rules for leaving.
    /// </summary>
    internal static class LowFlares
    {
        /// <summary>A dogfight counts as going on this long after its last mode (a missile defence in between).</summary>
        private const float EngagedSeconds = 10f;

        public static bool On => BrainConfig.OnFeature(BrainConfig.LowFlares);

        /// <summary>Whether the bot has flares for about one more missile only.</summary>
        public static bool IsLow(BotState bot)
        {
            Aircraft a = bot.Aircraft;
            byte station = PilotProfile.Loadout(bot).FlareStation;
            return On && a != null && station != CountermeasureAccess.None && LowFlarePolicy.IsLow(
                CountermeasureAccess.Ammo(a.countermeasureManager, station), bot.Tactics.FlaresMax, BrainConfig.LowFlareCount.Value);
        }

        public static void Update(BrainContext c)
        {
            PilotBrain b = c.B;
            LowFlareState s = b.LowFlares;
            if (BrainLoop.IsDogfight(b.Mode) || b.Mode == BrainMode.MissileEngage)
            {
                s.LastFightAt = c.Now;
            }
            if (!On || !IsLow(c.Bot) || IsSupport(c))
            {
                Set(c, LowFlareAction.None, "stocked", -1);
                return;
            }
            if (RaidControl.Active(c.Bot))
            {
                Set(c, LowFlareAction.None, "raid", -1);
                return;
            }
            if (s.Action != LowFlareAction.Leave
                && ((b.Bvr.Supporting && b.Launch.InFlight > 0) || b.Egress.LaserOut || StratobombMode.IsInDive(b)))
            {
                return;
            }
            int i = Opponent(c);
            var input = new LowFlareInput
            {
                Flares = CountermeasureAccess.Ammo(c.Aircraft.countermeasureManager, PilotProfile.Loadout(c.Bot).FlareStation),
                MaxFlares = c.Bot.Tactics.FlaresMax,
                LowCount = BrainConfig.LowFlareCount.Value,
                Opponent = i >= 0,
                Engaged = c.Now - s.LastFightAt <= EngagedSeconds,
                Armed = c.Own.Armed,
                Previous = s.Action,
                SinceChange = c.Now - s.ChangedAt,
            };
            if (i >= 0)
            {
                ContactView v = b.Contacts[i];
                Vec3 pos = BrainContext.V(v.PosAt(c.Now));
                float entry = Ranges.WvrEntry(c.TurnRadius, v.HisIr);
                input.Range = v.Range;
                input.InWvr = v.Range <= (s.Action == LowFlareAction.Fight ? Ranges.WvrExit(entry) : entry);
                input.Ata = Geometry.OffNose(c.Self, c.Fwd, pos);
                input.HisAta = Geometry.HisNoseOnUs(pos, BrainContext.V(v.Fwd), c.Self);
                input.CanSeparate = SeparateMode.CanSeparateFrom(c, i);
                input.Outclassed = FightWorthGate.IsOutclassed(c);
                input.Worth = FightWorthGate.Worth(c.Bot, v.Unit, v.Range, c.Now);
            }
            LowFlareAction action = LowFlarePolicy.Decide(in input, out string reason);
            Set(c, action, reason, i, input.Flares, input.Ata, input.HisAta);
        }

        /// <summary>The fighter that presses the bot, else the aircraft it fights. -1 = none.</summary>
        private static int Opponent(BrainContext c)
        {
            PilotBrain b = c.B;
            int target = b.Target is Aircraft && !b.Target.disabled && !BdaGuard.OutFor(b.Target) ? b.FindContact(b.Target.persistentID.Id) : -1;
            int top = Perception.TopThreat(b);
            if (top >= 0 && (!b.Contacts[top].Fighter || b.Contacts[top].Unit == null))
            {
                top = -1;
            }
            if (top >= 0 && (target < 0 || (b.Contacts[top].Range <= LowFlarePolicy.CorneredRange && !SeparateMode.CanSeparateFrom(c, top))))
            {
                return b.Contacts[top].Range <= SeparateMode.WinchesterRange || top == target ? top : target;
            }
            return target;
        }

        private static bool IsSupport(BrainContext c)
        {
            if (!c.Bot.IsDirectorCombatant || PilotProfile.Loadout(c.Bot).IsAwacs || AircraftSubClassifier.IsAwacs(c.Bot.SubClass)
                || c.Bot.SubClass == AircraftSubClass.EwSoj)
            {
                return true;
            }
            Assignment a = c.Bot.Assignment;
            return (a != null && (a.Role == MissionType.Awacs || a.Role == MissionType.Soj)) || CapabilityReader.Of(c.Aircraft).Radome;
        }

        private static void Set(BrainContext c, LowFlareAction action, string reason, int contact, int flares = -1, float ata = float.NaN, float hisAta = float.NaN)
        {
            LowFlareState s = c.B.LowFlares;
            s.FightId = action == LowFlareAction.Fight && contact >= 0 ? c.B.Contacts[contact].Id : 0u;
            if (action == s.Action)
            {
                return;
            }
            s.Action = action;
            s.ChangedAt = c.Now;
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.LowFlares);
            e.A = action == LowFlareAction.Fight ? "fight" : action == LowFlareAction.Leave ? "leave" : "end";
            e.B = reason;
            e.C = BrainModes.Name(c.B.Mode);
            e.I0 = contact >= 0 ? c.B.Contacts[contact].Id : 0u;
            e.I1 = flares;
            e.I2 = c.Bot.Tactics.FlaresMax;
            e.F0 = contact >= 0 ? c.B.Contacts[contact].Range : float.NaN;
            e.F1 = ata;
            e.F2 = hisAta;
            TraceLog.Emit(ref e, c.Bot);
        }
    }
}
