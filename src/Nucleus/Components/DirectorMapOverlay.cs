using System;
using System.Collections.Generic;
using System.Globalization;
using Nucleus.AI.Director;
using Nucleus.AI.Risk;
using Nucleus.Components.DebugUI;
using Nucleus.Core;
using Nucleus.Net;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Net;
using Nucleus.Pure.Risk;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Nucleus.Components
{
    /// <summary>
    /// 0.22.4: Tactical M-key map overlay for the AI Director. Renders active package order lines,
    /// rendezvous points, attack/CAP rings, Open/Waiting/Rejected request markers with reasons,
    /// and active A* routes directly on <c>DynamicMap.mapImage</c> in a single <see cref="MaskableGraphic"/> draw call.
    /// </summary>
    internal static class DirectorMapOverlay
    {
        private const float RefreshSeconds = 0.25f;
        private const int MaxLabels = 64;
        private const float LogisticsSeconds = 1f;
        internal static readonly Color LogisticsColor = new Color(0.25f, 0.85f, 0.95f, 0.85f);

        private static GameObject _root;
        private static DirectorVectorGraphic _graphic;
        private static readonly List<Text> Labels = new List<Text>(MaxLabels);
        /// <summary>The host's own logistics snapshot; a client gets it from the server.</summary>
        private static DebugLogisticsSnap _logistics;
        private static float _logisticsAt;
        private static Font _font;
        private static float _nextRefresh;
        private static float _lastZoom = -1f;

        public static string ActiveFaction { get; private set; }

        public static void Tick()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                return;
            }
            if (!Session.Started || !DirectorConfig.On || NucleusConfig.DirectorMapOverlay == null || !NucleusConfig.DirectorMapOverlay.Value)
            {
                SetVisible(false);
                ActiveFaction = null;
                return;
            }
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map == null || map.mapImage == null || !DynamicMap.mapMaximized)
            {
                SetVisible(false);
                return;
            }
            if (NetRole.IsPureClient)
            {
                TickRemote(map);
                return;
            }
            FactionDirector.DirectorState state = PickFaction(map);
            if (state == null)
            {
                SetVisible(false);
                ActiveFaction = null;
                return;
            }

            EnsureVisual(map);
            SetVisible(true);
            ActiveFaction = state.Name;

            float zoom = Mathf.Max(0.25f, map.mapImage.transform.localScale.x);
            float now = Time.realtimeSinceStartup;
            if (now < _nextRefresh && Math.Abs(zoom - _lastZoom) < 0.02f)
            {
                return;
            }
            _nextRefresh = now + RefreshSeconds;
            _lastZoom = zoom;

            float df = DisplayFactorOf(map);
            float invZoom = 1f / zoom;
            Rebuild(state, df, invZoom);
        }

        public static void Reset()
        {
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root);
                _root = null;
            }
            _graphic = null;
            Labels.Clear();
            _nextRefresh = 0f;
            _lastZoom = -1f;
            _logistics = null;
            ActiveFaction = null;
        }

        private static FactionDirector.DirectorState PickFaction(DynamicMap map)
        {
            IReadOnlyList<FactionDirector.DirectorState> all = FactionDirector.All;
            if (all.Count == 0)
            {
                return null;
            }
            // 1. Explicit RiskMap faction override if set
            string wanted = RiskConfig.OverlayFaction != null ? RiskConfig.OverlayFaction.Value : null;
            if (!string.IsNullOrWhiteSpace(wanted))
            {
                FactionDirector.DirectorState match = FindByName(all, wanted.Trim());
                if (match != null) return match;
            }
            // 2. Active faction chosen in the Director debug tab
            if (!string.IsNullOrWhiteSpace(DebugOverlay.ActiveDirectorFaction))
            {
                FactionDirector.DirectorState match = FindByName(all, DebugOverlay.ActiveDirectorFaction);
                if (match != null) return match;
            }
            // 3. Selected bot's faction
            if (DebugOverlay.SelectedId != 0)
            {
                BotState sel = BotRegistry.FindById(DebugOverlay.SelectedId);
                if (sel != null && sel.Aircraft != null)
                {
                    FactionDirector.DirectorState st = FactionDirector.StateOf(sel.Aircraft.NetworkHQ);
                    if (st != null) return st;
                }
            }
            // 4. Local player's map HQ
            if (map.HQ != null)
            {
                FactionDirector.DirectorState st = FactionDirector.StateOf(map.HQ);
                if (st != null) return st;
            }
            return all[0];
        }

        private static FactionDirector.DirectorState FindByName(IReadOnlyList<FactionDirector.DirectorState> all, string name)
        {
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return all[i];
                }
            }
            return null;
        }

        private static void EnsureVisual(DynamicMap map)
        {
            if (_root != null && _root.transform.parent == map.mapImage.transform)
            {
                return;
            }
            Reset();
            _root = new GameObject("NucleusDirectorMapOverlay", typeof(RectTransform), typeof(CanvasRenderer), typeof(DirectorVectorGraphic));
            _root.transform.SetParent(map.mapImage.transform, worldPositionStays: false);
            // Right above RiskMapOverlay (sibling 0) and below unit icons.
            _root.transform.SetSiblingIndex(Math.Min(1, map.mapImage.transform.childCount - 1));

            RectTransform rt = _root.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(2048f, 2048f);
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;

            _graphic = _root.GetComponent<DirectorVectorGraphic>();
            _graphic.raycastTarget = false;
            _graphic.color = Color.white;

            EnsureFont();
            if (_font != null)
            {
                for (int i = 0; i < MaxLabels; i++)
                {
                    var go = new GameObject("DirLabel_" + i, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text), typeof(Outline));
                    go.transform.SetParent(_root.transform, worldPositionStays: false);
                    RectTransform lrt = go.GetComponent<RectTransform>();
                    lrt.anchorMin = new Vector2(0.5f, 0.5f);
                    lrt.anchorMax = new Vector2(0.5f, 0.5f);
                    lrt.pivot = new Vector2(0f, 0.5f);
                    lrt.sizeDelta = new Vector2(240f, 18f);

                    Text txt = go.GetComponent<Text>();
                    txt.font = _font;
                    txt.fontSize = 11;
                    txt.fontStyle = FontStyle.Bold;
                    txt.alignment = TextAnchor.MiddleLeft;
                    txt.horizontalOverflow = HorizontalWrapMode.Overflow;
                    txt.verticalOverflow = VerticalWrapMode.Overflow;
                    txt.raycastTarget = false;

                    Outline ol = go.GetComponent<Outline>();
                    ol.effectColor = new Color(0f, 0f, 0f, 0.85f);
                    ol.effectDistance = new Vector2(1f, -1f);

                    go.SetActive(false);
                    Labels.Add(txt);
                }
            }
        }

        private static void EnsureFont()
        {
            if (_font != null)
            {
                return;
            }
            try
            {
                _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
            catch
            {
                _font = null;
            }
            if (_font == null)
            {
                try
                {
                    _font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                }
                catch
                {
                    _font = null;
                }
            }
        }

        private static void SetVisible(bool visible)
        {
            if (_root != null && _root.activeSelf != visible)
            {
                _root.SetActive(visible);
            }
        }

        private static float DisplayFactorOf(DynamicMap map)
        {
            if (map.mapDisplayFactor > 1e-6f)
            {
                return map.mapDisplayFactor;
            }
            float mapDim = map.mapDimension > 100f ? map.mapDimension : Math.Max(MapInfo.SizeX, MapInfo.SizeZ);
            if (mapDim <= 100f) mapDim = 81920f;
            float scale = map.mapScaleMaximized > 10f ? map.mapScaleMaximized : 900f;
            return scale / mapDim;
        }

        private static void TickRemote(DynamicMap map)
        {
            DebugDirectorSnap snap = ClientDebugState.DirectorMap;
            if (!ClientDebugState.Allowed || snap == null || string.IsNullOrEmpty(snap.ActiveFaction))
            {
                SetVisible(false);
                ActiveFaction = null;
                return;
            }
            EnsureVisual(map);
            SetVisible(true);
            ActiveFaction = snap.ActiveFaction;

            float zoom = Mathf.Max(0.25f, map.mapImage.transform.localScale.x);
            float now = Time.realtimeSinceStartup;
            if (now < _nextRefresh && Math.Abs(zoom - _lastZoom) < 0.02f)
            {
                return;
            }
            _nextRefresh = now + RefreshSeconds;
            _lastZoom = zoom;

            float df = DisplayFactorOf(map);
            float invZoom = 1f / zoom;
            RebuildRemote(snap, df, invZoom);
        }

        private static void RebuildRemote(DebugDirectorSnap s, float df, float invZoom)
        {
            _graphic.ClearGeometry();
            int usedLabels = 0;
            float lineW = 1.6f * invZoom;
            float thinW = 1.1f * invZoom;
            float markerR = 5.5f * invZoom;

            if (NucleusConfig.DirectorMapPackages.Value)
            {
                for (int i = 0; i < s.Packages.Count; i++)
                {
                    DebugPackageRow pkg = s.Packages[i];
                    Vector2 tgt = new Vector2(pkg.TargetX * df, pkg.TargetZ * df);
                    Color pkgCol = DebugTheme.ColorOf(pkg.Type);
                    Color ringCol = new Color(pkgCol.r, pkgCol.g, pkgCol.b, 0.55f);

                    if (pkg.RingRadius > 500f)
                    {
                        _graphic.AddRing(tgt, pkg.RingRadius * df, thinW, 28, ringCol);
                    }
                    _graphic.AddDiamond(tgt, markerR, pkgCol);

                    Vector2 rv = pkg.HasRv ? new Vector2(pkg.RvX * df, pkg.RvZ * df) : tgt;
                    if (pkg.HasRv && !pkg.Pushed)
                    {
                        _graphic.AddRing(rv, 4.5f * invZoom, thinW, 12, DebugTheme.Warn);
                        _graphic.AddDashedLine(rv, tgt, lineW, 8f * invZoom, new Color(pkgCol.r, pkgCol.g, pkgCol.b, 0.75f));
                    }

                    for (int m = 0; m < pkg.Members.Count; m++)
                    {
                        DebugPackageMemberRow mem = pkg.Members[m];
                        Vector2 bpos = new Vector2(mem.PosX * df, mem.PosZ * df);
                        Color mCol = DebugTheme.ColorOf(mem.Role);
                        Vector2 dest = pkg.HasRv && !pkg.Pushed ? rv : tgt;
                        _graphic.AddLine(bpos, dest, lineW, new Color(mCol.r, mCol.g, mCol.b, 0.85f));
                    }

                    string tag = "PKG#" + pkg.Id + " " + DirectorExplain.MissionTag(pkg.Type, pkg.TaskId);
                    if (pkg.Suppressing) tag += " [SUPP]";
                    else if (!pkg.Pushed && pkg.PushRemaining > 0.5f) tag += " (PUSH " + pkg.PushRemaining.ToString("0", CultureInfo.InvariantCulture) + "s)";
                    PlaceLabel(ref usedLabels, tgt + new Vector2(8f * invZoom, 0f), tag, pkgCol, invZoom);
                }
            }

            if (NucleusConfig.DirectorMapRequests.Value)
            {
                for (int i = 0; i < s.Requests.Count; i++)
                {
                    DebugRequestRow r = s.Requests[i];
                    if (r.State == RequestState.Flying || r.State == RequestState.Done) continue;
                    Vector2 pos = new Vector2(r.TargetX * df, r.TargetZ * df);
                    Color col = DebugTheme.ColorOf(r.State);
                    if (r.State == RequestState.Rejected)
                    {
                        _graphic.AddCross(pos, markerR * 1.1f, lineW, col);
                        string why = r.Reason == RequestCheck.ReasonUnsuppressible || r.Reason == "too_hot"
                            ? "HOT " + DirectorExplain.Pct(r.Risk)
                            : r.Reason == RequestCheck.ReasonNoSuppression ? "NO SEAD"
                            : (string.IsNullOrEmpty(r.Reason) ? "REJ" : r.Reason);
                        PlaceLabel(ref usedLabels, pos + new Vector2(8f * invZoom, -4f * invZoom),
                            "REJ #" + r.Id + " " + DirectorExplain.MissionTag(r.Type, r.TaskId) + ": " + why, col, invZoom);
                    }
                    else if (r.State == RequestState.Waiting)
                    {
                        _graphic.AddDiamond(pos, markerR * 0.9f, col);
                        string why = r.Reason == "waiting_sead" ? "WAIT SEAD" : "WAIT AIR";
                        PlaceLabel(ref usedLabels, pos + new Vector2(8f * invZoom, -4f * invZoom),
                            why + " #" + r.Id + " " + DirectorExplain.MissionTag(r.Type, r.TaskId), col, invZoom);
                    }
                    else
                    {
                        _graphic.AddRing(pos, markerR * 0.8f, thinW, 10, col);
                    }
                }
            }

            if (NucleusConfig.DirectorMapRoutes.Value && ClientDebugState.Bots != null)
            {
                Color activeRouteCol = new Color(0.30f, 0.96f, 0.72f, 0.90f);
                Color pausedRouteCol = new Color(0.30f, 0.96f, 0.72f, 0.30f);
                List<DebugRouteSnap> routes = ClientDebugState.Bots.Routes;
                for (int i = 0; i < routes.Count; i++)
                {
                    DebugRouteSnap rt = routes[i];
                    if (rt.PointXs.Count == 0) continue;
                    Color routeCol = rt.BrainOverriding ? pausedRouteCol : activeRouteCol;
                    Vector2 prev = new Vector2(rt.PosX * df, rt.PosZ * df);
                    if (rt.BrainOverriding && rt.BotId == DebugOverlay.SelectedId)
                    {
                        DebugBotRow row = ClientDebugState.FindBotRow(rt.BotId);
                        if (row != null) PlacePauseLabel(ref usedLabels, prev, row.BrainMode, row.TargetLabel, invZoom);
                    }
                    for (int p = 0; p < rt.PointXs.Count; p++)
                    {
                        Vector2 wp = new Vector2(rt.PointXs[p] * df, rt.PointZs[p] * df);
                        _graphic.AddDashedLine(prev, wp, lineW, 6f * invZoom, routeCol);
                        _graphic.AddDiamond(wp, 3.0f * invZoom, routeCol);
                        prev = wp;
                    }
                }
            }

            DrawLogistics(ClientDebugState.LogisticsMap, df, invZoom, ref usedLabels);

            for (int i = usedLabels; i < Labels.Count; i++)
            {
                if (Labels[i].gameObject.activeSelf)
                {
                    Labels[i].gameObject.SetActive(false);
                }
            }

            _graphic.Commit();
        }

        private static void Rebuild(FactionDirector.DirectorState s, float df, float invZoom)
        {
            _graphic.ClearGeometry();
            int usedLabels = 0;
            double now = Time.timeSinceLevelLoad;
            float lineW = 1.6f * invZoom;
            float thinW = 1.1f * invZoom;
            float markerR = 5.5f * invZoom;

            // 1. Active Packages: member -> rendezvous -> target + attack/CAP rings
            if (NucleusConfig.DirectorMapPackages.Value)
            {
                for (int i = 0; i < s.Packages.Count; i++)
                {
                    FactionDirector.Package pkg = s.Packages[i];
                    MissionRequest r = pkg.Request;
                    Vector2 tgt = ToMap(r.TargetPos, df);
                    Color pkgCol = DebugTheme.ColorOf(r.Type);
                    Color ringCol = new Color(pkgCol.r, pkgCol.g, pkgCol.b, 0.55f);

                    // Target / station ring
                    float ringMeters = 0f;
                    if (r.Type == MissionType.Cap)
                    {
                        float maxCapR = 0f;
                        for (int m = 0; m < pkg.Members.Count; m++)
                        {
                            if (pkg.Members[m].A != null && pkg.Members[m].A.EngageRadius > maxCapR)
                            {
                                maxCapR = pkg.Members[m].A.EngageRadius;
                            }
                        }
                        ringMeters = maxCapR > 0f ? maxCapR : DirectorConfig.CapRadius.Value;
                    }
                    else if (r.Type == MissionType.Strike && pkg.RingRadius > 0f)
                    {
                        ringMeters = pkg.RingRadius;
                    }
                    if (ringMeters > 500f)
                    {
                        _graphic.AddRing(tgt, ringMeters * df, thinW, 28, ringCol);
                    }
                    _graphic.AddDiamond(tgt, markerR, pkgCol);

                    // Rendezvous point & leg to target
                    Vector2 rv = pkg.HasRendezvous ? ToMap(pkg.Rendezvous, df) : tgt;
                    if (pkg.HasRendezvous && !pkg.Pushed)
                    {
                        _graphic.AddRing(rv, 4.5f * invZoom, thinW, 12, DebugTheme.Warn);
                        _graphic.AddDashedLine(rv, tgt, lineW, 8f * invZoom, new Color(pkgCol.r, pkgCol.g, pkgCol.b, 0.75f));
                    }

                    // Member lines
                    for (int m = 0; m < pkg.Members.Count; m++)
                    {
                        FactionDirector.Member mem = pkg.Members[m];
                        BotState bot = BotRegistry.FindById(mem.BotId);
                        if (bot == null || bot.Aircraft == null) continue;
                        GlobalPosition bp = bot.Aircraft.GlobalPosition();
                        Vector2 bpos = new Vector2(bp.x * df, bp.z * df);
                        Color mCol = DebugTheme.ColorOf(mem.Role);
                        Vector2 dest = pkg.HasRendezvous && !pkg.Pushed ? rv : tgt;
                        _graphic.AddLine(bpos, dest, lineW, new Color(mCol.r, mCol.g, mCol.b, 0.85f));
                    }

                    // Label
                    string tag = "PKG#" + pkg.Id + " " + DirectorExplain.MissionTag(r.Type, r.TaskId);
                    if (pkg.Suppressing) tag += " [SUPP]";
                    else if (!pkg.Pushed && pkg.PushTime > now) tag += " (PUSH " + ((float)(pkg.PushTime - now)).ToString("0", CultureInfo.InvariantCulture) + "s)";
                    PlaceLabel(ref usedLabels, tgt + new Vector2(8f * invZoom, 0f), tag, pkgCol, invZoom);
                }
            }

            // 2. Non-flying Request Markers (Open / Waiting / Rejected)
            if (NucleusConfig.DirectorMapRequests.Value)
            {
                IReadOnlyList<MissionRequest> items = s.Queue.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    MissionRequest r = items[i];
                    if (r.State == RequestState.Flying || r.State == RequestState.Done)
                    {
                        continue;
                    }
                    Vector2 pos = ToMap(r.TargetPos, df);
                    Color col = DebugTheme.ColorOf(r.State);
                    if (r.State == RequestState.Rejected)
                    {
                        _graphic.AddCross(pos, markerR * 1.1f, lineW, col);
                        string why = r.Reason == RequestCheck.ReasonUnsuppressible || r.Reason == "too_hot"
                            ? "HOT " + DirectorExplain.Pct(r.LastRisk)
                            : r.Reason == RequestCheck.ReasonNoSuppression ? "NO SEAD"
                            : (r.Reason ?? "REJ");
                        PlaceLabel(ref usedLabels, pos + new Vector2(8f * invZoom, -4f * invZoom),
                            "REJ #" + r.Id + " " + DirectorExplain.MissionTag(r.Type, r.TaskId) + ": " + why, col, invZoom);
                    }
                    else if (r.State == RequestState.Waiting)
                    {
                        _graphic.AddDiamond(pos, markerR * 0.9f, col);
                        string why = r.Reason == "waiting_sead" ? "WAIT SEAD" : "WAIT AIR";
                        PlaceLabel(ref usedLabels, pos + new Vector2(8f * invZoom, -4f * invZoom),
                            why + " #" + r.Id + " " + DirectorExplain.MissionTag(r.Type, r.TaskId), col, invZoom);
                    }
                    else
                    {
                        _graphic.AddRing(pos, markerR * 0.8f, thinW, 10, col);
                    }
                }
            }

            // 3. Active A* Routes
            if (NucleusConfig.DirectorMapRoutes.Value)
            {
                bool allRoutes = NucleusConfig.DirectorMapAllRoutes.Value;
                IReadOnlyList<BotState> bots = BotRegistry.All;
                double maxStale = RiskConfig.ReplanSeconds.Value + 10.0;
                Color activeRouteCol = new Color(0.30f, 0.96f, 0.72f, 0.90f);
                Color pausedRouteCol = new Color(0.30f, 0.96f, 0.72f, 0.30f);
                for (int i = 0; i < bots.Count; i++)
                {
                    BotState b = bots[i];
                    if (b.Aircraft == null || b.Aircraft.NetworkHQ != s.Hq) continue;
                    if (!allRoutes && b.Id != DebugOverlay.SelectedId) continue;
                    RouteState rt = b.Route;
                    if (rt == null || now - rt.PlannedAt > maxStale) continue;
                    bool hasPlan = RiskConfig.CheckpointsOn && rt.Plan.HasCurrent;
                    if (!hasPlan && (!rt.Active || rt.Points.Count < 2)) continue;

                    bool brainOverriding = b.Brain.Active && BrainModes.IsFighting(b.Brain.Mode);
                    Color routeCol = brainOverriding ? pausedRouteCol : activeRouteCol;
                    GlobalPosition bp = b.Aircraft.GlobalPosition();
                    Vector2 prev = new Vector2(bp.x * df, bp.z * df);
                    if (brainOverriding && b.Id == DebugOverlay.SelectedId)
                    {
                        Unit fought = b.Brain.Target;
                        string name = fought == null ? null : fought.definition != null ? fought.definition.unitName : fought.name;
                        PlacePauseLabel(ref usedLabels, prev, b.Brain.Mode, name, invZoom);
                    }
                    if (hasPlan)
                    {
                        RoutePlan plan = rt.Plan;
                        for (int p = plan.Next; p < plan.Count; p++)
                        {
                            Checkpoint cp = plan[p];
                            Vector2 wp = ToMap(cp.Pos, df);
                            _graphic.AddDashedLine(prev, wp, lineW, 6f * invZoom, routeCol);
                            if (cp.Kind == CheckpointKind.Launch)
                            {
                                _graphic.AddCross(wp, 4.2f * invZoom, lineW, new Color(1.0f, 0.45f, 0.20f, routeCol.a));
                            }
                            else if (cp.Kind == CheckpointKind.Egress)
                            {
                                _graphic.AddRing(wp, 3.8f * invZoom, thinW, 10, new Color(0.95f, 0.85f, 0.25f, routeCol.a));
                            }
                            else if (cp.Kind == CheckpointKind.Home)
                            {
                                _graphic.AddRing(wp, 4.2f * invZoom, lineW, 12, new Color(0.35f, 0.80f, 1.0f, routeCol.a));
                            }
                            else
                            {
                                _graphic.AddDiamond(wp, 3.0f * invZoom, routeCol);
                            }
                            prev = wp;
                        }
                    }
                    else
                    {
                        int startIdx = Mathf.Clamp(rt.Next, 0, rt.Points.Count - 1);
                        for (int p = startIdx; p < rt.Points.Count; p++)
                        {
                            Vector2 wp = ToMap(rt.Points[p], df);
                            _graphic.AddDashedLine(prev, wp, lineW, 6f * invZoom, routeCol);
                            _graphic.AddDiamond(wp, 3.0f * invZoom, routeCol);
                            prev = wp;
                        }
                    }
                }
            }

            DrawLogistics(LocalLogistics(s.Name), df, invZoom, ref usedLabels);

            for (int i = usedLabels; i < Labels.Count; i++)
            {
                if (Labels[i].gameObject.activeSelf)
                {
                    Labels[i].gameObject.SetActive(false);
                }
            }

            _graphic.Commit();
        }

        private static DebugLogisticsSnap LocalLogistics(string faction)
        {
            if (!NucleusConfig.DirectorMapLogistics.Value)
            {
                return null;
            }
            float now = Time.realtimeSinceStartup;
            if (_logistics == null || now - _logisticsAt >= LogisticsSeconds || !string.Equals(_logistics.ActiveFaction, faction, StringComparison.Ordinal))
            {
                _logistics = LogisticsSnapshot.Build(faction);
                _logisticsAt = now;
            }
            return _logistics;
        }

        /// <summary>Airbases, needs and deliveries. Drawn last, so that its labels take none from packages, requests and routes.</summary>
        private static void DrawLogistics(DebugLogisticsSnap s, float df, float invZoom, ref int usedLabels)
        {
            if (s == null || !s.On || !NucleusConfig.DirectorMapLogistics.Value)
            {
                return;
            }
            float lineW = 1.6f * invZoom;
            float thinW = 1.1f * invZoom;
            float markerR = 5.5f * invZoom;

            for (int i = 0; i < s.Ground.Count; i++)
            {
                DebugGroundRow g = s.Ground[i];
                _graphic.AddLine(new Vector2(g.PosX * df, g.PosZ * df), new Vector2(g.TargetX * df, g.TargetZ * df), thinW, LogisticsColor);
            }
            for (int i = 0; i < s.Air.Count; i++)
            {
                DebugDeliveryRow d = s.Air[i];
                if (d.Stage == DeliveryStage.Delivered || float.IsNaN(d.PosX))
                {
                    continue;
                }
                var from = new Vector2(d.PosX * df, d.PosZ * df);
                var to = new Vector2(d.TargetX * df, d.TargetZ * df);
                _graphic.AddDashedLine(from, to, thinW, 7f * invZoom, LogisticsColor);
                _graphic.AddDiamond(to, markerR * 0.8f, LogisticsColor);
                // At the aircraft: the airbase it flies to has a label of its own.
                PlaceLabel(ref usedLabels, from + new Vector2(8f * invZoom, -12f * invZoom), LogisticsMapText.Delivery(d), LogisticsColor, invZoom);
            }
            for (int i = 0; i < s.Bases.Count; i++)
            {
                DebugAirbaseRow b = s.Bases[i];
                var pos = new Vector2(b.PosX * df, b.PosZ * df);
                Color col = ColorOf(LogisticsMapText.LevelOf(b));
                _graphic.AddRing(pos, 11f * invZoom, lineW, 20, col);
                PlaceLabel(ref usedLabels, pos + new Vector2(15f * invZoom, 0f), LogisticsMapText.Airbase(b, s.Needs), col, invZoom);
            }
            for (int i = 0; i < s.Needs.Count; i++)
            {
                DebugNeedRow n = s.Needs[i];
                if (LogisticsMapText.IsAtShownBase(n, s.Bases))
                {
                    continue;
                }
                var pos = new Vector2(n.PosX * df, n.PosZ * df);
                Color col = n.Assigned ? DebugTheme.Good : DebugTheme.Warn;
                _graphic.AddDiamond(pos, markerR * 0.8f, col);
                PlaceLabel(ref usedLabels, pos + new Vector2(8f * invZoom, 8f * invZoom), LogisticsMapText.Need(n), col, invZoom);
            }
        }

        private static Color ColorOf(BaseLevel level) =>
            level == BaseLevel.Bad ? DebugTheme.Bad : level == BaseLevel.Warn ? DebugTheme.Warn : DebugTheme.Good;

        /// <summary>Why the selected bot does not fly its route (below the aircraft). Takes the last label when none is free.</summary>
        private static void PlacePauseLabel(ref int idx, Vector2 aircraft, BrainMode mode, string target, float invZoom)
        {
            string text = BrainModes.RoutePauseLabel(mode, target);
            if (text == null || Labels.Count == 0)
            {
                return;
            }
            idx = Mathf.Min(idx, Labels.Count - 1);
            PlaceLabel(ref idx, aircraft + new Vector2(-18f * invZoom, -32f * invZoom), text, DebugTheme.Warn, invZoom);
        }

        private static void PlaceLabel(ref int idx, Vector2 pos, string text, Color color, float invZoom)
        {
            if (idx >= Labels.Count)
            {
                return;
            }
            Text t = Labels[idx++];
            t.text = text;
            t.color = color;
            RectTransform rt = t.rectTransform;
            rt.anchoredPosition = pos;
            rt.localScale = new Vector3(invZoom, invZoom, 1f);
            if (!t.gameObject.activeSelf)
            {
                t.gameObject.SetActive(true);
            }
        }

        private static Vector2 ToMap(XZ p, float df) => new Vector2((float)p.X * df, (float)p.Z * df);

        /// <summary>Single-draw-call UI mesh builder for vector lines, rings, diamonds, and crosses on DynamicMap.</summary>
        private sealed class DirectorVectorGraphic : MaskableGraphic
        {
            private struct Quad
            {
                public Vector2 A, B, C, D;
                public Color32 Col;
            }

            private readonly List<Quad> _quads = new List<Quad>(256);

            public void ClearGeometry() => _quads.Clear();

            public void Commit() => SetVerticesDirty();

            public void AddLine(Vector2 a, Vector2 b, float width, Color color)
            {
                Vector2 dir = b - a;
                float len = dir.magnitude;
                if (len < 0.001f) return;
                Vector2 n = new Vector2(-dir.y, dir.x) * (width * 0.5f / len);
                Color32 c32 = color;
                _quads.Add(new Quad { A = a - n, B = a + n, C = b + n, D = b - n, Col = c32 });
            }

            public void AddDashedLine(Vector2 a, Vector2 b, float width, float dashLen, Color color)
            {
                Vector2 dir = b - a;
                float len = dir.magnitude;
                if (len < 0.001f || dashLen <= 0.1f) return;
                Vector2 step = dir / len;
                float d = 0f;
                dashLen = DashPattern.DashFor(len, dashLen);
                float stride = dashLen * DashPattern.StrideFactor;
                int guard = 0;
                while (d < len && guard++ < DashPattern.MaxDashes)
                {
                    float end = Math.Min(len, d + dashLen);
                    AddLine(a + step * d, a + step * end, width, color);
                    d += stride;
                }
            }

            public void AddRing(Vector2 center, float radius, float width, int segments, Color color)
            {
                if (radius <= 0.1f || segments < 4) return;
                float step = (Mathf.PI * 2f) / segments;
                Vector2 prev = center + new Vector2(radius, 0f);
                for (int i = 1; i <= segments; i++)
                {
                    float ang = i * step;
                    Vector2 cur = center + new Vector2(Mathf.Cos(ang) * radius, Mathf.Sin(ang) * radius);
                    AddLine(prev, cur, width, color);
                    prev = cur;
                }
            }

            public void AddDiamond(Vector2 center, float r, Color color)
            {
                Color32 c32 = color;
                _quads.Add(new Quad
                {
                    A = center + new Vector2(0f, r),
                    B = center + new Vector2(r, 0f),
                    C = center + new Vector2(0f, -r),
                    D = center + new Vector2(-r, 0f),
                    Col = c32,
                });
            }

            public void AddCross(Vector2 center, float r, float width, Color color)
            {
                AddLine(center + new Vector2(-r, -r), center + new Vector2(r, r), width, color);
                AddLine(center + new Vector2(-r, r), center + new Vector2(r, -r), width, color);
            }

            protected override void OnPopulateMesh(VertexHelper vh)
            {
                vh.Clear();
                for (int i = 0; i < _quads.Count; i++)
                {
                    Quad q = _quads[i];
                    int v = vh.currentVertCount;
                    vh.AddVert(q.A, q.Col, Vector2.zero);
                    vh.AddVert(q.B, q.Col, Vector2.zero);
                    vh.AddVert(q.C, q.Col, Vector2.zero);
                    vh.AddVert(q.D, q.Col, Vector2.zero);
                    vh.AddTriangle(v, v + 1, v + 2);
                    vh.AddTriangle(v, v + 2, v + 3);
                }
            }
        }
    }
}
