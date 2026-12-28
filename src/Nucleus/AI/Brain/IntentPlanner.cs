using Nucleus.AI.Risk;
using Nucleus.AI.Tactics;
using Nucleus.Core;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Director;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// 0.35: runs alongside <see cref="ModeArbiter"/> at 4 Hz to maintain a parallel look-ahead tactical chain
    /// (<see cref="PilotBrain.Intent"/>): next-step intent, secondary threat contact, SAM-boundary look-ahead,
    /// and preferred turn/beam side. Zero per-tick allocations.
    /// </summary>
    internal static class IntentPlanner
    {
        private const float SamLookAheadSeconds = 6f;

        public static void Update(BrainContext c)
        {
            PilotBrain b = c.B;
            uint primaryId = (object)b.Target != null && b.Target != null ? b.Target.persistentID.Id : 0u;

            // Find second-closest threatening enemy contact (different from primary target) & count nearby hostiles.
            uint secId = 0;
            float secRange = float.MaxValue;
            int nearbyEnemies = 0;
            for (int i = 0; i < b.ContactCount; i++)
            {
                ContactView cv = b.Contacts[i];
                if (cv.Id == 0 || cv.Unit == null || cv.Unit.disabled)
                {
                    continue;
                }
                if (cv.Range <= 18000f)
                {
                    nearbyEnemies++;
                }
                if (cv.Id != primaryId && cv.Range < secRange && cv.Range <= 25000f)
                {
                    secRange = cv.Range;
                    secId = cv.Id;
                }
            }

            // Friendly Clear-Six check (without modifying target selection).
            uint clearSixId = 0;
            float clearSixSign = 0f;
            Unit clearSix = AI.Element.ElementController.FindClearSixTarget(c.Bot, c.Now);
            if (clearSix != null && !clearSix.disabled && clearSix.persistentID.Id != primaryId)
            {
                clearSixId = clearSix.persistentID.Id;
                clearSixSign = TacticalPlanner.TurnSign(c.Vel, BrainContext.V(clearSix.GlobalPosition()) - c.Self);
            }

            // Home airbase turn direction.
            float homeSign = 0f;
            Airbase home = c.Hq != null ? c.Hq.GetNearestAirbase(c.Aircraft.transform.position) : null;
            if (home != null && home.center != null)
            {
                homeSign = TacticalPlanner.TurnSign(c.Vel, BrainContext.V(home.center.GlobalPosition()) - c.Self);
            }

            // Primary target turn direction.
            float targetSign = 0f;
            if (b.Geo.Valid)
            {
                targetSign = TacticalPlanner.TurnSign(c.Vel, BrainContext.V(b.Geo.Pos) - c.Self);
            }

            // Director mission anchor turn direction.
            bool hasAnchor = c.Bot.Assignment != null && c.Bot.Assignment.HasAnchor;
            float missionSign = 0f;
            if (hasAnchor)
            {
                XZ anc = c.Bot.Assignment.Anchor;
                missionSign = TacticalPlanner.TurnSign(c.Vel, new Vec3((float)anc.X - c.Self.X, 0f, (float)anc.Z - c.Self.Z));
            }

            // 6-second SAM boundary look-ahead via RiskMap: detect if our current heading enters SAM risk > ALR
            // and pick left vs right escape side early.
            bool samAhead = false;
            float samEscapeSign = 0f;
            if (RiskConfig.On && c.Hq != null && c.Speed > 30f)
            {
                RiskGrid grid = RiskMap.GridOf(c.Hq);
                if (grid != null)
                {
                    float alr = RiskRoutes.AlrOf(c.Bot);
                    int band = RiskConfig.Bands.Of(c.RadarAlt);
                    RiskMask mask = RiskRoutes.MaskOf(c.Bot, ignoreAir: true);
                    Vec3 flatDir = c.Vel.Flat.Normalized;
                    float probeDist = Mathf.Clamp(c.Speed * SamLookAheadSeconds, 1500f, 6000f);
                    float aheadX = c.Self.X + flatDir.X * probeDist;
                    float aheadZ = c.Self.Z + flatDir.Z * probeDist;
                    if (grid.RiskAt(aheadX, aheadZ, band, mask) > alr)
                    {
                        samAhead = true;
                        Vec3 leftDir = Vec3.RotateY(flatDir, -75f);
                        Vec3 rightDir = Vec3.RotateY(flatDir, 75f);
                        float leftRisk = grid.RiskAt(c.Self.X + leftDir.X * 4000f, c.Self.Z + leftDir.Z * 4000f, band, mask);
                        float rightRisk = grid.RiskAt(c.Self.X + rightDir.X * 4000f, c.Self.Z + rightDir.Z * 4000f, band, mask);
                        if (Mathf.Abs(leftRisk - rightRisk) > 0.03f)
                        {
                            samEscapeSign = leftRisk < rightRisk ? -1f : 1f;
                        }
                        else
                        {
                            samEscapeSign = homeSign;
                        }
                    }
                }
            }

            bool isAwacs = PilotProfile.Loadout(c.Bot).IsAwacs
                || (c.Bot.Assignment != null && c.Bot.Assignment.Role == MissionType.Awacs);
            bool isStrikeOrSupport = c.Bot.Assignment != null
                && (c.Bot.Assignment.Role == MissionType.Strike || c.Bot.Assignment.Role == MissionType.Sead
                    || c.Bot.Assignment.Role == MissionType.Soj);

            var snap = new TacticalSnapshot
            {
                Primary = b.Mode,
                ShouldRtb = b.ShouldRtb,
                ArmedAa = c.Own.Armed,
                HasTarget = b.Target != null && b.Geo.Valid,
                TargetInWvr = b.Wvr.InWvr.On,
                TargetRange = b.Geo.Valid ? b.Geo.Range : float.MaxValue,
                IsAwacs = isAwacs,
                IsStrikeOrSupport = isStrikeOrSupport,
                HasMissionAnchor = hasAnchor,
                Outnumbered = nearbyEnemies >= 3,
                SecondaryTargetId = secId,
                SecondaryRange = secId != 0 ? secRange : 0f,
                ClearSixTargetId = clearSixId,
                SamBoundaryAhead = samAhead,
                HomeTurnSign = homeSign,
                TargetTurnSign = targetSign,
                ClearSixTurnSign = clearSixSign,
                SamEscapeTurnSign = samEscapeSign,
                MissionTurnSign = missionSign,
            };

            b.Intent = TacticalPlanner.Evaluate(in snap);
        }
    }
}
