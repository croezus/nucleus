using System;
using System.IO;
using System.Text;

namespace Nucleus.Pure.Net
{
    /// <summary>Kinds of the mod's one network message (TECHSPEC §6: one message, a type byte, a protocol version, a hello handshake).</summary>
    public enum NetKind : byte
    {
        None = 0,
        /// <summary>Client → server, once after authentication: "this client runs the mod".</summary>
        Hello = 1,
        /// <summary>Server → a client that said hello: the server runs the mod, and the rules it applies.</summary>
        Welcome = 2,
        /// <summary>Client → server: active debug UI / map overlay subscription mask and filters.</summary>
        DebugSub = 3,
        /// <summary>Client → server: remote debug action (Bookmark or DumpRecorder).</summary>
        DebugCmd = 4,
        /// <summary>Server → client: AI Director + Logistics + Map packages/requests snapshot.</summary>
        DebugDirector = 5,
        /// <summary>Server → client: AI Director Economy tab snapshot.</summary>
        DebugEconomy = 6,
        /// <summary>Server → client: Fleet bots roster + optional active A* routes.</summary>
        DebugBots = 7,
        /// <summary>Server → client: Deep inspector snapshot for one selected bot.</summary>
        DebugBotDetail = 8,
        /// <summary>Server → client: Quantized 128×128 RiskMap heatmap tile + radar counts.</summary>
        DebugRiskGrid = 9,
        /// <summary>Server → client: Server System tab (perf, trace, session, patchguard).</summary>
        DebugSystem = 10,
        /// <summary>Server → client: Short toast confirmation for remote debug commands.</summary>
        DebugAck = 11,
        /// <summary>Server → client: Logistics tab snapshot (airbase assessment, needs, deliveries).</summary>
        DebugLogistics = 12,
    }

    public sealed class HelloPayload
    {
        public string ModVersion = "";
        public ushort Protocol;
    }

    public sealed class WelcomePayload
    {
        public string ModVersion = "";
        public ushort Protocol;
        /// <summary>Whether this client is permitted to subscribe to live server debug snapshots and remote debug commands.</summary>
        public bool DebugAllowed;
    }

    /// <summary>
    /// Encoding of the mod's network payloads. Wire format: magic "NUCL" (4 bytes), protocol (ushort), kind (byte), body. A message with
    /// a wrong magic, an unknown kind or a different protocol is rejected (a peer with another mod version keeps vanilla behaviour).
    /// Pure: <see cref="BinaryWriter"/> only, little-endian, strings as UTF-8 with a length prefix.
    /// </summary>
    public static class NetCodec
    {
        public const uint Magic = 0x4C43554E; // "NUCL" little-endian
        public const ushort Protocol = 17; // 17 = air defence near and inbound per airbase in the logistics snapshot; 16 = G-LOC reserve in the bot detail; 15 = positions and road deliveries in the logistics snapshot, for the map; 14 = bookmarks in the system snapshot; 13 = logistics snapshot, cargo and delivery in the bot detail; 12 = package slots and operations in the director snapshot; 11 = radar, enemy datalink and original sortie in the bot detail; 10 = flares and capacitor in the bot detail; 9 = five altitude bands (band numbers moved); 8 = brain mode Navigate added (mode numbers moved); 7 = separate tab and map factions in the debug subscription (6: server-only AI)
        /// <summary>Longest payload accepted.</summary>
        public const int MaxBytes = 32 * 1024;

        public static byte[] Hello(string modVersion)
        {
            return Build(NetKind.Hello, w => w.Write(modVersion ?? ""));
        }

        public static byte[] Welcome(WelcomePayload p)
        {
            return Build(NetKind.Welcome, w =>
            {
                w.Write(p.ModVersion ?? "");
                w.Write(p.DebugAllowed);
            });
        }

        /// <summary>Reads the header. False for a foreign or malformed message, or another protocol (<paramref name="protocol"/> is set
        /// whenever the magic matched, so the caller can report a version mismatch).</summary>
        public static bool TryHeader(byte[] data, out NetKind kind, out ushort protocol, out int bodyOffset)
        {
            kind = NetKind.None;
            protocol = 0;
            bodyOffset = 0;
            if (data == null || data.Length < 7 || data.Length > MaxBytes)
            {
                return false;
            }
            uint magic = BitConverter.ToUInt32(data, 0);
            if (magic != Magic)
            {
                return false;
            }
            protocol = BitConverter.ToUInt16(data, 4);
            kind = (NetKind)data[6];
            bodyOffset = 7;
            return protocol == Protocol && kind != NetKind.None && Enum.IsDefined(typeof(NetKind), kind);
        }

        public static bool TryHello(byte[] data, out HelloPayload p)
        {
            p = null;
            if (!TryHeader(data, out NetKind kind, out ushort protocol, out int offset) || kind != NetKind.Hello)
            {
                return false;
            }
            try
            {
                using (var r = Reader(data, offset))
                {
                    p = new HelloPayload { ModVersion = r.ReadString(), Protocol = protocol };
                }
                return true;
            }
            catch (Exception)
            {
                p = null;
                return false;
            }
        }

        public static bool TryWelcome(byte[] data, out WelcomePayload p)
        {
            p = null;
            if (!TryHeader(data, out NetKind kind, out ushort protocol, out int offset) || kind != NetKind.Welcome)
            {
                return false;
            }
            try
            {
                using (var r = Reader(data, offset))
                {
                    p = new WelcomePayload
                    {
                        Protocol = protocol,
                        ModVersion = r.ReadString(),
                        DebugAllowed = r.ReadBoolean(),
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

        internal static byte[] Build(NetKind kind, Action<BinaryWriter> body)
        {
            using (var ms = new MemoryStream(64))
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(Magic);
                w.Write(Protocol);
                w.Write((byte)kind);
                body(w);
                w.Flush();
                return ms.ToArray();
            }
        }

        internal static BinaryReader Reader(byte[] data, int offset)
        {
            return new BinaryReader(new MemoryStream(data, offset, data.Length - offset, false), Encoding.UTF8);
        }
    }
}
