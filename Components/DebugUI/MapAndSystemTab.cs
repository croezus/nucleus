using System;
using System.Collections.Generic;
using Nucleus.AI.Risk;
using Nucleus.AI.Terrain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Net;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Net;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.Components.DebugUI
{
    /// <summary>
    /// Map Visualization Controls tab (RiskMap Heatmap + Director Tactical Map Layer on M-key DynamicMap)
    /// and System Diagnostics tab (Per-subsystem Perf, TraceLog, NetRole, PatchGuard, Hotkeys).
    /// </summary>
    internal sealed class MapAndSystemTab
    {
        private static readonly string[] BandNames = { "Nap (<45m)", "Low (45-304m)", "Mask (304-609m)", "General (0.6-14.6km)", "V.High (>14.6km)" };
        private static readonly string[] LayerNames = { "Combined", "Engagement", "Detection (Radar)" };
        private readonly List<BookmarkRow> _bookmarks = new List<BookmarkRow>(BookmarkBook.ShownRows);
        private Vector2 _sysScroll;

        public void DrawMapTab()
        {
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("DIRECTOR TACTICAL MAP LAYER (M-KEY MAP)", DebugTheme.Section);
            Ui.Label("Drawn directly on Nuclear Option's M-key tactical map, synced with zoom and pan.", DebugTheme.LabelSmall);
            GUILayout.Space(4);

            bool dirMapOn = NucleusConfig.DirectorMapOverlay.Value;
            bool nextDirMapOn = Ui.Toggle(dirMapOn, " Enable Director Map Overlay (packages, requests, rings, routes, logistics)");
            if (nextDirMapOn != dirMapOn) NucleusConfig.DirectorMapOverlay.Value = nextDirMapOn;

            bool syncSel = NucleusConfig.OverlaySyncMapSelection.Value;
            if (Ui.Toggle(syncSel, " Sync Debug UI with map unit selection (click bot on M-map -> Bot tab)") != syncSel)
            {
                NucleusConfig.OverlaySyncMapSelection.Value = !syncSel;
            }

            GUI.enabled = nextDirMapOn;
            Ui.BeginHorizontal();
            bool pkgs = NucleusConfig.DirectorMapPackages.Value;
            if (Ui.Toggle(pkgs, " Packages & Order Lines") != pkgs) NucleusConfig.DirectorMapPackages.Value = !pkgs;
            bool reqs = NucleusConfig.DirectorMapRequests.Value;
            if (Ui.Toggle(reqs, " Request Markers & Reasons") != reqs) NucleusConfig.DirectorMapRequests.Value = !reqs;
            Ui.EndHorizontal();

            Ui.BeginHorizontal();
            bool routes = NucleusConfig.DirectorMapRoutes.Value;
            if (Ui.Toggle(routes, " Active A* Routes") != routes) NucleusConfig.DirectorMapRoutes.Value = !routes;
            bool allRoutes = NucleusConfig.DirectorMapAllRoutes.Value;
            if (Ui.Toggle(allRoutes, " All Faction Routes (else selected bot)") != allRoutes) NucleusConfig.DirectorMapAllRoutes.Value = !allRoutes;
            Ui.EndHorizontal();

            bool logi = NucleusConfig.DirectorMapLogistics.Value;
            if (Ui.Toggle(logi, " Logistics (airbases, needs, deliveries by air and road)") != logi) NucleusConfig.DirectorMapLogistics.Value = !logi;
            GUI.enabled = true;

            GUILayout.Space(4);
            Ui.Label("Legend: "
                + DebugTheme.Colored("Strike ", DebugTheme.RoleStrike)
                + DebugTheme.Colored("SEAD ", DebugTheme.RoleSead)
                + DebugTheme.Colored("SOJ ", DebugTheme.RoleSoj)
                + DebugTheme.Colored("Escort/Patrol ", DebugTheme.RoleCap)
                + DebugTheme.Colored("Intercept ", DebugTheme.RoleIntercept)
                + DebugTheme.Colored("AWACS ", DebugTheme.RoleAwacs)
                + " | "
                + DebugTheme.Colored("WAIT ", DebugTheme.Warn)
                + DebugTheme.Colored("REJECT ", DebugTheme.Bad), DebugTheme.LabelSmall);
            Ui.Label("Logistics: airbase ring "
                + DebugTheme.Colored("in order ", DebugTheme.Good)
                + DebugTheme.Colored("gaps / pressure ", DebugTheme.Warn)
                + DebugTheme.Colored("falling / no air defence / high pressure ", DebugTheme.Bad)
                + "|  need "
                + DebugTheme.Colored("OPEN ", DebugTheme.Warn)
                + DebugTheme.Colored("ASSIGNED ", DebugTheme.Good)
                + "|  "
                + DebugTheme.Colored("dashed = by air, thin = by road", DirectorMapOverlay.LogisticsColor), DebugTheme.LabelSmall);
            Ui.EndVertical();

            // RiskMap Heatmap controls
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("RISKMAP HEATMAP OVERLAY (M-KEY MAP)", DebugTheme.Section);
            bool riskOn = RiskConfig.OverlayEnabled.Value;
            if (Ui.Toggle(riskOn, " Enable RiskMap Heatmap (" + RiskConfig.KeyOverlayToggle.Value + ")") != riskOn)
            {
                RiskConfig.OverlayEnabled.Value = !riskOn;
            }

            Ui.BeginHorizontal();
            Ui.Label("Risk Layer:", DebugTheme.LabelMuted, GUILayout.Width(90f));
            int layer = (int)RiskConfig.OverlayLayer.Value;
            for (int i = 0; i < LayerNames.Length; i++)
            {
                if (Ui.Button(LayerNames[i], layer == i ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    RiskConfig.OverlayLayer.Value = (RiskOverlayLayer)i;
                }
            }
            Ui.EndHorizontal();

            Ui.BeginHorizontal();
            Ui.Label("Show:", DebugTheme.LabelMuted, GUILayout.Width(90f));
            GUI.enabled = RiskConfig.OverlayLayer.Value != RiskOverlayLayer.Detection;
            bool showAir = RiskConfig.OverlayShowAircraft.Value;
            if (Ui.Toggle(showAir, " Aircraft") != showAir) RiskConfig.OverlayShowAircraft.Value = !showAir;
            bool showHazards = RiskConfig.OverlayShowHazards.Value;
            if (Ui.Toggle(showHazards, " Assumed base / cluster danger") != showHazards) RiskConfig.OverlayShowHazards.Value = !showHazards;
            GUI.enabled = true;
            Ui.EndHorizontal();
            Ui.Label("Combined and Engagement = ground air defence + aircraft + assumed danger. Changes the picture only, not the risk bots fly on.", DebugTheme.LabelSmall);

            Ui.BeginHorizontal();
            Ui.Label("Altitude Band:", DebugTheme.LabelMuted, GUILayout.Width(90f));
            int band = Mathf.Clamp(RiskConfig.OverlayBand.Value, 0, RiskBands.Count - 1);
            bool autoBand = RiskConfig.OverlayAutoBand.Value;
            if (Ui.Button("Auto", autoBand ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
            {
                RiskConfig.OverlayAutoBand.Value = true;
            }
            for (int i = 0; i < BandNames.Length; i++)
            {
                if (Ui.Button(BandNames[i], !autoBand && band == i ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    RiskConfig.OverlayAutoBand.Value = false;
                    RiskConfig.OverlayBand.Value = i;
                }
            }
            Ui.EndHorizontal();
            Ui.Label("Auto = the band the selected bot's route is planned in, or the one it is in without a route. No bot selected: "
                + BandNames[band] + ".", DebugTheme.LabelSmall);

            Ui.BeginHorizontal();
            Ui.Label("Opacity:", DebugTheme.LabelMuted, GUILayout.Width(90f));
            float alpha = RiskConfig.OverlayAlpha.Value;
            float newAlpha = Ui.HorizontalSlider(alpha, 0.05f, 0.90f, GUILayout.Width(200f));
            if (Math.Abs(newAlpha - alpha) > 0.005f)
            {
                RiskConfig.OverlayAlpha.Value = newAlpha;
            }
            Ui.Label(DirectorExplain.Pct(newAlpha), DebugTheme.LabelSmall, GUILayout.Width(42f));
            Ui.EndHorizontal();

            // Faction override selector
            List<string> factionNames = null;
            if (NetRole.IsPureClient)
            {
                if (ClientDebugState.RiskGrid != null && ClientDebugState.RiskGrid.Factions.Count > 0)
                {
                    factionNames = ClientDebugState.RiskGrid.Factions;
                }
                else if (ClientDebugState.Director != null && ClientDebugState.Director.Factions.Count > 0)
                {
                    factionNames = ClientDebugState.Director.Factions;
                }
            }
            else
            {
                IReadOnlyList<RiskMap.FactionMap> maps = RiskMap.All;
                if (maps.Count > 0)
                {
                    factionNames = new List<string>(maps.Count);
                    for (int i = 0; i < maps.Count; i++) factionNames.Add(maps[i].Name);
                }
            }
            if (factionNames != null && factionNames.Count > 0)
            {
                Ui.BeginHorizontal();
                Ui.Label("Map Faction:", DebugTheme.LabelMuted, GUILayout.Width(90f));
                string wanted = RiskConfig.OverlayFaction.Value ?? "";
                if (Ui.Button("Auto", string.IsNullOrWhiteSpace(wanted) ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    RiskConfig.OverlayFaction.Value = "";
                }
                for (int i = 0; i < factionNames.Count; i++)
                {
                    string fname = factionNames[i];
                    bool act = string.Equals(wanted.Trim(), fname, StringComparison.OrdinalIgnoreCase);
                    if (Ui.Button(fname, act ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                    {
                        RiskConfig.OverlayFaction.Value = fname;
                    }
                }
                Ui.EndHorizontal();
            }

            if (NetRole.IsPureClient)
            {
                string serverKnow = ClientDebugState.RiskGrid != null ? ((RiskKnowledge)ClientDebugState.RiskGrid.ServerKnowledge).ToString() : "-";
                Ui.Label("Server Knowledge: " + DebugTheme.Colored(serverKnow, DebugTheme.TextPrimary) + "  (controlled by host)", DebugTheme.LabelSmall);
            }
            else
            {
                Ui.BeginHorizontal();
                Ui.Label("Knowledge:", DebugTheme.LabelMuted, GUILayout.Width(90f));
                RiskKnowledge curKnow = RiskConfig.Knowledge.Value;
                if (Ui.Button("Picture (Spotted)", curKnow == RiskKnowledge.Picture ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    RiskConfig.Knowledge.Value = RiskKnowledge.Picture;
                }
                if (Ui.Button("Omniscient (All)", curKnow == RiskKnowledge.Omniscient ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    RiskConfig.Knowledge.Value = RiskKnowledge.Omniscient;
                }
                Ui.EndHorizontal();
            }

            Ui.Label("Currently displaying: RiskMap=" + (RiskMapOverlay.ActiveFaction ?? "off")
                + " [" + RiskMapOverlay.ActiveLayer + ", " + BandNames[Mathf.Clamp(RiskMapOverlay.ActiveBand, 0, BandNames.Length - 1)]
                + (RiskConfig.OverlayFollowsBand ? ", auto" : "") + "]"
                + "  |  Radars: " + RiskMapOverlay.ActiveSurfaceRadarCount + " surf + " + RiskMapOverlay.ActiveAirRadarCount + " air"
                + "  |  Air threats: " + RiskMapOverlay.ActiveAirThreatCount
                + "  |  DirectorMap=" + (DirectorMapOverlay.ActiveFaction ?? "off"), DebugTheme.LabelSmall);
            if (RiskConfig.OverlayLayer.Value == RiskOverlayLayer.Detection
                && RiskMapOverlay.ActiveSurfaceRadarCount == 0
                && RiskMapOverlay.ActiveAirRadarCount == 0
                && RiskConfig.Knowledge.Value == RiskKnowledge.Picture)
            {
                Ui.Label(DebugTheme.Colored(
                    "0 spotted enemy radars (surface or air) in Picture mode — switch Knowledge to Omniscient to preview full terrain radar coverage.",
                    DebugTheme.Warn), DebugTheme.LabelSmall);
            }
            Ui.EndVertical();

            // Terrain DEM & 3D Mesh Export card
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("TERRAIN MAP (DEM) & 3D MESH EXPORT", DebugTheme.Section);
            Ui.Label("Status: " + DebugTheme.Colored(TerrainMap.StatusSummary(),
                TerrainMap.IsReady ? DebugTheme.Good : TerrainMap.IsBaking ? DebugTheme.Warn : DebugTheme.Neutral), DebugTheme.LabelSmall);
            if (TerrainMap.IsBaking)
            {
                DebugTheme.DrawBar("Baking DEM", TerrainMap.BakeProgress, DebugTheme.Warn,
                    DirectorExplain.Pct(TerrainMap.BakeProgress), 88f);
            }
            Ui.BeginHorizontal();
            if (Ui.Button("Rebake DEM", DebugTheme.Button, GUILayout.ExpandWidth(false)))
            {
                TerrainMap.Rebake();
            }
            GUI.enabled = TerrainMap.IsReady;
            if (Ui.Button("Export DEM (.obj)", DebugTheme.Button, GUILayout.ExpandWidth(false)))
            {
                TerrainExporter.ExportDemObj(out _);
            }
            GUI.enabled = Session.Started;
            if (Ui.Button("Export Raw Mesh (.obj)", DebugTheme.Button, GUILayout.ExpandWidth(false)))
            {
                TerrainExporter.ExportRawCollidersObj(out _);
            }
            GUI.enabled = true;
            Ui.EndHorizontal();
            if (!string.IsNullOrEmpty(TerrainExporter.LastResult))
            {
                Ui.Label(TerrainExporter.LastResult, DebugTheme.LabelSmall);
            }
            Ui.EndVertical();
        }

        public void DrawSystemTab(Action onBookmark, Action<uint> onSelectBot)
        {
            _sysScroll = Ui.BeginScrollView(_sysScroll);

            if (NetRole.IsPureClient)
            {
                DrawRemoteServerSystemCard(onBookmark);
            }

            // Session & Net card
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label(NetRole.IsPureClient ? "LOCAL CLIENT SESSION & NETWORK" : "SESSION & NETWORK", DebugTheme.Section);
            int hosted = 0;
            for (int i = 0; i < BotRegistry.All.Count; i++)
            {
                if (BotRegistry.All[i].Hosted != null) hosted++;
            }
            string role = Net.NetRole.Describe();
            Ui.Label("Mission: " + DebugTheme.Colored(Session.Started ? Session.Mission : "-", DebugTheme.TextPrimary)
                + "   |   Map: " + MapInfo.Describe()
                + "   |   Bots: " + BotRegistry.Count + " (hosted " + hosted + ")", DebugTheme.LabelSmall);
            Ui.Label("Net: " + role
                + (role == "host" || role == "server" ? " (mod peers " + Net.NucleusNet.PeerCount + ")" : "")
                + "   |   PatchGuard Errors: " + DebugTheme.Colored(PatchGuard.ErrorCount.ToString(), PatchGuard.ErrorCount > 0 ? DebugTheme.Bad : DebugTheme.Good),
                DebugTheme.LabelSmall);
            Ui.EndVertical();

            // Trace card
            Ui.BeginVertical(DebugTheme.Card);
            Ui.BeginHorizontal();
            Ui.Label("TRACE & DIAGNOSTICS", DebugTheme.Section);
            GUILayout.FlexibleSpace();
            if (Ui.Button("Add Bookmark (" + NucleusConfig.KeyBookmark.Value + ")", DebugTheme.Button, GUILayout.ExpandWidth(false)))
            {
                onBookmark?.Invoke();
            }
            Ui.EndHorizontal();
            TraceWriter writer = TraceLog.Writer;
            Ui.Label("Trace file: " + DebugTheme.Colored(NucleusConfig.TraceEnabled.Value ? "ON" : "OFF",
                    NucleusConfig.TraceEnabled.Value ? DebugTheme.Good : DebugTheme.Neutral)
                + (writer != null ? "   |   Written: " + writer.Written + "   |   Dropped: " + writer.Dropped : ""),
                DebugTheme.LabelSmall);
            if (writer != null && !string.IsNullOrEmpty(writer.LastError))
            {
                Ui.Label(DebugTheme.Colored("Last Trace Error: " + writer.LastError, DebugTheme.Bad), DebugTheme.LabelSmall);
            }
            Ui.EndVertical();

            DrawBookmarks(onSelectBot);

            // Perf table
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("SUBSYSTEM PERFORMANCE (AVG / MAX MS PER FRAME)", DebugTheme.Section);
            float budget = Math.Max(0.1f, NucleusConfig.BudgetMsPerFrame.Value);
            for (int i = 0; i < Subsystems.Count; i++)
            {
                float avg = Perf.LastAvgMs[i];
                float max = Perf.LastMaxMs[i];
                if (max <= 0f)
                {
                    continue;
                }
                Color c = avg > budget ? DebugTheme.Bad : avg > budget * 0.5f ? DebugTheme.Warn : DebugTheme.Good;
                DebugTheme.DrawBar(Subsystems.Names[i], avg / budget, c,
                    DebugTheme.F(avg, "0.000") + " / " + DebugTheme.F(max, "0.00"), 88f);
            }
            Ui.EndVertical();

            // Hotkeys
            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label("HOTKEYS", DebugTheme.Section);
            Ui.Label("Toggle Debug UI: " + NucleusConfig.KeyToggleOverlay.Value
                + "   |   Next Bot: " + NucleusConfig.KeyNextBot.Value
                + "   |   Bookmark: " + NucleusConfig.KeyBookmark.Value
                + "   |   Dump Recorder: " + NucleusConfig.KeyDumpRecorder.Value, DebugTheme.LabelSmall);
            Ui.Label("Toggle RiskMap Heatmap: " + RiskConfig.KeyOverlayToggle.Value
                + "   |   Cycle Band: " + RiskConfig.KeyOverlayBand.Value
                + "   |   Cycle Layer: " + RiskConfig.KeyOverlayLayer.Value, DebugTheme.LabelSmall);
            Ui.EndVertical();

            Ui.EndScrollView();
        }

        /// <summary>The bookmarks of this match: the server's where its debug data may be read, else the ones made here.</summary>
        private void DrawBookmarks(Action<uint> onSelectBot)
        {
            DebugSystemSnap remote = NetRole.IsPureClient && ClientDebugState.Allowed ? ClientDebugState.System : null;
            List<BookmarkRow> rows = _bookmarks;
            int total;
            if (remote != null)
            {
                rows = remote.Bookmarks;
                total = remote.BookmarkCount;
            }
            else
            {
                rows.Clear();
                AuditSession.BookmarkList.CopyLatest(rows);
                total = AuditSession.BookmarkList.Rows.Count;
            }

            Ui.BeginVertical(DebugTheme.Card);
            Ui.Label((remote != null ? "SERVER BOOKMARKS (" : "BOOKMARKS (") + total + ")", DebugTheme.Section);
            if (rows.Count == 0)
            {
                Ui.Label("No bookmarks in this match yet.", DebugTheme.LabelMuted);
                Ui.EndVertical();
                return;
            }
            Ui.BeginHorizontal();
            Ui.Label("#", DebugTheme.LabelSmall, GUILayout.Width(30f));
            Ui.Label("TIME", DebugTheme.LabelSmall, GUILayout.Width(105f));
            Ui.Label("UNIT", DebugTheme.LabelSmall, GUILayout.Width(165f));
            Ui.Label("FACTION", DebugTheme.LabelSmall, GUILayout.Width(64f));
            Ui.Label("ORDER / MODE", DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));
            Ui.Label("BY", DebugTheme.LabelSmall, GUILayout.Width(100f));
            Ui.EndHorizontal();
            for (int i = 0; i < rows.Count; i++)
            {
                BookmarkRow b = rows[i];
                int sec = (int)b.Time;
                Ui.BeginHorizontal();
                Ui.Label(b.Number.ToString(), DebugTheme.LabelSmall, GUILayout.Width(30f));
                Ui.Label(sec / 60 + ":" + (sec % 60).ToString("00") + " (" + sec + " s)", DebugTheme.LabelSmall, GUILayout.Width(105f));
                if (b.UnitId == 0)
                {
                    Ui.Label("-", DebugTheme.LabelSmall, GUILayout.Width(165f));
                }
                else if (!IsFlying(b.UnitId))
                {
                    Ui.Label(DebugTheme.Colored(b.Label + " (gone)", DebugTheme.TextMuted), DebugTheme.LabelSmall, GUILayout.Width(165f));
                }
                else if (Ui.Button(b.Label, DebugTheme.ChipButton, GUILayout.Width(165f)))
                {
                    onSelectBot?.Invoke(b.UnitId);
                }
                Ui.Label(b.Faction, DebugTheme.LabelSmall, GUILayout.Width(64f));
                Ui.Label(string.IsNullOrEmpty(b.Mode) ? "-" : b.Order + " / " + b.Mode, DebugTheme.LabelSmall, GUILayout.ExpandWidth(true));
                Ui.Label(b.By, DebugTheme.LabelSmall, GUILayout.Width(100f));
                Ui.EndHorizontal();
            }
            if (total > rows.Count)
            {
                Ui.Label("Latest " + rows.Count + " shown; the older ones are in the trace.", DebugTheme.LabelSmall);
            }
            Ui.EndVertical();
        }

        private static bool IsFlying(uint id)
        {
            if (NetRole.IsPureClient)
            {
                return UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit u) && u != null && !u.disabled;
            }
            BotState bot = BotRegistry.FindById(id);
            return bot != null && !bot.DeathReported && bot.Aircraft != null && !bot.Aircraft.disabled;
        }

        private static void DrawRemoteServerSystemCard(Action onBookmark)
        {
            DebugSystemSnap sys = ClientDebugState.System;
            if (!ClientDebugState.Allowed || sys == null)
            {
                DebugTheme.DrawClientStatusCard("Server System Diagnostics");
                return;
            }
            Ui.BeginVertical(DebugTheme.Card);
            Ui.BeginHorizontal();
            Ui.Label("REMOTE SERVER DIAGNOSTICS (v" + ClientDebugState.ServerVersion + ")", DebugTheme.Section);
            GUILayout.FlexibleSpace();
            if (Ui.Button("Server Bookmark (" + NucleusConfig.KeyBookmark.Value + ")", DebugTheme.Button, GUILayout.ExpandWidth(false)))
            {
                onBookmark?.Invoke();
            }
            Ui.EndHorizontal();
            Ui.Label("Mission: " + DebugTheme.Colored(sys.Mission, DebugTheme.TextPrimary)
                + "   |   Map: " + sys.MapDesc
                + "   |   Bots: " + sys.BotCount + " (hosted " + sys.HostedCount + ")", DebugTheme.LabelSmall);
            Ui.Label("Server Net: " + sys.NetRole + " (mod peers " + sys.PeerCount + ")"
                + "   |   ClientDebug: " + sys.ClientDebugMode
                + "   |   PatchGuard: " + DebugTheme.Colored(sys.PatchGuardErrors.ToString(), sys.PatchGuardErrors > 0 ? DebugTheme.Bad : DebugTheme.Good),
                DebugTheme.LabelSmall);
            Ui.Label("Server Trace: " + DebugTheme.Colored(sys.TraceEnabled ? "ON" : "OFF", sys.TraceEnabled ? DebugTheme.Good : DebugTheme.Neutral)
                + "   |   Written: " + sys.TraceWritten + "   |   Dropped: " + sys.TraceDropped, DebugTheme.LabelSmall);
            if (!string.IsNullOrEmpty(sys.TraceLastError))
            {
                Ui.Label(DebugTheme.Colored("Server Trace Error: " + sys.TraceLastError, DebugTheme.Bad), DebugTheme.LabelSmall);
            }
            if (sys.Perf.Count > 0)
            {
                GUILayout.Space(4);
                float budget = Math.Max(0.1f, sys.BudgetMs);
                for (int i = 0; i < sys.Perf.Count; i++)
                {
                    DebugPerfRow p = sys.Perf[i];
                    Color c = p.AvgMs > budget ? DebugTheme.Bad : p.AvgMs > budget * 0.5f ? DebugTheme.Warn : DebugTheme.Good;
                    DebugTheme.DrawBar(p.Name, p.AvgMs / budget, c,
                        DebugTheme.F(p.AvgMs, "0.000") + " / " + DebugTheme.F(p.MaxMs, "0.00"), 88f);
                }
            }
            Ui.EndVertical();
        }
    }
}
