using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Tactics;
using UnityEngine;

namespace Nucleus.AI.Tactics
{
    /// <summary>
    /// BDA hold (ROADMAP phase 2, open item since 0.3.1: 7 of 15 launches went at a target already hit or with its pilot out).
    /// IL 0.34.6: <c>Missile.Detonate</c> disables the missile (→ <c>DeregisterMissile</c>) and then clears its target, so the target's
    /// <c>missileAttacks</c> drops back and the vanilla gate <c>missileAttacks ≤ CalcAttacksNeeded</c> reopens at once; the per-frame fire
    /// path in <c>UseMissiles</c> checks only <c>disabled</c>, range, angle and 2.5 s. An ejecting aircraft sets <c>ejected</c> at once but
    /// is disabled only after the ejection sequence (1–3 s), and the AI decides to eject only every 5 s. Nothing in vanilla reads
    /// <c>HasEjected</c>. This guard holds a shooter off a target its own missile just hit and vetoes any target whose pilot is out.
    /// A broken airframe is vetoed only for a short time: if it still flies after that, it is a target again (tracker #69).
    /// </summary>
    internal static class BdaGuard
    {
        private const string ActionHold = "hold";
        private const string ActionVeto = "veto";
        private const string ActionOut = "out";
        private const string ActionFlying = "flying";
        private const string ActionFights = "fights_on";
        public const string ByMissile = "missile";
        public const string ByVanilla = "vanilla";
        public const string ByBrain = "brain";

        // Aircraft id → level time at which the airframe was first seen broken. Main thread only.
        private static readonly Dictionary<uint, float> BrokenSince = new Dictionary<uint, float>();
        private static readonly HashSet<uint> TracedFlying = new HashSet<uint>();

        /// <summary>The feature switch; it serves vanilla bots (Tactics on) and brain bots.</summary>
        public static bool On => TacticsConfig.Bda != null && TacticsConfig.Bda.Value && TacticsConfig.Enabled.Value;

        /// <summary>Scene change: no aircraft of the old scene is kept.</summary>
        public static void Reset()
        {
            BrokenSince.Clear();
            TracedFlying.Clear();
        }

        /// <summary>The aircraft is destroyed.</summary>
        public static void Forget(uint id)
        {
            BrokenSince.Remove(id);
            TracedFlying.Remove(id);
        }

        /// <summary>Pilot out or airframe broken (any shooter). False for non-aircraft and missing units.</summary>
        public static bool IsOut(Unit target)
        {
            if (!(target is Aircraft a) || a == null)
            {
                return false;
            }
            float detached = a.partDamageTracker != null ? a.partDamageTracker.GetDetachedRatio() : 0f;
            float limit = TacticsConfig.BdaDetachedLimit.Value;
            uint id = a.persistentID.Id;
            float brokenSeconds = 0f;
            if (!BdaRules.IsBroken(detached, limit))
            {
                if (BrokenSince.Count > 0)
                {
                    Forget(id); // repaired, or the limit was raised
                }
            }
            else if (!a.disabled)
            {
                float now = Time.timeSinceLevelLoad;
                if (BrokenSince.TryGetValue(id, out float since))
                {
                    brokenSeconds = now - since;
                }
                else
                {
                    BrokenSince[id] = now;
                }
            }
            bool isOut = BdaRules.IsOut(a.HasEjected(), detached, limit, brokenSeconds, TacticsConfig.BdaBrokenGrace.Value,
                TacticsConfig.BdaWreckLimit.Value);
            if (!isOut && brokenSeconds > 0f && TracedFlying.Add(id))
            {
                TraceFlying(id, detached);
            }
            return isOut;
        }

        /// <summary>The guard is on and <paramref name="target"/> is out: brain modes treat it like a disabled unit.</summary>
        public static bool OutFor(Unit target) => On && IsOut(target);

        /// <summary>What this shooter may do against <paramref name="target"/> now.</summary>
        public static BdaVerdict Judge(BotState bot, Unit target, float now)
        {
            if ((object)target == null || target == null)
            {
                return BdaVerdict.Clear;
            }
            bool held = bot.Tactics.Bda.IsHeld(target.persistentID.Id, now);
            return BdaRules.Judge(IsOut(target), held);
        }

        /// <summary>
        /// One of the bot's own missiles was deregistered. Called before <c>Missile.Detonate</c> clears the target (IL: disabled first),
        /// so <c>targetID</c> is still the target. A detonation next to a live target starts the hold.
        /// </summary>
        public static void OnOwnMissileEnd(BotState bot, Missile missile)
        {
            if (!On || missile == null)
            {
                return;
            }
            if (!UnitRegistry.TryGetUnit(missile.targetID, out Unit target) || (object)target == null || target == null || target.disabled)
            {
                return;
            }
            float miss = Vector3.Distance(missile.transform.position, target.transform.position);
            if (!BdaRules.StartsHold(miss, TacticsConfig.BdaHitRadius.Value))
            {
                return;
            }
            float now = Time.timeSinceLevelLoad;
            float until = now + TacticsConfig.BdaHoldSeconds.Value;
            bot.Tactics.Bda.Hold(target.persistentID.Id, until);
            bot.Tactics.LastBdaVeto = 0;
            bot.Tactics.BdaLookId = target.persistentID.Id;
            bot.Tactics.BdaLookAt = now;
            bot.Tactics.BdaLookDetached = Detached(target);
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.BdaHold);
            e.A = ActionHold;
            e.B = ByMissile;
            e.I0 = target.persistentID.Id;
            e.I1 = missile.persistentID.Id;
            e.F0 = miss;
            e.F1 = until;
            e.F2 = Detached(target);
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>V15: ends the look at a target that visibly fights on in a dogfight (<see cref="BdaRules.StillFighting"/>).</summary>
        public static void LookAgain(BotState bot, Unit target, float now, bool inWvr, bool manoeuvring)
        {
            uint id = target.persistentID.Id;
            TacticsState t = bot.Tactics;
            if (t.BdaLookId != id || !t.Bda.IsHeld(id, now)
                || !BdaRules.StillFighting(inWvr, now - t.BdaLookAt, t.BdaLookDetached, Detached(target), manoeuvring))
            {
                return;
            }
            t.Bda.Release(id);
            t.BdaLookId = 0;
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.BdaHold);
            e.A = ActionFights;
            e.B = ByBrain;
            e.I0 = id;
            e.F0 = float.NaN;
            e.F1 = float.NaN;
            e.F2 = Detached(target);
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>Writes a veto once per target (the guards run per frame).</summary>
        public static void TraceVeto(BotState bot, Unit target, BdaVerdict verdict, string by)
        {
            uint id = target.persistentID.Id;
            if (bot.Tactics.LastBdaVeto == id)
            {
                return;
            }
            bot.Tactics.LastBdaVeto = id;
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.BdaHold);
            e.A = verdict == BdaVerdict.Out ? ActionOut : ActionVeto;
            e.B = by;
            e.I0 = id;
            e.F0 = float.NaN;
            e.F1 = verdict == BdaVerdict.Hold ? bot.Tactics.Bda.HeldUntil(id) : float.NaN;
            e.F2 = Detached(target);
            TraceLog.Emit(ref e, bot);
        }

        /// <summary>Once per aircraft: broken, but it still flies, so it is a target again.</summary>
        private static void TraceFlying(uint id, float detached)
        {
            var e = TraceEvent.Of(Subsystem.Tactics, TraceKind.BdaHold);
            e.A = ActionFlying;
            e.I0 = id;
            e.F0 = float.NaN;
            e.F1 = float.NaN;
            e.F2 = detached;
            TraceLog.Emit(ref e, null);
        }

        private static float Detached(Unit target)
        {
            return target is Aircraft a && a != null && a.partDamageTracker != null ? a.partDamageTracker.GetDetachedRatio() : float.NaN;
        }
    }
}
