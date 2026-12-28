using System;
using System.Collections.Generic;
using NuclearOption.SavedMission;
using Nucleus.Core;
using Nucleus.Pure.Director;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// Accounts of the players' sorties by the same rules as the bots' (<see cref="SortieEconMetrics"/>), for comparison only: they touch no
    /// wallet, no loss statistics and no decision of the director. Kept apart from the wallets, so that a joining player neither creates
    /// one early nor pushes the bots' records out. Server only.
    /// </summary>
    internal static class PlayerSorties
    {
        private const int MaxPerFaction = 128;

        private static readonly Dictionary<FactionHQ, List<DirectorEconomy.SortieEconRecord>> ByHq =
            new Dictionary<FactionHQ, List<DirectorEconomy.SortieEconRecord>>();
        private static readonly Dictionary<uint, (FactionHQ Hq, DirectorEconomy.SortieEconRecord Rec)> ById =
            new Dictionary<uint, (FactionHQ Hq, DirectorEconomy.SortieEconRecord Rec)>();

        public static void Reset()
        {
            ByHq.Clear();
            ById.Clear();
        }

        /// <summary>The records of one faction, oldest first; null = none.</summary>
        public static List<DirectorEconomy.SortieEconRecord> Of(FactionHQ hq)
        {
            return hq != null && ByHq.TryGetValue(hq, out List<DirectorEconomy.SortieEconRecord> list) ? list : null;
        }

        public static void OnSpawned(Aircraft aircraft, Loadout loadout)
        {
            if (!EconomyConfig.Enabled || aircraft == null || !aircraft.IsServer || aircraft.NetworkHQ == null || aircraft.definition == null)
            {
                return;
            }
            FactionHQ hq = aircraft.NetworkHQ;
            uint id = aircraft.persistentID.Id;
            if (id == 0 || ById.ContainsKey(id))
            {
                return;
            }
            var rec = new DirectorEconomy.SortieEconRecord
            {
                UnitId = id,
                UnitName = aircraft.definition.unitName,
                Source = SortieHullSource.Player,
                Outcome = SortieEconOutcome.Active,
                SpawnTime = Time.timeSinceLevelLoad,
                HullReplacementValue = aircraft.definition.value,
                WeaponsCost = DirectorEconomy.LoadoutValue(aircraft.definition, aircraft.loadout ?? loadout),
            };
            if (!ByHq.TryGetValue(hq, out List<DirectorEconomy.SortieEconRecord> list))
            {
                list = new List<DirectorEconomy.SortieEconRecord>(16);
                ByHq[hq] = list;
            }
            if (list.Count >= MaxPerFaction)
            {
                int oldest = list.FindIndex(r => r.Outcome != SortieEconOutcome.Active);
                ById.Remove(list[Math.Max(0, oldest)].UnitId);
                list.RemoveAt(Math.Max(0, oldest));
            }
            list.Add(rec);
            ById[id] = (hq, rec);
            DirectorEconomy.EmitSortie(hq, null, rec, "launch", -rec.WeaponsCost);
        }

        /// <summary>Vanilla has paid the player already: this only books the reward to the sortie.</summary>
        public static void OnKill(uint aircraftId, KillCategory category, float reward, float destroyedValue)
        {
            if (reward <= 0f || !ById.TryGetValue(aircraftId, out (FactionHQ Hq, DirectorEconomy.SortieEconRecord Rec) e))
            {
                return;
            }
            e.Rec.AddKill(category, reward, destroyedValue);
            DirectorEconomy.EmitSortie(e.Hq, null, e.Rec, "kill", reward);
        }

        /// <summary>Before vanilla takes the weapons off and pays their value back to the player.</summary>
        public static void OnReturn(Aircraft aircraft)
        {
            if (aircraft == null || !ById.TryGetValue(aircraft.persistentID.Id, out (FactionHQ Hq, DirectorEconomy.SortieEconRecord Rec) e)
                || e.Rec.Outcome != SortieEconOutcome.Active)
            {
                return;
            }
            e.Rec.WeaponsRefund = aircraft.weaponManager != null ? aircraft.weaponManager.GetCurrentValue(includeCargo: true) : 0f;
            e.Rec.Outcome = SortieEconOutcome.Rtb;
            e.Rec.EndTime = Time.timeSinceLevelLoad;
            DirectorEconomy.EmitSortie(e.Hq, null, e.Rec, "return", e.Rec.WeaponsRefund);
        }

        /// <summary>
        /// True when the aircraft was flown by a player. Looked up by id: <c>Aircraft.Player</c> is null once the player has left. An
        /// aircraft removed intact (the player left, scene change) is no loss, and its record goes.
        /// </summary>
        public static bool OnDestroyed(Aircraft aircraft)
        {
            uint id = aircraft.persistentID.Id;
            if (!ById.TryGetValue(id, out (FactionHQ Hq, DirectorEconomy.SortieEconRecord Rec) e))
            {
                return false;
            }
            if (e.Rec.Outcome != SortieEconOutcome.Active)
            {
                return true;
            }
            e.Rec.EndTime = Time.timeSinceLevelLoad;
            if (aircraft.disabled)
            {
                e.Rec.Outcome = SortieEconOutcome.Lost;
                DirectorEconomy.EmitSortie(e.Hq, null, e.Rec, "lost", 0f);
                return true;
            }
            DirectorEconomy.EmitSortie(e.Hq, null, e.Rec, "removed", 0f);
            ById.Remove(id);
            if (ByHq.TryGetValue(e.Hq, out List<DirectorEconomy.SortieEconRecord> list))
            {
                list.Remove(e.Rec);
            }
            return true;
        }
    }
}
