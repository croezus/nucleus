using System.Collections.Generic;
using Nucleus.AI.Director;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// Asks <see cref="FightWorth"/> whether a bot should fight an enemy aircraft: missiles, reach, airframe, price and numbers of both sides.
    /// One answer per bot and target for 1 s, used by target choice (<c>BrainLoop</c>, <c>TargetGate</c>) and by the WVR / BVR modes, so they
    /// agree. Never refused: missiles as targets, the AWACS of a hunt, a target an own missile still needs support against, gun against gun,
    /// and a bandit the bot cannot get away from (<see cref="UpdateCornered"/>), unless its airframe is no dogfighter.
    /// </summary>
    internal static class FightWorthGate
    {
        private const float CacheSeconds = 1f;
        private const float NearRange = 15000f;
        private const float CorneredRange = 6000f;
        private const float CorneredHoldSeconds = 5f;
        private const float TraceRange = 30000f;
        private const int MaxEntries = 4096;

        private struct Entry
        {
            public float At;
            public bool Allowed;
            public FightEstimate Estimate;
        }

        private static readonly Dictionary<ulong, Entry> ByPair = new Dictionary<ulong, Entry>(512);

        public static void Reset() => ByPair.Clear();

        public static bool On => BrainConfig.OnFeature(BrainConfig.FightWorthEnabled);

        private static float MinRatio => BrainConfig.FightWorthMinRatio.Value;

        /// <summary>A gunless bot with a few short missiles left goes home and gets no new air task (HR1).</summary>
        public static bool ShortMissilesRtb => On && BrainConfig.ShortMissilesRtb.Value;

        /// <summary>False when the fight with <paramref name="target"/> costs more than it can bring.</summary>
        public static bool Allows(BotState bot, Unit target, float range, float now)
        {
            if (!On || !bot.IsDirectorCombatant || !(target is Aircraft enemy) || bot.Aircraft == null)
            {
                return true;
            }
            PilotBrain b = bot.Brain;
            uint id = enemy.persistentID.Id;
            Assignment a = DirectorConfig.On ? bot.Assignment : null;
            if ((b.CorneredBy == id && now < b.CorneredUntil)
                || (a != null && a.AwacsHunt && a.TargetId == id)
                || RaidControl.IsRaidTarget(bot, target)
                || b.LowFlares.FightId == id
                || (b.Bvr.Supporting && b.Launch.InFlight > 0 && ReferenceEquals(b.Target, target)))
            {
                return true;
            }
            return Worth(bot, target, range, now);
        }

        /// <summary>The estimate alone, without the fights that are never refused.</summary>
        public static bool Worth(BotState bot, Unit target, float range, float now)
        {
            if (!On || !(target is Aircraft enemy) || bot.Aircraft == null)
            {
                return true;
            }
            PilotBrain b = bot.Brain;
            uint id = enemy.persistentID.Id;
            Assignment a = DirectorConfig.On ? bot.Assignment : null;
            ulong key = ((ulong)bot.Id << 32) | id;
            bool known = ByPair.TryGetValue(key, out Entry e);
            if (known && now - e.At < CacheSeconds && now >= e.At)
            {
                return e.Allowed;
            }
            AirLoadout own = AirLoadouts.Get(bot.Aircraft, now);
            AirLoadout his = AirLoadouts.Get(enemy, now);
            if (own.GunFighter && own.HasGunAmmo && !his.HasLiveAaMissile())
            {
                return true;
            }
            FightSide ownSide = SideOf(bot.Aircraft, in own);
            ownSide.LowFlares = LowFlares.IsLow(bot);
            FightSide hisSide = SideOf(enemy, in his);
            AircraftParameters ap = bot.Aircraft.GetAircraftParameters();
            var input = new FightInput
            {
                Own = ownSide,
                Enemy = hisSide,
                Bvr = range > Ranges.WvrEntry(ap != null ? ap.turningRadius : 0f, his.IrRange),
                Enemies = EnemiesNear(b, id),
                Friends = FriendsNear(bot, now),
                Task = TaskFactor(a, id),
            };
            FightEstimate est = FightWorth.Evaluate(in input);
            bool allowed = FightWorth.Accept(est.Ratio, MinRatio, known && e.Allowed);
            if (range <= TraceRange && (known ? allowed != e.Allowed : !allowed))
            {
                Trace(bot, allowed ? "accept" : "refuse", enemy, input.Bvr ? "bvr" : "wvr", in est, in input, range);
            }
            if (ByPair.Count >= MaxEntries)
            {
                ByPair.Clear();
            }
            ByPair[key] = new Entry { At = now, Allowed = allowed, Estimate = est };
            return allowed;
        }

        /// <summary>The last answer about a target, for the debug window.</summary>
        public static bool TryGetLast(BotState bot, Unit target, out bool allowed, out FightEstimate estimate)
        {
            allowed = true;
            estimate = default;
            if ((object)target == null || !ByPair.TryGetValue(((ulong)bot.Id << 32) | target.persistentID.Id, out Entry e))
            {
                return false;
            }
            allowed = e.Allowed;
            estimate = e.Estimate;
            return true;
        }

        /// <summary>
        /// A close fighter the bot cannot get away from has to be fought, worth it or not. Held for 5 s, so a nose that swings past does not
        /// end the fight. Not for an outclassed airframe (FW5): it keeps running and weaving, and shoots only in passing.
        /// </summary>
        public static void UpdateCornered(BrainContext c)
        {
            PilotBrain b = c.B;
            if (!On || !c.Own.HasAaMissile || IsOutclassed(c))
            {
                b.CorneredUntil = float.NegativeInfinity;
                return;
            }
            int top = Perception.TopThreat(b);
            if (top >= 0 && b.Contacts[top].Fighter && b.Contacts[top].Range <= CorneredRange && !SeparateMode.CanSeparateFrom(c, top))
            {
                b.CorneredBy = b.Contacts[top].Id;
                b.CorneredUntil = c.Now + CorneredHoldSeconds;
            }
        }

        /// <summary><see cref="FightWorth.Outclassed"/> for this bot. An empty internal gun is not "no gun".</summary>
        public static bool IsOutclassed(BrainContext c)
        {
            if (!On)
            {
                return false;
            }
            FightSide own = SideOf(c.Aircraft, in c.Own);
            return FightWorth.Outclassed(in own) && !AirframeCatalog.CombatKinematicsOf(c.Aircraft.definition).HasInternalGun;
        }

        public static bool IsCornered(BrainContext c) => c.Now < c.B.CorneredUntil;

        /// <summary>
        /// The A-A missiles left are not enough to look for a fight with a typical fighter, for a bot that carries nothing else. The fight it
        /// is in goes on while that fight itself is worth it; with <see cref="ShortMissilesRtb"/> only a close one.
        /// </summary>
        public static bool MissilesNotWorthStaying(BrainContext c, in Capability cap)
        {
            PilotBrain b = c.B;
            if (!On || IsCornered(c) || b.Target is Missile)
            {
                return false;
            }
            Assignment a = DirectorConfig.On ? c.Bot.Assignment : null;
            if (RaidControl.OnAirRaid(c.Bot) && cap.AaStores > 0)
            {
                return false; // the raid was sent with these missiles
            }
            if (a != null && ((a.AwacsHunt && cap.LongAaStores > 0)
                || (a.Role == MissionType.Intercept && a.TargetId != 0
                    && UnitRegistry.TryGetUnit(new PersistentID { Id = a.TargetId }, out Unit t) && t is Missile)))
            {
                return false;
            }
            FightSide own = SideOf(c.Aircraft, in c.Own);
            // An empty gun is not "no gun": those airframes keep the ratio below.
            bool shortOnly = ShortMissilesRtb && FightWorth.ShortMissilesOnly(in own)
                && !AirframeCatalog.CombatKinematicsOf(c.Aircraft.definition).HasInternalGun;
            bool close = b.Mode == BrainMode.Wvr || b.Mode == BrainMode.Merge || b.Mode == BrainMode.Guns;
            bool fighting = shortOnly
                ? close && b.Geo.Valid && b.Geo.Range <= CorneredRange
                : close || b.Mode == BrainMode.Bvr || b.Mode == BrainMode.MissileEngage;
            if (fighting && b.Target != null && b.Geo.Valid && Allows(c.Bot, b.Target, b.Geo.Range, c.Now))
            {
                return false;
            }
            if (shortOnly)
            {
                return true;
            }
            float median = AirframeCatalog.MedianValue;
            if (median <= 0f || !AirframeCatalog.CombatKinematicsOf(c.Aircraft.definition).Known)
            {
                return false;
            }
            return FightWorth.BestAgainstTypical(in own, median) < MinRatio;
        }

        private static FightSide SideOf(Aircraft aircraft, in AirLoadout l)
        {
            AirframeKinematics k = AirframeCatalog.CombatKinematicsOf(aircraft.definition);
            int bvr = 0;
            int ir = 0;
            float reach = 0f;
            for (int i = 0; i < l.AaStationCount; i++)
            {
                WeaponStation s = l.AaStations[i];
                if (s == null || s.Ammo <= 0)
                {
                    continue;
                }
                float r = l.AaSpecs[i].MaxRange;
                reach = Mathf.Max(reach, r);
                if (l.AaSpecs[i].Seeker == AaSeekerKind.Ir)
                {
                    ir += s.Ammo;
                }
                if (r >= FightWorth.BvrMinReach)
                {
                    bvr += s.Ammo;
                }
            }
            return new FightSide
            {
                Agility = FightWorth.Agility(k.TurnRate, k.ThrustWeight, k.MaxSpeed, l.HasGunAmmo),
                Missiles = l.LiveAaMissileCount(),
                BvrMissiles = bvr,
                IrMissiles = ir,
                Reach = reach,
                Gun = l.HasGunAmmo,
                Value = aircraft.definition != null ? aircraft.definition.value : 0f,
            };
        }

        private static int EnemiesNear(PilotBrain b, uint targetId)
        {
            int n = 1;
            for (int i = 0; i < b.ContactCount; i++)
            {
                if (b.Contacts[i].Unit != null && b.Contacts[i].Fighter && b.Contacts[i].Id != targetId && b.Contacts[i].Range <= NearRange)
                {
                    n++;
                }
            }
            return n;
        }

        private static int FriendsNear(BotState bot, float now)
        {
            PilotBrain b = bot.Brain;
            if (now - b.FriendsNearAt < CacheSeconds && now >= b.FriendsNearAt)
            {
                return b.FriendsNear;
            }
            int n = 1;
            Vector3 self = bot.Aircraft.transform.position;
            IReadOnlyList<BotState> all = BotRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                BotState o = all[i];
                if (ReferenceEquals(o, bot) || !o.IsDirectorCombatant || o.DeathReported || o.Faction != bot.Faction || o.Aircraft == null
                    || o.Aircraft.disabled || o.Brain.ShouldRtb
                    || (o.Aircraft.transform.position - self).sqrMagnitude > NearRange * NearRange
                    || o.Aircraft.radarAlt < 50f || !AirLoadouts.Get(o.Aircraft, now).HasLiveAaMissile())
                {
                    continue;
                }
                n++;
            }
            b.FriendsNear = n;
            b.FriendsNearAt = now;
            return n;
        }

        private static float TaskFactor(Assignment a, uint targetId)
        {
            if (a == null)
            {
                return 1f;
            }
            return (a.TargetId != 0 && a.TargetId == targetId) || a.Role == MissionType.Escort ? 1.3f : a.Role == MissionType.Cap ? 1.1f : 1f;
        }

        private static void Trace(BotState bot, string action, Unit target, string regime, in FightEstimate est, in FightInput i, float range)
        {
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.FightWorth);
            e.A = action;
            e.B = target.definition != null ? target.definition.unitName : "";
            e.C = regime;
            e.I0 = target.persistentID.Id;
            e.I1 = i.Own.Missiles;
            e.I2 = i.Enemy.Missiles;
            e.F0 = est.Ratio;
            e.F1 = est.KillChance;
            e.F2 = est.LossChance;
            e.F3 = range;
            e.F4 = i.Enemies;
            e.F5 = i.Friends;
            TraceLog.Emit(ref e, bot);
        }
    }
}
