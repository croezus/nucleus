using System.Collections.Generic;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Risk;

namespace Nucleus.AI.Logistics
{
    /// <summary>
    /// Tracks friendly hold-position air-defence vehicles (<c>GroundVehicle.GetHoldPosition() == true</c>).
    /// When one is destroyed, records a <see cref="HoldAdSlot"/> so <see cref="LogisticsDirector"/> can replace it
    /// via a free/depot ground AD unit or a transport helicopter.
    /// </summary>
    internal static class HoldPositionTracker
    {
        private struct TrackedAd
        {
            public FactionHQ Hq;
            public XZ Position;
        }

        private static readonly Dictionary<uint, TrackedAd> Tracked = new Dictionary<uint, TrackedAd>();
        private static readonly Dictionary<FactionHQ, List<HoldAdSlot>> SlotsByHq = new Dictionary<FactionHQ, List<HoldAdSlot>>();
        private static readonly List<uint> DeadScratch = new List<uint>(16);
        private static int _nextSlotId = 1;

        public static void Reset()
        {
            Tracked.Clear();
            SlotsByHq.Clear();
            DeadScratch.Clear();
            _nextSlotId = 1;
        }

        /// <summary>Updates tracked hold-position ADs for <paramref name="hq"/> and records newly destroyed ones.</summary>
        public static void Scan(FactionHQ hq, double now, in LogisticsTuning tuning)
        {
            if (hq == null)
            {
                return;
            }
            // 1. Register / update all live friendly hold-position AD vehicles.
            foreach (PersistentID pid in hq.factionUnits)
            {
                if (!UnitRegistry.TryGetUnit(pid, out Unit unit) || unit == null || unit.disabled)
                {
                    continue;
                }
                if (!(unit is GroundVehicle gv) || gv.IsSlung())
                {
                    continue;
                }
                if (LogisticsCatalog.RoleOf(gv.definition) != GroundRole.AirDefence)
                {
                    continue;
                }
                if (GroundRearmShuttle.IsShuttling(pid.Id))
                {
                    // Preserve original hold-position coordinates while temporarily shuttling to ammo.
                    continue;
                }
                if (LogisticsDirector.IsEnRoute(pid.Id))
                {
                    // On hold only for the drive: a loss on the road is not a lost AD site.
                    Tracked.Remove(pid.Id);
                    continue;
                }
                if (LogisticsDirector.IsStray(pid.Id))
                {
                    // Stranded short of its spot: the airbase survey replaces it, nothing goes to this place.
                    Tracked.Remove(pid.Id);
                    continue;
                }
                if (!gv.GetHoldPosition())
                {
                    // No longer holding position (e.g. player released it): stop tracking.
                    Tracked.Remove(pid.Id);
                    continue;
                }
                GlobalPosition gp = gv.GlobalPosition();
                Tracked[pid.Id] = new TrackedAd { Hq = hq, Position = new XZ(gp.x, gp.z) };
            }

            // 2. Detect tracked ADs of this faction that died or vanished.
            DeadScratch.Clear();
            foreach (var kv in Tracked)
            {
                if (kv.Value.Hq != hq)
                {
                    continue;
                }
                if (!UnitRegistry.TryGetUnit(new PersistentID { Id = kv.Key }, out Unit unit) || unit == null || unit.disabled || unit.NetworkHQ != hq)
                {
                    DeadScratch.Add(kv.Key);
                }
            }
            for (int i = 0; i < DeadScratch.Count; i++)
            {
                uint id = DeadScratch[i];
                TrackedAd lost = Tracked[id];
                Tracked.Remove(id);
                RecordLoss(hq, lost.Position, now, in tuning, id);
            }

            // 3. Prune expired slots.
            if (SlotsByHq.TryGetValue(hq, out List<HoldAdSlot> slots))
            {
                for (int i = slots.Count - 1; i >= 0; i--)
                {
                    if (now - slots[i].LostAt > tuning.HoldAdSlotExpireSeconds)
                    {
                        slots.RemoveAt(i);
                    }
                }
            }
        }

        private static void RecordLoss(FactionHQ hq, XZ pos, double now, in LogisticsTuning tuning, uint lostUnitId)
        {
            if (!SlotsByHq.TryGetValue(hq, out List<HoldAdSlot> slots))
            {
                slots = new List<HoldAdSlot>(8);
                SlotsByHq[hq] = slots;
            }
            for (int i = 0; i < slots.Count; i++)
            {
                HoldAdSlot s = slots[i];
                if (XZ.Distance(s.Position, pos) <= tuning.HoldSlotCoverRadiusMeters)
                {
                    s.LostAt = now;
                    s.LossCount++;
                    slots[i] = s;
                    TraceSlot(hq, "hold_lost", s.SlotId, lostUnitId, pos, s.LossCount);
                    return;
                }
            }
            var slot = new HoldAdSlot
            {
                SlotId = _nextSlotId++,
                Position = pos,
                LostAt = now,
                LossCount = 1,
                LastAttemptAt = 0.0,
            };
            slots.Add(slot);
            TraceSlot(hq, "hold_lost", slot.SlotId, lostUnitId, pos, 1);
        }

        public static List<HoldAdSlot> SlotsOf(FactionHQ hq)
        {
            return hq != null && SlotsByHq.TryGetValue(hq, out List<HoldAdSlot> list) ? list : null;
        }

        public static void MarkAttempt(FactionHQ hq, int slotId, double now)
        {
            if (hq == null || !SlotsByHq.TryGetValue(hq, out List<HoldAdSlot> slots))
            {
                return;
            }
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == slotId)
                {
                    HoldAdSlot s = slots[i];
                    s.LastAttemptAt = now;
                    slots[i] = s;
                    return;
                }
            }
        }

        public static void MarkCovered(FactionHQ hq, int slotId)
        {
            if (hq == null || !SlotsByHq.TryGetValue(hq, out List<HoldAdSlot> slots))
            {
                return;
            }
            for (int i = slots.Count - 1; i >= 0; i--)
            {
                if (slots[i].SlotId == slotId)
                {
                    slots.RemoveAt(i);
                    return;
                }
            }
        }

        private static void TraceSlot(FactionHQ hq, string action, int slotId, uint unitId, XZ pos, int count)
        {
            var e = TraceEvent.Of(Subsystem.Logistics, TraceKind.Logistics);
            e.Faction = hq != null && hq.faction != null ? hq.faction.factionName : "none";
            e.A = action;
            e.B = "hold_ad";
            e.I0 = slotId;
            e.I1 = unitId;
            e.F0 = (float)pos.X;
            e.F1 = (float)pos.Z;
            e.F4 = count;
            TraceLog.Emit(ref e, null);
        }
    }
}
