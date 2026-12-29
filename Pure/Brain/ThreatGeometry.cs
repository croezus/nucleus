using System;

namespace Nucleus.Pure.Brain
{
    /// <summary>Tuning of <see cref="ThreatGeometry"/> (config <c>Brain.MissileDefeat.Datalink*</c>).</summary>
    public struct MissileThreatTuning
    {
        /// <summary>The missile's velocity is within this many degrees of the line to us (or to our lead point).</summary>
        public float ConeDegrees;

        /// <summary>Or its straight-line closest approach passes within this, m.</summary>
        public float MissDistance;

        /// <summary>Only a missile that arrives within this many seconds counts.</summary>
        public float HorizonSeconds;

        /// <summary>The missile must still be this much faster than we are (a burnt-out missile is not chasing us).</summary>
        public float SpeedMargin;

        public static MissileThreatTuning Default => new MissileThreatTuning
        {
            ConeDegrees = 20f,
            MissDistance = 1500f,
            HorizonSeconds = 12.5f,
            SpeedMargin = 60f,
        };
    }

    /// <summary>
    /// Is a missile seen only on the datalink coming at me (0.14.0 pre-warning)? The datalink gives no target, so the pilot
    /// judges the geometry as a player reads the map: the missile points at him (pure pursuit) or at his lead point (proportional
    /// navigation) in 3D OR in the 2D horizontal plane (catching lofting radar missiles climbing at 25–45°), is closing,
    /// still fast, and arrives within the horizon (~10–12 s).
    /// </summary>
    public static class ThreatGeometry
    {
        public static bool IsThreat(Vec3 missilePos, Vec3 missileVel, Vec3 myPos, Vec3 myVel, in MissileThreatTuning t, out float timeToGo)
        {
            timeToGo = float.PositiveInfinity;
            Vec3 los = myPos - missilePos;
            float range = los.Length;
            float mSpeed = missileVel.Length;
            if (range < 1f || mSpeed < 1f || mSpeed < myVel.Length + t.SpeedMargin)
            {
                return false;
            }
            Vec3 dir = los / range;
            float closure = Vec3.Dot(dir, missileVel - myVel);
            if (closure > 1f)
            {
                float tgo3d = range / closure;
                if (tgo3d <= t.HorizonSeconds)
                {
                    if (Vec3.Angle(missileVel, los) <= t.ConeDegrees)
                    {
                        timeToGo = tgo3d;
                        return true;
                    }
                    // Proportional navigation leads: the missile points at where we will be after the time to go.
                    Vec3 lead = myPos + myVel * tgo3d - missilePos;
                    if (Vec3.Angle(missileVel, lead) <= t.ConeDegrees)
                    {
                        timeToGo = tgo3d;
                        return true;
                    }
                    if (MissDistance(missilePos, missileVel, myPos, myVel) <= t.MissDistance)
                    {
                        timeToGo = tgo3d;
                        return true;
                    }
                }
            }

            // 2D horizontal (top-down tactical map) check: catches lofting ARH/SAM missiles (AAM-29, AAM-36, Stratolance)
            // climbing at 25–45° during mid-course, where 3D cone and 3D miss distance pass far overhead until terminal dive.
            Vec3 losFlat = los.Flat;
            float rangeFlat = losFlat.Length;
            Vec3 mvFlat = missileVel.Flat;
            float mSpeedFlat = mvFlat.Length;
            if (rangeFlat < 1f || mSpeedFlat < 1f)
            {
                return false;
            }
            Vec3 myVelFlat = myVel.Flat;
            float closureFlat = Vec3.Dot(losFlat / rangeFlat, mvFlat - myVelFlat);
            if (closureFlat <= 1f)
            {
                return false;
            }
            float tgoFlat = rangeFlat / closureFlat;
            if (tgoFlat > t.HorizonSeconds)
            {
                return false;
            }
            if (Vec3.Angle(mvFlat, losFlat) <= t.ConeDegrees)
            {
                timeToGo = tgoFlat;
                return true;
            }
            Vec3 leadFlat = (myPos + myVel * tgoFlat - missilePos).Flat;
            if (leadFlat.SqrLength > 1f && Vec3.Angle(mvFlat, leadFlat) <= t.ConeDegrees)
            {
                timeToGo = tgoFlat;
                return true;
            }
            if (MissDistance(missilePos.Flat, mvFlat, myPos.Flat, myVelFlat) <= t.MissDistance)
            {
                timeToGo = tgoFlat;
                return true;
            }
            return false;
        }

        /// <summary>Straight-line closest approach of the two, m (both keep their velocity).</summary>
        public static float MissDistance(Vec3 missilePos, Vec3 missileVel, Vec3 myPos, Vec3 myVel)
        {
            Vec3 dr = myPos - missilePos;
            Vec3 dv = myVel - missileVel;
            float dv2 = dv.SqrLength;
            float tStar = dv2 > 1e-6f ? Math.Max(0f, -Vec3.Dot(dr, dv) / dv2) : 0f;
            return (dr + dv * tStar).Length;
        }
    }
}
