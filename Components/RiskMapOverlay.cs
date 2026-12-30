using System;
using System.Collections.Generic;
using System.Diagnostics;
using Nucleus.AI.Risk;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Net;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Net;
using Nucleus.Pure.Risk;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Nucleus.Components
{
    /// <summary>
    /// 0.20.5: renders a faction's <see cref="RiskMap"/> heatmap directly on top of Nuclear Option's M-key tactical map
    /// (<c>DynamicMap.mapImage</c>) via a child <see cref="RawImage"/>. Zoom, pan, and M open/close stay 100 % synced
    /// automatically; no work while the map is minimized or the overlay is off. The picture is made in the background of the open map:
    /// <see cref="RiskRaster"/> reads each grid cell once, then the values are scaled up smoothly and coloured, both within
    /// <see cref="MaxMsPerFrame"/> per frame. The old picture stays until the new one is complete.
    /// </summary>
    internal static class RiskMapOverlay
    {
        private const int TexSize = 512;
        private const double MaxMsPerFrame = 1.0;
        private const float MinRedrawInterval = 0.5f;

        private static GameObject _go;
        private static RawImage _image;
        private static Texture2D _tex;
        private static Color32[] _pixels;

        private static int _lastVersion = -1;
        private static int _lastBand = -1;
        private static RiskOverlayLayer _lastLayer = (RiskOverlayLayer)(-1);
        private static string _lastFaction;
        private static float _lastAlpha = -1f;
        private static float _lastRcsFactor = -1f;
        private static float _lastIrScale = -1f;
        private static float _lastDisplayFactor = -1f;
        private static float _nextAllowedRedraw;

        private static uint _lastBotId;
        private static bool _lastHideAir;
        private static bool _lastHideHazards;
        private static int _lastRemoteSeq = -1;

        // The picture in progress: cells (host only), then rows of pixels, then the texture and its place on the map together.
        private static readonly OverlayBandHold BandHold = new OverlayBandHold();
        private static readonly RiskRaster Raster = new RiskRaster();
        private static readonly Color32[] Palette = new Color32[256];
        private static readonly float[] Row = new float[TexSize];
        private static float[] _paintValues;
        private static float[] _remoteValues;
        private static int _paintW;
        private static int _paintH;
        private static int _paintRow = TexSize;
        private static double _paintMinX, _paintMaxX, _paintMinZ, _paintMaxZ;
        private static float _paintAlpha;
        private static bool _paintDetection;
        private static double _shownMinX, _shownMaxX, _shownMinZ, _shownMaxZ;
        private static bool _hasPicture;

        public static string ActiveFaction { get; private set; }
        public static int ActiveBand { get; private set; }
        public static RiskOverlayLayer ActiveLayer { get; private set; }
        public static int ActiveSurfaceRadarCount { get; private set; }
        public static int ActiveAirRadarCount { get; private set; }
        public static int ActiveAirThreatCount { get; private set; }

        public static void Tick()
        {
            long perf = Perf.Begin(Subsystem.Overlay);
            try
            {
                TickOverlay();
            }
            finally
            {
                Perf.End(Subsystem.Overlay, perf);
            }
        }

        private static void TickOverlay()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                return;
            }
            HandleHotkeys();
            if (!RiskConfig.OverlayOn || !Session.Started)
            {
                SetVisible(false);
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
            RiskMap.FactionMap fm = PickFaction(map);
            if (fm == null || fm.Grid == null)
            {
                SetVisible(false);
                return;
            }
            EnsureVisual(map);

            if (fm.Grid.ChunkCount == 0)
            {
                StopPicture();
                SetVisible(false);
                return;
            }
            SetVisible(_hasPicture);

            RiskOverlayLayer layer = RiskConfig.OverlayLayer != null ? RiskConfig.OverlayLayer.Value : RiskOverlayLayer.Combined;
            float alpha = Mathf.Clamp01(RiskConfig.OverlayAlpha.Value);
            ActiveFaction = fm.Name;
            ActiveLayer = layer;
            ActiveSurfaceRadarCount = fm.SurfaceRadarMap != null ? fm.SurfaceRadarMap.Count : 0;
            ActiveAirRadarCount = fm.AirRadars != null ? fm.AirRadars.Count : 0;
            ActiveAirThreatCount = fm.AircraftThreats;

            BotState selBot = DebugOverlay.SelectedId != 0 ? BotRegistry.FindById(DebugOverlay.SelectedId) : null;
            RiskMask mask = selBot != null && selBot.Aircraft != null && ReferenceEquals(selBot.Aircraft.NetworkHQ, fm.Hq)
                ? RiskRoutes.MaskOf(selBot) : null;
            int band = BandFor(fm, selBot, RiskConfig.OverlayFollowsBand, RiskConfig.OverlayBand.Value, BandHold);
            ActiveBand = band;
            float rcsFactor = mask != null && mask.HasStealth ? mask.RcsFactor : 1f;
            float irScale = mask != null && mask.HasIrScale ? mask.IrScale : 1f;
            float displayFactor = DisplayFactorOf(map);

            float now = Time.realtimeSinceStartup;
            uint botId = mask != null ? DebugOverlay.SelectedId : 0;
            bool hideAir = RiskConfig.OverlayHidesAircraft;
            bool hideHazards = RiskConfig.OverlayHidesHazards;
            bool userChanged = hideAir != _lastHideAir || hideHazards != _lastHideHazards
                || band != _lastBand || layer != _lastLayer || botId != _lastBotId
                || !string.Equals(fm.Name, _lastFaction, StringComparison.Ordinal)
                || Math.Abs(alpha - _lastAlpha) > 0.01f;
            // Stores and flares change these all the time: they redraw no more often than the grid does.
            bool dataChanged = fm.Grid.Version != _lastVersion
                || Math.Abs(rcsFactor - _lastRcsFactor) > 0.02f
                || Math.Abs(irScale - _lastIrScale) > 0.02f;
            bool busy = Raster.Running || _paintRow < TexSize;

            if (userChanged || (dataChanged && !busy && now >= _nextAllowedRedraw))
            {
                _nextAllowedRedraw = now + MinRedrawInterval;
                _lastVersion = fm.Grid.Version;
                _lastBand = band;
                _lastLayer = layer;
                _lastBotId = botId;
                _lastHideAir = hideAir;
                _lastHideHazards = hideHazards;
                _lastFaction = fm.Name;
                _lastAlpha = alpha;
                _lastRcsFactor = rcsFactor;
                _lastIrScale = irScale;
                _paintRow = TexSize;
                Raster.Begin(fm.Grid, band, LayerOf(layer), ViewMask(fm, mask, hideAir, hideHazards));
            }

            long deadline = Stopwatch.GetTimestamp() + (long)(MaxMsPerFrame * Stopwatch.Frequency / 1000.0);
            if (Raster.Running)
            {
                if (Raster.Step(deadline))
                {
                    StartPaint(Raster.Values, Raster.Width, Raster.Height, Raster.MinX, Raster.MaxX, Raster.MinZ, Raster.MaxZ,
                        alpha, Raster.Layer == RasterLayer.Detection);
                }
                else if (!Raster.Running)
                {
                    _lastVersion = -1; // the grid was rebuilt: draw the new one
                }
            }
            StepPaint(deadline);
            Place(displayFactor);
        }

        /// <summary>
        /// The band to draw: with <paramref name="auto"/> that of the selected bot (<see cref="RiskRoutes.ViewBandOf"/>) on the map of its own
        /// faction, else <paramref name="manual"/>.
        /// </summary>
        internal static int BandFor(RiskMap.FactionMap fm, BotState bot, bool auto, int manual, OverlayBandHold hold)
        {
            Aircraft aircraft = auto && bot != null ? bot.Aircraft : null;
            if (aircraft == null || aircraft.disabled || !ReferenceEquals(aircraft.NetworkHQ, fm.Hq))
            {
                hold.Reset();
                return Mathf.Clamp(manual, 0, RiskBands.Count - 1);
            }
            return hold.Of(aircraft.persistentID.Id, RiskRoutes.ViewBandOf(bot, aircraft), Time.timeSinceLevelLoad);
        }

        internal static RasterLayer LayerOf(RiskOverlayLayer layer)
        {
            return layer == RiskOverlayLayer.Detection ? RasterLayer.Detection
                : layer == RiskOverlayLayer.Engagement ? RasterLayer.Engagement
                : RasterLayer.Risk;
        }

        /// <summary>
        /// The mask of a picture without the enemy aircraft and / or the assumed danger around airbases and clusters. Always a new mask when
        /// something is hidden: <paramref name="botMask"/> (may be null) belongs to the bot's routing and is not changed.
        /// </summary>
        internal static RiskMask ViewMask(RiskMap.FactionMap fm, RiskMask botMask, bool hideAir, bool hideHazards)
        {
            if (!hideAir && !hideHazards)
            {
                return botMask;
            }
            var view = new RiskMask();
            if (botMask != null)
            {
                view.CopyFrom(botMask);
            }
            view.IgnoreAir |= hideAir;
            if (hideHazards)
            {
                foreach (RiskMap.AdThreat t in fm.Ad.Values)
                {
                    if (t.Synthetic || !HazardIds.IsHazard(t.Id))
                    {
                        continue;
                    }
                    for (int i = 0; i < t.Stamps.Count; i++)
                    {
                        view.Add(t.Stamps[i]);
                    }
                }
            }
            return view;
        }

        public static void Reset()
        {
            if (_go != null)
            {
                UnityEngine.Object.Destroy(_go);
                _go = null;
            }
            if (_tex != null)
            {
                UnityEngine.Object.Destroy(_tex);
                _tex = null;
            }
            StopPicture();
            BandHold.Reset();
            _hasPicture = false;
            _image = null;
            _lastVersion = -1;
            _lastRemoteSeq = -1;
            _lastBotId = 0;
            _lastBand = -1;
            _lastLayer = (RiskOverlayLayer)(-1);
            _lastFaction = null;
            _lastAlpha = -1f;
            _lastDisplayFactor = -1f;
            _nextAllowedRedraw = 0f;
            ActiveFaction = null;
            ActiveSurfaceRadarCount = 0;
            ActiveAirRadarCount = 0;
            ActiveAirThreatCount = 0;
        }

        private static void TickRemote(DynamicMap map)
        {
            DebugRiskGridSnap snap = ClientDebugState.RiskGrid;
            int expectedCells = DebugRiskGridSnap.GridSize * DebugRiskGridSnap.GridSize;
            if (!ClientDebugState.Allowed || snap == null || snap.Cells == null || snap.Cells.Length != expectedCells
                || snap.MaxX <= snap.MinX || snap.MaxZ <= snap.MinZ)
            {
                SetVisible(false);
                ActiveFaction = null;
                ActiveSurfaceRadarCount = 0;
                ActiveAirRadarCount = 0;
                ActiveAirThreatCount = 0;
                return;
            }
            EnsureVisual(map);
            SetVisible(_hasPicture);

            float alpha = Mathf.Clamp01(RiskConfig.OverlayAlpha.Value);
            float displayFactor = DisplayFactorOf(map);
            ActiveFaction = snap.ActiveFaction;
            ActiveBand = snap.Band;
            ActiveLayer = (RiskOverlayLayer)snap.Layer;
            ActiveSurfaceRadarCount = snap.SurfaceRadarCount;
            ActiveAirRadarCount = snap.AirRadarCount;
            ActiveAirThreatCount = snap.AirThreatCount;

            int seq = ClientDebugState.RiskGridSequence;
            if (seq != _lastRemoteSeq || Math.Abs(alpha - _lastAlpha) > 0.01f)
            {
                _lastRemoteSeq = seq;
                _lastAlpha = alpha;
                if (_remoteValues == null)
                {
                    _remoteValues = new float[expectedCells];
                }
                for (int i = 0; i < expectedCells; i++)
                {
                    _remoteValues[i] = snap.Cells[i] * (1f / 255f);
                }
                StartPaint(_remoteValues, DebugRiskGridSnap.GridSize, DebugRiskGridSnap.GridSize, snap.MinX, snap.MaxX, snap.MinZ, snap.MaxZ,
                    alpha, (RiskOverlayLayer)snap.Layer == RiskOverlayLayer.Detection);
            }
            StepPaint(Stopwatch.GetTimestamp() + (long)(MaxMsPerFrame * Stopwatch.Frequency / 1000.0));
            Place(displayFactor);
        }

        private static void HandleHotkeys()
        {
            if (RiskConfig.KeyOverlayToggle != null && RiskConfig.KeyOverlayToggle.Value.IsDown())
            {
                RiskConfig.OverlayEnabled.Value = !RiskConfig.OverlayEnabled.Value;
                _nextAllowedRedraw = 0f;
            }
            if (RiskConfig.KeyOverlayBand != null && RiskConfig.KeyOverlayBand.Value.IsDown())
            {
                bool auto = RiskConfig.OverlayAutoBand.Value;
                int band = RiskConfig.OverlayBand.Value;
                OverlayBandHold.Cycle(ref auto, ref band);
                RiskConfig.OverlayAutoBand.Value = auto;
                RiskConfig.OverlayBand.Value = band;
                _nextAllowedRedraw = 0f;
            }
            if (RiskConfig.KeyOverlayLayer != null && RiskConfig.KeyOverlayLayer.Value.IsDown())
            {
                RiskConfig.OverlayLayer.Value = (RiskOverlayLayer)(((int)RiskConfig.OverlayLayer.Value + 1) % 3);
                _nextAllowedRedraw = 0f;
            }
        }

        private static RiskMap.FactionMap PickFaction(DynamicMap map)
        {
            IReadOnlyList<RiskMap.FactionMap> all = RiskMap.All;
            if (all.Count == 0)
            {
                return null;
            }
            string wanted = RiskConfig.OverlayFaction != null ? RiskConfig.OverlayFaction.Value : null;
            if (!string.IsNullOrWhiteSpace(wanted))
            {
                for (int i = 0; i < all.Count; i++)
                {
                    if (string.Equals(all[i].Name, wanted.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return all[i];
                    }
                }
            }
            if (DebugOverlay.SelectedId != 0)
            {
                BotState sel = BotRegistry.FindById(DebugOverlay.SelectedId);
                if (sel != null && sel.Aircraft != null)
                {
                    RiskMap.FactionMap fm = RiskMap.MapOf(sel.Aircraft.NetworkHQ);
                    if (fm != null)
                    {
                        return fm;
                    }
                }
            }
            if (map.HQ != null)
            {
                RiskMap.FactionMap fm = RiskMap.MapOf(map.HQ);
                if (fm != null)
                {
                    return fm;
                }
            }
            return all[0];
        }

        private static void EnsureVisual(DynamicMap map)
        {
            if (_go != null && _go.transform.parent == map.mapImage.transform)
            {
                return;
            }
            Reset();
            _go = new GameObject("NucleusRiskOverlay", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            _go.transform.SetParent(map.mapImage.transform, worldPositionStays: false);
            // Place right above the terrain background image and below unit icons / grid labels.
            _go.transform.SetSiblingIndex(0);

            RectTransform rt = _go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;

            _tex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, mipChain: false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "NucleusRiskOverlayTex",
            };
            if (_pixels == null || _pixels.Length != TexSize * TexSize)
            {
                _pixels = new Color32[TexSize * TexSize];
            }

            _image = _go.GetComponent<RawImage>();
            _image.texture = _tex;
            _image.raycastTarget = false;
            _image.color = Color.white;
        }

        private static void SetVisible(bool visible)
        {
            if (_go != null && _go.activeSelf != visible)
            {
                _go.SetActive(visible);
            }
        }

        private static float DisplayFactorOf(DynamicMap map)
        {
            if (map.mapDisplayFactor > 1e-6f)
            {
                return map.mapDisplayFactor;
            }
            float mapDim = map.mapDimension > 100f ? map.mapDimension : Math.Max(MapInfo.SizeX, MapInfo.SizeZ);
            if (mapDim <= 100f)
            {
                mapDim = 81920f;
            }
            float scale = map.mapScaleMaximized > 10f ? map.mapScaleMaximized : 900f;
            return scale / mapDim;
        }

        private static void ApplyRect(double minX, double maxX, double minZ, double maxZ, float displayFactor)
        {
            if (_go == null)
            {
                return;
            }
            RectTransform rt = _go.GetComponent<RectTransform>();
            float cx = (float)(0.5 * (minX + maxX)) * displayFactor;
            float cz = (float)(0.5 * (minZ + maxZ)) * displayFactor;
            float w = (float)(maxX - minX) * displayFactor;
            float h = (float)(maxZ - minZ) * displayFactor;
            rt.anchoredPosition = new Vector2(cx, cz);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static void StopPicture()
        {
            Raster.Cancel();
            _paintRow = TexSize;
            _lastVersion = -1;
        }

        private static void StartPaint(float[] values, int w, int h, double minX, double maxX, double minZ, double maxZ, float alpha, bool detection)
        {
            _paintValues = values;
            _paintW = w;
            _paintH = h;
            _paintMinX = minX;
            _paintMaxX = maxX;
            _paintMinZ = minZ;
            _paintMaxZ = maxZ;
            _paintRow = 0;
            if (Math.Abs(alpha - _paintAlpha) > 1e-4f || detection != _paintDetection || Palette[255].a == 0)
            {
                _paintAlpha = alpha;
                _paintDetection = detection;
                BuildPalette(alpha, detection);
            }
        }

        private static void BuildPalette(float alpha, bool detection)
        {
            for (int i = 0; i < Palette.Length; i++)
            {
                // Below the visible minimum: clear, but in the colour of the edge, so filtering draws no dark rim.
                float v = i / 255f;
                bool clear = v < RiskPalette.MinVisibleRisk;
                float shown = clear ? RiskPalette.MinVisibleRisk : v;
                byte r, g, b, a;
                if (detection)
                {
                    RiskPalette.DetectionColorFor(shown, alpha, out r, out g, out b, out a);
                }
                else
                {
                    RiskPalette.ColorFor(shown, alpha, out r, out g, out b, out a);
                }
                Palette[i] = new Color32(r, g, b, clear ? (byte)0 : a);
            }
        }

        private static void StepPaint(long deadline)
        {
            if (_paintRow >= TexSize || _tex == null)
            {
                return;
            }
            while (_paintRow < TexSize)
            {
                if (Stopwatch.GetTimestamp() >= deadline)
                {
                    return;
                }
                RiskRaster.ScaleRow(_paintValues, _paintW, _paintH, TexSize, _paintRow, Row);
                int start = _paintRow * TexSize;
                for (int i = 0; i < TexSize; i++)
                {
                    float v = Row[i];
                    _pixels[start + i] = Palette[v >= 1f ? 255 : v > 0f ? (int)(v * 255f + 0.5f) : 0];
                }
                _paintRow++;
            }
            _tex.SetPixels32(_pixels);
            _tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            _shownMinX = _paintMinX;
            _shownMaxX = _paintMaxX;
            _shownMinZ = _paintMinZ;
            _shownMaxZ = _paintMaxZ;
            _lastDisplayFactor = -1f; // place the new picture
            _hasPicture = true;
            SetVisible(true);
        }

        /// <summary>Puts the shown picture where it belongs on the map.</summary>
        private static void Place(float displayFactor)
        {
            if (_hasPicture && Math.Abs(displayFactor - _lastDisplayFactor) > 1e-6f)
            {
                _lastDisplayFactor = displayFactor;
                ApplyRect(_shownMinX, _shownMaxX, _shownMinZ, _shownMaxZ, displayFactor);
            }
        }
    }
}
