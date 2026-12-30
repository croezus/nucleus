using System;
using System.Reflection;
using HarmonyLib;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// Vanilla private members the brain needs (IL 0.34.6), built once. A missing member gives a null accessor and a safe default;
    /// <see cref="Problems"/> lists them for the startup log. A missing tick handler makes the brain unavailable (hosting then passes through).
    /// </summary>
    internal static class BrainAccess
    {
        public static readonly MethodInfo On1s = Method(typeof(AIPilotCombatModes), "AIPilotCombatState_On1sInterval");
        public static readonly MethodInfo On5s = Method(typeof(AIPilotCombatModes), "AIPilotCombatState_On5sInterval");

        private static readonly AccessTools.FieldRef<AIPilotCombatModes, Unit> TargetRef = Ref<AIPilotCombatModes, Unit>("currentTarget");
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, TrackingInfo> TrackingRef = RefOptional<AIPilotCombatModes, TrackingInfo>("currentTargetTracking");
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, WeaponInfo> WeaponInfoRef = Ref<AIPilotCombatModes, WeaponInfo>("currentWeaponInfo");
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, bool> AllowAssessRef = Ref<AIPilotCombatModes, bool>("allowTargetAssessment");
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, float> TimeWithoutTargetRef = Ref<AIPilotCombatModes, float>("timeWithoutTarget");
        private static readonly AccessTools.FieldRef<PilotBaseState, GlobalPosition> DestinationRef = Ref<PilotBaseState, GlobalPosition>("destination");
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, float> TargetHeightRef = Ref<AIPilotCombatModes, float>("targetHeight");
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, bool> FollowTerrainRef = Ref<AIPilotCombatModes, bool>("followTerrain");
        private static readonly AccessTools.FieldRef<Radar, float> RadarConeRef = RefOptional<Radar, float>("radarCone");
        private static readonly AccessTools.FieldRef<ARHSeeker, float> TerminalRangeRef = RefOptional<ARHSeeker, float>("terminalRange");
        private static readonly AccessTools.FieldRef<ARHSeeker, float> LoftAmountRef = RefOptional<ARHSeeker, float>("loftAmount");

        private static readonly AccessTools.FieldRef<Turret, float> TurretMinElevationRef = RefOptional<Turret, float>("minElevation");
        private static readonly AccessTools.FieldRef<Turret, float> TurretMaxElevationRef = RefOptional<Turret, float>("maxElevation");

        /// <summary>TU1: the elevation limits of a turret, deg; those of the Chicane's chin gun when they cannot be read.</summary>
        public static void TurretElevation(Turret turret, out float min, out float max)
        {
            min = TurretMinElevationRef != null && turret != null ? TurretMinElevationRef(turret) : -60f;
            max = TurretMaxElevationRef != null && turret != null ? TurretMaxElevationRef(turret) : 10f;
        }

        /// <summary>The seeker's loft; negative when the field is missing.</summary>
        public static float LoftAmount(ARHSeeker seeker) => LoftAmountRef != null && seeker != null ? LoftAmountRef(seeker) : -1f;

        private static readonly AccessTools.FieldRef<Autopilot, Autopilot.ExclusionZoneChecker> ExclusionRef =
            RefOptional<Autopilot, Autopilot.ExclusionZoneChecker>("exclusionZoneChecker");

        /// <summary>The game's autopilot would turn away from an exclusion zone now, or this cannot be read.</summary>
        public static bool NearExclusionZone(Autopilot autopilot)
        {
            Autopilot.ExclusionZoneChecker checker = ExclusionRef != null && autopilot != null ? ExclusionRef(autopilot) : null;
            return checker == null || checker.TryGetWarning(out _);
        }

        private static string _problems;

        public static string Problems => _problems;

        /// <summary>The brain can own the decision loop (both tick handlers found).</summary>
        public static bool Available => On1s != null && On5s != null && TargetRef != null;

        /// <summary>Vanilla's destination, height and terrain flag can be read (<see cref="NavigateMode"/>).</summary>
        public static bool CanNavigate => DestinationRef != null && TargetHeightRef != null && FollowTerrainRef != null;

        public static GlobalPosition GetDestination(AIPilotCombatModes s) => DestinationRef(s);

        public static float GetTargetHeight(AIPilotCombatModes s) => TargetHeightRef(s);

        public static bool GetFollowTerrain(AIPilotCombatModes s) => FollowTerrainRef(s);

        public static Unit GetTarget(AIPilotCombatModes s) => TargetRef != null ? TargetRef(s) : null;

        public static void SetTarget(AIPilotCombatModes s, Unit target)
        {
            if (TargetRef != null)
            {
                TargetRef(s) = target;
            }
        }

        /// <summary>Gives vanilla a target back after it chose another one: also its track and weapon target list, as <c>AssessHQTargets</c> does.</summary>
        public static void RestoreTarget(AIPilotCombatModes s, Aircraft aircraft, Unit target)
        {
            SetTarget(s, target);
            if (TrackingRef != null && aircraft.NetworkHQ != null)
            {
                TrackingRef(s) = aircraft.NetworkHQ.GetTrackingData(target.persistentID);
            }
            if (aircraft.weaponManager != null)
            {
                aircraft.weaponManager.ClearTargetList();
                aircraft.weaponManager.AddTargetList(target);
            }
        }

        public static WeaponInfo GetWeaponInfo(AIPilotCombatModes s) => WeaponInfoRef != null ? WeaponInfoRef(s) : null;

        public static void SetWeaponInfo(AIPilotCombatModes s, WeaponInfo w)
        {
            if (WeaponInfoRef != null)
            {
                WeaponInfoRef(s) = w;
            }
        }

        public static void SetAllowAssessment(AIPilotCombatModes s, bool allow)
        {
            if (AllowAssessRef != null)
            {
                AllowAssessRef(s) = allow;
            }
        }

        public static void ResetTimeWithoutTarget(AIPilotCombatModes s)
        {
            if (TimeWithoutTargetRef != null)
            {
                TimeWithoutTargetRef(s) = 0f;
            }
        }

        /// <summary>Half-angle of the radar's scan cone, deg (0 when unknown).</summary>
        public static float RadarCone(Unit unit)
        {
            if (RadarConeRef == null || unit == null || !(unit.radar is Radar r))
            {
                return 0f;
            }
            try
            {
                return RadarConeRef(r);
            }
            catch
            {
                return 0f;
            }
        }

        /// <summary>ARH seeker pitbull range of a missile, m (12 km when unknown).</summary>
        public static float TerminalRange(Missile m)
        {
            if (TerminalRangeRef == null || m == null)
            {
                return 12000f;
            }
            ARHSeeker s = m.GetComponent<ARHSeeker>();
            return s != null ? TerminalRangeRef(s) : 12000f;
        }

        public static Action Bind(AIPilotCombatModes state, MethodInfo method)
        {
            return method == null ? null : (Action)Delegate.CreateDelegate(typeof(Action), state, method, false);
        }

        private static MethodInfo Method(Type type, string name)
        {
            MethodInfo m = AccessTools.Method(type, name);
            if (m == null)
            {
                AddProblem(type.Name + "." + name);
            }
            return m;
        }

        private static AccessTools.FieldRef<TObject, TField> Ref<TObject, TField>(string field) where TObject : class
        {
            try
            {
                if (AccessTools.Field(typeof(TObject), field) == null)
                {
                    AddProblem(typeof(TObject).Name + "." + field);
                    return null;
                }
                return AccessTools.FieldRefAccess<TObject, TField>(field);
            }
            catch (Exception e)
            {
                AddProblem(typeof(TObject).Name + "." + field + " (" + e.Message + ")");
                return null;
            }
        }

        private static AccessTools.FieldRef<TObject, TField> RefOptional<TObject, TField>(string field) where TObject : class
        {
            try
            {
                return AccessTools.Field(typeof(TObject), field) != null ? AccessTools.FieldRefAccess<TObject, TField>(field) : null;
            }
            catch
            {
                return null;
            }
        }

        private static void AddProblem(string what)
        {
            _problems = _problems == null ? what : _problems + ", " + what;
        }
    }
}
