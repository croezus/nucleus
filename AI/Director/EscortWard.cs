using Nucleus.AI.Brain;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// EL1: which bandits an escort may fight, read from the game for <see cref="EscortLeash"/>. One rule for the brain
    /// (<c>BrainLoop.AllowedAirTarget</c>) and for vanilla's target choice (<see cref="TargetGate"/>).
    /// </summary>
    internal static class EscortWard
    {
        private const float TraceSeconds = 10f;

        /// <summary>The live aircraft the escort protects. From the unit registry: an HVT may be a player's aircraft, which BotRegistry does not know.</summary>
        public static bool TryLead(Assignment a, out Unit lead)
        {
            lead = null;
            if (a == null || a.LeadId == 0)
            {
                return false;
            }
            BotState bot = BotRegistry.FindById(a.LeadId);
            return (bot == null || !bot.DeathReported)
                && UnitRegistry.TryGetUnit(new PersistentID { Id = a.LeadId }, out lead) && lead != null && !lead.disabled;
        }

        /// <summary>Whether an escort may fight <paramref name="target"/>, known at <paramref name="pos"/>.</summary>
        public static bool Allows(BotState bot, Unit target, GlobalPosition pos)
        {
            EscortLeashInput inp = Read(bot, target, pos);
            return EscortLeash.Allows(in inp);
        }

        /// <summary>An escort in the push gives up <paramref name="target"/>: traced once per target. False for every other role.</summary>
        public static bool BreaksOff(BotState bot, Unit target)
        {
            Assignment a = bot.Assignment;
            if (!DirectorConfig.On || a == null || a.Role != MissionType.Escort || a.Phase == AssignmentPhase.Ingress)
            {
                return false;
            }
            int i = bot.Brain.FindContact(target.persistentID.Id);
            GlobalPosition pos = i >= 0 ? bot.Brain.Contacts[i].PosAt(Time.timeSinceLevelLoad) : target.GlobalPosition();
            EscortLeashInput inp = Read(bot, target, pos);
            if (EscortLeash.Allows(in inp))
            {
                return false;
            }
            if (inp.InFight && bot.EscortBrokeOff != target.persistentID.Id)
            {
                bot.EscortBrokeOff = target.persistentID.Id;
                Trace(bot, "break_off", target.persistentID.Id, in inp);
            }
            return true;
        }

        /// <summary>Every 10 s in the push: how far the escort is from the aircraft it protects.</summary>
        public static void Tick(BotState bot, float now)
        {
            Assignment a = bot.Assignment;
            if (a == null || a.Role != MissionType.Escort || a.Phase == AssignmentPhase.Ingress || now < bot.EscortTraceAt + TraceSeconds)
            {
                return;
            }
            bot.EscortTraceAt = now;
            bot.EscortBrokeOff = 0;
            if (!TryLead(a, out Unit lead))
            {
                return;
            }
            EscortLeashInput inp = default;
            inp.SelfToWard = Distance(bot.Aircraft.GlobalPosition(), lead.GlobalPosition());
            Trace(bot, "ward", bot.Brain.Target != null ? bot.Brain.Target.persistentID.Id : 0u, in inp);
        }

        private static EscortLeashInput Read(BotState bot, Unit target, GlobalPosition pos)
        {
            Assignment a = bot.Assignment;
            PilotBrain b = bot.Brain;
            uint id = target.persistentID.Id;
            GlobalPosition self = bot.Aircraft.GlobalPosition();
            int i = b.FindContact(id);
            var inp = new EscortLeashInput
            {
                Ingress = a.Phase == AssignmentPhase.Ingress,
                ToSelf = Distance(self, pos),
                // Without the brain there are no contacts: then any bandit nearby counts as a threat, as before.
                Hot = i >= 0 ? b.Contacts[i].Hot : !BrainConfig.On,
                Attacks = (i >= 0 && b.Contacts[i].Locked) || HasMissileOn(bot, id),
                InFight = ReferenceEquals(b.Target, target),
                SupportsMissile = b.Bvr.Supporting && b.Launch.InFlight > 0,
                SelfDefence = DirectorConfig.SelfDefenceRadius.Value,
                Tether = DirectorConfig.EscortTether.Value,
                NewFightLeash = DirectorConfig.EscortLeash.Value,
                FightLeash = DirectorConfig.EscortBreakOff.Value,
            };
            Vector3 wardVel = Vector3.zero;
            var ward = default(GlobalPosition);
            if (TryLead(a, out Unit lead))
            {
                inp.HasWard = true;
                ward = lead.GlobalPosition();
                wardVel = lead.rb != null ? lead.rb.linearVelocity : Vector3.zero;
            }
            else if (a.HasAnchor && !inp.Ingress)
            {
                inp.HasWard = true;
                ward = new GlobalPosition((float)a.Anchor.X, pos.y, (float)a.Anchor.Z);
            }
            if (inp.HasWard)
            {
                inp.ToWard = Distance(ward, pos);
                inp.SelfToWard = Distance(ward, self);
                if (i >= 0 && inp.ToWard > 1f)
                {
                    var los = new Vector3(pos.x - ward.x, 0f, pos.z - ward.z);
                    inp.WardClosure = Vector3.Dot(los / inp.ToWard, wardVel - b.Contacts[i].Vel);
                }
            }
            return inp;
        }

        private static float Distance(GlobalPosition a, GlobalPosition b) => (float)XZ.Distance(new XZ(a.x, a.z), new XZ(b.x, b.z));

        private static bool HasMissileOn(BotState bot, uint shooter)
        {
            for (int i = 0; i < bot.Tactics.Threats.Count; i++)
            {
                Missile m = bot.Tactics.Threats[i].Missile;
                if (m != null && !m.disabled && m.owner != null && m.owner.persistentID.Id == shooter)
                {
                    return true;
                }
            }
            return false;
        }

        private static void Trace(BotState bot, string action, uint target, in EscortLeashInput inp)
        {
            var e = TraceEvent.Of(Subsystem.Director, TraceKind.EscortLeash);
            e.A = action;
            e.I0 = bot.Assignment.LeadId;
            e.I1 = target;
            e.F0 = inp.SelfToWard;
            e.F1 = inp.ToSelf;
            e.F2 = inp.ToWard;
            TraceLog.Emit(ref e, bot);
        }
    }
}
