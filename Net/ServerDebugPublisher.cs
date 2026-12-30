using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Mirage;
using Nucleus.AI.Brain;
using Nucleus.AI.Director;
using Nucleus.AI.Risk;
using Nucleus.Components;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Collections;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Net;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.Net
{
    /// <summary>
    /// Server-side on-demand debug publisher for connected modded MP clients.
    /// Zero work and zero bandwidth when no client is actively subscribed.
    /// </summary>
    internal static class ServerDebugPublisher
    {
        private sealed class SubState
        {
            public DebugSubPayload Sub = new DebugSubPayload();
            public float LastHeartbeat;
            public float NextDirector;
            public float NextEconomy;
            public float NextBots;
            public float NextBotDetail;
            public float NextRiskGrid;
            public float NextSystem;
            public float NextLogistics;

            // RiskMap change detection per subscriber
            public int LastRiskVersion = -1;
            public string LastRiskFaction;
            public byte LastRiskBand = 255;
            public byte LastRiskLayer = 255;
            public uint LastRiskBotId;
            public RiskKnowledge LastRiskKnowledge = (RiskKnowledge)255;
            public readonly OverlayBandHold BandHold = new OverlayBandHold();
        }

        private const float SubTimeoutSeconds = 10f;
        private const float DirectorInterval = 0.7f;
        private const float EconomyInterval = 1.0f;
        private const float BotsInterval = 0.5f;
        private const float BotDetailInterval = 0.25f;
        private const float RiskGridInterval = 1.0f;
        private const float SystemInterval = 1.0f;
        private const float LogisticsInterval = 1.0f;

        private static readonly Dictionary<INetworkPlayer, SubState> Subs = new Dictionary<INetworkPlayer, SubState>();
        private static readonly List<INetworkPlayer> RemoveScratch = new List<INetworkPlayer>();
        private static readonly List<SortieFactory.PendingInfo> PendingScratch = new List<SortieFactory.PendingInfo>(16);
        private static readonly List<DirectorEconomy.SortieEconSnapshot> SortiesScratch = new List<DirectorEconomy.SortieEconSnapshot>(64);
        private static readonly List<DirectorEconomy.RoleEconRow> RolesScratch = new List<DirectorEconomy.RoleEconRow>(12);
        private static readonly List<DirectorEconomy.AirframeEconRow> AirframesScratch = new List<DirectorEconomy.AirframeEconRow>(16);
        private static readonly List<DirectorEconomy.EconomyEvent> EventsScratch = new List<DirectorEconomy.EconomyEvent>(128);
        private static readonly byte[] RiskCellScratch = new byte[DebugRiskGridSnap.GridSize * DebugRiskGridSnap.GridSize];

        private static bool _hooked;

        public static void EnsureHooked()
        {
            if (_hooked)
            {
                return;
            }
            _hooked = true;
            NucleusNet.ServerMessage += OnServerMessage;
        }

        public static void Reset()
        {
            Subs.Clear();
            Pictures.Clear();
            RemoveScratch.Clear();
        }

        public static void Tick()
        {
            EnsureHooked();
            if (!NetRole.IsServer || Subs.Count == 0)
            {
                return;
            }
            long perf = Perf.Begin(Subsystem.Net);
            try
            {
                Publish();
            }
            finally
            {
                Perf.End(Subsystem.Net, perf);
            }
        }

        private static void Publish()
        {
            float now = Time.unscaledTime;
            RemoveScratch.Clear();
            foreach (KeyValuePair<INetworkPlayer, SubState> kv in Subs)
            {
                INetworkPlayer player = kv.Key;
                SubState st = kv.Value;
                if (player == null || !player.IsConnected || !NucleusNet.CanClientDebug(player) || now - st.LastHeartbeat > SubTimeoutSeconds)
                {
                    RemoveScratch.Add(player);
                    continue;
                }
                PublishForPeer(player, st, now);
            }
            for (int i = 0; i < RemoveScratch.Count; i++)
            {
                Subs.Remove(RemoveScratch[i]);
            }
            StepPictures(now);
        }

        /// <summary>One risk-map picture being made or kept for the subscribers who look at the same thing.</summary>
        private sealed class Picture
        {
            public RiskMap.FactionMap Map;
            public byte Band;
            public byte Layer;
            public uint BotId;
            public DebugSubFlags Hidden;
            public readonly RiskRaster Raster = new RiskRaster();
            public bool Done;
            public float UsedAt;
        }

        private const DebugSubFlags RiskHideFlags = DebugSubFlags.RiskHideAircraft | DebugSubFlags.RiskHideHazards;
        private const double PictureMsPerFrame = 1.0;
        private const float PictureKeepSeconds = 5f;
        private static readonly List<Picture> Pictures = new List<Picture>(2);

        /// <summary>Works on the pictures asked for, one after another, within a time budget per frame.</summary>
        private static void StepPictures(float now)
        {
            long deadline = Stopwatch.GetTimestamp() + (long)(PictureMsPerFrame * Stopwatch.Frequency / 1000.0);
            for (int i = Pictures.Count - 1; i >= 0; i--)
            {
                Picture p = Pictures[i];
                if (now - p.UsedAt > PictureKeepSeconds)
                {
                    Pictures.RemoveAt(i);
                    continue;
                }
                if (p.Raster.Running && Stopwatch.GetTimestamp() < deadline)
                {
                    p.Done |= p.Raster.Step(deadline);
                }
            }
        }

        /// <summary>
        /// The finished picture for a request, or null while it is made. The subscriber's last one,
        /// <paramref name="sentVersion"/>, is made again when the grid has changed; one not sent yet serves even if the grid moved on meanwhile.
        /// </summary>
        private static Picture PictureOf(RiskMap.FactionMap fm, byte band, byte layer, uint botId, DebugSubFlags hidden, RiskMask mask,
            int sentVersion, float now)
        {
            Picture p = null;
            for (int i = 0; i < Pictures.Count; i++)
            {
                Picture c = Pictures[i];
                if (ReferenceEquals(c.Map, fm) && c.Band == band && c.Layer == layer && c.BotId == botId && c.Hidden == hidden)
                {
                    p = c;
                    break;
                }
            }
            if (p == null)
            {
                p = new Picture { Map = fm, Band = band, Layer = layer, BotId = botId, Hidden = hidden };
                Pictures.Add(p);
            }
            p.UsedAt = now;
            if (p.Raster.Running)
            {
                return null;
            }
            if (p.Done && (p.Raster.Version == fm.Grid.Version || p.Raster.Version != sentVersion))
            {
                return p;
            }
            p.Done = false;
            p.Raster.Begin(fm.Grid, band, RiskMapOverlay.LayerOf((RiskOverlayLayer)layer),
                RiskMapOverlay.ViewMask(fm, mask, (hidden & DebugSubFlags.RiskHideAircraft) != 0, (hidden & DebugSubFlags.RiskHideHazards) != 0));
            return null;
        }

        private static void OnServerMessage(INetworkPlayer player, NetKind kind, byte[] data)
        {
            if (!NetRole.IsServer || player == null)
            {
                return;
            }
            if (kind == NetKind.DebugSub)
            {
                if (!NucleusNet.CanClientDebug(player))
                {
                    Subs.Remove(player);
                    return;
                }
                if (!DebugNetCodec.TryDecodeSub(data, out DebugSubPayload sub))
                {
                    return;
                }
                if (sub.Flags == DebugSubFlags.None)
                {
                    Subs.Remove(player);
                    return;
                }
                if (!Subs.TryGetValue(player, out SubState st))
                {
                    st = new SubState();
                    Subs[player] = st;
                }
                bool factionChanged = !string.Equals(st.Sub.Faction, sub.Faction, StringComparison.OrdinalIgnoreCase);
                bool mapFactionChanged = !string.Equals(st.Sub.MapFaction, sub.MapFaction, StringComparison.OrdinalIgnoreCase);
                bool botChanged = st.Sub.SelectedBotId != sub.SelectedBotId;
                bool flagsChanged = st.Sub.Flags != sub.Flags;
                st.Sub = sub;
                st.LastHeartbeat = Time.unscaledTime;
                if (factionChanged || mapFactionChanged || flagsChanged)
                {
                    st.NextDirector = 0f;
                    st.NextEconomy = 0f;
                    st.NextLogistics = 0f;
                    st.NextSystem = 0f;
                    st.NextRiskGrid = 0f;
                    st.LastRiskVersion = -1;
                }
                if (botChanged || mapFactionChanged || flagsChanged)
                {
                    st.NextBotDetail = 0f;
                    st.NextBots = 0f;
                }
            }
            else if (kind == NetKind.DebugCmd)
            {
                if (!NucleusNet.CanClientDebug(player))
                {
                    NucleusNet.SendTo(player, DebugNetCodec.EncodeAck("Remote debug is locked by server [Net] ClientDebug."));
                    return;
                }
                if (!DebugNetCodec.TryDecodeCmd(data, out DebugCmdPayload cmd))
                {
                    return;
                }
                CommandLimiter limit = NucleusNet.CommandsOf(player);
                float now = Time.unscaledTime;
                if (limit == null)
                {
                    return;
                }
                if (!limit.TryTake(now, out float wait))
                {
                    if (limit.TakeNotice(now))
                    {
                        NucleusNet.SendTo(player, DebugNetCodec.EncodeAck("Too many debug commands: try again in "
                            + Math.Ceiling(wait).ToString("0", CultureInfo.InvariantCulture) + " s"));
                    }
                    return;
                }
                HandleCommand(player, cmd);
            }
        }

        private static void HandleCommand(INetworkPlayer player, DebugCmdPayload cmd)
        {
            string who = NucleusNet.NameOfPeer(player);
            if (cmd.Kind == DebugCmdKind.Bookmark)
            {
                BotState bot = cmd.SelectedBotId != 0 ? BotRegistry.FindById(cmd.SelectedBotId) : null;
                double now = TraceLog.MissionTime;
                int number = AuditSession.AddBookmark(bot, now, who);
                var e = TraceEvent.Of(Subsystem.Overlay, TraceKind.Bookmark);
                e.A = "remote:" + who;
                e.I0 = number;
                TraceLog.Emit(ref e, bot);
                AuditSession.RecordBookmark(number, bot, now);
                if (bot != null)
                {
                    Recorder.Dump(bot, "remote_bookmark:" + number, force: true);
                }
                ModLog.Info(Subsystem.Overlay, "Remote bookmark #" + number + " by " + who
                    + (bot != null ? " on " + bot.Label : "") + " at " + Time.timeSinceLevelLoad.ToString("0.0", CultureInfo.InvariantCulture) + " s.");
                NucleusNet.SendTo(player, DebugNetCodec.EncodeAck("Server bookmark #" + number + " saved"));
            }
            else if (cmd.Kind == DebugCmdKind.DumpRecorder)
            {
                BotState bot = cmd.SelectedBotId != 0 ? BotRegistry.FindById(cmd.SelectedBotId) : null;
                if (bot != null && Recorder.Dump(bot, "remote:" + who, force: true))
                {
                    ModLog.Info(Subsystem.Overlay, "Remote recorder dump by " + who + " for " + bot.Label + ".");
                    NucleusNet.SendTo(player, DebugNetCodec.EncodeAck("Server dumped Rec: " + bot.Label));
                }
                else
                {
                    NucleusNet.SendTo(player, DebugNetCodec.EncodeAck("Server: nothing to dump (recorder off or bot gone)"));
                }
            }
        }

        private static void PublishForPeer(INetworkPlayer player, SubState st, float now)
        {
            DebugSubFlags flags = st.Sub.Flags;

            if ((flags & (DebugSubFlags.Director | DebugSubFlags.DirectorMap)) != 0 && now >= st.NextDirector)
            {
                st.NextDirector = now + DirectorInterval;
                PublishDirector(player, st.Sub);
            }

            if ((flags & DebugSubFlags.Economy) != 0 && now >= st.NextEconomy)
            {
                st.NextEconomy = now + EconomyInterval;
                SendIfFits(player, DebugNetCodec.EncodeEconomy(BuildEconomySnap(st.Sub.Faction)));
            }

            if ((flags & (DebugSubFlags.Logistics | DebugSubFlags.LogisticsMap)) != 0 && now >= st.NextLogistics)
            {
                st.NextLogistics = now + LogisticsInterval;
                PublishLogistics(player, st.Sub);
            }

            if ((flags & (DebugSubFlags.Bots | DebugSubFlags.DirectorMap)) != 0 && now >= st.NextBots)
            {
                st.NextBots = now + BotsInterval;
                bool includeRoutes = (flags & DebugSubFlags.DirectorMap) != 0;
                SendIfFits(player, DebugNetCodec.EncodeBots(BuildBotsSnap(includeRoutes, st.Sub.MapFaction, st.Sub.SelectedBotId, st.Sub.AllRoutes)));
            }

            if ((flags & DebugSubFlags.BotDetail) != 0 && now >= st.NextBotDetail)
            {
                st.NextBotDetail = now + BotDetailInterval;
                SendIfFits(player, DebugNetCodec.EncodeBotDetail(BuildBotDetailSnap(st.Sub.SelectedBotId)));
            }

            if ((flags & DebugSubFlags.RiskMap) != 0 && now >= st.NextRiskGrid)
            {
                if (TryPublishRiskGrid(player, st, now))
                {
                    st.NextRiskGrid = now + RiskGridInterval;
                }
            }

            if ((flags & DebugSubFlags.System) != 0 && now >= st.NextSystem)
            {
                st.NextSystem = now + SystemInterval;
                SendIfFits(player, DebugNetCodec.EncodeSystem(BuildSystemSnap()));
            }
        }

        /// <summary>The tabs and the map may show different factions: one snapshot when they agree, else one for each.</summary>
        private static void PublishDirector(INetworkPlayer player, DebugSubPayload sub)
        {
            bool tab = (sub.Flags & DebugSubFlags.Director) != 0;
            bool map = (sub.Flags & DebugSubFlags.DirectorMap) != 0;
            bool shared = tab && map && ReferenceEquals(PickDirector(sub.Faction), PickDirector(sub.MapFaction));
            if (tab)
            {
                DebugDirectorSnap snap = BuildDirectorSnap(sub.Faction);
                snap.ForTab = true;
                snap.ForMap = shared;
                SendIfFits(player, DebugNetCodec.EncodeDirector(snap));
            }
            if (map && !shared)
            {
                DebugDirectorSnap snap = BuildDirectorSnap(sub.MapFaction);
                snap.ForMap = true;
                SendIfFits(player, DebugNetCodec.EncodeDirector(snap));
            }
        }

        /// <summary>As <see cref="PublishDirector"/>, for the Logistics tab and the logistics layer of the map.</summary>
        private static void PublishLogistics(INetworkPlayer player, DebugSubPayload sub)
        {
            bool tab = (sub.Flags & DebugSubFlags.Logistics) != 0;
            bool map = (sub.Flags & DebugSubFlags.LogisticsMap) != 0;
            bool shared = tab && map && ReferenceEquals(PickDirector(sub.Faction), PickDirector(sub.MapFaction));
            if (tab)
            {
                DebugLogisticsSnap snap = LogisticsSnapshot.Build(sub.Faction);
                snap.ForTab = true;
                snap.ForMap = shared;
                SendIfFits(player, DebugNetCodec.EncodeLogistics(snap));
            }
            if (map && !shared)
            {
                DebugLogisticsSnap snap = LogisticsSnapshot.Build(sub.MapFaction);
                snap.ForMap = true;
                SendIfFits(player, DebugNetCodec.EncodeLogistics(snap));
            }
        }

        private static void SendIfFits(INetworkPlayer player, byte[] payload)
        {
            if (payload != null && payload.Length <= NetCodec.MaxBytes)
            {
                NucleusNet.SendTo(player, payload);
            }
        }

        // ------------------------------------------------------------------ Snapshot Builders

        internal static FactionDirector.DirectorState PickDirector(string wanted)
        {
            IReadOnlyList<FactionDirector.DirectorState> all = FactionDirector.All;
            if (all.Count == 0)
            {
                return null;
            }
            if (!string.IsNullOrWhiteSpace(wanted))
            {
                string trimmed = wanted.Trim();
                for (int i = 0; i < all.Count; i++)
                {
                    if (string.Equals(all[i].Name, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        return all[i];
                    }
                }
            }
            return all[0];
        }

        private static DebugDirectorSnap BuildDirectorSnap(string wantedFaction)
        {
            var snap = new DebugDirectorSnap { MissionTime = Time.timeSinceLevelLoad };
            IReadOnlyList<FactionDirector.DirectorState> all = FactionDirector.All;
            for (int i = 0; i < all.Count; i++)
            {
                snap.Factions.Add(all[i].Name);
            }

            FactionDirector.DirectorState s = PickDirector(wantedFaction);
            if (s == null)
            {
                return snap;
            }

            snap.ActiveFaction = s.Name;
            snap.Ticks = s.Ticks;
            snap.LastMs = s.LastMs;
            snap.Objectives = s.Objectives;
            snap.Candidates = s.LastCandidateCount;
            snap.KnownGround = s.LastKnownGround;
            snap.EnemyAir = s.LastEnemyAir;
            snap.FriendlyPlayers = s.LastPlayers.TotalPlayers;
            snap.PlayerAwacs = s.LastPlayers.AwacsCount > 0;

            SortieFactory.PoolSnapshot pool = SortieFactory.GetSnapshot(s.Hq);
            if (pool.Valid)
            {
                snap.StockSpawnable = pool.StockSpawnable;
                snap.StockTotal = pool.StockTotal;
                snap.StockKeepPerType = pool.Reserve;
                snap.Pools.Add(new DebugPoolRow { Role = "DEF", Active = pool.InDef, Cap = pool.Caps.Defence });
                snap.Pools.Add(new DebugPoolRow { Role = "OFF", Active = pool.InOff, Cap = pool.Caps.Offence });
                snap.Pools.Add(new DebugPoolRow { Role = "FLEX", Active = pool.InFlex, Cap = pool.Caps.Flex });
                if (pool.SeparateLogisticsPool)
                {
                    snap.Pools.Add(new DebugPoolRow { Role = "LOGI", Active = pool.LogisticsActive, Cap = pool.LogisticsLimit });
                }
            }

            if (EconomyConfig.Enabled && s.Hq != null)
            {
                DirectorEconomy.WalletSnapshot eco = DirectorEconomy.Snapshot(s.Hq);
                snap.EconomyOn = true;
                snap.Treasury = eco.FactionFunds;
                snap.Posture = eco.Posture.ToString();
                snap.Net5m = eco.RollingNetPerMin;
                snap.Burn5m = eco.TotalSpentHulls + eco.TotalSpentWeapons;
                snap.Earn5m = eco.TotalIncomeDistribute + eco.TotalIncomeKills + eco.TotalIncomeRefunds;
                snap.SpendCapText = "Res " + eco.OperatingReserve.ToString("0.0", CultureInfo.InvariantCulture)
                    + "M | Owned " + eco.OwnedAvailableTotal + "+" + eco.OwnedAirborneTotal + " air";
            }

            double now = Time.timeSinceLevelLoad;
            for (int i = 0; i < s.Operations.Count; i++)
            {
                if (s.Operations[i].Active)
                {
                    snap.Operations.Add(FactionDirector.DescribeOperation(s, s.Operations[i], now));
                }
            }
            for (int i = 0; i < s.Packages.Count && i < 24; i++)
            {
                FactionDirector.Package pkg = s.Packages[i];
                var pr = new DebugPackageRow
                {
                    Id = pkg.Id,
                    Type = pkg.Request.Type,
                    TaskId = pkg.Request.TaskId ?? "",
                    TargetX = (float)pkg.Request.TargetPos.X,
                    TargetZ = (float)pkg.Request.TargetPos.Z,
                    RvX = (float)pkg.Rendezvous.X,
                    RvZ = (float)pkg.Rendezvous.Z,
                    HasRv = pkg.HasRendezvous,
                    Pushed = pkg.Pushed,
                    PushRemaining = (float)Math.Max(0.0, pkg.PushTime - now),
                    Suppressing = pkg.Suppressing,
                    WaitingForEscort = pkg.WaitingForEscort,
                    Slots = PackageSlots.Describe(pkg.Slots),
                    WaitingForSlots = pkg.WaitingForSlots,
                    RingRadius = pkg.RingRadius,
                };
                if (pkg.Request.Type == MissionType.Cap)
                {
                    float maxCapR = 0f;
                    for (int m = 0; m < pkg.Members.Count; m++)
                    {
                        if (pkg.Members[m].A != null && pkg.Members[m].A.EngageRadius > maxCapR)
                        {
                            maxCapR = pkg.Members[m].A.EngageRadius;
                        }
                    }
                    pr.RingRadius = maxCapR > 0f ? maxCapR : DirectorConfig.CapRadius.Value;
                }
                for (int m = 0; m < pkg.Members.Count; m++)
                {
                    FactionDirector.Member mem = pkg.Members[m];
                    BotState b = BotRegistry.FindById(mem.BotId);
                    float px = 0f, pz = 0f;
                    if (b != null && b.Aircraft != null)
                    {
                        GlobalPosition gp = b.Aircraft.GlobalPosition();
                        px = gp.x;
                        pz = gp.z;
                    }
                    pr.Members.Add(new DebugPackageMemberRow
                    {
                        BotId = mem.BotId,
                        Label = mem.Label ?? ("#" + mem.BotId),
                        Role = mem.Role,
                        PosX = px,
                        PosZ = pz,
                        PairText = mem.Pair != Pure.Element.PairState.Idle ? mem.Pair.ToString() : "",
                    });
                }
                snap.Packages.Add(pr);
            }

            snap.LogiSummary = LogisticsSnapshot.Summary(s.Hq);

            IReadOnlyList<MissionRequest> reqs = s.Queue.Items;
            for (int i = 0; i < reqs.Count && i < 36; i++)
            {
                MissionRequest r = reqs[i];
                snap.Requests.Add(new DebugRequestRow
                {
                    Id = r.Id,
                    Type = r.Type,
                    TaskId = r.TaskId ?? "",
                    State = r.State,
                    Priority = r.Priority,
                    Age = (float)Math.Max(0.0, now - r.CreatedAt),
                    Risk = r.LastRisk,
                    Reason = r.Reason ?? "",
                    TargetX = (float)r.TargetPos.X,
                    TargetZ = (float)r.TargetPos.Z,
                });
            }

            SortieFactory.FillPending(s.Hq, PendingScratch);
            for (int i = 0; i < PendingScratch.Count && i < 16; i++)
            {
                SortieFactory.PendingInfo p = PendingScratch[i];
                snap.PendingSorties.Add(new DebugPendingSortieRow
                {
                    Role = MissionTypes.Name(p.Role),
                    Airframe = "#" + p.AircraftId,
                    Airbase = "req #" + p.RequestId,
                    Age = p.AgeSeconds,
                });
            }

            int decCount = Math.Min(32, s.Decisions.Count);
            int decStart = s.Decisions.Count - decCount;
            for (int i = decStart; i < s.Decisions.Count; i++)
            {
                DirectorDecision d = s.Decisions[i];
                snap.Decisions.Add(new DebugDecisionRow
                {
                    Time = (float)d.Time,
                    Kind = d.Category.ToString(),
                    Summary = string.IsNullOrEmpty(d.Detail) ? (d.Title ?? "") : (d.Title + " — " + d.Detail),
                });
            }

            return snap;
        }

        private static DebugEconomySnap BuildEconomySnap(string wantedFaction)
        {
            var snap = new DebugEconomySnap
            {
                DirectorOn = DirectorConfig.On,
                EconomyOn = EconomyConfig.Enabled,
            };
            IReadOnlyList<FactionDirector.DirectorState> all = FactionDirector.All;
            for (int i = 0; i < all.Count; i++)
            {
                snap.Factions.Add(all[i].Name);
            }
            if (!DirectorConfig.On || !EconomyConfig.Enabled)
            {
                return snap;
            }
            FactionDirector.DirectorState s = PickDirector(wantedFaction);
            if (s == null || s.Hq == null)
            {
                return snap;
            }
            snap.ActiveFaction = s.Name;

            DirectorEconomy.WalletSnapshot eco = DirectorEconomy.Snapshot(s.Hq);
            snap.Treasury = eco.FactionFunds;
            snap.Balance = eco.Balance;
            snap.Posture = eco.Posture.ToString();
            snap.PostureDetail = "Ratio " + eco.EffectivePostureRatio.ToString("0.00", CultureInfo.InvariantCulture)
                + " | Thresholds x" + eco.PhaseScale.ToString("0.00", CultureInfo.InvariantCulture)
                + " | Scarcity " + eco.HullScarcity.ToString("0.00", CultureInfo.InvariantCulture)
                + " | ALR x" + eco.StrategicAlrMult.ToString("0.00", CultureInfo.InvariantCulture);
            snap.CapsSummary = "Reserve $" + eco.OperatingReserve.ToString("0.0", CultureInfo.InvariantCulture)
                + "M | Owned " + eco.OwnedAvailableTotal + " rdy / " + eco.OwnedAirborneTotal + " air | Blocks " + eco.UnfundedBlocks;
            snap.Net5m = eco.RollingNetPerMin;
            snap.Earn5m = eco.TotalIncomeDistribute + eco.TotalIncomeKills + eco.TotalIncomeRefunds;
            snap.Burn5m = eco.TotalSpentHulls + eco.TotalSpentWeapons;
            snap.TotalEarned = snap.Earn5m;
            snap.TotalSpent = snap.Burn5m;
            snap.SortieKillsRev = eco.IncomeKillsFromSorties;
            snap.SurfaceKillsRev = eco.IncomeKillsFromSurface;

            if (eco.LastDecision.Valid)
            {
                DirectorEconomy.LastDecisionSnapshot ld = eco.LastDecision;
                snap.LastAudit = (ld.Blocked ? "BLOCKED " : "OK ") + ld.UnitName + " (" + ld.Role + ") hull $"
                    + ld.HullCost.ToString("0.0", CultureInfo.InvariantCulture) + "M + wpn $"
                    + ld.WeaponCost.ToString("0.0", CultureInfo.InvariantCulture) + "M [" + ld.SourceTag + "]";
            }

            DirectorEconomy.CopySorties(s.Hq, SortiesScratch);
            int sc = Math.Min(48, SortiesScratch.Count);
            for (int i = 0; i < sc; i++)
            {
                DirectorEconomy.SortieEconSnapshot r = SortiesScratch[i];
                snap.Sorties.Add(new DebugSortieEconRow
                {
                    BotId = r.IsPlayer ? 0 : r.UnitId, // 0 = no bot to select
                    Label = r.UnitName + " #" + r.UnitId,
                    Role = r.IsPlayer ? "player" : r.NeverAssigned ? "unassigned" : MissionTypes.Name(r.Role),
                    Active = r.Outcome == SortieEconOutcome.Active,
                    IsNewHull = r.Source == SortieHullSource.Bought,
                    IsSupport = r.IsSupport,
                    Cost = r.OperatingCost,
                    Revenue = r.TotalRevenue,
                    Net = r.NetProfit,
                    Duration = r.DurationSec,
                    Kills = r.TotalKills,
                });
            }

            DirectorEconomy.CopyRoleRollups(s.Hq, RolesScratch);
            for (int i = 0; i < RolesScratch.Count; i++)
            {
                DirectorEconomy.RoleEconRow r = RolesScratch[i];
                snap.Roles.Add(new DebugRoleEconRow
                {
                    Role = r.IsPlayer ? "player" : r.NeverAssigned ? "unassigned" : r.IsSupport && r.Role == MissionType.None ? "transport" : MissionTypes.Name(r.Role),
                    Count = r.ActiveCount + r.CompletedCount,
                    Cost = r.OperatingCost,
                    Revenue = r.TotalRevenue,
                    Net = r.NetProfit,
                    AvgDuration = r.AvgDurationSec,
                });
            }

            DirectorEconomy.CopyAirframeStats(s.Hq, AirframesScratch);
            for (int i = 0; i < AirframesScratch.Count && i < 20; i++)
            {
                DirectorEconomy.AirframeEconRow r = AirframesScratch[i];
                float cost = r.LostHullValue + r.SpentWeapons - r.Refunds;
                snap.Airframes.Add(new DebugAirframeEconRow
                {
                    Airframe = r.Name ?? "?",
                    Count = r.FreeSorties + r.ReuseSorties + r.BoughtSorties,
                    Cost = cost,
                    Revenue = r.KillRevenue,
                    Net = r.KillRevenue - cost,
                    AvgDuration = r.AvgDurationSec,
                });
            }

            DirectorEconomy.CopyEvents(s.Hq, EventsScratch);
            int ec = Math.Min(80, EventsScratch.Count);
            for (int i = 0; i < ec; i++)
            {
                DirectorEconomy.EconomyEvent ev = EventsScratch[i];
                snap.Ledger.Add(new DebugEconEventRow
                {
                    Time = ev.Time,
                    Category = ev.Kind.ToString(),
                    Amount = ev.Delta,
                    Detail = ev.Summary ?? ev.Badge ?? "",
                });
            }

            return snap;
        }

        private static DebugBotsSnap BuildBotsSnap(bool includeRoutes, string activeFaction, uint selectedBotId, bool allRoutes)
        {
            var snap = new DebugBotsSnap();
            IReadOnlyList<BotState> all = BotRegistry.All;
            double now = Time.timeSinceLevelLoad;
            double maxStale = RiskConfig.ReplanSeconds.Value + 10.0;

            for (int i = 0; i < all.Count; i++)
            {
                BotState b = all[i];
                if (b.DeathReported || b.Aircraft == null || b.Aircraft.disabled)
                {
                    continue;
                }
                Aircraft a = b.Aircraft;
                Assignment asgn = b.Assignment;
                string orderTag = asgn != null ? MissionTypes.Name(asgn.Role).ToUpperInvariant() + " #" + asgn.PackageId : (b.Brain.ShouldRtb ? "RTB" : "-");
                Unit tgt = b.Brain.Active ? b.Brain.Target : null;
                string tgtLabel = tgt != null ? (tgt.definition != null ? tgt.definition.unitName : tgt.name) : "-";

                snap.Rows.Add(new DebugBotRow
                {
                    Id = b.Id,
                    Label = b.Label ?? ("#" + b.Id),
                    Faction = b.Faction ?? "",
                    SubClass = b.SubClass,
                    IsHosted = b.IsHosted,
                    OrderTag = orderTag,
                    OrderRole = asgn != null ? asgn.Role : MissionType.None,
                    PackageId = asgn != null ? asgn.PackageId : 0,
                    BrainMode = b.Brain.Active ? b.Brain.Mode : BrainMode.Delegate,
                    StateLabel = b.ModeLabel,
                    TargetLabel = tgtLabel,
                    Speed = a.speed,
                    Alt = a.GlobalPosition().y,
                    Fuel = a.GetFuelLevel(),
                    ShouldRtb = b.Brain.ShouldRtb,
                    RtbTag = b.Brain.Damage.Rtb ? "DMG" : b.Brain.Fuel.Rtb ? "FUEL" : b.Brain.WinchesterRtb ? "WINCH" : b.Brain.FlaresRtb ? "FLARE" : "",
                });

                if (includeRoutes && b.Route != null && b.Route.Active && b.Route.Points.Count >= 2 && now - b.Route.PlannedAt <= maxStale)
                {
                    bool match = allRoutes
                        ? (string.IsNullOrWhiteSpace(activeFaction) || string.Equals(b.Faction, activeFaction, StringComparison.OrdinalIgnoreCase))
                        : (b.Id == selectedBotId);
                    if (match && snap.Routes.Count < 24)
                    {
                        GlobalPosition gp = a.GlobalPosition();
                        var rt = new DebugRouteSnap
                        {
                            BotId = b.Id,
                            Faction = b.Faction ?? "",
                            BrainOverriding = b.Brain.Active && BrainModes.IsFighting(b.Brain.Mode),
                            PosX = gp.x,
                            PosZ = gp.z,
                        };
                        int startIdx = Mathf.Clamp(b.Route.Next, 0, b.Route.Points.Count - 1);
                        for (int p = startIdx; p < b.Route.Points.Count && rt.PointXs.Count < 32; p++)
                        {
                            rt.PointXs.Add((float)b.Route.Points[p].X);
                            rt.PointZs.Add((float)b.Route.Points[p].Z);
                        }
                        snap.Routes.Add(rt);
                    }
                }
            }
            return snap;
        }

        private static DebugBotDetailSnap BuildBotDetailSnap(uint botId)
        {
            BotState bot = botId != 0 ? BotRegistry.FindById(botId) : (BotRegistry.Count > 0 ? BotRegistry.All[0] : null);
            if (bot == null || bot.Aircraft == null)
            {
                return new DebugBotDetailSnap { Id = 0 };
            }
            Aircraft a = bot.Aircraft;
            GlobalPosition gp = a.GlobalPosition();
            byte flareSt = AI.Tactics.PilotProfile.Loadout(bot).FlareStation;
            PowerSupply power = a.GetPowerSupply();
            DatalinkSight sight = AI.Sensors.EnemyDatalink.Of(a, out float sightAge);
            float gReserve = Components.DebugUI.BotInspectorTab.GlocReserve(bot, out float glocOutLeft);
            var snap = new DebugBotDetailSnap
            {
                Id = bot.Id,
                Label = bot.Label ?? ("#" + bot.Id),
                Faction = bot.Faction ?? "",
                SubClass = bot.SubClass,
                Skill = bot.Tactics.Skill,
                IsHosted = bot.IsHosted,
                RecorderCount = bot.Recorder.Count,
                ShouldRtb = bot.Brain.ShouldRtb,
                DamageRtb = bot.Brain.Damage.Rtb,
                BrainMode = bot.Brain.Active ? bot.Brain.Mode : BrainMode.Delegate,
                Speed = a.speed,
                Alt = gp.y,
                RadarAlt = a.radarAlt,
                Fuel = a.GetFuelLevel(),
                Damage = a.partDamageTracker != null ? a.partDamageTracker.GetDetachedRatio() : 0f,
                Throttle = a.GetInputs() != null ? a.GetInputs().throttle : 0f,
                FlightAssist = a.flightAssist,
                HasRadar = a.radar != null,
                RadarOn = a.radar != null && a.radar.activated,
                EnemySight = sight,
                EnemySightAge = sightAge,
                OriginalRole = bot.OriginalRole,
                OriginalRequestId = bot.OriginalRequestId,
                Flares = AI.Vanilla.CountermeasureAccess.Ammo(a.countermeasureManager, flareSt),
                FlaresMax = AI.Vanilla.CountermeasureAccess.MaxAmmo(a.countermeasureManager, flareSt),
                Charge = power != null ? power.GetCharge() : float.NaN,
                ChargeKj = power != null ? power.GetChargeKJ() : float.NaN,
                GReserve = gReserve,
                GlocOutLeft = glocOutLeft,
                GForce = bot.Pilot != null ? bot.Pilot.gForce : 0f,
            };

            Assignment asgn = bot.Assignment;
            if (asgn != null)
            {
                snap.HasAssignment = true;
                snap.OrderRole = asgn.Role;
                snap.OrderTaskId = asgn.Phase.ToString();
                snap.PackageId = asgn.PackageId;
                double dist = Math.Sqrt(Math.Pow(asgn.Anchor.X - gp.x, 2) + Math.Pow(asgn.Anchor.Z - gp.z, 2));
                snap.OrderSummary = MissionTypes.Name(asgn.Role).ToUpperInvariant() + " [" + asgn.Phase + "]"
                    + " | PKG#" + asgn.PackageId
                    + " | Dist " + (dist * 0.001).ToString("0.0", CultureInfo.InvariantCulture) + " km"
                    + " | Radius " + (asgn.EngageRadius * 0.001f).ToString("0.0", CultureInfo.InvariantCulture) + " km";
            }
            else
            {
                snap.OrderSummary = bot.Brain.ShouldRtb
                    ? (bot.Brain.Damage.Rtb ? "RTB (Damaged)" : bot.Brain.Fuel.Rtb ? "RTB (Bingo Fuel)" : bot.Brain.WinchesterRtb ? "RTB (Winchester)" : "RTB (Low Flares)")
                    : "Unassigned (Free / Patrol)";
            }

            if (EconomyConfig.Enabled && a.NetworkHQ != null && DirectorEconomy.TryGetSortie(a.NetworkHQ, bot.Id, out DirectorEconomy.SortieEconSnapshot se))
            {
                snap.HasEconomy = true;
                snap.EconSummary = se.Source + " | Cost $" + se.OperatingCost.ToString("0.0", CultureInfo.InvariantCulture)
                    + "M | Rev $" + se.TotalRevenue.ToString("0.0", CultureInfo.InvariantCulture)
                    + "M | Net $" + se.NetProfit.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture)
                    + "M | Kills " + se.TotalKills;
            }

            if (bot.Element != null && bot.Element.Element != null)
            {
                snap.ElementSummary = "Pair #" + bot.Element.Element.Id + " (" + (bot.Element.Slot == 0 ? "LEAD" : "WING") + ") " + bot.Element.Element.State;
            }
            else
            {
                snap.ElementSummary = "Solo";
            }

            if (bot.Route != null && bot.Route.Active)
            {
                float alr = RiskRoutes.AlrOf(bot);
                snap.RouteSummary = "A* " + bot.Route.Next + "/" + bot.Route.Points.Count
                    + " | Band " + RiskBands.Name(bot.Route.Band)
                    + " | ALR " + DirectorExplain.Pct(alr);
            }
            else
            {
                snap.RouteSummary = "Direct / No active A* route";
            }

            snap.BrainSummary = "Mode: " + BrainModes.Name(snap.BrainMode)
                + (bot.Brain.Active ? " (" + (string.IsNullOrEmpty(bot.Brain.Reason) ? "active" : bot.Brain.Reason) + ")" : " (delegated)")
                + (bot.IsCombatHelo ? " | Helo: " + bot.HeloMode : "");
            snap.AuxSummary = (bot.Tactics.JamOn ? "ECM ON | " : "") + (snap.RadarOn ? "RADAR ON" : "RADAR OFF");

            Unit tgt = bot.Brain.Active ? bot.Brain.Target : null;
            if (tgt != null)
            {
                float tdist = Vector3.Distance(a.transform.position, tgt.transform.position);
                snap.TargetSummary = (tgt.definition != null ? tgt.definition.unitName : tgt.name)
                    + " @ " + (tdist * 0.001f).ToString("0.0", CultureInfo.InvariantCulture) + " km";
            }
            else
            {
                snap.TargetSummary = "None";
            }

            LogisticsSnapshot.FillBot(bot, snap);

            if (bot.Tactics.Threats != null && bot.Tactics.Threats.Count > 0)
            {
                for (int i = 0; i < bot.Tactics.Threats.Count && i < 6; i++)
                {
                    AI.Tactics.MissileThreat th = bot.Tactics.Threats[i];
                    string act = th.Defending ? (th.LastDitch ? "LAST-DITCH" : th.Radar ? Pure.Tactics.DefencePlanner.Name(th.Maneuver) : "FLARES") : "tracked";
                    snap.Threats.Add(th.Seeker + " #" + th.Id + " -> " + act);
                }
            }

            int maxEv = Mathf.Clamp(NucleusConfig.OverlayRecentEvents.Value, 0, 20);
            int evCount = Math.Min(maxEv, bot.Recent.Count);
            int evStart = bot.Recent.Count - evCount;
            for (int i = evStart; i < bot.Recent.Count; i++)
            {
                snap.RecentEvents.Add(TraceText.Short(in bot.Recent[i]));
            }

            return snap;
        }

        /// <summary>Sends the risk map when it changed. False = its picture is still being made: ask again next frame.</summary>
        private static bool TryPublishRiskGrid(INetworkPlayer player, SubState st, float now)
        {
            IReadOnlyList<RiskMap.FactionMap> all = RiskMap.All;
            if (all.Count == 0)
            {
                return true;
            }
            RiskMap.FactionMap fm = null;
            string wanted = st.Sub.MapFaction;
            if (!string.IsNullOrWhiteSpace(wanted))
            {
                for (int i = 0; i < all.Count; i++)
                {
                    if (string.Equals(all[i].Name, wanted.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        fm = all[i];
                        break;
                    }
                }
            }
            if (fm == null && st.Sub.SelectedBotId != 0)
            {
                BotState sel = BotRegistry.FindById(st.Sub.SelectedBotId);
                if (sel != null && sel.Aircraft != null)
                {
                    fm = RiskMap.MapOf(sel.Aircraft.NetworkHQ);
                }
            }
            if (fm == null)
            {
                fm = all[0];
            }
            if (fm == null)
            {
                return true;
            }

            BotState selBot = st.Sub.SelectedBotId != 0 ? BotRegistry.FindById(st.Sub.SelectedBotId) : null;
            byte band = (byte)RiskMapOverlay.BandFor(fm, selBot, (st.Sub.Flags & DebugSubFlags.RiskAutoBand) != 0, st.Sub.RiskBand, st.BandHold);
            byte layerByte = (byte)Mathf.Clamp(st.Sub.RiskLayer, 0, 2);
            RiskKnowledge know = RiskConfig.Knowledge.Value;

            int version = fm.Grid != null ? fm.Grid.Version : 0;
            bool sameView = string.Equals(fm.Name, st.LastRiskFaction, StringComparison.Ordinal)
                && band == st.LastRiskBand
                && layerByte == st.LastRiskLayer
                && st.Sub.SelectedBotId == st.LastRiskBotId
                && know == st.LastRiskKnowledge;
            if (sameView && version == st.LastRiskVersion)
            {
                return true; // unchanged
            }

            if (fm.Grid == null || fm.Grid.ChunkCount == 0)
            {
                st.LastRiskVersion = version;
                st.LastRiskFaction = fm.Name;
                st.LastRiskBand = band;
                st.LastRiskLayer = layerByte;
                st.LastRiskBotId = st.Sub.SelectedBotId;
                st.LastRiskKnowledge = know;
                // An empty map: a snapshot without cells, so the client hides the map it drew before.
                var empty = new DebugRiskGridSnap
                {
                    ActiveFaction = fm.Name,
                    Band = band,
                    Layer = layerByte,
                    ServerKnowledge = (byte)know,
                    Version = version,
                };
                for (int i = 0; i < all.Count; i++)
                {
                    empty.Factions.Add(all[i].Name);
                }
                SendIfFits(player, DebugNetCodec.EncodeRiskGrid(empty));
                return true;
            }

            RiskMask mask = selBot != null && selBot.Aircraft != null && ReferenceEquals(selBot.Aircraft.NetworkHQ, fm.Hq)
                ? RiskRoutes.MaskOf(selBot) : null;
            Picture picture = PictureOf(fm, band, layerByte, mask != null ? st.Sub.SelectedBotId : 0, st.Sub.Flags & RiskHideFlags, mask,
                sameView ? st.LastRiskVersion : -1, now);
            if (picture == null)
            {
                return false;
            }
            version = picture.Raster.Version;
            st.LastRiskVersion = version;
            st.LastRiskFaction = fm.Name;
            st.LastRiskBand = band;
            st.LastRiskLayer = layerByte;
            st.LastRiskBotId = st.Sub.SelectedBotId;
            st.LastRiskKnowledge = know;

            RiskRaster raster = picture.Raster;
            const int N = DebugRiskGridSnap.GridSize;
            for (int py = 0; py < N; py++)
            {
                for (int px = 0; px < N; px++)
                {
                    float val = raster.Nearest((px + 0.5) / N, (py + 0.5) / N);
                    RiskCellScratch[py * N + px] = (byte)(Mathf.Clamp01(val) * 255f + 0.5f);
                }
            }

            var snap = new DebugRiskGridSnap
            {
                ActiveFaction = fm.Name,
                Band = band,
                Layer = layerByte,
                ServerKnowledge = (byte)know,
                SurfaceRadarCount = fm.SurfaceRadarMap != null ? fm.SurfaceRadarMap.Count : 0,
                AirRadarCount = fm.AirRadars != null ? fm.AirRadars.Count : 0,
                AirThreatCount = fm.AircraftThreats,
                MinX = (float)raster.MinX,
                MaxX = (float)raster.MaxX,
                MinZ = (float)raster.MinZ,
                MaxZ = (float)raster.MaxZ,
                Version = version,
                Cells = RiskCellScratch,
            };
            for (int i = 0; i < all.Count; i++)
            {
                snap.Factions.Add(all[i].Name);
            }

            SendIfFits(player, DebugNetCodec.EncodeRiskGrid(snap));
            return true;
        }

        private static DebugSystemSnap BuildSystemSnap()
        {
            int hosted = 0;
            for (int i = 0; i < BotRegistry.All.Count; i++)
            {
                if (BotRegistry.All[i].IsHosted) hosted++;
            }
            TraceWriter writer = TraceLog.Writer;
            var snap = new DebugSystemSnap
            {
                Mission = Session.Started ? Session.Mission : "-",
                MapDesc = MapInfo.Describe(),
                BotCount = BotRegistry.Count,
                HostedCount = hosted,
                NetRole = Net.NetRole.Describe(),
                PeerCount = NucleusNet.PeerCount,
                PatchGuardErrors = PatchGuard.ErrorCount,
                TraceEnabled = NucleusConfig.TraceEnabled.Value,
                TraceWritten = writer != null ? writer.Written : 0,
                TraceDropped = writer != null ? writer.Dropped : 0,
                TraceLastError = writer != null ? (writer.LastError ?? "") : "",
                ClientDebugMode = NetConfig.ClientDebug != null ? NetConfig.ClientDebug.Value.ToString() : "Off",
                BudgetMs = Math.Max(0.1f, NucleusConfig.BudgetMsPerFrame.Value),
            };
            for (int i = 0; i < Subsystems.Count; i++)
            {
                float max = Perf.LastMaxMs[i];
                if (max <= 0f) continue;
                snap.Perf.Add(new DebugPerfRow
                {
                    Name = Subsystems.Names[i],
                    AvgMs = Perf.LastAvgMs[i],
                    MaxMs = max,
                });
            }
            snap.BookmarkCount = AuditSession.BookmarkList.Rows.Count;
            AuditSession.BookmarkList.CopyLatest(snap.Bookmarks);
            return snap;
        }
    }
}
