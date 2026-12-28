using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>
    /// Look-ahead tactical intent held in memory alongside the active <see cref="BrainMode"/>:
    /// what the pilot plans to do next once the current manoeuvre / evasion finishes, used to bias
    /// break direction, beam side, and secondary threat awareness without losing context across mode switches.
    /// </summary>
    public enum NextIntent : byte
    {
        None = 0,
        RecommitWvr = 1,
        RecommitBvr = 2,
        SeparateHome = 3,
        ClearSixAlly = 4,
        ReturnToMission = 5,
        Rtb = 6,
    }

    /// <summary>Snapshot of current tactical state fed into <see cref="TacticalPlanner.Evaluate"/> (4 Hz, zero allocations).</summary>
    public struct TacticalSnapshot
    {
        public BrainMode Primary;
        public bool ShouldRtb;
        public bool ArmedAa;
        public bool HasTarget;
        public bool TargetInWvr;
        public float TargetRange;
        public bool IsAwacs;
        public bool IsStrikeOrSupport;
        public bool HasMissionAnchor;
        public bool Outnumbered;

        /// <summary>Second-closest threatening enemy contact (0 = none), held in memory for parallel awareness / opportunistic shots.</summary>
        public uint SecondaryTargetId;
        public float SecondaryRange;

        /// <summary>Hostile fighter currently threatening a wingman / friendly striker (0 = none).</summary>
        public uint ClearSixTargetId;

        /// <summary>True when our current velocity vector will enter SAM cover above ALR within ~6 seconds.</summary>
        public bool SamBoundaryAhead;

        /// <summary>Preferred horizontal turn sign (-1 left, 0 neutral, +1 right) toward safety / home / next objective.</summary>
        public float HomeTurnSign;
        public float TargetTurnSign;
        public float ClearSixTurnSign;
        public float SamEscapeTurnSign;
        public float MissionTurnSign;
    }

    /// <summary>Result of parallel look-ahead planning stored on <c>PilotBrain.Intent</c>.</summary>
    public struct TacticalIntent
    {
        public NextIntent Next;
        public uint SecondaryTargetId;
        public float SecondaryRange;
        /// <summary>-1 = prefer left turn/beam, +1 = prefer right turn/beam, 0 = no preference.</summary>
        public float PreferTurnSign;
        public bool SamBoundaryAhead;
        public string Reason;

        public static string Name(NextIntent intent)
        {
            switch (intent)
            {
                case NextIntent.RecommitWvr: return "recommit_wvr";
                case NextIntent.RecommitBvr: return "recommit_bvr";
                case NextIntent.SeparateHome: return "separate_home";
                case NextIntent.ClearSixAlly: return "clear_six";
                case NextIntent.ReturnToMission: return "return_mission";
                case NextIntent.Rtb: return "rtb";
                default: return "none";
            }
        }
    }

    /// <summary>
    /// Pure look-ahead planner (4 Hz): maintains a secondary/next-step tactical chain alongside the active
    /// <see cref="BrainMode"/> so evasive turns, missile beams, and dogfight transitions steer toward the
    /// pilot's planned next step rather than reacting blindly.
    /// </summary>
    public static class TacticalPlanner
    {
        public static TacticalIntent Evaluate(in TacticalSnapshot s)
        {
            var r = new TacticalIntent
            {
                SecondaryTargetId = s.SecondaryTargetId,
                SecondaryRange = s.SecondaryRange,
                SamBoundaryAhead = s.SamBoundaryAhead,
                Reason = "",
            };

            if (s.ShouldRtb)
            {
                r.Next = NextIntent.Rtb;
                r.PreferTurnSign = s.SamBoundaryAhead && s.SamEscapeTurnSign != 0f ? s.SamEscapeTurnSign : s.HomeTurnSign;
                r.Reason = s.SamBoundaryAhead ? "rtb_avoid_sam" : "rtb";
                return r;
            }

            if (s.IsAwacs)
            {
                r.Next = NextIntent.ReturnToMission;
                r.PreferTurnSign = s.SamBoundaryAhead && s.SamEscapeTurnSign != 0f ? s.SamEscapeTurnSign : s.HomeTurnSign;
                r.Reason = "awacs_safe";
                return r;
            }

            if (!s.ArmedAa)
            {
                r.Next = s.IsStrikeOrSupport && s.HasMissionAnchor ? NextIntent.ReturnToMission : NextIntent.SeparateHome;
                r.PreferTurnSign = s.SamBoundaryAhead && s.SamEscapeTurnSign != 0f
                    ? s.SamEscapeTurnSign
                    : (r.Next == NextIntent.ReturnToMission ? s.MissionTurnSign : s.HomeTurnSign);
                r.Reason = "winchester_aa";
                return r;
            }

            if (s.SamBoundaryAhead && s.SamEscapeTurnSign != 0f)
            {
                // Pre-steer away from SAM boundary before hard SamCover break-off triggers.
                r.Next = s.Outnumbered ? NextIntent.SeparateHome
                    : (s.HasTarget ? (s.TargetInWvr ? NextIntent.RecommitWvr : NextIntent.RecommitBvr) : NextIntent.ReturnToMission);
                r.PreferTurnSign = s.SamEscapeTurnSign;
                r.Reason = "sam_boundary";
                return r;
            }

            if (s.ClearSixTargetId != 0 && !s.IsStrikeOrSupport)
            {
                r.Next = NextIntent.ClearSixAlly;
                r.SecondaryTargetId = s.ClearSixTargetId;
                r.PreferTurnSign = s.ClearSixTurnSign;
                r.Reason = "ally_six";
                return r;
            }

            if (s.Outnumbered && (s.Primary == BrainMode.MissileDefeat || s.Primary == BrainMode.GunsDefence))
            {
                r.Next = NextIntent.SeparateHome;
                r.PreferTurnSign = s.HomeTurnSign;
                r.Reason = "outnumbered";
                return r;
            }

            if (s.IsStrikeOrSupport && s.HasMissionAnchor)
            {
                r.Next = NextIntent.ReturnToMission;
                r.PreferTurnSign = s.MissionTurnSign != 0f ? s.MissionTurnSign : s.HomeTurnSign;
                r.Reason = "resume_mission";
                return r;
            }

            if (s.HasTarget)
            {
                r.Next = s.TargetInWvr || s.TargetRange <= 12000f ? NextIntent.RecommitWvr : NextIntent.RecommitBvr;
                r.PreferTurnSign = s.TargetTurnSign;
                r.Reason = s.SecondaryTargetId != 0 ? "recommit_multi" : "recommit";
                return r;
            }

            if (s.HasMissionAnchor)
            {
                r.Next = NextIntent.ReturnToMission;
                r.PreferTurnSign = s.MissionTurnSign;
                r.Reason = "station";
                return r;
            }

            r.Next = NextIntent.None;
            return r;
        }

        /// <summary>Horizontal turn sign from <paramref name="fwd"/> toward <paramref name="toGoal"/>: +1 right, -1 left, 0 aligned.</summary>
        public static float TurnSign(Vec3 fwd, Vec3 toGoal)
        {
            Vec3 f = fwd.Flat;
            Vec3 g = toGoal.Flat;
            if (f.SqrLength < 1e-4f || g.SqrLength < 1e-4f)
            {
                return 0f;
            }
            // Unity XZ right-handed cross Y = f.z * g.x - f.x * g.z (>0 means goal is to the right of forward).
            float crossY = f.Z * g.X - f.X * g.Z;
            if (Math.Abs(crossY) < 1e-3f)
            {
                return 0f;
            }
            return crossY > 0f ? 1f : -1f;
        }
    }
}
