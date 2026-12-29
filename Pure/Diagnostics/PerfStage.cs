using System;

namespace Nucleus.Pure.Diagnostics
{
    /// <summary>Measured parts of the expensive subsystems (<c>Perf.Stage</c>). A stage's time is also part of its subsystem's total.</summary>
    public enum PerfStage : byte
    {
        BrainPerceive,
        BrainVision,
        BrainTarget,
        BrainDecide,
        BrainCover,
        BrainLaunch,
        BrainAux,
        BrainFly,

        DirectorKnowledge,
        DirectorObjectives,
        DirectorWorthy,
        DirectorSead,
        DirectorDead,
        DirectorAwacs,
        DirectorSupport,
        DirectorDefence,
        DirectorStanding,
        DirectorDeployments,
        DirectorPackages,
        DirectorCandidates,
        DirectorPlan,
        DirectorUpgrades,
        DirectorDeploy,
        DirectorOptions,
        DirectorChoose,
        /// <summary>The game creating an aircraft for the director (its cost, not the mod's).</summary>
        DirectorGameSpawn,

        LogisticsAssignments,
        LogisticsUnits,
        LogisticsVehicles,
        LogisticsShuttle,
        LogisticsRadar,
        LogisticsRepair,
        LogisticsAirbaseAd,
        LogisticsHoldAd,
        LogisticsAmmo,
        LogisticsBind,
        LogisticsDispatch,

        PatchesFilterInputs,
        PatchesDetectTarget,
        PatchesRadarReturn,
        PatchesMissileTargets,
        PatchesBotSpawn,

        OverlayDebug,
        OverlayDirectorMap,
    }

    public static class PerfStages
    {
        public static readonly int Count = Enum.GetValues(typeof(PerfStage)).Length;

        private static readonly Subsystem[] Parents = new Subsystem[Count];
        private static readonly string[] Names = Build();

        public static Subsystem Parent(PerfStage s) => Parents[(int)s];

        /// <summary>"Brain.cover": the subsystem and the stage, a cached string.</summary>
        public static string Name(PerfStage s) => Names[(int)s];

        private static string[] Build()
        {
            var names = new string[Count];
            for (int i = 0; i < Count; i++)
            {
                string raw = ((PerfStage)i).ToString();
                for (int k = 0; k < Subsystems.Count; k++)
                {
                    string sub = Subsystems.Names[k];
                    if (raw.Length > sub.Length && raw.StartsWith(sub, StringComparison.Ordinal))
                    {
                        Parents[i] = (Subsystem)k;
                        names[i] = sub + "." + char.ToLowerInvariant(raw[sub.Length]) + raw.Substring(sub.Length + 1);
                    }
                }
            }
            return names;
        }
    }
}
