using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Risk;

namespace Nucleus.AI.Risk
{
    /// <summary>
    /// Writes a faction's risk grid, threats and active routes to <c>BepInEx\Nucleus logs\logs\&lt;session&gt;\&lt;session&gt;_risk_&lt;faction&gt;_&lt;n&gt;.json</c>
    /// (ROADMAP phase 4 "grid dump"; <c>Tools/riskmap.py</c> draws it). The game thread only copies numbers; formatting and the
    /// file write run on a pool thread.
    /// </summary>
    internal static class RiskDump
    {
        private struct Cell
        {
            public int X;
            public int Z;
            public byte Band;
            public float Ad;
            public float Air;
        }

        private struct ThreatRow
        {
            public uint Id;
            public string Type;
            public double X;
            public double Z;
            public string Class;
            public float Range;
            public float[] BandRange;
        }

        private struct RouteRow
        {
            public uint Id;
            public string Label;
            public string User;
            public bool Active;
            public XZ[] Points;
            public float DirectMax;
            public float RouteMax;
        }

        public static void Write(RiskMap.FactionMap fm, int n, string reason)
        {
            string dir = TraceLog.Directory;
            if (dir == null)
            {
                return;
            }
            RiskGrid g = fm.Grid;
            var cells = new List<Cell>(g.ChunkCount * 32);
            IReadOnlyList<RiskGrid.Chunk> chunks = g.Chunks;
            for (int k = 0; k < chunks.Count; k++)
            {
                RiskGrid.Chunk c = chunks[k];
                for (int b = 0; b < RiskGrid.Bands; b++)
                {
                    for (int i = 0; i < RiskGrid.ChunkCells; i++)
                    {
                        int idx = b * RiskGrid.ChunkCells + i;
                        float ad = c.Ad[idx];
                        float air = c.Air[idx];
                        if (ad == 0f && air == 0f)
                        {
                            continue;
                        }
                        RiskGrid.CellOf(c, i, out int cx, out int cz);
                        cells.Add(new Cell { X = cx, Z = cz, Band = (byte)b, Ad = ad, Air = air });
                    }
                }
            }
            var threats = new List<ThreatRow>(fm.Ad.Count);
            foreach (RiskMap.AdThreat t in fm.Ad.Values)
            {
                if (t.Stations == null || t.Stations.Length == 0 || (t.Synthetic && threats.Count > 2000))
                {
                    continue;
                }
                AdStation best = AirDefenceTypes.Best(t.Stations);
                float[] bandRange = new float[RiskBands.Count];
                for (int s = 0; s < t.Stamps.Count; s++)
                {
                    for (int b = 0; b < RiskBands.Count; b++)
                    {
                        bandRange[b] = Math.Max(bandRange[b], t.Stamps[s].BandRange[b]);
                    }
                }
                threats.Add(new ThreatRow { Id = t.Id, Type = t.Type, X = t.X, Z = t.Z, Class = ThreatClasses.Name(best.Class), Range = best.Range, BandRange = bandRange });
            }
            var routes = new List<RouteRow>(8);
            IReadOnlyList<BotState> bots = BotRegistry.All;
            for (int i = 0; i < bots.Count; i++)
            {
                BotState bot = bots[i];
                if (bot.Aircraft == null || bot.Aircraft.NetworkHQ != fm.Hq || !bot.Route.Planned)
                {
                    continue;
                }
                RouteState r = bot.Route;
                routes.Add(new RouteRow
                {
                    Id = bot.Id,
                    Label = bot.Label,
                    User = r.User,
                    Active = r.Active,
                    Points = r.Points.ToArray(),
                    DirectMax = r.Direct.Max,
                    RouteMax = r.Route.Max,
                });
            }
            var aircraft = new List<XZ>(bots.Count);
            for (int i = 0; i < bots.Count; i++)
            {
                if (bots[i].Aircraft != null && !bots[i].DeathReported)
                {
                    GlobalPosition p = bots[i].Aircraft.GlobalPosition();
                    aircraft.Add(new XZ(p.x, p.z));
                }
            }

            string faction = fm.Name;
            bool match = Session.FileStem.Length > 0;
            string file = Path.Combine(match ? TraceLog.MatchDirectory(Session.FileStem) : dir, (match ? Session.FileStem : "nosession") + "_risk_" + Safe(faction) + "_" + n + ".json");
            double time = TraceLog.MissionTime;
            float cell = g.CellSize;
            double ox = g.OriginX;
            double oz = g.OriginZ;
            float mapX = MapInfo.SizeX;
            float mapZ = MapInfo.SizeZ;
            RiskBands bands = RiskConfig.Bands;
            string mission = Session.Mission;

            var e = TraceEvent.Of(Subsystem.RiskMap, TraceKind.RiskDump);
            e.A = faction;
            e.B = Path.GetFileName(file);
            e.I0 = cells.Count;
            e.I1 = threats.Count;
            TraceLog.Emit(ref e, null);
            ModLog.Info(Subsystem.RiskMap, "Risk dump (" + reason + "): " + faction + ", " + cells.Count + " cells, " + threats.Count + " threats -> " + file);

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var sb = new StringBuilder(64 + cells.Count * 48);
                    CultureInfo inv = CultureInfo.InvariantCulture;
                    sb.Append("{\"mission\":\"").Append(Esc(mission)).Append("\",\"faction\":\"").Append(Esc(faction))
                      .Append("\",\"reason\":\"").Append(Esc(reason)).Append("\",\"t\":").Append(time.ToString("0.0", inv))
                      .Append(",\"cell\":").Append(cell.ToString("0.###", inv))
                      .Append(",\"origin\":[").Append(ox.ToString("0.###", inv)).Append(',').Append(oz.ToString("0.###", inv)).Append(']')
                      .Append(",\"map\":[").Append(mapX.ToString("0", inv)).Append(',').Append(mapZ.ToString("0", inv)).Append(']')
                      .Append(",\"bands\":[").Append(bands.NapTop.ToString("0", inv)).Append(',').Append(bands.LowTop.ToString("0", inv)).Append(',').Append(bands.MaskTop.ToString("0", inv))
                      .Append(',').Append(bands.GeneralTop.ToString("0", inv)).Append(']')
                      .Append(",\"cells\":[");
                    for (int i = 0; i < cells.Count; i++)
                    {
                        Cell c = cells[i];
                        if (i > 0)
                        {
                            sb.Append(',');
                        }
                        sb.Append('[').Append(c.X).Append(',').Append(c.Z).Append(',').Append(c.Band).Append(',')
                          .Append(RiskGrid.Combine(c.Ad, c.Air).ToString("0.####", inv)).Append(',')
                          .Append(c.Ad.ToString("0.####", inv)).Append(',').Append(c.Air.ToString("0.####", inv)).Append(']');
                    }
                    sb.Append("],\"threats\":[");
                    for (int i = 0; i < threats.Count; i++)
                    {
                        ThreatRow t = threats[i];
                        if (i > 0)
                        {
                            sb.Append(',');
                        }
                        sb.Append("{\"id\":").Append(t.Id).Append(",\"type\":\"").Append(Esc(t.Type)).Append("\",\"class\":\"").Append(t.Class)
                          .Append("\",\"x\":").Append(t.X.ToString("0", inv)).Append(",\"z\":").Append(t.Z.ToString("0", inv))
                          .Append(",\"range\":").Append(t.Range.ToString("0", inv)).Append(",\"bandRange\":[")
                          .Append(t.BandRange[0].ToString("0", inv)).Append(',').Append(t.BandRange[1].ToString("0", inv)).Append(',')
                          .Append(t.BandRange[2].ToString("0", inv)).Append(',').Append(t.BandRange[3].ToString("0", inv)).Append("]}");
                    }
                    sb.Append("],\"routes\":[");
                    for (int i = 0; i < routes.Count; i++)
                    {
                        RouteRow r = routes[i];
                        if (i > 0)
                        {
                            sb.Append(',');
                        }
                        sb.Append("{\"id\":").Append(r.Id).Append(",\"bot\":\"").Append(Esc(r.Label)).Append("\",\"user\":\"").Append(Esc(r.User))
                          .Append("\",\"active\":").Append(r.Active ? "true" : "false")
                          .Append(",\"directMax\":").Append(r.DirectMax.ToString("0.###", inv)).Append(",\"routeMax\":").Append(r.RouteMax.ToString("0.###", inv))
                          .Append(",\"points\":[");
                        for (int k = 0; k < r.Points.Length; k++)
                        {
                            if (k > 0)
                            {
                                sb.Append(',');
                            }
                            sb.Append('[').Append(r.Points[k].X.ToString("0", inv)).Append(',').Append(r.Points[k].Z.ToString("0", inv)).Append(']');
                        }
                        sb.Append("]}");
                    }
                    sb.Append("],\"aircraft\":[");
                    for (int i = 0; i < aircraft.Count; i++)
                    {
                        if (i > 0)
                        {
                            sb.Append(',');
                        }
                        sb.Append('[').Append(aircraft[i].X.ToString("0", inv)).Append(',').Append(aircraft[i].Z.ToString("0", inv)).Append(']');
                    }
                    sb.Append("]}\n");
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllText(file, sb.ToString());
                }
                catch (Exception)
                {
                    // A failed dump never affects the game; the trace already names the file.
                }
            });
        }

        private static string Safe(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                sb.Append(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_');
            }
            return sb.ToString();
        }

        private static string Esc(string s)
        {
            return s == null ? "" : s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
