using Nucleus.AI.Brain;
using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Nucleus.AI.Hosting;
using Nucleus.AI.Tactics;
using Nucleus.AI.Vanilla;
using Nucleus.Components;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Diagnostics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Nucleus
{
    [BepInPlugin(ModInfo.Guid, ModInfo.Name, ModInfo.Version)]
    [BepInDependency(CnoEvilCompat.Guid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class NucleusPlugin : BaseUnityPlugin
    {
        private Harmony _harmony;
        private NucleusRunner _runner;
        private DebugOverlay _overlay;
        private bool _active;

        private static bool Headless => Application.isBatchMode || GameManager.IsHeadless;

        private void Awake()
        {
            ModLog.Init(Logger);
            NucleusConfig.Bind(Config);
            ModLog.OpenFile();
            ModLog.Always(ModInfo.Name + " " + ModInfo.Build + " on Nuclear Option " + Application.version + " (Unity " + Application.unityVersion + ")"
                + (Headless ? ", headless" : ""));
            if (ModLog.FilePath != null)
            {
                ModLog.Always("Nucleus log: " + ModLog.FilePath + " (BepInEx log gets only " + NucleusConfig.LogBepInExLevel.Value + " and above)");
            }
            foreach (string change in ConfigMigrations.Applied)
            {
                ModLog.Always("Config migrated to version " + ConfigMigrations.Current + ": " + change);
            }
            DevMode.Init(Config);

            if (!NucleusConfig.Enabled.Value)
            {
                ModLog.Always("Disabled in config (General.Enabled = false): no patches applied, vanilla AI.");
                return;
            }
            _active = true;

            ReportAccessProblems();
            TraceLog.Init();
            ApplyPatches();
            UnityLogCapture.Init(_harmony.GetPatchedMethods());

            SceneManager.sceneLoaded += OnSceneLoaded;
            NucleusConfig.HostCombatState.SettingChanged += OnHostingChanged;
            Config.SettingChanged += OnConfigChanged;

            _runner = gameObject.AddComponent<NucleusRunner>();
            if (!Headless && NucleusConfig.OverlayEnabled.Value)
            {
                _overlay = gameObject.AddComponent<DebugOverlay>();
            }

            // ScriptEngine may load the plugin in the middle of a mission.
            BotLifecycle.RescanExisting();
            PlayerTracker.RescanExisting();
        }

        private void ApplyPatches()
        {
            _harmony = new Harmony(ModInfo.Guid);
            int succeeded = 0;
            int failed = 0;
            foreach (Type type in AccessTools.GetTypesFromAssembly(Assembly.GetExecutingAssembly()))
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0)
                {
                    continue;
                }
                try
                {
                    _harmony.CreateClassProcessor(type).Patch();
                    succeeded++;
                }
                catch (Exception e)
                {
                    failed++;
                    ModLog.Error(Subsystem.Patches, "Patch class " + type.Name + " failed to apply (its feature stays vanilla): " + e);
                }
            }
            ModLog.Always("Harmony patch classes: " + succeeded + " succeeded, " + failed + " failed");
        }

        private static void ReportAccessProblems()
        {
            string problems = CombatModesAccess.Problems;
            string hosting = BrainHost.Problems;
            string countermeasures = CountermeasureAccess.Problems;
            string brain = BrainAccess.Problems;
            if (problems != null || hosting != null || countermeasures != null || brain != null)
            {
                ModLog.Error(Subsystem.Patches, "Vanilla members not found (game update?): " + problems + (hosting != null ? ", " + hosting : "")
                    + (countermeasures != null ? ", " + countermeasures : "") + (brain != null ? ", " + brain : "")
                    + ". Affected features fall back to vanilla or show '-'.");
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                ResetAll();
                WarmUp.Compile();
            }
        }

        /// <summary>Every live config edit goes to the log and the trace, so an A/B toggle mid-mission is visible offline.</summary>
        private static void OnConfigChanged(object sender, SettingChangedEventArgs args)
        {
            try
            {
                ConfigEntryBase entry = args?.ChangedSetting;
                if (entry == null)
                {
                    return;
                }
                string key = entry.Definition.Section + "." + entry.Definition.Key;
                string value = entry.GetSerializedValue();
                ModLog.Info(Subsystem.Core, "Config changed: " + key + " = " + value);
                var e = TraceEvent.Of(Subsystem.Core, TraceKind.Config);
                e.A = key;
                e.B = value;
                TraceLog.Emit(ref e, null);
            }
            catch (Exception e)
            {
                PatchGuard.Report("Config.SettingChanged", e);
            }
        }

        private static void OnHostingChanged(object sender, EventArgs args)
        {
            BrainHost.ApplyAll(NucleusConfig.HostCombatState.Value);
            ModLog.Info(Subsystem.Hosting, "HostCombatState = " + NucleusConfig.HostCombatState.Value + " applied to " + BotRegistry.Count + " bots.");
        }

        /// <summary>Clears all static mod state (scene change, unload). Unity objects from the old scene are not kept.</summary>
        private static void ResetAll()
        {
            Session.End();
            StatisticsLog.Reset();
            AuditSession.Reset();
            BotRegistry.Clear();
            PlayerTracker.Reset();
            AI.Element.ElementController.Reset();
            AI.Terrain.TerrainMap.Reset();
            AI.Risk.RiskMap.Reset();
            RiskMapOverlay.Reset();
            DirectorMapOverlay.Reset();
            AI.Director.FactionDirector.Reset();
            AI.Director.PlayerMissionObserver.Reset();
            AI.Director.DirectorEconomy.Reset();
            AI.Director.JamCoordinator.Reset();
            AI.Director.AirframeCatalog.Reset();
            AI.Director.DirectorTable.Load();
            AI.Logistics.LogisticsDirector.Reset();
            AI.Logistics.FieldRearm.Reset();
            AI.Risk.AirDefenceTypes.Reset();
            AI.Airfield.RunwayControl.Reset();
            AI.Tactics.MissileFlightBook.Reset();
            AI.Tactics.BdaGuard.Reset();
            AirLoadouts.Reset();
            EngineBook.Reset();
            FlightAssistControl.ResetScene();
            AI.Brain.BrainLoop.ResetScene();
            AI.Brain.VisionTick.ResetScene();
            PilotProfile.ResetScene();
            AI.Sensors.PreWarning.ResetScene();
            AI.Sensors.MissileIlluminatorTracker.Reset();
            AI.Sensors.DatalinkCoverage.Reset();
            Patches.OwnSensors.Reset();
            AI.Assist.SpoofKill.Reset();
            AI.Brain.RadarDefence.Reset();
            CnoEvilCompat.ResetScene();
            ImprovedAiCompat.ResetScene();
            HydraCompat.ResetScene();
            PatchGuard.Reset();
            Patches.PhysicsGuard.Reset();
            ModLog.ResetScene();
            UnityLogCapture.ResetScene();
            Perf.Reset();
            DevMode.ResetScene();
            Net.ServerDebugPublisher.Reset();
            Net.ClientDebugState.Reset();
            DebugOverlay.SelectedId = 0;
        }

        private void OnDestroy()
        {
            if (!_active)
            {
                ModLog.CloseFile();
                return;
            }
            _active = false;
            try
            {
                UnityLogCapture.Shutdown();
                SceneManager.sceneLoaded -= OnSceneLoaded;
                NucleusConfig.HostCombatState.SettingChanged -= OnHostingChanged;
                Config.SettingChanged -= OnConfigChanged;
                BrainHost.ApplyAll(false);
                _harmony?.UnpatchSelf();
                if (_overlay != null)
                {
                    Destroy(_overlay);
                }
                if (_runner != null)
                {
                    Destroy(_runner);
                }
                ResetAll();
                Net.NucleusNet.ResetAll();
                TraceLog.Shutdown();
                ModLog.Always(ModInfo.Name + " unloaded: patches removed, bots returned to vanilla.");
            }
            catch (Exception e)
            {
                Logger.LogError("Unload failed: " + e);
            }
            finally
            {
                ModLog.CloseFile();
            }
        }
    }
}
