using System;
using System.Collections.Generic;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Pure.Brain;
using UnityEngine;

namespace Nucleus.AI.Brain
{
    /// <summary>
    /// The pilot's own eyes and lookout (0.16.2, R2 / R3), at the skill rate per bot with a random stagger. The lookout
    /// (<see cref="LookoutScan"/>) points the eyes: a sector scan, or the predicted bandit with check-six glances. Every enemy aircraft
    /// within reach is tested by <see cref="Vision"/> (size, afterburner, flares, night, sun glare, gaze / peripheral / blind zone),
    /// then for clouds (<c>LevelInfo.GetCloudOcclusion</c>) and terrain (a linecast, as vanilla <c>Unit.LineOfSight</c>). A sighting goes
    /// to <see cref="PilotBrain.Memory"/> only: the faction picture is untouched (brain only). Candidates come from
    /// <c>UnitRegistry.allAircraft</c>, so an aircraft the faction does not track can be seen. Server only (the brain runs there).
    /// </summary>
    internal static class VisionTick
    {
        /// <summary>The shared candidate list is rebuilt this often, s.</summary>
        private const float CandidateRefresh = 1f;

        /// <summary>No eyes reach farther (10 nm cap × eyesight × afterburner, rounded up), m.</summary>
        private const float MaxReach = 40000f;

        /// <summary>The lookout watches the target while it is this close, m.</summary>
        private const float TrackRange = 15000f;

        private static readonly List<Aircraft> Candidates = new List<Aircraft>(64);
        private static float _candidatesAt = float.NegativeInfinity;
        private static AccessTools.FieldRef<Unit, List<IRSource>> _irSources;
        private static bool _irTried;
        private static AccessTools.FieldRef<JetNozzle, float> _nozzleDryIrMax;
        private static bool _nozzleDryIrTried;
        private static readonly Dictionary<AircraftDefinition, float> BaselineIrCache = new Dictionary<AircraftDefinition, float>(16);
        private static AccessTools.FieldRef<DuctedFan, float> _fanIrMin;
        private static bool _fanIrMinTried;
        private static readonly Dictionary<AircraftDefinition, float> IdleIrCache = new Dictionary<AircraftDefinition, float>(16);

        public static void ResetScene()
        {
            Candidates.Clear();
            BaselineIrCache.Clear();
            IdleIrCache.Clear();
            _candidatesAt = float.NegativeInfinity;
        }

        public static void Tick(BrainContext c)
        {
            PilotBrain b = c.B;
            b.NextVisionAt = c.Now + Rng.Main.Jitter(PilotSkill.VisionTickSeconds.At(c.Skill), 0.2f);
            Aircraft own = c.Aircraft;
            if (own == null)
            {
                return;
            }
            Transform tf = own.transform;
            GlobalPosition ownPos = own.GlobalPosition();

            // Lookout: where the eyes point.
            bool hasTrack = false;
            Vec3 trackBody = Vec3.Zero;
            if (b.Geo.Valid && (object)b.Target != null && b.Geo.Range <= TrackRange)
            {
                GlobalPosition predicted = b.Geo.Pos + b.Geo.Vel * Mathf.Clamp(c.Now - b.Geo.At, 0f, 10f);
                Vector3 local = tf.InverseTransformDirection(predicted - ownPos);
                trackBody = new Vec3(local.x, local.y, local.z);
                hasTrack = true;
            }
            b.GazeBody = LookoutScan.Step(ref b.Lookout, c.Now, c.Skill, hasTrack, trackBody, Rng.Main.NextDouble(), out bool changed);
            if (changed)
            {
                FocusTrace.Gaze(c, b.Lookout.Kind);
            }

            RefreshCandidates(c.Now);
            VisionParams p = BrainConfig.Vision;
            // All-weather / day-night HUD parity: night, clouds, and sun glare do not blind bots (players see HMD/HUD icons).
            VisionScene scene = default;
            FactionHQ hq = own.NetworkHQ;
            Vector3 ownLocal = tf.position;
            for (int i = 0; i < Candidates.Count; i++)
            {
                Aircraft t = Candidates[i];
                if (t == null || t.disabled || ReferenceEquals(t, own) || t.NetworkHQ == null || t.NetworkHQ == hq)
                {
                    continue;
                }
                Vector3 to = t.GlobalPosition() - ownPos;
                float dist = to.magnitude;
                if (dist > MaxReach)
                {
                    continue;
                }
                Vector3 bodyLocal = tf.InverseTransformDirection(to);
                VisionZone zone = Vision.Zone(in p, new Vec3(bodyLocal.x, bodyLocal.y, bodyLocal.z), b.GazeBody);
                if (zone == VisionZone.Blind)
                {
                    continue;
                }
                var target = new VisionTarget
                {
                    Radius = t.maxRadius,
                    VanillaMeters = t.GetVisibility(),
                    Afterburner = InAfterburner(t),
                    Flare = DroppingFlares(t),
                };
                float range = Vision.Range(in p, in target, in scene, new Vec3(to.x, to.y, to.z), c.Skill);
                if (!Vision.InSight(in p, zone, dist, range))
                {
                    continue;
                }
                Vector3 tLocal = t.transform.position;
                if (Physics.Linecast(ownLocal, tLocal, out RaycastHit hit, PhysicsLayers.StaticsMask)
                    && (hit.point - tLocal).sqrMagnitude > 4f * t.maxRadius * t.maxRadius)
                {
                    continue; // terrain or a building in between (vanilla Unit.LineOfSight)
                }
                if (b.MarkSeen(t.persistentID.Id, c.Now, SenseLane.Visual, Perception.SeenMemory, t, out float gap))
                {
                    FocusTrace.See(c.Bot, t, SenseLane.Visual, gap, range, zone == VisionZone.Gaze ? 0 : 1);
                }
            }
        }

        private static void RefreshCandidates(float now)
        {
            if (now - _candidatesAt < CandidateRefresh && now >= _candidatesAt)
            {
                return;
            }
            _candidatesAt = now;
            Candidates.Clear();
            foreach (Aircraft a in UnitRegistry.allAircraft)
            {
                if (a != null && !a.disabled)
                {
                    Candidates.Add(a);
                }
            }
        }

        internal static bool InAfterburner(Aircraft t)
        {
            EngineData d = EngineBook.Get(t);
            return d != null && d.HasAfterburner && t.GetInputs().throttle > d.MilThrottle + 0.001f;
        }

        internal static bool DroppingFlares(Aircraft t)
        {
            if (!_irTried)
            {
                _irTried = true;
                try
                {
                    _irSources = AccessTools.FieldRefAccess<Unit, List<IRSource>>("IRSources");
                }
                catch (Exception)
                {
                    _irSources = null;
                }
            }
            if (_irSources == null)
            {
                return false;
            }
            List<IRSource> list = _irSources(t);
            if (list == null)
            {
                return false;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].flare)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 0.20.8 / 0.22.9: peak single non-flare engine IR intensity on <paramref name="a"/> (returns 1.5 if unreadable).
        /// Matches Nuclear Option's <c>IRSeeker</c> physics, which locks one <c>IRSource</c> via <c>Unit.GetIRSource()</c>
        /// rather than summing across multiple engines.
        /// </summary>
        internal static float EngineIrIntensity(Aircraft a)
        {
            if (a == null)
            {
                return 1.5f;
            }
            if (!_irTried)
            {
                _irTried = true;
                try
                {
                    _irSources = AccessTools.FieldRefAccess<Unit, List<IRSource>>("IRSources");
                }
                catch (Exception)
                {
                    _irSources = null;
                }
            }
            if (_irSources == null)
            {
                return 1.5f;
            }
            List<IRSource> list = _irSources(a);
            if (list == null || list.Count == 0)
            {
                return 1.5f;
            }
            float max = 0f;
            for (int i = 0; i < list.Count; i++)
            {
                IRSource s = list[i];
                if (s != null && !s.flare && s.intensity > max)
                {
                    max = s.intensity;
                }
            }
            return max;
        }

        /// <summary>
        /// 0.22.4 / 0.22.9: combat-representative single-engine IR intensity for <c>RiskMap</c> / <c>IrRiskScale</c> planning.
        /// Grounded/taxiing aircraft use the cached per-airframe cruise baseline so idle jets on the ramp still reflect their
        /// true IR class; airborne aircraft track live <see cref="EngineIrIntensity"/> with a gentle cruise floor so throttling
        /// down or lighting afterburner updates <c>IrRiskScale</c> dynamically.
        /// </summary>
        internal static float CombatIrIntensity(Aircraft a)
        {
            float live = EngineIrIntensity(a);
            if (a == null || a.definition == null)
            {
                return live;
            }
            if (!BaselineIrCache.TryGetValue(a.definition, out float baseline))
            {
                baseline = MeasureBaselineIr(a);
                BaselineIrCache[a.definition] = baseline;
            }
            if (baseline <= 0f)
            {
                return live;
            }
            float floor = a.radarAlt > 15f ? baseline * 0.55f : baseline;
            return Mathf.Max(live, floor);
        }

        /// <summary>
        /// Tracker #71: IR intensity of the hottest engine at idle throttle, cached per aircraft type (0 = no engine found). A target that defends
        /// against an IR missile cuts its throttle, so this and not the live heat decides how many flares break the lock.
        /// </summary>
        internal static float IdleIrIntensity(Aircraft a)
        {
            if (a == null || a.definition == null)
            {
                return 0f;
            }
            if (!IdleIrCache.TryGetValue(a.definition, out float idle))
            {
                idle = MeasureIdleIr(a);
                IdleIrCache[a.definition] = idle;
            }
            return idle;
        }

        private static float MeasureIdleIr(Aircraft a)
        {
            float max = 0f;
            foreach (JetNozzle n in a.GetComponentsInChildren<JetNozzle>(true))
            {
                max = Mathf.Max(max, n.GetIRMin());
            }
            foreach (TurbineEngine t in a.GetComponentsInChildren<TurbineEngine>(true))
            {
                max = Mathf.Max(max, t.GetIRMin());
            }
            if (!_fanIrMinTried)
            {
                _fanIrMinTried = true;
                try
                {
                    _fanIrMin = AccessTools.FieldRefAccess<DuctedFan, float>("IRMin");
                }
                catch (Exception)
                {
                    _fanIrMin = null;
                }
            }
            if (max <= 0f && _fanIrMin != null)
            {
                foreach (DuctedFan f in a.GetComponentsInChildren<DuctedFan>(true))
                {
                    max = Mathf.Max(max, _fanIrMin(f));
                }
            }
            return max;
        }

        private static float MeasureBaselineIr(Aircraft a)
        {
            float maxBaseline = 0f;
            JetNozzle[] nozzles = a.GetComponentsInChildren<JetNozzle>(true);
            if (nozzles != null && nozzles.Length > 0)
            {
                if (!_nozzleDryIrTried)
                {
                    _nozzleDryIrTried = true;
                    try
                    {
                        _nozzleDryIrMax = AccessTools.FieldRefAccess<JetNozzle, float>("IRMax");
                    }
                    catch (Exception)
                    {
                        _nozzleDryIrMax = null;
                    }
                }
                for (int i = 0; i < nozzles.Length; i++)
                {
                    JetNozzle n = nozzles[i];
                    if (n == null)
                    {
                        continue;
                    }
                    float totalMax = n.GetIRMax();
                    float dryMax = _nozzleDryIrMax != null ? _nozzleDryIrMax(n) : totalMax * 0.45f;
                    float abMax = Mathf.Max(0f, totalMax - dryMax);
                    float cruise = dryMax * 0.75f + abMax * 0.15f;
                    if (cruise > maxBaseline)
                    {
                        maxBaseline = cruise;
                    }
                }
            }
            TurbineEngine[] turbines = a.GetComponentsInChildren<TurbineEngine>(true);
            if (turbines != null && turbines.Length > 0)
            {
                for (int i = 0; i < turbines.Length; i++)
                {
                    TurbineEngine t = turbines[i];
                    if (t == null)
                    {
                        continue;
                    }
                    float cruise = t.GetIRMax() * 0.65f;
                    if (cruise > maxBaseline)
                    {
                        maxBaseline = cruise;
                    }
                }
            }
            return maxBaseline;
        }
    }
}
