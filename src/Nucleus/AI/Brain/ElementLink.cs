using Nucleus.AI.Element;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Element;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// The brain's side of the element contract (Stage 3 / 0.18.0): a fresh <see cref="ElementTask"/> for the bandit the brain fights
    /// replaces the solo profile's step. Otherwise (solo sortie, old task, different bandit) the solo profile flies seamlessly.
    /// </summary>
    internal static class ElementLink
    {
        public static bool TryApply(BrainContext c)
        {
            PilotBrain b = c.B;
            BvrState s = b.Bvr;
            ElementSlot slot = c.Bot.Element;
            bool usable = ElementConfig.On && slot != null && slot.Task.Valid && c.Now - slot.Task.IssuedAt <= ElementController.TaskMaxAge
                && b.Target != null && b.Target.persistentID.Id == slot.Task.TargetId;
            if (!usable)
            {
                if (s.ElementControlled)
                {
                    s.ElementControlled = false;
                    s.Profile = BvrProfileKind.None;
                    s.ElementProfile = PairProfile.None;
                    s.OffsetMeters = 0f;
                    s.SplitDeg = 0f;
                    s.Tactic = Tactic.Shooter;
                    s.CoverMayShoot = false;
                }
                return false;
            }
            ElementTask t = slot.Task;
            bool changed = !s.ElementControlled || s.Step != t.Step || s.ElementProfile != t.Profile || s.Tactic != t.Tactic;
            s.ElementControlled = true;
            s.ElementProfile = t.Profile;
            s.Profile = BvrProfileKind.None;
            s.ProfileTarget = t.TargetId;
            s.Step = t.Step;
            s.StepUntil = t.Until;
            s.StepStartRange = b.Geo.Range;
            s.Side = t.Side;
            s.OffsetMeters = t.OffsetMeters;
            s.SplitDeg = t.SplitDeg;
            s.Tactic = t.Tactic;
            s.CoverMayShoot = t.CoverMayShoot;
            if (changed)
            {
                var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainProfile);
                e.A = s.ProfileName;
                e.B = s.StepName;
                e.I0 = t.TargetId;
                e.F0 = -1f;
                e.F1 = b.Geo.Range;
                e.F2 = s.Mar;
                e.F3 = s.Dor;
                e.F4 = s.Commit;
                TraceLog.Emit(ref e, c.Bot);
            }
            return true;
        }
    }
}
