using System;
using Nucleus.AI.Brain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;

namespace Nucleus.AI.Hosting
{
    /// <summary>
    /// The mod's combat state: a subclass of the vanilla one, written into <c>Pilot.AICombatState</c> (ROADMAP phase 3b.1 "Hosting").
    /// <para>
    /// The vanilla 1 s / 5 s check handlers are taken off <c>Pilot.On1sCheck</c> / <c>On5sCheck</c> after <c>base.EnterState</c> and
    /// replaced by our own, which run the pilot brain (<see cref="BrainLoop"/>) and call the vanilla handlers through delegates when
    /// vanilla should decide (brain off, faulted, or in its <c>delegate</c> mode). <see cref="FixedUpdateState"/> flies the brain's
    /// manoeuvre or falls back to <c>base</c>. With the brain off every call is passed to vanilla unchanged.
    /// </para>
    /// Vanilla exceptions are not caught here: <c>Pilot.Pilot_OnAeroInputsApplied</c> handles them as it does without the mod.
    /// </summary>
    public class NucleusCombatState : AIPilotCombatModes
    {
        private Action _vanilla1s;
        private Action _vanilla5s;
        private Action _own1s;
        private Action _own5s;
        private Pilot _hookedPilot;
        private string _vanillaDisplayName;
        private bool _brainOwnsDisplayName;

        public NucleusCombatState(Aircraft aircraft)
            : base(aircraft)
        {
        }

        public long FixedUpdates { get; private set; }

        public int Enters { get; private set; }

        /// <summary>The bot this state belongs to (set by <c>BrainHost</c>).</summary>
        internal BotState Bot;

        internal Pilot PilotRef => pilot;

        internal Aircraft AircraftRef => aircraft;

        internal ControlInputs Controls => controlInputs;

        internal Airbase NearestAirbase => nearestAirbase;

        internal bool VanillaFuelOk => fuelChecker == null || fuelChecker.HasEnoughFuel();

        /// <summary>The vanilla tick handlers are ours to call (the brain owns the decision loop of this state).</summary>
        internal bool Hooked => _hookedPilot != null;

        public override void EnterState(Pilot pilot)
        {
            _brainOwnsDisplayName = false;
            _vanillaDisplayName = null;
            base.EnterState(pilot);
            Enters++;
            Hook(pilot);
            if (Bot != null)
            {
                BrainLoop.OnEnter(this);
            }
        }

        public override void LeaveState()
        {
            Unhook();
            if (Bot != null)
            {
                BrainLoop.OnLeave(this);
            }
            base.LeaveState();
        }

        public override void FixedUpdateState(Pilot pilot)
        {
            long start = Perf.Begin(Subsystem.Hosting);
            try
            {
                if (Bot != null && GlocControl.Step(Bot))
                {
                    GlocControl.Hold(Bot); // GL1: out, nobody flies
                }
                else if (Bot != null && Patches.EjectRule.Tick(Bot))
                {
                    // V60: the pilot has left
                }
                else if (!(Bot != null && Hooked && BrainLoop.Fixed(this)))
                {
                    base.FixedUpdateState(pilot);
                }
            }
            finally
            {
                Perf.End(Subsystem.Hosting, start);
            }
            FixedUpdates++;
        }

        /// <summary>Calls the vanilla 1 s check (the brain's delegate mode, or the fallback).</summary>
        internal void Vanilla1s() => _vanilla1s?.Invoke();

        internal void Vanilla5s() => _vanilla5s?.Invoke();

        /// <summary>Sets the HUD state label while the brain owns the aircraft, remembering vanilla's label to restore on delegate/exit.</summary>
        internal void SetBrainDisplayName(string name)
        {
            if (!_brainOwnsDisplayName)
            {
                _vanillaDisplayName = stateDisplayName;
                _brainOwnsDisplayName = true;
            }
            stateDisplayName = name;
        }

        /// <summary>Restores vanilla's HUD state label when handing control back to vanilla.</summary>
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
            // Vanilla subscribes only with an HQ; without one there is nothing to take over.
            if (pilot == null || aircraft == null || aircraft.NetworkHQ == null || !BrainAccess.Available)
            {
                return;
            }
            _vanilla1s ??= BrainAccess.Bind(this, BrainAccess.On1s);
            _vanilla5s ??= BrainAccess.Bind(this, BrainAccess.On5s);
            if (_vanilla1s == null || _vanilla5s == null)
            {
                return;
            }
            _own1s ??= Own1s;
            _own5s ??= Own5s;
            pilot.On1sCheck -= _vanilla1s;
            pilot.On5sCheck -= _vanilla5s;
            pilot.On1sCheck += _own1s;
            pilot.On5sCheck += _own5s;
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
            p.On5sCheck -= _own5s;
        }

        private void Own1s()
        {
            if (GlocControl.Out(Bot))
            {
                return;
            }
            bool vanilla = true;
            try
            {
                vanilla = Bot == null || !BrainLoop.Tick1s(this);
            }
            catch (Exception e)
            {
                BrainLoop.Fault(this, "Tick1s", e);
            }
            if (vanilla)
            {
                Vanilla1s();
            }
        }

        private void Own5s()
        {
            if (GlocControl.Out(Bot))
            {
                return;
            }
            Vanilla5s(); // ejection check + vanilla target assessment always run
        }
    }
}
