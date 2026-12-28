using System;
using Nucleus.Core;
using Nucleus.Pure.Net;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.Net
{
    /// <summary>
    /// Pure-client store for remote Nucleus server debug snapshots, on-demand subscription heartbeats,
    /// and remote Bookmark / DumpRecorder commands.
    /// </summary>
    internal static class ClientDebugState
    {
        private const float KeepaliveSeconds = 4f;

        private static bool _hooked;
        private static DebugSubPayload _desired = new DebugSubPayload();
        private static DebugSubPayload _lastSent;
        private static float _nextKeepalive;

        /// <summary>Director snapshot of the debug tabs' faction.</summary>
        public static DebugDirectorSnap Director { get; private set; }
        /// <summary>Director snapshot of the map overlay's faction (the same object when both show one faction).</summary>
        public static DebugDirectorSnap DirectorMap { get; private set; }
        public static DebugEconomySnap Economy { get; private set; }
        /// <summary>Logistics of the tab's faction.</summary>
        public static DebugLogisticsSnap Logistics { get; private set; }
        /// <summary>Logistics of the map overlay's faction (the same object when both show one faction).</summary>
        public static DebugLogisticsSnap LogisticsMap { get; private set; }
        public static DebugBotsSnap Bots { get; private set; }
        public static DebugBotDetailSnap BotDetail { get; private set; }
        public static DebugRiskGridSnap RiskGrid { get; private set; }
        public static DebugSystemSnap System { get; private set; }

        public static int RiskGridSequence { get; private set; }
        public static Action<string> OnAck;

        public static bool ConnectedToNucleus => NucleusNet.ServerWelcome != null;
        public static bool Allowed => NucleusNet.ServerWelcome != null && NucleusNet.ServerWelcome.DebugAllowed;
        public static string ServerVersion => NucleusNet.ServerWelcome != null ? NucleusNet.ServerWelcome.ModVersion : "";

        public static void EnsureHooked()
        {
            if (_hooked)
            {
                return;
            }
            _hooked = true;
            NucleusNet.Received += OnClientMessage;
        }

        public static void ClearSnapshots()
        {
            Director = null;
            DirectorMap = null;
            Economy = null;
            Logistics = null;
            LogisticsMap = null;
            Bots = null;
            BotDetail = null;
            RiskGrid = null;
            System = null;
            RiskGridSequence++;
        }

        public static void Reset()
        {
            ClearSnapshots();
            _desired = new DebugSubPayload();
            _lastSent = null;
            _nextKeepalive = 0f;
        }

        /// <summary>Updated each frame by DebugOverlay / map overlays to declare what streams the client currently views.</summary>
        public static void SetDesired(DebugSubFlags flags, string faction, string mapFaction, uint selectedBotId, byte riskBand, byte riskLayer, bool allRoutes)
        {
            _desired.Flags = flags;
            _desired.Faction = faction ?? "";
            _desired.MapFaction = mapFaction ?? "";
            _desired.SelectedBotId = selectedBotId;
            _desired.RiskBand = riskBand;
            _desired.RiskLayer = riskLayer;
            _desired.AllRoutes = allRoutes;
        }

        public static void Tick()
        {
            EnsureHooked();
            if (!NetRole.IsPureClient || !Allowed)
            {
                _lastSent = null;
                return;
            }

            float now = Time.unscaledTime;
            bool changed = _lastSent == null
                || _lastSent.Flags != _desired.Flags
                || !string.Equals(_lastSent.Faction, _desired.Faction, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(_lastSent.MapFaction, _desired.MapFaction, StringComparison.OrdinalIgnoreCase)
                || _lastSent.SelectedBotId != _desired.SelectedBotId
                || _lastSent.RiskBand != _desired.RiskBand
                || _lastSent.RiskLayer != _desired.RiskLayer
                || _lastSent.AllRoutes != _desired.AllRoutes;

            bool keepalive = _desired.Flags != DebugSubFlags.None && now >= _nextKeepalive;
            if (!changed && !keepalive)
            {
                return;
            }

            _nextKeepalive = now + KeepaliveSeconds;
            _lastSent = new DebugSubPayload
            {
                Flags = _desired.Flags,
                Faction = _desired.Faction,
                MapFaction = _desired.MapFaction,
                SelectedBotId = _desired.SelectedBotId,
                RiskBand = _desired.RiskBand,
                RiskLayer = _desired.RiskLayer,
                AllRoutes = _desired.AllRoutes,
            };
            NucleusNet.SendToServer(DebugNetCodec.EncodeSub(_lastSent));
        }

        public static bool SendBookmark(uint selectedBotId)
        {
            if (!NetRole.IsPureClient || !Allowed)
            {
                return false;
            }
            return NucleusNet.SendToServer(DebugNetCodec.EncodeCmd(new DebugCmdPayload
            {
                Kind = DebugCmdKind.Bookmark,
                SelectedBotId = selectedBotId,
            }));
        }

        public static bool SendDumpRecorder(uint selectedBotId)
        {
            if (!NetRole.IsPureClient || !Allowed)
            {
                return false;
            }
            return NucleusNet.SendToServer(DebugNetCodec.EncodeCmd(new DebugCmdPayload
            {
                Kind = DebugCmdKind.DumpRecorder,
                SelectedBotId = selectedBotId,
            }));
        }

        public static DebugBotRow FindBotRow(uint id)
        {
            DebugBotsSnap snap = Bots;
            if (snap == null || id == 0)
            {
                return null;
            }
            for (int i = 0; i < snap.Rows.Count; i++)
            {
                if (snap.Rows[i].Id == id)
                {
                    return snap.Rows[i];
                }
            }
            return null;
        }

        private static void OnClientMessage(byte[] data)
        {
            if (!NetCodec.TryHeader(data, out NetKind kind, out _, out _))
            {
                return;
            }
            switch (kind)
            {
                case NetKind.DebugDirector:
                    if (DebugNetCodec.TryDecodeDirector(data, out DebugDirectorSnap dir))
                    {
                        if (dir.ForTab)
                        {
                            Director = dir;
                        }
                        if (dir.ForMap)
                        {
                            DirectorMap = dir;
                        }
                    }
                    break;
                case NetKind.DebugEconomy:
                    if (DebugNetCodec.TryDecodeEconomy(data, out DebugEconomySnap eco))
                    {
                        Economy = eco;
                    }
                    break;
                case NetKind.DebugLogistics:
                    if (DebugNetCodec.TryDecodeLogistics(data, out DebugLogisticsSnap logi))
                    {
                        if (logi.ForTab)
                        {
                            Logistics = logi;
                        }
                        if (logi.ForMap)
                        {
                            LogisticsMap = logi;
                        }
                    }
                    break;
                case NetKind.DebugBots:
                    if (DebugNetCodec.TryDecodeBots(data, out DebugBotsSnap bots))
                    {
                        Bots = bots;
                    }
                    break;
                case NetKind.DebugBotDetail:
                    if (DebugNetCodec.TryDecodeBotDetail(data, out DebugBotDetailSnap detail))
                    {
                        BotDetail = detail;
                    }
                    break;
                case NetKind.DebugRiskGrid:
                    if (DebugNetCodec.TryDecodeRiskGrid(data, out DebugRiskGridSnap risk))
                    {
                        RiskGrid = risk;
                        RiskGridSequence++;
                    }
                    break;
                case NetKind.DebugSystem:
                    if (DebugNetCodec.TryDecodeSystem(data, out DebugSystemSnap sys))
                    {
                        System = sys;
                    }
                    break;
                case NetKind.DebugAck:
                    if (DebugNetCodec.TryDecodeAck(data, out DebugAckPayload ack) && !string.IsNullOrEmpty(ack.Message))
                    {
                        OnAck?.Invoke(ack.Message);
                    }
                    break;
            }
        }
    }
}
