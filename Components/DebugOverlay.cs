using System;
using System.Globalization;
using Nucleus.Components.DebugUI;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Net;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Net;
using Nucleus.Pure.Risk;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace Nucleus.Components
{
    /// <summary>
    /// Modular tabbed IMGUI Command Inspector (remade in 0.22.4). Never created on a dedicated server.
    /// Provides clear visual inspection of the AI Director ("how &amp; why" orders are made), Fleet Roster,
    /// Selected Bot Inspector, M-key Map Controls, and System Perf/Trace.
    /// </summary>
    internal sealed class DebugOverlay : MonoBehaviour
    {
        private const int WindowId = 0x4E55434C; // "NUCL"

        private enum TabId
        {
            Director,
            Economy,
            Logistics,
            Bots,
            Bot,
            Map,
            System,
        }

        private static readonly string[] TabNames = { "Director", "Economy", "Logistics", "Bots", "Bot", "Map", "System" };

        /// <summary>Selected bot's unit id (0 = none). Also used by the trace filter "selected" and map overlays.</summary>
        public static uint SelectedId;

        /// <summary>Active faction name selected in the Director tab (shared with DirectorMapOverlay).</summary>
        public static string ActiveDirectorFaction;

        private Rect _window = new Rect(20, 70, 760, 560);
        private bool _visible;
        private bool _compact;
        private TabId _tab = TabId.Director;
        private bool _resizing;
        private Vector2 _resizeStartMouse;
        private Vector2 _resizeStartSize;

        private string _flash;
        private float _flashUntil;

        private readonly DirectorTab _directorTab = new DirectorTab();
        private readonly EconomyTab _economyTab = new EconomyTab();
        private readonly LogisticsTab _logisticsTab = new LogisticsTab();
        private readonly BotsTab _botsTab = new BotsTab();
        private readonly BotInspectorTab _botTab = new BotInspectorTab();
        private readonly MapAndSystemTab _mapSysTab = new MapAndSystemTab();

        private DynamicMap _hookedMap;

        private void Awake()
        {
            CameraStateManager.onFollowingUnitSet.AddListener(this, OnGameUnitSelected);
            ClientDebugState.OnAck = Flash;
        }

        private void OnDestroy()
        {
            CameraStateManager.onFollowingUnitSet.RemoveListener(this);
            if (ClientDebugState.OnAck == (Action<string>)Flash)
            {
                ClientDebugState.OnAck = null;
            }
            UnhookMap();
            DebugTheme.Dispose();
        }

        private void Update()
        {
            using var perf = Perf.Stage(PerfStage.OverlayDebug);
            try
            {
                SyncMapHook();
                if (InputFieldChecker.InsideInputField)
                {
                    return;
                }
                if (NucleusConfig.KeyToggleOverlay.Value.IsDown())
                {
                    _visible = !_visible;
                    Ui.Refresh();
                }
                if (NucleusConfig.KeyNextBot.Value.IsDown())
                {
                    SelectStep(1);
                }
                if (NucleusConfig.KeyBookmark.Value.IsDown())
                {
                    Bookmark();
                }
                if (NucleusConfig.KeyDumpRecorder.Value.IsDown())
                {
                    DumpSelected();
                }
                UpdateClientSubscription();
            }
            catch (Exception e)
            {
                PatchGuard.Report("DebugOverlay.Update", e);
            }
        }

        private void OnGUI()
        {
            if (!_visible && Time.realtimeSinceStartup > _flashUntil)
            {
                return;
            }
            using var perf = Perf.Stage(PerfStage.OverlayDebug);
            try
            {
                DebugTheme.Ensure();
                if (Time.realtimeSinceStartup <= _flashUntil && _flash != null)
                {
                    GUI.Box(new Rect(Screen.width * 0.5f - 160, 52, 320, 26), _flash, DebugTheme.MarkerLabel);
                }
                if (!_visible)
                {
                    return;
                }
                if (NetRole.IsPureClient)
                {
                    DrawRemoteMarker();
                }
                else
                {
                    BotState bot = Selected();
                    DrawMarker(bot);
                }

                HandleResize();
                ClampWindow();
                string title = ModInfo.Name + " " + ModInfo.Build + "  —  Tactical Debug Inspector";
                if (NetRole.IsPureClient)
                {
                    title += ClientDebugState.Allowed
                        ? "  [REMOTE v" + ClientDebugState.ServerVersion + "]"
                        : ClientDebugState.ConnectedToNucleus ? "  [REMOTE LOCKED]" : "  [VANILLA SERVER]";
                }
                _window = GUI.Window(WindowId, _window, DrawWindow, title, DebugTheme.Window);
                ActiveDirectorFaction = _directorTab.ActiveFactionName;
            }
            catch (Exception e)
            {
                PatchGuard.Report("DebugOverlay.OnGUI", e);
            }
        }

        private void DrawWindow(int id)
        {
            using var perf = Perf.Stage(PerfStage.OverlayDebug); // Unity calls it after OnGUI returned
            EventType type = Event.current.type;
            if (!Ui.Live(_window.size))
            {
                if (type == EventType.Repaint)
                {
                    Ui.Replay();
                }
            }
            else if (type != EventType.KeyDown && type != EventType.KeyUp) // nothing to type into: held flight keys send many of these
            {
                Ui.Begin();
                DrawContents();
                Ui.End();
            }

            // Resize grip indicator in bottom-right corner
            Rect grip = new Rect(_window.width - 16f, _window.height - 16f, 14f, 14f);
            GUI.Label(grip, "///", DebugTheme.LabelSmall);

            // Drag by title bar only so sliders/scrollbars inside the window never drag the window
            GUI.DragWindow(new Rect(0, 0, _window.width - 28f, 24f));
        }

        private void DrawContents()
        {
            // Top navigation bar: tabs + quick actions
            Ui.BeginHorizontal();
            for (int i = 0; i < TabNames.Length; i++)
            {
                TabId tid = (TabId)i;
                string label = TabNames[i];
                if (tid == TabId.Bots)
                {
                    int botCount = NetRole.IsPureClient
                        ? (ClientDebugState.Bots != null ? ClientDebugState.Bots.Rows.Count : 0)
                        : BotRegistry.Count;
                    label += " (" + botCount + ")";
                }
                if (tid == TabId.System && PatchGuard.ErrorCount > 0) label += " [" + PatchGuard.ErrorCount + "!]";
                if (Ui.Button(label, _tab == tid ? DebugTheme.TabActive : DebugTheme.Tab, GUILayout.ExpandWidth(false)))
                {
                    _tab = tid;
                }
            }
            GUILayout.FlexibleSpace();
            if (Ui.Button(_compact ? "Expand" : "Compact", DebugTheme.Button, GUILayout.ExpandWidth(false)))
            {
                _compact = !_compact;
                _window.width = _compact ? 560f : 760f;
                _window.height = _compact ? 420f : 560f;
            }
            if (Ui.Button("X", DebugTheme.Button, GUILayout.Width(24f)))
            {
                _visible = false;
            }
            Ui.EndHorizontal();

            GUILayout.Space(4);

            switch (_tab)
            {
                case TabId.Director:
                    _directorTab.Draw(SelectAndInspect, OpenEconomyTab, OpenLogisticsTab);
                    break;
                case TabId.Economy:
                    _economyTab.Draw(SelectAndInspect);
                    break;
                case TabId.Logistics:
                    _logisticsTab.Draw(SelectAndInspect);
                    break;
                case TabId.Bots:
                    _botsTab.Draw(SelectedId, SelectAndInspect);
                    break;
                case TabId.Bot:
                    _botTab.Draw(Selected(), () => SelectStep(-1), () => SelectStep(1), DumpSelected);
                    break;
                case TabId.Map:
                    _mapSysTab.DrawMapTab();
                    break;
                case TabId.System:
                    _mapSysTab.DrawSystemTab(Bookmark, SelectAndInspect);
                    break;
            }
        }

        private void OpenEconomyTab(string factionName)
        {
            _economyTab.SelectFaction(factionName);
            _tab = TabId.Economy;
        }

        private void OpenLogisticsTab(string factionName)
        {
            _logisticsTab.SelectFaction(factionName);
            _tab = TabId.Logistics;
        }

        private void HandleResize()
        {
            Event ev = Event.current;
            if (ev == null)
            {
                return;
            }
            Rect gripScreen = new Rect(_window.xMax - 18f, _window.yMax - 18f, 18f, 18f);
            if (ev.type == EventType.MouseDown && ev.button == 0 && gripScreen.Contains(ev.mousePosition))
            {
                _resizing = true;
                _resizeStartMouse = ev.mousePosition;
                _resizeStartSize = new Vector2(_window.width, _window.height);
                ev.Use();
            }
            else if (_resizing && ev.type == EventType.MouseDrag)
            {
                Vector2 delta = ev.mousePosition - _resizeStartMouse;
                _window.width = Mathf.Clamp(_resizeStartSize.x + delta.x, 520f, Screen.width - 20f);
                _window.height = Mathf.Clamp(_resizeStartSize.y + delta.y, 340f, Screen.height - 20f);
                ev.Use();
            }
            else if (_resizing && ev.type == EventType.MouseUp)
            {
                _resizing = false;
                ev.Use();
            }
        }

        private void ClampWindow()
        {
            _window.width = Mathf.Min(_window.width, Math.Max(400f, Screen.width - 20f));
            _window.height = Mathf.Min(_window.height, Math.Max(300f, Screen.height - 20f));
            _window.x = Mathf.Clamp(_window.x, 0f, Math.Max(0f, Screen.width - _window.width));
            _window.y = Mathf.Clamp(_window.y, 0f, Math.Max(0f, Screen.height - _window.height));
        }

        private void SelectAndInspect(uint botId)
        {
            SelectedId = botId;
            _tab = TabId.Bot;
            if (NetRole.IsPureClient)
            {
                DebugBotRow row = ClientDebugState.FindBotRow(botId);
                Flash("Inspecting " + (row != null ? row.Label : "#" + botId));
                return;
            }
            BotState b = BotRegistry.FindById(botId);
            if (b != null)
            {
                Flash("Inspecting " + b.Label);
            }
        }

        private void SyncMapHook()
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (ReferenceEquals(map, _hookedMap))
            {
                return;
            }
            UnhookMap();
            if (map != null)
            {
                map.onUnitSelected += OnGameUnitSelected;
                _hookedMap = map;
            }
        }

        private void UnhookMap()
        {
            if (_hookedMap != null)
            {
                _hookedMap.onUnitSelected -= OnGameUnitSelected;
                _hookedMap = null;
            }
        }

        private void OnGameUnitSelected(Unit unit)
        {
            if (NucleusConfig.OverlaySyncMapSelection == null || !NucleusConfig.OverlaySyncMapSelection.Value)
            {
                return;
            }
            if (!(unit is Aircraft aircraft))
            {
                return;
            }
            if (NetRole.IsPureClient)
            {
                if (aircraft.Player != null)
                {
                    return;
                }
                uint id = aircraft.persistentID.Id;
                SelectedId = id;
                if (_visible)
                {
                    _tab = TabId.Bot;
                    DebugBotRow row = ClientDebugState.FindBotRow(id);
                    Flash("Inspecting " + (row != null ? row.Label : (aircraft.definition != null ? aircraft.definition.unitName : aircraft.name) + " #" + id));
                }
                return;
            }
            BotState bot = BotRegistry.Get(aircraft);
            if (bot == null)
            {
                return;
            }
            SelectedId = bot.Id;
            if (_visible)
            {
                _tab = TabId.Bot;
                Flash("Inspecting " + bot.Label);
            }
        }

        private static void DrawMarker(BotState bot)
        {
            Camera cam = Camera.main;
            if (bot == null || cam == null || bot.Aircraft == null)
            {
                return;
            }
            Vector3 screen = cam.WorldToScreenPoint(bot.Aircraft.transform.position);
            if (screen.z <= 0f)
            {
                return;
            }
            string role = bot.Assignment != null ? " [" + MissionTypes.Name(bot.Assignment.Role).ToUpperInvariant() + "]" : "";
            string mode = bot.Brain.Active && bot.Brain.Mode != BrainMode.Delegate
                ? " " + DebugTheme.Colored(BrainModes.Name(bot.Brain.Mode).ToUpperInvariant(), DebugTheme.ColorOf(bot.Brain.Mode))
                : "";
            GUI.Box(new Rect(screen.x - 6, Screen.height - screen.y - 12, 260, 22),
                "[+] " + bot.Label + role + mode, DebugTheme.MarkerLabel);
        }

        private static BotState Selected()
        {
            BotState bot = SelectedId != 0 ? BotRegistry.FindById(SelectedId) : null;
            if (bot == null && BotRegistry.Count > 0)
            {
                bot = BotRegistry.All[0];
                SelectedId = bot.Id;
            }
            return bot;
        }

        private void SelectStep(int delta)
        {
            if (NetRole.IsPureClient)
            {
                DebugBotsSnap snap = ClientDebugState.Bots;
                if (snap == null || snap.Rows.Count == 0)
                {
                    SelectedId = 0;
                    return;
                }
                int idx = -1;
                for (int i = 0; i < snap.Rows.Count; i++)
                {
                    if (snap.Rows[i].Id == SelectedId)
                    {
                        idx = i;
                        break;
                    }
                }
                int nextRemoteIdx = idx < 0 ? 0 : (idx + delta + snap.Rows.Count) % snap.Rows.Count;
                SelectedId = snap.Rows[nextRemoteIdx].Id;
                Flash("Selected " + snap.Rows[nextRemoteIdx].Label);
                return;
            }
            int count = BotRegistry.Count;
            if (count == 0)
            {
                SelectedId = 0;
                return;
            }
            int index = -1;
            for (int i = 0; i < count; i++)
            {
                if (BotRegistry.All[i].Id == SelectedId)
                {
                    index = i;
                    break;
                }
            }
            int nextIdx = index < 0 ? 0 : (index + delta + count) % count;
            BotState next = BotRegistry.All[nextIdx];
            SelectedId = next.Id;
            Flash("Selected " + next.Label);
        }

        private void Bookmark()
        {
            double now = TraceLog.MissionTime;
            if (NetRole.IsPureClient)
            {
                DebugBotRow row = ClientDebugState.FindBotRow(SelectedId);
                int local = AuditSession.AddBookmark(null, now, "me", SelectedId, row != null ? row.Label : SelectedId != 0 ? "#" + SelectedId : "");
                if (Session.Started)
                {
                    var le = TraceEvent.Of(Subsystem.Overlay, TraceKind.Bookmark);
                    le.A = "manual_client";
                    le.I0 = local;
                    TraceLog.Emit(ref le, null);
                }
                ModLog.Info(Subsystem.Overlay, "Client bookmark #" + local + " at " + F(Time.timeSinceLevelLoad, "0.0") + " s.");
                if (ClientDebugState.SendBookmark(SelectedId))
                {
                    Flash("Bookmark sent to server..."); // the server numbers it: OnAck
                }
                else
                {
                    Flash("Local bookmark #" + local);
                }
                return;
            }
            BotState bot = Selected();
            int number = AuditSession.AddBookmark(bot, now, "host");
            var e = TraceEvent.Of(Subsystem.Overlay, TraceKind.Bookmark);
            e.A = "manual";
            e.I0 = number;
            TraceLog.Emit(ref e, bot);
            AuditSession.RecordBookmark(number, bot, now);
            if (bot != null)
            {
                Recorder.Dump(bot, "bookmark:" + number, force: true);
            }
            ModLog.Info(Subsystem.Overlay, "Bookmark #" + number + " at " + F(Time.timeSinceLevelLoad, "0.0") + " s.");
            Flash("Bookmark #" + number);
        }

        private void DumpSelected()
        {
            if (NetRole.IsPureClient)
            {
                if (SelectedId == 0)
                {
                    Flash("No bot selected");
                }
                else if (ClientDebugState.SendDumpRecorder(SelectedId))
                {
                    Flash("Requested server Rec dump...");
                }
                else
                {
                    Flash("Remote debug locked or vanilla server");
                }
                return;
            }
            BotState bot = Selected();
            if (bot != null && Recorder.Dump(bot, "manual", force: true))
            {
                Flash("Recorder dumped: " + bot.Label);
            }
            else
            {
                Flash("Nothing to dump (recorder off or empty)");
            }
        }

        private void UpdateClientSubscription()
        {
            if (!NetRole.IsPureClient)
            {
                return;
            }
            DebugSubFlags flags = DebugSubFlags.None;
            if (_visible)
            {
                switch (_tab)
                {
                    case TabId.Director:
                        flags |= DebugSubFlags.Director;
                        break;
                    case TabId.Economy:
                        flags |= DebugSubFlags.Economy;
                        break;
                    case TabId.Logistics:
                        flags |= DebugSubFlags.Logistics;
                        break;
                    case TabId.Bots:
                        flags |= DebugSubFlags.Bots;
                        break;
                    case TabId.Bot:
                        flags |= DebugSubFlags.BotDetail | DebugSubFlags.Bots;
                        break;
                    case TabId.Map:
                        flags |= DebugSubFlags.RiskMap | DebugSubFlags.Director;
                        break;
                    case TabId.System:
                        flags |= DebugSubFlags.System;
                        break;
                }
            }
            if (DynamicMap.mapMaximized)
            {
                if (DirectorConfig.On && NucleusConfig.DirectorMapOverlay != null && NucleusConfig.DirectorMapOverlay.Value)
                {
                    flags |= DebugSubFlags.DirectorMap;
                    if (NucleusConfig.DirectorMapLogistics.Value)
                    {
                        flags |= DebugSubFlags.LogisticsMap;
                    }
                }
                if (RiskConfig.OverlayOn)
                {
                    flags |= DebugSubFlags.RiskMap;
                    if (RiskConfig.OverlayHidesAircraft)
                    {
                        flags |= DebugSubFlags.RiskHideAircraft;
                    }
                    if (RiskConfig.OverlayFollowsBand)
                    {
                        flags |= DebugSubFlags.RiskAutoBand;
                    }
                    if (RiskConfig.OverlayHidesHazards)
                    {
                        flags |= DebugSubFlags.RiskHideHazards;
                    }
                }
            }

            // The tab and the map each follow their own faction, as on the host.
            string faction = _tab == TabId.Economy ? _economyTab.ActiveFactionName
                : _tab == TabId.Logistics ? _logisticsTab.ActiveFactionName : _directorTab.ActiveFactionName;
            string mapFaction = RiskConfig.OverlayFaction != null ? RiskConfig.OverlayFaction.Value : "";
            if (string.IsNullOrWhiteSpace(mapFaction))
            {
                mapFaction = _directorTab.ActiveFactionName;
            }
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            string own = map != null && map.HQ != null && map.HQ.faction != null ? map.HQ.faction.factionName : "";
            if (string.IsNullOrWhiteSpace(faction))
            {
                faction = own;
            }
            if (string.IsNullOrWhiteSpace(mapFaction))
            {
                mapFaction = own;
            }

            byte band = (byte)Mathf.Clamp(RiskConfig.OverlayBand != null ? RiskConfig.OverlayBand.Value : 0, 0, RiskBands.Count - 1);
            byte layer = (byte)(RiskConfig.OverlayLayer != null ? (int)RiskConfig.OverlayLayer.Value : 0);
            bool allRoutes = NucleusConfig.DirectorMapAllRoutes != null && NucleusConfig.DirectorMapAllRoutes.Value;
            ClientDebugState.SetDesired(flags, faction, mapFaction, SelectedId, band, layer, allRoutes);
        }

        private static void DrawRemoteMarker()
        {
            if (SelectedId == 0)
            {
                return;
            }
            Camera cam = Camera.main;
            if (cam == null)
            {
                return;
            }
            Aircraft target = null;
            foreach (Aircraft ac in UnitRegistry.allAircraft)
            {
                if (ac != null && !ac.disabled && ac.persistentID.Id == SelectedId)
                {
                    target = ac;
                    break;
                }
            }
            if (target == null)
            {
                return;
            }
            Vector3 screen = cam.WorldToScreenPoint(target.transform.position);
            if (screen.z <= 0f)
            {
                return;
            }
            DebugBotRow row = ClientDebugState.FindBotRow(SelectedId);
            string label = row != null ? row.Label : ((target.definition != null ? target.definition.unitName : target.name) + " #" + SelectedId);
            string role = row != null && row.OrderRole != MissionType.None ? " [" + MissionTypes.Name(row.OrderRole).ToUpperInvariant() + "]" : "";
            string mode = row != null && row.BrainMode != BrainMode.Delegate
                ? " " + DebugTheme.Colored(BrainModes.Name(row.BrainMode).ToUpperInvariant(), DebugTheme.ColorOf(row.BrainMode))
                : "";
            GUI.Box(new Rect(screen.x - 6, Screen.height - screen.y - 12, 260, 22),
                "[+] " + label + role + mode, DebugTheme.MarkerLabel);
        }

        private void Flash(string text)
        {
            Ui.Refresh(); // said whenever another bot or tab is shown
            _flash = text;
            _flashUntil = Time.realtimeSinceStartup + 2f;
        }

        private static string F(float value, string format) => value.ToString(format, CultureInfo.InvariantCulture);
    }
}
