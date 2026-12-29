using System.Collections.Generic;
using Nucleus.AI.Tactics;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Compat;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// CE2: countermeasures against radar missiles while CNO-EVIL runs, for the pilot brain, helicopters and transports: chaff and active decoys
    /// are ejected here, the ECM stays with the caller. Choice: <see cref="RadarCounter"/>. Only used while <see cref="CnoEvilCompat.Active"/>.
    /// </summary>
    internal static class RadarDefence
    {
        /// <summary>How long the trigger is held for one cartridge, s.</summary>
        private const float PulseSeconds = 0.15f;

        private struct Used
        {
            public int Chaff;
            public int Decoys;
        }

        private struct Pulse
        {
            public Aircraft Aircraft;
            public byte Station;
            public float Until;
        }

        /// <summary>What went out against each missile (a missile has one target, so its id is enough).</summary>
        private static readonly Dictionary<uint, Used> UsedByMissile = new Dictionary<uint, Used>();
        private static readonly List<Pulse> Pulses = new List<Pulse>();

        public static void Reset()
        {
            UsedByMissile.Clear();
            Pulses.Clear();
        }

        /// <summary>The trigger is held for a cartridge now: neither ECM nor flares may take it.</summary>
        public static bool Pulsing(BotState bot) => Time.timeSinceLevelLoad < bot.RadarPulseUntil;

        /// <summary>FixedUpdate: lets go of the trigger, also when the missile or the mode is gone.</summary>
        public static void Tick()
        {
            float now = Time.timeSinceLevelLoad;
            for (int i = Pulses.Count - 1; i >= 0; i--)
            {
                Pulse p = Pulses[i];
                if (now < p.Until)
                {
                    continue;
                }
                Pulses.RemoveAt(i);
                Aircraft a = p.Aircraft;
                if (a != null && !a.disabled && a.countermeasureTrigger && a.countermeasureManager != null && a.countermeasureManager.activeIndex == p.Station)
                {
                    a.Countermeasures(false, p.Station);
                }
            }
        }

        /// <summary>
        /// The missiles this bot was warned of: the missile warning of CNO-EVIL takes a datalink warning of this mod out of
        /// <c>knownMissiles</c> again after 0.2 s. Null with the vanilla profile. Entries may be dead or flying at another aircraft.
        /// </summary>
        public static List<MissileThreat> Remembered(Aircraft a) => CnoEvilCompat.Active ? BotRegistry.Get(a)?.Tactics.Threats : null;

        /// <summary>The course is in the notch of the radar that guides <paramref name="missile"/>.</summary>
        public static bool InNotch(Aircraft a, Missile missile, bool jamming)
            => a.rb != null && DefeatPlanner.InNotch(BrainContext.V(a.GlobalPosition()), BrainContext.V(a.rb.linearVelocity),
                BrainContext.V(missile.GetEvasionPoint()), jamming);

        /// <summary>May the ECM run now against a radar at <paramref name="radar"/> that only paints us? Always with the vanilla profile.</summary>
        public static bool EcmAgainstRadar(BrainContext c, Vec3 radar)
            => !CnoEvilCompat.Active || RadarCounter.EcmAllowed(BalanceProfile.Current,
                !CnoEvilCompat.HomesOnJam || DefeatPlanner.InNotch(c.Self, c.Vel, radar, c.B.JamOwned), Charge(c.Aircraft));

        /// <summary>
        /// Picks the countermeasure against <paramref name="missile"/>, ejects chaff or a decoy itself and returns true when the ECM should run.
        /// </summary>
        /// <param name="ecmWindow">The usual ECM window for this missile.</param>
        /// <param name="mayEject">False while the trigger is busy with flares.</param>
        public static bool WantEcm(BotState bot, Aircraft a, Missile missile, float dist, float tti, bool ecmWindow, bool inNotch, bool mayEject)
        {
            LoadoutInfo loadout = PilotProfile.Loadout(bot);
            CountermeasureManager cm = a.countermeasureManager;
            float now = Time.timeSinceLevelLoad;
            uint id = missile.persistentID.Id;
            UsedByMissile.TryGetValue(id, out Used used);
            mayEject &= !Pulsing(bot);
            var input = new RadarCounterInput
            {
                EcmWindow = ecmWindow,
                InNotch = inNotch || !CnoEvilCompat.HomesOnJam,
                HasEcm = loadout.JammerStation != CountermeasureAccess.None,
                Charge = Charge(a),
                Tti = tti,
                OffNoseDeg = Vector3.Angle(a.transform.forward, missile.transform.position - a.transform.position),
                ChaffAmmo = mayEject && CnoEvilCompat.ChaffUsable ? Ammo(cm, loadout.ChaffStation) : 0,
                DecoyAmmo = mayEject && CnoEvilCompat.DecoyUsable ? Ammo(cm, loadout.DecoyStation) : 0,
                ChaffUsed = used.Chaff,
                DecoysUsed = used.Decoys,
                SinceLastEject = now - bot.RadarEjectAt,
            };
            switch (RadarCounter.Choose(in input, BalanceProfile.Current))
            {
                case RadarCounterAction.Ecm:
                    return true;
                case RadarCounterAction.Chaff:
                    used.Chaff++;
                    Eject(bot, a, loadout.ChaffStation, id, "chaff", used.Chaff, dist, tti, now);
                    break;
                case RadarCounterAction.Decoy:
                    used.Decoys++;
                    Eject(bot, a, loadout.DecoyStation, id, "decoy", used.Decoys, dist, tti, now);
                    break;
                default:
                    return false;
            }
            UsedByMissile[id] = used;
            return false;
        }

        private static void Eject(BotState bot, Aircraft a, byte station, uint missileId, string kind, int count, float dist, float tti, float now)
        {
            a.Countermeasures(true, station);
            bot.RadarEjectAt = now;
            bot.RadarPulseUntil = now + PulseSeconds;
            Pulses.Add(new Pulse { Aircraft = a, Station = station, Until = bot.RadarPulseUntil });
            var e = TraceEvent.Of(Subsystem.Brain, TraceKind.BrainAux);
            e.A = "radar_counter";
            e.B = BrainModes.Name(bot.Brain.Mode);
            e.C = kind;
            e.I0 = missileId;
            e.I1 = count;
            e.F0 = dist;
            e.F1 = Charge(a);
            e.F2 = tti;
            e.F3 = float.NaN;
            TraceLog.Emit(ref e, bot);
        }

        private static int Ammo(CountermeasureManager cm, byte station)
            => station == CountermeasureAccess.None ? 0 : CountermeasureAccess.LiveAmmo(cm, station);

        private static float Charge(Aircraft a)
        {
            PowerSupply supply = a.GetPowerSupply();
            return supply != null ? supply.GetCharge() : float.NaN;
        }
    }
}
