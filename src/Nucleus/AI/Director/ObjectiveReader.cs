using System;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Objectives;

namespace Nucleus.AI.Director
{
    internal enum ObjKind : byte
    {
        /// <summary>A unit of the faction's own DestroyUnits objective.</summary>
        Destroy,
        /// <summary>An airbase of the faction's own CaptureAirbase objective (not yet the faction's).</summary>
        Capture,
        /// <summary>An own unit or airbase an enemy objective targets.</summary>
        Defend,
    }

    internal struct ObjTarget
    {
        public ObjKind Kind;
        public string Objective;
        /// <summary>Stable name of the item: the unit's persistent id or the airbase's unique name.</summary>
        public string Name;
        /// <summary>The target unit (Destroy, Defend of a unit) or null.</summary>
        public Unit Unit;
        public GlobalPosition Pos;
    }

    /// <summary>
    /// Reads the mission's active objectives (IL 0.34.6 <c>MissionManager.Runner.activeByFaction</c>): the faction's own DestroyUnits /
    /// CaptureAirbase targets, and its own units / airbases that enemy objectives target. A DestroyUnits item is a target only while
    /// it is in <c>UnitRegistry.customIDLookup</c> and not disabled (the game's own completion test; held-back units are not there
    /// yet). Objectives with no faction are not in <c>activeByFaction</c> and are not read.
    /// </summary>
    internal static class ObjectiveReader
    {
        private static readonly AccessTools.FieldRef<CompleteOrderObjective<SavedUnit>, List<SavedUnit>> UnitItems =
            Ref<CompleteOrderObjective<SavedUnit>, List<SavedUnit>>("allItems");

        private static readonly AccessTools.FieldRef<CompleteOrderObjective<SavedAirbase>, List<SavedAirbase>> AirbaseItems =
            Ref<CompleteOrderObjective<SavedAirbase>, List<SavedAirbase>>("allItems");

        public static string Problems => UnitItems == null || AirbaseItems == null ? "CompleteOrderObjective.allItems" : null;

        /// <summary>The faction's own objective targets. Returns the number of active objectives read.</summary>
        public static int ReadOwn(FactionHQ hq, List<ObjTarget> output)
        {
            output.Clear();
            if (!MissionPosition.TryGetActiveObjectives(hq, out List<Objective> objectives) || objectives == null)
            {
                return 0;
            }
            int n = 0;
            for (int i = 0; i < objectives.Count; i++)
            {
                Objective o = objectives[i];
                if (o == null)
                {
                    continue;
                }
                n++;
                string name = o.SavedObjective != null ? o.SavedObjective.UniqueName : "?";
                if (o is DestroyUnitObjective du && UnitItems != null)
                {
                    List<SavedUnit> items = UnitItems(du);
                    if (items == null)
                    {
                        continue;
                    }
                    for (int k = 0; k < items.Count; k++)
                    {
                        Unit u = Alive(items[k]);
                        if (u != null && u.NetworkHQ != hq)
                        {
                            output.Add(new ObjTarget { Kind = ObjKind.Destroy, Objective = name, Name = u.persistentID.Id.ToString(), Unit = u, Pos = u.GlobalPosition() });
                        }
                    }
                }
                else if (o is CaptureAirbaseObjective ca && AirbaseItems != null)
                {
                    List<SavedAirbase> items = AirbaseItems(ca);
                    if (items == null)
                    {
                        continue;
                    }
                    for (int k = 0; k < items.Count; k++)
                    {
                        if (items[k] != null && items[k].TryGetAirbase(out Airbase ab) && ab != null && ab.CurrentHQ != hq && ab.center != null)
                        {
                            output.Add(new ObjTarget { Kind = ObjKind.Capture, Objective = name, Name = items[k].UniqueName, Pos = ab.center.GlobalPosition() });
                        }
                    }
                }
            }
            return n;
        }

        /// <summary>Own units and airbases the other factions' active objectives target.</summary>
        public static void ReadThreatsTo(FactionHQ hq, List<ObjTarget> output)
        {
            output.Clear();
            MissionRunner runner = MissionManager.Runner;
            if (runner == null)
            {
                return;
            }
            foreach (KeyValuePair<FactionHQ, List<Objective>> pair in runner.activeByFaction)
            {
                if (pair.Key == null || pair.Key == hq || pair.Value == null)
                {
                    continue;
                }
                List<Objective> objectives = pair.Value;
                for (int i = 0; i < objectives.Count; i++)
                {
                    Objective o = objectives[i];
                    string name = o != null && o.SavedObjective != null ? o.SavedObjective.UniqueName : "?";
                    if (o is DestroyUnitObjective du && UnitItems != null)
                    {
                        List<SavedUnit> items = UnitItems(du);
                        for (int k = 0; items != null && k < items.Count; k++)
                        {
                            Unit u = Alive(items[k]);
                            if (u != null && u.NetworkHQ == hq)
                            {
                                output.Add(new ObjTarget { Kind = ObjKind.Defend, Objective = name, Name = u.persistentID.Id.ToString(), Unit = u, Pos = u.GlobalPosition() });
                            }
                        }
                    }
                    else if (o is CaptureAirbaseObjective ca && AirbaseItems != null)
                    {
                        List<SavedAirbase> items = AirbaseItems(ca);
                        for (int k = 0; items != null && k < items.Count; k++)
                        {
                            if (items[k] != null && items[k].TryGetAirbase(out Airbase ab) && ab != null && ab.CurrentHQ == hq && ab.center != null)
                            {
                                output.Add(new ObjTarget { Kind = ObjKind.Defend, Objective = name, Name = items[k].UniqueName, Pos = ab.center.GlobalPosition() });
                            }
                        }
                    }
                }
            }
        }

        private static Unit Alive(SavedUnit item)
        {
            if (item == null || string.IsNullOrEmpty(item.UniqueName))
            {
                return null;
            }
            return UnitRegistry.TryGetUnit(item.UniqueName, out Unit u) && u != null && !u.disabled ? u : null;
        }

        private static AccessTools.FieldRef<TObject, TField> Ref<TObject, TField>(string field) where TObject : class
        {
            try
            {
                return AccessTools.Field(typeof(TObject), field) != null ? AccessTools.FieldRefAccess<TObject, TField>(field) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
