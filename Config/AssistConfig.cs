using BepInEx.Configuration;

namespace Nucleus.Core
{
    /// <summary>
    /// Deliberate bot advantages (the author's decision of 2026-11-20): the three cheats of the Falcon 4 / FreeFalcon AI
    /// (Docs/Research/falcon4-ai-source.md §0 item 8). Team-wide spotting is vanilla NO (the knowledge / C2 delay
    /// is shelved); the other two are here. Bots only; all values apply live.
    /// </summary>
    internal static class AssistConfig
    {
        public static ConfigEntry<bool> Enabled;
        public static ConfigEntry<bool> TrueKinematics;
        public static ConfigEntry<bool> SpoofDelete;
        public static ConfigEntry<float> SpoofMinSeconds;
        public static ConfigEntry<float> SpoofMinFlightSeconds;

        public static bool On => Enabled != null && Enabled.Value;
        public static bool TrueKinematicsOn => On && TrueKinematics.Value;
        public static bool SpoofDeleteOn => On && SpoofDelete.Value;

        public static void Bind(ConfigFile cfg)
        {
            const string s = "Assist";
            Enabled = cfg.Bind(s, "Enabled", true,
                "Master switch of the bots' deliberate advantages (Falcon 4 AI cheats). Off = bots see and know only what vanilla gives them.");
            TrueKinematics = cfg.Bind(s, "TrueKinematics", false,
                "Off by default since 0.16.2 (honest memory: an unseen contact is extrapolated from the last own sighting). On: the pilot brain reads a contact's true position, velocity and attitude whenever the faction tracks it, not only while its own "
                + "sensors see it (F4: once targeted, every manoeuvre reads the target's true state).");
            SpoofDelete = cfg.Bind(s, "SpoofDelete", true,
                "A missile fired at a bot that the bot knows and whose range to the bot has kept opening for a skill-scaled time (6 / 3 / 2 s at skill 0 / 1 / 2) "
                + "is destroyed on the server (F4 mdefeat.cpp: a spoofed missile is treated as defeated). Applies to missiles from players too.");
            SpoofMinSeconds = cfg.Bind(s, "SpoofMinSeconds", 1.5f,
                new ConfigDescription("Floor of the opening time, s.", new AcceptableValueRange<float>(0.2f, 30f)));
            SpoofMinFlightSeconds = cfg.Bind(s, "SpoofMinFlightSeconds", 3f,
                new ConfigDescription("A missile younger than this is never destroyed (launch geometry can open the range briefly), s.",
                    new AcceptableValueRange<float>(0f, 30f)));
        }
    }
}
