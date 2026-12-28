using System;
using System.Collections.Generic;
using Nucleus.AI.Vanilla;
using Nucleus.Core;
using Nucleus.Net;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Net;
using UnityEngine;

namespace Nucleus.Components.DebugUI
{
    /// <summary>
    /// Fleet Roster tab: filterable, clickable list of all AI bots with role, package, brain mode, target, and telemetry.
    /// </summary>
    internal sealed class BotsTab
    {
        private string _factionFilter = "";
        private bool _assignedOnly;
        private Vector2 _scroll;
        private readonly List<string> _factions = new List<string>(4);

        public void Draw(uint selectedId, Action<uint> onSelectBot)
        {
            if (NetRole.IsPureClient)
            {
                DrawRemote(selectedId, onSelectBot);
                return;
            }
            IReadOnlyList<BotState> all = BotRegistry.All;
            _factions.Clear();
            int liveCount = 0;
            for (int i = 0; i < all.Count; i++)
            {
                BotState b = all[i];
                if (b.DeathReported || b.Aircraft == null || b.Aircraft.disabled)
                {
                    continue;
                }
                liveCount++;
                string f = b.Faction;
                if (!string.IsNullOrEmpty(f) && !_factions.Contains(f))
                {
                    _factions.Add(f);
                }
            }

            Ui.BeginHorizontal(DebugTheme.HeaderBox);
            Ui.Label("Filter:", DebugTheme.LabelMuted, GUILayout.ExpandWidth(false));
            if (Ui.Button("All (" + liveCount + ")", string.IsNullOrEmpty(_factionFilter) ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
            {
                _factionFilter = "";
            }
            for (int i = 0; i < _factions.Count; i++)
            {
                string f = _factions[i];
                bool act = string.Equals(_factionFilter, f, StringComparison.Ordinal);
                if (Ui.Button(f, act ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    _factionFilter = f;
                }
            }
            GUILayout.FlexibleSpace();
            _assignedOnly = Ui.Toggle(_assignedOnly, " Assigned only", GUILayout.ExpandWidth(false));
            Ui.EndHorizontal();

            // Column headers
            Ui.BeginHorizontal(DebugTheme.HeaderBox);
            Ui.Label("UNIT", DebugTheme.LabelSmall, GUILayout.Width(135f));
            Ui.Label("FACTION", DebugTheme.LabelSmall, GUILayout.Width(64f));
            Ui.Label("DIRECTOR ORDER", DebugTheme.LabelSmall, GUILayout.Width(130f));
            Ui.Label("BRAIN / MODE", DebugTheme.LabelSmall, GUILayout.Width(115f));
            Ui.Label("TARGET", DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));
            Ui.Label("SPD / ALT / FUEL", DebugTheme.LabelSmall, GUILayout.Width(135f));
            Ui.EndHorizontal();

            _scroll = Ui.BeginScrollView(_scroll);
            int shown = 0;
            for (int i = 0; i < all.Count; i++)
            {
                BotState b = all[i];
                if (b.DeathReported || b.Aircraft == null || b.Aircraft.disabled)
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(_factionFilter) && !string.Equals(b.Faction, _factionFilter, StringComparison.Ordinal))
                {
                    continue;
                }
                if (_assignedOnly && b.Assignment == null)
                {
                    continue;
                }
                shown++;
                DrawRow(b, b.Id == selectedId, shown % 2 == 0, onSelectBot);
            }
            if (shown == 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("No bots match the current filter.", DebugTheme.LabelMuted);
                Ui.EndVertical();
            }
            Ui.EndScrollView();
        }

        private void DrawRemote(uint selectedId, Action<uint> onSelectBot)
        {
            DebugBotsSnap snap = ClientDebugState.Bots;
            if (!ClientDebugState.Allowed || snap == null)
            {
                DebugTheme.DrawClientStatusCard("Fleet Bots");
                return;
            }
            _factions.Clear();
            for (int i = 0; i < snap.Rows.Count; i++)
            {
                string f = snap.Rows[i].Faction;
                if (!string.IsNullOrEmpty(f) && !_factions.Contains(f))
                {
                    _factions.Add(f);
                }
            }

            Ui.BeginHorizontal(DebugTheme.HeaderBox);
            Ui.Label("Filter:", DebugTheme.LabelMuted, GUILayout.ExpandWidth(false));
            if (Ui.Button("All (" + snap.Rows.Count + ")", string.IsNullOrEmpty(_factionFilter) ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
            {
                _factionFilter = "";
            }
            for (int i = 0; i < _factions.Count; i++)
            {
                string f = _factions[i];
                bool act = string.Equals(_factionFilter, f, StringComparison.Ordinal);
                if (Ui.Button(f, act ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    _factionFilter = f;
                }
            }
            GUILayout.FlexibleSpace();
            _assignedOnly = Ui.Toggle(_assignedOnly, " Assigned only", GUILayout.ExpandWidth(false));
            Ui.EndHorizontal();

            Ui.BeginHorizontal(DebugTheme.HeaderBox);
            Ui.Label("UNIT", DebugTheme.LabelSmall, GUILayout.Width(135f));
            Ui.Label("FACTION", DebugTheme.LabelSmall, GUILayout.Width(64f));
            Ui.Label("DIRECTOR ORDER", DebugTheme.LabelSmall, GUILayout.Width(130f));
            Ui.Label("BRAIN / MODE", DebugTheme.LabelSmall, GUILayout.Width(115f));
            Ui.Label("TARGET", DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));
            Ui.Label("SPD / ALT / FUEL", DebugTheme.LabelSmall, GUILayout.Width(135f));
            Ui.EndHorizontal();

            _scroll = Ui.BeginScrollView(_scroll);
            int shown = 0;
            for (int i = 0; i < snap.Rows.Count; i++)
            {
                DebugBotRow r = snap.Rows[i];
                if (!string.IsNullOrEmpty(_factionFilter) && !string.Equals(r.Faction, _factionFilter, StringComparison.Ordinal))
                {
                    continue;
                }
                if (_assignedOnly && r.OrderRole == MissionType.None)
                {
                    continue;
                }
                shown++;
                bool isSelected = r.Id == selectedId;
                Ui.BeginHorizontal(isSelected ? DebugTheme.HeaderBox : (shown % 2 == 0 ? DebugTheme.CardAlt : DebugTheme.Card));
                string subTag = r.SubClass != AircraftSubClass.Unknown ? " [" + AircraftSubClassifier.ShortTag(r.SubClass) + "]" : "";
                if (Ui.Button((r.IsHosted ? "* " : "") + r.Label + subTag, DebugTheme.ChipButton, GUILayout.Width(135f)))
                {
                    onSelectBot?.Invoke(r.Id);
                }
                Ui.Label(r.Faction, DebugTheme.LabelSmall, GUILayout.Width(64f));
                string ord = r.OrderRole != MissionType.None
                    ? DebugTheme.Colored(r.OrderTag, DebugTheme.ColorOf(r.OrderRole))
                    : (r.ShouldRtb ? DebugTheme.Colored("RTB " + r.RtbTag, DebugTheme.Warn) : "-");
                Ui.Label(ord, DebugTheme.LabelSmall, GUILayout.Width(130f));
                string modeStr = r.BrainMode != BrainMode.Delegate
                    ? DebugTheme.Colored(r.StateLabel, DebugTheme.ColorOf(r.BrainMode))
                    : r.StateLabel;
                Ui.Label(modeStr, DebugTheme.LabelSmall, GUILayout.Width(115f));
                Ui.Label(r.TargetLabel, DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));
                Ui.Label(DebugTheme.F(r.Speed, "0") + "m/s " + DebugTheme.F(r.Alt, "0") + "m " + DebugTheme.F(r.Fuel * 100f, "0") + "%",
                    DebugTheme.LabelSmall, GUILayout.Width(135f));
                Ui.EndHorizontal();
            }
            if (shown == 0)
            {
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("No bots match the current filter.", DebugTheme.LabelMuted);
                Ui.EndVertical();
            }
            Ui.EndScrollView();
        }

        private static void DrawRow(BotState b, bool isSelected, bool alt, Action<uint> onSelectBot)
        {
            Aircraft a = b.Aircraft;
            Assignment asgn = b.Assignment;
            GUIStyle rowStyle = isSelected ? DebugTheme.HeaderBox : (alt ? DebugTheme.CardAlt : DebugTheme.Card);
            Ui.BeginHorizontal(rowStyle);

            // Unit button (clickable to inspect)
            Color nameCol = isSelected ? DebugTheme.TextAccent : DebugTheme.TextPrimary;
            string subTag = b.SubClass != AircraftSubClass.Unknown ? " [" + AircraftSubClassifier.ShortTag(b.SubClass) + "]" : "";
            if (DebugTheme.DrawChip((isSelected ? "> " : "") + b.Label + subTag, nameCol))
            {
                onSelectBot?.Invoke(b.Id);
            }
            GUILayout.Space(2);
            Ui.Label(b.Faction ?? "-", DebugTheme.LabelSmall, GUILayout.Width(60f));

            // Director order
            if (asgn != null)
            {
                DebugTheme.DrawBadge(MissionTypes.Name(asgn.Role).ToUpperInvariant() + " P#" + asgn.PackageId,
                    DebugTheme.ColorOf(asgn.Role), 92f);
                Ui.Label(MissionTypes.Name(asgn.Phase), DebugTheme.LabelSmall, GUILayout.Width(42f));
            }
            else if (b.Brain.ShouldRtb)
            {
                DebugTheme.DrawBadge("RTB", DebugTheme.Warn, 50f);
                string rtbReason = b.Brain.Damage.Rtb ? "dmg" : b.Brain.Fuel.Rtb ? "bingo" : b.Brain.WinchesterRtb ? "winch" : "flares";
                Ui.Label(rtbReason, DebugTheme.LabelSmall, GUILayout.Width(80f));
            }
            else
            {
                string idleLabel = b.IsTransportPlane
                    ? "Transport (plane)"
                    : (b.IsTransportHelo ? "Transport (helo)" : "Free / Idle");
                Ui.Label(DebugTheme.Colored(idleLabel, DebugTheme.TextMuted),
                    DebugTheme.LabelSmall, GUILayout.Width(134f));
            }

            // Brain mode
            if (b.Brain.Active && b.Brain.Mode != BrainMode.Delegate)
            {
                DebugTheme.DrawBadge(BrainModes.Name(b.Brain.Mode).ToUpperInvariant(), DebugTheme.ColorOf(b.Brain.Mode), 95f);
            }
            else if (b.HostedHelo != null && b.HeloMode != Pure.Brain.HeloMode.Delegate)
            {
                DebugTheme.DrawBadge(Pure.Brain.HeloTactics.ModeName(b.HeloMode).ToUpperInvariant(), DebugTheme.Good, 95f);
            }
            else
            {
                string st = b.Pilot != null && b.Pilot.currentState != null ? b.Pilot.GetCurrentState() : "none";
                Ui.Label(st, DebugTheme.LabelSmall, GUILayout.Width(100f));
            }

            // Target
            string tgtStr = "-";
            if (a != null && b.Pilot != null && b.Pilot.AICombatState != null)
            {
                Unit tgt = b.Brain.Active && b.Brain.Target != null ? b.Brain.Target : CombatModesAccess.GetTarget(b.Pilot.AICombatState);
                if (tgt != null)
                {
                    float distKm = (tgt.GlobalPosition() - a.GlobalPosition()).magnitude / 1000f;
                    string tname = tgt.definition != null ? tgt.definition.unitName : tgt.name;
                    tgtStr = tname + " " + DebugTheme.F(distKm, "0.0") + "km";
                }
            }
            Ui.Label(tgtStr, DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));

            // Telemetry
            if (a != null)
            {
                float fuel = a.GetFuelLevel() * 100f;
                Color fuelCol = fuel < 20f ? DebugTheme.Bad : fuel < 40f ? DebugTheme.Warn : DebugTheme.Good;
                Ui.Label(DebugTheme.F(a.speed, "0") + "m/s  "
                    + DebugTheme.F(a.radarAlt, "0") + "m  "
                    + DebugTheme.Colored(DebugTheme.F(fuel, "0") + "%", fuelCol),
                    DebugTheme.LabelSmall, GUILayout.Width(135f));
            }
            else
            {
                Ui.Label("-", DebugTheme.LabelSmall, GUILayout.Width(135f));
            }

            Ui.EndHorizontal();
        }
    }
}
