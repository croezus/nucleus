using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>What the pilot's head is doing.</summary>
    public enum GazeKind : byte
    {
        /// <summary>Sector scan: no bandit to watch.</summary>
        Scan,
        /// <summary>Eyes on the bandit (FreeFalcon eyeball follows the locked target).</summary>
        Track,
        /// <summary>A glance over the shoulder while tracking.</summary>
        CheckSix,
    }

    /// <summary>Per-pilot state of <see cref="LookoutScan"/>.</summary>
    public struct LookoutState
    {
        public GazeKind Kind;
        public int Sector;
        public float NextSectorAt;
        public float NextCheckSixAt;
        public float CheckSixUntil;
        /// <summary>Side of the last check six (+1 right, -1 left); alternates.</summary>
        public float SixSide;
        public bool Initialized;

        public void Reset()
        {
            this = default;
        }
    }

    /// <summary>
    /// The pilot's lookout (0.16.2, R2): where the eyes point. With no bandit to watch, a sector scan over the front, sides and rear
    /// quarters, a full cycle per skill (<see cref="PilotSkill.ScanCycleSeconds"/>). With a bandit, the eyes stay on its predicted
    /// position (FreeFalcon <c>eyeball.cpp</c>) and glance over a shoulder every <see cref="PilotSkill.CheckSixSeconds"/> for
    /// <see cref="CheckSixDwell"/>. Peripheral vision (<see cref="Vision"/>) still covers the rest. Body axes: +x right, +y up, +z forward.
    /// </summary>
    public static class LookoutScan
    {
        /// <summary>A check-six glance lasts this long, s.</summary>
        public const float CheckSixDwell = 1f;

        /// <summary>Scan sectors: azimuth (deg, + right) and elevation (deg, + up) in body axes.</summary>
        private static readonly float[] SectorAz = { 0f, 45f, 90f, 135f, 0f, -45f, -90f, -135f };
        private static readonly float[] SectorEl = { 0f, 10f, 15f, 20f, 35f, 10f, 15f, 20f };

        public static int SectorCount => SectorAz.Length;

        /// <summary>
        /// Advances the lookout and returns the gaze direction in body axes. <paramref name="hasTrack"/> with <paramref name="trackBodyDir"/>
        /// = the bandit to watch (its predicted direction in body axes). <paramref name="changed"/> is true when <see cref="LookoutState.Kind"/> changed.
        /// </summary>
        public static Vec3 Step(ref LookoutState s, float now, float skill, bool hasTrack, Vec3 trackBodyDir, double random01, out bool changed)
        {
            GazeKind before = s.Kind;
            if (!s.Initialized)
            {
                s.Initialized = true;
                s.Sector = (int)(random01 * SectorAz.Length) % SectorAz.Length;
                s.NextSectorAt = now + Dwell(skill);
                s.NextCheckSixAt = now + PilotSkill.CheckSixSeconds.At(skill) * (float)(0.5 + random01);
                s.SixSide = random01 < 0.5 ? -1f : 1f;
                before = (GazeKind)255;
            }
            Vec3 gaze;
            if (hasTrack && trackBodyDir.SqrLength > 1e-6f)
            {
                if (s.Kind == GazeKind.CheckSix && now < s.CheckSixUntil)
                {
                    gaze = Direction(s.SixSide * 150f, 15f);
                }
                else if (now >= s.NextCheckSixAt)
                {
                    s.SixSide = -s.SixSide;
                    s.Kind = GazeKind.CheckSix;
                    s.CheckSixUntil = now + CheckSixDwell;
                    s.NextCheckSixAt = now + PilotSkill.CheckSixSeconds.At(skill) * (float)(0.8 + 0.4 * random01);
                    gaze = Direction(s.SixSide * 150f, 15f);
                }
                else
                {
                    s.Kind = GazeKind.Track;
                    gaze = trackBodyDir.Normalized;
                }
            }
            else
            {
                s.Kind = GazeKind.Scan;
                if (now >= s.NextSectorAt)
                {
                    s.Sector = (s.Sector + 1) % SectorAz.Length;
                    s.NextSectorAt = now + Dwell(skill);
                }
                gaze = Direction(SectorAz[s.Sector], SectorEl[s.Sector]);
            }
            changed = s.Kind != before;
            return gaze;
        }

        /// <summary>Dwell per scan sector, s.</summary>
        public static float Dwell(float skill) => PilotSkill.ScanCycleSeconds.At(skill) / SectorAz.Length;

        /// <summary>Body-axes unit vector at azimuth / elevation (deg).</summary>
        public static Vec3 Direction(float azDeg, float elDeg)
        {
            double az = azDeg * Math.PI / 180.0;
            double el = elDeg * Math.PI / 180.0;
            double c = Math.Cos(el);
            return new Vec3((float)(Math.Sin(az) * c), (float)Math.Sin(el), (float)(Math.Cos(az) * c));
        }
    }
}
