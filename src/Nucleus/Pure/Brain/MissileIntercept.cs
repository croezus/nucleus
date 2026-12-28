using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Brain
{
    /// <summary>Input missile contact for pure salvo clustering.</summary>
    public struct TbmSalvoInput
    {
        public uint Id;
        public XZ Pos;
        public Vec3 Vel;
        public bool IsStrategic;
        public bool IsPiledriver;
        public float MinTti;
        /// <summary>The defended point it flies at (<see cref="MissileIntercept.AimPoint"/>).</summary>
        public XZ Aim;
    }

    /// <summary>Clustered incoming munition salvo represented by its leading missile.</summary>
    public struct TbmSalvo
    {
        public uint LeadId;
        public XZ Pos;
        public int Count;
        public bool IsStrategic;
        public bool IsPiledriver;
        public float MinTti;
        /// <summary>The defended point the leading missile flies at.</summary>
        public XZ Aim;
        /// <summary>All its missiles, the most urgent first.</summary>
        public List<uint> Ids;
    }

    /// <summary>
    /// Pure classification, threat-geometry, salvo-clustering, and shot-Pk rules for CAP and Director interception of incoming
    /// Piledriver Tactical Ballistic Missiles (TBMs) and long-range/nuclear cruise missiles (ALND-4, ALM-C450, AGM-99, etc.).
    /// </summary>
    public static class MissileIntercept
    {
        /// <summary>Default minimum PilotSkill for CAP &amp; Director TBM / nuclear cruise interception (1.0 = normal, the skill the game gives its AI aircraft).</summary>
        public const float DefaultMinSkill = 1.0f;

        /// <summary>Default autonomous CAP detection/engagement radius for incoming TBMs &amp; nuclear cruise missiles (m).</summary>
        public const float DefaultCapRangeMeters = 45000f;

        /// <summary>Default Director intercept radius around defended airbases/HVTs for incoming TBMs &amp; nuclear cruise missiles (m).</summary>
        public const float DefaultDirectorRadiusMeters = 120000f;

        /// <summary>Cross-map detection/scramble radius for Piledriver TBMs (matches 250 km Piledriver range so BMD Mercator scrambles during boost).</summary>
        public const float DefaultPiledriverBmdRadiusMeters = 250000f;

        /// <summary>Default spatial clustering radius for grouping incoming missiles into a single salvo (m).</summary>
        public const float DefaultSalvoRadiusMeters = 15000f;

        /// <summary>Default cap on simultaneous munition-salvo Intercept requests per faction.</summary>
        public const int DefaultMaxSalvoRequests = 2;

        /// <summary>Minimum estimated time-to-impact (s) required before scrambling a fresh ground interceptor for a strategic salvo.</summary>
        public const float MinScrambleTtiSeconds = 90f;

        /// <summary>Maximum simultaneous friendly A-A missiles allowed in flight against one incoming TBM/cruise missile.</summary>
        public const int MaxFriendlyMissilesPerTbm = 2;

        /// <summary>Maximum speed (m/s) for non-Piledriver cruise missile salvo interception (filters out high-speed A2A/SAM missiles).</summary>
        public const float DefaultMaxCruiseSpeedMps = 550f;

        /// <summary>Default cap on the interceptors one faction sends against missile salvos.</summary>
        public const int DefaultMaxInterceptors = 4;

        /// <summary>At most this many of them are new sorties.</summary>
        public const int MaxNewInterceptors = 2;

        /// <summary>One interceptor per this many missiles of a salvo.</summary>
        public const int MissilesPerInterceptor = 4;

        /// <summary>An interceptor of Piledrivers needs a missile with at least this range, m: a short IR one gets no shot at them.</summary>
        public const float MinAaRangeMeters = 15000f;

        /// <summary>The interceptors wait this far from the point the salvo flies at, on the salvo's side, m.</summary>
        public const double StationAheadMeters = 10000.0;

        /// <summary>An interceptor turns to a missile inside this multiple of its dynamic range, and keeps it to the second one.</summary>
        public const float ReachFactor = 1.3f;
        public const float KeepReachFactor = 1.5f;

        /// <summary>Mean horizontal speed of a Piledriver over its whole flight, m/s: a climbing one shows no closing speed yet.</summary>
        public const float PiledriverMeanSpeed = 800f;

        /// <summary>A shot in passing: at most this far off the nose, the salvo's aim point at most this far away, no attack run within the last.</summary>
        public const float PassingMaxOffNoseDeg = 45f;
        public const float PassingAimMeters = 40000f;
        public const float AttackRunMeters = 15000f;

        private const float ClimbSpeed = 60f;

        /// <summary>How many interceptors a salvo of <paramref name="missiles"/> is worth.</summary>
        public static int InterceptorsFor(int missiles)
            => Math.Max(1, Math.Min(DefaultMaxInterceptors, (missiles + MissilesPerInterceptor - 1) / MissilesPerInterceptor));

        /// <summary><see cref="IsThreateningPoint"/>, and a climbing Piledriver that does not fly away from the point.</summary>
        public static bool Threatens(XZ pos, Vec3 vel, XZ point, float maxDist, bool isPiledriver)
        {
            if (IsThreateningPoint(pos, vel, point, maxDist))
            {
                return true;
            }
            double dist = XZ.Distance(pos, point);
            return isPiledriver && vel.Y > ClimbSpeed && dist <= maxDist
                && ((point.X - pos.X) * vel.X + (point.Z - pos.Z) * vel.Z) / Math.Max(1.0, dist) > -20.0;
        }

        /// <summary><see cref="EstimateTtiSeconds"/>; a climbing Piledriver is timed by its mean speed.</summary>
        public static float TtiSeconds(XZ pos, Vec3 vel, XZ point, bool isPiledriver)
            => isPiledriver && vel.Y > ClimbSpeed
                ? (float)(XZ.Distance(pos, point) / PiledriverMeanSpeed)
                : EstimateTtiSeconds(pos, vel, point);

        /// <summary>
        /// The defended point a missile flies at: the threatened one nearest to its course line; the nearest one while its course is not
        /// known yet (straight up). False = it threatens none.
        /// </summary>
        public static bool AimPoint(XZ pos, Vec3 vel, IReadOnlyList<XZ> points, float maxDist, bool isPiledriver, out XZ aim)
        {
            aim = default;
            double speed = Math.Sqrt((double)vel.X * vel.X + (double)vel.Z * vel.Z);
            double best = double.MaxValue;
            for (int i = 0; i < points.Count; i++)
            {
                if (!Threatens(pos, vel, points[i], maxDist, isPiledriver))
                {
                    continue;
                }
                double dx = points[i].X - pos.X;
                double dz = points[i].Z - pos.Z;
                double off = speed >= 60.0 ? Math.Abs(dx * vel.Z - dz * vel.X) / speed : Math.Sqrt(dx * dx + dz * dz);
                if (off < best)
                {
                    best = off;
                    aim = points[i];
                }
            }
            return best < double.MaxValue;
        }

        /// <summary>Where the interceptors wait: <see cref="StationAheadMeters"/> from the aim point toward the salvo, at most half way to it.</summary>
        public static XZ StationPoint(XZ aim, XZ salvo)
        {
            double dist = XZ.Distance(aim, salvo);
            if (dist < 1.0)
            {
                return aim;
            }
            double t = Math.Min(StationAheadMeters, dist * 0.5) / dist;
            return new XZ(aim.X + (salvo.X - aim.X) * t, aim.Z + (salvo.Z - aim.Z) * t);
        }

        /// <summary>
        /// The missile of one interceptor: its own while nobody else has it, else the most urgent free one, else its own again.
        /// <paramref name="others"/>: the missiles of the other interceptors.
        /// </summary>
        public static uint PickMissile(uint current, IReadOnlyList<uint> salvo, IReadOnlyList<uint> others)
        {
            if (Listed(salvo, current) && !Listed(others, current))
            {
                return current;
            }
            for (int i = 0; i < salvo.Count; i++)
            {
                if (!Listed(others, salvo[i]))
                {
                    return salvo[i];
                }
            }
            return Listed(salvo, current) || salvo.Count == 0 ? current : salvo[0];
        }

        /// <summary>An interceptor takes this missile now instead of waiting for it. <paramref name="held"/>: it is after it already.</summary>
        public static bool InReach(float range, float rdyn, bool held) => range <= rdyn * (held ? KeepReachFactor : ReachFactor);

        /// <summary>
        /// A strike or SEAD aircraft may shoot at a missile without leaving its way. <paramref name="aimDistance"/>: from the aircraft to the
        /// point the missile flies at; <paramref name="attackDistance"/>: to its own target (infinite = it has not pushed yet).
        /// </summary>
        public static bool MayShootInPassing(float range, float minRange, float rlaunch, float offNoseDeg, float aimDistance,
            float attackDistance, int friendlyMissilesInFlight)
            => range >= minRange && range <= rlaunch && offNoseDeg <= PassingMaxOffNoseDeg && aimDistance <= PassingAimMeters
                && attackDistance > AttackRunMeters && friendlyMissilesInFlight < MaxFriendlyMissilesPerTbm;

        private static bool Listed(IReadOnlyList<uint> ids, uint id)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                if (ids[i] == id)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>True when a weapon name or short name identifies a Piledriver TBM.</summary>
        public static bool IsPiledriver(string weaponName, string shortName)
        {
            return ContainsIgnoreCase(weaponName, "piledriver") || ContainsIgnoreCase(shortName, "piledriver");
        }

        /// <summary>
        /// True when a missile is a high-value strategic munition (Piledriver TBM, strategic-flagged, or nuclear),
        /// as opposed to a conventional long-range over-horizon cruise missile (e.g. AGM-99).
        /// </summary>
        public static bool IsStrategicMissile(
            string weaponName,
            string shortName,
            bool isMissile,
            bool strategic,
            bool nuclear)
        {
            if (!isMissile)
            {
                return false;
            }
            if (nuclear || strategic)
            {
                return true;
            }
            return ContainsIgnoreCase(weaponName, "piledriver") || ContainsIgnoreCase(shortName, "piledriver");
        }

        /// <summary>
        /// Classifies whether an enemy missile is an interceptable high-value munition:
        /// Piledriver TBM (HE or 20 kt nuclear, any speed) or slower cruise missile salvos (e.g. AGM-99, ALM-C450, ALND-4)
        /// within <see cref="DefaultMaxCruiseSpeedMps"/>. Excludes anti-air missiles and high-speed non-Piledriver missiles.
        /// </summary>
        public static bool IsInterceptableMissile(
            string weaponName,
            string shortName,
            bool isMissile,
            bool overHorizon,
            bool strategic,
            bool nuclear,
            float maxRange,
            bool includeNuclearCruise = true,
            float speed = 0f,
            bool isAntiAir = false)
        {
            if (!isMissile || isAntiAir)
            {
                return false;
            }
            if (IsPiledriver(weaponName, shortName))
            {
                return true;
            }
            // Non-Piledriver strategic ballistic missiles (>= 100 km): respect includeNuclearCruise when nuclear.
            if (strategic && maxRange >= 100000f && (!nuclear || includeNuclearCruise))
            {
                return true;
            }
            // Cruise / standoff surface-attack missiles: keep for slower cruise salvos, exclude high-speed missiles.
            if (speed > DefaultMaxCruiseSpeedMps)
            {
                return false;
            }
            if (nuclear)
            {
                return includeNuclearCruise && (overHorizon || maxRange >= 20000f);
            }
            return overHorizon;
        }

        /// <summary>
        /// True when a missile at <paramref name="missilePos"/> with velocity <paramref name="missileVel"/> is within
        /// <paramref name="maxDist"/> of <paramref name="defendedPoint"/> and closing toward it horizontally.
        /// </summary>
        public static bool IsThreateningPoint(XZ missilePos, Vec3 missileVel, XZ defendedPoint, float maxDist)
        {
            double dx = defendedPoint.X - missilePos.X;
            double dz = defendedPoint.Z - missilePos.Z;
            double distSq = dx * dx + dz * dz;
            if (distSq > (double)maxDist * maxDist)
            {
                return false;
            }
            if (distSq < 1.0)
            {
                return true;
            }
            double dist = Math.Sqrt(distSq);
            double horizClosing = (dx * missileVel.X + dz * missileVel.Z) / dist;
            // Must be heading generally toward the defended point (or already very close / descending steeply onto it).
            return horizClosing >= 60.0 || (dist <= 12000.0 && missileVel.Y < -50f);
        }

        /// <summary>
        /// Estimates time-to-impact (s) of <paramref name="missilePos"/>/<paramref name="missileVel"/> against
        /// <paramref name="defendedPoint"/>, or <see cref="float.PositiveInfinity"/> if not closing.
        /// </summary>
        public static float EstimateTtiSeconds(XZ missilePos, Vec3 missileVel, XZ defendedPoint)
        {
            double dx = defendedPoint.X - missilePos.X;
            double dz = defendedPoint.Z - missilePos.Z;
            double distSq = dx * dx + dz * dz;
            if (distSq < 1.0)
            {
                return 0f;
            }
            double dist = Math.Sqrt(distSq);
            double horizClosing = (dx * missileVel.X + dz * missileVel.Z) / dist;
            if (horizClosing >= 60.0)
            {
                return (float)(dist / horizClosing);
            }
            if (dist <= 12000.0 && missileVel.Y < -50f)
            {
                return (float)(dist / Math.Max(60.0, -missileVel.Y));
            }
            return float.PositiveInfinity;
        }

        /// <summary>
        /// Groups threatening incoming missiles within <paramref name="salvoRadius"/> of each seed into at most
        /// <paramref name="maxSalvos"/> salvos, prioritized by strategic tier first and shortest time-to-impact second.
        /// Prevents munition spam (e.g. 10x AGM-99) from creating 10 separate Intercept requests.
        /// </summary>
        public static void ClusterSalvos(
            IReadOnlyList<TbmSalvoInput> contacts,
            float salvoRadius,
            int maxSalvos,
            List<TbmSalvo> output)
        {
            output.Clear();
            if (contacts == null || contacts.Count == 0 || maxSalvos <= 0)
            {
                return;
            }
            int n = contacts.Count;
            int[] order = new int[n];
            for (int i = 0; i < n; i++)
            {
                order[i] = i;
            }
            Array.Sort(order, (a, b) =>
            {
                TbmSalvoInput ca = contacts[a];
                TbmSalvoInput cb = contacts[b];
                int sc = cb.IsStrategic.CompareTo(ca.IsStrategic);
                if (sc != 0)
                {
                    return sc;
                }
                int tc = ca.MinTti.CompareTo(cb.MinTti);
                return tc != 0 ? tc : ca.Id.CompareTo(cb.Id);
            });

            double rSq = salvoRadius > 0f ? (double)salvoRadius * salvoRadius : 0.0;
            bool[] used = new bool[n];
            for (int oi = 0; oi < n && output.Count < maxSalvos; oi++)
            {
                int seedIdx = order[oi];
                if (used[seedIdx])
                {
                    continue;
                }
                used[seedIdx] = true;
                TbmSalvoInput seed = contacts[seedIdx];
                var salvo = new TbmSalvo
                {
                    LeadId = seed.Id,
                    Pos = seed.Pos,
                    Count = 1,
                    IsStrategic = seed.IsStrategic,
                    IsPiledriver = seed.IsPiledriver,
                    MinTti = seed.MinTti,
                    Aim = seed.Aim,
                    Ids = new List<uint> { seed.Id },
                };
                if (rSq > 0.0)
                {
                    for (int oj = oi + 1; oj < n; oj++)
                    {
                        int idx = order[oj];
                        if (used[idx])
                        {
                            continue;
                        }
                        TbmSalvoInput other = contacts[idx];
                        double dx = other.Pos.X - seed.Pos.X;
                        double dz = other.Pos.Z - seed.Pos.Z;
                        if (dx * dx + dz * dz <= rSq)
                        {
                            used[idx] = true;
                            salvo.Count++;
                            salvo.Ids.Add(other.Id);
                            if (other.IsStrategic)
                            {
                                salvo.IsStrategic = true;
                            }
                            if (other.IsPiledriver)
                            {
                                salvo.IsPiledriver = true;
                            }
                            if (other.MinTti < salvo.MinTti)
                            {
                                salvo.MinTti = other.MinTti;
                            }
                        }
                    }
                }
                output.Add(salvo);
            }
        }

        /// <summary>
        /// Gate for autonomous CAP / fighter self-interception of an incoming TBM or nuclear cruise missile.
        /// </summary>
        public static bool CanCapSelfIntercept(
            float skill,
            float minSkill,
            float range,
            float maxInterceptRange,
            bool threateningFriendly,
            int friendlyMissilesInFlight)
        {
            if (skill < minSkill || !threateningFriendly)
            {
                return false;
            }
            if (range <= 0f || range > maxInterceptRange)
            {
                return false;
            }
            return friendlyMissilesInFlight < MaxFriendlyMissilesPerTbm;
        }

        /// <summary>
        /// Hit certainty estimate for an A-A missile shot against a missile target.
        /// Accounts for kinematic range, boresight, and Nuclear Option 0.35's <c>Missile.ProxyFuse.ConditionsMet</c>
        /// closing-speed timing error (bypassed/capped for Piledriver TBMs so they remain interceptable).
        /// </summary>
        public static float ShotPk(
            float range,
            float rdyn,
            float minRange,
            float offBoresightDeg,
            float boresightLimitDeg,
            float closure,
            float interceptorSpeed = 900f,
            bool isPiledriver = false)
        {
            if (range < minRange || rdyn <= 0f || range > rdyn * 1.05f || offBoresightDeg > boresightLimitDeg)
            {
                return 0f;
            }
            float rangeFrac = range / rdyn;
            float rangeFactor = rangeFrac <= 0.65f ? 1f : Math.Max(0.15f, 1f - (rangeFrac - 0.65f) / 0.40f);
            float boreFrac = boresightLimitDeg > 1f ? offBoresightDeg / boresightLimitDeg : 0f;
            float boreFactor = Math.Max(0.5f, 1f - 0.35f * boreFrac);
            float closureFactor = closure > 200f ? 1.08f : closure < -150f ? 0.75f : 1f;
            // 0.35 ProxyFuse closing-speed error: head-on missile-on-missile closing speeds > 1100 m/s widen fuse error.
            // Piledrivers remain interceptable without the high-speed cutoff.
            if (!isPiledriver)
            {
                float approxMissileClosing = Math.Max(0f, interceptorSpeed) + Math.Max(0f, closure);
                if (approxMissileClosing > 1100f)
                {
                    float t = Math.Min(1f, (approxMissileClosing - 1100f) / 1400f);
                    closureFactor *= 1f - 0.45f * t;
                }
            }
            float pk = 0.85f * rangeFactor * boreFactor * closureFactor;
            return pk < 0f ? 0f : pk > 0.95f ? 0.95f : pk;
        }

        private static bool ContainsIgnoreCase(string haystack, string needle)
        {
            return !string.IsNullOrEmpty(haystack)
                && haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
