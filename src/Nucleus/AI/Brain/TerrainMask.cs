using Nucleus.AI.Terrain;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Terrain;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// 0.17.3 / 0.22.5: reachability-aware terrain masking for missile defence and SAM spike evasion.
    /// At 2 Hz while defending, uses the fast in-memory DEM (<see cref="TerrainMap"/>) via <see cref="TerrainEvasion.FindBestCover"/>
    /// to detect whether the aircraft is already shadowed behind terrain or can dive behind a nearby ridge before missile impact
    /// (<c>timeToCover &lt; tti</c>). The search runs on a background thread (<see cref="CoverWorker"/>): until its answer comes, a few
    /// frames later, the previous manoeuvre goes on. Falls back to Unity <c>Physics.Linecast</c> if the DEM is not ready yet.
    /// </summary>
    internal static class TerrainMask
    {
        private const float RefreshSeconds = 0.5f;
        private const float HoldSeconds = 1.5f;
        private const float RadarRefreshSeconds = 1.0f;
        private const float RadarHoldSeconds = 2.0f;
        /// <summary>"Already in the shadow" is one ray; it is traced again this often, not every physics step.</summary>
        private const float MaskedRefreshSeconds = 0.1f;

        /// <summary>A search answers within a few frames; a later one belongs to a defence that ended meanwhile.</summary>
        private const float StaleSeconds = 1f;

        /// <summary>A hovering helicopter needs a moment to move; the search counts on this speed at least, m/s.</summary>
        private const float HeloMinSpeed = 40f;
        /// <summary>Helicopters evade at 30-35 m above the ground; the cover has to hide them a little higher.</summary>
        private const float HeloClearance = 45f;

        private static readonly CoverWorker Worker = new CoverWorker();

        public static void ResetScene() => Worker.Stop();

        private static readonly float[] FallbackAnglesDeg = { -60f, 60f, -90f, 90f, -120f, 120f };
        private static readonly float[] FallbackDistances = { 1200f, 2500f };

        /// <summary>True when terrain blocks direct LOS between <paramref name="threatPos"/> and the bot.</summary>
        public static bool IsMaskedFrom(BrainContext c, GlobalPosition threatPos)
        {
            if (c.Aircraft == null)
            {
                return false;
            }
            TerrainGrid dem = TerrainMap.Grid;
            if (dem == null)
            {
                return false;
            }
            GlobalPosition ownG = c.Aircraft.GlobalPosition();
            bool curvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
            return TerrainEvasion.IsMasked(dem, ownG.x, ownG.y, ownG.z, threatPos.x, threatPos.y, threatPos.z, curvature);
        }

        /// <summary>
        /// Searches for reachable terrain cover against an incoming <paramref name="missile"/> (or its SARH guiding radar).
        /// Outputs <paramref name="alreadyMasked"/> = true when the aircraft is already in terrain shadow.
        /// </summary>
        public static bool TryFindCover(BrainContext c, Missile missile, bool isRadar, float tti, out Vec3 coverPoint, out bool alreadyMasked,
            bool preferBeamSide = false, float beamSide = 0f)
        {
            using var perf = Perf.Stage(PerfStage.BrainCover);
            coverPoint = default;
            alreadyMasked = false;
            if (BrainConfig.TerrainMask != null && !BrainConfig.TerrainMask.Value)
            {
                return false;
            }
            if (missile == null || c.Aircraft == null)
            {
                return false;
            }

            bool hasSarhLauncher = isRadar && missile.GetSeekerType() == "SARH" && missile.owner != null && !missile.owner.disabled;
            GlobalPosition mslG = missile.GlobalPosition();
            GlobalPosition threatG = hasSarhLauncher ? RadarEye(missile.owner) : mslG;
            TerrainGrid dem = TerrainMap.Grid;
            bool curvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
            PilotBrain b = c.B;
            if (dem != null)
            {
                GlobalPosition ownG = c.Aircraft.GlobalPosition();
                uint id = missile.persistentID.Id;
                TakeResult(b, c.Now, id, false);
                if (b.MaskedFor != id || c.Now - b.MaskedAt >= MaskedRefreshSeconds || c.Now < b.MaskedAt)
                {
                    b.MaskedFor = id;
                    b.MaskedAt = c.Now;
                    b.Masked = TerrainEvasion.IsMasked(dem, ownG.x, ownG.y, ownG.z, threatG.x, threatG.y, threatG.z, curvature);
                }
                alreadyMasked = b.Masked;
                if (c.Now >= b.MaskCheckAt && !b.Cover.Pending)
                {
                    b.MaskCheckAt = c.Now + RefreshSeconds;
                    Vector3 fwd = FlatHeading(c);
                    b.Cover.ThreatId = id;
                    b.Cover.AgainstRadar = false;
                    b.Cover.AskedAt = c.Now;
                    b.Cover.Query = new CoverQuery
                    {
                        Dem = dem,
                        OwnX = ownG.x, OwnY = ownG.y, OwnZ = ownG.z,
                        OwnFwdX = fwd.x, OwnFwdZ = fwd.z,
                        OwnSpeed = c.Speed,
                        ClearanceAgl = Clearance(c),
                        ThreatX = threatG.x, ThreatY = threatG.y, ThreatZ = threatG.z,
                        HasSeparateMissile = hasSarhLauncher,
                        MslX = mslG.x, MslY = mslG.y, MslZ = mslG.z,
                        Tti = tti,
                        HadPrevMask = b.MaskActive, PrevMaskX = b.MaskPoint.X, PrevMaskZ = b.MaskPoint.Z,
                        EarthCurvature = curvature,
                        PreferBeamSide = preferBeamSide,
                        BeamSide = beamSide,
                        MaxCoverDist = preferBeamSide ? 3500f : 6500f,
                        MaxTtiFraction = preferBeamSide ? 0.65f : 0.85f,
                    };
                    Worker.Submit(b.Cover);
                }
                coverPoint = b.MaskPoint;
                return b.MaskActive && c.Now < b.MaskUntil;
            }

            if (b.MaskActive && c.Now < b.MaskUntil && c.Now < b.MaskCheckAt)
            {
                coverPoint = b.MaskPoint;
                return true;
            }
            if (c.Now < b.MaskCheckAt)
            {
                return false;
            }
            b.MaskCheckAt = c.Now + RefreshSeconds;
            Vector3 ownFwd = FlatHeading(c);
            float clearance = Clearance(c);

            // Fallback when DEM is still baking: Unity Physics.Linecast scan.
            Vector3 ownLocal = c.Aircraft.transform.position;
            Vector3 mslLocal = missile.transform.position;
            Vector3 threatLocal = hasSarhLauncher ? threatG.ToLocalPosition() : mslLocal;
            Vector3 toThreat = threatLocal - ownLocal;
            toThreat.y = 0f;
            if (toThreat.sqrMagnitude < 100f)
            {
                b.MaskActive = false;
                return false;
            }
            Vector3 threatDir = toThreat.normalized;
            float fallbackGround = ownLocal.y - c.RadarAlt;
            float bestScore = float.NegativeInfinity;
            Vector3 bestLocal = default;
            bool found = false;

            for (int d = 0; d < FallbackDistances.Length; d++)
            {
                float dist = FallbackDistances[d];
                for (int a = 0; a < FallbackAnglesDeg.Length; a++)
                {
                    float rad = FallbackAnglesDeg[a] * Mathf.Deg2Rad;
                    float cos = Mathf.Cos(rad);
                    float sin = Mathf.Sin(rad);
                    var dir = new Vector3(
                        threatDir.x * cos - threatDir.z * sin,
                        0f,
                        threatDir.x * sin + threatDir.z * cos);

                    Vector3 cand = ownLocal + dir * dist;
                    float groundY = SampleGroundY(cand, fallbackGround);
                    cand.y = groundY + clearance;

                    if (!Physics.Linecast(cand, threatLocal, PhysicsLayers.StaticsMask))
                    {
                        continue;
                    }
                    bool alsoMaskedMsl = !hasSarhLauncher || Physics.Linecast(cand, mslLocal, PhysicsLayers.StaticsMask);
                    float turnCos = Vector3.Dot(ownFwd, dir);
                    float score = 100f + turnCos * 25f - dist * 0.01f + (alsoMaskedMsl ? 15f : 0f);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestLocal = cand;
                        found = true;
                    }
                }
            }

            if (found)
            {
                GlobalPosition gp = bestLocal.ToGlobalPosition();
                b.MaskPoint = BrainContext.V(gp);
                b.MaskUntil = c.Now + HoldSeconds;
                b.MaskActive = true;
                coverPoint = b.MaskPoint;
                return true;
            }
            b.MaskActive = false;
            return false;
        }

        /// <summary>
        /// HT2: the way to terrain that hides a helicopter from <paramref name="missile"/> (or the radar that guides it), only cover it reaches
        /// before the impact. A direction, not a point: the helicopter autopilots brake near their destination, and the tiltwing's sinks there.
        /// </summary>
        public static bool TryHeloCover(BotState bot, Aircraft a, Missile missile, float dist, float tti, float now, out Vector3 dir)
        {
            dir = default;
            TerrainGrid dem = TerrainMap.Grid;
            if (dem == null || !BrainConfig.HeloTerrain.Value || !BrainConfig.TerrainMask.Value)
            {
                return false;
            }
            using var perf = Perf.Stage(PerfStage.BrainCover);
            string seeker = missile.GetSeekerType();
            bool sarh = seeker == "SARH" && missile.owner != null && !missile.owner.disabled;
            bool radar = seeker == "SARH" || seeker == "ARH";
            GlobalPosition own = a.GlobalPosition();
            GlobalPosition msl = missile.GlobalPosition();
            GlobalPosition threat = sarh ? RadarEye(missile.owner) : msl;
            bool curvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value;
            PilotBrain b = bot.Brain;
            uint id = missile.persistentID.Id;
            if (bot.HeloCoverFor != id)
            {
                bot.HeloCoverFor = id;
                bot.HeloCover = 0;
                b.MaskActive = false; // cover from another missile
                b.MaskCheckAt = now;
            }
            TakeResult(b, now, id, false);
            if (b.MaskedFor != id || now - b.MaskedAt >= MaskedRefreshSeconds || now < b.MaskedAt)
            {
                b.MaskedFor = id;
                b.MaskedAt = now;
                b.Masked = TerrainEvasion.IsMasked(dem, own.x, own.y, own.z, threat.x, threat.y, threat.z, curvature);
            }
            if (now >= b.MaskCheckAt && !b.Cover.Pending)
            {
                b.MaskCheckAt = now + RefreshSeconds;
                Vector3 fwd = FlatHeading(a);
                b.Cover.ThreatId = id;
                b.Cover.AgainstRadar = false;
                b.Cover.AskedAt = now;
                b.Cover.Query = new CoverQuery
                {
                    Dem = dem,
                    OwnX = own.x, OwnY = own.y, OwnZ = own.z,
                    OwnFwdX = fwd.x, OwnFwdZ = fwd.z,
                    OwnSpeed = a.speed,
                    MinSpeed = HeloMinSpeed,
                    OnlyReachable = true,
                    ClearanceAgl = HeloClearance,
                    ThreatX = threat.x, ThreatY = threat.y, ThreatZ = threat.z,
                    HasSeparateMissile = sarh,
                    MslX = msl.x, MslY = msl.y, MslZ = msl.z,
                    Tti = tti,
                    HadPrevMask = b.MaskActive, PrevMaskX = b.MaskPoint.X, PrevMaskZ = b.MaskPoint.Z,
                    EarthCurvature = curvature,
                    PreferBeamSide = radar, // never towards a radar missile
                    MaxCoverDist = 3000f,
                    MaxTtiFraction = 0.85f,
                };
                Worker.Submit(b.Cover);
            }
            bool found = b.MaskActive && now < b.MaskUntil;
            if (found)
            {
                dir = new Vector3(b.MaskPoint.X - own.x, 0f, b.MaskPoint.Z - own.z);
                found = dir.sqrMagnitude > 100f * 100f; // else as good as there: the next search is half a second away
                dir.Normalize();
            }
            byte state = b.Masked ? (byte)3 : found ? (byte)2 : b.Cover.Pending ? bot.HeloCover : (byte)1;
            if (state != bot.HeloCover)
            {
                bot.HeloCover = state;
                var e = TraceEvent.Of(Subsystem.Brain, TraceKind.HeloTerrain);
                e.A = "missile";
                e.B = state == 3 ? "masked" : state == 2 ? "cover" : "open";
                e.I0 = id;
                e.F1 = a.radarAlt;
                e.F2 = dist;
                if (found)
                {
                    e.F3 = b.MaskPoint.X;
                    e.F4 = b.MaskPoint.Z;
                }
                e.F6 = tti;
                TraceLog.Emit(ref e, bot);
            }
            return found;
        }

        /// <summary>Proactive terrain cover search against a painting ground/naval radar before a missile is even fired.</summary>
        public static bool TryFindRadarCover(BrainContext c, GlobalPosition radarPos, out Vec3 coverPoint)
        {
            using var perf = Perf.Stage(PerfStage.BrainCover);
            coverPoint = default;
            if (BrainConfig.TerrainMask != null && !BrainConfig.TerrainMask.Value)
            {
                return false;
            }
            TerrainGrid dem = TerrainMap.Grid;
            if (dem == null || c.Aircraft == null)
            {
                return false;
            }
            PilotBrain b = c.B;
            TakeResult(b, c.Now, 0u, true);
            if (c.Now >= b.MaskCheckAt && !b.Cover.Pending)
            {
                b.MaskCheckAt = c.Now + RadarRefreshSeconds;
                Vector3 fwd = FlatHeading(c);
                GlobalPosition ownG = c.Aircraft.GlobalPosition();
                b.Cover.ThreatId = 0u;
                b.Cover.AgainstRadar = true;
                b.Cover.AskedAt = c.Now;
                b.Cover.Query = new CoverQuery
                {
                    Dem = dem,
                    OwnX = ownG.x, OwnY = ownG.y, OwnZ = ownG.z,
                    OwnFwdX = fwd.x, OwnFwdZ = fwd.z,
                    OwnSpeed = c.Speed,
                    ClearanceAgl = Mathf.Max(c.MinAlt + 45f, 100f),
                    ThreatX = radarPos.x, ThreatY = radarPos.y + 15f, ThreatZ = radarPos.z,
                    Tti = float.PositiveInfinity,
                    HadPrevMask = b.MaskActive, PrevMaskX = b.MaskPoint.X, PrevMaskZ = b.MaskPoint.Z,
                    EarthCurvature = TerrainConfig.EarthCurvature == null || TerrainConfig.EarthCurvature.Value,
                    MaxCoverDist = 6500f,
                    MaxTtiFraction = 0.85f,
                };
                Worker.Submit(b.Cover);
            }
            coverPoint = b.MaskPoint;
            return b.MaskActive && c.Now < b.MaskUntil;
        }

        /// <summary>Takes over a finished search. One made for another threat is dropped and a new one may start at once.</summary>
        private static void TakeResult(PilotBrain b, float now, uint threatId, bool againstRadar)
        {
            if (!b.Cover.TryTake(out TerrainCoverResult res))
            {
                return;
            }
            if (b.Cover.ThreatId != threatId || b.Cover.AgainstRadar != againstRadar || now - b.Cover.AskedAt > StaleSeconds)
            {
                b.MaskCheckAt = now;
                return;
            }
            if (res.Found)
            {
                b.MaskPoint = new Vec3((float)res.X, res.Y, (float)res.Z);
                b.MaskUntil = now + (againstRadar ? RadarHoldSeconds : HoldSeconds);
                b.MaskActive = true;
            }
            else
            {
                b.MaskActive = false;
            }
        }

        /// <summary>Where the radar of <paramref name="launcher"/> looks from (<see cref="TerrainEvasion.RadarEyeY"/>).</summary>
        private static GlobalPosition RadarEye(Unit launcher)
        {
            Transform scan = launcher.radar != null ? launcher.radar.GetScanPoint() : null;
            GlobalPosition p = scan != null ? scan.GlobalPosition() : launcher.GlobalPosition();
            p.y = TerrainEvasion.RadarEyeY(p.y, launcher.definition != null ? launcher.definition.height : 0f, scan != null ? p.y : float.NaN);
            return p;
        }

        private static float Clearance(BrainContext c) => Mathf.Max(c.MinAlt + 35f, 85f);

        private static Vector3 FlatHeading(BrainContext c) => FlatHeading(c.Aircraft);

        private static Vector3 FlatHeading(Aircraft a)
        {
            Vector3 fwd = a.rb != null && a.rb.linearVelocity.sqrMagnitude > 25f
                ? a.rb.linearVelocity
                : a.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude > 0.01f)
            {
                fwd.Normalize();
            }
            return fwd;
        }

        private static float SampleGroundY(Vector3 xz, float fallbackY)
        {
            var top = new Vector3(xz.x, Mathf.Max(fallbackY + 2500f, 3500f), xz.z);
            if (Physics.Raycast(top, Vector3.down, out RaycastHit hit, 5000f, PhysicsLayers.StaticsMask))
            {
                return Mathf.Max(hit.point.y, 0f);
            }
            return Mathf.Max(fallbackY, 0f);
        }
    }
}
