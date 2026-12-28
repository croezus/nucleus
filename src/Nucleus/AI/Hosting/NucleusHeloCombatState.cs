using System;
using System.Reflection;
using HarmonyLib;
using Nucleus.AI.Brain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;

namespace Nucleus.AI.Hosting
{
    /// <summary>
    /// 0.35: Hosted combat state for combat helicopters (<c>SAH-46 Chicane</c>, armed gunship <c>VL-49 Tarantula</c> / <c>UH-90 Ibis</c>),
    /// subclassing vanilla <see cref="AIHeloCombatState"/> and written into <c>Pilot.AIHeloCombatState</c> by <see cref="BrainHost"/>.
    /// <para>
    /// Replaces vanilla's 1 s check and <see cref="FixedUpdateState"/> with <see cref="HeloBrainLoop"/> when active, providing
    /// NOE terrain-hugging ingress &amp; pop-up LOS attacks, safe-floor missile defeat (fixing vanilla's ground-impact dive),
    /// Winchester/Bingo/Damage RTB, post-strike egress, and close-in air self-defence while delegating weapon fire/hover to vanilla.
    /// </para>
    /// </summary>
    public class NucleusHeloCombatState : AIHeloCombatState
    {
        private static readonly MethodInfo On1sMethod = AccessTools.Method(typeof(AIHeloCombatState), "AIHeloCombatState_On1sInterval");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, Aircraft> AircraftField = Ref<Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, AircraftParameters> ParamsField = Ref<AircraftParameters>("aircraftParameters");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, Airbase> NearestAirbaseField = Ref<Airbase>("nearestAirbase");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, Unit> CurrentTargetField = Ref<Unit>("currentTarget");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, WeaponInfo> WeaponInfoField = Ref<WeaponInfo>("currentWeaponInfo");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, GlobalPosition> DestinationField = Ref<GlobalPosition>("destination");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, float> DesiredHeightField = Ref<float>("desiredHeight");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, bool> LineOfSightField = Ref<bool>("lineOfSight");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, float> BreakOffField = Ref<float>("breakOffTimer");
        private static readonly AccessTools.FieldRef<AIHeloCombatState, FuelChecker> FuelCheckerField = Ref<FuelChecker>("fuelChecker");

        private Action _vanilla1s;
        private Action _own1s;
        private Pilot _hookedPilot;
        private string _vanillaDisplayName;
        private bool _brainOwnsDisplayName;

        public NucleusHeloCombatState(Pilot pilot)
            : base(pilot)
        {
        }

        internal BotState Bot;

        internal Pilot PilotRef => pilot;

        internal Aircraft AircraftRef => AircraftField != null ? AircraftField(this) : (pilot != null ? pilot.aircraft : null);

        internal AircraftParameters Parameters => ParamsField != null ? ParamsField(this) : null;

        internal Airbase NearestAirbase => NearestAirbaseField != null ? NearestAirbaseField(this) : null;

        internal Unit CurrentTarget => CurrentTargetField != null ? CurrentTargetField(this) : null;

        internal WeaponInfo CurrentWeaponInfo => WeaponInfoField != null ? WeaponInfoField(this) : null;

        internal bool HasLineOfSight => LineOfSightField != null && LineOfSightField(this);

        /// <summary>Vanilla flies away from the target for a while (too close, bomb dropped); its timer runs only in its own FixedUpdate.</summary>
        internal bool BreakingOff => BreakOffField != null && BreakOffField(this) > 0f;

        internal bool VanillaFuelOk => FuelCheckerField == null || FuelCheckerField(this) == null || FuelCheckerField(this).HasEnoughFuel();

        internal GlobalPosition Destination
        {
            get => DestinationField != null ? DestinationField(this) : default;
            set
            {
                if (DestinationField != null)
                {
                    DestinationField(this) = value;
                }
            }
        }

        internal float DesiredHeight
        {
            get => DesiredHeightField != null ? DesiredHeightField(this) : 45f;
            set
            {
                if (DesiredHeightField != null)
                {
                    DesiredHeightField(this) = value;
                }
            }
        }

        internal bool Hooked => _hookedPilot != null;

        internal static bool AccessAvailable => On1sMethod != null && AircraftField != null && DestinationField != null && DesiredHeightField != null;

        public override void EnterState(Pilot pilot)
        {
            _brainOwnsDisplayName = false;
            _vanillaDisplayName = null;
            base.EnterState(pilot);
            Hook(pilot);
            if (Bot != null)
            {
                HeloBrainLoop.OnEnter(this);
            }
        }

        public override void LeaveState()
        {
            Unhook();
            if (Bot != null)
            {
                HeloBrainLoop.OnLeave(this);
            }
            base.LeaveState();
        }

        public override void FixedUpdateState(Pilot pilot)
        {
            long start = Perf.Begin(Subsystem.Hosting);
            try
            {
                if (!(Bot != null && Hooked && HeloBrainLoop.Fixed(this)))
                {
                    base.FixedUpdateState(pilot);
                }
            }
            finally
            {
                Perf.End(Subsystem.Hosting, start);
            }
        }

        internal void Vanilla1s() => _vanilla1s?.Invoke();

        internal void SetBrainDisplayName(string name)
        {
            if (!_brainOwnsDisplayName)
            {
                _vanillaDisplayName = stateDisplayName;
                _brainOwnsDisplayName = true;
            }
            stateDisplayName = name;
        }

        internal void RestoreVanillaDisplayName()
        {
            if (_brainOwnsDisplayName)
            {
                stateDisplayName = _vanillaDisplayName;
                _brainOwnsDisplayName = false;
            }
        }

        private void Hook(Pilot pilot)
        {
            Unhook();
            Aircraft a = AircraftRef;
            if (pilot == null || a == null || a.NetworkHQ == null || !AccessAvailable)
            {
                return;
            }
            _vanilla1s ??= (Action)Delegate.CreateDelegate(typeof(Action), this, On1sMethod, false);
            if (_vanilla1s == null)
            {
                return;
            }
            _own1s ??= Own1s;
            pilot.On1sCheck -= _vanilla1s;
            pilot.On1sCheck += _own1s;
            _hookedPilot = pilot;
        }

        private void Unhook()
        {
            Pilot p = _hookedPilot;
            _hookedPilot = null;
            if (p == null)
            {
                return;
            }
            p.On1sCheck -= _own1s;
        }

        private void Own1s()
        {
            bool vanilla = true;
            try
            {
                vanilla = Bot == null || !HeloBrainLoop.Tick1s(this);
            }
            catch (Exception e)
            {
                PatchGuard.Report("HeloBrainLoop.Tick1s", e, AircraftRef);
            }
            if (vanilla)
            {
                Vanilla1s();
            }
        }

        private static AccessTools.FieldRef<AIHeloCombatState, T> Ref<T>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<AIHeloCombatState, T>(name);
            }
            catch
            {
                return null;
            }
        }
    }
}
