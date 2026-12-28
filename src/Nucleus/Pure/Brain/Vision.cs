using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Tunables of the pilot's own eyes (config <c>Brain.Vision</c>).</summary>
    public struct VisionParams
    {
        /// <summary>Day range against a target of <see cref="RefRadius"/>, m (FreeFalcon <c>eyeball.cpp</c>: 5 nm for an F-16).</summary>
        public float BaseMeters;
        /// <summary>Target radius (<c>Unit.maxRadius</c>) that is seen at <see cref="BaseMeters"/>, m.</summary>
        public float RefRadius;
        public float MinMeters;
        /// <summary>Cap of the size-scaled range, m (FreeFalcon: 10 nm).</summary>
        public float MaxMeters;
        /// <summary>Half-angle of the cone the pilot is looking into, deg.</summary>
        public float GazeHalfDeg;
        /// <summary>Range outside the gaze cone (peripheral vision) as a fraction of the full range.</summary>
        public float PeripheralFactor;
        /// <summary>Anything this close is seen anywhere outside the blind cone, m.</summary>
        public float CloseMeters;
        /// <summary>Half-angle of the blind cone behind the tail and below the wings, deg.</summary>
        public float BlindConeDeg;
        /// <summary>Range multiplier at night.</summary>
        public float NightFactor;
        /// <summary>Range multiplier of a target in afterburner (by day); at night an afterburner is seen at the full day range.</summary>
        public float AfterburnerFactor;
        /// <summary>Range multiplier of a target that is dropping flares.</summary>
        public float FlareFactor;
        /// <summary>Target within this angle of the sun (daylight) is hidden by glare, deg.</summary>
        public float SunGlareDeg;
        public float SunGlareFactor;

        public static VisionParams Default => new VisionParams
        {
            BaseMeters = 9260f,
            RefRadius = 7.5f,
            MinMeters = 2000f,
            MaxMeters = 18520f,
            GazeHalfDeg = 30f,
            PeripheralFactor = 0.35f,
            CloseMeters = 1500f,
            BlindConeDeg = 30f,
            NightFactor = 1f,
            AfterburnerFactor = 1.5f,
            FlareFactor = 1.5f,
            SunGlareDeg = 0f,
            SunGlareFactor = 1f,
        };
    }

    /// <summary>What makes one target easier or harder to see.</summary>
    public struct VisionTarget
    {
        /// <summary>Half the largest dimension, m (<c>Unit.maxRadius</c>).</summary>
        public float Radius;
        /// <summary>Vanilla sight range of this target (<c>GetVisibility() × magnification</c>, includes the gun / launch flash), m.</summary>
        public float VanillaMeters;
        public bool Afterburner;
        public bool Flare;
    }

    /// <summary>Light conditions of the scene.</summary>
    public struct VisionScene
    {
        public bool Night;
        /// <summary>Unit direction toward the sun (world), zero when the sun is down or unknown.</summary>
        public Vec3 SunDir;
    }

    /// <summary>Where a target lies in the observer's field of view.</summary>
    public enum VisionZone : byte
    {
        /// <summary>Inside the gaze cone: full range.</summary>
        Gaze,
        /// <summary>In the field of view, outside the gaze: peripheral range.</summary>
        Peripheral,
        /// <summary>Behind the tail and below the wings: not seen.</summary>
        Blind,
    }

    /// <summary>
    /// The pilot's own eyes (0.16.2, R3): a FreeFalcon-like visual model (<c>eyeball.cpp</c>). The range is the target's size scaled
    /// from 5 nm for an F-16 (capped at 10 nm), times cues (afterburner, flares), night and sun glare, never below the vanilla sight
    /// range (which carries the gun / launch flash); full inside the gaze cone, reduced in peripheral vision, none in the blind cone.
    /// Pure: no Unity types; directions in body axes are +x right, +y up, +z forward.
    /// </summary>
    public static class Vision
    {
        /// <summary>Size-scaled day range, m, times the skill's eyesight.</summary>
        public static float DayRange(in VisionParams p, float radius, float skill)
        {
            float refR = p.RefRadius > 0.1f ? p.RefRadius : 7.5f;
            float r = p.BaseMeters * Math.Max(0f, radius) / refR;
            r = r < p.MinMeters ? p.MinMeters : r > p.MaxMeters ? p.MaxMeters : r;
            return r * PilotSkill.EyesightFactor.At(skill);
        }

        /// <summary>Full (gaze) range against <paramref name="t"/> with the cues and light, m.</summary>
        public static float Range(in VisionParams p, in VisionTarget t, in VisionScene sc, Vec3 toTargetWorld, float skill)
        {
            float day = DayRange(in p, t.Radius, skill);
            float r = day;
            if (sc.Night)
            {
                r *= p.NightFactor;
                if (t.Afterburner)
                {
                    r = Math.Max(r, day);
                }
            }
            else if (t.Afterburner)
            {
                r *= p.AfterburnerFactor;
            }
            if (t.Flare)
            {
                r = Math.Max(r, (sc.Night ? day : r) * p.FlareFactor);
            }
            if (!sc.Night && sc.SunDir.SqrLength > 0.5f && p.SunGlareDeg > 0f && Vec3.Angle(toTargetWorld, sc.SunDir) < p.SunGlareDeg)
            {
                r *= p.SunGlareFactor;
            }
            return Math.Max(r, t.VanillaMeters);
        }

        /// <summary>The zone of a target at <paramref name="bodyDir"/> for a pilot looking along <paramref name="bodyGaze"/> (body axes).</summary>
        public static VisionZone Zone(in VisionParams p, Vec3 bodyDir, Vec3 bodyGaze)
        {
            if (bodyDir.SqrLength < 1e-6f)
            {
                return VisionZone.Gaze;
            }
            if (p.BlindConeDeg > 0f && bodyDir.Y < 0f && Vec3.Angle(bodyDir, new Vec3(0f, 0f, -1f)) < p.BlindConeDeg)
            {
                return VisionZone.Blind;
            }
            if (bodyGaze.SqrLength > 1e-6f && Vec3.Angle(bodyDir, bodyGaze) <= p.GazeHalfDeg)
            {
                return VisionZone.Gaze;
            }
            return VisionZone.Peripheral;
        }

        /// <summary>True when a target at <paramref name="distance"/> in <paramref name="zone"/> is within sight of the full <paramref name="range"/>.</summary>
        public static bool InSight(in VisionParams p, VisionZone zone, float distance, float range)
        {
            switch (zone)
            {
                case VisionZone.Gaze:
                    return distance <= range;
                case VisionZone.Peripheral:
                    return distance <= Math.Max(range * p.PeripheralFactor, Math.Min(range, p.CloseMeters));
                default:
                    return false;
            }
        }

        /// <summary>
        /// Clouds between the two ends (<paramref name="occlusionA"/> / <paramref name="occlusionB"/> = how far each end is under the cloud
        /// deck, 0…1, vanilla <c>LevelInfo.GetCloudOcclusion</c>): one above and one below hides the target.
        /// </summary>
        public static bool CloudBlocks(float occlusionA, float occlusionB) => Math.Abs(occlusionA - occlusionB) > 0.5f;
    }
}
