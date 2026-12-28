using System;
using System.Collections.Generic;
using Mirage;
using Mirage.Serialization;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Net;
using NuclearOption.Networking;
using UnityEngine;

namespace Nucleus.Net
{
    /// <summary>The mod's one Mirage message: an opaque payload encoded by <see cref="NetCodec"/> (no weaver: serializers set by hand).</summary>
    public struct NucleusNetMsg
    {
        public byte[] Data;
    }

    /// <summary>Which side of the network this process is (checked live, the game switches roles between missions).</summary>
    internal static class NetRole
    {
        /// <summary>This process runs the AI: singleplayer, menus, a host, a dedicated or headless server.</summary>
        public static bool IsServer
        {
            get
            {
                if (!NetworkManagerNuclearOption.IsLoaded)
                {
                    return true;
                }
                NetworkServer server = NetworkManagerNuclearOption.i.Server;
                if (server != null && server.Active)
                {
                    return true;
                }
                NetworkClient client = NetworkManagerNuclearOption.i.Client;
                return client == null || !client.Active;
            }
        }

        /// <summary>A client connected to someone else's server: the AI runs there, never here.</summary>
        public static bool IsPureClient => !IsServer;

        public static string Describe()
        {
            if (!NetworkManagerNuclearOption.IsLoaded)
            {
                return "offline";
            }
            NetworkServer server = NetworkManagerNuclearOption.i.Server;
            if (server != null && server.Active)
            {
                return server.IsHost ? "host" : "server";
            }
            NetworkClient client = NetworkManagerNuclearOption.i.Client;
            return client != null && client.Active ? "client" : "offline";
        }
    }

    /// <summary>
    /// ROADMAP phase 8 (host + client): the mod's handshake. Design (TECHSPEC §6, vanilla-ai-map "Mirage messages"):
    /// <list type="bullet">
    /// <item>one message type, registered on each new <c>MessageHandler</c> (Mirage recreates it on every server / client start);</item>
    /// <item>the client speaks first: <c>Hello</c> once after it is authenticated (a vanilla server pays one unknown-message error,
    /// 60 of its 200 error tokens for this player, refilled at 50 / s: no disconnect); once welcomed it repeats the hello every
    /// <see cref="PeerPolicy.HelloRepeatSeconds"/>, so a server that lost its peers (handshake switched off and on, plugin reload) finds
    /// them again;</item>
    /// <item>the server answers only peers that said hello (<c>Welcome</c>: protocol, the sensor rules in force for players) and sends
    /// a new <c>Welcome</c> when parity changes; a vanilla client never receives a mod message.</item>
    /// </list>
    /// Polled from <c>NucleusRunner.Update</c>: no subscription to Mirage events, so a ScriptEngine reload or a server restart simply
    /// registers again on the next frame.
    /// </summary>
    internal static class NucleusNet
    {
        private sealed class Peer
        {
            public string Name;
            public string Version;
            public float Since;
            public bool DebugAllowed;
            public bool WelcomeSent;
            public float NextReply;
            public readonly CommandLimiter Commands = new CommandLimiter();
        }

        private const float PruneSeconds = 1f;

        private static readonly Dictionary<INetworkPlayer, Peer> Peers = new Dictionary<INetworkPlayer, Peer>();
        /// <summary>Server: when each non-host player was first seen authenticated (for <c>Net.RequireMod</c> / vanilla logging).</summary>
        private static readonly Dictionary<INetworkPlayer, float> FirstSeen = new Dictionary<INetworkPlayer, float>();
        /// <summary>Server: vanilla clients already logged after <c>HelloTimeoutSeconds</c> when <c>Net.RequireMod</c> is off.</summary>
        private static readonly HashSet<INetworkPlayer> VanillaNoted = new HashSet<INetworkPlayer>();
        private static readonly List<INetworkPlayer> Scratch = new List<INetworkPlayer>();

        private static bool _serializers;
        private static MessageHandler _serverHandler;
        private static MessageHandler _clientHandler;
        private static bool _helloSent;
        private static float _nextHello;
        private static float _nextPrune;

        /// <summary>Client: the server's last <c>Welcome</c> (null: none yet, or a vanilla server).</summary>
        public static WelcomePayload ServerWelcome { get; private set; }

        public static int PeerCount => Peers.Count;

        /// <summary>Server: <paramref name="player"/> runs the mod with this protocol.</summary>
        public static bool IsModPeer(INetworkPlayer player) => player != null && Peers.ContainsKey(player);

        /// <summary>Called every frame.</summary>
        public static void Tick()
        {
            if (!NetworkManagerNuclearOption.IsLoaded)
            {
                if (_serverHandler != null || _clientHandler != null)
                {
                    ResetAll();
                }
                return;
            }
            NetworkManagerNuclearOption nm = NetworkManagerNuclearOption.i;
            if (nm == null)
            {
                return;
            }
            EnsureSerializers();
            TickServer(nm.Server);
            TickClient(nm.Client);
        }

        public static void ResetAll()
        {
            Peers.Clear();
            FirstSeen.Clear();
            VanillaNoted.Clear();
            _serverHandler = null;
            _clientHandler = null;
            _helloSent = false;
            ServerWelcome = null;
            ServerDebugPublisher.Reset();
            ClientDebugState.Reset();
        }

        // ---------------------------------------------------------------- server

        private static void TickServer(NetworkServer server)
        {
            bool active = server != null && server.Active && server.MessageHandler != null && NetConfig.On;
            if (!active)
            {
                if (_serverHandler != null)
                {
                    _serverHandler = null;
                    Peers.Clear();
                    FirstSeen.Clear();
                    VanillaNoted.Clear();
                    ServerDebugPublisher.Reset();
                    ModLog.Info(Subsystem.Net, "Server stopped (or Net.Handshake off): mod peers cleared.");
                }
                return;
            }
            if (!ReferenceEquals(server.MessageHandler, _serverHandler))
            {
                _serverHandler = server.MessageHandler;
                Peers.Clear();
                FirstSeen.Clear();
                VanillaNoted.Clear();
                // Our client speaks only once it is authenticated; Mirage disconnects a peer that sends earlier.
                Register(_serverHandler, OnServerMessage, allowUnauthenticated: false);
                ModLog.Info(Subsystem.Net, "Server started (" + NetRole.Describe() + "): handshake handler registered, protocol " + NetCodec.Protocol + ".");
            }
            float now = Time.unscaledTime;
            if (now < _nextPrune)
            {
                return;
            }
            _nextPrune = now + PruneSeconds;
            PrunePeers(server, now);
            foreach (KeyValuePair<INetworkPlayer, Peer> kv in Peers)
            {
                bool dbg = CanClientDebug(kv.Key);
                if (kv.Value.WelcomeSent && kv.Value.DebugAllowed != dbg)
                {
                    SendWelcome(kv.Key, kv.Value);
                }
            }
        }

        private static void PrunePeers(NetworkServer server, float now)
        {
            Scratch.Clear();
            foreach (INetworkPlayer p in Peers.Keys)
            {
                if (!p.IsConnected)
                {
                    Scratch.Add(p);
                }
            }
            foreach (INetworkPlayer p in Scratch)
            {
                Peer peer = Peers[p];
                Peers.Remove(p);
                ModLog.Info(Subsystem.Net, "Mod peer left: " + peer.Name + " (" + Peers.Count + " left).");
                Trace("peer_out", peer.Name, NetCodec.Protocol);
            }
            Scratch.Clear();
            foreach (INetworkPlayer p in FirstSeen.Keys)
            {
                if (!p.IsConnected)
                {
                    Scratch.Add(p);
                }
            }
            foreach (INetworkPlayer p in Scratch)
            {
                FirstSeen.Remove(p);
                VanillaNoted.Remove(p);
            }
            // Players that never said hello: noted, and refused only under Net.RequireMod.
            IReadOnlyList<INetworkPlayer> players = server.AuthenticatedPlayers;
            for (int i = 0; i < players.Count; i++)
            {
                INetworkPlayer p = players[i];
                if (p == null || p.IsHost || Peers.ContainsKey(p))
                {
                    continue;
                }
                if (!FirstSeen.TryGetValue(p, out float since))
                {
                    FirstSeen[p] = now;
                    continue;
                }
                if (now - since < NetConfig.HelloTimeoutSeconds.Value || !IsRefusable(p))
                {
                    continue;
                }
                string name = NameOf(p);
                if (!RequireMod)
                {
                    if (VanillaNoted.Add(p))
                    {
                        ModLog.Info(Subsystem.Net, "Vanilla client connected: " + name + " (no Nucleus hello within "
                            + NetConfig.HelloTimeoutSeconds.Value.ToString("0") + " s; allowed — server-only AI).");
                    }
                    continue;
                }
                ModLog.Warn(Subsystem.Net, "Refused " + name + ": no Nucleus hello within " + NetConfig.HelloTimeoutSeconds.Value.ToString("0")
                    + " s (Net.RequireMod).");
                Trace("refused", name, 0);
                FirstSeen.Remove(p);
                VanillaNoted.Remove(p);
                try
                {
                    p.Disconnect();
                }
                catch (Exception e)
                {
                    ModLog.Warn(Subsystem.Net, "Disconnect of " + name + " failed: " + e.GetType().Name + " " + e.Message);
                }
            }
        }

        /// <summary>A spectator or the dedicated server's own player has no aircraft: never refused, never counted for parity.</summary>
        private static bool IsRefusable(INetworkPlayer p) => !IsNonPlaying(p);

        /// <summary>The connection's player object is known and is not a <see cref="Player"/> (a spectator or the dedicated server's
        /// player). Before the player object exists a connection counts as a player (the safe side for parity).</summary>
        public static bool IsNonPlaying(INetworkPlayer p)
        {
            try
            {
                return !p.TryGetPlayer(out Player _) && p.TryGetPlayer(out BasePlayer _);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Counts non-host connected clients for Auto parity checks (spectators and dedicated server player do not count as vanilla).</summary>
        public static void CountRemotePlayers(NetworkServer server, out int remote, out int modded, out int vanilla)
        {
            remote = 0;
            modded = 0;
            vanilla = 0;
            if (server == null)
            {
                return;
            }
            foreach (INetworkPlayer player in server.AllPlayers)
            {
                if (player == null || player.IsHost)
                {
                    continue;
                }
                remote++;
                if (IsModPeer(player))
                {
                    modded++;
                }
                else if (!IsNonPlaying(player))
                {
                    vanilla++;
                }
            }
        }

        private static void OnServerMessage(INetworkPlayer player, NucleusNetMsg msg)
        {
            // The Mirage handler stays registered while Net.Handshake is off.
            if (player == null || player.IsHost || !NetConfig.On)
            {
                return;
            }
            if (!NetCodec.TryHeader(msg.Data, out NetKind kind, out ushort protocol, out _))
            {
                if (protocol != 0 && protocol != NetCodec.Protocol)
                {
                    string who = NameOf(player);
                    ModLog.Warn(Subsystem.Net, who + " runs another Nucleus protocol (" + protocol + ", here " + NetCodec.Protocol
                        + "): treated as a vanilla client.");
                    Trace("mismatch", who, protocol);
                }
                return;
            }
            if (kind != NetKind.Hello)
            {
                if (Peers.ContainsKey(player))
                {
                    try
                    {
                        ServerMessage?.Invoke(player, kind, msg.Data);
                    }
                    catch (Exception e)
                    {
                        PatchGuard.Report("NucleusNet.ServerMessage", e);
                    }
                }
                return;
            }
            if (!NetCodec.TryHello(msg.Data, out HelloPayload hello))
            {
                return;
            }
            if (Peers.TryGetValue(player, out Peer known))
            {
                // A repeated hello. The client may have lost its welcome (its own handshake switched off and on), so answer it.
                float now = Time.unscaledTime;
                if (now >= known.NextReply)
                {
                    known.NextReply = now + PeerPolicy.WelcomeReplyMinSeconds;
                    SendWelcome(player, known, quiet: true);
                }
                return;
            }
            var peer = new Peer { Name = NameOf(player), Version = hello.ModVersion, Since = Time.unscaledTime };
            Peers[player] = peer;
            FirstSeen.Remove(player);
            VanillaNoted.Remove(player);
            ModLog.Info(Subsystem.Net, "Hello from " + peer.Name + ": Nucleus " + peer.Version + ", protocol " + hello.Protocol
                + (peer.Version == ModInfo.Version ? "" : " (version differs from the host's " + ModInfo.Version + ")") + "; mod peers "
                + Peers.Count + ".");
            Trace("hello", peer.Name, hello.Protocol);
            SendWelcome(player, peer);
            try
            {
                PeerHello?.Invoke(player);
            }
            catch (Exception e)
            {
                PatchGuard.Report("NucleusNet.PeerHello", e);
            }
        }

        /// <summary>Vanilla clients are refused only when <c>Net.RequireMod</c> is explicitly enabled.</summary>
        public static bool RequireMod => NetConfig.RequireMod.Value;

        /// <summary>Server: a client said hello and was welcomed.</summary>
        public static event Action<INetworkPlayer> PeerHello;

        /// <summary>Server: a welcomed mod client sent a non-Hello mod message (e.g. DebugSub, DebugCmd).</summary>
        public static event Action<INetworkPlayer, NetKind, byte[]> ServerMessage;

        /// <summary>Server: whether <paramref name="player"/> is permitted to receive live debug snapshots and run remote debug commands.</summary>
        public static bool CanClientDebug(INetworkPlayer player)
        {
            if (player == null || !Peers.ContainsKey(player) || NetConfig.ClientDebug == null)
            {
                return false;
            }
            switch (NetConfig.ClientDebug.Value)
            {
                case ClientDebugMode.All:
                    return true;
                case ClientDebugMode.Spectators:
                    return IsNonPlaying(player);
                default:
                    return false;
            }
        }

        /// <summary>Server: the command limit of a connected mod peer (null: not a mod peer). It lives as long as the connection.</summary>
        public static CommandLimiter CommandsOf(INetworkPlayer player)
        {
            return player != null && Peers.TryGetValue(player, out Peer peer) ? peer.Commands : null;
        }

        /// <summary>Server: display name of a connected mod peer.</summary>
        public static string NameOfPeer(INetworkPlayer player)
        {
            return player != null && Peers.TryGetValue(player, out Peer peer) ? peer.Name : NameOf(player);
        }

        /// <summary>Server: sends a mod message to every peer that said hello (never to a vanilla client). Returns the count.</summary>
        public static int SendToModPeers(byte[] data)
        {
            int n = 0;
            foreach (KeyValuePair<INetworkPlayer, Peer> kv in Peers)
            {
                if (SendTo(kv.Key, data))
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>Server: sends a mod message to one peer that said hello.</summary>
        public static bool SendTo(INetworkPlayer player, byte[] data)
        {
            if (player == null || !Peers.ContainsKey(player) || !player.IsConnected)
            {
                return false;
            }
            try
            {
                player.Send(new NucleusNetMsg { Data = data });
                return true;
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Net, "Send to " + Peers[player].Name + " failed: " + e.GetType().Name + " " + e.Message);
                return false;
            }
        }

        private static void SendWelcome(INetworkPlayer player, Peer peer, bool quiet = false)
        {
            bool debugAllowed = CanClientDebug(player);
            var w = new WelcomePayload
            {
                ModVersion = ModInfo.Version,
                Protocol = NetCodec.Protocol,
                DebugAllowed = debugAllowed,
            };
            try
            {
                player.Send(new NucleusNetMsg { Data = NetCodec.Welcome(w) });
                peer.WelcomeSent = true;
                peer.DebugAllowed = debugAllowed;
                if (!quiet)
                {
                    ModLog.Info(Subsystem.Net, "Welcome to " + peer.Name + ": clientDebug " + (w.DebugAllowed ? "on" : "off") + ".");
                    Trace("welcome", peer.Name, NetCodec.Protocol);
                }
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Net, "Welcome to " + peer.Name + " failed: " + e.GetType().Name + " " + e.Message);
            }
        }

        // ---------------------------------------------------------------- client

        private static void TickClient(NetworkClient client)
        {
            bool active = client != null && client.Active && !client.IsHost && client.MessageHandler != null && NetConfig.On;
            if (!active)
            {
                if (_clientHandler != null)
                {
                    _clientHandler = null;
                    _helloSent = false;
                    if (ServerWelcome != null)
                    {
                        ModLog.Info(Subsystem.Net, "Disconnected: the server's sensor rules dropped (vanilla).");
                    }
                    ServerWelcome = null;
                    ClientDebugState.Reset();
                }
                return;
            }
            if (!ReferenceEquals(client.MessageHandler, _clientHandler))
            {
                _clientHandler = client.MessageHandler;
                _helloSent = false;
                ServerWelcome = null;
                Register(_clientHandler, OnClientMessage, allowUnauthenticated: true);
            }
            float now = Time.unscaledTime;
            if (!PeerPolicy.HelloDue(_helloSent, ServerWelcome != null, now, _nextHello))
            {
                return;
            }
            INetworkPlayer self = client.Player;
            if (self == null || !client.IsConnected || !self.IsAuthenticated)
            {
                return;
            }
            bool repeat = _helloSent;
            _helloSent = true; // also after an error: do not retry every frame
            _nextHello = now + PeerPolicy.HelloRepeatSeconds;
            try
            {
                client.Send(new NucleusNetMsg { Data = NetCodec.Hello(ModInfo.Version) });
                if (repeat)
                {
                    return;
                }
                ModLog.Info(Subsystem.Net, "Client: hello sent (Nucleus " + ModInfo.Version + ", protocol " + NetCodec.Protocol
                    + "). No welcome = a vanilla server or one without the mod: vanilla sensors.");
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Net, "Hello failed: " + e.GetType().Name + " " + e.Message);
            }
        }

        /// <summary>Client: sends a mod message to the server, once it has welcomed us (never to a vanilla server).</summary>
        public static bool SendToServer(byte[] data)
        {
            if (ServerWelcome == null || !NetworkManagerNuclearOption.IsLoaded)
            {
                return false;
            }
            NetworkClient client = NetworkManagerNuclearOption.i.Client;
            if (client == null || !client.Active || client.IsHost || !client.IsConnected)
            {
                return false;
            }
            try
            {
                client.Send(new NucleusNetMsg { Data = data });
                return true;
            }
            catch (Exception e)
            {
                ModLog.Warn(Subsystem.Net, "Send to the server failed: " + e.GetType().Name + " " + e.Message);
                return false;
            }
        }

        private static void OnClientMessage(INetworkPlayer player, NucleusNetMsg msg)
        {
            if (!NetCodec.TryWelcome(msg.Data, out WelcomePayload w))
            {
                // Other kinds go to whoever listens (none since 0.16.0: the phase 9 objectives are shelved).
                Received?.Invoke(msg.Data);
                return;
            }
            bool changed = ServerWelcome == null || ServerWelcome.DebugAllowed != w.DebugAllowed;
            ServerWelcome = w;
            if (changed)
            {
                ModLog.Info(Subsystem.Net, "Welcome from the server (Nucleus " + w.ModVersion + "): clientDebug " + (w.DebugAllowed ? "on" : "off") + ".");
            }
            if (!w.DebugAllowed)
            {
                ClientDebugState.ClearSnapshots();
            }
        }

        /// <summary>Client: a mod message other than <c>Welcome</c>.</summary>
        public static event Action<byte[]> Received;

        // ---------------------------------------------------------------- plumbing

        private static void Register(MessageHandler handler, MessageDelegateWithPlayer<NucleusNetMsg> callback, bool allowUnauthenticated)
        {
            ((IMessageReceiver)handler).RegisterHandler(callback, allowUnauthenticated);
        }

        private static void EnsureSerializers()
        {
            if (_serializers)
            {
                return;
            }
            _serializers = true;
            Writer<NucleusNetMsg>.Write = (w, m) => w.WriteBytesAndSize(m.Data);
            Reader<NucleusNetMsg>.Read = r => new NucleusNetMsg { Data = r.ReadBytesAndSize(NetCodec.MaxBytes) };
            int id = MessagePacker.GetId<NucleusNetMsg>();
            try
            {
                MessagePacker.RegisterMessage<NucleusNetMsg>();
                ModLog.Info(Subsystem.Net, "Message " + typeof(NucleusNetMsg).FullName + " registered, id " + id + ".");
            }
            catch (ArgumentException e)
            {
                // Same id as another type: a ScriptEngine reload of this assembly (same name, new type) is harmless; a game message is not.
                bool reload = MessagePacker.MessageTypes.TryGetValue(id, out Type other) && other.FullName == typeof(NucleusNetMsg).FullName;
                if (reload)
                {
                    ModLog.Info(Subsystem.Net, "Message id " + id + " already registered by an earlier load of the mod (reload).");
                }
                else
                {
                    ModLog.Error(Subsystem.Net, "Message id collision: " + e.Message);
                }
            }
        }

        private static string NameOf(INetworkPlayer p)
        {
            try
            {
                if (p.TryGetPlayer(out BasePlayer bp) && bp != null)
                {
                    return bp.ToString();
                }
                return p.ToString();
            }
            catch (Exception)
            {
                return "?";
            }
        }

        private static void Trace(string ev, string player, int protocol)
        {
            int players = 0;
            try
            {
                NetworkServer server = NetworkManagerNuclearOption.i.Server;
                if (server != null && server.Active)
                {
                    foreach (INetworkPlayer p in server.AllPlayers)
                    {
                        if (p != null && !p.IsHost)
                        {
                            players++;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // trace only
            }
            var e = TraceEvent.Of(Subsystem.Net, TraceKind.Net);
            e.A = ev;
            e.B = player;
            e.I0 = protocol;
            e.I1 = Peers.Count;
            e.F0 = 0f;
            e.F1 = players;
            TraceLog.Emit(ref e, null);
        }
    }
}
