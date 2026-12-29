using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Inputs for <see cref="SelfDefencePolicy.AllowAirEngagement"/>.</summary>
    public struct SelfDefenceInput
    {
        /// <summary>True for Strike, SEAD, or SOJ sorties (or unassigned AG/ARM-carrying strike sorties).</summary>
        public bool IsAgMission;
        /// <summary>True while the aircraft still carries primary AG or ARM stores.</summary>
        public bool HasPrimaryAg;
        public bool HasAaMissile;
        public float Range;
        /// <summary>Configured self-defence radius (m), capped to 10 km while carrying primary AG/ARM stores.</summary>
        public float SelfDefRadius;
        /// <summary>Bandit's angle off its nose to us (deg; 0 = bandit pointing straight at us).</summary>
        public float HisAtaDeg;
        /// <summary>Bandit's own true speed (m/s).</summary>
        public float HisSpeedMps;
        /// <summary>True if the bandit is a helicopter or tiltwing (e.g. VL-49 Tarantula, UH-90 Ibis, SAH-46 Chicane).</summary>
        public bool TargetIsHelo;
        /// <summary>True if this bandit is actively radar-locking / painting us.</summary>
        public bool BanditLockedUs;
        /// <summary>RiskMap threat at own position/band (NaN if unavailable).</summary>
        public float LocalRisk;
        /// <summary>Acceptable level of risk for the mission (NaN if unavailable).</summary>
        public float Alr;
        /// <summary>True if the target sits inside known enemy SAM cover.</summary>
        public bool TargetInSamCover;
        /// <summary>Seconds this Strike/SEAD/SOJ bot has spent continuously in offensive A-A modes (WVR/Merge/Guns) while carrying primary AG stores.</summary>
        public float OffMissionSeconds;
        /// <summary>V6: already in a dogfight with this bandit (looser limits to stay than to start).</summary>
        public bool Engaged;
        /// <summary>V35: he is behind us with his nose on (<see cref="Separation.OnTail"/>).</summary>
        public bool OnTail;
    }

    /// <summary>
    /// Pure self-defence and hot-zone discipline policy for Strike/SEAD/SOJ sorties carrying primary AG/ARM stores.
    /// Prevents supersonic SEAD/Strike jets from abandoning their mission to PvP slow helicopters (e.g. Tarantula)
    /// or chase bandits inside red SAM zones.
    /// </summary>
    public static class SelfDefencePolicy
    {
        public const float PrimaryAgMaxSelfDefM = 10000f;
        public const float HeloLockedSelfDefM = 5000f;
        public const float HotZoneLockedSelfDefM = 6000f;
        public const float PointBlankSurvivalM = 2500f;
        public const float MaxOffMissionSeconds = 15f;
        public const float FastMoverMinSpeedMps = 90f;
        public const float BanditClosingMinMps = 30f;

        /// <summary>
        /// V6: a running dogfight goes on inside this range while the bandit's nose is within <see cref="EngagedHisAtaDeg"/>. His nose swings
        /// through the 55° entry limit several times in one turning fight, and each swing used to drop the bot to vanilla flying.
        /// </summary>
        public const float EngagedRangeM = 5000f;
        public const float EngagedHisAtaDeg = 100f;

        /// <summary>
        /// Returns true if a Strike/SEAD/SOJ bot is allowed to engage an enemy air unit in BVR (<paramref name="isWvr"/> = false)
        /// or WVR (<paramref name="isWvr"/> = true).
        /// </summary>
        public static bool AllowAirEngagement(in SelfDefenceInput inp, bool isWvr)
        {
            if (!inp.IsAgMission || !inp.HasPrimaryAg)
            {
                return true;
            }

            // 0. V35: with a bandit on our tail there is nothing to go back to: not the task, not the way out of the red zone.
            if (isWvr && inp.OnTail)
            {
                return true;
            }

            // 1. Do not abandon a Strike/SEAD sortie to chase distant helicopters, but defend immediately if the helicopter
            // is radar-locking us (<= 5 km), pointing weapons at us (<= 4 km, HisAta <= 45°), or inside close self-defence (<= 3.5 km with A-A).
            if (inp.TargetIsHelo)
            {
                if (inp.OffMissionSeconds >= MaxOffMissionSeconds)
                {
                    return false;
                }
                if (inp.BanditLockedUs && inp.Range <= HeloLockedSelfDefM)
                {
                    return true;
                }
                if (inp.Range <= 4000f && inp.HisAtaDeg <= 45f)
                {
                    return true;
                }
                return inp.HasAaMissile && inp.Range <= 3500f;
            }

            // 2. Hot-zone discipline: never dogfight inside a red SAM zone (localRisk > ALR) — let MissileDefeat / Separate
            // pull the aircraft out to a safer zone first instead of turning under active SAM fire.
            bool ownInRedZone = !float.IsNaN(inp.LocalRisk) && !float.IsNaN(inp.Alr)
                && inp.Alr > 0.01f && inp.LocalRisk > inp.Alr;
            if (ownInRedZone)
            {
                return false;
            }
            if (inp.TargetInSamCover && inp.Range > 4000f)
            {
                return false;
            }

            // 3. Mission-abandonment cap: do not spend > 15 s dogfighting while still carrying primary AG/ARM stores
            // unless a bandit is point-blank and pointing directly at us.
            if (inp.OffMissionSeconds >= MaxOffMissionSeconds)
            {
                return isWvr && inp.Range <= 2000f && inp.HisAtaDeg <= 45f;
            }

            // 4. Bandit's own closing velocity toward us (not our own speed toward a slow/stationary target!).
            float rad = inp.HisAtaDeg * (float)(Math.PI / 180.0);
            float hisClosing = inp.HisSpeedMps * (float)Math.Cos(rad);
            bool genuineFastThreat = inp.BanditLockedUs
                || (inp.HisSpeedMps >= FastMoverMinSpeedMps && inp.HisAtaDeg <= 55f && hisClosing >= BanditClosingMinMps);

            float capRadius = Math.Min(inp.SelfDefRadius > 0f ? inp.SelfDefRadius : PrimaryAgMaxSelfDefM, PrimaryAgMaxSelfDefM);
            if (!isWvr)
            {
                return inp.HasAaMissile && inp.Range <= capRadius && genuineFastThreat;
            }
            // WVR: unconditional survival inside 2.5 km; on 2.5..10 km require genuine closing threat or lock.
            if (inp.Range <= PointBlankSurvivalM)
            {
                return true;
            }
            if (inp.Engaged && inp.Range <= EngagedRangeM && inp.HisSpeedMps >= FastMoverMinSpeedMps && inp.HisAtaDeg <= EngagedHisAtaDeg)
            {
                return true;
            }
            return inp.Range <= capRadius && genuineFastThreat;
        }
    }
}
