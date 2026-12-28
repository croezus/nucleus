using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Director
{
    /// <summary>An AWACS on station that could defend against Piledrivers.</summary>
    public struct LaserDutyCandidate
    {
        public uint Id;
        /// <summary>Its normal orbit: distances are taken from here, so that a moved aircraft does not change the answer.</summary>
        public XZ Station;
        public float LaserPowerKw;
    }

    /// <summary>How much a faction needs a strong laser against Piledrivers on station.</summary>
    public enum LaserNeed : byte
    {
        None,
        /// <summary>Launches are near or allowed, or there were some lately.</summary>
        Expected,
        /// <summary>Piledrivers are in the air.</summary>
        Salvo,
    }

    /// <summary>An AWACS station as the place of the strong laser.</summary>
    public struct LaserPost
    {
        public bool Valid;
        public bool Manned;
        /// <summary>Its AWACS has a strong laser and stays.</summary>
        public bool Strong;
        public XZ Orbit;
    }

    /// <summary>
    /// An AWACS with a laser takes over the defence against Piledrivers: it stays an AWACS, only its orbit moves to where its laser reaches the
    /// missiles. No aircraft is launched for this.
    /// </summary>
    public static class LaserDuty
    {
        public const float DefaultEscalationShare = 0.85f;

        /// <summary>The duty outlasts the last tracked Piledriver by this: salvos come in waves, s.</summary>
        public const double HoldSeconds = 120.0;

        /// <summary>The weakest laser that kills a Piledriver (EW-25 Medusa: 120 kW, four kills in the traces, burns from 7 and 15 km), kW.</summary>
        public const float MinPowerKw = 100f;

        /// <summary>A strong laser (C-75 Mercator) covers an aim point this far from its orbit without moving, m.</summary>
        public const double StrongReachMeters = 60000.0;

        /// <summary>A weak one goes this far ahead of the aim point, toward the salvo, m.</summary>
        public const double WeakAheadMeters = 8000.0;

        /// <summary>A weak one leaves its orbit for a point at most this far away, m.</summary>
        public const double WeakMaxMoveMeters = 40000.0;

        /// <summary>A duty point the risk pushed back farther than this is of no use, m.</summary>
        public const double MaxPullBackMeters = 10000.0;

        /// <summary>The aim point stays while a Piledriver still flies at a point this close to it, m.</summary>
        public const double SameAimMeters = 10000.0;

        /// <summary>The weaker AWACS goes home once the strong laser is this close to the orbit, m.</summary>
        public const double ArrivedMeters = 20000.0;

        public const string ReasonNoLaser = "no_laser";
        public const string ReasonFar = "far";

        public static bool IsStrong(float powerKw) => powerKw >= Capability.BmdLaserMinPowerKw;

        /// <summary>
        /// Should the next AWACS rather be one with a strong laser? Yes when launches are near or allowed (<paramref name="escalation"/> against
        /// the mission's strategic threshold), when money is no object, or when a Piledriver was seen lately.
        /// </summary>
        public static bool PreferStrongLaser(float escalation, float strategicThreshold, float share, bool flush, double sincePiledriver, float memorySeconds)
        {
            return flush || Need(escalation, strategicThreshold, share, false, sincePiledriver, memorySeconds) != LaserNeed.None;
        }

        /// <summary>Unlike <see cref="PreferStrongLaser"/> not a matter of taste: a need goes before price, variety and other sorties.</summary>
        public static LaserNeed Need(float escalation, float strategicThreshold, float share, bool tracked, double sincePiledriver, float memorySeconds)
        {
            if (tracked)
            {
                return LaserNeed.Salvo;
            }
            bool near = share > 0f && escalation > 0f && escalation >= strategicThreshold * share;
            return near || sincePiledriver < memorySeconds ? LaserNeed.Expected : LaserNeed.None;
        }

        /// <summary>
        /// The station (0 / 1) that has or gets the strong laser: the one that has it, the one chosen before, an empty one, then the nearest to
        /// the point the salvo flies at. -1 = there is no station.
        /// </summary>
        public static int PickPost(in LaserPost a, in LaserPost b, int current, bool hasAim, XZ aim)
        {
            if (!a.Valid || !b.Valid)
            {
                return a.Valid ? 0 : b.Valid ? 1 : -1;
            }
            if (a.Strong || b.Strong)
            {
                return a.Strong ? 0 : 1;
            }
            if (current == 0 || current == 1)
            {
                return current;
            }
            if (a.Manned != b.Manned)
            {
                return a.Manned ? 1 : 0;
            }
            return hasAim && XZ.Distance(b.Orbit, aim) < XZ.Distance(a.Orbit, aim) ? 1 : 0;
        }

        /// <summary>The aim point to defend: the present one while a missile still flies at it, else that of the most urgent missile.</summary>
        public static XZ PickAim(bool hasCurrent, XZ current, IReadOnlyList<XZ> aims, XZ mostUrgent)
        {
            for (int i = 0; hasCurrent && i < aims.Count; i++)
            {
                if (XZ.Distance(aims[i], current) <= SameAimMeters)
                {
                    return current;
                }
            }
            return mostUrgent;
        }

        /// <summary>Where the laser defends <paramref name="aim"/> from. False = the aircraft stays an ordinary AWACS.</summary>
        public static bool TryPoint(in LaserDutyCandidate c, XZ aim, XZ salvo, out XZ point, out string reason)
        {
            point = c.Station;
            reason = null;
            if (c.LaserPowerKw < MinPowerKw)
            {
                reason = ReasonNoLaser;
                return false;
            }
            if (IsStrong(c.LaserPowerKw))
            {
                double dist = XZ.Distance(c.Station, aim);
                if (dist > StrongReachMeters)
                {
                    point = Toward(aim, c.Station, StrongReachMeters / dist);
                }
                return true;
            }
            double toSalvo = XZ.Distance(aim, salvo);
            XZ ahead = toSalvo > 1.0 ? Toward(aim, salvo, Math.Min(WeakAheadMeters, toSalvo * 0.5) / toSalvo) : aim;
            if (XZ.Distance(c.Station, ahead) > WeakMaxMoveMeters)
            {
                reason = ReasonFar;
                return false;
            }
            point = ahead;
            return true;
        }

        /// <summary>
        /// The aircraft that takes the duty: the one that has it, while it can; else a strong laser before a weak one, then the nearest station.
        /// -1 = none, <paramref name="reason"/> tells why.
        /// </summary>
        public static int Choose(IReadOnlyList<LaserDutyCandidate> candidates, uint current, XZ aim, XZ salvo, out XZ point, out string reason)
        {
            int best = -1;
            point = default;
            reason = null;
            bool bestStrong = false;
            double bestDist = 0.0;
            for (int i = 0; i < candidates.Count; i++)
            {
                LaserDutyCandidate c = candidates[i];
                if (!TryPoint(in c, aim, salvo, out XZ p, out string why))
                {
                    reason = why == ReasonFar ? why : reason ?? why;
                    continue;
                }
                if (c.Id == current)
                {
                    point = p;
                    reason = null;
                    return i;
                }
                bool strong = IsStrong(c.LaserPowerKw);
                double dist = XZ.Distance(c.Station, aim);
                if (best < 0 || (strong && !bestStrong) || (strong == bestStrong && dist < bestDist))
                {
                    best = i;
                    bestStrong = strong;
                    bestDist = dist;
                    point = p;
                }
            }
            if (best >= 0)
            {
                reason = null;
            }
            return best;
        }

        /// <summary>Fighters on patrol against Piledrivers when no strong laser can be had.</summary>
        public const int PatrolCount = 2;

        /// <summary>A Mercator must have been possible for this long before the patrol goes: the balance moves around its price, s.</summary>
        public const double PatrolKeepSeconds = 60.0;

        /// <summary>Objects this close together are guarded by one patrol, m.</summary>
        public const double PatrolCoverMeters = 30000.0;

        /// <summary>The patrol keeps its point while it is worth this share of the best one.</summary>
        private const float PatrolStayShare = 0.8f;

        /// <summary>The last resort of tracker #138: only while a laser is wanted and cannot be launched.</summary>
        public static bool WantsPatrol(bool laserWanted, bool supply, bool patrolling, double supplyFor)
            => laserWanted && (!supply || (patrolling && supplyFor < PatrolKeepSeconds));

        /// <summary>The own object with the most value around it; the point of a patrol that is up stays while it is about as good.</summary>
        public static bool TryPatrolPoint(IReadOnlyList<HvtPoint> objects, bool hasCurrent, XZ current, out XZ point)
        {
            point = current;
            float best = 0f;
            for (int i = 0; i < objects.Count; i++)
            {
                float worth = WorthAround(objects, objects[i].Pos);
                if (worth > best)
                {
                    best = worth;
                    point = objects[i].Pos;
                }
            }
            if (best <= 0f)
            {
                return false;
            }
            if (hasCurrent && WorthAround(objects, current) >= best * PatrolStayShare)
            {
                point = current;
            }
            return true;
        }

        private static float WorthAround(IReadOnlyList<HvtPoint> objects, XZ at)
        {
            float sum = 0f;
            for (int i = 0; i < objects.Count; i++)
            {
                sum += XZ.Distance(objects[i].Pos, at) <= PatrolCoverMeters ? objects[i].Weight : 0f;
            }
            return sum;
        }

        private static XZ Toward(XZ from, XZ to, double t) => new XZ(from.X + (to.X - from.X) * t, from.Z + (to.Z - from.Z) * t);
    }
}
