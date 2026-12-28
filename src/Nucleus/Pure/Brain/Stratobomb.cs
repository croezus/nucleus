using System;
using System.Collections.Generic;
using Nucleus.Pure.Risk;

namespace Nucleus.Pure.Brain
{
    /// <summary>Execution phases of a high-altitude stealth stratobombing sortie.</summary>
    public enum StratobombPhase : byte
    {
        None,
        /// <summary>Perpendicular 50° afterburner climb away from enemies/frontline to flameout ceiling - 1000 ft.</summary>
        Climb,
        /// <summary>High-altitude afterburner cruise directly toward the target at ceiling altitude.</summary>
        Cruise,
        /// <summary>Steep afterburner dive onto the target; radar-missile notching suppressed until release/emergency.</summary>
        Dive,
        /// <summary>Post-release pull-out and high-speed getaway toward the nearest friendly airbase.</summary>
        Egress,
    }

    /// <summary>Live-tunable parameters for <see cref="StratobombLogic"/> (config <c>[Brain.Stratobomb]</c>).</summary>
    public struct StratobombTuning
    {
        /// <summary>Margin below engine flameout altitude for cruise, m (default 305 m ≈ 1000 ft).</summary>
        public float CruiseMarginMeters;
        /// <summary>Climb pitch angle during perpendicular climb, deg (default 50°).</summary>
        public float ClimbAngleDeg;
        /// <summary>Speed as a fraction of corner speed from which the full climb angle is flown.</summary>
        public float MinClimbSpeedFactor;
        /// <summary>Target dive pitch angle from cruise altitude, deg (default 65°, tracker #130; more than 50° needs the direct stick).</summary>
        public float DiveAngleDeg;
        /// <summary>Target bomb time-of-flight (ETA) for conventional bomb release, s (lower = harder to intercept, higher = more survivable).</summary>
        public float ReleaseEtaSeconds;
        /// <summary>Opening of the nuclear release window above the bomb's arming delay, s (default 2.5 s); it closes at <see cref="StratobombLogic.NukeMinArmMarginSeconds"/>.</summary>
        public float NukeArmMarginSeconds;
        /// <summary>Minimum safety buffer above a conventional bomb's <c>armDelay</c> so it never impacts unarmed, s.</summary>
        public float ArmSafetyBufferSeconds;
        /// <summary>TTI of an IR missile at or below which bombs that would hit are dropped before the window, s. Flares defeat most of them.</summary>
        public float EmergencyReleaseTti;
        /// <summary>TTI of any other missile at or below which the dive ends, with a drop if the bombs reach the target, s: time to evade.</summary>
        public float RadarReleaseTti;
        /// <summary>Minimum AGL altitude during the high-speed dive before forcing release and pull-out, m.</summary>
        public float PulloutFloorMeters;
        /// <summary>Largest predicted distance between a conventional bomb's ballistic impact and the target for a normal release, m (nuclear: twice).</summary>
        public float MaxMissMeters;
        /// <summary>Horizontal distance from target to clear during high-speed egress before transitioning to RTB, m.</summary>
        public float EgressClearDistMeters;

        public static StratobombTuning Default => new StratobombTuning
        {
            CruiseMarginMeters = 305f,
            ClimbAngleDeg = 50f,
            MinClimbSpeedFactor = 0.95f,
            DiveAngleDeg = 65f,
            ReleaseEtaSeconds = 7.0f,
            NukeArmMarginSeconds = 2.5f,
            ArmSafetyBufferSeconds = 0.5f,
            EmergencyReleaseTti = 1.5f,
            RadarReleaseTti = 8.0f,
            PulloutFloorMeters = 1200f,
            MaxMissMeters = 300f,
            EgressClearDistMeters = 12000f,
        };
    }

    /// <summary>
    /// Pure geometry, ceiling, freefall ETA, and weapon-release rules for stealth stratobombing.
    /// Zero Unity dependencies so all edge cases are covered by unit tests.
    /// </summary>
    public static class StratobombLogic
    {
        public const float DefaultMaxCleanRcs = 0.005f;
        public const float MaxExternalLoadoutRcs = 0.01f;
        public const float MinSpeedMps = 360f;
        public const float MinCeilingMeters = 13000f;

        /// <summary>A nuclear bomb is never dropped with less fall time than its arming delay plus this, s (tracker #59).</summary>
        public const float NukeMinArmMarginSeconds = 1f;

        /// <summary>Physical eligibility check for stealth stratobombing (e.g. FS-20 Vortex, KR-67 Ifrit, Alkyon AB-4).</summary>
        public static bool IsEligibleAirframe(float cleanRcs, float loadoutRcs, float maxSpeed, float flameoutAlt,
            float maxCleanRcs = DefaultMaxCleanRcs, float minCeiling = MinCeilingMeters)
        {
            if (cleanRcs <= 0f || cleanRcs > maxCleanRcs)
            {
                return false;
            }
            if (loadoutRcs > MaxExternalLoadoutRcs)
            {
                return false;
            }
            if (maxSpeed > 0f && maxSpeed < MinSpeedMps)
            {
                return false;
            }
            if (flameoutAlt > 0f && flameoutAlt < minCeiling)
            {
                return false;
            }
            return true;
        }

        /// <summary>Target cruise altitude MSL from the aircraft's exact flameout altitude.</summary>
        public static float TargetCruiseAlt(float flameoutAlt, float marginMeters)
        {
            float ceiling = flameoutAlt > 1000f ? flameoutAlt : 15500f;
            float margin = marginMeters > 50f ? marginMeters : 305f;
            float alt = ceiling - margin;
            return alt < 9000f ? 9000f : alt;
        }

        /// <summary>
        /// Unit horizontal vector perpendicular to <c>self -> target</c>, picking the side farther from
        /// <paramref name="enemyRef"/> (known enemy radars / frontline / AWACS) so the climb stays undetected.
        /// </summary>
        public static Vec3 ChooseClimbBearing(XZ self, XZ target, XZ enemyRef, bool hasEnemyRef)
        {
            double dx = target.X - self.X;
            double dz = target.Z - self.Z;
            double len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1.0)
            {
                return new Vec3(1f, 0f, 0f);
            }
            double fx = dx / len;
            double fz = dz / len;
            // Two perpendicular candidates: left (-fz, fx) and right (fz, -fx).
            double lx = -fz;
            double lz = fx;
            double rx = fz;
            double rz = -fx;
            if (!hasEnemyRef)
            {
                return new Vec3((float)lx, 0f, (float)lz);
            }
            const double probe = 15000.0;
            double leftDist = XZ.Distance(new XZ(self.X + lx * probe, self.Z + lz * probe), enemyRef);
            double rightDist = XZ.Distance(new XZ(self.X + rx * probe, self.Z + rz * probe), enemyRef);
            return rightDist > leftDist
                ? new Vec3((float)rx, 0f, (float)rz)
                : new Vec3((float)lx, 0f, (float)lz);
        }

        /// <summary>True once the aircraft has reached cruise altitude or is approaching engine flameout density.</summary>
        public static bool ShouldTransitionToCruise(float altitudeMsl, float targetCruiseAlt, float airDensity, float minDensity)
        {
            if (altitudeMsl >= targetCruiseAlt - 300f)
            {
                return true;
            }
            if (minDensity > 0f && airDensity > 0f && airDensity <= minDensity * 1.08f)
            {
                return true;
            }
            return false;
        }

        /// <summary>Steepest climb the autopilot can be asked for, deg (vanilla <c>AutoAim</c> stops at 0.9 rad above the horizon).</summary>
        public const float MaxClimbDeg = 50f;

        /// <summary>
        /// Climb pitch angle (deg) from speed alone: the full angle from <paramref name="fullSpeedFactor"/> × corner speed, falling
        /// linearly to level at <c>max(140, 0.70 * corner)</c>, and slightly nose-down (<c>-5°</c>) below <c>max(110, 0.60 * corner)</c>
        /// to recover from a stall. <paramref name="cornerSpeed"/> is the true airspeed at the current altitude, so it already accounts
        /// for thin air: a jet short of thrust settles at the steepest angle it can sustain.
        /// </summary>
        public static float ClimbPitchDeg(float speed, float cornerSpeed, float maxClimbDeg, float fullSpeedFactor)
        {
            float safeCorner = cornerSpeed > 60f ? cornerSpeed : 160f;
            float stallFloor = Math.Max(110f, safeCorner * 0.60f);
            float levelFloor = Math.Max(140f, safeCorner * 0.70f);
            float fullSpeed = Math.Max(levelFloor + 20f, safeCorner * (fullSpeedFactor > 0.9f ? fullSpeedFactor : 0.95f));

            if (speed < stallFloor)
            {
                return -5f;
            }
            if (speed < levelFloor)
            {
                return 0f;
            }

            float clampedMax = maxClimbDeg < 8f ? 8f : (maxClimbDeg > MaxClimbDeg ? MaxClimbDeg : maxClimbDeg);
            float t = (speed - levelFloor) / (fullSpeed - levelFloor);
            return clampedMax * (t > 1f ? 1f : t);
        }

        /// <summary>
        /// Steepest climb angle (deg) from which a push-over at a constant 5 m/s² still levels off within
        /// <paramref name="remainingAlt"/> metres; 90 when the ceiling is far enough away not to matter.
        /// </summary>
        public static float LevelOffPitchDeg(float remainingAlt, float speed)
        {
            const float pushAccel = 5f;
            if (remainingAlt <= 0f)
            {
                return 0f;
            }
            float v = Math.Max(100f, speed);
            float cos = 1f - pushAccel * remainingAlt / (v * v);
            return cos <= 0f ? 90f : (float)(Math.Acos(cos) * 180.0 / Math.PI);
        }

        /// <summary>
        /// Altitude hold (m AGL) that makes the terrain-following autopilot climb at <paramref name="pitchDeg"/>: the inverse of vanilla
        /// <c>Autopilot.TerrainWaypoint</c>, whose waypoint lies <c>max(speed, 100) * 6 * 9 / gLimit</c> m ahead at the hold altitude.
        /// </summary>
        public static float ClimbHoldAgl(float radarAlt, float pitchDeg, float speed, float gLimit)
        {
            float lookAhead = Math.Max(speed, 100f) * 6f * (9f / Math.Max(1f, gLimit));
            return radarAlt + (float)Math.Tan(Math.Max(0f, pitchDeg) * Math.PI / 180.0) * lookAhead;
        }

        /// <summary>Fastest change of the commanded climb heading, deg/s: about 40° of bank at 230 m/s, which leaves lift for the climb.</summary>
        public const float ClimbTurnRateDeg = 2f;

        /// <summary>Flight path angle to plan the rest of the climb with, deg (19-20° measured above 9 km).</summary>
        private const float PlannedClimbDeg = 20f;

        /// <summary>Ground distance kept for the arc of the turn toward the target, m.</summary>
        private const float TurnInArcMeters = 5000f;

        /// <summary>
        /// True when the climb should turn toward the target: above the safe altitude (<c>55 %</c> of the cruise ceiling) or beyond the
        /// standoff cap, and only with room for the rest of the climb before the dive. The caller keeps the decision: turning away
        /// again costs the climb (tracker #47).
        /// </summary>
        public static bool ShouldTurnIn(float horizDist, float altMsl, float cruiseAlt, float initialDist, float diveTriggerDist)
        {
            float safeAlt = Math.Max(8000f, cruiseAlt * 0.55f);
            float standoffCap = Math.Max(initialDist + 12000f, 42000f);
            float climbDist = Math.Max(0f, cruiseAlt - altMsl) / (float)Math.Tan(PlannedClimbDeg * Math.PI / 180.0);
            float minTurnInDist = Math.Max(18000f, diveTriggerDist + TurnInArcMeters + climbDist);
            return (altMsl >= safeAlt || horizDist >= standoffCap) && horizDist > minTurnInDist;
        }

        /// <summary>
        /// Wanted horizontal direction during <see cref="StratobombPhase.Climb"/>: perpendicular (<paramref name="perpDir"/>) to stay
        /// outside enemy SAM/radar envelopes, toward the target once <paramref name="inbound"/> or <see cref="ShouldTurnIn"/>.
        /// Fly it through <see cref="StepClimbHeading"/>.
        /// </summary>
        public static Vec3 ClimbHeading(XZ self, XZ target, Vec3 perpDir, float altMsl, float cruiseAlt,
            float initialDist, float diveTriggerDist, bool inbound = false)
        {
            Vec3 safePerp = perpDir.Flat.SqrLength > 0.01f ? perpDir.Flat.Normalized : new Vec3(1f, 0f, 0f);
            double dx = target.X - self.X;
            double dz = target.Z - self.Z;
            double horizDist = Math.Sqrt(dx * dx + dz * dz);
            if (horizDist < 1.0)
            {
                return safePerp;
            }
            if (inbound || ShouldTurnIn((float)horizDist, altMsl, cruiseAlt, initialDist, diveTriggerDist))
            {
                return new Vec3((float)(dx / horizDist), 0f, (float)(dz / horizDist));
            }
            return safePerp;
        }

        /// <summary>
        /// The commanded heading one step later: turns from <paramref name="current"/> toward <paramref name="desired"/> at no more than
        /// <see cref="ClimbTurnRateDeg"/>. The autopilot flies a heading step with a full-lift turn that takes the whole climb.
        /// </summary>
        public static Vec3 StepClimbHeading(Vec3 current, Vec3 desired, float dt)
        {
            Vec3 to = desired.Flat;
            Vec3 from = current.Flat;
            if (from.SqrLength < 0.01f || to.SqrLength < 0.01f)
            {
                return to.SqrLength < 0.01f ? from : to.Normalized;
            }
            double delta = (Math.Atan2(to.X, to.Z) - Math.Atan2(from.X, from.Z)) * 180.0 / Math.PI;
            if (delta > 180.0) delta -= 360.0;
            else if (delta < -180.0) delta += 360.0;
            float max = ClimbTurnRateDeg * Math.Max(0f, dt);
            return Math.Abs(delta) <= max
                ? to.Normalized
                : Vec3.RotateY(from, delta > 0.0 ? max : -max).Normalized;
        }

        /// <summary>Time without climb after which the plateau is real and not a gust, a turn or a manoeuvre, s.</summary>
        public const float StallConfirmSeconds = 10f;

        /// <summary>
        /// True once <paramref name="weak"/> (<see cref="ShouldAbortClimbToCruise"/>) has held for <see cref="StallConfirmSeconds"/>.
        /// <paramref name="weakSince"/> is the caller's state, NaN while the climb is good.
        /// </summary>
        public static bool ClimbStalled(ref float weakSince, float now, bool weak)
        {
            if (!weak)
            {
                weakSince = float.NaN;
                return false;
            }
            if (float.IsNaN(weakSince))
            {
                weakSince = now;
            }
            return now - weakSince >= StallConfirmSeconds;
        }

        /// <summary>
        /// Fuel-aware throttle for <see cref="StratobombPhase.Cruise"/>: full afterburner while the fuel covers <paramref name="abNeedFrac"/>
        /// (<c>FuelPlan.StratobombLegFraction</c>, tracker #61). With less fuel it uses full afterburner when the airframe has
        /// an efficient afterburner, inside terminal approach (&lt; 22 km with fuel above joker), or to recover speed
        /// below 340 m/s; otherwise cruises at MIL power to prevent fuel exhaustion on long high-altitude legs.
        /// </summary>
        public static float CruiseThrottle(float fuelFrac, float jokerFrac, float milThrottle, bool efficientAb,
            float horizDist, float speed, float abNeedFrac = float.PositiveInfinity)
        {
            float mil = milThrottle > 0.5f && milThrottle <= 0.98f ? milThrottle : 0.88f;
            if (efficientAb || fuelFrac >= abNeedFrac)
            {
                return 1f;
            }
            if (speed > 0f && speed < 340f)
            {
                return 1f;
            }
            if (horizDist < 22000f && fuelFrac > jokerFrac)
            {
                return 1f;
            }
            bool fuelHealthy = fuelFrac > jokerFrac + 0.08f;
            return fuelHealthy && horizDist < 28000f ? 1f : mil;
        }

        /// <summary>
        /// True when a stratobombing climb has plateaued in thin air (high altitude + long climb + negligible climb rate)
        /// and should transition cleanly to <c>Cruise</c> at current altitude instead of stalling out. One moment only: see <see cref="ClimbStalled"/>.
        /// </summary>
        public static bool ShouldAbortClimbToCruise(float altMsl, float climbSeconds, float climbRateMps, float airDensity, float minDensity)
        {
            if (altMsl >= 9000f && climbSeconds >= 90f && climbRateMps < 5f)
            {
                return true;
            }
            if (minDensity > 0f && airDensity > 0f && airDensity <= minDensity * 1.15f && climbRateMps < 3f)
            {
                return true;
            }
            return false;
        }

        /// <summary>Steepest dive that can be planned, deg. The vanilla <c>AutoAim</c> stops at 51.6°, so the dive is flown with the direct stick.</summary>
        public const float MaxDiveDeg = 75f;

        /// <summary>Steepest dive that can be planned for <c>AutoAim</c> (direct stick switched off), deg.</summary>
        public const float MaxAutopilotDiveDeg = 50f;

        /// <summary>The vanilla <c>AutoAim</c> limit itself, deg.</summary>
        public const float AutopilotLimitDeg = 51.57f;

        /// <summary>Steepest dive to correct to with the direct stick, deg: beyond it the target counts as passed.</summary>
        public const float StickLimitDeg = 80f;

        /// <summary>Tracker #130: shallowest dive worth starting when a radar sees the aircraft; up to its distance the way has to be hidden, deg.</summary>
        public const float EarlyDiveDeg = 45f;

        /// <summary>Effort of the dive for <see cref="BfmStick"/>: above 1.5 its pull is not eased below corner speed, which is high in thin air.</summary>
        public const float DiveEffort = 1.6f;

        /// <summary>Rate of the push-over, deg/s (trace 20261222_104648), and the flight time added to its arc as a reserve, s.</summary>
        private const float PitchOverRateDeg = 5f;
        private const float PitchOverReserveSeconds = 2f;

        private const float ExtendMarginMeters = 8000f;

        /// <summary>
        /// Horizontal distance from target at which to pitch over from cruise into the steep dive: the arc of the push-over, then a straight line.
        /// Starting early only makes the dive shallower; starting late cannot be repaired.
        /// </summary>
        public static float DiveTriggerDistance(float altAboveTarget, float speed, float diveAngleDeg)
        {
            float dist = DiveDistance(altAboveTarget, speed, ClampDive(diveAngleDeg)) + Math.Max(150f, speed) * PitchOverReserveSeconds;
            if (dist < 2500f) return 2500f;
            if (dist > 25000f) return 25000f;
            return dist;
        }

        /// <summary>Ground distance of the push-over arc and the line of <paramref name="deg"/> after it, m.</summary>
        private static float DiveDistance(float altAboveTarget, float speed, float deg)
        {
            double a = deg * Math.PI / 180.0;
            double radius = Math.Max(150f, speed) / (PitchOverRateDeg * Math.PI / 180.0);
            double line = Math.Max(0.0, Math.Max(500f, altAboveTarget) - radius * (1.0 - Math.Cos(a)));
            return (float)(radius * Math.Sin(a) + line / Math.Tan(a));
        }

        /// <summary>
        /// The planned angle, or for a nuclear bomb a shallower one (not under <see cref="EarlyDiveDeg"/>): the push-over has to end above the
        /// release window. A 250 kt bomb needs 17 s of fall, over 8 km in a steep dive, and from 9.5 km the window was gone before the aim settled.
        /// </summary>
        public static float PlannedDiveDeg(float altAboveTarget, float speed, float armDelay, bool isNuclear, in StratobombTuning t)
        {
            float deg = ClampDive(t.DiveAngleDeg);
            if (!isNuclear)
            {
                return deg;
            }
            float v = Math.Max(150f, speed);
            double radius = v / (PitchOverRateDeg * Math.PI / 180.0);
            float window = ReleaseWindowEta(armDelay, true, 0f, in t);
            for (; deg > EarlyDiveDeg; deg -= 1f)
            {
                double a = deg * Math.PI / 180.0;
                double sink = v * Math.Sin(a);
                if (altAboveTarget - radius * (1.0 - Math.Cos(a)) >= sink * (window + 1f) + 4.905 * window * window)
                {
                    return deg;
                }
            }
            return deg;
        }

        /// <summary>The angle whose dive distance ends the hidden part of the way, deg: <see cref="EarlyDiveDeg"/>, or a shallower planned dive.</summary>
        public static float CommitAngle(float diveAngleDeg) => Math.Min(EarlyDiveDeg, ClampDive(diveAngleDeg));

        /// <summary>
        /// Tracker #130: seen while waiting for the steep dive, the aircraft dives at once if the dive is not shallower than <see cref="CommitAngle"/>.
        /// </summary>
        public static bool ShouldDiveEarly(float horizDist, float altAboveTarget, float speed, float diveAngleDeg, bool seen)
            => seen && horizDist <= DiveTriggerDistance(altAboveTarget, speed, CommitAngle(diveAngleDeg));

        /// <summary>
        /// The dive looks after the ground itself (it ends at <see cref="PulloutAltitude"/>). <see cref="GroundAvoid"/> counts on half the G limit
        /// and would pull out of a steep dive before the release window.
        /// </summary>
        public static bool DiveOwnsGround(float radarAlt, float speed, float velY, float gLimit)
            => radarAlt > PulloutAltitude(speed, velY, gLimit);

        private static float ClampDive(float deg) => deg < 30f ? 30f : (deg > MaxDiveDeg ? MaxDiveDeg : deg);

        /// <summary>
        /// True while the cruise must fly away from the target first: it is too close for the planned dive.
        /// Once extending, continues to the dive trigger distance plus a margin for the turn back.
        /// </summary>
        public static bool NeedsExtend(float horizDist, float altAboveTarget, float speed, float diveAngleDeg, bool extending)
        {
            if (extending)
            {
                return horizDist < DiveTriggerDistance(altAboveTarget, speed, diveAngleDeg) + ExtendMarginMeters;
            }
            return horizDist < DiveDistance(altAboveTarget, speed, ClampDive(diveAngleDeg) + 3f);
        }

        /// <summary>True when even the steepest dive from here passes the target by more than <paramref name="allowedMiss"/> metres.</summary>
        public static bool Overshot(float horizDist, float altAboveTarget, float allowedMiss, float steepestDeg = StickLimitDeg)
        {
            return altAboveTarget / Math.Tan(steepestDeg * Math.PI / 180.0) - horizDist > allowedMiss;
        }

        /// <summary>
        /// Horizontal distance (m) between the ballistic impact of a bomb released now and the target's position at that time.
        /// <paramref name="along"/> &gt; 0: the bomb lands beyond the target; <paramref name="cross"/>: sideways, always positive.
        /// </summary>
        public static float PredictMiss(Vec3 self, Vec3 releaseVel, Vec3 target, Vec3 targetVel, float eta, out float along, out float cross)
        {
            along = 0f;
            cross = 0f;
            if (!(eta > 0f) || float.IsInfinity(eta))
            {
                return float.PositiveInfinity;
            }
            Vec3 miss = (self + releaseVel * eta - target - targetVel * eta).Flat;
            Vec3 dir = releaseVel.Flat;
            float len = miss.Length;
            if (dir.SqrLength > 1f)
            {
                dir = dir.Normalized;
                along = miss.X * dir.X + miss.Z * dir.Z;
                cross = Math.Abs(miss.X * dir.Z - miss.Z * dir.X);
            }
            return len;
        }

        /// <summary>
        /// How far (m) from its ballistic impact point a guided bomb still reaches a target after falling for <paramref name="fallEta"/> seconds.
        /// Measured over 939 bombs (tracker #95): 80-90 % hit up to 1 km at about 7 s of fall, 39 % between 1 and 1.5 km.
        /// </summary>
        public static float BombReach(float fallEta)
        {
            float reach = 100f * fallEta;
            return reach >= 300f ? Math.Min(reach, 1500f) : 300f;
        }

        /// <summary>
        /// Targets for a salvo that drops one bomb per entry. Vanilla <c>LookForBombingTargets</c> looks within 200 m + altitude, km farther than
        /// a bomb from a dive can turn, and may leave the assigned target out. Entries beyond <paramref name="reach"/> of
        /// <paramref name="impact"/> go to the targets that are left, so the salvo keeps its size; <paramref name="assigned"/> is always the
        /// first and shares equally when vanilla left it out. Returns the number of redirected entries.
        /// </summary>
        public static int SpreadTargets<T>(List<T> targets, List<Vec3> positions, T assigned, Vec3 impact, float reach, List<T> result)
            where T : class
        {
            result.Clear();
            int size = Math.Max(1, targets.Count);
            int redirected = 0;
            bool listed = false;
            for (int i = 0; i < targets.Count; i++)
            {
                T target = targets[i];
                if (ReferenceEquals(target, assigned))
                {
                    if (listed)
                    {
                        result.Add(target);
                    }
                    else
                    {
                        result.Insert(0, target);
                        listed = true;
                    }
                }
                else if ((positions[i] - impact).Flat.Length <= reach) // false for an unknown (NaN) position
                {
                    result.Add(target);
                }
                else
                {
                    redirected++;
                }
            }
            if (!listed)
            {
                for (int i = result.Count; i >= 0; i--)
                {
                    result.Insert(i, assigned);
                }
            }
            int kept = result.Count;
            if (kept > size)
            {
                result.RemoveRange(size, kept - size);
            }
            for (int i = kept; i < size; i++)
            {
                result.Add(result[i - kept]);
            }
            return redirected;
        }

        /// <summary>Height above ground needed to pull out of a dive: 1 s of reaction, the arc at 75 % of the G limit and 200 m of reserve.</summary>
        public static float PulloutAltitude(float speed, float velY, float gLimit)
        {
            if (velY >= 0f)
            {
                return 200f;
            }
            float v = Math.Max(speed, 100f);
            float sin = Math.Min(1f, -velY / v);
            float cos = (float)Math.Sqrt(1f - sin * sin);
            float n = Math.Max(2.5f, 0.75f * gLimit);
            return -velY + v * v / (9.81f * (n - 1f)) * (1f - cos) + 200f;
        }

        /// <summary>
        /// Longest fall time (s) at which a bomb may be released: the configured time, the arming delay, or for a conventional bomb
        /// the fall time 1.5 s before the pull-out floor (<paramref name="floorEta"/>), whichever is longest.
        /// </summary>
        public static float ReleaseWindowEta(float armDelay, bool isNuclear, float floorEta, in StratobombTuning t)
        {
            float delay = armDelay > 0f ? armDelay : 0f;
            // Nuclear: within armDelay + NukeArmMarginSeconds (<= 10.5 s for the 1.5 kt bomb with 8 s, <= 18.5 s for 250 kt with 16 s).
            return isNuclear
                ? delay + Math.Max(NukeMinArmMarginSeconds + 0.5f, t.NukeArmMarginSeconds)
                : Math.Max(floorEta, Math.Max(t.ReleaseEtaSeconds, delay + 1.0f));
        }

        /// <summary>Largest predicted miss (m) for a normal release.</summary>
        public static float AllowedMiss(bool isNuclear, in StratobombTuning t) => isNuclear ? t.MaxMissMeters * 2f : t.MaxMissMeters;

        /// <summary>
        /// True when a level bomb run is about to drop (<paramref name="timeToOverhead"/> close to <paramref name="fallTime"/>) a nuclear
        /// bomb that would land before it arms. Vanilla <c>UseBombs</c> only refuses fall times under 8 s, whatever the bomb.
        /// </summary>
        public static bool LevelDropTooLow(float timeToOverhead, float fallTime, float armDelay)
        {
            const float decideSeconds = 3f; // vanilla releases from 2 s before the ballistic point
            return armDelay > 0f && fallTime < armDelay + NukeMinArmMarginSeconds && timeToOverhead - fallTime < decideSeconds;
        }

        /// <summary>
        /// Exact quadratic freefall time matching Nuclear Option <c>Kinematics.FallTime</c>:
        /// solves <c>-4.905 * t^2 + vy * t + height = 0</c> for positive <c>t</c>.
        /// Returns <c>-1</c> if no positive solution exists.
        /// </summary>
        public static float FallTime(float heightAboveAirburst, float initialVy)
        {
            if (heightAboveAirburst <= 0f)
            {
                return 0f;
            }
            const float a = -4.905f;
            float disc = initialVy * initialVy - 4f * a * heightAboveAirburst;
            if (disc < 0f)
            {
                return -1f;
            }
            float sqrt = (float)Math.Sqrt(disc);
            float t1 = (-initialVy + sqrt) / (2f * a);
            float t2 = (-initialVy - sqrt) / (2f * a);
            if (t1 < 0f)
            {
                return t2 >= 0f ? t2 : -1f;
            }
            if (t2 < 0f)
            {
                return t1;
            }
            return t1 < t2 ? t1 : t2;
        }

        /// <summary>Largest predicted miss (m) of an early drop with conventional bombs: 81 % still hit at 400-1000 m, 39 % beyond (tracker #95).</summary>
        public const float MaxEarlyMissMeters = 1000f;

        /// <summary>Largest predicted miss (m) for a drop ahead of the window: what guided bombs can still turn to; nuclear as in the window.</summary>
        public static float EarlyAllowedMiss(float eta, bool isNuclear, in StratobombTuning t)
        {
            float allowed = AllowedMiss(isNuclear, in t);
            return isNuclear ? allowed : Math.Max(allowed, Math.Min(BombReach(eta), MaxEarlyMissMeters));
        }

        /// <summary>Shortest fall time (s) for a drop under threat or at the floor: a bomb that lands unarmed is wasted.</summary>
        private static float MinThreatEta(float armDelay, bool isNuclear)
            => Math.Max(0f, armDelay) + (isNuclear ? NukeMinArmMarginSeconds : 0.25f);

        private static bool RadarThreat(float radarTti, in StratobombTuning t) => radarTti > 0f && radarTti <= t.RadarReleaseTti;

        private static bool CanReleaseEarly(float eta, float armDelay, bool isNuclear, float missMeters, in StratobombTuning t)
            => eta > 0f && !float.IsInfinity(eta) && eta >= MinThreatEta(armDelay, isNuclear) && missMeters <= EarlyAllowedMiss(eta, isNuclear, in t);

        /// <summary>
        /// True when the dive must end with the bombs aboard: a radar missile is close and a drop now would miss or not arm.
        /// The dive does not evade such missiles, and of 36 bombers that waited until 3 s before the impact 31 died (tracker #96).
        /// </summary>
        public static bool ShouldBreakOff(float eta, float armDelay, bool isNuclear, float radarTti, float missMeters, in StratobombTuning t)
            => RadarThreat(radarTti, in t) && !CanReleaseEarly(eta, armDelay, isNuclear, missMeters, in t);

        /// <summary>
        /// Decides whether to release the bomb(s) on this frame during the <see cref="StratobombPhase.Dive"/> phase.
        /// Respects every munition's <paramref name="armDelay"/> (see <c>CapabilityReader.ArmDelayOf</c>) so neither nuclear nor
        /// conventional bombs are ever dropped too late to arm before impact, and the predicted miss so they are not thrown away.
        /// <paramref name="radarTti"/>: nearest missile that flares do not stop; <paramref name="irTti"/>: nearest IR missile.
        /// </summary>
        public static bool ShouldRelease(float eta, float armDelay, bool isNuclear, float radarTti, float irTti,
            float radarAlt, float floorAgl, float floorEta, float missMeters, in StratobombTuning t, out string reason)
        {
            reason = null;
            if (eta <= 0f || float.IsNaN(eta) || float.IsInfinity(eta))
            {
                return false;
            }
            float delay = armDelay > 0f ? armDelay : 0f;
            float minArmedEta = delay + (isNuclear ? NukeMinArmMarginSeconds : Math.Max(0.25f, t.ArmSafetyBufferSeconds));
            float allowedMiss = AllowedMiss(isNuclear, in t);

            if (RadarThreat(radarTti, in t) && CanReleaseEarly(eta, delay, isNuclear, missMeters, in t))
            {
                reason = "radar_threat";
                return true;
            }
            if (irTti > 0f && irTti <= t.EmergencyReleaseTti && eta >= MinThreatEta(delay, isNuclear) && missMeters <= allowedMiss)
            {
                reason = "ir_threat";
                return true;
            }
            if (radarAlt <= floorAgl)
            {
                if (eta >= MinThreatEta(delay, isNuclear) && missMeters <= 2f * allowedMiss)
                {
                    reason = "pullout_floor";
                    return true;
                }
                return false;
            }

            if (!(missMeters <= allowedMiss))
            {
                return false;
            }

            // Never below armDelay + safety margin.
            if (eta <= ReleaseWindowEta(delay, isNuclear, floorEta, in t) && eta >= minArmedEta)
            {
                reason = isNuclear ? "nuke_arm_window" : "eta_window";
                return true;
            }
            return false;
        }

        public static string PhaseName(StratobombPhase p)
        {
            switch (p)
            {
                case StratobombPhase.Climb: return "climb";
                case StratobombPhase.Cruise: return "cruise";
                case StratobombPhase.Dive: return "dive";
                case StratobombPhase.Egress: return "egress";
                default: return "none";
            }
        }
    }
}
