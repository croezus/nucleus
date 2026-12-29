using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Logistics;

namespace Nucleus.Pure.Net
{
    /// <summary>
    /// Pure binary codec for client-debug network messages (Protocol 5+).
    /// Large snapshots use Deflate compression inside the standard NUCL frame so Mirage payloads stay compact (typically 1–5 KB).
    /// </summary>
    public static class DebugNetCodec
    {
        private const int MaxUncompressedBytes = 256 * 1024;

        // ------------------------------------------------------------------ Client -> Server

        public static byte[] EncodeSub(DebugSubPayload p)
        {
            return NetCodec.Build(NetKind.DebugSub, w =>
            {
                w.Write((ushort)p.Flags);
                w.Write(p.Faction ?? "");
                w.Write(p.MapFaction ?? "");
                w.Write(p.SelectedBotId);
                w.Write(p.RiskBand);
                w.Write(p.RiskLayer);
                w.Write(p.AllRoutes);
            });
        }

        public static bool TryDecodeSub(byte[] data, out DebugSubPayload p)
        {
            p = null;
            if (!NetCodec.TryHeader(data, out NetKind kind, out _, out int offset) || kind != NetKind.DebugSub)
            {
                return false;
            }
            try
            {
                using (BinaryReader r = NetCodec.Reader(data, offset))
                {
                    p = new DebugSubPayload
                    {
                        Flags = (DebugSubFlags)r.ReadUInt16(),
                        Faction = r.ReadString(),
                        MapFaction = r.ReadString(),
                        SelectedBotId = r.ReadUInt32(),
                        RiskBand = r.ReadByte(),
                        RiskLayer = r.ReadByte(),
                        AllRoutes = r.ReadBoolean(),
                    };
                }
                return true;
            }
            catch (Exception)
            {
                p = null;
                return false;
            }
        }

        public static byte[] EncodeCmd(DebugCmdPayload p)
        {
            return NetCodec.Build(NetKind.DebugCmd, w =>
            {
                w.Write((byte)p.Kind);
                w.Write(p.SelectedBotId);
            });
        }

        public static bool TryDecodeCmd(byte[] data, out DebugCmdPayload p)
        {
            p = null;
            if (!NetCodec.TryHeader(data, out NetKind kind, out _, out int offset) || kind != NetKind.DebugCmd)
            {
                return false;
            }
            try
            {
                using (BinaryReader r = NetCodec.Reader(data, offset))
                {
                    p = new DebugCmdPayload
                    {
                        Kind = (DebugCmdKind)r.ReadByte(),
                        SelectedBotId = r.ReadUInt32(),
                    };
                }
                return true;
            }
            catch (Exception)
            {
                p = null;
                return false;
            }
        }

        public static byte[] EncodeAck(string message)
        {
            return NetCodec.Build(NetKind.DebugAck, w => w.Write(message ?? ""));
        }

        public static bool TryDecodeAck(byte[] data, out DebugAckPayload p)
        {
            p = null;
            if (!NetCodec.TryHeader(data, out NetKind kind, out _, out int offset) || kind != NetKind.DebugAck)
            {
                return false;
            }
            try
            {
                using (BinaryReader r = NetCodec.Reader(data, offset))
                {
                    p = new DebugAckPayload { Message = r.ReadString() };
                }
                return true;
            }
            catch (Exception)
            {
                p = null;
                return false;
            }
        }

        // ------------------------------------------------------------------ Director

        public static byte[] EncodeDirector(DebugDirectorSnap s)
        {
            return BuildCompressed(NetKind.DebugDirector, w =>
            {
                w.Write(s.ForTab);
                w.Write(s.ForMap);
                w.Write(s.ActiveFaction ?? "");
                WriteStringList(w, s.Factions);
                w.Write(s.MissionTime);
                w.Write(s.Ticks);
                w.Write(s.LastMs);
                w.Write(s.Objectives);
                w.Write(s.Candidates);
                w.Write(s.KnownGround);
                w.Write(s.EnemyAir);
                w.Write(s.FriendlyPlayers);
                w.Write(s.PlayerAwacs);
                w.Write(s.StockSpawnable);
                w.Write(s.StockTotal);
                w.Write(s.StockKeepPerType);

                w.Write(s.EconomyOn);
                w.Write(s.Treasury);
                w.Write(s.Posture ?? "");
                w.Write(s.Net5m);
                w.Write(s.Burn5m);
                w.Write(s.Earn5m);
                w.Write(s.SpendCapText ?? "");

                w.Write((ushort)s.Pools.Count);
                for (int i = 0; i < s.Pools.Count; i++)
                {
                    DebugPoolRow r = s.Pools[i];
                    w.Write(r.Role ?? "");
                    w.Write(r.Active);
                    w.Write(r.Cap);
                    w.Write(r.Demand);
                }

                WriteStringList(w, s.Operations);
                w.Write((ushort)s.Packages.Count);
                for (int i = 0; i < s.Packages.Count; i++)
                {
                    DebugPackageRow p = s.Packages[i];
                    w.Write(p.Id);
                    w.Write((byte)p.Type);
                    w.Write(p.TaskId ?? "");
                    w.Write(p.TargetX);
                    w.Write(p.TargetZ);
                    w.Write(p.RvX);
                    w.Write(p.RvZ);
                    w.Write(p.HasRv);
                    w.Write(p.Pushed);
                    w.Write(p.PushRemaining);
                    w.Write(p.Suppressing);
                    w.Write(p.WaitingForEscort);
                    w.Write(p.Slots ?? "");
                    w.Write(p.WaitingForSlots);
                    w.Write(p.RingRadius);
                    w.Write((byte)Math.Min(255, p.Members.Count));
                    int mc = Math.Min(255, p.Members.Count);
                    for (int m = 0; m < mc; m++)
                    {
                        DebugPackageMemberRow mem = p.Members[m];
                        w.Write(mem.BotId);
                        w.Write(mem.Label ?? "");
                        w.Write((byte)mem.Role);
                        w.Write(mem.PosX);
                        w.Write(mem.PosZ);
                        w.Write(mem.PairText ?? "");
                    }
                }

                w.Write(s.LogiSummary ?? "");

                w.Write((ushort)s.Requests.Count);
                for (int i = 0; i < s.Requests.Count; i++)
                {
                    DebugRequestRow rq = s.Requests[i];
                    w.Write(rq.Id);
                    w.Write((byte)rq.Type);
                    w.Write(rq.TaskId ?? "");
                    w.Write((byte)rq.State);
                    w.Write(rq.Priority);
                    w.Write(rq.Age);
                    w.Write(rq.Risk);
                    w.Write(rq.Reason ?? "");
                    w.Write(rq.TargetX);
                    w.Write(rq.TargetZ);
                }

                w.Write((ushort)s.PendingSorties.Count);
                for (int i = 0; i < s.PendingSorties.Count; i++)
                {
                    DebugPendingSortieRow ps = s.PendingSorties[i];
                    w.Write(ps.Role ?? "");
                    w.Write(ps.Airframe ?? "");
                    w.Write(ps.Airbase ?? "");
                    w.Write(ps.Age);
                }

                w.Write((ushort)s.Decisions.Count);
                for (int i = 0; i < s.Decisions.Count; i++)
                {
                    DebugDecisionRow d = s.Decisions[i];
                    w.Write(d.Time);
                    w.Write(d.Kind ?? "");
                    w.Write(d.Summary ?? "");
                }
            });
        }

        public static bool TryDecodeDirector(byte[] data, out DebugDirectorSnap s)
        {
            s = null;
            return TryReadCompressed(data, NetKind.DebugDirector, out DebugDirectorSnap res, r =>
            {
                var snap = new DebugDirectorSnap
                {
                    ForTab = r.ReadBoolean(),
                    ForMap = r.ReadBoolean(),
                    ActiveFaction = r.ReadString(),
                    Factions = ReadStringList(r),
                    MissionTime = r.ReadSingle(),
                    Ticks = r.ReadInt32(),
                    LastMs = r.ReadSingle(),
                    Objectives = r.ReadInt32(),
                    Candidates = r.ReadInt32(),
                    KnownGround = r.ReadInt32(),
                    EnemyAir = r.ReadInt32(),
                    FriendlyPlayers = r.ReadInt32(),
                    PlayerAwacs = r.ReadBoolean(),
                    StockSpawnable = r.ReadInt32(),
                    StockTotal = r.ReadInt32(),
                    StockKeepPerType = r.ReadInt32(),
                    EconomyOn = r.ReadBoolean(),
                    Treasury = r.ReadSingle(),
                    Posture = r.ReadString(),
                    Net5m = r.ReadSingle(),
                    Burn5m = r.ReadSingle(),
                    Earn5m = r.ReadSingle(),
                    SpendCapText = r.ReadString(),
                };

                int pools = r.ReadUInt16();
                for (int i = 0; i < pools; i++)
                {
                    snap.Pools.Add(new DebugPoolRow
                    {
                        Role = r.ReadString(),
                        Active = r.ReadSingle(),
                        Cap = r.ReadSingle(),
                        Demand = r.ReadInt32(),
                    });
                }

                snap.Operations = ReadStringList(r);
                int pkgs = r.ReadUInt16();
                for (int i = 0; i < pkgs; i++)
                {
                    var p = new DebugPackageRow
                    {
                        Id = r.ReadInt32(),
                        Type = (MissionType)r.ReadByte(),
                        TaskId = r.ReadString(),
                        TargetX = r.ReadSingle(),
                        TargetZ = r.ReadSingle(),
                        RvX = r.ReadSingle(),
                        RvZ = r.ReadSingle(),
                        HasRv = r.ReadBoolean(),
                        Pushed = r.ReadBoolean(),
                        PushRemaining = r.ReadSingle(),
                        Suppressing = r.ReadBoolean(),
                        WaitingForEscort = r.ReadBoolean(),
                        Slots = r.ReadString(),
                        WaitingForSlots = r.ReadBoolean(),
                        RingRadius = r.ReadSingle(),
                    };
                    int mc = r.ReadByte();
                    for (int m = 0; m < mc; m++)
                    {
                        p.Members.Add(new DebugPackageMemberRow
                        {
                            BotId = r.ReadUInt32(),
                            Label = r.ReadString(),
                            Role = (MissionType)r.ReadByte(),
                            PosX = r.ReadSingle(),
                            PosZ = r.ReadSingle(),
                            PairText = r.ReadString(),
                        });
                    }
                    snap.Packages.Add(p);
                }

                snap.LogiSummary = r.ReadString();

                int reqs = r.ReadUInt16();
                for (int i = 0; i < reqs; i++)
                {
                    snap.Requests.Add(new DebugRequestRow
                    {
                        Id = r.ReadInt32(),
                        Type = (MissionType)r.ReadByte(),
                        TaskId = r.ReadString(),
                        State = (RequestState)r.ReadByte(),
                        Priority = r.ReadSingle(),
                        Age = r.ReadSingle(),
                        Risk = r.ReadSingle(),
                        Reason = r.ReadString(),
                        TargetX = r.ReadSingle(),
                        TargetZ = r.ReadSingle(),
                    });
                }

                int pend = r.ReadUInt16();
                for (int i = 0; i < pend; i++)
                {
                    snap.PendingSorties.Add(new DebugPendingSortieRow
                    {
                        Role = r.ReadString(),
                        Airframe = r.ReadString(),
                        Airbase = r.ReadString(),
                        Age = r.ReadSingle(),
                    });
                }

                int decs = r.ReadUInt16();
                for (int i = 0; i < decs; i++)
                {
                    snap.Decisions.Add(new DebugDecisionRow
                    {
                        Time = r.ReadSingle(),
                        Kind = r.ReadString(),
                        Summary = r.ReadString(),
                    });
                }

                return snap;
            }) && (s = res) != null;
        }

        // ------------------------------------------------------------------ Economy

        public static byte[] EncodeEconomy(DebugEconomySnap s)
        {
            return BuildCompressed(NetKind.DebugEconomy, w =>
            {
                w.Write(s.ActiveFaction ?? "");
                WriteStringList(w, s.Factions);
                w.Write(s.DirectorOn);
                w.Write(s.EconomyOn);
                w.Write(s.Treasury);
                w.Write(s.Balance);
                w.Write(s.Posture ?? "");
                w.Write(s.PostureDetail ?? "");
                w.Write(s.CapsSummary ?? "");
                w.Write(s.Earn5m);
                w.Write(s.Burn5m);
                w.Write(s.Net5m);
                w.Write(s.TotalEarned);
                w.Write(s.TotalSpent);
                w.Write(s.SortieKillsRev);
                w.Write(s.SurfaceKillsRev);
                w.Write(s.LastAudit ?? "");

                w.Write((ushort)s.Sorties.Count);
                for (int i = 0; i < s.Sorties.Count; i++)
                {
                    DebugSortieEconRow row = s.Sorties[i];
                    w.Write(row.BotId);
                    w.Write(row.Label ?? "");
                    w.Write(row.Role ?? "");
                    w.Write(row.Active);
                    w.Write(row.IsNewHull);
                    w.Write(row.IsSupport);
                    w.Write(row.Cost);
                    w.Write(row.Revenue);
                    w.Write(row.Net);
                    w.Write(row.Duration);
                    w.Write(row.Kills);
                }

                w.Write((ushort)s.Roles.Count);
                for (int i = 0; i < s.Roles.Count; i++)
                {
                    DebugRoleEconRow row = s.Roles[i];
                    w.Write(row.Role ?? "");
                    w.Write(row.Count);
                    w.Write(row.Cost);
                    w.Write(row.Revenue);
                    w.Write(row.Net);
                    w.Write(row.AvgDuration);
                }

                w.Write((ushort)s.Airframes.Count);
                for (int i = 0; i < s.Airframes.Count; i++)
                {
                    DebugAirframeEconRow row = s.Airframes[i];
                    w.Write(row.Airframe ?? "");
                    w.Write(row.Count);
                    w.Write(row.Cost);
                    w.Write(row.Revenue);
                    w.Write(row.Net);
                    w.Write(row.AvgDuration);
                }

                w.Write((ushort)s.Ledger.Count);
                for (int i = 0; i < s.Ledger.Count; i++)
                {
                    DebugEconEventRow row = s.Ledger[i];
                    w.Write(row.Time);
                    w.Write(row.Category ?? "");
                    w.Write(row.Amount);
                    w.Write(row.Detail ?? "");
                }
            });
        }

        public static bool TryDecodeEconomy(byte[] data, out DebugEconomySnap s)
        {
            s = null;
            return TryReadCompressed(data, NetKind.DebugEconomy, out DebugEconomySnap res, r =>
            {
                var snap = new DebugEconomySnap
                {
                    ActiveFaction = r.ReadString(),
                    Factions = ReadStringList(r),
                    DirectorOn = r.ReadBoolean(),
                    EconomyOn = r.ReadBoolean(),
                    Treasury = r.ReadSingle(),
                    Balance = r.ReadSingle(),
                    Posture = r.ReadString(),
                    PostureDetail = r.ReadString(),
                    CapsSummary = r.ReadString(),
                    Earn5m = r.ReadSingle(),
                    Burn5m = r.ReadSingle(),
                    Net5m = r.ReadSingle(),
                    TotalEarned = r.ReadSingle(),
                    TotalSpent = r.ReadSingle(),
                    SortieKillsRev = r.ReadSingle(),
                    SurfaceKillsRev = r.ReadSingle(),
                    LastAudit = r.ReadString(),
                };

                int sc = r.ReadUInt16();
                for (int i = 0; i < sc; i++)
                {
                    snap.Sorties.Add(new DebugSortieEconRow
                    {
                        BotId = r.ReadUInt32(),
                        Label = r.ReadString(),
                        Role = r.ReadString(),
                        Active = r.ReadBoolean(),
                        IsNewHull = r.ReadBoolean(),
                        IsSupport = r.ReadBoolean(),
                        Cost = r.ReadSingle(),
                        Revenue = r.ReadSingle(),
                        Net = r.ReadSingle(),
                        Duration = r.ReadSingle(),
                        Kills = r.ReadInt32(),
                    });
                }

                int rc = r.ReadUInt16();
                for (int i = 0; i < rc; i++)
                {
                    snap.Roles.Add(new DebugRoleEconRow
                    {
                        Role = r.ReadString(),
                        Count = r.ReadInt32(),
                        Cost = r.ReadSingle(),
                        Revenue = r.ReadSingle(),
                        Net = r.ReadSingle(),
                        AvgDuration = r.ReadSingle(),
                    });
                }

                int ac = r.ReadUInt16();
                for (int i = 0; i < ac; i++)
                {
                    snap.Airframes.Add(new DebugAirframeEconRow
                    {
                        Airframe = r.ReadString(),
                        Count = r.ReadInt32(),
                        Cost = r.ReadSingle(),
                        Revenue = r.ReadSingle(),
                        Net = r.ReadSingle(),
                        AvgDuration = r.ReadSingle(),
                    });
                }

                int lc = r.ReadUInt16();
                for (int i = 0; i < lc; i++)
                {
                    snap.Ledger.Add(new DebugEconEventRow
                    {
                        Time = r.ReadSingle(),
                        Category = r.ReadString(),
                        Amount = r.ReadSingle(),
                        Detail = r.ReadString(),
                    });
                }

                return snap;
            }) && (s = res) != null;
        }

        // ------------------------------------------------------------------ Logistics

        public static byte[] EncodeLogistics(DebugLogisticsSnap s)
        {
            return BuildCompressed(NetKind.DebugLogistics, w =>
            {
                w.Write(s.ForTab);
                w.Write(s.ForMap);
                w.Write(s.ActiveFaction ?? "");
                WriteStringList(w, s.Factions);
                w.Write(s.On);
                w.Write(s.Surveyed);
                w.Write((byte)s.Stance);
                w.Write(s.StanceScore);
                w.Write(s.StanceFrom.MaxPressure);
                w.Write(s.StanceFrom.AveragePressure);
                w.Write(s.StanceFrom.BarrenShare);
                w.Write(s.StanceFrom.CaptureTarget);
                w.Write(s.StanceFrom.Budget);
                w.Write(s.GroundDeliveries);
                w.Write(s.Hidden);
                w.Write((ushort)s.Bases.Count);
                for (int i = 0; i < s.Bases.Count; i++)
                {
                    WriteAirbase(w, s.Bases[i]);
                }
                w.Write((ushort)s.Needs.Count);
                for (int i = 0; i < s.Needs.Count; i++)
                {
                    WriteNeed(w, s.Needs[i]);
                }
                w.Write((ushort)s.Air.Count);
                for (int i = 0; i < s.Air.Count; i++)
                {
                    WriteDelivery(w, s.Air[i]);
                }
                w.Write((ushort)s.Ground.Count);
                for (int i = 0; i < s.Ground.Count; i++)
                {
                    WriteGround(w, s.Ground[i]);
                }
            });
        }

        public static bool TryDecodeLogistics(byte[] data, out DebugLogisticsSnap s)
        {
            s = null;
            return TryReadCompressed(data, NetKind.DebugLogistics, out DebugLogisticsSnap res, r => new DebugLogisticsSnap
            {
                ForTab = r.ReadBoolean(),
                ForMap = r.ReadBoolean(),
                ActiveFaction = r.ReadString(),
                Factions = ReadStringList(r),
                On = r.ReadBoolean(),
                Surveyed = r.ReadBoolean(),
                Stance = (LogisticsStance)r.ReadByte(),
                StanceScore = r.ReadSingle(),
                StanceFrom = new StanceInput
                {
                    MaxPressure = r.ReadSingle(),
                    AveragePressure = r.ReadSingle(),
                    BarrenShare = r.ReadSingle(),
                    CaptureTarget = r.ReadBoolean(),
                    Budget = r.ReadSingle(),
                },
                GroundDeliveries = r.ReadInt32(),
                Hidden = r.ReadInt32(),
                Bases = ReadList(r, ReadAirbase),
                Needs = ReadList(r, ReadNeed),
                Air = ReadList(r, ReadDelivery),
                Ground = ReadList(r, ReadGround),
            }) && (s = res) != null;
        }

        private static void WriteAirbase(BinaryWriter w, DebugAirbaseRow b)
        {
            w.Write(b.Key ?? "");
            w.Write(b.PosX);
            w.Write(b.PosZ);
            w.Write((byte)b.Importance);
            w.Write(b.RunwayMeters);
            w.Write(b.MainBase);
            w.Write(b.Falling);
            w.Write(b.Barren);
            w.Write(b.Pressure);
            w.Write(b.Seen.EnemyGround);
            w.Write(b.Seen.EnemyAircraft);
            w.Write(b.Seen.EnemyMissiles);
            w.Write(b.Seen.DamagedBuildings);
            w.Write(b.Seen.LostAd);
            WriteCounts(w, b.Standing);
            WriteCounts(w, b.Near);
            WriteCounts(w, b.Inbound);
            WriteCounts(w, b.Wanted);
            WriteCounts(w, b.Missing);
            w.Write(b.RadarlessLaunchers);
            w.Write(b.HasRadar);
            w.Write(b.HasAmmo);
            w.Write(b.HasRepair);
            w.Write(b.HasArtillery);
            w.Write(b.InboundHelos);
            w.Write(b.InboundPlanes);
            w.Write(b.GroundOnTheWay);
            w.Write(b.GapSeconds);
        }

        private static DebugAirbaseRow ReadAirbase(BinaryReader r)
        {
            return new DebugAirbaseRow
            {
                Key = r.ReadString(),
                PosX = r.ReadSingle(),
                PosZ = r.ReadSingle(),
                Importance = (BaseImportance)r.ReadByte(),
                RunwayMeters = r.ReadSingle(),
                MainBase = r.ReadBoolean(),
                Falling = r.ReadBoolean(),
                Barren = r.ReadBoolean(),
                Pressure = r.ReadSingle(),
                Seen = new PressureInput
                {
                    EnemyGround = r.ReadInt32(),
                    EnemyAircraft = r.ReadInt32(),
                    EnemyMissiles = r.ReadInt32(),
                    DamagedBuildings = r.ReadInt32(),
                    LostAd = r.ReadInt32(),
                },
                Standing = ReadCounts(r),
                Near = ReadCounts(r),
                Inbound = ReadCounts(r),
                Wanted = ReadCounts(r),
                Missing = ReadCounts(r),
                RadarlessLaunchers = r.ReadInt32(),
                HasRadar = r.ReadBoolean(),
                HasAmmo = r.ReadBoolean(),
                HasRepair = r.ReadBoolean(),
                HasArtillery = r.ReadBoolean(),
                InboundHelos = r.ReadInt32(),
                InboundPlanes = r.ReadInt32(),
                GroundOnTheWay = r.ReadBoolean(),
                GapSeconds = r.ReadSingle(),
            };
        }

        private static void WriteCounts(BinaryWriter w, AdCounts c)
        {
            w.Write(c.Intercept);
            w.Write(c.Mid);
            w.Write(c.Long);
            w.Write(c.Vehicles);
        }

        private static AdCounts ReadCounts(BinaryReader r)
        {
            return new AdCounts { Intercept = r.ReadInt32(), Mid = r.ReadInt32(), Long = r.ReadInt32(), Vehicles = r.ReadInt32() };
        }

        private static void WriteNeed(BinaryWriter w, DebugNeedRow n)
        {
            w.Write(n.Id);
            w.Write(n.Base ?? "");
            w.Write(n.PosX);
            w.Write(n.PosZ);
            w.Write((byte)n.Kind);
            w.Write((byte)n.Cargo);
            w.Write(n.Detail ?? "");
            w.Write(n.BasePriority);
            w.Write(n.Priority);
            w.Write(n.Weight ?? "");
            w.Write(n.Covered);
            w.Write(n.Desired);
            w.Write(n.Assigned);
            w.Write(n.GroundOnly);
        }

        private static DebugNeedRow ReadNeed(BinaryReader r)
        {
            return new DebugNeedRow
            {
                Id = r.ReadInt32(),
                Base = r.ReadString(),
                PosX = r.ReadSingle(),
                PosZ = r.ReadSingle(),
                Kind = (LogisticsNeedKind)r.ReadByte(),
                Cargo = (CargoKind)r.ReadByte(),
                Detail = r.ReadString(),
                BasePriority = r.ReadSingle(),
                Priority = r.ReadSingle(),
                Weight = r.ReadString(),
                Covered = r.ReadInt32(),
                Desired = r.ReadInt32(),
                Assigned = r.ReadBoolean(),
                GroundOnly = r.ReadBoolean(),
            };
        }

        private static void WriteDelivery(BinaryWriter w, DebugDeliveryRow d)
        {
            w.Write(d.AircraftId);
            w.Write(d.Airframe ?? "");
            w.Write(d.NeedId);
            w.Write((byte)d.Kind);
            w.Write(d.Destination ?? "");
            w.Write(d.Method ?? "");
            w.Write((byte)d.Stage);
            w.Write(d.DistanceMeters);
            w.Write(d.PosX);
            w.Write(d.PosZ);
            w.Write(d.TargetX);
            w.Write(d.TargetZ);
            w.Write(d.AgeSeconds);
            w.Write(d.MissedPasses);
            w.Write(d.LandAborts);
            w.Write(d.Load ?? "");
            w.Write(d.Left);
            w.Write(d.Full);
        }

        private static DebugDeliveryRow ReadDelivery(BinaryReader r)
        {
            return new DebugDeliveryRow
            {
                AircraftId = r.ReadUInt32(),
                Airframe = r.ReadString(),
                NeedId = r.ReadInt32(),
                Kind = (LogisticsNeedKind)r.ReadByte(),
                Destination = r.ReadString(),
                Method = r.ReadString(),
                Stage = (DeliveryStage)r.ReadByte(),
                DistanceMeters = r.ReadSingle(),
                PosX = r.ReadSingle(),
                PosZ = r.ReadSingle(),
                TargetX = r.ReadSingle(),
                TargetZ = r.ReadSingle(),
                AgeSeconds = r.ReadSingle(),
                MissedPasses = r.ReadInt32(),
                LandAborts = r.ReadInt32(),
                Load = r.ReadString(),
                Left = r.ReadInt32(),
                Full = r.ReadInt32(),
            };
        }

        private static void WriteGround(BinaryWriter w, DebugGroundRow g)
        {
            w.Write(g.VehicleId);
            w.Write((byte)g.Kind);
            w.Write(g.PosX);
            w.Write(g.PosZ);
            w.Write(g.TargetX);
            w.Write(g.TargetZ);
        }

        private static DebugGroundRow ReadGround(BinaryReader r)
        {
            return new DebugGroundRow
            {
                VehicleId = r.ReadUInt32(),
                Kind = (LogisticsNeedKind)r.ReadByte(),
                PosX = r.ReadSingle(),
                PosZ = r.ReadSingle(),
                TargetX = r.ReadSingle(),
                TargetZ = r.ReadSingle(),
            };
        }

        private static void WriteBay(BinaryWriter w, DebugCargoBay b)
        {
            w.Write(b.Left);
            w.Write(b.Full);
            w.Write(b.Mass);
            w.Write(b.MassLimit);
            w.Write(b.Troops);
            w.Write((ushort)b.Items.Count);
            for (int i = 0; i < b.Items.Count; i++)
            {
                w.Write(b.Items[i].Name ?? "");
                w.Write(b.Items[i].Count);
                w.Write(b.Items[i].MustLand);
            }
        }

        private static DebugCargoBay ReadBay(BinaryReader r)
        {
            return new DebugCargoBay
            {
                Left = r.ReadInt32(),
                Full = r.ReadInt32(),
                Mass = r.ReadSingle(),
                MassLimit = r.ReadSingle(),
                Troops = r.ReadBoolean(),
                Items = ReadList(r, i => new DebugCargoItem { Name = i.ReadString(), Count = i.ReadInt32(), MustLand = i.ReadBoolean() }),
            };
        }

        // ------------------------------------------------------------------ Bots Roster + Routes

        public static byte[] EncodeBots(DebugBotsSnap s)
        {
            return BuildCompressed(NetKind.DebugBots, w =>
            {
                w.Write((ushort)s.Rows.Count);
                for (int i = 0; i < s.Rows.Count; i++)
                {
                    DebugBotRow b = s.Rows[i];
                    w.Write(b.Id);
                    w.Write(b.Label ?? "");
                    w.Write(b.Faction ?? "");
                    w.Write((byte)b.SubClass);
                    w.Write(b.IsHosted);
                    w.Write(b.OrderTag ?? "");
                    w.Write((byte)b.OrderRole);
                    w.Write(b.PackageId);
                    w.Write((byte)b.BrainMode);
                    w.Write(b.StateLabel ?? "");
                    w.Write(b.TargetLabel ?? "");
                    w.Write(b.Speed);
                    w.Write(b.Alt);
                    w.Write(b.Fuel);
                    w.Write(b.ShouldRtb);
                    w.Write(b.RtbTag ?? "");
                }

                w.Write((ushort)s.Routes.Count);
                for (int i = 0; i < s.Routes.Count; i++)
                {
                    DebugRouteSnap rt = s.Routes[i];
                    w.Write(rt.BotId);
                    w.Write(rt.Faction ?? "");
                    w.Write(rt.BrainOverriding);
                    w.Write(rt.PosX);
                    w.Write(rt.PosZ);
                    int pts = Math.Min(rt.PointXs.Count, rt.PointZs.Count);
                    w.Write((ushort)pts);
                    for (int p = 0; p < pts; p++)
                    {
                        w.Write(rt.PointXs[p]);
                        w.Write(rt.PointZs[p]);
                    }
                }
            });
        }

        public static bool TryDecodeBots(byte[] data, out DebugBotsSnap s)
        {
            s = null;
            return TryReadCompressed(data, NetKind.DebugBots, out DebugBotsSnap res, r =>
            {
                var snap = new DebugBotsSnap();
                int count = r.ReadUInt16();
                for (int i = 0; i < count; i++)
                {
                    snap.Rows.Add(new DebugBotRow
                    {
                        Id = r.ReadUInt32(),
                        Label = r.ReadString(),
                        Faction = r.ReadString(),
                        SubClass = (AircraftSubClass)r.ReadByte(),
                        IsHosted = r.ReadBoolean(),
                        OrderTag = r.ReadString(),
                        OrderRole = (MissionType)r.ReadByte(),
                        PackageId = r.ReadInt32(),
                        BrainMode = (BrainMode)r.ReadByte(),
                        StateLabel = r.ReadString(),
                        TargetLabel = r.ReadString(),
                        Speed = r.ReadSingle(),
                        Alt = r.ReadSingle(),
                        Fuel = r.ReadSingle(),
                        ShouldRtb = r.ReadBoolean(),
                        RtbTag = r.ReadString(),
                    });
                }

                int rts = r.ReadUInt16();
                for (int i = 0; i < rts; i++)
                {
                    var rt = new DebugRouteSnap
                    {
                        BotId = r.ReadUInt32(),
                        Faction = r.ReadString(),
                        BrainOverriding = r.ReadBoolean(),
                        PosX = r.ReadSingle(),
                        PosZ = r.ReadSingle(),
                    };
                    int pts = r.ReadUInt16();
                    for (int p = 0; p < pts; p++)
                    {
                        rt.PointXs.Add(r.ReadSingle());
                        rt.PointZs.Add(r.ReadSingle());
                    }
                    snap.Routes.Add(rt);
                }

                return snap;
            }) && (s = res) != null;
        }

        // ------------------------------------------------------------------ Bot Deep Inspector

        public static byte[] EncodeBotDetail(DebugBotDetailSnap s)
        {
            return BuildCompressed(NetKind.DebugBotDetail, w =>
            {
                w.Write(s.Id);
                w.Write(s.Label ?? "");
                w.Write(s.Faction ?? "");
                w.Write((byte)s.SubClass);
                w.Write(s.Skill);
                w.Write(s.IsHosted);
                w.Write(s.RecorderCount);
                w.Write(s.HasAssignment);
                w.Write((byte)s.OrderRole);
                w.Write(s.OrderTaskId ?? "");
                w.Write(s.PackageId);
                w.Write(s.OrderSummary ?? "");
                w.Write(s.ShouldRtb);
                w.Write(s.DamageRtb);
                w.Write(s.HasEconomy);
                w.Write(s.EconSummary ?? "");
                w.Write(s.ElementSummary ?? "");
                w.Write(s.RouteSummary ?? "");
                w.Write((byte)s.BrainMode);
                w.Write(s.BrainSummary ?? "");
                w.Write(s.AuxSummary ?? "");
                w.Write(s.Speed);
                w.Write(s.Alt);
                w.Write(s.RadarAlt);
                w.Write(s.Fuel);
                w.Write(s.Damage);
                w.Write(s.Throttle);
                w.Write(s.FlightAssist);
                w.Write(s.HasRadar);
                w.Write(s.RadarOn);
                w.Write((byte)s.EnemySight);
                w.Write(s.EnemySightAge);
                w.Write((byte)s.OriginalRole);
                w.Write(s.OriginalRequestId);
                w.Write(s.Flares);
                w.Write(s.FlaresMax);
                w.Write(s.Charge);
                w.Write(s.ChargeKj);
                w.Write(s.GReserve);
                w.Write(s.GlocOutLeft);
                w.Write(s.GForce);
                w.Write(s.TargetSummary ?? "");
                w.Write(s.Delivery != null);
                if (s.Delivery != null)
                {
                    WriteDelivery(w, s.Delivery);
                }
                w.Write(s.CargoHomeBound);
                w.Write((ushort)s.Cargo.Count);
                for (int i = 0; i < s.Cargo.Count; i++)
                {
                    WriteBay(w, s.Cargo[i]);
                }
                WriteStringList(w, s.Threats);
                WriteStringList(w, s.RecentEvents);
            });
        }

        public static bool TryDecodeBotDetail(byte[] data, out DebugBotDetailSnap s)
        {
            s = null;
            return TryReadCompressed(data, NetKind.DebugBotDetail, out DebugBotDetailSnap res, r => new DebugBotDetailSnap
            {
                Id = r.ReadUInt32(),
                Label = r.ReadString(),
                Faction = r.ReadString(),
                SubClass = (AircraftSubClass)r.ReadByte(),
                Skill = r.ReadSingle(),
                IsHosted = r.ReadBoolean(),
                RecorderCount = r.ReadInt32(),
                HasAssignment = r.ReadBoolean(),
                OrderRole = (MissionType)r.ReadByte(),
                OrderTaskId = r.ReadString(),
                PackageId = r.ReadInt32(),
                OrderSummary = r.ReadString(),
                ShouldRtb = r.ReadBoolean(),
                DamageRtb = r.ReadBoolean(),
                HasEconomy = r.ReadBoolean(),
                EconSummary = r.ReadString(),
                ElementSummary = r.ReadString(),
                RouteSummary = r.ReadString(),
                BrainMode = (BrainMode)r.ReadByte(),
                BrainSummary = r.ReadString(),
                AuxSummary = r.ReadString(),
                Speed = r.ReadSingle(),
                Alt = r.ReadSingle(),
                RadarAlt = r.ReadSingle(),
                Fuel = r.ReadSingle(),
                Damage = r.ReadSingle(),
                Throttle = r.ReadSingle(),
                FlightAssist = r.ReadBoolean(),
                HasRadar = r.ReadBoolean(),
                RadarOn = r.ReadBoolean(),
                EnemySight = (DatalinkSight)r.ReadByte(),
                EnemySightAge = r.ReadSingle(),
                OriginalRole = (MissionType)r.ReadByte(),
                OriginalRequestId = r.ReadInt32(),
                Flares = r.ReadInt32(),
                FlaresMax = r.ReadInt32(),
                Charge = r.ReadSingle(),
                ChargeKj = r.ReadSingle(),
                GReserve = r.ReadSingle(),
                GlocOutLeft = r.ReadSingle(),
                GForce = r.ReadSingle(),
                TargetSummary = r.ReadString(),
                Delivery = r.ReadBoolean() ? ReadDelivery(r) : null,
                CargoHomeBound = r.ReadBoolean(),
                Cargo = ReadList(r, ReadBay),
                Threats = ReadStringList(r),
                RecentEvents = ReadStringList(r),
            }) && (s = res) != null;
        }

        // ------------------------------------------------------------------ RiskMap Grid

        public static byte[] EncodeRiskGrid(DebugRiskGridSnap s)
        {
            return BuildCompressed(NetKind.DebugRiskGrid, w =>
            {
                w.Write(s.ActiveFaction ?? "");
                WriteStringList(w, s.Factions);
                w.Write(s.Band);
                w.Write(s.Layer);
                w.Write(s.ServerKnowledge);
                w.Write(s.SurfaceRadarCount);
                w.Write(s.AirRadarCount);
                w.Write(s.AirThreatCount);
                w.Write(s.MinX);
                w.Write(s.MaxX);
                w.Write(s.MinZ);
                w.Write(s.MaxZ);
                w.Write(s.Version);
                byte[] cells = s.Cells ?? Array.Empty<byte>();
                w.Write(cells.Length);
                if (cells.Length > 0)
                {
                    w.Write(cells);
                }
            });
        }

        public static bool TryDecodeRiskGrid(byte[] data, out DebugRiskGridSnap s)
        {
            s = null;
            return TryReadCompressed(data, NetKind.DebugRiskGrid, out DebugRiskGridSnap res, r =>
            {
                var snap = new DebugRiskGridSnap
                {
                    ActiveFaction = r.ReadString(),
                    Factions = ReadStringList(r),
                    Band = r.ReadByte(),
                    Layer = r.ReadByte(),
                    ServerKnowledge = r.ReadByte(),
                    SurfaceRadarCount = r.ReadInt32(),
                    AirRadarCount = r.ReadInt32(),
                    AirThreatCount = r.ReadInt32(),
                    MinX = r.ReadSingle(),
                    MaxX = r.ReadSingle(),
                    MinZ = r.ReadSingle(),
                    MaxZ = r.ReadSingle(),
                    Version = r.ReadInt32(),
                };
                int len = r.ReadInt32();
                if (len < 0 || len > DebugRiskGridSnap.GridSize * DebugRiskGridSnap.GridSize)
                {
                    throw new InvalidDataException("Invalid RiskGrid length");
                }
                snap.Cells = len > 0 ? r.ReadBytes(len) : Array.Empty<byte>();
                if (snap.Cells.Length != len)
                {
                    throw new EndOfStreamException("Truncated RiskGrid cells");
                }
                return snap;
            }) && (s = res) != null;
        }

        // ------------------------------------------------------------------ Server System

        public static byte[] EncodeSystem(DebugSystemSnap s)
        {
            return BuildCompressed(NetKind.DebugSystem, w =>
            {
                w.Write(s.Mission ?? "");
                w.Write(s.MapDesc ?? "");
                w.Write(s.BotCount);
                w.Write(s.HostedCount);
                w.Write(s.NetRole ?? "");
                w.Write(s.PeerCount);
                w.Write(s.PatchGuardErrors);
                w.Write(s.TraceEnabled);
                w.Write(s.TraceWritten);
                w.Write(s.TraceDropped);
                w.Write(s.TraceLastError ?? "");
                w.Write(s.ClientDebugMode ?? "");
                w.Write(s.BudgetMs);
                w.Write((ushort)s.Perf.Count);
                for (int i = 0; i < s.Perf.Count; i++)
                {
                    DebugPerfRow p = s.Perf[i];
                    w.Write(p.Name ?? "");
                    w.Write(p.AvgMs);
                    w.Write(p.MaxMs);
                }
                w.Write(s.BookmarkCount);
                w.Write((ushort)s.Bookmarks.Count);
                for (int i = 0; i < s.Bookmarks.Count; i++)
                {
                    BookmarkRow b = s.Bookmarks[i];
                    w.Write(b.Number);
                    w.Write(b.Time);
                    w.Write(b.UnitId);
                    w.Write(b.Label ?? "");
                    w.Write(b.Faction ?? "");
                    w.Write(b.Order ?? "");
                    w.Write(b.Mode ?? "");
                    w.Write(b.By ?? "");
                }
            });
        }

        public static bool TryDecodeSystem(byte[] data, out DebugSystemSnap s)
        {
            s = null;
            return TryReadCompressed(data, NetKind.DebugSystem, out DebugSystemSnap res, r =>
            {
                var snap = new DebugSystemSnap
                {
                    Mission = r.ReadString(),
                    MapDesc = r.ReadString(),
                    BotCount = r.ReadInt32(),
                    HostedCount = r.ReadInt32(),
                    NetRole = r.ReadString(),
                    PeerCount = r.ReadInt32(),
                    PatchGuardErrors = r.ReadInt32(),
                    TraceEnabled = r.ReadBoolean(),
                    TraceWritten = r.ReadInt64(),
                    TraceDropped = r.ReadInt64(),
                    TraceLastError = r.ReadString(),
                    ClientDebugMode = r.ReadString(),
                    BudgetMs = r.ReadSingle(),
                };
                int pc = r.ReadUInt16();
                for (int i = 0; i < pc; i++)
                {
                    snap.Perf.Add(new DebugPerfRow
                    {
                        Name = r.ReadString(),
                        AvgMs = r.ReadSingle(),
                        MaxMs = r.ReadSingle(),
                    });
                }
                snap.BookmarkCount = r.ReadInt32();
                int bc = r.ReadUInt16();
                for (int i = 0; i < bc; i++)
                {
                    snap.Bookmarks.Add(new BookmarkRow
                    {
                        Number = r.ReadInt32(),
                        Time = r.ReadDouble(),
                        UnitId = r.ReadUInt32(),
                        Label = r.ReadString(),
                        Faction = r.ReadString(),
                        Order = r.ReadString(),
                        Mode = r.ReadString(),
                        By = r.ReadString(),
                    });
                }
                return snap;
            }) && (s = res) != null;
        }

        // ------------------------------------------------------------------ Helpers

        private static byte[] BuildCompressed(NetKind kind, Action<BinaryWriter> writeBody)
        {
            byte[] raw;
            using (var rawMs = new MemoryStream(1024))
            using (var rawW = new BinaryWriter(rawMs, Encoding.UTF8))
            {
                writeBody(rawW);
                rawW.Flush();
                raw = rawMs.ToArray();
            }
            byte[] compressed;
            using (var compMs = new MemoryStream(raw.Length))
            {
                using (var ds = new DeflateStream(compMs, CompressionLevel.Fastest, leaveOpen: true))
                {
                    ds.Write(raw, 0, raw.Length);
                }
                compressed = compMs.ToArray();
            }
            return NetCodec.Build(kind, w =>
            {
                w.Write(compressed.Length);
                w.Write(compressed);
            });
        }

        private static bool TryReadCompressed<T>(byte[] data, NetKind expectedKind, out T result, Func<BinaryReader, T> readBody)
            where T : class
        {
            result = null;
            if (!NetCodec.TryHeader(data, out NetKind kind, out _, out int offset) || kind != expectedKind)
            {
                return false;
            }
            try
            {
                byte[] compressed;
                using (BinaryReader outer = NetCodec.Reader(data, offset))
                {
                    int compLen = outer.ReadInt32();
                    if (compLen <= 0 || compLen > NetCodec.MaxBytes)
                    {
                        return false;
                    }
                    compressed = outer.ReadBytes(compLen);
                    if (compressed.Length != compLen)
                    {
                        return false;
                    }
                }
                using (var compMs = new MemoryStream(compressed, writable: false))
                using (var ds = new DeflateStream(compMs, CompressionMode.Decompress))
                using (var rawMs = new MemoryStream(4096))
                {
                    byte[] buf = new byte[4096];
                    int total = 0;
                    int n;
                    while ((n = ds.Read(buf, 0, buf.Length)) > 0)
                    {
                        total += n;
                        if (total > MaxUncompressedBytes)
                        {
                            return false;
                        }
                        rawMs.Write(buf, 0, n);
                    }
                    rawMs.Position = 0;
                    using (var r = new BinaryReader(rawMs, Encoding.UTF8))
                    {
                        result = readBody(r);
                    }
                }
                return result != null;
            }
            catch (Exception)
            {
                result = null;
                return false;
            }
        }

        private static void WriteStringList(BinaryWriter w, List<string> list)
        {
            int count = list != null ? list.Count : 0;
            w.Write((ushort)count);
            for (int i = 0; i < count; i++)
            {
                w.Write(list[i] ?? "");
            }
        }

        private static List<T> ReadList<T>(BinaryReader r, Func<BinaryReader, T> read)
        {
            int count = r.ReadUInt16();
            var list = new List<T>();
            for (int i = 0; i < count; i++)
            {
                list.Add(read(r));
            }
            return list;
        }

        private static List<string> ReadStringList(BinaryReader r)
        {
            int count = r.ReadUInt16();
            var list = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                list.Add(r.ReadString());
            }
            return list;
        }
    }
}
