using System;
using System.Reflection;
using HarmonyLib;
using Nucleus.Core;
using Nucleus.Core.Diagnostics;
using Nucleus.Pure.Brain;
using Nucleus.Pure.Diagnostics;
using Nucleus.Pure.Risk;
using UnityEngine;

namespace Nucleus.AI.Director
{
    /// <summary>
    /// 0.22.9: Friendly-territory racetrack loiter and inverted-flight autopilot controller for side-firing tiltwing
    /// gunships (VL-49 Tarantula with left-mounted 76 mm guided cannon).
    /// Keeps the Tarantula in friendly airspace by flying Leg A upright (target on left) and Leg B inverted 180 deg
    /// (left-mounted 76 mm cannon now aims right at the target) with wings locked forward.
    /// </summary>
    internal static class TarantulaGunship
    {
        private static readonly FieldInfo ForwardFlightField = AccessTools.Field(typeof(Autopilot), "forwardFlightController");
        private static readonly FieldInfo TerrainWarningField = AccessTools.Field(typeof(Autopilot), "terrainWarning");
        private static readonly MethodInfo ApplyInputsMethod = FindApplyInputsMethod();

        private static MethodInfo FindApplyInputsMethod()
        {
            Type ffcType = AccessTools.Inner(typeof(Autopilot), "ForwardFlightController");
            if (ffcType == null)
            {
                return null;
            }
            return AccessTools.Method(ffcType, "ApplyInputs", new[] { typeof(ControlInputs), typeof(float), typeof(Vector3) });
        }

        /// <summary>
        /// Prefix body for <c>AIHeloCombatState.GunshipMode</c>. Returns true when handled (skipping vanilla circular orbit).
        /// </summary>
        public static bool UpdateGunshipMode(
            Aircraft aircraft,
            Unit currentTarget,
            GlobalPosition targetKnownPosition,
            WeaponInfo currentWeaponInfo,
            Airbase nearestAirbase,
            ref GlobalPosition destination,
            ref float desiredHeight)
        {
            if (aircraft == null || currentTarget == null || currentWeaponInfo == null)
            {
                return false;
            }
            if (DirectorConfig.TarantulaInvertedGunship != null && !DirectorConfig.TarantulaInvertedGunship.Value)
            {
                return false;
            }
            BotState bot = BotRegistry.Get(aircraft);
            if (bot == null || bot.Pilot == null || bot.Pilot.pilotType != Pilot.PilotType.Tiltwing)
            {
                return false;
            }
            WeaponStation station = aircraft.weaponManager != null ? aircraft.weaponManager.currentWeaponStation : null;
            if (station == null || station.TurretTraverseRange() >= 60f
                || !station.GetFiringConeDirection(out Vector3 aimDir, out _))
            {
                bot.GunshipInverted = false;
                return false;
            }

            // Determine cannon side in the aircraft's own local frame (left = dot(aimDir, transform.right) < 0 when upright;
            // using local-space sign is invariant even while inverted!).
            Vector3 localAim = aircraft.transform.InverseTransformDirection(aimDir);
            bool cannonOnLeft = localAim.x < 0f;

            GlobalPosition selfPos = aircraft.GlobalPosition();
            XZ friendlyAnchor;
            if (nearestAirbase != null && nearestAirbase.center != null)
            {
                GlobalPosition abPos = nearestAirbase.center.position.ToGlobalPosition();
                friendlyAnchor = new XZ(abPos.x, abPos.z);
            }
            else
            {
                friendlyAnchor = new XZ(selfPos.x, selfPos.z);
            }

            float terrainUrgency = 0f;
            if (aircraft.autopilot != null && TerrainWarningField != null)
            {
                object tw = TerrainWarningField.GetValue(aircraft.autopilot);
                if (tw is TerrainWarningSystem tws)
                {
                    terrainUrgency = tws.Urgency;
                }
            }

            var inp = new GunshipLoiterInput
            {
                TargetId = currentTarget.persistentID.Id,
                SelfPos = new XZ(selfPos.x, selfPos.z),
                TargetPos = new XZ(targetKnownPosition.x, targetKnownPosition.z),
                FriendlyAnchor = friendlyAnchor,
                SpeedMps = aircraft.speed,
                RadarAlt = aircraft.radarAlt,
                WeaponMinRange = currentWeaponInfo.targetRequirements.minRange,
                WeaponMaxRange = currentWeaponInfo.targetRequirements.maxRange,
                CannonOnLeft = cannonOnLeft,
                AllowInverted = true,
                Evading = false,
                ShouldRtb = bot.Brain.ShouldRtb,
                TerrainUrgency = terrainUrgency,
            };

            GunshipLoiterOutput step = GunshipLoiter.Step(ref bot.GunshipLoiter, in inp);
            bot.GunshipInverted = step.WantInverted;

            float groundY = Terrain.TerrainMap.IsReady ? Terrain.TerrainMap.GroundAt(step.Destination.X, step.Destination.Z) : 0f;
            destination = new GlobalPosition((float)step.Destination.X, groundY + step.DesiredAgl, (float)step.Destination.Z);
            desiredHeight = Mathf.Max(desiredHeight, step.DesiredAgl);
            return true;
        }

        /// <summary>
        /// Prefix body for <c>AutopilotTiltwing.AutoAim</c>.
        /// 1) When <see cref="BotState.GunshipInverted"/> is active and envelope is safe, locks tiltwings forward and flies
        ///    inverted (180 deg roll) for the 76 mm right-broadside return leg.
        /// 2) Otherwise, when <c>TarantulaBankedTurns</c> is enabled and in forward cruise (<c>speed &gt;= 45 m/s</c>,
        ///    <c>radarAlt &gt;= 40 m</c>, no terrain emergency), banks smoothly up to 40 deg into turns with damped
        ///    coordinated yaw instead of vanilla's 16.7 deg flat-yawing turn.
        /// Returns true when handled (skipping vanilla upright flat-yaw AutoAim).
        /// </summary>
        public static bool TryFlyTiltwing(AutopilotTiltwing autopilot, Aircraft aircraft, GlobalPosition destination, float altitudeHold, bool followTerrain)
        {
            if (autopilot == null || aircraft == null || ForwardFlightField == null || ApplyInputsMethod == null)
            {
                return false;
            }
            BotState bot = BotRegistry.Get(aircraft);
            if (bot == null)
            {
                return false;
            }
            if (bot.GunshipInverted)
            {
                return TryFlyInverted(autopilot, aircraft, bot, destination, altitudeHold);
            }
            if (DirectorConfig.TarantulaBankedTurns != null && !DirectorConfig.TarantulaBankedTurns.Value)
            {
                return false;
            }
            // Only take over forward-flight banked turns; let vanilla handle takeoff, hover, landing, and low-altitude terrain pull-ups.
            if (aircraft.speed < 45f || aircraft.radarAlt < 40f)
            {
                return false;
            }
            if (TerrainWarningField != null && TerrainWarningField.GetValue(autopilot) is TerrainWarningSystem tws)
            {
                tws.CheckTerrain(aircraft, altitudeHold);
                if (tws.Urgency > 0.01f)
                {
                    return false;
                }
            }
            GlobalPosition selfPos = aircraft.GlobalPosition();
            Vector3 toDest = destination - selfPos;
            Vector3 horiz = new Vector3(toDest.x, 0f, toDest.z);
            float horizDist = horiz.magnitude;
            if (horizDist < 400f)
            {
                return false;
            }
            object ffc = ForwardFlightField.GetValue(autopilot);
            if (ffc == null)
            {
                return false;
            }

            ControlInputs inputs = aircraft.GetInputs();
            aircraft.SetFlightAssist(true);

            // Terrain-safe target altitude (honors followTerrain + altitudeHold or destination.y).
            float targetY = destination.y;
            if (followTerrain)
            {
                float groundHere = selfPos.y - aircraft.radarAlt;
                targetY = groundHere + Mathf.Max(altitudeHold, 60f);
                if (Terrain.TerrainMap.IsReady)
                {
                    Vector3 aheadDir = horiz / horizDist;
                    float lookAhead = Mathf.Min(horizDist, Mathf.Clamp(aircraft.speed * 5f, 300f, 1500f));
                    float gAhead = Terrain.TerrainMap.GroundAt(selfPos.x + aheadDir.x * lookAhead, selfPos.z + aheadDir.z * lookAhead);
                    targetY = Mathf.Max(targetY, gAhead + Mathf.Max(altitudeHold, 80f));
                }
            }
            float altErr = Mathf.Clamp(targetY - selfPos.y, -250f, 250f);

            // Compute signed horizontal turn angle to destination (positive = turn right, negative = turn left).
            Vector3 fwdFlat = aircraft.cockpit.xform.forward;
            fwdFlat.y = 0f;
            if (fwdFlat.sqrMagnitude < 0.01f)
            {
                fwdFlat = aircraft.transform.forward;
                fwdFlat.y = 0f;
            }
            float turnDeg = Vector3.SignedAngle(fwdFlat.normalized, horiz / horizDist, Vector3.up);
            Vector3 velocity = aircraft.rb.linearVelocity;
            Vector3 aimVec = PathAim(velocity, fwdFlat, turnDeg, altErr * 1.3f - velocity.y * 2.2f);
            float bankDeg = Mathf.Clamp(turnDeg * 1.35f, -40f, 40f);
            float bankRad = bankDeg * Mathf.Deg2Rad;

            // Desired up-vector tilted into the turn: roll into the turn instead of flat-yawing!
            Vector3 worldRight = Vector3.Cross(Vector3.up, fwdFlat.normalized).normalized;
            Vector3 desiredUp = Mathf.Cos(bankRad) * Vector3.up + Mathf.Sin(bankRad) * worldRight;

            Vector3 velDir = aircraft.rb.linearVelocity.sqrMagnitude > 25f ? aircraft.rb.linearVelocity.normalized : aircraft.transform.forward;
            float pitchErr = TargetCalc.GetAngleOnAxis(velDir, aimVec, aircraft.transform.right);
            Vector3 yawAim = horiz / horizDist * TiltwingAim.Reach + Vector3.up * aimVec.y;
            float rawYawErr = TargetCalc.GetAngleOnAxis(aircraft.cockpit.xform.forward, yawAim, aircraft.cockpit.xform.up);
            // Dampen yaw heavily so rudder only coordinates the banked turn instead of flat-yawing.
            float yawErr = Mathf.Clamp(rawYawErr * 0.15f, -8f, 8f);
            float rollErr = TargetCalc.GetAngleOnAxis(aircraft.transform.up, desiredUp, -aircraft.transform.forward);

            float targetSpeed = Mathf.Clamp(Mathf.Sqrt(horizDist) * 1.7f, 65f, 115f);
            inputs.throttle = Mathf.Clamp(0.75f + (targetSpeed - aircraft.speed) * 0.02f, 0.45f, 1f);

            ApplyInputsMethod.Invoke(ffc, new object[] { inputs, aircraft.speed, new Vector3(pitchErr, yawErr, rollErr) });
            GuardPitch(aircraft, bot, inputs, velocity);
            aircraft.FilterInputs();
            return true;
        }

        /// <summary>Aim of the pitch channel, never far off the flight path (<see cref="TiltwingAim"/>, HL5).</summary>
        private static Vector3 PathAim(Vector3 velocity, Vector3 nose, float turnDeg, float climb)
        {
            TiltwingAim.Aim(velocity.x, velocity.z, nose.x, nose.z, turnDeg, climb, out float x, out float y, out float z);
            return new Vector3(x, y, z);
        }

        /// <summary>
        /// Attitude envelope for the upright cruise (HL5): the flight path follows the nose about 2 s late, so a path error alone does not stop it.
        /// Without the angle-of-attack damping: a tiltwing cruises at up to 15° of it.
        /// </summary>
        private static void GuardPitch(Aircraft aircraft, BotState bot, ControlInputs inputs, Vector3 velocity)
        {
            if (BrainConfig.HeloPitchGuard == null || !BrainConfig.HeloPitchGuard.Value)
            {
                return;
            }
            float pitch = Mathf.Asin(Mathf.Clamp(aircraft.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            float rate = aircraft.transform.InverseTransformDirection(aircraft.rb.angularVelocity).x;
            inputs.pitch = HeloPitchGuard.Stick(inputs.pitch, pitch, 0f, rate, aircraft.radarAlt, velocity.y, out bool acted);
            if (acted && Time.timeSinceLevelLoad - bot.Brain.HeloGuardLoggedAt >= 10f)
            {
                bot.Brain.HeloGuardLoggedAt = Time.timeSinceLevelLoad;
                var e = TraceEvent.Of(Subsystem.Core, TraceKind.Fix);
                e.A = "helo_pitch_guard";
                e.B = "tiltwing";
                TraceLog.Emit(ref e, bot);
            }
        }

        private static bool TryFlyInverted(AutopilotTiltwing autopilot, Aircraft aircraft, BotState bot, GlobalPosition destination, float altitudeHold)
        {
            if (DirectorConfig.TarantulaInvertedGunship != null && !DirectorConfig.TarantulaInvertedGunship.Value)
            {
                bot.GunshipInverted = false;
                aircraft.SetFlightAssist(true);
                return false;
            }

            // Hard safety abort back to vanilla upright AutoAim if speed/altitude/terrain deteriorate.
            float terrainUrgency = 0f;
            if (TerrainWarningField != null && TerrainWarningField.GetValue(autopilot) is TerrainWarningSystem tws)
            {
                tws.CheckTerrain(aircraft, altitudeHold);
                terrainUrgency = tws.Urgency;
            }
            if (bot.Brain.ShouldRtb || aircraft.speed < GunshipLoiter.ExitInvertedSpeedMps
                || aircraft.radarAlt < GunshipLoiter.ExitInvertedAltMeters || terrainUrgency > 0.01f)
            {
                bot.GunshipInverted = false;
                aircraft.SetFlightAssist(true);
                return false;
            }

            object ffc = ForwardFlightField.GetValue(autopilot);
            if (ffc == null)
            {
                return false;
            }

            ControlInputs inputs = aircraft.GetInputs();
            // Disable auto-tilt and lock wings strictly forward for clean fixed-wing inverted flight.
            aircraft.SetFlightAssist(false);
            inputs.customAxis1 = 1f;

            GlobalPosition selfPos = aircraft.GlobalPosition();
            Vector3 toDest = destination - selfPos;
            Vector3 horiz = new Vector3(toDest.x, 0f, toDest.z);
            if (horiz.sqrMagnitude < 100f)
            {
                horiz = aircraft.transform.forward;
                horiz.y = 0f;
            }
            float targetAgl = Mathf.Max(GunshipLoiter.MinInvertedAltMeters + 150f, altitudeHold);
            float altErr = Mathf.Clamp(targetAgl - aircraft.radarAlt, -250f, 250f);
            Vector3 velocity = aircraft.rb.linearVelocity;
            Vector3 path = new Vector3(velocity.x, 0f, velocity.z);
            Vector3 aimVec = PathAim(velocity, path, Vector3.SignedAngle(path, horiz, Vector3.up), altErr * 1.4f - velocity.y * 2.5f);

            // Body-frame pitch & yaw errors naturally invert sign when transform.right / transform.up flip upside-down.
            Vector3 velDir = aircraft.rb.linearVelocity.sqrMagnitude > 25f ? aircraft.rb.linearVelocity.normalized : aircraft.transform.forward;
            float pitchErr = TargetCalc.GetAngleOnAxis(velDir, aimVec, aircraft.transform.right);
            Vector3 yawAim = horiz.normalized * TiltwingAim.Reach + Vector3.up * aimVec.y;
            float yawErr = TargetCalc.GetAngleOnAxis(aircraft.cockpit.xform.forward, yawAim, aircraft.cockpit.xform.up);

            // Target inverted world-up (-Vector3.up) with gentle coordinated bank into turns.
            Vector3 worldRight = Vector3.Cross(Vector3.up, aircraft.cockpit.xform.forward).normalized;
            Vector3 desiredUp = -Vector3.up + 0.08f * Mathf.Clamp(yawErr, -20f, 20f) * (-worldRight);
            float rollErr = TargetCalc.GetAngleOnAxis(aircraft.transform.up, desiredUp, -aircraft.transform.forward);

            // Keep speed high (> 85 m/s) for wing lift and 76 mm barrel cooling.
            float targetSpeed = 105f;
            inputs.throttle = Mathf.Clamp(0.80f + (targetSpeed - aircraft.speed) * 0.02f, 0.55f, 1f);

            ApplyInputsMethod.Invoke(ffc, new object[] { inputs, aircraft.speed, new Vector3(pitchErr, yawErr, rollErr) });
            aircraft.FilterInputs();
            return true;
        }
    }
}
