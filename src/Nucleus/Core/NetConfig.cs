using BepInEx.Configuration;

namespace Nucleus.Core
{
    /// <summary>Who on a multiplayer server may subscribe to live Nucleus debug UI / map overlay snapshots.</summary>
    internal enum ClientDebugMode
    {
        Off,
        Spectators,
        All,
    }

    /// <summary>Config of phase 8 (host + client): the mod's network handshake and client debug access. Values apply live.</summary>
    internal static class NetConfig
    {
        public static ConfigEntry<bool> Handshake;
        public static ConfigEntry<bool> RequireMod;
        public static ConfigEntry<float> HelloTimeoutSeconds;
        public static ConfigEntry<ClientDebugMode> ClientDebug;

        public static void Bind(ConfigFile cfg)
        {
            const string s = "Net";
            Handshake = cfg.Bind(s, "Handshake", true,
                "A client with the mod says hello to the server once it is authenticated; a server with the mod answers only the clients "
                + "that said hello (a vanilla client never receives a mod message). Sensor parity (Sensors.Parity = Auto) then holds while "
                + "every remote player has the mod. Off: no messages either way, remote players keep vanilla sensors.");
            RequireMod = cfg.Bind(s, "RequireMod", false,
                "Server: disconnect a remote player whose client has not said hello within HelloTimeoutSeconds. Off (default): vanilla "
                + "clients may join and Auto parity drops Sensors / Physics to vanilla while any unmodded player is connected. Spectators and the dedicated server's own player are never refused.");
            HelloTimeoutSeconds = cfg.Bind(s, "HelloTimeoutSeconds", 20f,
                new ConfigDescription("Time an authenticated remote player has to say hello before RequireMod refuses it.",
                    new AcceptableValueRange<float>(5f, 120f)));
            ClientDebug = cfg.Bind(s, "ClientDebug", ClientDebugMode.All,
                "Server: controls which modded remote clients may inspect live AI Director, Economy, Bots, RiskMap/DirectorMap overlays, and trigger server bookmarks/dumps. "
                + "Off = host/server only; Spectators = non-playing spectators only; All = all connected modded clients (default). Applies live.");
        }

        public static bool On => Handshake != null && Handshake.Value;
    }
}
