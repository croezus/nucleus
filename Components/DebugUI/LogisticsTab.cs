using System;
using System.Collections.Generic;
using Nucleus.Net;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Net;
using UnityEngine;

namespace Nucleus.Components.DebugUI
{
    /// <summary>
    /// Logistics tab: how each own airbase is assessed, the needs that come from it and every delivery by air. The host and a remote client
    /// draw the same <see cref="DebugLogisticsSnap"/>. Also draws the cargo card of the bot inspector.
    /// </summary>
    internal sealed class LogisticsTab
    {
        private const float RefreshSeconds = 0.25f;

        private string _selectedFaction;
        private Vector2 _scroll;
        private DebugLogisticsSnap _local;
        private string _localFaction;
        private float _localAt = float.NegativeInfinity;

        public string ActiveFactionName => _selectedFaction;

        public void SelectFaction(string factionName)
        {
            if (!string.IsNullOrEmpty(factionName))
            {
                _selectedFaction = factionName;
            }
        }

        public void Draw(Action<uint> onSelectBot)
        {
            // Taken before the faction buttons: one event draws one snapshot, else its layout would not match.
            DebugLogisticsSnap snap = Current();
            if (snap == null || snap.Factions.Count == 0)
            {
                if (NetRole.IsPureClient)
                {
                    DebugTheme.DrawClientStatusCard("Logistics");
                    return;
                }
                Ui.BeginVertical(DebugTheme.Card);
                Ui.Label("No active faction directors (the AI Director is off or the mission has not started).", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }

            Ui.BeginHorizontal(DebugTheme.HeaderBox);
            Ui.Label("Faction:", DebugTheme.LabelMuted, GUILayout.ExpandWidth(false));
            for (int i = 0; i < snap.Factions.Count; i++)
            {
                string name = snap.Factions[i];
                bool active = string.Equals(name, snap.ActiveFaction, StringComparison.Ordinal);
                if (Ui.Button(name, active ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    _selectedFaction = name;
                }
            }
            GUILayout.FlexibleSpace();
            if (NetRole.IsPureClient)
            {
                DebugTheme.DrawBadge("REMOTE", DebugTheme.Good);
            }
            Ui.EndHorizontal();

            _scroll = Ui.BeginScrollView(_scroll);
            if (!snap.On)
            {
                Ui.Label("Logistics: off (Director.Logistics.Enabled)", DebugTheme.LabelMuted);
            }
            else
            {
                DrawStance(snap);
                DrawDeliveries(snap, onSelectBot);
                DrawBases(snap);
                DrawOtherNeeds(snap);
                if (snap.Hidden > 0)
                {
                    Ui.Label("... +" + snap.Hidden + " more rows not shown", DebugTheme.LabelMuted);
                }
            }
            Ui.EndScrollView();
        }

        private DebugLogisticsSnap Current()
        {
            if (NetRole.IsPureClient)
            {
                return ClientDebugState.Allowed ? ClientDebugState.Logistics : null;
            }
            float now = Time.unscaledTime;
            if (_local == null || now < _localAt || now - _localAt >= RefreshSeconds
                || !string.Equals(_localFaction, _selectedFaction, StringComparison.Ordinal))
            {
                _local = LogisticsSnapshot.Build(_selectedFaction);
                _localFaction = _selectedFaction;
                _localAt = now;
            }
            return _local;
        }

        private static void DrawStance(DebugLogisticsSnap s)
        {
            Ui.BeginVertical(DebugTheme.Card);
            if (!s.Surveyed)
            {
                Ui.Label("Airbases not surveyed yet.", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }
            StanceInput f = s.StanceFrom;
            Ui.Label("STANCE: " + s.Stance.ToString().ToUpperInvariant() + "   score " + DebugTheme.F(s.StanceScore, "+0.00;-0.00;0.00"), DebugTheme.Section);
            Ui.Label("Pressure max " + DebugTheme.F(f.MaxPressure, "0.00") + ", average " + DebugTheme.F(f.AveragePressure, "0.00")
                + "  |  Without air defence " + DebugTheme.F(f.BarrenShare * 100f, "0") + "%"
                + "  |  Capture target: " + (f.CaptureTarget ? "yes" : "no")
                + "  |  Budget " + DebugTheme.F(f.Budget, "+0.0;-0.0;0.0"), DebugTheme.LabelSmall);
            Ui.Label("Offensive from +0.20, defensive from -0.25; a new stance has to last " + DebugTheme.F((float)StanceTracker.HoldSeconds, "0") + " s.",
                DebugTheme.LabelMuted);
            Ui.EndVertical();
        }

        private static void DrawDeliveries(DebugLogisticsSnap s, Action<uint> onSelectBot)
        {
            Ui.Label("DELIVERIES (" + s.Air.Count + " by air, " + s.GroundDeliveries + " by road)", DebugTheme.Section);
            if (s.Air.Count == 0)
            {
                return;
            }
            Ui.BeginVertical(DebugTheme.Card);
            for (int i = 0; i < s.Air.Count; i++)
            {
                DebugDeliveryRow d = s.Air[i];
                Ui.BeginHorizontal();
                if (d.AircraftId == 0)
                {
                    Ui.Label(d.Airframe, DebugTheme.LabelSmall, GUILayout.ExpandWidth(false));
                }
                else if (Ui.Button(d.Airframe + " #" + d.AircraftId, DebugTheme.ChipButton, GUILayout.ExpandWidth(false)))
                {
                    onSelectBot?.Invoke(d.AircraftId);
                }
                Ui.Label(StageText(d) + "  " + d.Kind + " -> " + DebugTheme.Colored(d.Destination, DebugTheme.TextPrimary) + Distance(d)
                    + "  (" + DebugTheme.F(d.AgeSeconds, "0") + "s)", DebugTheme.LabelSmall);
                Ui.EndHorizontal();
                Ui.Label("    " + LoadText(d), DebugTheme.LabelSmall);
            }
            Ui.EndVertical();
        }

        private static void DrawBases(DebugLogisticsSnap s)
        {
            Ui.Label("AIRBASES (" + s.Bases.Count + ")", DebugTheme.Section);
            for (int i = 0; i < s.Bases.Count; i++)
            {
                DebugAirbaseRow b = s.Bases[i];
                Ui.BeginVertical(DebugTheme.Card);
                Ui.BeginHorizontal();
                Ui.Label(DebugTheme.Colored(b.Key, DebugTheme.TextPrimary), DebugTheme.LabelBold, GUILayout.ExpandWidth(false));
                Ui.Label(b.Importance + (b.RunwayMeters > 0f ? ", runway " + DebugTheme.F(b.RunwayMeters, "0") + " m" : ", no landing runway"),
                    DebugTheme.LabelSmall);
                GUILayout.FlexibleSpace();
                if (b.MainBase)
                {
                    DebugTheme.DrawBadge("MAIN BASE", DebugTheme.TextAccent);
                }
                if (b.Falling)
                {
                    DebugTheme.DrawBadge("FALLING", DebugTheme.Bad);
                }
                if (b.Barren)
                {
                    DebugTheme.DrawBadge("NO AIR DEFENCE", DebugTheme.Bad);
                }
                Ui.EndHorizontal();

                AdCounts there = b.Standing + b.Near;
                Ui.Label("Air defence have/want:  " + Role("AMM", there.Intercept, b.Wanted.Intercept, b.Missing.Intercept)
                    + "   " + Role("MR", there.Mid, b.Wanted.Mid, b.Missing.Mid)
                    + "   " + Role("LR", there.Long, b.Wanted.Long, b.Missing.Long)
                    + "   vehicles " + there.Vehicles
                    + (b.RadarlessLaunchers > 0 ? "   " + DebugTheme.Colored(b.RadarlessLaunchers + " launchers without radar", DebugTheme.Warn) : ""),
                    DebugTheme.LabelSmall);
                PressureInput p = b.Seen;
                Ui.Label("Pressure " + DebugTheme.Colored(DebugTheme.F(b.Pressure, "0.00"),
                        b.Pressure >= AirbaseAssessment.HighPressure ? DebugTheme.Bad : b.Pressure >= 0.3f ? DebugTheme.Warn : DebugTheme.Good)
                    + "  (now: " + p.EnemyGround + " ground, " + p.EnemyAircraft + " aircraft, " + p.EnemyMissiles + " missiles, "
                    + p.DamagedBuildings + " damaged buildings, " + p.LostAd + " air defence lost = "
                    + DebugTheme.F(AirbaseAssessment.RawPressure(in p), "0.00") + ")", DebugTheme.LabelSmall);
                Ui.Label("There or on the way:  " + Has("ammo", b.HasAmmo) + "  " + Has("repair", b.HasRepair) + "  " + Has("artillery", b.HasArtillery)
                    + "  |  radar there: " + (b.HasRadar ? "yes" : "no")
                    + "  |  inbound: " + b.InboundHelos + " helo, " + b.InboundPlanes + " plane" + (b.GroundOnTheWay ? ", by road" : "")
                    + (b.GapSeconds >= 0f ? "  |  gap for " + DebugTheme.F(b.GapSeconds, "0") + "s" : ""), DebugTheme.LabelSmall);
                for (int n = 0; n < s.Needs.Count; n++)
                {
                    if (string.Equals(s.Needs[n].Base, b.Key, StringComparison.Ordinal))
                    {
                        DrawNeed(s.Needs[n]);
                    }
                }
                Ui.EndVertical();
            }
        }

        private static void DrawOtherNeeds(DebugLogisticsSnap s)
        {
            bool any = false;
            for (int i = 0; i < s.Needs.Count; i++)
            {
                DebugNeedRow n = s.Needs[i];
                if (n.Base.Length > 0 && HasBase(s, n.Base))
                {
                    continue;
                }
                if (!any)
                {
                    any = true;
                    Ui.Label("OTHER NEEDS", DebugTheme.Section);
                    Ui.BeginVertical(DebugTheme.Card);
                }
                DrawNeed(n);
            }
            if (any)
            {
                Ui.EndVertical();
            }
        }

        private static bool HasBase(DebugLogisticsSnap s, string key)
        {
            for (int i = 0; i < s.Bases.Count; i++)
            {
                if (string.Equals(s.Bases[i].Key, key, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static void DrawNeed(DebugNeedRow n)
        {
            string state = n.Assigned ? DebugTheme.Colored("ASSIGNED", DebugTheme.Good) : DebugTheme.Colored("OPEN", DebugTheme.Warn);
            string priority = n.Weight.Length > 0
                ? DebugTheme.F(n.BasePriority, "0") + " " + n.Weight + " = " + DebugTheme.F(n.Priority, "0")
                : DebugTheme.F(n.Priority, "0");
            Ui.Label("  Need #" + n.Id + "  " + n.Kind + " [" + n.Cargo + (n.Detail.Length > 0 ? ", " + n.Detail : "") + "]  "
                + n.Covered + "/" + n.Desired + "  prio " + priority + "  " + state + (n.GroundOnly ? "  GROUND ONLY" : ""), DebugTheme.LabelSmall);
        }

        /// <summary>Cargo hold and delivery of the inspected aircraft; nothing for one that carries none.</summary>
        public static void DrawCargoCard(DebugBotDetailSnap s)
        {
            if (s == null || (s.Delivery == null && s.Cargo.Count == 0))
            {
                return;
            }
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("CARGO & LOGISTICS", DebugTheme.Section);
            DebugDeliveryRow d = s.Delivery;
            if (d != null)
            {
                Ui.Label(StageText(d) + "  " + d.Kind + "  need #" + d.NeedId + "  (" + DebugTheme.F(d.AgeSeconds, "0") + "s)", DebugTheme.LabelSmall);
                Ui.Label("To: " + DebugTheme.Colored(d.Destination, DebugTheme.TextPrimary) + Distance(d), DebugTheme.LabelSmall);
                Ui.Label("How: " + d.Method + (d.MissedPasses > 0 ? "  |  missed passes " + d.MissedPasses : "")
                    + (d.LandAborts > 0 ? "  |  aborted landings " + d.LandAborts : ""), DebugTheme.LabelSmall);
            }
            else
            {
                Ui.Label(s.CargoHomeBound ? DebugTheme.Colored("Delivery given up, flies home with the cargo", DebugTheme.Warn)
                    : "No Nucleus delivery (vanilla mission)", DebugTheme.LabelSmall);
            }
            for (int i = 0; i < s.Cargo.Count; i++)
            {
                DebugCargoBay b = s.Cargo[i];
                Ui.Label((b.Troops ? "Cabin " : "Bay ") + (i + 1) + ":  " + b.Left + " of " + b.Full + " left"
                    + (b.MassLimit > 0f ? "  |  " + DebugTheme.F(b.Mass * 0.001f, "0.0") + " / " + DebugTheme.F(b.MassLimit * 0.001f, "0.0") + " t" : ""),
                    DebugTheme.LabelSmall);
                for (int k = 0; k < b.Items.Count && b.Left > 0; k++)
                {
                    DebugCargoItem item = b.Items[k];
                    Ui.Label("    " + (b.Troops ? "" : item.Count + "x ") + DebugTheme.Colored(item.Name, DebugTheme.TextPrimary)
                        + (item.MustLand ? "  (no parachute)" : ""), DebugTheme.LabelSmall);
                }
            }
            Ui.EndVertical();
        }

        private static string StageText(DebugDeliveryRow d)
        {
            Color c = d.Stage == DeliveryStage.Delivered ? DebugTheme.Good
                : d.Stage == DeliveryStage.Queued || d.Stage == DeliveryStage.GoingAround ? DebugTheme.Warn : DebugTheme.TextAccent;
            return DebugTheme.Colored(DeliveryStages.Name(d.Stage), c);
        }

        private static string Distance(DebugDeliveryRow d)
        {
            return float.IsNaN(d.DistanceMeters) ? "" : ", " + DebugTheme.F(d.DistanceMeters * 0.001f, "0.0") + " km";
        }

        private static string LoadText(DebugDeliveryRow d)
        {
            string load = d.Load.StartsWith("Logistics:", StringComparison.Ordinal) ? d.Load.Substring("Logistics:".Length) : d.Load;
            return "Loaded: " + (load.Length > 0 ? load.Replace("+", " + ") : "?") + (d.Left >= 0 ? "  |  " + d.Left + " of " + d.Full + " left" : "");
        }

        private static string Role(string name, int have, int want, int missing)
        {
            Color c = missing > 0 ? DebugTheme.Warn : have >= want ? DebugTheme.Good : DebugTheme.TextAccent; // the rest is on its way
            return name + " " + DebugTheme.Colored(have + "/" + want + (missing > 0 ? " (missing " + missing + ")" : ""), c);
        }

        private static string Has(string name, bool there)
        {
            return DebugTheme.Colored((there ? "+" : "-") + name, there ? DebugTheme.Good : DebugTheme.TextMuted);
        }
    }
}
