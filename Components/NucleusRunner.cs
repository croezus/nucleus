using System;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using UnityEngine;

namespace Nucleus.Components
{
    /// <summary>
    /// Drives the mod's own loops. FixedUpdate — the same loop as the vanilla pilot AI;
    /// LateUpdate — once per frame bookkeeping (perf frame, log summaries).
    /// </summary>
    internal sealed class NucleusRunner : MonoBehaviour
    {
        private void FixedUpdate()
        {
            Perf.FixedStep();
            try
            {
                CnoEvilCompat.Tick(); // before everything that reads the balance profile
                AI.Brain.RadarDefence.Tick();
            }
            catch (Exception e)
            {
                PatchGuard.Report("CnoEvilCompat.Tick", e);
            }
            long start = Perf.Begin(Subsystem.Diagnostics);
            try
            {
                BotLifecycle.Tick();
                StatisticsLog.Tick();
            }
            catch (Exception e)
            {
                PatchGuard.Report("NucleusRunner.FixedUpdate", e);
            }
            finally
            {
                Perf.End(Subsystem.Diagnostics, start);
            }

            try
            {
                long pStart = Perf.Begin(Subsystem.Player);
                PlayerTracker.Tick();
                Perf.End(Subsystem.Player, pStart);
            }
            catch (Exception e)
            {
                PatchGuard.Report("PlayerTracker.Tick", e);
            }

            try
            {
                long perf = Perf.Begin(Subsystem.Tactics);
                AI.Assist.SpoofKill.Tick(); // bot cheat (Assist.SpoofDelete), server only, 4 Hz
                Perf.End(Subsystem.Tactics, perf);
            }
            catch (Exception e)
            {
                PatchGuard.Report("SpoofKill.Tick", e);
            }

            try
            {
                AI.Element.ElementController.Tick();
            }
            catch (Exception e)
            {
                PatchGuard.Report("ElementController.Tick", e);
            }

            try
            {
                AI.Terrain.TerrainMap.Tick();
            }
            catch (Exception e)
            {
                PatchGuard.Report("TerrainMap.Tick", e);
            }

            try
            {
                AI.Risk.RiskMap.Tick();
            }
            catch (Exception e)
            {
                PatchGuard.Report("RiskMap.Tick", e);
            }

            try
            {
                AI.Director.FactionDirector.Tick();
            }
            catch (Exception e)
            {
                PatchGuard.Report("FactionDirector.Tick", e);
            }
        }

        private void LateUpdate()
        {
            try
            {
                Perf.FrameRoll();
                Perf.MaybeReport(Time.realtimeSinceStartup);
                Session.TickClientSession();
                Net.NucleusNet.Tick();
                Net.ServerDebugPublisher.Tick();
                Net.ClientDebugState.Tick();
                ModLog.Tick();
                DevMode.Tick();
                RiskMapOverlay.Tick();
                using (Perf.Stage(PerfStage.OverlayDirectorMap))
                {
                    DirectorMapOverlay.Tick();
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("NucleusRunner.LateUpdate", e);
            }
        }
    }
}
