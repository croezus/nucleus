namespace Nucleus.Pure.Director
{
    /// <summary>
    /// Operational sub-classification of an active AI aircraft (airframe + loadout role), replacing scattered booleans
    /// so dual-role platforms (e.g. C-75 Mercator AWACS+Laser vs. Logistics, EW-25 Medusa AWACS vs. SOJ vs. SEAD,
    /// VL-49 Tarantula Gunship vs. Logistics) have distinct behavior, fleet-variety accounting, and UI badges.
    /// </summary>
    public enum AircraftSubClass : byte
    {
        Unknown = 0,
        /// <summary>Pure air-to-air fighter / interceptor / escort.</summary>
        Fighter,
        /// <summary>Fast multirole jet carrying A-G ordnance with A-A self-defence.</summary>
        Multirole,
        /// <summary>Dedicated CAS / slow attack plane.</summary>
        Attacker,
        /// <summary>Heavy / strategic bomber.</summary>
        Bomber,
        /// <summary>Anti-radiation SEAD aircraft (ARAD carrier, with or without jammer).</summary>
        Sead,
        /// <summary>Dedicated electronic warfare / stand-off jammer (no radome, no A-G/ARM).</summary>
        EwSoj,
        /// <summary>AWACS radome aircraft without point-defense laser.</summary>
        Awacs,
        /// <summary>AWACS radome aircraft with point-defense / high-power laser (e.g. Mercator AWACS+Laser, Medusa AWACS+Laser).</summary>
        AwacsLaser,
        /// <summary>Fixed-wing cargo / drone logistics transport without laser.</summary>
        TransportLogi,
        /// <summary>Fixed-wing cargo / drone logistics transport with self-defense laser (e.g. Mercator Logi+Laser).</summary>
        TransportLogiLaser,
        /// <summary>Pure combat helicopter (e.g. SAH-46 Chicane).</summary>
        HeloCombat,
        /// <summary>Dual-role gunship helicopter / tiltwing (e.g. VL-49 Tarantula 76 mm, UH-90 Ibis gunship).</summary>
        HeloGunship,
        /// <summary>Transport / evacuation / logistics helicopter.</summary>
        HeloLogi,
    }

    /// <summary>
    /// Pure deterministic classifier deriving <see cref="AircraftSubClass"/> from airframe kinematics, live loadout capability,
    /// cargo presence, and optional Director assignment role.
    /// </summary>
    public static class AircraftSubClassifier
    {
        public static AircraftSubClass Classify(
            bool isHelo,
            bool hasCargoOrTroops,
            in Capability cap,
            in AirframeKinematics kin,
            MissionType assignedRole = MissionType.None,
            bool latchedRadomeStriker = false,
            bool latchedLogi = false)
        {
            if (isHelo)
            {
                bool hasCombatAg = cap.AgStores > 0 || cap.GunshipCannonRange > 0f;
                if (latchedLogi || (hasCargoOrTroops && !hasCombatAg) || (!hasCombatAg && cap.AaStores == 0 && cap.GunRange <= 0f))
                {
                    return AircraftSubClass.HeloLogi;
                }
                if (cap.GunshipCannonRange > 0f)
                {
                    return AircraftSubClass.HeloGunship;
                }
                return hasCargoOrTroops ? AircraftSubClass.HeloLogi : AircraftSubClass.HeloCombat;
            }

            if (latchedLogi || hasCargoOrTroops)
            {
                return cap.PointDefense ? AircraftSubClass.TransportLogiLaser : AircraftSubClass.TransportLogi;
            }

            bool hasAgOrArm = cap.AgStores > 0 || cap.ArmStores > 0;
            bool isAwacsRadome = cap.Radome
                && !latchedRadomeStriker
                && !hasAgOrArm
                && assignedRole != MissionType.Sead
                && assignedRole != MissionType.Strike;
            if (isAwacsRadome)
            {
                return cap.PointDefense ? AircraftSubClass.AwacsLaser : AircraftSubClass.Awacs;
            }

            if (assignedRole == MissionType.Sead || cap.ArmStores > 0)
            {
                return AircraftSubClass.Sead;
            }

            if (assignedRole == MissionType.Soj || (cap.Jammer && !hasAgOrArm && cap.AaRange <= 15000f))
            {
                return AircraftSubClass.EwSoj;
            }

            if (cap.AgStores > 0)
            {
                if (kin.Known && kin.IsSupportAirframe)
                {
                    return AircraftSubClass.Bomber;
                }
                if (kin.Known && kin.IsFastJet && cap.AaStores >= 2)
                {
                    return AircraftSubClass.Multirole;
                }
                if (kin.Known && kin.IsSlowAttacker)
                {
                    return AircraftSubClass.Attacker;
                }
                return cap.HeavyAgStores > 0 && cap.AaStores == 0 ? AircraftSubClass.Bomber : AircraftSubClass.Multirole;
            }

            if (cap.AaStores > 0 || cap.GunRange > 0f)
            {
                return AircraftSubClass.Fighter;
            }

            if (cap.PointDefense)
            {
                return AircraftSubClass.AwacsLaser;
            }

            return AircraftSubClass.Unknown;
        }

        public static bool IsAwacs(AircraftSubClass sc)
            => sc == AircraftSubClass.Awacs || sc == AircraftSubClass.AwacsLaser;

        public static bool IsLogistics(AircraftSubClass sc)
            => sc == AircraftSubClass.TransportLogi || sc == AircraftSubClass.TransportLogiLaser || sc == AircraftSubClass.HeloLogi;

        public static bool IsTransportPlane(AircraftSubClass sc)
            => sc == AircraftSubClass.TransportLogi || sc == AircraftSubClass.TransportLogiLaser;

        public static bool HasLaser(AircraftSubClass sc)
            => sc == AircraftSubClass.AwacsLaser || sc == AircraftSubClass.TransportLogiLaser;

        public static bool IsSupport(AircraftSubClass sc)
            => sc == AircraftSubClass.Awacs
            || sc == AircraftSubClass.AwacsLaser
            || sc == AircraftSubClass.EwSoj
            || sc == AircraftSubClass.TransportLogi
            || sc == AircraftSubClass.TransportLogiLaser
            || sc == AircraftSubClass.HeloLogi;

        public static string ShortTag(AircraftSubClass sc)
        {
            switch (sc)
            {
                case AircraftSubClass.Fighter: return "FIGHTER";
                case AircraftSubClass.Multirole: return "MULTIROLE";
                case AircraftSubClass.Attacker: return "ATTACKER";
                case AircraftSubClass.Bomber: return "BOMBER";
                case AircraftSubClass.Sead: return "SEAD";
                case AircraftSubClass.EwSoj: return "SOJ";
                case AircraftSubClass.Awacs: return "AWACS";
                case AircraftSubClass.AwacsLaser: return "AWACS+LASER";
                case AircraftSubClass.TransportLogi: return "LOGI";
                case AircraftSubClass.TransportLogiLaser: return "LOGI+LASER";
                case AircraftSubClass.HeloCombat: return "HELO";
                case AircraftSubClass.HeloGunship: return "GUNSHIP";
                case AircraftSubClass.HeloLogi: return "HELO-LOGI";
                default: return "UNKNOWN";
            }
        }
    }
}
