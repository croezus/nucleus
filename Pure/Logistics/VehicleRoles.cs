using System;

namespace Nucleus.Pure.Logistics
{
    /// <summary>What an air-defence vehicle does for an airbase. One vehicle can have several roles.</summary>
    [Flags]
    public enum AdRole : byte
    {
        None = 0,
        /// <summary>Shoots down missiles and bombs: CRAM, laser, AeroSentry, Hexhound SAM.</summary>
        Intercept = 1,
        /// <summary>Aircraft at short and medium range: IR SAM, Boltstrike, a laser that can hit aircraft (MSV LADS cannot).</summary>
        Mid = 2,
        /// <summary>Aircraft at long range: radar SAM. A launcher without its own radar needs <see cref="Radar"/> near it.</summary>
        Long = 4,
        /// <summary>Search radar that serves launchers.</summary>
        Radar = 8,
    }

    /// <summary>Vehicle type of the game (<c>VehicleType</c>) as far as logistics tells them apart.</summary>
    public enum VehicleClass : byte
    {
        Other,
        Truck,
        Ugv,
        LightArmor,
        Armor,
        Tank,
        Artillery,
        Aaa,
        IrSam,
        RadarSam,
        RadarTruck,
    }

    /// <summary>Facts read from a vehicle prefab, never its name.</summary>
    public struct VehicleFacts
    {
        public VehicleClass Class;
        public float AntiAir;
        public float AntiMissile;
        public bool Laser;
        /// <summary>The launcher cannot guide its missiles without a radar vehicle (Stratolance).</summary>
        public bool NeedsRadar;
        public bool Nuclear;
    }

    /// <summary>Set of <see cref="CargoKind"/>s.</summary>
    [Flags]
    public enum CargoMask : ushort
    {
        None = 0,
        Repair = 1 << CargoKind.Repair,
        Radar = 1 << CargoKind.Radar,
        AirDefence = 1 << CargoKind.AirDefence,
        LandSupply = 1 << CargoKind.LandSupply,
        NavalSupply = 1 << CargoKind.NavalSupply,
        Armor = 1 << CargoKind.Armor,
        Artillery = 1 << CargoKind.Artillery,
        Troops = 1 << CargoKind.Troops,
    }

    /// <summary>Roles of ground vehicles from prefab facts.</summary>
    public static class VehicleRoles
    {
        private const float UsefulAgainstAir = 0.3f;

        /// <summary>
        /// Anti-air value of a vehicle as the game uses it: it multiplies the vehicle's value by the weapon's, so a vehicle whose
        /// weapons have none (MSV LADS) never fires at aircraft. <paramref name="bestWeaponAntiAir"/> &lt; 0 = weapons unknown.
        /// </summary>
        public static float UsableAntiAir(float roleAntiAir, float bestWeaponAntiAir)
        {
            return bestWeaponAntiAir == 0f ? 0f : roleAntiAir;
        }

        /// <summary>Ground role of an armed or radar vehicle. Repair and rearm vehicles are told by their components first.</summary>
        public static GroundRole GroundRoleOf(in VehicleFacts f)
        {
            switch (f.Class)
            {
                case VehicleClass.RadarTruck:
                    return GroundRole.Radar;
                case VehicleClass.Aaa:
                case VehicleClass.IrSam:
                case VehicleClass.RadarSam:
                    return GroundRole.AirDefence;
                case VehicleClass.Ugv:
                    return f.AntiAir >= UsefulAgainstAir ? GroundRole.AirDefence : GroundRole.Armor;
                case VehicleClass.Tank:
                case VehicleClass.Armor:
                case VehicleClass.LightArmor:
                    return GroundRole.Armor;
                case VehicleClass.Artillery:
                    return f.Nuclear ? GroundRole.Other : GroundRole.Artillery;
                default:
                    return GroundRole.Other;
            }
        }

        /// <summary>Air-defence roles of a vehicle; none for anything that is not air defence or a radar.</summary>
        public static AdRole AdRolesOf(in VehicleFacts f)
        {
            switch (GroundRoleOf(in f))
            {
                case GroundRole.Radar:
                    return AdRole.Radar;
                case GroundRole.AirDefence:
                    break;
                default:
                    return AdRole.None;
            }
            switch (f.Class)
            {
                case VehicleClass.RadarSam:
                    return f.NeedsRadar ? AdRole.Long : AdRole.Long | AdRole.Mid;
                case VehicleClass.IrSam:
                    return AdRole.Mid;
                default:
                    return f.Laser && f.AntiAir >= UsefulAgainstAir ? AdRole.Intercept | AdRole.Mid : AdRole.Intercept;
            }
        }

        /// <summary>
        /// Cheap mobile air defence worth adding on top of better systems against large salvos (AFV6 AA, LCV25 AA, Hexhound SAM).
        /// </summary>
        public static bool IsSalvoFiller(in VehicleFacts f, float massKg)
        {
            return (f.Class == VehicleClass.IrSam || f.Class == VehicleClass.Ugv) && f.AntiAir >= UsefulAgainstAir
                && f.AntiMissile >= 0.2f && massKg <= 20000f;
        }

        public static CargoMask MaskOf(CargoKind kind)
        {
            return kind == CargoKind.None ? CargoMask.None : (CargoMask)(1 << (int)kind);
        }

        public static bool Carries(this CargoMask mask, CargoKind kind)
        {
            return (mask & MaskOf(kind)) != 0;
        }
    }
}
