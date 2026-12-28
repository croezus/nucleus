using System;
using System.Collections.Generic;
using System.Text;

namespace Nucleus.Pure.Director
{
    public enum SlotState : byte
    {
        /// <summary>Free: a bot already in the air may take it until the push.</summary>
        Open,
        /// <summary>Free, and a sortie is asked for to fill it.</summary>
        Ordered,
        Filled,
        /// <summary>Nobody takes it any more (pushed, no airframe for it, the radar is gone, lost twice).</summary>
        Closed,
    }

    /// <summary>One place in a strike package.</summary>
    public sealed class PackageSlot
    {
        public MissionType Role;
        public SlotState State;
        /// <summary>The bot that holds it (0 = none).</summary>
        public uint BotId;
        public double OrderedAt = double.NaN;
        /// <summary>Its first holder was lost before the push; it is not opened a second time.</summary>
        public bool Reopened;

        public bool Free => State == SlotState.Open || State == SlotState.Ordered;
    }

    public enum SlotGateVerdict : byte
    {
        /// <summary>The usual push times apply.</summary>
        Go,
        /// <summary>Hold at the rendezvous: somebody is still coming.</summary>
        Wait,
    }

    public struct SlotGateInput
    {
        public double Now;
        /// <summary>The push time planned for the members the package started with.</summary>
        public double BasePush;
        /// <summary>Longest wait for a slot after <see cref="BasePush"/>, s.</summary>
        public float MaxWait;
        /// <summary>The target may not be attacked without SEAD or a jammer (<see cref="CheckVerdict.NeedSead"/>).</summary>
        public bool NeedsSuppressor;
        public bool HasSuppressor;
        /// <summary>When the last ordered slot was ordered (NaN = none is ordered).</summary>
        public double OrderedAt;
        /// <summary>A sortie launched for this package has not joined it yet.</summary>
        public bool OnTheWay;
    }

    /// <summary>
    /// Slots of a strike package: the director opens them when it plans the package, bots take them until the push, and the package
    /// starts incomplete when nobody else is coming. Zero Unity dependencies.
    /// </summary>
    public static class PackageSlots
    {
        public const float DefaultMaxWait = 180f;

        /// <summary>An ordered slot nobody was launched for within this time does not hold the package, s.</summary>
        public const float OrderGrace = 45f;

        /// <summary>A sortie for an optional slot asks after the required ones of requests that matter as much.</summary>
        public const float OrderPriorityFactor = 0.8f;

        /// <summary>
        /// One slot per aircraft of <paramref name="needs"/>. A pick takes a slot of its own role first, then one its role is the
        /// alternative of. A jammer slot that <see cref="PackagePlanner.Fill"/> skipped (neither picked nor in
        /// <paramref name="unfilled"/>: the SEAD aircraft jams for itself) is left out.
        /// </summary>
        public static void Build(IReadOnlyList<SlotNeed> needs, IReadOnlyList<SlotPick> picks, IReadOnlyList<SlotNeed> unfilled, List<PackageSlot> slots)
        {
            slots.Clear();
            var alternatives = new List<MissionType>(needs.Count);
            for (int n = 0; n < needs.Count; n++)
            {
                SlotNeed need = needs[n];
                if (need.Role == MissionType.Soj && !Picked(picks, MissionType.Soj) && !Listed(unfilled, MissionType.Soj))
                {
                    continue;
                }
                for (int k = 0; k < need.Count; k++)
                {
                    slots.Add(new PackageSlot { Role = need.Role });
                    alternatives.Add(need.Alternative);
                }
            }
            for (int pass = 0; pass < 2; pass++)
            {
                for (int p = 0; p < picks.Count; p++)
                {
                    if (Holds(slots, picks[p].Id))
                    {
                        continue;
                    }
                    for (int i = 0; i < slots.Count; i++)
                    {
                        if (slots[i].Free && (pass == 0 ? slots[i].Role : alternatives[i]) == picks[p].Role)
                        {
                            slots[i].Role = picks[p].Role;
                            Take(slots[i], picks[p].Id);
                            break;
                        }
                    }
                }
            }
        }

        public static void Take(PackageSlot slot, uint botId)
        {
            slot.State = SlotState.Filled;
            slot.BotId = botId;
            slot.OrderedAt = double.NaN;
        }

        /// <summary>
        /// Slots whose holder is no longer in the package (<paramref name="isMember"/>): open again once before the push, else closed.
        /// </summary>
        public static void Sync(List<PackageSlot> slots, Func<uint, bool> isMember, bool pushed)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                PackageSlot s = slots[i];
                if (s.State != SlotState.Filled || isMember(s.BotId))
                {
                    continue;
                }
                s.BotId = 0;
                s.State = pushed || s.Reopened ? SlotState.Closed : SlotState.Open;
                s.Reopened = true;
            }
        }

        /// <summary>Adds one open slot of a role unless a slot of it exists that is not closed. True = added.</summary>
        public static bool Ensure(List<PackageSlot> slots, MissionType role)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].Role == role && slots[i].State != SlotState.Closed)
                {
                    return false;
                }
            }
            slots.Add(new PackageSlot { Role = role });
            return true;
        }

        /// <summary>Closes the free slots of a role (<see cref="MissionType.None"/> = of every role). Returns how many.</summary>
        public static int Close(List<PackageSlot> slots, MissionType role = MissionType.None)
        {
            int n = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].Free && (role == MissionType.None || slots[i].Role == role))
                {
                    slots[i].State = SlotState.Closed;
                    n++;
                }
            }
            return n;
        }

        public static PackageSlot FreeOf(List<PackageSlot> slots, MissionType role)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].Free && slots[i].Role == role)
                {
                    return slots[i];
                }
            }
            return null;
        }

        public static bool AnyFree(List<PackageSlot> slots)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].Free)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>A free attack slot keeps the package from pushing before its push time; a free escort slot does not.</summary>
        public static bool AnyFreeAttack(List<PackageSlot> slots)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].Free && MissionTypes.IsAttack(slots[i].Role))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>When the newest ordered slot was ordered, NaN = none is.</summary>
        public static double LastOrder(List<PackageSlot> slots)
        {
            double at = double.NaN;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].State == SlotState.Ordered && (double.IsNaN(at) || slots[i].OrderedAt > at))
                {
                    at = slots[i].OrderedAt;
                }
            }
            return at;
        }

        /// <summary>The free slots as needs without a minimum: escorts only, or everything but escorts.</summary>
        public static void FreeNeeds(List<PackageSlot> slots, bool escorts, List<SlotNeed> needs)
        {
            needs.Clear();
            for (int i = 0; i < slots.Count; i++)
            {
                PackageSlot s = slots[i];
                if (!s.Free || (s.Role == MissionType.Escort) != escorts)
                {
                    continue;
                }
                bool merged = false;
                for (int n = 0; n < needs.Count && !merged; n++)
                {
                    if (needs[n].Role == s.Role)
                    {
                        needs[n] = new SlotNeed(s.Role, needs[n].Count + 1, 0);
                        merged = true;
                    }
                }
                if (!merged)
                {
                    needs.Add(new SlotNeed(s.Role, 1, 0));
                }
            }
        }

        /// <summary>A bot joins only when it reaches the rendezvous before the package gives up waiting.</summary>
        public static bool CanJoin(double now, float eta, bool pushed, double basePush, float maxWait)
            => !pushed && now + eta <= basePush + Math.Max(0f, maxWait);

        /// <summary>The push time after a bot that needs <paramref name="eta"/> s joined: never earlier than planned, never past the longest wait.</summary>
        public static double PushAfterJoin(double now, float eta, double pushTime, double basePush, float margin, float maxWait)
            => Math.Max(pushTime, Math.Min(now + eta + margin, basePush + Math.Max(0f, maxWait)));

        public static SlotGateVerdict Gate(in SlotGateInput i)
        {
            if (i.NeedsSuppressor && !i.HasSuppressor)
            {
                return SlotGateVerdict.Wait; // the director ends the package when nobody came in time
            }
            if (double.IsNaN(i.OrderedAt) || i.Now >= i.BasePush + i.MaxWait)
            {
                return SlotGateVerdict.Go;
            }
            return i.OnTheWay || i.Now - i.OrderedAt < OrderGrace ? SlotGateVerdict.Wait : SlotGateVerdict.Go;
        }

        /// <summary>"STRIKE 2/2 · SEAD 0/1 (ordered) · SOJ 1/1"; closed slots are not counted. Empty without slots.</summary>
        public static string Describe(List<PackageSlot> slots)
        {
            var sb = new StringBuilder(48);
            for (int t = 1; t <= (int)MissionType.Escort; t++)
            {
                int all = 0;
                int filled = 0;
                bool ordered = false;
                for (int i = 0; i < slots.Count; i++)
                {
                    PackageSlot s = slots[i];
                    if ((int)s.Role != t || s.State == SlotState.Closed)
                    {
                        continue;
                    }
                    all++;
                    filled += s.State == SlotState.Filled ? 1 : 0;
                    ordered |= s.State == SlotState.Ordered;
                }
                if (all == 0)
                {
                    continue;
                }
                if (sb.Length > 0)
                {
                    sb.Append(" · ");
                }
                sb.Append(MissionTypes.Name((MissionType)t).ToUpperInvariant()).Append(' ').Append(filled).Append('/').Append(all);
                if (ordered)
                {
                    sb.Append(" (ordered)");
                }
            }
            return sb.ToString();
        }

        private static bool Holds(List<PackageSlot> slots, uint botId)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].State == SlotState.Filled && slots[i].BotId == botId)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool Picked(IReadOnlyList<SlotPick> picks, MissionType role)
        {
            for (int i = 0; i < picks.Count; i++)
            {
                if (picks[i].Role == role)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool Listed(IReadOnlyList<SlotNeed> needs, MissionType role)
        {
            for (int i = 0; i < needs.Count; i++)
            {
                if (needs[i].Role == role)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
