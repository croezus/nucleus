using System;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Director;
using Nucleus.Pure.Logistics;
using Nucleus.Pure.Net;
using Xunit;

namespace Nucleus.Tests
{
    public class DebugNetCodecTests
    {
        [Fact]
        public void Sub_Cmd_Ack_RoundTrip()
        {
            var sub = new DebugSubPayload
            {
                Flags = DebugSubFlags.Director | DebugSubFlags.RiskMap | DebugSubFlags.BotDetail
                    | DebugSubFlags.RiskHideAircraft | DebugSubFlags.RiskHideHazards | DebugSubFlags.RiskAutoBand,
                Faction = "Boscali",
                MapFaction = "Primeva",
                SelectedBotId = 42,
                RiskBand = 2,
                RiskLayer = 1,
                AllRoutes = true,
            };
            byte[] subBytes = DebugNetCodec.EncodeSub(sub);
            Assert.True(DebugNetCodec.TryDecodeSub(subBytes, out DebugSubPayload subOut));
            Assert.Equal(sub.Flags, subOut.Flags);
            Assert.Equal("Boscali", subOut.Faction);
            Assert.Equal("Primeva", subOut.MapFaction);
            Assert.Equal(42u, subOut.SelectedBotId);
            Assert.Equal(2, subOut.RiskBand);
            Assert.Equal(1, subOut.RiskLayer);
            Assert.True(subOut.AllRoutes);

            byte[] cmdBytes = DebugNetCodec.EncodeCmd(new DebugCmdPayload { Kind = DebugCmdKind.DumpRecorder, SelectedBotId = 99 });
            Assert.True(DebugNetCodec.TryDecodeCmd(cmdBytes, out DebugCmdPayload cmdOut));
            Assert.Equal(DebugCmdKind.DumpRecorder, cmdOut.Kind);
            Assert.Equal(99u, cmdOut.SelectedBotId);

            byte[] ackBytes = DebugNetCodec.EncodeAck("Server bookmark #3 saved");
            Assert.True(DebugNetCodec.TryDecodeAck(ackBytes, out DebugAckPayload ackOut));
            Assert.Equal("Server bookmark #3 saved", ackOut.Message);
        }

        [Fact]
        public void Director_Snapshot_RoundTrip()
        {
            var snap = new DebugDirectorSnap
            {
                ActiveFaction = "Boscali",
                Factions = { "Boscali", "Primeva" },
                Ticks = 120,
                LastMs = 0.42f,
                Objectives = 4,
                Candidates = 6,
                KnownGround = 18,
                EnemyAir = 5,
                FriendlyPlayers = 2,
                PlayerAwacs = true,
                StockSpawnable = 12,
                StockTotal = 20,
                StockKeepPerType = 2,
                EconomyOn = true,
                Treasury = 145.5f,
                Posture = "Normal",
                Net5m = 12.3f,
                SpendCapText = "Res 40M",
                LogiSummary = "Balanced  |  4 airbases",
            };
            snap.Pools.Add(new DebugPoolRow { Role = "DEF", Active = 2f, Cap = 4f, Demand = 1 });
            var pkg = new DebugPackageRow
            {
                Id = 7,
                Type = MissionType.Strike,
                TaskId = "obj:1",
                TargetX = 12000f,
                TargetZ = -8000f,
                HasRv = true,
                RvX = 6000f,
                RvZ = -4000f,
                PushRemaining = 14f,
                RingRadius = 8500f,
                Slots = "STRIKE 1/1 · SEAD 0/1 (ordered)",
                WaitingForSlots = true,
            };
            pkg.Members.Add(new DebugPackageMemberRow { BotId = 11, Label = "Revoker #11", Role = MissionType.Strike, PosX = 1000f, PosZ = -500f, PairText = "Lead" });
            snap.Packages.Add(pkg);
            snap.Operations.Add("OP #1 STRIKE");
            snap.Requests.Add(new DebugRequestRow { Id = 3, Type = MissionType.Sead, State = RequestState.Waiting, Priority = 8.5f, Risk = 0.65f, Reason = "waiting_sead" });
            snap.Decisions.Add(new DebugDecisionRow { Time = 312.5f, Kind = "Package", Summary = "Formed PKG#7" });

            byte[] data = DebugNetCodec.EncodeDirector(snap);
            Assert.True(data.Length < NetCodec.MaxBytes);
            Assert.True(DebugNetCodec.TryDecodeDirector(data, out DebugDirectorSnap dec));
            Assert.Equal("Boscali", dec.ActiveFaction);
            Assert.Equal(2, dec.Factions.Count);
            Assert.True(dec.PlayerAwacs);
            Assert.Single(dec.Packages);
            Assert.Equal(snap.Operations, dec.Operations);
            Assert.Equal(pkg.Slots, dec.Packages[0].Slots);
            Assert.True(dec.Packages[0].WaitingForSlots);
            Assert.Single(dec.Packages[0].Members);
            Assert.Equal(11u, dec.Packages[0].Members[0].BotId);
            Assert.Single(dec.Requests);
            Assert.Single(dec.Decisions);
            Assert.Equal(snap.LogiSummary, dec.LogiSummary);
        }

        [Fact]
        public void Economy_Bots_BotDetail_System_RoundTrip()
        {
            var eco = new DebugEconomySnap
            {
                ActiveFaction = "Primeva",
                Factions = { "Boscali", "Primeva" },
                DirectorOn = true,
                EconomyOn = true,
                Treasury = 210f,
                Balance = 85f,
                Posture = "Flush",
                Net5m = 9.2f,
            };
            eco.Sorties.Add(new DebugSortieEconRow { BotId = 5, Label = "Ifrit #5", Role = "CAP", Active = true, Cost = 12f, Revenue = 30f, Net = 18f, Kills = 2 });
            eco.Ledger.Add(new DebugEconEventRow { Time = 100f, Category = "Kill", Amount = 30f, Detail = "2x Chicane" });
            byte[] ecoBytes = DebugNetCodec.EncodeEconomy(eco);
            Assert.True(DebugNetCodec.TryDecodeEconomy(ecoBytes, out DebugEconomySnap ecoOut));
            Assert.Equal("Primeva", ecoOut.ActiveFaction);
            Assert.Single(ecoOut.Sorties);
            Assert.Single(ecoOut.Ledger);

            var bots = new DebugBotsSnap();
            bots.Rows.Add(new DebugBotRow { Id = 15, Label = "Vortex #15", Faction = "Boscali", SubClass = AircraftSubClass.Multirole, IsHosted = true, BrainMode = BrainMode.Bvr, Speed = 280f, Alt = 6000f, Fuel = 0.78f });
            var rt = new DebugRouteSnap { BotId = 15, Faction = "Boscali", PosX = 100f, PosZ = 200f };
            rt.PointXs.Add(500f);
            rt.PointZs.Add(800f);
            bots.Routes.Add(rt);
            byte[] botsBytes = DebugNetCodec.EncodeBots(bots);
            Assert.True(DebugNetCodec.TryDecodeBots(botsBytes, out DebugBotsSnap botsOut));
            Assert.Single(botsOut.Rows);
            Assert.Equal(BrainMode.Bvr, botsOut.Rows[0].BrainMode);
            Assert.Single(botsOut.Routes);
            Assert.Single(botsOut.Routes[0].PointXs);

            var detail = new DebugBotDetailSnap { Id = 15, Label = "Vortex #15", Faction = "Boscali", BrainMode = BrainMode.Wvr, Skill = 0.85f, IsHosted = true, RecorderCount = 90 };
            detail.Threats.Add("Scythe @ 4.2 km");
            detail.RecentEvents.Add("mode -> Wvr");
            byte[] detailBytes = DebugNetCodec.EncodeBotDetail(detail);
            Assert.True(DebugNetCodec.TryDecodeBotDetail(detailBytes, out DebugBotDetailSnap detailOut));
            Assert.Equal(15u, detailOut.Id);
            Assert.Single(detailOut.Threats);
            Assert.Single(detailOut.RecentEvents);

            var sys = new DebugSystemSnap { Mission = "Cold Front", BotCount = 24, HostedCount = 20, ClientDebugMode = "All", BudgetMs = 1f };
            sys.Perf.Add(new DebugPerfRow { Name = "Brain", AvgMs = 0.25f, MaxMs = 0.9f });
            byte[] sysBytes = DebugNetCodec.EncodeSystem(sys);
            Assert.True(DebugNetCodec.TryDecodeSystem(sysBytes, out DebugSystemSnap sysOut));
            Assert.Equal("Cold Front", sysOut.Mission);
            Assert.Single(sysOut.Perf);
        }

        [Fact]
        public void BotDetail_FlaresAndCapacitor_RoundTrip()
        {
            var full = new DebugBotDetailSnap { Id = 7, RadarOn = true, Flares = 28, FlaresMax = 64, Charge = 0.58f, ChargeKj = 174f, TargetSummary = "Medusa" };
            Assert.True(DebugNetCodec.TryDecodeBotDetail(DebugNetCodec.EncodeBotDetail(full), out DebugBotDetailSnap f));
            Assert.Equal(28, f.Flares);
            Assert.Equal(64, f.FlaresMax);
            Assert.Equal(0.58f, f.Charge);
            Assert.Equal(174f, f.ChargeKj);
            Assert.Equal("Medusa", f.TargetSummary);

            Assert.True(DebugNetCodec.TryDecodeBotDetail(DebugNetCodec.EncodeBotDetail(new DebugBotDetailSnap { Id = 8 }), out DebugBotDetailSnap none));
            Assert.Equal(-1, none.Flares);
            Assert.Equal(-1, none.FlaresMax);
            Assert.True(float.IsNaN(none.Charge));
            Assert.True(float.IsNaN(none.ChargeKj));
        }

        [Fact]
        public void BotDetail_Gloc_RoundTrip()
        {
            var full = new DebugBotDetailSnap { Id = 7, GReserve = 0.62f, GlocOutLeft = 3.2f, GForce = 8.1f, TargetSummary = "Medusa" };
            Assert.True(DebugNetCodec.TryDecodeBotDetail(DebugNetCodec.EncodeBotDetail(full), out DebugBotDetailSnap f));
            Assert.Equal(0.62f, f.GReserve);
            Assert.Equal(3.2f, f.GlocOutLeft);
            Assert.Equal(8.1f, f.GForce);
            Assert.Equal("Medusa", f.TargetSummary);

            Assert.True(DebugNetCodec.TryDecodeBotDetail(DebugNetCodec.EncodeBotDetail(new DebugBotDetailSnap { Id = 8 }), out DebugBotDetailSnap none));
            Assert.True(float.IsNaN(none.GReserve));
            Assert.Equal(0f, none.GlocOutLeft);
        }

        [Fact]
        public void BotDetail_SortieStatus_RoundTrip()
        {
            var full = new DebugBotDetailSnap
            {
                Id = 7, HasRadar = true, RadarOn = false, EnemySight = DatalinkSight.LastKnown, EnemySightAge = 12.5f,
                OriginalRole = MissionType.Sead, OriginalRequestId = 4, Flares = 28,
            };
            Assert.True(DebugNetCodec.TryDecodeBotDetail(DebugNetCodec.EncodeBotDetail(full), out DebugBotDetailSnap f));
            Assert.True(f.HasRadar);
            Assert.False(f.RadarOn);
            Assert.Equal(DatalinkSight.LastKnown, f.EnemySight);
            Assert.Equal(12.5f, f.EnemySightAge);
            Assert.Equal(MissionType.Sead, f.OriginalRole);
            Assert.Equal(4, f.OriginalRequestId);
            Assert.Equal(28, f.Flares);

            Assert.True(DebugNetCodec.TryDecodeBotDetail(DebugNetCodec.EncodeBotDetail(new DebugBotDetailSnap { Id = 8 }), out DebugBotDetailSnap none));
            Assert.False(none.HasRadar);
            Assert.Equal(DatalinkSight.NotDetected, none.EnemySight);
            Assert.True(float.IsNaN(none.EnemySightAge));
            Assert.Equal(MissionType.None, none.OriginalRole);
            Assert.Equal(0, none.OriginalRequestId);
        }

        [Fact]
        public void BotDetail_CargoAndDelivery_RoundTrip()
        {
            var bay = new DebugCargoBay { Left = 3, Full = 4, Mass = 41000f, MassLimit = 130000f };
            bay.Add("Type-12", true);
            bay.Add("Type-12", true);
            bay.Add("Boltstrike", false);
            var full = new DebugBotDetailSnap
            {
                Id = 7,
                CargoHomeBound = true,
                Delivery = new DebugDeliveryRow { AircraftId = 7, Kind = LogisticsNeedKind.AirbaseAd, Destination = "North", Stage = DeliveryStage.Unloading, Left = 3, Full = 4 },
            };
            full.Cargo.Add(bay);
            full.Threats.Add("Scythe");
            Assert.True(DebugNetCodec.TryDecodeBotDetail(DebugNetCodec.EncodeBotDetail(full), out DebugBotDetailSnap f));
            Assert.True(f.CargoHomeBound);
            Assert.Equal(DeliveryStage.Unloading, f.Delivery.Stage);
            Assert.Equal("North", f.Delivery.Destination);
            Assert.True(float.IsNaN(f.Delivery.DistanceMeters));
            DebugCargoBay b = Assert.Single(f.Cargo);
            Assert.Equal(130000f, b.MassLimit);
            Assert.Equal(2, b.Items.Count);
            Assert.Equal(2, b.Items[0].Count);
            Assert.True(b.Items[0].MustLand);
            Assert.Equal("Boltstrike", b.Items[1].Name);
            Assert.Single(f.Threats);

            Assert.True(DebugNetCodec.TryDecodeBotDetail(DebugNetCodec.EncodeBotDetail(new DebugBotDetailSnap { Id = 8 }), out DebugBotDetailSnap none));
            Assert.Null(none.Delivery);
            Assert.Empty(none.Cargo);
        }

        [Fact]
        public void Logistics_FullSnapshot_RoundTrips_AndFitsOneMessage()
        {
            var rnd = new Random(1);
            var snap = new DebugLogisticsSnap
            {
                ActiveFaction = "Boscali", Factions = { "Boscali", "Primeva" }, On = true, Surveyed = true, Stance = LogisticsStance.Defensive,
                StanceScore = -0.4f, StanceFrom = new StanceInput { MaxPressure = 0.9f, BarrenShare = 0.25f, CaptureTarget = true, Budget = -0.4f },
                GroundDeliveries = 5, Hidden = 2, ForMap = true,
            };
            for (int i = 0; i < 32; i++)
            {
                snap.Bases.Add(new DebugAirbaseRow
                {
                    Key = "airbase_" + rnd.Next(), Importance = BaseImportance.Major, RunwayMeters = 2400f + i, MainBase = i == 0, Falling = i == 1, Barren = i == 2,
                    Pressure = (float)rnd.NextDouble(), Seen = new PressureInput { EnemyGround = 1, EnemyAircraft = 2, EnemyMissiles = 3, DamagedBuildings = 4, LostAd = 5 },
                    Standing = new AdCounts { Intercept = 1, Mid = 2, Long = 3, Vehicles = 4 }, Missing = new AdCounts { Long = 1, Vehicles = 1 },
                    Near = new AdCounts { Intercept = 5, Vehicles = 5 }, Inbound = new AdCounts { Intercept = 6, Mid = 7, Vehicles = 13 },
                    PosX = (float)rnd.NextDouble(), PosZ = (float)rnd.NextDouble(), HasAmmo = true, InboundPlanes = 1, GroundOnTheWay = true, GapSeconds = 12f + i,
                });
            }
            for (int i = 0; i < 48; i++)
            {
                snap.Needs.Add(new DebugNeedRow
                {
                    Id = rnd.Next(), Base = snap.Bases[i % 32].Key, Kind = LogisticsNeedKind.AirbaseAd, Cargo = CargoKind.AirDefence, Detail = "Long",
                    BasePriority = (float)rnd.NextDouble(), Priority = (float)rnd.NextDouble(), Weight = "x1.2 main_base", PosX = (float)rnd.NextDouble(), PosZ = i, Desired = 2, Covered = 1, Assigned = true, GroundOnly = true,
                });
            }
            for (int i = 0; i < 24; i++)
            {
                snap.Air.Add(new DebugDeliveryRow
                {
                    AircraftId = (uint)rnd.Next(), Airframe = "C-75 Mercator", NeedId = i, Destination = snap.Bases[i].Key, Method = "land at " + snap.Bases[i].Key + " and unload",
                    Stage = DeliveryStage.Taxiing, DistanceMeters = (float)rnd.NextDouble(), Load = "Logistics:Stratolance R9 Launcher+Radar Truck+Boltstrike+Type-12+Munitions Truck", Left = 4, Full = 5,
                    PosX = (float)rnd.NextDouble(), PosZ = (float)rnd.NextDouble(), TargetX = (float)rnd.NextDouble(), TargetZ = i,
                });
            }
            snap.Air.Add(new DebugDeliveryRow { NeedId = 99 });
            for (int i = 0; i < 32; i++)
            {
                snap.Ground.Add(new DebugGroundRow
                {
                    VehicleId = (uint)rnd.Next(), Kind = LogisticsNeedKind.LandSupply, PosX = (float)rnd.NextDouble(), PosZ = (float)rnd.NextDouble(),
                    TargetX = (float)rnd.NextDouble(), TargetZ = i,
                });
            }
            byte[] data = DebugNetCodec.EncodeLogistics(snap);
            Assert.True(data.Length < NetCodec.MaxBytes, "got " + data.Length);
            Assert.True(DebugNetCodec.TryDecodeLogistics(data, out DebugLogisticsSnap d));
            Assert.Equal(LogisticsStance.Defensive, d.Stance);
            Assert.Equal(-0.4f, d.StanceFrom.Budget);
            Assert.True(d.StanceFrom.CaptureTarget);
            Assert.Equal(2, d.Hidden);
            Assert.Equal(32, d.Bases.Count);
            Assert.Equal(48, d.Needs.Count);
            Assert.Equal(25, d.Air.Count);
            Assert.True(d.ForMap);
            Assert.False(d.ForTab);
            Assert.Equal(snap.Bases[31].PosZ, d.Bases[31].PosZ);
            Assert.Equal(snap.Bases[31].Near, d.Bases[31].Near);
            Assert.Equal(snap.Bases[31].Inbound, d.Bases[31].Inbound);
            Assert.Equal(47f, d.Needs[47].PosZ);
            Assert.Equal(snap.Air[23].PosX, d.Air[23].PosX);
            Assert.Equal(23f, d.Air[23].TargetZ);
            Assert.True(float.IsNaN(d.Air[24].PosX));
            Assert.Equal(32, d.Ground.Count);
            Assert.Equal(snap.Ground[31].VehicleId, d.Ground[31].VehicleId);
            Assert.Equal(LogisticsNeedKind.LandSupply, d.Ground[31].Kind);
            Assert.Equal(31f, d.Ground[31].TargetZ);
            Assert.True(d.Bases[1].Falling);
            Assert.Equal(5, d.Bases[31].Seen.LostAd);
            Assert.Equal(3, d.Bases[31].Standing.Long);
            Assert.Equal(1, d.Bases[31].Missing.Long);
            Assert.Equal(43f, d.Bases[31].GapSeconds);
            Assert.Equal(snap.Needs[47].Priority, d.Needs[47].Priority);
            Assert.True(d.Needs[47].GroundOnly);
            Assert.Equal(snap.Air[23].AircraftId, d.Air[23].AircraftId);
            Assert.Equal(5, d.Air[23].Full);
        }

        [Fact]
        public void RiskGrid_128x128_Compresses_Compactly_And_RoundTrips()
        {
            int n = DebugRiskGridSnap.GridSize * DebugRiskGridSnap.GridSize;
            var cells = new byte[n];
            for (int y = 40; y < 80; y++)
            {
                for (int x = 40; x < 80; x++)
                {
                    cells[y * DebugRiskGridSnap.GridSize + x] = (byte)((x + y) & 0xFF);
                }
            }
            var grid = new DebugRiskGridSnap
            {
                ActiveFaction = "Boscali",
                Factions = { "Boscali", "Primeva" },
                Band = 1,
                Layer = 0,
                ServerKnowledge = 0,
                SurfaceRadarCount = 7,
                AirRadarCount = 2,
                AirThreatCount = 4,
                MinX = -40000f,
                MaxX = 40000f,
                MinZ = -40000f,
                MaxZ = 40000f,
                Version = 12,
                Cells = cells,
            };

            byte[] data = DebugNetCodec.EncodeRiskGrid(grid);
            Assert.True(data.Length < 4096, "Compressed 128x128 heatmap should be compact, got " + data.Length);
            Assert.True(DebugNetCodec.TryDecodeRiskGrid(data, out DebugRiskGridSnap dec));
            Assert.Equal("Boscali", dec.ActiveFaction);
            Assert.Equal(7, dec.SurfaceRadarCount);
            Assert.Equal(n, dec.Cells.Length);
            Assert.Equal(cells[55 * DebugRiskGridSnap.GridSize + 55], dec.Cells[55 * DebugRiskGridSnap.GridSize + 55]);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void Director_KeepsItsAudience(bool forTab, bool forMap)
        {
            byte[] data = DebugNetCodec.EncodeDirector(new DebugDirectorSnap { ForTab = forTab, ForMap = forMap, ActiveFaction = "Boscali" });
            Assert.True(DebugNetCodec.TryDecodeDirector(data, out DebugDirectorSnap dec));
            Assert.Equal(forTab, dec.ForTab);
            Assert.Equal(forMap, dec.ForMap);
            Assert.Equal("Boscali", dec.ActiveFaction);
        }

        [Fact]
        public void RiskGrid_Empty_RoundTrips_WithoutCells()
        {
            byte[] data = DebugNetCodec.EncodeRiskGrid(new DebugRiskGridSnap { ActiveFaction = "Primeva", Factions = { "Boscali", "Primeva" } });
            Assert.True(DebugNetCodec.TryDecodeRiskGrid(data, out DebugRiskGridSnap dec));
            Assert.Equal("Primeva", dec.ActiveFaction);
            Assert.Equal(2, dec.Factions.Count);
            Assert.Empty(dec.Cells);
        }

        [Fact]
        public void System_Bookmarks_RoundTrip_AndFitTheMessage()
        {
            Assert.True(DebugNetCodec.TryDecodeSystem(DebugNetCodec.EncodeSystem(new DebugSystemSnap()), out DebugSystemSnap none));
            Assert.Empty(none.Bookmarks);
            Assert.Equal(0, none.BookmarkCount);

            var rng = new Random(91);
            string Text(int length)
            {
                var c = new char[length];
                for (int i = 0; i < length; i++) c[i] = (char)rng.Next(0x400, 0x4FF); // hardly compresses
                return new string(c);
            }
            var sys = new DebugSystemSnap { BookmarkCount = 42 };
            for (int i = 0; i < BookmarkBook.ShownRows; i++)
            {
                sys.Bookmarks.Add(new BookmarkRow { Number = 42 - i, Time = 1078.25 + i, UnitId = 4860, Label = Text(64), Faction = Text(32), Order = Text(32), Mode = Text(32), By = Text(64) });
            }
            byte[] data = DebugNetCodec.EncodeSystem(sys);
            Assert.True(data.Length <= NetCodec.MaxBytes, "bytes: " + data.Length);
            Assert.True(DebugNetCodec.TryDecodeSystem(data, out DebugSystemSnap got));
            Assert.Equal(42, got.BookmarkCount);
            Assert.Equal(BookmarkBook.ShownRows, got.Bookmarks.Count);
            BookmarkRow a = sys.Bookmarks[3], b = got.Bookmarks[3];
            Assert.Equal((a.Number, a.Time, a.UnitId, a.Label), (b.Number, b.Time, b.UnitId, b.Label));
            Assert.Equal((a.Faction, a.Order, a.Mode, a.By), (b.Faction, b.Order, b.Mode, b.By));
        }

        [Fact]
        public void Rejects_Truncated_And_Mismatched_Kinds()
        {
            byte[] ack = DebugNetCodec.EncodeAck("ok");
            Assert.False(DebugNetCodec.TryDecodeSub(ack, out _));
            Assert.False(DebugNetCodec.TryDecodeDirector(ack, out _));

            byte[] sys = DebugNetCodec.EncodeSystem(new DebugSystemSnap { Mission = "Test" });
            byte[] cut = new byte[sys.Length - 4];
            Array.Copy(sys, cut, cut.Length);
            Assert.False(DebugNetCodec.TryDecodeSystem(cut, out _));
        }
    }
}
